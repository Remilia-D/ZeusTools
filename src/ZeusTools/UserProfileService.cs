using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    public sealed class ProfileModelValueIntent
    {
        public string CapabilityId { get; private set; }
        public string StableAddress { get; private set; }
        public string Difficulty { get; private set; }
        public int Value { get; private set; }

        public ProfileModelValueIntent(string capabilityId, string stableAddress, string difficulty, int value)
        {
            CapabilityId = capabilityId;
            StableAddress = stableAddress;
            Difficulty = difficulty;
            Value = value;
        }
    }

    public sealed class ProfileExecutableIntent
    {
        public string PatchId { get; private set; }
        public bool Enable { get; private set; }
        public string VariantId { get; private set; }

        public ProfileExecutableIntent(string patchId, bool enable)
        {
            PatchId = patchId;
            Enable = enable;
        }

        public ProfileExecutableIntent(string patchId, string variantId)
        {
            PatchId = patchId;
            VariantId = variantId;
        }
    }

    /// <summary>
    /// A profile contains only typed edit intent. It has no source or destination paths,
    /// script fields, or executable payloads; every intent is rebound to the selected
    /// installation and revalidated before an existing feature service can plan it.
    /// </summary>
    public sealed class ZeusUserProfile
    {
        public const int CurrentSchemaVersion = 2;
        public const int MaximumModelValueIntents = 20000;
        public const int MaximumExecutableIntents = 256;
        public int SchemaVersion { get; private set; }
        public string Name { get; private set; }
        public string GameEdition { get; private set; }
        public string BaselineExecutableSha256 { get; private set; }
        public ReadOnlyCollection<ProfileModelValueIntent> ModelValues { get; private set; }
        public ReadOnlyCollection<ProfileExecutableIntent> ExecutableIntents { get; private set; }
        public string ResolutionMode { get; private set; }

        public ZeusUserProfile(string name, string gameEdition, string baselineExecutableSha256,
            IEnumerable<ProfileModelValueIntent> modelValues,
            IEnumerable<ProfileExecutableIntent> executableIntents, string resolutionMode)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length > 128) throw new ArgumentException("方案名称须为 1–128 个字符。", "name");
            if (String.IsNullOrWhiteSpace(gameEdition) || gameEdition.Length > 128) throw new ArgumentException("方案缺少有效游戏版本标识。", "gameEdition");
            if (!IsSha256(baselineExecutableSha256)) throw new ArgumentException("方案缺少有效 EXE 基准指纹。", "baselineExecutableSha256");
            List<ProfileModelValueIntent> model = modelValues == null
                ? new List<ProfileModelValueIntent>() : new List<ProfileModelValueIntent>(modelValues);
            List<ProfileExecutableIntent> executable = executableIntents == null
                ? new List<ProfileExecutableIntent>() : new List<ProfileExecutableIntent>(executableIntents);
            if (model.Count > MaximumModelValueIntents || executable.Count > MaximumExecutableIntents)
                throw new ArgumentException("方案限制为最多 20000 项 Model 修改和 256 项 EXE 修改；没有省略超限项目。");
            if (model.Any(item => item == null || String.IsNullOrWhiteSpace(item.CapabilityId) ||
                String.IsNullOrWhiteSpace(item.StableAddress) || String.IsNullOrWhiteSpace(item.Difficulty)))
                throw new ArgumentException("方案包含不完整的 Model 编辑意图。");
            if (executable.Any(item => item == null || String.IsNullOrWhiteSpace(item.PatchId) ||
                (item.VariantId != null && String.IsNullOrWhiteSpace(item.VariantId))))
                throw new ArgumentException("方案包含不完整的 EXE 编辑意图。");
            if (model.Select(item => item.CapabilityId).Distinct(StringComparer.Ordinal).Count() != model.Count)
                throw new ArgumentException("方案重复声明同一 Model 能力。");
            if (executable.Select(item => item.PatchId).Distinct(StringComparer.Ordinal).Count() != executable.Count)
                throw new ArgumentException("方案重复声明同一 EXE 功能。");
            if (resolutionMode != null && resolutionMode != "original" &&
                !ResolutionExecutableCandidateCatalog.FixedModes.Contains(resolutionMode, StringComparer.Ordinal))
                throw new ArgumentException("方案包含未知分辨率档位。");
            SchemaVersion = CurrentSchemaVersion;
            Name = name.Trim();
            GameEdition = gameEdition;
            BaselineExecutableSha256 = baselineExecutableSha256.ToLowerInvariant();
            ModelValues = new ReadOnlyCollection<ProfileModelValueIntent>(model);
            ExecutableIntents = new ReadOnlyCollection<ProfileExecutableIntent>(executable);
            ResolutionMode = resolutionMode;
        }

        private static bool IsSha256(string value)
        {
            return !String.IsNullOrEmpty(value) && value.Length == 64 && value.All(Uri.IsHexDigit);
        }
    }

    public static class ZeusUserProfileStore
    {
        private const int MaximumProfileBytes = 8 * 1024 * 1024;
        private static readonly string[] RootKeys = new[]
        {
            "schema_version", "name", "game_edition", "baseline_executable_sha256", "model_values", "executable_intents", "resolution_mode"
        };

        public static void Save(string filePath, ZeusUserProfile profile, string targetDirectory)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            string destination = Path.GetFullPath(filePath);
            EnsureProfilePath(destination, targetDirectory);
            string directory = Path.GetDirectoryName(destination);
            if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["schema_version"] = profile.SchemaVersion;
            root["name"] = profile.Name;
            root["game_edition"] = profile.GameEdition;
            root["baseline_executable_sha256"] = profile.BaselineExecutableSha256;
            root["model_values"] = profile.ModelValues.Select(item => (object)new Dictionary<string, object>
            {
                { "capability_id", item.CapabilityId }, { "stable_address", item.StableAddress },
                { "difficulty", item.Difficulty }, { "value", item.Value }
            }).ToArray();
            root["executable_intents"] = profile.ExecutableIntents.Select(item =>
            {
                Dictionary<string, object> entry = new Dictionary<string, object>();
                entry.Add("patch_id", item.PatchId);
                if (item.VariantId == null) entry.Add("enable", item.Enable);
                else entry.Add("variant_id", item.VariantId);
                return (object)entry;
            }).ToArray();
            root["resolution_mode"] = profile.ResolutionMode;
            string json;
            try { json = ReadableJson.Format(new JavaScriptSerializer { MaxJsonLength = MaximumProfileBytes }.Serialize(root)); }
            catch (InvalidOperationException error)
            {
                throw new InvalidDataException("方案序列化超过 8 MiB 上限；没有截断或省略任何修改。", error);
            }
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaximumProfileBytes)
                throw new InvalidDataException("方案文件超过 8 MiB；没有截断或省略任何修改。");
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                EnsureProfilePath(temporary, targetDirectory);
                File.WriteAllText(temporary, json, new System.Text.UTF8Encoding(false));
                if (File.Exists(destination)) File.Replace(temporary, destination, null);
                else File.Move(temporary, destination);
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            }
        }

        public static ZeusUserProfile Load(string filePath, string targetDirectory)
        {
            string source = Path.GetFullPath(filePath);
            EnsureProfilePath(source, targetDirectory);
            FileInfo info = new FileInfo(source);
            if (!info.Exists) throw new FileNotFoundException("方案文件不存在。", source);
            if (info.Length <= 0 || info.Length > MaximumProfileBytes)
                throw new InvalidDataException("方案文件为空或超过 8 MiB。");
            string json = File.ReadAllText(source, System.Text.Encoding.UTF8);
            JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = MaximumProfileBytes };
            Dictionary<string, object> root;
            try { root = serializer.DeserializeObject(json) as Dictionary<string, object>; }
            catch (InvalidOperationException error)
            {
                throw new InvalidDataException("方案 JSON 超过 8 MiB 解析上限或格式无效。", error);
            }
            RequireExactKeys(root, RootKeys, "方案");
            int version = ReadInt(root, "schema_version");
            if (version != 1 && version != ZeusUserProfile.CurrentSchemaVersion)
                throw new InvalidDataException("不支持的方案版本：" + version.ToString(CultureInfo.InvariantCulture));
            List<ProfileModelValueIntent> model = new List<ProfileModelValueIntent>();
            foreach (object raw in ReadArray(root, "model_values", ZeusUserProfile.MaximumModelValueIntents))
            {
                Dictionary<string, object> item = raw as Dictionary<string, object>;
                RequireExactKeys(item, new[] { "capability_id", "stable_address", "difficulty", "value" }, "Model 编辑意图");
                model.Add(new ProfileModelValueIntent(ReadString(item, "capability_id", 256),
                    ReadString(item, "stable_address", 512), ReadString(item, "difficulty", 64), ReadInt(item, "value")));
            }
            List<ProfileExecutableIntent> executable = new List<ProfileExecutableIntent>();
            foreach (object raw in ReadArray(root, "executable_intents", ZeusUserProfile.MaximumExecutableIntents))
            {
                Dictionary<string, object> item = raw as Dictionary<string, object>;
                if (item != null && item.ContainsKey("variant_id") && version == 2)
                {
                    RequireExactKeys(item, new[] { "patch_id", "variant_id" }, "EXE 档位意图");
                    executable.Add(new ProfileExecutableIntent(ReadString(item, "patch_id", 128),
                        ReadString(item, "variant_id", 64)));
                }
                else
                {
                    RequireExactKeys(item, new[] { "patch_id", "enable" }, "EXE 编辑意图");
                    executable.Add(new ProfileExecutableIntent(ReadString(item, "patch_id", 128), ReadBool(item, "enable")));
                }
            }
            object resolutionRaw;
            if (!root.TryGetValue("resolution_mode", out resolutionRaw)) throw new InvalidDataException("方案缺少 resolution_mode。");
            string resolution = resolutionRaw == null ? null : resolutionRaw as string;
            if (resolutionRaw != null && resolution == null) throw new InvalidDataException("resolution_mode 类型无效。");
            try
            {
                return new ZeusUserProfile(ReadString(root, "name", 128), ReadString(root, "game_edition", 128),
                    ReadString(root, "baseline_executable_sha256", 64), model, executable, resolution);
            }
            catch (ArgumentException error) { throw new InvalidDataException("方案内容无效。", error); }
        }

        private static void EnsureProfilePath(string path, string targetDirectory)
        {
            if (String.IsNullOrWhiteSpace(path) || String.IsNullOrWhiteSpace(targetDirectory)) throw new ArgumentNullException();
            string target = Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(path);
            if (String.Equals(full, target.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(target, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("个人方案须存放在游戏目录之外。");
            if (ExecutablePatchService.HasReparsePointInPath(Path.GetDirectoryName(full)) ||
                ExecutablePatchService.HasReparsePointInPath(full))
                throw new InvalidDataException("方案文件路径包含 junction 或符号链接。");
        }

        private static void RequireExactKeys(Dictionary<string, object> value, IEnumerable<string> allowed, string subject)
        {
            if (value == null) throw new InvalidDataException(subject + "不是 JSON 对象。");
            HashSet<string> keys = new HashSet<string>(allowed, StringComparer.Ordinal);
            if (value.Keys.Any(key => !keys.Contains(key)) || keys.Any(key => !value.ContainsKey(key)))
                throw new InvalidDataException(subject + "含有缺失或未知字段；拒绝读取任意路径、脚本或额外数据。");
        }

        private static IList<object> ReadArray(Dictionary<string, object> value, string key, int maximum)
        {
            object raw;
            if (!value.TryGetValue(key, out raw)) throw new InvalidDataException("方案缺少 " + key + "。");
            IEnumerable sequence = raw as IEnumerable;
            if (sequence == null || raw is string) throw new InvalidDataException(key + " 必须是数组。");
            List<object> result = sequence.Cast<object>().ToList();
            if (result.Count > maximum) throw new InvalidDataException(key + " 项数超出限制。");
            return result;
        }

        private static int ReadInt(Dictionary<string, object> value, string key)
        {
            object raw;
            if (!value.TryGetValue(key, out raw)) throw new InvalidDataException("缺少整数 " + key + "。");
            if (raw is int) return (int)raw;
            int parsed;
            // Preserve historical integer strings, but never coerce booleans,
            // null, fractional JSON numbers or a value outside Int32.
            if (raw is string && Int32.TryParse((string)raw, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out parsed)) return parsed;
            if (raw is long && (long)raw >= Int32.MinValue && (long)raw <= Int32.MaxValue)
                return (int)(long)raw;
            if (raw is decimal && (decimal)raw == Decimal.Truncate((decimal)raw) &&
                (decimal)raw >= Int32.MinValue && (decimal)raw <= Int32.MaxValue)
                return Decimal.ToInt32((decimal)raw);
            if (raw is double && (double)raw == Math.Truncate((double)raw) &&
                (double)raw >= Int32.MinValue && (double)raw <= Int32.MaxValue)
                return (int)(double)raw;
            throw new InvalidDataException(key + " 不是有效整数。");
        }

        private static bool ReadBool(Dictionary<string, object> value, string key)
        {
            object raw;
            if (!value.TryGetValue(key, out raw) || !(raw is bool)) throw new InvalidDataException(key + " 不是布尔值。");
            return (bool)raw;
        }

        private static string ReadString(Dictionary<string, object> value, string key, int maximum)
        {
            object raw;
            if (!value.TryGetValue(key, out raw) || !(raw is string) || ((string)raw).Length > maximum)
                throw new InvalidDataException(key + " 不是有效文本。");
            return (string)raw;
        }
    }

    public sealed class ProfilePreparation
    {
        private readonly string profileName;
        private readonly string[] walkerRestoreIds;
        private readonly ZeusApplicationService application;
        public string Preview { get; private set; }
        public ReadOnlyCollection<string> Issues { get; private set; }
        public ModelEditBatchPlan ModelPlan { get; private set; }
        public ReadOnlyCollection<ExecutablePatchPlan> ExecutablePlans { get; private set; }
        internal ModelEditBatchService ModelService { get; private set; }
        internal ExecutablePatchService ExecutableService { get; private set; }

        internal ProfilePreparation(string profileName, string preview, IList<string> issues, ModelEditBatchService modelService,
            ModelEditBatchPlan modelPlan, ExecutablePatchService executableService,
            IList<ExecutablePatchPlan> executablePlans, IEnumerable<string> walkerRestoreIds = null,
            ZeusApplicationService application = null)
        {
            this.profileName = profileName;
            this.application = application;
            this.walkerRestoreIds = (walkerRestoreIds ?? new string[0]).ToArray();
            ModelService = modelService;
            ModelPlan = modelPlan;
            ExecutableService = executableService;
            ExecutablePlans = new ReadOnlyCollection<ExecutablePatchPlan>(new List<ExecutablePatchPlan>(executablePlans));
            List<string> validatedIssues = new List<string>(issues);
            List<string> previewLines = new List<string> { preview };
            try
            {
                List<GameFileChangeSnapshot> merged = BuildChanges();
                if (merged.Count == 0) previewLines.Add("总变更预览：没有文件差异。");
                else
                {
                    List<string> lines = new List<string> { "合并总预览：" + merged.Count.ToString(CultureInfo.InvariantCulture) + " 个文件" };
                    foreach (GameFileChangeSnapshot change in merged)
                        lines.Add(DescribeMergedChange(change) + Environment.NewLine +
                            "输入 SHA-256：" + ModelEditService.Sha256(change.InputBytes) + Environment.NewLine +
                            "合并输出 SHA-256：" + ModelEditService.Sha256(change.OutputBytes));
                    previewLines.Add(String.Join(Environment.NewLine + Environment.NewLine, lines.ToArray()));
                }
            }
            catch (Exception error)
            {
                validatedIssues.Add("组合总预览不可用：" + error.Message);
                previewLines.Add("组合总预览不可用：" + error.Message);
            }
            Issues = new ReadOnlyCollection<string>(validatedIssues);
            Preview = String.Join(Environment.NewLine + Environment.NewLine, previewLines.ToArray());
        }

        public bool CanApplyAll
        {
            get
            {
                if (Issues.Count != 0) return false;
                try { return BuildChanges().Count > 0; }
                catch { return false; }
            }
        }

        public ProfileApplyResult ApplyAll(GameFileTransaction transaction)
        {
            if (transaction == null) throw new ArgumentNullException("transaction");
            using (GameTransactionLock.Acquire(transaction.TargetDirectory))
            {
                string target = ModelService != null ? ModelService.TargetDirectory :
                    ExecutableService == null ? null : ExecutableService.TargetDirectory;
                string reason;
                if (!String.Equals(target, transaction.TargetDirectory, StringComparison.OrdinalIgnoreCase) ||
                    !VerifyInputsCurrent(out reason))
                    return new ProfileApplyResult(false, false,
                        "方案与当前目标不一致或预览已过期；没有应用任何模块。",
                        new List<string>(), new List<string>(), new List<string>(), new List<string>());
                return ApplyAllUnderLock(transaction);
            }
        }

        internal bool VerifyWalkerOriginal()
        {
            return WalkerSpeedModelRestore.VerifyOriginal(ModelService, ExecutableService, walkerRestoreIds, ModelPlan);
        }

        internal bool VerifyInputsCurrent(out string reason)
        {
            reason = null;
            if (ModelPlan != null)
            {
                if (ModelService == null || !ModelService.VerifyPlanInputs(ModelPlan, out reason))
                    return false;
            }
            foreach (ExecutablePatchPlan plan in ExecutablePlans)
            {
                if (ExecutableService == null || !ExecutableService.VerifyPlanInput(plan, out reason))
                    return false;
            }

            return true;
        }

        private ProfileApplyResult ApplyAllUnderLock(GameFileTransaction transaction)
        {
            if (transaction == null) throw new ArgumentNullException("transaction");
            if (!CanApplyAll) return new ProfileApplyResult(false, true,
                "方案存在未通过复核的意图或没有文件差异；没有应用任何模块。", new List<string>(),
                new List<string>(), new List<string>(), new List<string>());
            List<string> applied = new List<string>();
            if (ModelPlan != null && ModelPlan.FileChanges.Count > 0) applied.Add("Model");
            if (ExecutablePlans.Any(plan => !String.Equals(plan.InputFingerprint, plan.OutputFingerprint, StringComparison.OrdinalIgnoreCase))) applied.Add("EXE");
            try
            {
                GameFileTransactionResult result = transaction.ApplyAtomically("profile " + profileName, BuildChanges());

                if (result.Succeeded && ModelPlan != null && ModelService != null)
                    ModelService.AcceptVerifiedExternalPlan(ModelPlan);
                if (result.Succeeded && !VerifyWalkerOriginal())
                {
                    DiscardPlans();
                    return new ProfileApplyResult(false, false, "提交后EXE或Model行人移速重读不符合原版；请刷新状态。",
                        applied, result.ChangedFiles, result.RestoredFiles, result.ResidualFiles);
                }
                if (result.Succeeded && application != null)
                    application.ReconcileVerifiedModelPlan(ModelService, ModelPlan);
                DiscardPlans();
                return new ProfileApplyResult(result.Succeeded, result.TargetMatchesExpectedState,
                    result.Message, applied, result.ChangedFiles, result.RestoredFiles, result.ResidualFiles);
            }
            catch (Exception error)
            {
                DiscardPlans();
                return new ProfileApplyResult(false, false, "方案没有完成统一提交：" + error.Message,
                    applied, new List<string>(), new List<string>(), new List<string> { "目标状态已无法确认；请逐文件检查当前目标目录。" });
            }
        }



        public GameFileExportResult ExportAll(GameFileTransaction transaction, string destinationParent)
        {
            if (transaction == null) throw new ArgumentNullException("transaction");
            string target = ModelService != null ? ModelService.TargetDirectory :
                ExecutableService == null ? null : ExecutableService.TargetDirectory;
            string reason;
            if (!CanApplyAll || !String.Equals(target, transaction.TargetDirectory, StringComparison.OrdinalIgnoreCase) ||
                !VerifyInputsCurrent(out reason))
                return new GameFileExportResult(false, "方案不可用、目标不一致或预览已过期；没有生成导出文件。",
                    null, new List<string>(), new List<string>());
            return transaction.ExportAtomically("profile " + profileName, BuildChanges(), destinationParent);
        }

        private void DiscardPlans()
        {
            if (ModelService != null) ModelService.DiscardDraft();
            if (ExecutableService != null) ExecutableService.DiscardDraft();
        }

        private List<GameFileChangeSnapshot> BuildChanges()
        {
            Dictionary<string, GameFileChangeSnapshot> merged = new Dictionary<string, GameFileChangeSnapshot>(StringComparer.OrdinalIgnoreCase);
            if (ModelPlan != null)
                foreach (ModelBatchFileChange change in ModelPlan.FileChanges)
                    Merge(merged, change.RelativePath, change.InputBytes, change.OutputBytes);
            foreach (ExecutablePatchPlan plan in ExecutablePlans)
                if (!String.Equals(plan.InputFingerprint, plan.OutputFingerprint, StringComparison.OrdinalIgnoreCase))
                    Merge(merged, "Zeus.exe", plan.InputBytes, plan.OutputBytes);
            return merged.Values.OrderBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static void Merge(IDictionary<string, GameFileChangeSnapshot> merged,
            string relativePath, byte[] input, byte[] output)
        {
            GameFileChangeSnapshot existing;
            if (!merged.TryGetValue(relativePath, out existing))
            {
                merged.Add(relativePath, new GameFileChangeSnapshot(relativePath, input, output));
                return;
            }
            if (!existing.InputBytes.SequenceEqual(input) || existing.InputBytes.Length != output.Length)
                throw new InvalidDataException("同一文件的功能计划基准或长度不同，无法安全合成：" + relativePath);
            byte[] combined = (byte[])existing.OutputBytes.Clone();
            for (int i = 0; i < input.Length; i++)
            {
                bool newChange = output[i] != input[i];
                bool oldChange = existing.OutputBytes[i] != input[i];
                if (newChange && oldChange && existing.OutputBytes[i] != output[i])
                    throw new InvalidDataException("两个功能计划改写了同一文件的不同目标字节：" + relativePath + " @ 0x" + i.ToString("X", CultureInfo.InvariantCulture));
                if (newChange) combined[i] = output[i];
            }
            merged[relativePath] = new GameFileChangeSnapshot(relativePath, input, combined);
        }

        private static string DescribeMergedChange(GameFileChangeSnapshot change)
        {
            int changedBytes = 0;
            bool showRanges = String.Equals(change.RelativePath, "Zeus.exe", StringComparison.OrdinalIgnoreCase);
            List<string> ranges = new List<string>();
            int rangeCount = 0;
            int start = -1;
            int commonLength = Math.Min(change.InputBytes.Length, change.OutputBytes.Length);
            for (int i = 0; i < commonLength; i++)
            {
                bool differs = change.InputBytes[i] != change.OutputBytes[i];
                if (differs)
                {
                    changedBytes++;
                    if (start < 0) start = i;
                }
                else if (start >= 0)
                {
                    rangeCount++;
                    if (showRanges && ranges.Count < 32)
                        ranges.Add("0x" + start.ToString("X", CultureInfo.InvariantCulture) +
                            "–0x" + (i - 1).ToString("X", CultureInfo.InvariantCulture));
                    start = -1;
                }
            }
            if (start >= 0)
            {
                rangeCount++;
                if (showRanges && ranges.Count < 32)
                    ranges.Add("0x" + start.ToString("X", CultureInfo.InvariantCulture) +
                        "–0x" + (commonLength - 1).ToString("X", CultureInfo.InvariantCulture));
            }
            changedBytes += Math.Abs(change.InputBytes.Length - change.OutputBytes.Length);
            string description = change.RelativePath + "（变化字节 " + changedBytes.ToString(CultureInfo.InvariantCulture) + "）";
            if (showRanges && rangeCount > 0)
            {
                description += Environment.NewLine + "合并区间：" + String.Join("、", ranges.ToArray()) +
                    (rangeCount > ranges.Count ? "等，共 " + rangeCount.ToString(CultureInfo.InvariantCulture) + " 段" : String.Empty);
            }
            return description;
        }
    }

    public sealed class ProfileApplyResult
    {
        public bool Succeeded { get; private set; }
        public bool TargetMatchesExpectedState { get; private set; }
        public string Message { get; private set; }
        public ReadOnlyCollection<string> AppliedModules { get; private set; }
        public ReadOnlyCollection<string> ChangedFiles { get; private set; }
        public ReadOnlyCollection<string> RestoredFiles { get; private set; }
        public ReadOnlyCollection<string> ResidualFiles { get; private set; }
        internal ProfileApplyResult(bool succeeded, bool matches, string message, IList<string> modules,
            IList<string> changed, IList<string> restored, IList<string> residual)
        {
            Succeeded = succeeded; TargetMatchesExpectedState = matches; Message = message;
            AppliedModules = new ReadOnlyCollection<string>(new List<string>(modules));
            ChangedFiles = new ReadOnlyCollection<string>(new List<string>(changed));
            RestoredFiles = new ReadOnlyCollection<string>(new List<string>(restored));
            ResidualFiles = new ReadOnlyCollection<string>(new List<string>(residual));
        }
    }

    public sealed class ZeusUserProfileService
    {
        private readonly ZeusApplicationService application;
        private readonly bool resolutionCandidateTesting;

        public ZeusUserProfileService(ZeusApplicationService application, bool resolutionCandidateTesting)
            : this(application, resolutionCandidateTesting, false)
        {
        }

        public ZeusUserProfileService(ZeusApplicationService application, bool resolutionCandidateTesting,
            bool productionCandidateTesting)
        {
            if (application == null) throw new ArgumentNullException("application");
            this.application = application;
            this.resolutionCandidateTesting = resolutionCandidateTesting;
        }

        public ZeusUserProfile Load(string filePath) { return ZeusUserProfileStore.Load(filePath, application.TargetDirectory); }
        public void Save(string filePath, ZeusUserProfile profile) { ZeusUserProfileStore.Save(filePath, profile, application.TargetDirectory); }

        public ZeusUserProfile CaptureAppliedState(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Trim().Length > 128)
                throw new ArgumentException("方案名称须为 1–128 个字符。", "name");

            using (GameTransactionLock.Acquire(application.TargetDirectory))
            {
                GameVersionIdentity beforeIdentity = RequireProfileIdentity();
                GameVersionIdentity sourceIdentity = application.LoadVersionIdentityCatalog()
                    .Find(beforeIdentity.BaselineSha256);
                if (sourceIdentity == null || sourceIdentity.Family != beforeIdentity.Family ||
                    !sourceIdentity.SupportsModelEditing)
                    throw new InvalidDataException("当前已应用状态的原始版本基准未登记；没有保存不完整方案。");

                ModelCapabilityCatalog modelCatalog = application.LoadModelCapabilities();
                ModelFieldSchema fieldSchema = application.LoadModelFieldSchema();
                ModelEditBatchService modelReader = application.CreateIsolatedModelBatchEditor(modelCatalog, fieldSchema);
                ReadOnlyCollection<ModelBatchValueSnapshot> firstModelRead = modelReader.ReadCurrent();

                ExecutablePatchCatalog executableCatalog = application.LoadExecutablePatchCatalog(beforeIdentity.Family);
                if (!String.Equals(executableCatalog.BaselineExecutableSha256, beforeIdentity.BaselineSha256,
                    StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("EXE 功能目录与当前身份基准不一致；没有保存方案。");
                ExecutablePatchService executableReader = application.CreateIsolatedExecutableEditor(executableCatalog);
                ExecutablePatchInspection firstExecutableRead = executableReader.Inspect();
                if (!firstExecutableRead.SupportedVersion)
                    throw new InvalidDataException("无法确认全部已登记 EXE 功能的当前状态；没有保存方案。原因：" +
                        firstExecutableRead.Message);
                List<ProfileExecutableIntent> executableIntents = CaptureExecutableIntents(
                    executableCatalog, firstExecutableRead);

                ReadOnlyCollection<ModelBatchValueSnapshot> secondModelRead = modelReader.ReadCurrent();
                ExecutablePatchInspection secondExecutableRead = executableReader.Inspect();
                GameVersionIdentity afterIdentity = RequireProfileIdentity();
                EnsureCaptureIsStable(beforeIdentity, afterIdentity, firstExecutableRead,
                    secondExecutableRead, firstModelRead, secondModelRead);

                List<ProfileModelValueIntent> modelIntents = secondModelRead
                    .Where(item => item.CurrentValue != item.BaselineValue)
                    .Select(item => new ProfileModelValueIntent(item.CapabilityId, item.StableAddress,
                        item.Difficulty, item.CurrentValue)).ToList();
                return new ZeusUserProfile(name.Trim(), sourceIdentity.Edition, sourceIdentity.Sha256,
                    modelIntents, executableIntents, null);
            }
        }

        public ProfilePreparation ValidateAndPrepare(ZeusUserProfile profile)
        {
            return ValidateAndPrepare(profile, false);
        }

        internal ProfilePreparation ValidateAndPrepareIsolated(ZeusUserProfile profile)
        {
            return ValidateAndPrepare(profile, true);
        }

        private ProfilePreparation ValidateAndPrepare(ZeusUserProfile profile, bool isolateSharedDrafts)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            List<string> issues = new List<string>();
            List<string> previews = new List<string> { "方案：" + profile.Name };
            ModelEditBatchService modelService = null;
            ModelEditBatchPlan modelPlan = null;
            ExecutablePatchService executableService = null;
            List<ExecutablePatchPlan> executablePlans = new List<ExecutablePatchPlan>();
            ModelCapabilityCatalog catalog = null;
            string[] walkerClosed = new string[0];
            GameVersionIdentity sourceIdentity = null;
            GameVersionIdentity targetIdentity = null;
            try
            {
                catalog = application.LoadModelCapabilities();
                GameVersionIdentityCatalog identityCatalog = application.LoadVersionIdentityCatalog();
                sourceIdentity = identityCatalog.Find(profile.BaselineExecutableSha256);
                if (sourceIdentity == null)
                    throw new InvalidDataException("方案来源 EXE SHA-256 未登记；拒绝导入未知来源方案。");
                if ((sourceIdentity.Family != GameVersionFamily.EngGog && sourceIdentity.Family != GameVersionFamily.ChineseCompact) ||
                    !sourceIdentity.SupportsModelEditing)
                    throw new InvalidDataException("方案来源身份未开放 Model 能力（官中本体、b042 或其他版本均不能套用 ENG/compact 方案）。");
                targetIdentity = application.InspectVersionIdentity();
                if (targetIdentity == null || !targetIdentity.SupportsModelEditing ||
                    (targetIdentity.Family != GameVersionFamily.EngGog && targetIdentity.Family != GameVersionFamily.ChineseCompact))
                {
                    string targetMessage = targetIdentity == null ? "无法读取目标身份" :
                        targetIdentity.Edition + " 未开放 Model 数值修改";
                    throw new InvalidDataException("目标身份不支持此方案：" + targetMessage + "；仅已登记 ENG GOG 与 compact 汉化版可重新校验。");
                }
            }
            catch (Exception error)
            {
                issues.Add("目标版本：" + error.Message);
                string identityPreview = "来源身份：" + (sourceIdentity == null ? profile.GameEdition + " / " + profile.BaselineExecutableSha256 : sourceIdentity.Edition + " / " + sourceIdentity.Sha256) +
                    Environment.NewLine + "目标身份：" + (targetIdentity == null ? "无法完整判定" : targetIdentity.Edition + " / " + targetIdentity.Sha256);
                return new ProfilePreparation(profile.Name, "方案：" + profile.Name + Environment.NewLine + identityPreview +
                    Environment.NewLine + "不可用：" + String.Join("；", issues.ToArray()),
                    issues, null, null, null, executablePlans);
            }

            previews.Add("来源身份：" + sourceIdentity.Edition + "（" + sourceIdentity.Family + "；基准 SHA-256=" + sourceIdentity.Sha256 + "）");
            if (!String.Equals(profile.GameEdition, sourceIdentity.Edition, StringComparison.Ordinal))
                previews.Add("方案保存时的来源标签（兼容元数据）：“" + profile.GameEdition + "”；许可身份仍由已登记 SHA-256 确定。");
            previews.Add("目标身份：" + targetIdentity.Edition + "（" + targetIdentity.Family + "；当前 SHA-256=" + targetIdentity.Sha256 + "）");

            ExecutablePatchCatalog targetExecutableCatalog = application.LoadExecutablePatchCatalog(targetIdentity.Family);
            executableService = isolateSharedDrafts
                ? application.CreateIsolatedExecutableEditor(targetExecutableCatalog)
                : application.CreateExecutableEditor(targetExecutableCatalog);
            if (!isolateSharedDrafts) executableService.DiscardDraft();
            if (profile.ExecutableIntents.Any(intent => intent.PatchId == ExecutablePatchService.AnimationPatchId))
            {
                executableService.DiscardDraft();
                executableService = null;
                issues.Add("EXE：慢动画修复已移至汉化工程；本修改器不再应用旧方案中的该功能。");
            }
            else if (profile.ExecutableIntents.Count > 0)
            {
                try
                {
                    Dictionary<string, bool> toggles = profile.ExecutableIntents.Where(item => item.VariantId == null)
                        .ToDictionary(item => item.PatchId, item => item.Enable, StringComparer.Ordinal);
                    Dictionary<string, string> variants = profile.ExecutableIntents.Where(item => item.VariantId != null)
                        .ToDictionary(item => item.PatchId, item => item.VariantId, StringComparer.Ordinal);
                    string tradeVariant;
                    if (variants.TryGetValue(TradeLogisticsPatchCatalog.TradeLogisticsId, out tradeVariant) &&
                        String.Equals(tradeVariant, "3", StringComparison.Ordinal))
                    {
                        variants[TradeLogisticsPatchCatalog.TradeLogisticsId] = "4";
                        previews.Add("EXE：贸易物流单次运输量旧3倍方案将更新为4倍。");
                    }
                    if (profile.ExecutableIntents.Any(intent => RetiredMarketPatchCatalog.IsCandidateId(intent.PatchId) && !MarketStockGeneration3.IsCurrent(intent.VariantId)))
                        previews.Add(RetiredMarketPatchCatalog.RecoveryNotice);
                    ExecutablePatchPlan plan = executableService.CreateUnifiedProfilePlan(toggles, variants, false);
                    executablePlans.Add(plan);
                    previews.Add("EXE 统一组合计划：" + plan.Preview);
                    ExecutablePatchCatalog featureCatalog = application.LoadExecutablePatchCatalog(targetIdentity.Family);
                }
                catch (Exception error)
                {
                    if (executableService != null) executableService.DiscardDraft();
                    executablePlans.Clear();
                    issues.Add("EXE 组合：" + error.Message);
                }
            }
            try
            {
                modelService = isolateSharedDrafts
                    ? application.CreateIsolatedModelBatchEditor(catalog, application.LoadModelFieldSchema())
                    : application.CreateModelBatchEditor(catalog, application.LoadModelFieldSchema());
                if (!isolateSharedDrafts) modelService.DiscardDraft();
                walkerClosed = WalkerSpeedModelRestore.ResolveClosedOptions(profile.ExecutableIntents,
                    executablePlans.SingleOrDefault(), targetExecutableCatalog);
                IList<ProfileModelValueIntent> modelValues = WalkerSpeedModelRestore.CompleteValues(catalog, profile, walkerClosed);
                if (walkerClosed.Length > 0)
                    previews.Add("行人关闭：EXE和对应五难度Model Speed联合恢复登记原版值，包含该范围内的自定义移速。");
                if (modelValues.Count > 0)
                {
                    Dictionary<string, int> values = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (ProfileModelValueIntent intent in modelValues)
                    {
                        ModelValidationCapability capability = catalog.Find(intent.CapabilityId);
                        if (!String.Equals(capability.StableAddress, intent.StableAddress, StringComparison.OrdinalIgnoreCase) ||
                            !String.Equals(capability.Difficulty, intent.Difficulty, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("方案的字段地址或难度与当前能力目录不符：" + intent.CapabilityId);
                        ModelFieldSchemaEntry entry;
                        if (intent.Value == 0 && capability.Field == "MissileRate" && capability.BaselineValue > 0 &&
                            modelService.TryGetFieldSchemaEntry(capability.Id, out entry) &&
                            FigureTargetGroupCatalog.IsPlayerCombatGroup(entry.FigureGroupId))
                            throw new InvalidDataException("方案包含已停用的军事射速0值；请先用射速预设更新为50后重新保存方案。");
                        values.Add(capability.Id, intent.Value);
                    }
                    modelService.SetValues(values);
                    modelPlan = modelService.CreatePlan();
                    previews.Add("Model：" + modelPlan.Preview);
                }
            }
            catch (Exception error)
            {
                if (modelService != null) modelService.DiscardDraft();
                modelService = null;
                modelPlan = null;
                issues.Add("Model：" + error.Message);
            }
            if (profile.ResolutionMode != null)
                issues.Add("分辨率已移至汉化工程；旧方案意图仅供查看，本修改器不再生成写入计划。");
            previews.AddRange(issues.Select(item => "不可用：" + item));
            if (previews.Count == 1) previews.Add("方案没有待应用变更。");
            return new ProfilePreparation(profile.Name, String.Join(Environment.NewLine + Environment.NewLine, previews.ToArray()),
                issues, modelService, modelPlan, executableService, executablePlans, walkerClosed, application);
        }

        private GameVersionIdentity RequireProfileIdentity()
        {
            GameVersionIdentity identity = application.InspectVersionIdentity();
            if (identity == null || !identity.SupportsModelEditing ||
                (identity.Family != GameVersionFamily.EngGog && identity.Family != GameVersionFamily.ChineseCompact))
            {
                string message = identity == null ? "无法读取目标身份" : identity.Edition + " 未开放 Model 数值修改";
                throw new InvalidDataException("当前目标身份不能完整捕获方案：" + message + "；没有保存方案。");
            }
            return identity;
        }

        private static List<ProfileExecutableIntent> CaptureExecutableIntents(
            ExecutablePatchCatalog catalog, ExecutablePatchInspection inspection)
        {
            List<ProfileExecutableIntent> intents = new List<ProfileExecutableIntent>();
            // A saved selection is an explicit snapshot, including unchecked
            // units. Profiles without these intents still preserve current choices.
            foreach(var option in WalkerSpeedPatchCatalog.Options)
            {
                var state=inspection.StateFor(option.Id);
                if(state!=ExecutablePatchState.Original && state!=ExecutablePatchState.Applied)
                    throw new InvalidDataException("行人单位选择状态未知，未保存方案。");
                intents.Add(new ProfileExecutableIntent(option.Id,state==ExecutablePatchState.Applied ? "enabled" : "original"));
            }
            bool allFood = ExecutableFeatureGroupRules.TargetIds(ExecutableFeatureGroupRules.FoodId)
                .All(id => inspection.StateFor(id) == ExecutablePatchState.Applied);
            bool unifiedUnlimited = inspection.StateFor(AnnualTradePatchCatalog.UnlimitedId) == ExecutablePatchState.Applied &&
                inspection.StateFor(AnnualTradePatchCatalog.QuantityId) == ExecutablePatchState.Original;
            if (allFood) intents.Add(new ProfileExecutableIntent(ExecutableFeatureGroupRules.FoodId, true));
            if (unifiedUnlimited) intents.Add(new ProfileExecutableIntent(AnnualTradePatchCatalog.QuantityId, "unlimited"));
            foreach (ExecutablePatchDefinition definition in catalog.Definitions)
            {
                if(WalkerSpeedPatchCatalog.Options.Any(x=>x.Id==definition.Id) || definition.IsRecoveryOnly) continue;
                if (allFood && ExecutableFeatureGroupRules.TargetIds(ExecutableFeatureGroupRules.FoodId).Contains(definition.Id)) continue;
                if (unifiedUnlimited && definition.Id == AnnualTradePatchCatalog.UnlimitedId) continue;
                ExecutablePatchState state = inspection.StateFor(definition.Id);
                if (state == ExecutablePatchState.Original) continue;
                if (state != ExecutablePatchState.Applied)
                    throw new InvalidDataException("EXE 功能状态未知、部分应用或冲突；没有保存方案：" + definition.Id + " / " + state);
                if (BatchBComponentRules.IsComponentId(definition.Id) || definition.Id==RetiredMarketPatchCatalog.CargoId) continue;
                if (definition.HasSelectableVariants)
                {
                    string variantId = inspection.VariantFor(definition.Id);
                    if (String.IsNullOrEmpty(variantId) || definition.FindVariant(variantId) == null ||
                        String.Equals(variantId, "original", StringComparison.Ordinal))
                        throw new InvalidDataException("无法确认已应用 EXE 功能的实际档位；没有保存方案：" + definition.Id);
                    intents.Add(new ProfileExecutableIntent(definition.Id, variantId));
                }
                else intents.Add(new ProfileExecutableIntent(definition.Id, true));
            }
            return intents;
        }

        private static void EnsureCaptureIsStable(GameVersionIdentity beforeIdentity,
            GameVersionIdentity afterIdentity, ExecutablePatchInspection beforeExecutable,
            ExecutablePatchInspection afterExecutable, IList<ModelBatchValueSnapshot> beforeModel,
            IList<ModelBatchValueSnapshot> afterModel)
        {
            if (afterIdentity == null || !String.Equals(beforeIdentity.Sha256, afterIdentity.Sha256,
                StringComparison.OrdinalIgnoreCase) || beforeIdentity.Family != afterIdentity.Family ||
                !String.Equals(beforeIdentity.BaselineSha256, afterIdentity.BaselineSha256,
                    StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(beforeExecutable.Fingerprint, afterExecutable.Fingerprint,
                    StringComparison.OrdinalIgnoreCase) || !afterExecutable.SupportedVersion)
                throw new IOException("方案读取期间 EXE 或版本身份发生变化；没有保存拼接状态，请重试。");

            Dictionary<string, ModelBatchValueSnapshot> firstById = beforeModel.ToDictionary(
                item => item.CapabilityId, StringComparer.Ordinal);
            if (afterModel.Count != beforeModel.Count)
                throw new IOException("方案读取期间 Model 能力快照不完整；没有保存拼接状态，请重试。");
            foreach (ModelBatchValueSnapshot item in afterModel)
            {
                ModelBatchValueSnapshot prior;
                if (!firstById.TryGetValue(item.CapabilityId, out prior) ||
                    !String.Equals(prior.StableAddress, item.StableAddress, StringComparison.Ordinal) ||
                    !String.Equals(prior.Difficulty, item.Difficulty, StringComparison.Ordinal) ||
                    prior.CurrentValue != item.CurrentValue || prior.BaselineValue != item.BaselineValue)
                    throw new IOException("方案读取期间 Model 文件或字段发生变化；没有保存拼接状态，请重试：" +
                        item.CapabilityId);
            }
        }
    }

}
