using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    public sealed class BeforeUseBackupAvailability
    {
        public bool CanRestore { get; internal set; }
        public string Reason { get; internal set; }
        public string Description { get; internal set; }
        public DateTime? RecordedAtUtc { get; internal set; }
    }

    // Independent of the legacy incremental installer snapshot. Published once,
    // before any game writes, and never filled in from a later directory state.
    public sealed class BeforeUseSnapshotService
    {
        internal const string DirectoryName = UnifiedInstallationTransaction.StateDirectory + "/before-use";
        internal const string ManifestName = DirectoryName + "/manifest.json";
        internal const string ChecksumName = DirectoryName + "/manifest.sha256";
        private const string Origin = "complete-backup-mechanism-start";
        private const string HistoryNote = "记录起始时间表示完整备份机制首次保存的时间；仅代表从该时间开始使用本机制修改前的状态，不能补回此前未留记录的旧版纯修改历史。";
        internal static Action<string, string> FaultForTesting;
        private static readonly Lazy<string[]> managedPaths = new Lazy<string[]>(BuildManagedPaths);
        private readonly string root;
        private sealed class Entry
        {
            internal string Path, Hash;
            internal int Length;
            internal bool Exists, ReadOnly;
        }
        private sealed class Snapshot
        {
            internal byte[] Manifest, Checksum;
            internal DateTime RecordedAt;
            internal readonly List<Entry> Entries = new List<Entry>();
        }

        public BeforeUseSnapshotService(string root)
        { this.root = GameTransactionLock.NormalizeRootPath(root); }

        public BeforeUseBackupAvailability Inspect()
        {
            try
            {
                Snapshot snapshot = Load();
                return new BeforeUseBackupAvailability { CanRestore = true, RecordedAtUtc = snapshot.RecordedAt,
                    Reason = "完整备份记录可用；恢复预览将核验全部备份内容。", Description = Describe(snapshot) };
            }
            catch (Exception error)
            {
                if (error is OperationCanceledException) throw;
                return new BeforeUseBackupAvailability { CanRestore = false, Reason = error.Message, Description = error.Message };
            }
        }

        public UnifiedInstallPlan PreviewRestore(IEnumerable<string> approvedPaths = null)
        {
            var plan = new UnifiedInstallPlan { Root = root, Operation = "restore_before_use" };
            var warnings = new List<string>(); var changes = new List<string>();
            var conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (UnifiedInstallationTransaction.NeedsRecovery(root)) throw new IOException("必须先处理未完成操作。");
                Snapshot snapshot = Load();
                Capture(plan, ManifestName, snapshot.Manifest);
                Capture(plan, ChecksumName, snapshot.Checksum);
                byte[] stateBytes = Read(UnifiedInstallationTransaction.StateFile);
                Capture(plan, UnifiedInstallationTransaction.StateFile, stateBytes);
                Fault("restore_state_read", UnifiedInstallationTransaction.StateFile);
                Dictionary<string, object> state = stateBytes == null ? new Dictionary<string, object>() :
                    ParseDocument(stateBytes, "当前管理记录");
                if (state.Count != 0) UnifiedInstallationTransaction.ValidateVersion(state);
                var application = new ZeusApplicationService(root);
                ModelCapabilityCatalog catalog = null;
                foreach (Entry entry in snapshot.Entries)
                {
                    byte[] after = null;
                    if (entry.Exists)
                    {
                        string backup = DirectoryName + "/files/" + entry.Path;
                        after = Read(backup);
                        if (after == null || after.Length != entry.Length || Hash(after) != entry.Hash)
                            throw new IOException("使用前备份内容校验失败：" + entry.Path);
                        if (entry.Path == "Zeus.exe" && !UnifiedExecutableCore.Inspect(after).Supported)
                            throw new IOException("使用前 EXE 备份不属于严格支持的版本或修改组合，不能恢复。");
                        Capture(plan, backup, after);
                    }
                    byte[] before = Read(entry.Path);
                    Capture(plan, entry.Path, before);
                    bool afterReadOnly = entry.ReadOnly;
                    if (entry.Path == "Zeus.inf")
                    {
                        // Never create/delete the whole preference file or restore unrelated settings.
                        if (after == null || before == null)
                        { warnings.Add("Zeus.inf：备份或当前配置不存在，保留当前配置；无法还原缺失的分辨率字段。"); continue; }
                        try { after = UnifiedInstallerService.WithResolutionSelection(before, UnifiedInstallerService.ResolutionSelection(after)); }
                        catch (InvalidDataException)
                        { warnings.Add("Zeus.inf：配置格式无法识别，保留当前配置；请在游戏内调整分辨率。"); continue; }
                        afterReadOnly = plan.Captured[entry.Path].ReadOnly;
                    }
                    if (Hash(before) == Hash(after) && plan.Captured[entry.Path].ReadOnly == afterReadOnly) continue;
                    if (entry.Path != "Zeus.inf" && !KnownCurrent(entry.Path, before, state, application, ref catalog))
                    {
                        conflicts.Add(entry.Path);
                        warnings.Add("当前内容不属于可识别的受管理状态，恢复完整备份会覆盖此内容：" + entry.Path);
                    }
                    plan.Files.Add(entry.Path, new UnifiedFileTransition { Path = entry.Path, Before = before, After = after,
                        BeforeReadOnly = plan.Captured[entry.Path].ReadOnly, AfterReadOnly = afterReadOnly,
                        AfterHash = Hash(after), Category = entry.Path == "Zeus.inf" ? "game-config" : "restore-before-use" });
                    changes.Add((after == null ? "移除使用后新增文件：" : "恢复使用前内容：") + entry.Path);
                }
                plan.NextState = new Dictionary<string, object> { { "version", 1 }, { "installer_version", "0.2-beta" },
                    { "managed_files", new Dictionary<string, object>() }, { "managed_paths", new Dictionary<string, object>() },
                    { "restored_before_use", true } };
                foreach (string key in new[] { "ddraw_config_backup_sha256", "ddraw_config_backup" })
                    if (state.ContainsKey(key)) plan.NextState[key] = state[key];
                plan.StateChanged = plan.Files.Count != 0;
                plan.Description = Describe(snapshot) + Environment.NewLine + "将恢复 " + plan.Files.Count + " 个受管理文件；保留存档、自制冒险及其他未管理文件。";
                warnings.Add("Zeus.inf 只恢复分辨率字段，保留当前音量等其他游戏设置。");
                warnings.Add("完整备份保留当时已有的修改；恢复后不一定是原版。旧汉化首次快照继续保留。");
                UnifiedInstallationTransaction.ValidateOperationPaths(root, plan.Files.Values, false, null);
                var approved = new HashSet<string>((approvedPaths ?? new string[0]).Select(UnifiedInstallationTransaction.SafeRelative), StringComparer.OrdinalIgnoreCase);
                conflicts.ExceptWith(approved);
            }
            catch (Exception error)
            {
                if (error is OperationCanceledException) throw;
                plan.Errors.Add(error.Message);
                plan.Description = "无法还原使用前状态：" + error.Message;
            }
            plan.Warnings = ReadOnly(warnings); plan.Changes = ReadOnly(changes); plan.Conflicts = ReadOnly(conflicts.OrderBy(p => p));
            plan.CanApply = plan.Errors.Count == 0 && conflicts.Count == 0;
            return plan;
        }

        public UnifiedOperationResult Apply(UnifiedInstallPlan plan)
        {
            if (plan == null || !plan.CanApply || plan.Operation != "restore_before_use" ||
                !String.Equals(plan.Root, root, StringComparison.OrdinalIgnoreCase))
                return new UnifiedOperationResult { Succeeded = false, Message = "恢复计划无效或仍有未批准的外部内容，请重新预览。" };
            return UnifiedInstallationTransaction.Apply(root, plan);
        }

        internal static void EnsureBeforeWrite(string root, IList<UnifiedFileTransition> changes, long transactionBytes)
        {
            var service = new BeforeUseSnapshotService(root);
            // Later operations do not reread large backup blobs or replace a damaged history.
            if (File.Exists(UnifiedInstallationTransaction.Resolve(root, ManifestName)) ||
                Directory.Exists(UnifiedInstallationTransaction.Resolve(root, DirectoryName)))
            { service.Load(); return; }
            if (LegacyHistory(root)) return;
            // The low-level seam also serves sparse non-game transaction fixtures.
            byte[] executable = service.Read("Zeus.exe");
            if (executable == null || !UnifiedExecutableCore.Inspect(executable).Supported) return;
            string[] paths = ManagedPaths();
            if (!changes.Any(change => paths.Contains(change.Path, StringComparer.OrdinalIgnoreCase))) return;
            BackgroundOperationScope.DemandWrite();
            BackgroundOperationScope.Stage("正在保存首次使用前的完整备份…");
            var captured = new Dictionary<string, UnifiedCapturedFile>(StringComparer.OrdinalIgnoreCase);
            long required = transactionBytes;
            foreach (string path in paths)
            {
                string full = UnifiedInstallationTransaction.Resolve(root, path);
                if (Directory.Exists(full)) throw new IOException("受管理文件路径实际是目录：" + path);
                if (File.Exists(full)) checked { required += new FileInfo(full).Length; }
            }
            if (new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace < required)
                throw new IOException("可用空间不足，无法先保存完整使用前备份；游戏文件未写入。");
            string stage = UnifiedInstallationTransaction.StateDirectory + "/before-use-staging-" + Guid.NewGuid().ToString("N");
            var entries = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            string recorded = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            foreach (string path in paths)
            {
                byte[] bytes = service.Read(path);
                bool readOnly = UnifiedInstallationTransaction.IsReadOnly(UnifiedInstallationTransaction.Resolve(root, path));
                string hash = Hash(bytes);
                captured.Add(path, new UnifiedCapturedFile { Hash = hash, Length = bytes == null ? 0 : bytes.Length, ReadOnly = readOnly });
                if (bytes != null) UnifiedInstallationTransaction.WriteAtomic(root, stage + "/files/" + path, bytes, false);
                entries.Add(path, new Dictionary<string, object> { { "exists", bytes != null }, { "bytes", bytes == null ? 0 : bytes.Length },
                    { "sha256", hash }, { "read_only", readOnly }, { "restore_scope", path == "Zeus.inf" ? "game-resolution-selection" : "whole-file" } });
                Fault("snapshot_file", path);
            }
            // Bind every file to one pre-write point, including files this operation does not change.
            UnifiedInstallationTransaction.ValidateCaptured(root, captured);
            var manifest = new Dictionary<string, object> { { "version", 1 }, { "kind", "zeus-tools-before-use" },
                { "complete", true }, { "recorded_at_utc", recorded }, { "history_origin", Origin }, { "history_note", HistoryNote }, { "files", entries } };
            byte[] encoded = UnifiedInstallationTransaction.JsonBytes(manifest);
            UnifiedInstallationTransaction.WriteAtomic(root, stage + "/manifest.json", encoded, false);
            UnifiedInstallationTransaction.WriteAtomic(root, stage + "/manifest.sha256", Encoding.ASCII.GetBytes(Hash(encoded)), false);
            Fault("snapshot_ready", null);
            foreach (var item in captured)
            {
                byte[] saved = UnifiedInstallationTransaction.Read(root, stage + "/files/" + item.Key);
                if (Hash(saved) != item.Value.Hash || (saved == null ? 0 : saved.Length) != item.Value.Length)
                    throw new IOException("发布前完整备份校验失败：" + item.Key);
            }
            if (Hash(UnifiedInstallationTransaction.Read(root, stage + "/manifest.json")) != Hash(encoded) ||
                Hash(UnifiedInstallationTransaction.Read(root, stage + "/manifest.sha256")) != Hash(Encoding.ASCII.GetBytes(Hash(encoded))))
                throw new IOException("发布前完整备份清单校验失败。");
            UnifiedInstallationTransaction.ValidateCaptured(root, captured);
            // Recheck the transaction inputs after copying: the caller's preflight still applies.
            foreach (UnifiedFileTransition change in changes)
                if (Hash(service.Read(change.Path)) != Hash(change.Before) ||
                    UnifiedInstallationTransaction.IsReadOnly(UnifiedInstallationTransaction.Resolve(root, change.Path)) != change.BeforeReadOnly)
                    throw new IOException("保存完整备份期间目标已变化：" + change.Path);
            if (LegacyHistory(root)) throw new IOException("保存备份期间出现旧版记录，拒绝发布推算的首次状态。");
            Directory.Move(UnifiedInstallationTransaction.Resolve(root, stage), UnifiedInstallationTransaction.Resolve(root, DirectoryName));
            Fault("snapshot_published", null);
        }

        private Snapshot Load()
        {
            byte[] raw = Read(ManifestName);
            if (raw == null)
            {
                if (Directory.Exists(UnifiedInstallationTransaction.Resolve(root, DirectoryName)))
                    throw new IOException("使用前完整备份未完成或清单缺失，不能恢复；不会用当前状态补齐历史。");
                if (LegacyHistory(root)) throw new IOException("此目录有旧版使用记录，但没有首次使用前的完整备份，无法还原当时状态；旧汉化备份保留但不能替代完整备份。");
                throw new IOException("尚未记录完整使用前备份。首次实际修改前才保存；不会为只读检查或无变化操作创建备份。" + HistoryNote);
            }
            byte[] checksum = Read(ChecksumName);
            if (checksum == null || Encoding.ASCII.GetString(checksum) != Hash(raw)) throw new IOException("使用前备份清单校验失败；不能补写或替换原始记录。");
            var manifest = ParseDocument(raw, "使用前备份清单");
            UnifiedInstallationTransaction.ValidateVersion(manifest);
            if (UnifiedInstallationTransaction.GetString(manifest, "kind") != "zeus-tools-before-use" ||
                UnifiedInstallationTransaction.GetString(manifest, "history_origin") != Origin || !UnifiedInstallationTransaction.GetBool(manifest, "complete"))
                throw new InvalidDataException("使用前备份类型或完成标记无效。");
            DateTime timestamp;
            if (!DateTime.TryParseExact(UnifiedInstallationTransaction.GetString(manifest, "recorded_at_utc"), "o", CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out timestamp) || timestamp.Kind != DateTimeKind.Utc)
                throw new InvalidDataException("使用前备份记录时间无效。");
            var snapshot = new Snapshot { Manifest = raw, Checksum = checksum, RecordedAt = timestamp };
            var files = UnifiedInstallationTransaction.Map(manifest, "files", false);
            var paths = ManagedPaths().ToDictionary(path => path, path => path, StringComparer.OrdinalIgnoreCase);
            if (files.Count != paths.Count || !new HashSet<string>(paths.Keys, StringComparer.OrdinalIgnoreCase).SetEquals(files.Keys))
                throw new InvalidDataException("使用前备份未覆盖完整受管理文件集合；不能补写缺失历史。");
            foreach (var pair in files.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            {
                string path = paths[UnifiedInstallationTransaction.SafeRelative(pair.Key)];
                var value = pair.Value as Dictionary<string, object>;
                if (value == null) throw new InvalidDataException("使用前备份文件项无效。");
                bool exists = UnifiedInstallationTransaction.GetBool(value, "exists"), readOnly = UnifiedInstallationTransaction.GetBool(value, "read_only");
                string hash = UnifiedInstallationTransaction.OptionalHash(value, "sha256", exists);
                object length;
                if (!value.TryGetValue("bytes", out length) || !(length is int) || (int)length < 0 ||
                    (!exists && ((int)length != 0 || readOnly))) throw new InvalidDataException("使用前备份长度或属性无效：" + path);
                string scope = UnifiedInstallationTransaction.GetString(value, "restore_scope");
                if (scope != (path == "Zeus.inf" ? "game-resolution-selection" : "whole-file"))
                    throw new InvalidDataException("使用前备份恢复范围无效：" + path);
                string full = UnifiedInstallationTransaction.Resolve(root, DirectoryName + "/files/" + path);
                if (exists && (!File.Exists(full) || new FileInfo(full).Length != (int)length))
                    throw new IOException("使用前完整备份文件缺失或长度变化：" + path);
                if (!exists && (File.Exists(full) || Directory.Exists(full))) throw new IOException("不存在记录却存在备份内容：" + path);
                snapshot.Entries.Add(new Entry { Path = path, Exists = exists, Hash = hash, Length = (int)length, ReadOnly = readOnly });
            }
            return snapshot;
        }

        private bool KnownCurrent(string path, byte[] bytes, Dictionary<string, object> state,
            ZeusApplicationService application, ref ModelCapabilityCatalog catalog)
        {
            string hash = Hash(bytes);
            foreach (string key in new[] { "managed_paths", "managed_files" })
            {
                object value; var entries = UnifiedInstallationTransaction.Map(state, key, true);
                if (entries.TryGetValue(path, out value))
                {
                    var item = value as Dictionary<string, object>;
                    if (item != null && UnifiedInstallationTransaction.GetString(item, "sha256") == hash &&
                        (hash != null || (item.ContainsKey("exists") && !UnifiedInstallationTransaction.GetBool(item, "exists")))) return true;
                }
            }
            if (bytes == null) return false;
            if (path == "Zeus.exe") return UnifiedExecutableCore.Inspect(bytes).Supported;
            string componentHash;
            if (UnifiedPayload.Shared.KnownHashes(path).Contains(hash) ||
                (UnifiedPayload.Shared.DDrawReferences().TryGetValue(path, out componentHash) && componentHash == hash)) return true;
            if (path.StartsWith("Model/", StringComparison.OrdinalIgnoreCase))
                try
                {
                    if (catalog == null) catalog = application.LoadModelCapabilities();
                    var capabilities = catalog.Capabilities.Where(item => String.Equals(item.ModelRelativePath, path, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (capabilities.Length == 0) return false;
                    var baseline = new List<KeyValuePair<ModelValidationCapability, int>>();
                    foreach (var item in capabilities)
                    {
                        int actual = ModelTextDocument.ReadInteger(bytes, item);
                        if (!item.IsValueAllowed(actual)) return false;
                        if (actual != item.BaselineValue) baseline.Add(new KeyValuePair<ModelValidationCapability, int>(item, item.BaselineValue));
                    }
                    return Hash(ModelTextDocument.ReplaceIntegers(bytes, baseline)) == capabilities[0].BaselineModelSha256;
                }
                catch (InvalidDataException) { return false; }
            return false;
        }

        internal static string[] ManagedPaths()
        { return (string[])managedPaths.Value.Clone(); }
        private static string[] BuildManagedPaths()
        {
            return UnifiedPayload.Shared.ManagedTargetPaths.Concat(ModelFieldSchema.LoadEmbedded().Entries.Select(item => item.ModelRelativePath))
                .Concat(new[] { "Zeus.exe", "Zeus.inf" }).Select(UnifiedInstallationTransaction.SafeRelative)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        private static bool LegacyHistory(string root)
        {
            foreach (string relative in new[] { UnifiedInstallationTransaction.StateFile, UnifiedInstallationTransaction.InitialFile,
                UnifiedInstallationTransaction.StateDirectory + "/initial", UnifiedInstallationTransaction.StateDirectory + "/transactions" })
            {
                string full = UnifiedInstallationTransaction.Resolve(root, relative);
                if (File.Exists(full) || Directory.Exists(full)) return true;
            }
            return false;
        }
        private static Dictionary<string, object> ParseDocument(byte[] bytes, string description)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024, RecursionLimit = 128 };
            var document = serializer.DeserializeObject(new UTF8Encoding(false, true).GetString(bytes)) as Dictionary<string, object>;
            if (document == null) throw new InvalidDataException(description + "格式无效。");
            return document;
        }
        private static string Describe(Snapshot snapshot)
        { return "还原使用前状态。记录起始时间：" + snapshot.RecordedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + Environment.NewLine + HistoryNote; }
        private void Capture(UnifiedInstallPlan plan, string path, byte[] bytes)
        { plan.Captured[path] = new UnifiedCapturedFile { Hash = Hash(bytes), Length = bytes == null ? 0 : bytes.Length,
            ReadOnly = UnifiedInstallationTransaction.IsReadOnly(UnifiedInstallationTransaction.Resolve(root, path)) }; }
        private byte[] Read(string path) { return UnifiedInstallationTransaction.Read(root, path); }
        private static string Hash(byte[] bytes) { return UnifiedInstallationTransaction.Hash(bytes); }
        private static ReadOnlyCollection<string> ReadOnly(IEnumerable<string> values) { return new ReadOnlyCollection<string>(values.ToList()); }
        private static void Fault(string name, string path) { var fault = FaultForTesting; if (fault != null) fault(name, path); }
    }
}
