using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    /// <summary>File planning and historical recovery; actual game bytes are the only source of feature state.</summary>
    public sealed class UnifiedInstallerService
    {
        private readonly string root;
        private readonly UnifiedPayload payload;
        private HashSet<string> resourcePaths;
        private IDictionary<string, string> ddraw;
        internal static Action<string, string> ObserveForTesting;

        public UnifiedInstallerService(string root)
        {
            this.root = GameTransactionLock.NormalizeRootPath(root);
            UnifiedInstallationTransaction.EnsureSafe(this.root);
            if (!Directory.Exists(this.root) || this.root == Path.GetPathRoot(this.root))
                throw new DirectoryNotFoundException("请选择已存在的普通游戏目录。");
            payload = UnifiedPayload.Shared;
        }

        public UnifiedInstallInspection Inspect()
        {
            List<string> warnings = new List<string>();
            UnifiedInstallInspection result = new UnifiedInstallInspection { Warnings = ReadOnly(warnings) };
            try
            {
                result.NeedsRecovery = UnifiedInstallationTransaction.NeedsRecovery(root);
                Dictionary<string, object> state = ReadState();
                Dictionary<string, object> savedTarget = UnifiedInstallationTransaction.Map(state, "target", true);
                result.CustomAdventureConfigured = savedTarget.ContainsKey("custom_adventure");
                result.AnimationFreezeConfigured = savedTarget.ContainsKey("animation_freeze");
                Dictionary<string, object> manifest = ReadInitial();
                result.HasInitialBackup = UnifiedInstallationTransaction.Map(manifest, "files", true).Count != 0;
                byte[] exe = Read("Zeus.exe");
                if (exe == null) throw new IOException("目录缺少 Zeus.exe。");
                UnifiedExecutableState executable = UnifiedExecutableCore.Inspect(exe);
                result.Supported = executable.Supported;
                result.Message = executable.Message;
                result.LegacyFps60 = executable.LegacyFps60;
                result.QolNeedsUpgrade = executable.QolNeedsUpgrade;
                if (executable.Supported)
                {
                    bool? ddrawState = ClassifyDDraw();
                    result.DDrawKnown = ddrawState.HasValue;
                    result.State = new UnifiedTargetState {
                        Chinese = executable.Chinese, Resolution = executable.Resolution,
                        Animation = executable.Animation, DDraw = ddrawState == true,
                        Uncapped = executable.Uncapped, EntityCapacity = executable.EntityCapacity, CapacityRevision = executable.CapacityRevision,
                        CustomAdventure = executable.CustomAdventure, AnimationFreeze = executable.AnimationFreeze,
                        KeyboardRemapping = executable.KeyboardRemapping, CityExport = executable.CityExport };
                    ResourceWarnings(executable, warnings);
                    if (!ddrawState.HasValue) warnings.Add("cnc-ddraw 核心文件缺少或含未知版本；预览将逐文件列出冲突。");
                    if (ddrawState == true)
                    {
                        int missing = DDraw().Keys.Count(path => IsShader(path) && Read(path) == null);
                        if (missing != 0) warnings.Add("cnc-ddraw 缺少 " + missing + " 个随包 Shader；保持开启可补齐，个人 Shader 会保留。");
                    }
                    if (executable.LegacyFps60) warnings.Add("检测到旧 60FPS；应用时按目标迁移或撤销，其他修改选择保留。");
                    if (state.ContainsKey("restored_initial")) result.Message += " 已存在安装前恢复记录。";
                }
                if (result.NeedsRecovery) warnings.Add("存在未完成或无法读取的事务；必须先执行事务恢复。");
            }
            catch (Exception error)
            {
                result.Supported = false;
                result.Message = error.Message;
                result.NeedsRecovery = UnifiedInstallationTransaction.NeedsRecovery(root);
            }
            result.Warnings = ReadOnly(warnings);
            return result;
        }

        public UnifiedInstallPlan Preview(UnifiedTargetState target) { return Preview(target, new string[0]); }

        public UnifiedInstallPlan Preview(UnifiedTargetState target, IEnumerable<string> approvedPaths)
        {
            UnifiedInstallPlan plan = NewPlan("apply");
            List<string> warnings = new List<string>(), changes = new List<string>();
            HashSet<string> conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (target == null) throw new ArgumentNullException("target");
                plan.Target = target.Copy();
                if (target.Resolution != null && !payload.Resolutions.Contains(target.Resolution))
                    throw new InvalidDataException("所选分辨率不受支持。");
                if (UnifiedInstallationTransaction.NeedsRecovery(root)) throw new IOException("必须先恢复未完成事务。");
                byte[] stateBytes = Capture(plan, UnifiedInstallationTransaction.StateFile);
                byte[] initialBytes = Capture(plan, UnifiedInstallationTransaction.InitialFile);
                Dictionary<string, object> state = ReadState(stateBytes);
                Dictionary<string, object> manifest = ReadInitial(initialBytes);
                Dictionary<string, object> managed = UnifiedInstallationTransaction.Map(state, "managed_files", true);
                Dictionary<string, object> initial = UnifiedInstallationTransaction.Map(manifest, "files", true);
                byte[] exe = Capture(plan, "Zeus.exe");
                if (exe == null) throw new IOException("游戏目录缺少 Zeus.exe。");
                UnifiedExecutableState currentExe = UnifiedExecutableCore.Inspect(exe);
                if (!currentExe.Supported) throw new InvalidDataException(currentExe.Message);
                byte[] rendered = UnifiedExecutableCore.RenderInspected(currentExe, plan.Target);
                Add(plan, changes, "Zeus.exe", exe, rendered, "exe", "按完整目标组合更新 EXE，保留已识别的修改项。");
                if (target.EntityCapacity || currentExe.EntityCapacity)
                    warnings.Add("容量扩展存档需要相应容量版本；关闭或恢复EXE不会降级存档，可先使用“检查存档容量”。");

                IDictionary<string, string> desired = payload.ResourceReferences(target.Chinese, target.Resolution, target.Resolution != null);
                HashSet<string> resources = new HashSet<string>(desired.Keys, StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, object> pair in managed)
                    if (Category(pair.Value) == "resource") resources.Add(pair.Key);
                foreach (string path in resources.OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
                {
                    byte[] before = Capture(plan, path);
                    string beforeHash = plan.Captured[path].Hash, afterHash;
                    desired.TryGetValue(path, out afterHash);
                    if (MatchesObject(before, beforeHash, afterHash)) continue;
                    if (before != null && !KnownResource(path, beforeHash, managed, initial))
                        Conflict(conflicts, warnings, path, "资源按整份文件" + (afterHash == null ? "删除" : "替换") + "；当前含未登记内容，需明确批准。");
                    byte[] after = afterHash == null ? null : ReadObject(path, afterHash);
                    AddKnown(plan, changes, path, before, after, afterHash, "resource", "匹配目标汉化及分辨率的完整资源集合。", null);
                }

                string ini = null;
                foreach (KeyValuePair<string, string> pair in DDraw().OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
                {
                    string path = pair.Key;
                    if (IsIni(path)) { ini = path; continue; }
                    byte[] before = Capture(plan, path);
                    string beforeHash = plan.Captured[path].Hash;
                    bool candidate = MatchesObject(before, beforeHash, pair.Value), owned = MetaHash(managed, path) == beforeHash && before != null;
                    if (IsShader(path) && before != null && !candidate && !owned)
                    { changes.Add("保留 " + path + "：个人 Shader 内容与随包版本不同。"); continue; }
                    string afterHash = target.DDraw ? pair.Value : null;
                    if (beforeHash != afterHash && before != null && !candidate && !owned)
                        Conflict(conflicts, warnings, path, "同名文件不是已登记 cnc-ddraw 内容，覆盖或删除前需明确批准。");
                    if (MatchesObject(before, beforeHash, afterHash)) continue;
                    byte[] after = afterHash == null ? null : ReadObject(path, afterHash);
                    AddKnown(plan, changes, path, before, after, afterHash, "ddraw", target.DDraw ? "安装或修复随包 cnc-ddraw 文件。" : "移除已列明 cnc-ddraw 文件。", null);
                }
                bool recognizedDDraw = ClassifyDDraw(plan) == true || managed.Values.Any(item => Category(item) == "ddraw");
                string iniAfterHash = null, configBackupHash = null;
                if (ini != null)
                {
                    byte[] before = Capture(plan, ini);
                    string beforeHash = plan.Captured[ini].Hash;
                    iniAfterHash = beforeHash;
                    if (target.DDraw && before == null)
                    {
                        byte[] iniAfter = ReadConfigBackup(state, plan, out iniAfterHash);
                        if (iniAfter == null) { iniAfterHash = DDraw()[ini]; iniAfter = ReadObject(ini, iniAfterHash); }
                        AddKnown(plan, changes, ini, before, iniAfter, iniAfterHash, "ddraw-config", "恢复卸载时保存的用户配置，首次安装才使用默认配置。", null);
                    }
                    else if (target.DDraw && before != null && !recognizedDDraw)
                    {
                        Conflict(conflicts, warnings, ini, "已有未识别的 cnc-ddraw 配置；继续安装时保留其原字节，需要明确批准。");
                        changes.Add("保留 " + ini + "：已有用户配置。");
                    }
                    else if (!target.DDraw && before != null && recognizedDDraw)
                    {
                        plan.ConfigBackup = before;
                        configBackupHash = beforeHash;
                        iniAfterHash = null;
                        string backup = UnifiedInstallationTransaction.StateDirectory + "/ddraw-config-backups/" + beforeHash + ".ini";
                        byte[] existing = Capture(plan, backup);
                        if (existing != null && plan.Captured[backup].Hash != beforeHash) throw new IOException("已有 cnc-ddraw 配置备份校验失败。");
                        AddKnown(plan, changes, ini, before, null, null, "ddraw-config", "卸载前单独保存用户配置，供下次开启恢复。", null);
                    }
                    else if (before != null) changes.Add("保留 " + ini + "：用户配置原样保留。");
                }
                bool resolutionSynchronized = PlanGameConfig(plan, changes, warnings, state);
                plan.NextState = NextState(state, plan, desired, iniAfterHash, configBackupHash, resolutionSynchronized);
                // A read-only/no-difference target must not create an apparent
                // historical installation before the first real game write.
                plan.StateChanged = plan.Files.Count != 0 && !SameState(state, plan.NextState);
                plan.CaptureInitial = true;
                foreach (UnifiedFileTransition item in plan.Files.Values)
                {
                    object initialRaw;
                    if (!initial.TryGetValue(item.Path, out initialRaw)) continue;
                    Dictionary<string, object> initialEntry = (Dictionary<string, object>)initialRaw;
                    if (UnifiedInstallationTransaction.GetBool(initialEntry, "exists"))
                    {
                        string snapshot = UnifiedInstallationTransaction.StateDirectory + "/initial/files/" + item.Path;
                        Capture(plan, snapshot);
                        if (plan.Captured[snapshot].Hash != UnifiedInstallationTransaction.GetString(initialEntry, "sha256"))
                            throw new IOException("首次备份损坏或缺失：" + item.Path);
                    }
                    if (item.Category == "game-config" && UnifiedInstallationTransaction.GetString(initialEntry, "restore_scope") != null && UnifiedInstallationTransaction.GetString(initialEntry, "restore_scope") != "game-resolution-selection")
                        throw new IOException("首次 Zeus.inf 备份缺少字段恢复范围；已拒绝修改。");
                }
                UnifiedInstallationTransaction.ValidateOperationPaths(root, plan.Files.Values, plan.CaptureInitial, plan.ConfigBackup);
            }
            catch (Exception error) { plan.Errors.Add(error.Message); }
            return Finish(plan, changes, warnings, conflicts, approvedPaths);
        }

        public UnifiedInstallPlan PreviewRestoreInitial() { return PreviewRestoreInitial(new string[0]); }

        public UnifiedInstallPlan PreviewRestoreInitial(IEnumerable<string> approvedPaths)
        {
            UnifiedInstallPlan plan = NewPlan("restore_initial");
            List<string> warnings = new List<string>(), changes = new List<string>();
            HashSet<string> conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (UnifiedInstallationTransaction.NeedsRecovery(root)) throw new IOException("必须先恢复未完成事务。");
                byte[] stateBytes = Capture(plan, UnifiedInstallationTransaction.StateFile);
                byte[] initialBytes = Capture(plan, UnifiedInstallationTransaction.InitialFile);
                Dictionary<string, object> state = ReadState(stateBytes), initial = ReadInitial(initialBytes);
                Dictionary<string, object> entries = UnifiedInstallationTransaction.Map(initial, "files", true);
                Dictionary<string, object> live = UnifiedInstallationTransaction.Map(state, "managed_paths", true);
                Dictionary<string, object> managed = UnifiedInstallationTransaction.Map(state, "managed_files", true);
                if (entries.Count == 0) throw new IOException("没有可用的安装前首次备份。");
                foreach (KeyValuePair<string, object> pair in entries.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
                {
                    string path = pair.Key;
                    Dictionary<string, object> entry = (Dictionary<string, object>)pair.Value;
                    bool exists = UnifiedInstallationTransaction.GetBool(entry, "exists");
                    byte[] after = null;
                    string afterHash = null;
                    if (exists)
                    {
                        string snapshot = UnifiedInstallationTransaction.StateDirectory + "/initial/files/" + path;
                        after = Capture(plan, snapshot);
                        afterHash = plan.Captured[snapshot].Hash;
                        if (afterHash != UnifiedInstallationTransaction.GetString(entry, "sha256")) throw new IOException("首次备份校验失败：" + path);
                    }
                    byte[] before = Capture(plan, path);
                    string beforeHash = plan.Captured[path].Hash;
                    string scope = UnifiedInstallationTransaction.GetString(entry, "restore_scope");
                    if (scope != null || path == "Zeus.inf")
                    {
                        if ((scope != null && scope != "game-resolution-selection") || path != "Zeus.inf") throw new InvalidDataException("无法识别的首次备份恢复范围。");
                        after = WithResolutionSelection(before, ResolutionSelection(after));
                        Add(plan, changes, path, before, after, "game-config", "仅恢复安装前的分辨率选择，保留现在的其他游戏设置。");
                        if (scope == null) warnings.Add("旧 Zeus.inf 首次备份未标记字段范围；按现行语义仅恢复分辨率选择，旧备份原字节保持。");
                        continue;
                    }
                    if (path.Equals("Zeus.exe", StringComparison.OrdinalIgnoreCase) && after != null)
                    {
                        UnifiedExecutableState snapshot = UnifiedExecutableCore.Inspect(after);
                        if (!snapshot.Supported) throw new IOException("首次 EXE 快照含未登记修改，拒绝恢复：" + snapshot.Message);
                    }
                    bool afterReadOnly = entry.ContainsKey("read_only") ? UnifiedInstallationTransaction.GetBool(entry, "read_only") : UnifiedInstallationTransaction.IsReadOnly(UnifiedInstallationTransaction.Resolve(root, path));
                    bool same = beforeHash == afterHash;
                    bool known = same || MatchesLive(live, path, beforeHash) || (before != null && MetaHash(managed, path) == beforeHash);
                    if (!known) Conflict(conflicts, warnings, path, "恢复整份首次备份将覆盖安装后或其他工具的修改；当前内容不匹配最近安装记录，需要明确批准。");
                    AddKnown(plan, changes, path, before, after, afterHash, "restore-initial", "恢复首次备份的完整内容及已记录只读属性。", afterReadOnly);
                }
                plan.NextState = new Dictionary<string, object> { { "version", 1 }, { "installer_version", "0.2-beta" },
                    { "managed_files", new Dictionary<string, object>() }, { "managed_paths", new Dictionary<string, object>() },
                    { "restored_initial", true }, { "retention_policy", Retention() } };
                foreach (string key in new[] { "ddraw_config_backup_sha256", "ddraw_config_backup" })
                    if (state.ContainsKey(key)) plan.NextState[key] = state[key];
                plan.StateChanged = !SameState(state, plan.NextState);
                warnings.Add("此操作恢复首次快照中的整份 EXE 和资源，会撤销快照后对这些文件的修改；Zeus.inf 只恢复分辨率字段，Model 文件不在汉化快照范围。");
                UnifiedInstallationTransaction.ValidateOperationPaths(root, plan.Files.Values, false, null);
            }
            catch (Exception error) { plan.Errors.Add(error.Message); }
            return Finish(plan, changes, warnings, conflicts, approvedPaths);
        }

        public UnifiedOperationResult Apply(UnifiedInstallPlan plan)
        {
            if (plan == null || !plan.CanApply || !String.Equals(plan.Root, root, StringComparison.OrdinalIgnoreCase))
                return new UnifiedOperationResult { Succeeded = false, Message = "计划无效、存在未批准冲突，或不属于当前游戏目录；请重新预览。" };
            return UnifiedInstallationTransaction.Apply(root, plan);
        }

        public UnifiedOperationResult Recover() { return UnifiedInstallationTransaction.Recover(root); }

        private UnifiedInstallPlan NewPlan(string operation)
        { return new UnifiedInstallPlan { Root = root, Operation = operation }; }

        private UnifiedInstallPlan Finish(UnifiedInstallPlan plan, List<string> changes, List<string> warnings,
            HashSet<string> conflicts, IEnumerable<string> approvedPaths)
        {
            try
            {
                HashSet<string> approved = new HashSet<string>((approvedPaths ?? new string[0]).Select(UnifiedInstallationTransaction.SafeRelative), StringComparer.OrdinalIgnoreCase);
                plan.Conflicts = ReadOnly(conflicts.Where(path => !approved.Contains(path)).OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception error) { plan.Errors.Add(error.Message); plan.Conflicts = ReadOnly(conflicts); }
            plan.Warnings = ReadOnly(warnings);
            plan.Changes = ReadOnly(changes);
            plan.CanApply = plan.Errors.Count == 0 && plan.Conflicts.Count == 0;
            plan.Description = (plan.Operation == "restore_initial" ? "恢复安装前状态" : "更新汉化与显示设置") + "：" + plan.Files.Count + " 个文件变化。";
            if (plan.Files.Count == 0 && !plan.StateChanged) plan.Description += "目标已符合当前设置。";
            if (plan.Errors.Count != 0) plan.Description += Environment.NewLine + String.Join(Environment.NewLine, plan.Errors.ToArray());
            if (plan.Conflicts.Count != 0) plan.Description += Environment.NewLine + "有 " + plan.Conflicts.Count + " 个路径需要明确批准。";
            return plan;
        }

        private byte[] Capture(UnifiedInstallPlan plan, string path)
        {
            path = UnifiedInstallationTransaction.SafeRelative(path);
            byte[] bytes = Read(path);
            UnifiedCapturedFile captured = new UnifiedCapturedFile { Hash = CurrentHash(path, bytes),
                ReadOnly = UnifiedInstallationTransaction.IsReadOnly(UnifiedInstallationTransaction.Resolve(root, path)), Length = bytes == null ? 0 : bytes.Length };
            UnifiedCapturedFile previous;
            if (plan.Captured.TryGetValue(path, out previous) && (previous.Hash != captured.Hash || previous.ReadOnly != captured.ReadOnly || previous.Length != captured.Length))
                throw new IOException("预览期间文件发生变化：" + path);
            plan.Captured[path] = captured;
            Observe("captured", path);
            return bytes;
        }

        private void Add(UnifiedInstallPlan plan, List<string> changes, string path, byte[] before, byte[] after, string category, string reason, bool? readOnly = null)
        {
            if (after != null) Observe("target-hash", path);
            AddKnown(plan, changes, path, before, after, Hash(after), category, reason, readOnly);
        }

        private void AddKnown(UnifiedInstallPlan plan, List<string> changes, string path, byte[] before, byte[] after,
            string afterHash, string category, string reason, bool? readOnly)
        {
            path = UnifiedInstallationTransaction.SafeRelative(path);
            if ((after == null) != (afterHash == null)) throw new InvalidDataException("目标字节与身份记录不一致：" + path);
            string beforeHash = plan.Captured[path].Hash;
            bool beforeReadOnly = plan.Captured[path].ReadOnly;
            bool afterReadOnly = after != null && (readOnly ?? beforeReadOnly);
            if (beforeHash == afterHash && beforeReadOnly == afterReadOnly) return;
            plan.Files.Add(path, new UnifiedFileTransition { Path = path, Before = before, After = after,
                BeforeReadOnly = beforeReadOnly, AfterReadOnly = afterReadOnly, Category = category, AfterHash = afterHash });
            changes.Add((after == null ? "删除 " : before == null ? "新增 " : beforeHash == afterHash ? "恢复属性 " : "替换 ") + path + "：" + reason);
        }

        private bool PlanGameConfig(UnifiedInstallPlan plan, List<string> changes, List<string> warnings, Dictionary<string, object> previous)
        {
            if (plan.Target.Resolution == null) return false;
            try
            {
                byte[] current = Capture(plan, "Zeus.inf");
                int selected = ResolutionSelection(current);
                Dictionary<string, object> priorTarget = UnifiedInstallationTransaction.Map(previous, "target", true);
                bool installingChinese = plan.Target.Chinese && priorTarget.ContainsKey("chinese") && !UnifiedInstallationTransaction.GetBool(priorTarget, "chinese");
                bool synchronize = UnifiedInstallationTransaction.GetString(previous, "game_resolution_target") != plan.Target.Resolution || installingChinese;
                if (synchronize && selected != 3 && plan.Target.Resolution != "1024x768")
                    Add(plan, changes, "Zeus.inf", current, WithResolutionSelection(current, 3), "game-config", "选择对应高清分辨率槽；只改 0x10 字段，保留其他游戏设置。");
                else changes.Add("保留 Zeus.inf：保留玩家当前的分辨率选择及其他游戏设置。");
                return true;
            }
            catch (Exception error) { warnings.Add("Zeus.inf：" + error.Message + "；保留配置，请在游戏显示选项中选择分辨率。"); return false; }
        }

        internal static int ResolutionSelection(byte[] bytes)
        {
            if (bytes == null || bytes.Length != 0x33c || (BitConverter.ToInt32(bytes, 0) != 0x10 && BitConverter.ToInt32(bytes, 0) != 0x20))
                throw new InvalidDataException("配置长度或格式标识无法识别。");
            int value = BitConverter.ToInt32(bytes, 0x10);
            if (value != 2 && value != 3) throw new InvalidDataException("分辨率字段无法识别。");
            return value;
        }
        internal static byte[] WithResolutionSelection(byte[] bytes, int selection)
        {
            ResolutionSelection(bytes);
            if (selection != 2 && selection != 3) throw new InvalidDataException("不支持的分辨率选择。");
            byte[] result = (byte[])bytes.Clone(); Buffer.BlockCopy(BitConverter.GetBytes(selection), 0, result, 0x10, 4); return result;
        }

        private Dictionary<string, object> NextState(Dictionary<string, object> previous, UnifiedInstallPlan plan,
            IDictionary<string, string> resources, string iniAfterHash, string configBackupHash, bool configSynchronized)
        {
            Dictionary<string, object> result = new Dictionary<string, object>(previous);
            result["version"] = 1; result["installer_version"] = "0.2-beta";
            result["target"] = TargetDocument(plan.Target);
            result.Remove("restored_initial");
            if (configSynchronized) result["game_resolution_target"] = plan.Target.Resolution; else result.Remove("game_resolution_target");
            Dictionary<string, object> managed = new Dictionary<string, object>(UnifiedInstallationTransaction.Map(previous, "managed_files", true));
            foreach (KeyValuePair<string, string> pair in resources) managed[pair.Key] = Record("resource", pair.Value, true);
            foreach (UnifiedFileTransition item in plan.Files.Values)
            {
                if (item.Category == "resource" && item.After == null) managed.Remove(item.Path);
                else if (item.Category == "exe") managed[item.Path] = Record("exe", item.AfterHash, true);
            }
            foreach (KeyValuePair<string, string> pair in DDraw())
            {
                if (IsIni(pair.Key)) continue;
                UnifiedFileTransition transition;
                string afterHash = plan.Files.TryGetValue(pair.Key, out transition) ? transition.AfterHash : plan.Captured[pair.Key].Hash;
                if (plan.Target.DDraw && afterHash == pair.Value) managed[pair.Key] = Record("ddraw", afterHash, true);
                else if (managed.ContainsKey(pair.Key) && Category(managed[pair.Key]) == "ddraw") managed.Remove(pair.Key);
            }
            Dictionary<string, object> live = new Dictionary<string, object>(UnifiedInstallationTransaction.Map(previous, "managed_paths", true));
            foreach (UnifiedFileTransition item in plan.Files.Values) live[item.Path] = Record(item.Category, item.AfterHash, false);
            result["managed_files"] = managed; result["managed_paths"] = live; result["retention_policy"] = Retention();
            if (iniAfterHash == null) result.Remove("ddraw_config_sha256"); else result["ddraw_config_sha256"] = iniAfterHash;
            if (plan.ConfigBackup != null)
            {
                result["ddraw_config_backup_sha256"] = configBackupHash;
                result["ddraw_config_backup"] = new Dictionary<string, object> { { "sha256", configBackupHash }, { "installer_version", "0.2-beta" } };
            }
            result.Remove("last_conflicts");
            if (!SameState(previous, result)) result["updated_at"] = UnifiedInstallationTransaction.UnixTime();
            return result;
        }

        private Dictionary<string, object> ReadState()
        { return ReadState(Read(UnifiedInstallationTransaction.StateFile)); }

        private Dictionary<string, object> ReadState(byte[] bytes)
        {
            Dictionary<string, object> state = ParseDocument(UnifiedInstallationTransaction.StateFile, bytes);
            if (state.Count == 0) return new Dictionary<string, object> { { "version", 1 }, { "managed_files", new Dictionary<string, object>() } };
            UnifiedInstallationTransaction.ValidateVersion(state);
            Dictionary<string, object> target = UnifiedInstallationTransaction.Map(state, "target", true);
            foreach (string field in new[] { "custom_adventure", "animation_freeze" })
                if (target.ContainsKey(field)) UnifiedInstallationTransaction.GetBool(target, field);
            foreach (string field in new[] { "managed_files", "managed_paths" })
            {
                Dictionary<string, object> records = UnifiedInstallationTransaction.Map(state, field, true);
                HashSet<string> unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, object> pair in records)
                {
                    string path = UnifiedInstallationTransaction.SafeRelative(pair.Key);
                    if (!unique.Add(path)) throw new InvalidDataException("管理记录含大小写重复路径。");
                    Dictionary<string, object> entry = pair.Value as Dictionary<string, object>;
                    if (entry == null || !Allowed(path, UnifiedInstallationTransaction.GetString(entry, "category"))) throw new InvalidDataException("管理记录含未登记路径或类别：" + path);
                    bool exists = field == "managed_files" || UnifiedInstallationTransaction.GetBool(entry, "exists");
                    UnifiedInstallationTransaction.OptionalHash(entry, "sha256", exists);
                }
            }
            string backupHash = UnifiedInstallationTransaction.GetString(state, "ddraw_config_backup_sha256");
            if (backupHash != null && !UnifiedInstallationTransaction.IsHex(backupHash, 64)) throw new InvalidDataException("cnc-ddraw 配置备份哈希无效。");
            if (state.ContainsKey("ddraw_config_backup"))
            {
                Dictionary<string, object> backup = UnifiedInstallationTransaction.Map(state, "ddraw_config_backup", false);
                string digest = UnifiedInstallationTransaction.OptionalHash(backup, "sha256", true);
                if (backup.ContainsKey("installer_version")) UnifiedInstallationTransaction.GetString(backup, "installer_version");
                if (backupHash != null && backupHash != digest) throw new InvalidDataException("cnc-ddraw 配置备份的两个哈希记录不一致。");
            }
            string configHash = UnifiedInstallationTransaction.GetString(state, "ddraw_config_sha256");
            if (configHash != null && !UnifiedInstallationTransaction.IsHex(configHash, 64)) throw new InvalidDataException("cnc-ddraw 当前配置哈希格式无效。");
            return state;
        }

        private Dictionary<string, object> ReadInitial()
        { return ReadInitial(Read(UnifiedInstallationTransaction.InitialFile)); }

        private Dictionary<string, object> ReadInitial(byte[] bytes)
        {
            Dictionary<string, object> initial = ParseDocument(UnifiedInstallationTransaction.InitialFile, bytes);
            if (initial.Count == 0) return new Dictionary<string, object> { { "version", 1 }, { "files", new Dictionary<string, object>() } };
            UnifiedInstallationTransaction.ValidateVersion(initial);
            Dictionary<string, object> entries = UnifiedInstallationTransaction.Map(initial, "files", false);
            HashSet<string> unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, object> pair in entries)
            {
                string path = UnifiedInstallationTransaction.SafeRelative(pair.Key);
                if (!unique.Add(path) || !Allowed(path, null)) throw new InvalidDataException("首次备份含未登记或重复路径：" + path);
                Dictionary<string, object> entry = pair.Value as Dictionary<string, object>;
                if (entry == null) throw new InvalidDataException("首次备份条目无效。");
                bool exists = UnifiedInstallationTransaction.GetBool(entry, "exists");
                UnifiedInstallationTransaction.OptionalHash(entry, "sha256", exists);
                if (UnifiedInstallationTransaction.OptionalBool(entry, "read_only", false) && !exists) throw new InvalidDataException("不存在的首次备份文件不能为只读。");
                string scope = UnifiedInstallationTransaction.GetString(entry, "restore_scope");
                if (scope != null && (path != "Zeus.inf" || scope != "game-resolution-selection")) throw new InvalidDataException("首次备份字段恢复范围无效。");
            }
            return initial;
        }

        private bool Allowed(string path, string category)
        {
            if (path.Equals("Zeus.exe", StringComparison.OrdinalIgnoreCase)) return category == null || category == "exe" || category == "restore-initial";
            if (path == "Zeus.inf") return category == null || category == "game-config";
            if (DDraw().ContainsKey(path)) return category == null || category == (IsIni(path) ? "ddraw-config" : "ddraw") || category == "restore-initial";
            return ResourcePaths().Contains(path) && (category == null || category == "resource" || category == "restore-initial");
        }

        private HashSet<string> ResourcePaths()
        {
            if (resourcePaths == null)
            {
                resourcePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (bool chinese in new[] { false, true }) foreach (string resolution in new[] { (string)null }.Concat(payload.Resolutions))
                    foreach (Dictionary<string, string> generation in payload.ResourceGenerations(chinese, resolution))
                        foreach (string path in generation.Keys) resourcePaths.Add(path);
            }
            return resourcePaths;
        }

        private IDictionary<string, string> DDraw() { return ddraw ?? (ddraw = payload.DDrawReferences()); }
        private bool? ClassifyDDraw(UnifiedInstallPlan plan = null)
        {
            int present = 0, total = 0;
            foreach (KeyValuePair<string, string> pair in DDraw())
            {
                if (IsIni(pair.Key) || IsShader(pair.Key)) continue;
                total++;
                string digest; int length;
                if (plan == null)
                {
                    byte[] current = Read(pair.Key); digest = CurrentHash(pair.Key, current); length = current == null ? 0 : current.Length;
                }
                else
                {
                    UnifiedCapturedFile captured = plan.Captured[pair.Key]; digest = captured.Hash; length = captured.Length;
                }
                if (digest == null) continue;
                present++; if (digest != pair.Value || length != payload.ObjectLength(pair.Value)) return null;
            }
            return present == 0 ? (bool?)false : total != 0 && total == present ? (bool?)true : null;
        }

        private void ResourceWarnings(UnifiedExecutableState executable, List<string> warnings)
        {
            IList<Dictionary<string, string>> generations = payload.ResourceGenerations(executable.Chinese, executable.Resolution, executable.RuntimeResolution);
            if (generations.Count == 0) { warnings.Add("缺少当前状态的资源身份清单。"); return; }
            HashSet<int> viable = new HashSet<int>(Enumerable.Range(0, generations.Count));
            int missing = 0, unknown = 0;
            foreach (string path in generations[0].Keys)
            {
                byte[] current = Read(path);
                if (current == null) { missing++; viable.Clear(); continue; }
                string hash = CurrentHash(path, current);
                List<int> matches = Enumerable.Range(0, generations.Count).Where(index => generations[index].ContainsKey(path) && generations[index][path] == hash && payload.IdentityLength(hash) == current.Length).ToList();
                if (matches.Count == 0) unknown++;
                viable.IntersectWith(matches);
            }
            if (missing != 0) warnings.Add("资源集合缺少 " + missing + " 个文件；预览可补齐。");
            if (unknown != 0) warnings.Add(unknown + " 个资源文件与 EXE 当前汉化/分辨率状态不同；预览将逐文件检查。");
            if (missing == 0 && unknown == 0 && viable.Count == 0) warnings.Add("资源分别属于已登记版本，但无法组成一个完整历史代次；预览可统一修复。");
            if (viable.Count != 0 && !viable.Contains(0)) warnings.Add("识别到完整旧版资源；保持当前设置应用可升级。");
        }

        private byte[] ReadConfigBackup(Dictionary<string, object> state, UnifiedInstallPlan plan, out string digest)
        {
            digest = state.ContainsKey("ddraw_config_backup") ? UnifiedInstallationTransaction.GetString(UnifiedInstallationTransaction.Map(state, "ddraw_config_backup", false), "sha256") : UnifiedInstallationTransaction.GetString(state, "ddraw_config_backup_sha256");
            if (digest == null) return null;
            string path = UnifiedInstallationTransaction.StateDirectory + "/ddraw-config-backups/" + digest + ".ini";
            byte[] bytes = Capture(plan, path);
            if (plan.Captured[path].Hash != digest) throw new IOException("cnc-ddraw 用户配置备份缺失或哈希不符。");
            return bytes;
        }

        private bool KnownResource(string path, string digest, Dictionary<string, object> managed, Dictionary<string, object> initial)
        {
            if (payload.KnownHashes(path).Contains(digest) || MetaHash(managed, path) == digest) return true;
            object entry;
            return initial.TryGetValue(path, out entry) && UnifiedInstallationTransaction.GetString((Dictionary<string, object>)entry, "sha256") == digest;
        }
        private static string MetaHash(Dictionary<string, object> records, string path)
        { object item; return records.TryGetValue(path, out item) ? UnifiedInstallationTransaction.GetString((Dictionary<string, object>)item, "sha256") : null; }
        private static string Category(object item) { return UnifiedInstallationTransaction.GetString((Dictionary<string, object>)item, "category"); }
        private static bool MatchesLive(Dictionary<string, object> live, string path, string digest)
        {
            object raw; if (!live.TryGetValue(path, out raw)) return false;
            Dictionary<string, object> record = (Dictionary<string, object>)raw;
            return UnifiedInstallationTransaction.GetBool(record, "exists") == (digest != null) && UnifiedInstallationTransaction.GetString(record, "sha256") == digest;
        }
        private static Dictionary<string, object> Record(string category, string digest, bool managed)
        {
            Dictionary<string, object> row = new Dictionary<string, object> { { "category", category }, { "sha256", digest } };
            if (!managed) row["exists"] = digest != null; return row;
        }
        private static Dictionary<string, object> TargetDocument(UnifiedTargetState target)
        { return new Dictionary<string, object> { { "chinese", target.Chinese }, { "resolution", target.Resolution }, { "animation", target.Animation }, { "ddraw", target.DDraw }, { "uncapped", target.Uncapped }, { "entity_capacity", target.EntityCapacity }, { "capacity_revision", target.EffectiveCapacityRevision }, { "custom_adventure", target.CustomAdventure }, { "animation_freeze", target.AnimationFreeze }, { "keyboard_remapping", target.KeyboardRemapping }, { "city_export", target.CityExport } }; }
        private static Dictionary<string, object> Retention()
        { return new Dictionary<string, object> { { "terminal_transactions", 3 }, { "pending_or_unknown_transactions", "retain" }, { "initial_backups", "retain" }, { "ddraw_config_backups", "retain" } }; }
        private static bool SameState(Dictionary<string, object> left, Dictionary<string, object> right)
        {
            Dictionary<string, object> a = new Dictionary<string, object>(left), b = new Dictionary<string, object>(right);
            a.Remove("updated_at"); b.Remove("updated_at");
            return Canonical(a) == Canonical(b);
        }
        private static string Canonical(object value)
        {
            Dictionary<string, object> map = value as Dictionary<string, object>;
            if (map == null) return System.Text.Encoding.UTF8.GetString(UnifiedInstallationTransaction.JsonBytes(value));
            return "{" + String.Join(",", map.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => Canonical(item.Key) + ":" + Canonical(item.Value)).ToArray()) + "}";
        }
        private static void Conflict(HashSet<string> conflicts, List<string> warnings, string path, string reason)
        { conflicts.Add(path); warnings.Add(path + "：" + reason); }
        private static bool IsIni(string path) { return path.Split('/').Last().Equals("ddraw.ini", StringComparison.OrdinalIgnoreCase); }
        private static bool IsShader(string path) { return path.Split('/').Any(part => part.Equals("shader", StringComparison.OrdinalIgnoreCase) || part.Equals("shaders", StringComparison.OrdinalIgnoreCase)); }
        private static ReadOnlyCollection<string> ReadOnly(IEnumerable<string> values) { return new List<string>(values).AsReadOnly(); }
        private static Dictionary<string, object> ParseDocument(string path, byte[] bytes)
        {
            if (bytes == null) return new Dictionary<string, object>();
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 16777216, RecursionLimit = 128 };
                Dictionary<string, object> document = serializer.DeserializeObject(new UTF8Encoding(false, true).GetString(bytes)) as Dictionary<string, object>;
                if (document == null) throw new InvalidDataException("JSON 根节点不是对象。");
                return document;
            }
            catch (Exception error) { throw new InvalidDataException("无法读取记录 " + path + "：" + error.Message, error); }
        }
        private bool MatchesObject(byte[] bytes, string digest, string expected)
        { return expected == null ? bytes == null : bytes != null && digest == expected && bytes.Length == payload.ObjectLength(expected); }
        private byte[] ReadObject(string path, string digest)
        { Observe("object", path); return payload.ReadObject(digest); }
        private byte[] Read(string path)
        { byte[] bytes = UnifiedInstallationTransaction.Read(root, path); Observe("read", path); return bytes; }
        private static string CurrentHash(string path, byte[] bytes)
        { if (bytes != null) Observe("hash", path); return Hash(bytes); }
        private static void Observe(string kind, string path)
        { Action<string, string> observer = ObserveForTesting; if (observer != null) observer(kind, path); }
        private static string Hash(byte[] bytes) { return UnifiedInstallationTransaction.Hash(bytes); }
    }
}
