using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    /// <summary>One durable, compare-before-write boundary for resource and modification commits.</summary>
    public static class UnifiedInstallationTransaction
    {
        internal const string StateDirectory = ".zeus-mod-installer";
        internal const string StateFile = StateDirectory + "/state.json";
        internal const string InitialFile = StateDirectory + "/initial-backup.json";
        internal static Action<string, string> FaultForTesting;

        public static bool NeedsRecovery(string root)
        {
            try { return Pending(root).Count != 0; }
            catch { return true; }
        }

        internal static UnifiedOperationResult Apply(string root, UnifiedInstallPlan plan)
        {
            try
            {
                using (GameTransactionLock.Acquire(root))
                {
                    RequireStopped(root, new WindowsGameProcessInspector());
                    if (Pending(root).Count != 0) throw new IOException("必须先恢复未完成事务。");
                    ValidateCaptured(root, plan.Captured);
                    if (plan.Files.Count == 0 && !plan.StateChanged)
                        return Result(true, "目标已符合预览；没有写入。");
                    List<string> cleanupWarnings = Execute(root, plan.Files.Values.ToList(), plan.StateChanged ? plan.NextState : null, plan.CaptureInitial,
                        plan.ConfigBackup, new PhysicalModelFileOperations(), new WindowsGameProcessInspector(), false, () => ValidatePlanResult(root, plan),
                        plan.Operation == null || !plan.Operation.StartsWith("restore_", StringComparison.Ordinal));
                    return Result(true, "全部变更已提交并核对；首次备份及恢复语义已保留。" + (cleanupWarnings.Count == 0 ? "" : Environment.NewLine + String.Join(Environment.NewLine, cleanupWarnings.ToArray())));
                }
            }
            catch (Exception error) { return Result(false, "操作未完成：" + error.Message); }
        }

        /// <summary>Existing Model/EXE callers share the durable transaction and first-use backup policy.</summary>
        public static GameFileTransactionResult ApplyExisting(string root, string operation,
            IEnumerable<GameFileChangeSnapshot> changes, IModelFileOperations files, IGameProcessInspector processes)
        {
            return ApplyExisting(root, operation, changes, files, processes, true);
        }

        internal static GameFileTransactionResult ApplyExisting(string root, string operation,
            IEnumerable<GameFileChangeSnapshot> changes, IModelFileOperations files, IGameProcessInspector processes,
            bool captureBeforeUse)
        {
            List<string> changed = new List<string>(), restored = new List<string>(), residual = new List<string>();
            bool succeeded = false, matches = false;
            string message;
            List<UnifiedFileTransition> transitions = new List<UnifiedFileTransition>();
            try
            {
                if (String.IsNullOrWhiteSpace(operation) || changes == null || files == null || processes == null)
                    throw new ArgumentException("事务参数无效。");
                using (GameTransactionLock.Acquire(root))
                {
                    RequireStopped(root, processes);
                    if (Pending(root).Count != 0) throw new IOException("必须先恢复未完成事务。");
                    HashSet<string> unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    Dictionary<string, byte[]> requested = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                    foreach (GameFileChangeSnapshot change in changes)
                    {
                        if (change == null) throw new InvalidDataException("事务包含空文件项。");
                        string relative = SafeRelative(change.RelativePath);
                        if (relative.StartsWith(StateDirectory + "/", StringComparison.OrdinalIgnoreCase) || !unique.Add(relative))
                            throw new InvalidDataException("事务含保留路径或重复路径。");
                        string path = Resolve(root, relative);
                        if (unique.Count > 1000) throw new InvalidDataException("单次事务文件数超出上限。");
                        requested.Add(relative, change.InputBytes);
                        if (Hash(change.InputBytes) == Hash(change.OutputBytes)) continue;
                        bool readOnly = IsReadOnly(path);
                        transitions.Add(new UnifiedFileTransition { Path = relative,
                            Before = (byte[])change.InputBytes.Clone(), After = (byte[])change.OutputBytes.Clone(),
                            BeforeReadOnly = readOnly, AfterReadOnly = readOnly, Category = "modification" });
                    }
                    transitions = transitions.OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase).ToList();
                    foreach (KeyValuePair<string, byte[]> item in requested)
                        if (Hash(ReadTarget(root, item.Key, files)) != Hash(item.Value)) throw new IOException("预览后目标文件发生变化：" + item.Key);
                    List<string> cleanupWarnings = Execute(root, transitions, null, false, null, files, processes, true, null,
                        captureBeforeUse);
                    changed.AddRange(transitions.Select(item => item.Path));
                    residual.AddRange(cleanupWarnings);
                    succeeded = matches = true;
                    message = transitions.Count == 0 ? "没有文件差异；没有写入。" : "修改已提交，所有文件均已通过指纹复核。";
                    if (cleanupWarnings.Count != 0) message += Environment.NewLine + String.Join(Environment.NewLine, cleanupWarnings.ToArray());
                }
            }
            catch (Exception error)
            {
                foreach (UnifiedFileTransition item in transitions)
                    try
                    {
                        if (Hash(ReadTarget(root, item.Path, files)) != Hash(item.Before) || IsReadOnly(Resolve(root, item.Path)) != item.BeforeReadOnly)
                            residual.Add(item.Path + "（状态未恢复）");
                        else restored.Add(item.Path);
                    }
                    catch (Exception verifyError) { residual.Add(item.Path + "（" + verifyError.Message + "）"); }
                matches = residual.Count == 0;
                message = "提交失败；" + (matches ? "目标保持或已恢复到操作前状态。" : "目标状态需要检查。") + "原因：" + error.Message;
            }
            return new GameFileTransactionResult(succeeded, matches, message, changed, restored, residual);
        }

        public static UnifiedOperationResult Recover(string root)
        {
            try
            {
                using (GameTransactionLock.Acquire(root))
                {
                    RequireStopped(root, new WindowsGameProcessInspector());
                    List<string> pending = Pending(root);
                    // Validate all pending journals and snapshots before changing any live bytes.
                    List<Recovery> recoveries = pending.Select(path => LoadRecovery(root, path, new PhysicalModelFileOperations())).ToList();
                    foreach (Recovery recovery in recoveries) RecoverOne(root, recovery, new PhysicalModelFileOperations(), new WindowsGameProcessInspector());
                    return Result(true, pending.Count == 0 ? "没有需要恢复的未完成事务。" : "已恢复未完成事务；未知外部文件未覆盖。");
                }
            }
            catch (Exception error) { return Result(false, "事务恢复停止：" + error.Message); }
        }

        private static List<string> Execute(string root, List<UnifiedFileTransition> changes,
            Dictionary<string, object> nextState, bool captureInitial, byte[] configBackup,
            IModelFileOperations files, IGameProcessInspector processes, bool transient, Action verifyTarget, bool captureBeforeUse)
        {
            BackgroundOperationScope.DemandWrite();
            if (changes.Count == 0 && nextState == null) return new List<string>();
            BackgroundOperationScope.Stage("正在复核目标并准备恢复快照…");
            changes = changes.OrderBy(item => item.Path, StringComparer.OrdinalIgnoreCase).ToList();
            ValidateOperationPaths(root, changes, captureInitial, configBackup);
            foreach (UnifiedFileTransition item in changes)
                if (Hash(ReadTarget(root, item.Path, files)) != Hash(item.Before) || IsReadOnly(Resolve(root, item.Path)) != item.BeforeReadOnly)
                    throw new IOException("预览后目标字节或只读属性已变化：" + item.Path);
            long required = 1048576;
            foreach (UnifiedFileTransition item in changes)
                checked { required += (item.Before == null ? 0 : item.Before.LongLength * (captureInitial ? 2 : 1)) + (item.After == null ? 0 : item.After.LongLength); }
            DriveInfo drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root)));
            if (drive.AvailableFreeSpace < required) throw new IOException("可用空间不足；需要约 " + required.ToString(CultureInfo.InvariantCulture) + " 字节用于快照和提交。");
            if (captureBeforeUse && changes.Count != 0)
                BeforeUseSnapshotService.EnsureBeforeWrite(root, changes, required);
            string id = Guid.NewGuid().ToString("N");
            string prefix = StateDirectory + "/transactions/" + id;
            string journalName = prefix + "/journal.json";
            byte[] previousState = Read(root, StateFile);
            if (previousState != null) WriteAtomic(root, prefix + "/previous-state.json", previousState, false);
            List<object> paths = new List<object>();
            foreach (UnifiedFileTransition item in changes)
            {
                if (item.Before != null) WriteAtomic(root, prefix + "/snapshots/" + item.Path, item.Before, false);
                paths.Add(new Dictionary<string, object> {
                    {"path", item.Path}, {"snapshot", item.Before == null ? null : item.Path},
                    {"previous_exists", item.Before != null}, {"previous_sha256", Hash(item.Before)},
                    {"previous_read_only", item.BeforeReadOnly}, {"target_exists", item.After != null},
                    {"target_sha256", Hash(item.After)}, {"target_read_only", item.AfterReadOnly},
                    {"category", item.Category}, {"temp_name", TemporaryName(item.Path, id)} });
            }
            byte[] nextStateBytes = null;
            if (nextState != null)
            {
                nextState["last_transaction"] = id;
                nextStateBytes = JsonBytes(nextState);
            }
            Dictionary<string, object> journal = new Dictionary<string, object> {
                {"version", 1}, {"installer_version", "0.2-beta"}, {"transaction_id", id},
                {"status", "prepared"}, {"created_at", UnixTime()}, {"paths", paths.ToArray()},
                {"completed_paths", new object[0]}, {"in_flight", null},
                {"previous_state_exists", previousState != null}, {"previous_state_sha256", Hash(previousState)},
                {"target_state_sha256", Hash(nextStateBytes)}, {"preserve_state", nextState == null}, {"transient", transient} };
            WriteJson(root, journalName, journal);
            try
            {
                if (captureInitial) SaveInitial(root, changes);
                if (configBackup != null)
                {
                    string name = StateDirectory + "/ddraw-config-backups/" + Hash(configBackup) + ".ini";
                    byte[] existing = Read(root, name);
                    if (existing != null && Hash(existing) != Hash(configBackup)) throw new IOException("已存在的 cnc-ddraw 配置备份损坏。");
                    if (existing == null) WriteAtomic(root, name, configBackup, false);
                }
                Fault("journal_prepared", null);
                journal["status"] = "applying";
                WriteJson(root, journalName, journal);
                List<string> completed = new List<string>();
                foreach (UnifiedFileTransition item in changes)
                {
                    BackgroundOperationScope.Stage("正在写入第 " + (completed.Count + 1) + "/" + changes.Count + " 个文件…");
                    RequireStopped(root, processes);
                    journal["in_flight"] = item.Path;
                    WriteJson(root, journalName, journal);
                    ReplaceKnown(root, item.Path, item.Before, item.After, item.BeforeReadOnly, item.AfterReadOnly,
                        TemporaryName(item.Path, id), files, true, transient || item.Category == "modification");
                    completed.Add(item.Path);
                    journal["completed_paths"] = completed.ToArray();
                    journal["in_flight"] = null;
                    WriteJson(root, journalName, journal);
                    Fault("after_write", item.Path);
                }
                BackgroundOperationScope.Stage("正在核对写入结果…");
                foreach (UnifiedFileTransition item in changes)
                    if (Hash(ReadTarget(root, item.Path, files)) != Hash(item.After) || (item.After != null && IsReadOnly(Resolve(root, item.Path)) != item.AfterReadOnly))
                        throw new IOException("提交后完整核对发现外部变化：" + item.Path);
                if (verifyTarget != null) verifyTarget();
                journal["status"] = "files_written";
                WriteJson(root, journalName, journal);
                Fault("before_state_write", null);
                if (nextStateBytes != null)
                {
                    if (Hash(Read(root, StateFile)) != Hash(previousState)) throw new IOException("安装状态记录被外部修改；未覆盖。");
                    WriteAtomic(root, StateFile, nextStateBytes, true);
                }
                Fault("after_state_write", null);
                journal["status"] = "committed";
                WriteJson(root, journalName, journal);
                List<string> cleanupWarnings = new List<string>();
                if (transient)
                    try { CleanupOwnedTransaction(root, prefix, journal); }
                    catch (Exception cleanupError) { cleanupWarnings.Add("修改已提交；临时事务清理失败，保留恢复材料：" + cleanupError.Message); }
                else
                    try { CleanupTerminal(root, cleanupWarnings); }
                    catch (Exception cleanupError) { cleanupWarnings.Add("变更已提交；历史事务清理已停止并保留材料：" + cleanupError.Message); }
                return cleanupWarnings;
            }
            catch (Exception error)
            {
                try
                {
                    RecoverOne(root, LoadRecovery(root, journalName, files), files, processes);
                    throw new IOException("已恢复操作前状态。" + error.Message, error);
                }
                catch (IOException recoveryError)
                {
                    if (recoveryError.InnerException == error) throw;
                    if (transient) RecoverKnownModificationFiles(root, changes, journalName, journal, files, processes);
                    throw new IOException("提交中断，保留事务快照供恢复。原因为：" + error.Message + "；恢复：" + recoveryError.Message, recoveryError);
                }
                catch (Exception recoveryError)
                {
                    if (transient) RecoverKnownModificationFiles(root, changes, journalName, journal, files, processes);
                    throw new IOException("提交中断，保留事务快照供恢复。原因为：" + error.Message + "；恢复：" + recoveryError.Message, recoveryError);
                }
            }
        }

        private static void RecoverKnownModificationFiles(string root, IList<UnifiedFileTransition> changes,
            string journalName, Dictionary<string, object> journal, IModelFileOperations files, IGameProcessInspector processes)
        {
            // Preserve the modifier's best-effort recovery semantics: recover known outputs even
            // when another target has external bytes. The unresolved journal remains for inspection.
            foreach (UnifiedFileTransition item in changes.Reverse())
                try
                {
                    RequireStopped(root, processes);
                    byte[] current = ReadTarget(root, item.Path, files);
                    if (Hash(current) != Hash(item.Before) && Hash(current) != Hash(item.After)) continue;
                    ReplaceKnown(root, item.Path, current, item.Before, IsReadOnly(Resolve(root, item.Path)), item.BeforeReadOnly,
                        "." + Path.GetFileName(item.Path) + "." + Guid.NewGuid().ToString("N") + ".recovery-tmp", files, false, true);
                }
                catch { /* One rejected recovery must not overwrite that file or block other known outputs. */ }
        }

        private sealed class Recovery
        {
            internal string JournalName;
            internal Dictionary<string, object> Journal;
            internal List<UnifiedFileTransition> Files = new List<UnifiedFileTransition>();
            internal readonly Dictionary<string, string> TempHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            internal byte[] PreviousState;
            internal string StateAtValidation;
        }

        private static Recovery LoadRecovery(string root, string journalName, IModelFileOperations files)
        {
            Dictionary<string, object> journal = ReadDocument(root, journalName, false);
            ValidateVersion(journal);
            string id = GetString(journal, "transaction_id");
            string prefix = StateDirectory + "/transactions/" + id;
            if (!IsHex(id, 32) || journalName != prefix + "/journal.json") throw new InvalidDataException("事务 ID 与目录名不一致。");
            string status = GetString(journal, "status");
            if (!new[] { "prepared", "applying", "files_written", "committed", "rolled_back" }.Contains(status))
                throw new InvalidDataException("未知事务状态。");
            object rawPaths;
            if (!journal.TryGetValue("paths", out rawPaths) || !(rawPaths is IEnumerable) || rawPaths is string || rawPaths is IDictionary)
                throw new InvalidDataException("事务 paths 不是数组。");
            Recovery recovery = new Recovery { JournalName = journalName, Journal = journal };
            HashSet<string> unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object raw in (IEnumerable)rawPaths)
            {
                Dictionary<string, object> item = raw as Dictionary<string, object>;
                if (item == null) throw new InvalidDataException("事务文件条目不是对象。");
                string relative = SafeRelative(GetString(item, "path"));
                if (!unique.Add(relative) || relative.StartsWith(StateDirectory + "/", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("事务包含重复或保留目标。");
                bool previousExists = GetBool(item, "previous_exists"), targetExists = GetBool(item, "target_exists");
                string beforeHash = OptionalHash(item, "previous_sha256", previousExists);
                string afterHash = OptionalHash(item, "target_sha256", targetExists);
                bool beforeReadOnly = OptionalBool(item, "previous_read_only", IsReadOnly(Resolve(root, relative)));
                bool afterReadOnly = OptionalBool(item, "target_read_only", false);
                if ((!previousExists && beforeReadOnly) || (!targetExists && afterReadOnly)) throw new InvalidDataException("不存在的文件不能为只读。");
                if (GetString(item, "temp_name") != TemporaryName(relative, id)) throw new InvalidDataException("事务临时文件名不匹配。");
                string snapshot = GetString(item, "snapshot");
                if ((previousExists && snapshot != relative) || (!previousExists && snapshot != null)) throw new InvalidDataException("事务快照路径不匹配。");
                byte[] before = previousExists ? Read(root, prefix + "/snapshots/" + relative) : null;
                if (Hash(before) != beforeHash) throw new IOException("回滚快照损坏或缺失：" + relative);
                byte[] current = ReadTarget(root, relative, files);
                if (Hash(current) != beforeHash && Hash(current) != afterHash) throw new IOException("中断后出现未知外部字节，未覆盖：" + relative);
                string tempRelative = ParentRelative(relative) + TemporaryName(relative, id);
                byte[] temporary = ReadTarget(root, tempRelative, files);
                if (temporary != null && Hash(temporary) != afterHash) throw new IOException("事务临时路径出现未知外部字节：" + tempRelative);
                recovery.TempHashes.Add(relative, afterHash);
                recovery.Files.Add(new UnifiedFileTransition { Path = relative, Before = current, After = before,
                    BeforeReadOnly = IsReadOnly(Resolve(root, relative)), AfterReadOnly = beforeReadOnly, Category = GetString(item, "category") });
            }
            if (!OptionalBool(journal, "preserve_state", false))
            {
                bool previousStateExists = GetBool(journal, "previous_state_exists");
                recovery.PreviousState = previousStateExists ? Read(root, prefix + "/previous-state.json") : null;
                if (previousStateExists && recovery.PreviousState == null) throw new IOException("事务原状态快照缺失。");
                object priorHash;
                if (journal.TryGetValue("previous_state_sha256", out priorHash) && Hash(recovery.PreviousState) != (priorHash as string))
                    throw new IOException("事务原状态快照哈希不符。");
                byte[] stateNow = Read(root, StateFile);
                recovery.StateAtValidation = Hash(stateNow);
                string targetHash = GetString(journal, "target_state_sha256");
                if (targetHash != null && !IsHex(targetHash, 64)) throw new InvalidDataException("事务目标状态哈希无效。");
                if (Hash(stateNow) != Hash(recovery.PreviousState) && (targetHash == null || Hash(stateNow) != targetHash))
                    throw new IOException("安装状态记录不同于可证明的事务前后字节，保留当前记录并停止恢复。旧日志缺少目标状态哈希时需人工检查。");
            }
            return recovery;
        }

        private static void RecoverOne(string root, Recovery recovery, IModelFileOperations files, IGameProcessInspector processes)
        {
            string status = GetString(recovery.Journal, "status");
            if (status == "committed" || status == "rolled_back") return;
            string id = GetString(recovery.Journal, "transaction_id");
            foreach (UnifiedFileTransition item in recovery.Files.AsEnumerable().Reverse())
            {
                RequireStopped(root, processes);
                ReplaceKnown(root, item.Path, item.Before, item.After, item.BeforeReadOnly, item.AfterReadOnly,
                    "." + Path.GetFileName(item.Path) + "." + id + ".recovery-tmp", files, false,
                    OptionalBool(recovery.Journal, "transient", false) || item.Category == "modification");
                string temp = ParentRelative(item.Path) + TemporaryName(item.Path, id);
                Fault("before_recovery_temp_cleanup", item.Path);
                byte[] staged = ReadTarget(root, temp, files);
                if (staged != null) DeleteTargetKnown(root, temp, recovery.TempHashes[item.Path], files);
            }
            foreach (UnifiedFileTransition item in recovery.Files)
                if (Hash(ReadTarget(root, item.Path, files)) != Hash(item.After) || (item.After != null && IsReadOnly(Resolve(root, item.Path)) != item.AfterReadOnly))
                    throw new IOException("恢复完成复核发现外部变化：" + item.Path);
            if (!OptionalBool(recovery.Journal, "preserve_state", false))
            {
                if (Hash(Read(root, StateFile)) != recovery.StateAtValidation) throw new IOException("恢复前状态记录再次发生外部变化；未覆盖。");
                if (recovery.PreviousState == null) DeleteKnown(root, StateFile, recovery.StateAtValidation);
                else WriteAtomic(root, StateFile, recovery.PreviousState, true);
            }
            recovery.Journal["status"] = "rolled_back";
            recovery.Journal["in_flight"] = null;
            WriteJson(root, recovery.JournalName, recovery.Journal);
            if (OptionalBool(recovery.Journal, "transient", false))
                CleanupOwnedTransaction(root, StateDirectory + "/transactions/" + id, recovery.Journal);
        }

        private static void ReplaceKnown(string root, string relative, byte[] before, byte[] after,
            bool beforeReadOnly, bool afterReadOnly, string temporaryName, IModelFileOperations files, bool allowFault,
            bool requireExclusiveWrite)
        {
            string path = Resolve(root, relative);
            if (Hash(ReadTarget(root, relative, files)) != Hash(before) || IsReadOnly(path) != beforeReadOnly)
                throw new IOException("提交前目标字节或只读属性变化，已停止：" + relative);
            if (Hash(before) == Hash(after))
            { if (after != null) SetReadOnly(path, afterReadOnly); return; }
            string stageRelative = ParentRelative(relative) + temporaryName;
            string stage = Resolve(root, stageRelative);
            if (files.FileExists(stage) || Directory.Exists(stage)) throw new IOException("事务临时文件已存在：" + stageRelative);
            try
            {
                if (after != null)
                {
                    if (files is PhysicalModelFileOperations) WriteAtomic(root, stageRelative, after, false);
                    else
                    {
                        files.WriteAllBytes(stage, after);
                        if (Hash(ReadTarget(root, stageRelative, files)) != Hash(after)) throw new IOException("临时写入核验失败：" + relative);
                    }
                }
                if (Hash(ReadTarget(root, relative, files)) != Hash(before) || IsReadOnly(path) != beforeReadOnly)
                    throw new IOException("替换前目标发生外部变化：" + relative);
                if (before != null) SetReadOnly(path, false);
                if (allowFault) Fault("readonly_cleared", relative);
                if (Hash(ReadTarget(root, relative, files)) != Hash(before)) throw new IOException("写入前目标发生外部变化：" + relative);
                if (after == null)
                {
                    if (before != null) files.DeleteFile(path);
                }
                else if (before == null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.Move(stage, path);
                }
                else if (files is PhysicalModelFileOperations && !requireExclusiveWrite)
                {
                    // Preserve the installer's same-volume atomic replacement behavior.
                    File.Replace(stage, path, null);
                }
                else if (!files.ReplaceContentsIfUnchanged(path, Hash(before), stage, before))
                    throw new IOException("独占替换复核发现外部变化：" + relative);
                if (after != null) SetReadOnly(path, afterReadOnly);
                if (Hash(ReadTarget(root, relative, files)) != Hash(after)) throw new IOException("写入后哈希不符：" + relative);
            }
            finally
            {
                // A failed read-only clear must also be recoverable when bytes did not change.
                if (Hash(ReadTarget(root, relative, files)) == Hash(before) && before != null) SetReadOnly(path, beforeReadOnly);
                byte[] staged = ReadTarget(root, stageRelative, files);
                if (staged != null && Hash(staged) == Hash(after)) DeleteTargetKnown(root, stageRelative, Hash(after), files);
            }
        }

        private static void SaveInitial(string root, IList<UnifiedFileTransition> changes)
        {
            Dictionary<string, object> manifest = ReadDocument(root, InitialFile, true);
            if (manifest.Count == 0) manifest = new Dictionary<string, object> { { "version", 1 }, { "installer_version", "0.2-beta" }, { "files", new Dictionary<string, object>() } };
            ValidateVersion(manifest);
            Dictionary<string, object> entries = Map(manifest, "files", false);
            foreach (UnifiedFileTransition item in changes)
            {
                // Mixed UI commits include Model edits in the transaction rollback,
                // but they remain outside the installer's persistent initial snapshot.
                if (item.Category == "modification") continue;
                object existing;
                if (entries.TryGetValue(item.Path, out existing))
                {
                    Dictionary<string, object> entry = existing as Dictionary<string, object>;
                    if (entry == null) throw new InvalidDataException("首次备份条目无效。");
                    bool exists = GetBool(entry, "exists");
                    string digest = OptionalHash(entry, "sha256", exists);
                    if (exists && Hash(Read(root, StateDirectory + "/initial/files/" + item.Path)) != digest)
                        throw new IOException("首次备份损坏，拒绝继续：" + item.Path);
                    if (item.Category == "game-config" && GetString(entry, "restore_scope") != null && GetString(entry, "restore_scope") != "game-resolution-selection")
                        throw new IOException("首次配置备份缺少字段恢复范围，拒绝修改。");
                    continue;
                }
                Dictionary<string, object> newEntry = new Dictionary<string, object> { { "exists", item.Before != null }, { "read_only", item.BeforeReadOnly } };
                if (item.Category == "game-config") newEntry["restore_scope"] = "game-resolution-selection";
                if (item.Before != null)
                {
                    string backup = StateDirectory + "/initial/files/" + item.Path;
                    byte[] old = Read(root, backup);
                    if (old != null && Hash(old) != Hash(item.Before)) throw new IOException("首次备份存在不同的未记账字节：" + item.Path);
                    if (old == null) WriteAtomic(root, backup, item.Before, false);
                    newEntry["sha256"] = Hash(item.Before);
                }
                entries[item.Path] = newEntry;
                manifest["updated_at"] = UnixTime();
                WriteJson(root, InitialFile, manifest);
            }
        }

        internal static List<string> Pending(string root)
        {
            string tx = Resolve(root, StateDirectory + "/transactions");
            if (File.Exists(tx)) throw new InvalidDataException("transactions 不是目录。");
            List<string> result = new List<string>();
            if (!Directory.Exists(tx)) return result;
            foreach (string directory in Directory.GetFileSystemEntries(tx).OrderBy(item => item, StringComparer.Ordinal))
            {
                EnsureSafe(directory);
                if (!Directory.Exists(directory)) continue;
                string id = Path.GetFileName(directory);
                string relative = StateDirectory + "/transactions/" + id + "/journal.json";
                if (!IsHex(id, 32))
                {
                    if (File.Exists(Path.Combine(directory, "journal.json"))) throw new InvalidDataException("存在未知事务目录：" + id);
                    continue;
                }
                if (!File.Exists(Resolve(root, relative))) continue;
                Dictionary<string, object> journal = ReadDocument(root, relative, false);
                ValidateVersion(journal);
                if (GetString(journal, "transaction_id") != id) throw new InvalidDataException("事务 ID 不匹配。");
                string status = GetString(journal, "status");
                if (!new[] { "prepared", "applying", "files_written", "committed", "rolled_back" }.Contains(status)) throw new InvalidDataException("未知事务状态。");
                if (status != "committed" && status != "rolled_back") result.Add(relative);
            }
            return result;
        }

        private static void CleanupOwnedTransaction(string root, string prefix, Dictionary<string, object> journal)
        {
            HashSet<string> allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { prefix + "/journal.json", prefix + "/previous-state.json" };
            Dictionary<string, string> expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (object raw in (IEnumerable)journal["paths"])
            {
                Dictionary<string, object> item = (Dictionary<string, object>)raw;
                if (GetBool(item, "previous_exists"))
                {
                    string snapshot = prefix + "/snapshots/" + SafeRelative(GetString(item, "path"));
                    allowed.Add(snapshot);
                    expected[snapshot] = OptionalHash(item, "previous_sha256", true);
                }
            }
            if (journal.ContainsKey("previous_state_sha256") && GetBool(journal, "previous_state_exists")) expected[prefix + "/previous-state.json"] = GetString(journal, "previous_state_sha256");
            string full = Resolve(root, prefix);
            List<string> actual = new List<string>();
            CollectRegularFiles(full, actual);
            Dictionary<string, string> captured = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in actual)
            {
                string relative = prefix + path.Substring(full.Length).Replace('\\', '/');
                if (!allowed.Contains(relative)) throw new IOException("事务目录含未知文件；保留临时恢复材料：" + relative);
                captured[relative] = Hash(Read(root, relative));
            }
            foreach (KeyValuePair<string, string> item in expected)
                if (!captured.ContainsKey(item.Key) || captured[item.Key] != item.Value) throw new IOException("事务快照缺失或已变化；保留材料：" + item.Key);
            foreach (KeyValuePair<string, string> item in captured) if (Hash(Read(root, item.Key)) != item.Value) throw new IOException("事务清理前身份变化。");
            foreach (KeyValuePair<string, string> item in captured) DeleteKnown(root, item.Key, item.Value);
            RemoveEmpty(full);
        }

        private static void CleanupTerminal(string root, List<string> warnings)
        {
            string directory = Resolve(root, StateDirectory + "/transactions");
            if (!Directory.Exists(directory)) return;
            List<KeyValuePair<string, Dictionary<string, object>>> terminal = new List<KeyValuePair<string, Dictionary<string, object>>>();
            foreach (string child in Directory.GetDirectories(directory))
            {
                EnsureSafe(child);
                string id = Path.GetFileName(child);
                if (!IsHex(id, 32)) continue;
                string path = StateDirectory + "/transactions/" + id + "/journal.json";
                try
                {
                    Dictionary<string, object> journal = ReadDocument(root, path, false);
                    ValidateVersion(journal);
                    if (GetString(journal, "transaction_id") != id) continue;
                    string status = GetString(journal, "status");
                    if (status == "committed" || status == "rolled_back") terminal.Add(new KeyValuePair<string, Dictionary<string, object>>(StateDirectory + "/transactions/" + id, journal));
                }
                catch { /* Unknown historical records stay untouched. */ }
            }
            foreach (KeyValuePair<string, Dictionary<string, object>> item in terminal.OrderByDescending(pair => JournalTime(pair.Value)).ThenByDescending(pair => pair.Key, StringComparer.Ordinal).Skip(3))
                try { CleanupOwnedTransaction(root, item.Key, item.Value); }
                catch (Exception error) { warnings.Add("旧事务超出三次保留但身份无法安全清理，已保留：" + error.Message); }
        }

        private static long JournalTime(Dictionary<string, object> journal)
        { object raw; return journal.TryGetValue("created_at", out raw) && (raw is int || raw is long) ? Convert.ToInt64(raw, CultureInfo.InvariantCulture) : 0; }

        private static void CollectRegularFiles(string directory, List<string> result)
        {
            EnsureSafe(directory);
            if (!Directory.Exists(directory)) return;
            foreach (string entry in Directory.GetFileSystemEntries(directory))
            { EnsureSafe(entry); if (Directory.Exists(entry)) CollectRegularFiles(entry, result); else result.Add(entry); }
        }

        private static void RemoveEmpty(string directory)
        {
            EnsureSafe(directory);
            if (!Directory.Exists(directory)) return;
            foreach (string child in Directory.GetDirectories(directory)) RemoveEmpty(child);
            if (Directory.GetFileSystemEntries(directory).Length == 0) Directory.Delete(directory);
        }

        internal static void ValidateCaptured(string root, Dictionary<string, UnifiedCapturedFile> captured)
        {
            foreach (KeyValuePair<string, UnifiedCapturedFile> item in captured)
                if (Hash(Read(root, item.Key)) != item.Value.Hash || IsReadOnly(Resolve(root, item.Key)) != item.Value.ReadOnly)
                    throw new IOException("预览已过期；字节或只读属性变化：" + item.Key);
        }

        internal static void ValidateOperationPaths(string root, IEnumerable<UnifiedFileTransition> changes, bool initial, byte[] configBackup)
        {
            if (Path.DirectorySeparatorChar != '\\') return;
            string id = new string('0', 32), prefix = StateDirectory + "/transactions/" + id;
            List<string> metadata = new List<string> { StateFile, prefix + "/journal.json", prefix + "/previous-state.json" };
            if (initial) metadata.Add(InitialFile);
            if (configBackup != null) metadata.Add(StateDirectory + "/ddraw-config-backups/" + Hash(configBackup) + ".ini");
            List<string> direct = new List<string>();
            foreach (UnifiedFileTransition item in changes)
            {
                direct.Add(item.Path);
                direct.Add(ParentRelative(item.Path) + TemporaryName(item.Path, id));
                direct.Add(ParentRelative(item.Path) + "." + Path.GetFileName(item.Path) + "." + id + ".recovery-tmp");
                if (item.Before != null)
                {
                    metadata.Add(prefix + "/snapshots/" + item.Path);
                    if (initial) metadata.Add(StateDirectory + "/initial/files/" + item.Path);
                }
            }
            foreach (string relative in metadata.Concat(direct))
                try
                {
                    string path = Resolve(root, relative);
                    if (path.Length >= 260 || Path.GetDirectoryName(path).Length >= 248)
                        throw new PathTooLongException();
                    if (metadata.Contains(relative) && Path.Combine(Path.GetDirectoryName(path), "." + id + ".tmp").Length >= 260)
                        throw new PathTooLongException();
                }
                catch (PathTooLongException)
                { throw new IOException("游戏目录层级过深，无法安全建立备份、事务日志或临时文件；请将离线目标移至较短路径后重新预览。超长路径：" + relative); }
        }

        private static void ValidatePlanResult(string root, UnifiedInstallPlan plan)
        {
            foreach (KeyValuePair<string, UnifiedCapturedFile> captured in plan.Captured)
            {
                if (captured.Key.StartsWith(StateDirectory + "/", StringComparison.OrdinalIgnoreCase)) continue;
                UnifiedFileTransition transition;
                bool changed = plan.Files.TryGetValue(captured.Key, out transition);
                string expectedHash = changed ? Hash(transition.After) : captured.Value.Hash;
                bool expectedReadOnly = changed ? transition.AfterReadOnly : captured.Value.ReadOnly;
                if (Hash(Read(root, captured.Key)) != expectedHash || IsReadOnly(Resolve(root, captured.Key)) != expectedReadOnly)
                    throw new IOException("目标组合复核发现未修改文件或最终输出的外部变化：" + captured.Key);
            }
        }

        internal static byte[] Read(string root, string relative)
        {
            BackgroundOperationScope.Checkpoint();
            string path = Resolve(root, relative);
            if (Directory.Exists(path)) throw new IOException("预期文件路径实际为目录：" + relative);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        private static byte[] ReadTarget(string root, string relative, IModelFileOperations files)
        {
            BackgroundOperationScope.Checkpoint();
            string path = Resolve(root, relative);
            if (Directory.Exists(path)) throw new IOException("预期文件路径实际为目录：" + relative);
            return files.FileExists(path) ? files.ReadAllBytes(path) : null;
        }

        private static void DeleteTargetKnown(string root, string relative, string digest, IModelFileOperations files)
        {
            string path = Resolve(root, relative);
            if (Hash(ReadTarget(root, relative, files)) != digest) throw new IOException("删除前发现未知字节：" + relative);
            if (files.FileExists(path)) { SetReadOnly(path, false); files.DeleteFile(path); }
        }

        internal static string Resolve(string root, string relative)
        {
            root = GameTransactionLock.NormalizeRootPath(root);
            EnsureSafe(root);
            string path = Path.GetFullPath(Path.Combine(root, SafeRelative(relative).Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("路径逃逸游戏根目录。");
            EnsureSafe(path);
            return path;
        }

        internal static string SafeRelative(string relative)
        {
            if (String.IsNullOrWhiteSpace(relative)) throw new InvalidDataException("相对路径为空。");
            string value = relative.Replace('\\', '/');
            if (Path.IsPathRooted(value) || value.Contains(":") || value.IndexOf('\0') >= 0 || value.Split('/').Any(part => part.Length == 0 || part == "." || part == ".." || part.EndsWith(".") || part.EndsWith(" ")))
                throw new InvalidDataException("不安全的相对路径：" + relative);
            return value;
        }

        internal static void EnsureSafe(string path)
        {
            if (ExecutablePatchService.HasReparsePointInPath(path)) throw new InvalidDataException("路径含符号链接或重解析点：" + path);
        }

        internal static string Hash(byte[] bytes) { return bytes == null ? null : ModelEditService.Sha256(bytes); }
        internal static bool IsReadOnly(string path) { EnsureSafe(path); return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0; }
        private static void SetReadOnly(string path, bool value)
        {
            EnsureSafe(path);
            if (!File.Exists(path)) return;
            FileAttributes attributes = File.GetAttributes(path);
            File.SetAttributes(path, value ? attributes | FileAttributes.ReadOnly : attributes & ~FileAttributes.ReadOnly);
            if (IsReadOnly(path) != value) throw new IOException("无法恢复只读属性：" + path);
        }

        internal static Dictionary<string, object> ReadDocument(string root, string relative, bool optional)
        {
            byte[] bytes = Read(root, relative);
            if (bytes == null) { if (optional) return new Dictionary<string, object>(); throw new IOException("缺少记录：" + relative); }
            try
            {
                JavaScriptSerializer serializer = Serializer();
                Dictionary<string, object> document = serializer.DeserializeObject(new UTF8Encoding(false, true).GetString(bytes)) as Dictionary<string, object>;
                if (document == null) throw new InvalidDataException("JSON 根节点不是对象。");
                return document;
            }
            catch (Exception error) { throw new InvalidDataException("无法读取记录 " + relative + "：" + error.Message, error); }
        }
        internal static byte[] JsonBytes(object value) { return new UTF8Encoding(false).GetBytes(Serializer().Serialize(value)); }
        private static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 16777216, RecursionLimit = 128 }; }
        internal static void WriteJson(string root, string relative, object value) { WriteAtomic(root, relative, JsonBytes(value), true); }
        internal static void WriteAtomic(string root, string relative, byte[] bytes, bool replace)
        {
            BackgroundOperationScope.DemandWrite();
            string path = Resolve(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            EnsureSafe(Path.GetDirectoryName(path));
            string temp = Path.Combine(Path.GetDirectoryName(path), "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                EnsureSafe(temp);
                using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (Hash(File.ReadAllBytes(temp)) != Hash(bytes)) throw new IOException("临时文件哈希不符。");
                EnsureSafe(path);
                if (File.Exists(path)) { if (!replace) throw new IOException("拒绝覆盖已有文件：" + relative); File.Replace(temp, path, null); }
                else File.Move(temp, path);
                if (Hash(Read(root, relative)) != Hash(bytes)) throw new IOException("原子写入后哈希不符：" + relative);
            }
            finally { EnsureSafe(temp); if (File.Exists(temp) && Hash(File.ReadAllBytes(temp)) == Hash(bytes)) File.Delete(temp); }
        }
        private static void DeleteKnown(string root, string relative, string digest)
        {
            string path = Resolve(root, relative);
            if (Hash(Read(root, relative)) != digest) throw new IOException("删除前发现未知字节：" + relative);
            if (File.Exists(path)) { SetReadOnly(path, false); File.Delete(path); }
        }
        internal static Dictionary<string, object> Map(Dictionary<string, object> document, string name, bool optional)
        {
            object raw;
            if (!document.TryGetValue(name, out raw)) { if (optional) return new Dictionary<string, object>(); throw new InvalidDataException(name + " 缺失。"); }
            Dictionary<string, object> map = raw as Dictionary<string, object>;
            if (map == null) throw new InvalidDataException(name + " 不是对象。");
            return map;
        }
        internal static string GetString(Dictionary<string, object> document, string name)
        {
            object raw;
            if (!document.TryGetValue(name, out raw) || raw == null) return null;
            if (!(raw is string)) throw new InvalidDataException(name + " 不是字符串。");
            return (string)raw;
        }
        internal static bool GetBool(Dictionary<string, object> document, string name)
        { object raw; if (!document.TryGetValue(name, out raw) || !(raw is bool)) throw new InvalidDataException(name + " 不是布尔值。"); return (bool)raw; }
        internal static bool OptionalBool(Dictionary<string, object> document, string name, bool fallback)
        { return document.ContainsKey(name) ? GetBool(document, name) : fallback; }
        internal static string OptionalHash(Dictionary<string, object> document, string name, bool exists)
        {
            string value = GetString(document, name);
            if ((exists && !IsHex(value, 64)) || (!exists && value != null)) throw new InvalidDataException(name + " 与存在标志不匹配。");
            return value;
        }
        internal static bool IsHex(string value, int length) { return value != null && value.Length == length && value.All(character => "0123456789abcdef".Contains(character)); }
        internal static void ValidateVersion(Dictionary<string, object> document)
        {
            object raw;
            if (!document.TryGetValue("version", out raw) || !(raw is int) || (int)raw != 1) throw new InvalidDataException("安装记录版本不受支持。");
            if (document.ContainsKey("installer_version")) GetString(document, "installer_version");
        }
        internal static long UnixTime() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds; }
        private static string TemporaryName(string relative, string id) { return "." + relative.Split('/').Last() + "." + id + ".install-tmp"; }
        private static string ParentRelative(string relative) { int slash = relative.LastIndexOf('/'); return slash < 0 ? "" : relative.Substring(0, slash + 1); }
        private static void Fault(string name, string path) { Action<string, string> fault = FaultForTesting; if (fault != null) fault(name, path); }
        private static UnifiedOperationResult Result(bool succeeded, string message) { return new UnifiedOperationResult { Succeeded = succeeded, Message = message }; }
        private static void RequireStopped(string root, IGameProcessInspector processes)
        {
            if (processes.IsRunning(Path.Combine(root, "Zeus.exe"))) throw new IOException("目标游戏正在运行或无法核验进程路径；请关闭后操作。");
            foreach (Process process in Process.GetProcessesByName("cnc-ddraw config"))
                using (process) throw new IOException("cnc-ddraw 配置程序正在运行；请关闭后操作。");
        }
    }
}
