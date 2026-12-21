using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    // Session-only targets for one directory. Staging never opens a game file.
    // Preview composes all outputs in memory; Apply crosses exactly one transaction boundary.
    internal sealed partial class UnifiedPendingChanges
    {
        private readonly ZeusApplicationService application;
        private readonly object gate = new object();
        private readonly Dictionary<string, object> installationTargets = new Dictionary<string, object>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> executableTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> observedExecutable = new Dictionary<string, string>(StringComparer.Ordinal);
        private bool observedPauseNeedsUpgrade;
        private bool observedQolNeedsUpgrade;
        private readonly HashSet<string> walkerCloseRequests = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int?> walkerPreviousTargets = new Dictionary<string, int?>(StringComparer.Ordinal);
        private readonly HashSet<string> walkerIndependentFields = new HashSet<string>(StringComparer.Ordinal);
        private UnifiedTargetState observedInstallation;
        private bool ddrawKnown;
        private ModelEditBatchService model;
        private ModelQuickToggleService quick;
        private long revision;
        private bool discarding;
        private string invalidationReason;
        private ReadOnlyCollection<ModelQuickToggleState> cachedActualModelStates;
        private readonly Dictionary<string, bool> enabledFeatures = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> pendingFeatures = new Dictionary<string, bool>(StringComparer.Ordinal);
        internal event EventHandler Changed;

        internal UnifiedPendingChanges(ZeusApplicationService application)
        { if (application == null) throw new ArgumentNullException("application"); this.application = application; }

        internal long Revision { get { lock (gate) return revision; } }
        internal bool HasChanges { get { return PendingSettingCount != 0; } }
        internal int PendingSettingCount
        {
            get { lock (gate) return installationTargets.Count + executableTargets.Count +
                (model == null ? 0 : model.DraftValues.Count) + walkerCloseRequests.Count(id => !executableTargets.ContainsKey(id)); }
        }
        internal IDictionary<string, string> ExecutableTargets
        { get { lock (gate) return new Dictionary<string, string>(executableTargets, StringComparer.Ordinal); } }
        internal UnifiedTargetState InstallationTarget
        {
            get
            {
                lock (gate)
                {
                    if (observedInstallation == null) return null;
                    UnifiedTargetState target = observedInstallation.Copy();
                    foreach (KeyValuePair<string, object> item in installationTargets) SetInstallationValue(target, item.Key, item.Value);
                    return target;
                }
            }
        }

        internal void BindModel(ModelEditBatchService service)
        {
            if (Object.ReferenceEquals(model, service)) return;
            if (model != null) { model.DraftChanged -= ModelChanged; model.DraftFieldsChanged -= ModelFieldsChanged; }
            walkerPreviousTargets.Clear(); walkerIndependentFields.Clear();
            model = service;
            quick = null; cachedActualModelStates = null; enabledFeatures.Clear(); pendingFeatures.Clear();
            if (model != null) { model.DraftChanged += ModelChanged; model.DraftFieldsChanged += ModelFieldsChanged; }
        }

        private void ModelFieldsChanged(IEnumerable<string> fields)
        {
            if (discarding) return;
            lock (gate)
            {
                if (fields == null) { walkerIndependentFields.UnionWith(walkerPreviousTargets.Keys); walkerPreviousTargets.Clear(); }
                else foreach (string id in fields) if (walkerPreviousTargets.Remove(id)) walkerIndependentFields.Add(id);
            }
        }

        private void ModelChanged(object sender, EventArgs args)
        { if (!discarding) Touch(); }

        private void Touch()
        {
            lock (gate) { revision++; enabledFeatures.Clear(); pendingFeatures.Clear(); cachedActualModelStates = null; }
            EventHandler handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        internal void ObserveInstallation(UnifiedInstallInspection inspection)
        {
            if (inspection == null || !inspection.Supported || inspection.State == null) return;
            lock (gate)
            {
                enabledFeatures.Clear();
                observedInstallation = inspection.State.Copy();
                ddrawKnown = inspection.DDrawKnown;
                observedQolNeedsUpgrade = inspection.QolNeedsUpgrade;
            }
        }

        internal void ObserveExecutable(ExecutablePatchInspection inspection)
        {
            if (inspection == null || !inspection.SupportedVersion) return;
            lock (gate)
            {
                enabledFeatures.Clear(); cachedActualModelStates = null;
                observedExecutable.Clear();
                observedPauseNeedsUpgrade = inspection.RequiresByteLayoutUpgrade(ConvenienceRulePatchCatalog.LoadPauseAfterLoadId);
                foreach (KeyValuePair<string, ExecutablePatchState> item in inspection.PatchStates)
                {
                    if (item.Value == ExecutablePatchState.Original) observedExecutable[item.Key] = "original";
                    else if (item.Value == ExecutablePatchState.Applied)
                        observedExecutable[item.Key] = inspection.VariantFor(item.Key) ?? "enabled";
                }
            }
        }

        internal void StageInstallation(UnifiedTargetState target)
        {
            if (target == null) throw new ArgumentNullException("target");
            lock (gate)
            {
                if (observedInstallation == null) throw new InvalidOperationException("请先读取实际汉化与修复状态。");
                if (!ddrawKnown) throw new InvalidOperationException("cnc-ddraw 状态未知，请按具体功能暂存目标。");
                foreach (string field in InstallationFields) StageInstallationValue(field, InstallationValue(target, field));
            }
            Touch();
        }

        internal void StageInstallationField(string field, object value)
        {
            field = field != null && field.StartsWith("UnifiedTargetState.", StringComparison.Ordinal)
                ? field.Substring("UnifiedTargetState.".Length) : field;
            lock (gate)
            {
                if (observedInstallation == null) throw new InvalidOperationException("请先读取实际汉化与修复状态。");
                StageInstallationValue(field, value);
            }
            Touch();
        }

        // The visible animation repair switch stages both existing recipes as
        // one user action. Observation and recovery retain their separate values.
        internal void StageAnimationRepairs(bool enabled)
        {
            lock (gate)
            {
                if (observedInstallation == null) throw new InvalidOperationException("请先读取实际汉化与修复状态。");
                StageInstallationValue("Animation", enabled);
                StageInstallationValue("AnimationFreeze", enabled);
            }
            Touch();
        }

        internal bool HasInstallationFieldTarget(string field)
        {
            if (field != null && field.StartsWith("UnifiedTargetState.", StringComparison.Ordinal)) field = field.Substring(19);
            lock (gate) return installationTargets.ContainsKey(field ?? String.Empty);
        }

        internal void InvalidateForExternalIdentity(string reason)
        { lock (gate) invalidationReason = reason; Touch(); }

        private void StageInstallationValue(string field, object value)
        {
            UnifiedTargetState validated = observedInstallation.Copy();
            SetInstallationValue(validated, field, value);
            object normalized = InstallationValue(validated, field);
            bool upgradeQol = observedQolNeedsUpgrade && (((field == "KeyboardRemapping" || field == "CityExport") && Object.Equals(normalized, true)) || (field == "Resolution" && normalized != null));
            if (!upgradeQol && !(field == "DDraw" && !ddrawKnown) && Object.Equals(normalized, InstallationValue(observedInstallation, field)))
                installationTargets.Remove(field);
            else installationTargets[field] = normalized;
        }

        internal void StageExecutable(ExecutableFeatureUiIntent intent)
        {
            if (intent == null) throw new ArgumentNullException("intent");
            lock (gate)
            {
                foreach (KeyValuePair<string, string> item in intent.MemoryPlanTargets)
                {
                    string actual;
                    bool upgradePause = observedPauseNeedsUpgrade && item.Key == ConvenienceRulePatchCatalog.LoadPauseAfterLoadId && item.Value == "enabled";
                    if (!upgradePause && observedExecutable.TryGetValue(item.Key, out actual) && actual == item.Value) executableTargets.Remove(item.Key);
                    else executableTargets[item.Key] = item.Value;
                    if (WalkerSpeedPatchCatalog.Options.Any(option => option.Id == item.Key))
                    {
                        if (item.Value == "original") walkerCloseRequests.Add(item.Key);
                        else walkerCloseRequests.Remove(item.Key);
                    }
                }
                StageWalkerModelTargets(intent.MemoryPlanTargets);
            }
            Touch();
        }

        private void StageWalkerModelTargets(IDictionary<string, string> targets)
        {
            if (!WalkerSpeedPatchCatalog.Options.Any(option => targets.ContainsKey(option.Id)) || model == null || model.ObservedValues.Count == 0) return;
            ReconcileWalkerModelTargets(null, targets.Any(item => WalkerSpeedPatchCatalog.Options.Any(option => option.Id == item.Key) && item.Value == "original"));
        }

        // A closing choice owns only the baseline targets it derives. Reopening a
        // walker restores the previous session intent, unless the user subsequently
        // edited that field. Last-option closure temporarily owns the expanded scope.
        private void ReconcileWalkerModelTargets(ISet<string> protectedFields, bool reassertClosingChoice)
        {
            if (model == null || model.ObservedValues.Count == 0) return;
            string[] closed = walkerCloseRequests.ToArray();
            bool allClosed = closed.Length > 0 && WalkerSpeedPatchCatalog.Options.All(option =>
            {
                string value;
                return (executableTargets.TryGetValue(option.Id, out value) || observedExecutable.TryGetValue(option.Id, out value)) && value == "original";
            });
            if (allClosed) closed = WalkerSpeedPatchCatalog.Options.Select(option => option.Id).ToArray();
            var baseline = WalkerSpeedModelRestore.Targets(application.LoadModelCapabilities(), closed);
            if (reassertClosingChoice) foreach (var item in baseline) walkerIndependentFields.Remove(item.Id);
            var desired = baseline.Where(item => !walkerIndependentFields.Contains(item.Id) && (protectedFields == null || !protectedFields.Contains(item.Id)))
                .ToDictionary(item => item.Id, item => item.BaselineValue, StringComparer.Ordinal);
            var withdrawn = walkerPreviousTargets.Where(item => !desired.ContainsKey(item.Key))
                .ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
            var observed = model.ObservedValues;
            discarding = true;
            try
            {
                if (withdrawn.Count > 0) model.RestoreDraftTargets(withdrawn);
                foreach (string id in withdrawn.Keys) walkerPreviousTargets.Remove(id);
                var draft = model.DraftValues;
                foreach (KeyValuePair<string, int> item in desired)
                    if (!walkerPreviousTargets.ContainsKey(item.Key))
                    {
                        int previous;
                        walkerPreviousTargets[item.Key] = draft.TryGetValue(item.Key, out previous) ? (int?)previous : null;
                    }
                if (desired.Count > 0) model.SetValues(desired);
            }
            finally { discarding = false; }
            // No actual or session change means the explicit close is a no-op.
            // With the last option closed, a residue anywhere keeps its initiating
            // close request, so re-enabling that option can withdraw the whole scope.
            foreach (string id in walkerCloseRequests.ToArray())
            {
                var scope = allClosed ? baseline : WalkerSpeedModelRestore.Targets(application.LoadModelCapabilities(), new[] { id });
                if (!executableTargets.ContainsKey(id) && scope.All(item => observed.ContainsKey(item.Id) && observed[item.Id] == item.BaselineValue))
                    walkerCloseRequests.Remove(id);
            }
            if (walkerCloseRequests.Count == 0)
                foreach (string id in walkerPreviousTargets.Where(item => !item.Value.HasValue).Select(item => item.Key).ToArray())
                    walkerPreviousTargets.Remove(id);
        }

        internal string GetExecutableTarget(string physicalId)
        { lock (gate) { string value; return executableTargets.TryGetValue(physicalId, out value) ? value : null; } }

        internal void StageModelPreset(string definitionId, bool enabled)
        {
            RequireBoundModel();
            model.SetValues(Quick.GetPendingTargets(definitionId, enabled));
        }

        internal void StageGameplayModelPreset(string definitionId, bool enabled)
        {
            RequireBoundModel();
            model.SetValues(GameplayModelPresetCatalog.BuildTargets(Quick, definitionId, enabled));
        }

        private ModelQuickToggleService Quick
        { get { RequireBoundModel(); if (quick == null) throw new InvalidOperationException("请先在后台读取预设状态。"); return quick; } }
        private void RequireBoundModel()
        { if (model == null) throw new InvalidOperationException("请先在后台读取数值状态。"); }

        internal ModelQuickToggleState GetModelPresetTargetState(string definitionId)
        { return Quick.ReadCachedStates(true).FirstOrDefault(item => item.Definition.Id == ModelDefinitionKey(definitionId)); }
        internal bool HasModelPresetChanges(string definitionId)
        { return model != null && Quick.HasPendingChanges(ModelDefinitionKey(definitionId)); }

        internal bool IsFeaturePending(string key)
        {
            if (String.IsNullOrEmpty(key)) return false;
            lock (gate) { bool value; if (!pendingFeatures.TryGetValue(key, out value)) { value = ComputeFeaturePending(key); pendingFeatures[key] = value; } return value; }
        }
        private bool ComputeFeaturePending(string key)
        {
            if (String.IsNullOrEmpty(key)) return false;
            lock (gate)
            {
                string field = InstallationKey(key);
                if (field != null) return installationTargets.ContainsKey(field);
                ExecutableFeatureUiDefinition exe = ExecutableFeatureUiPresentation.Find(key);
                if (exe != null) return FeatureTargetKeys(exe).Any(id => executableTargets.ContainsKey(id) || walkerCloseRequests.Contains(id));
                if (model == null) return false;
                if (key.StartsWith("custom:", StringComparison.Ordinal))
                { var draft = model.DraftValues; return model.Capabilities.Any(item => item.Section == key.Substring(7) && draft.ContainsKey(item.Id)); }
                if (quick == null) return false;
                return ModelDefinitionsForKey(key).Any(id => Quick.HasPendingChanges(id));
            }
        }

        internal bool IsFeatureEnabled(string key)
        {
            if (String.IsNullOrEmpty(key)) return false;
            lock (gate) { bool value; if (!enabledFeatures.TryGetValue(key, out value)) { value = ComputeFeatureEnabled(key); enabledFeatures[key] = value; } return value; }
        }
        private bool ComputeFeatureEnabled(string key)
        {
            if (String.IsNullOrEmpty(key)) return false;
            lock (gate)
            {
                string field = InstallationKey(key);
                if (field != null)
                {
                    if (observedInstallation == null || (field == "DDraw" && !ddrawKnown)) return false;
                    object actual = InstallationValue(observedInstallation, field);
                    return actual is bool ? (bool)actual : actual is int ? (int)actual != 0 : actual != null;
                }
                ExecutableFeatureUiDefinition exe = ExecutableFeatureUiPresentation.Find(key);
                if (exe != null) return FeatureTargetKeys(exe).Any(id => observedExecutable.ContainsKey(id) && observedExecutable[id] != "original");
                if (model == null) return false;
                if (key.StartsWith("custom:", StringComparison.Ordinal))
                { var observed = model.ObservedValues; return model.Capabilities.Any(item => item.Section == key.Substring(7) && observed.ContainsKey(item.Id) && observed[item.Id] != item.BaselineValue); }
                if (quick == null) return false;
                if (key == "model:" + GameplayModelPresetCatalog.EliteGroup)
                    return ReadEliteStates().Any(item => item.Available && item.Enabled);
                HashSet<string> ids = new HashSet<string>(ModelDefinitionsForKey(key), StringComparer.Ordinal);
                if (cachedActualModelStates == null) cachedActualModelStates = Quick.ReadCachedStates(false);
                return cachedActualModelStates.Any(item => ids.Contains(item.Definition.Id) && item.Available && item.Enabled);
            }
        }

        private static string InstallationKey(string key)
        {
            if (key.StartsWith("UnifiedTargetState.", StringComparison.Ordinal)) key = key.Substring(19);
            return InstallationFields.Contains(key) ? key : null;
        }
        private IEnumerable<string> ModelDefinitionsForKey(string key)
        {
            if (key.StartsWith("model:", StringComparison.Ordinal))
            {
                ModelQuickToggleUiGroup group = GameplayModelPresetCatalog.BuildGroups(Quick.Definitions).FirstOrDefault(item => item.Id == key.Substring(6));
                return group == null ? new string[0] : group.Options.SelectMany(item =>
                    GameplayModelPresetCatalog.DefinitionIds(item.Definition.Id)).ToArray();
            }
            string definition = ModelDefinitionKey(key);
            return Quick.Definitions.Where(item => item.Id == definition).Select(item => item.Id).ToArray();
        }
        private IList<ModelQuickToggleState> ReadEliteStates()
        {
            if (cachedActualModelStates == null) cachedActualModelStates = Quick.ReadCachedStates(false);
            var group = GameplayModelPresetCatalog.BuildGroups(Quick.Definitions)
                .First(item => item.Id == GameplayModelPresetCatalog.EliteGroup);
            return GameplayModelPresetCatalog.ReadStates(group,
                cachedActualModelStates.ToDictionary(item => item.Definition.Id, StringComparer.Ordinal));
        }
        private static string ModelDefinitionKey(string key)
        { return key != null && key.StartsWith("single:", StringComparison.Ordinal) ? key.Substring(7) : key; }
        private static IEnumerable<string> FeatureTargetKeys(ExecutableFeatureUiDefinition definition)
        {
            string variant = definition.HasTierSelector ? definition.Options[0].VariantId : definition.EnabledVariantId;
            return ExecutableFeatureUiPresentation.BuildIntent(definition, true, variant).MemoryPlanTargets.Keys;
        }

        internal void DiscardAll()
        {
            lock (gate)
            {
                installationTargets.Clear(); executableTargets.Clear(); walkerCloseRequests.Clear(); walkerPreviousTargets.Clear(); walkerIndependentFields.Clear(); invalidationReason = null;
                discarding = true;
                try { if (model != null) model.DiscardDraft(); }
                finally { discarding = false; }
            }
            Touch();
        }

        internal UnifiedPendingPlan Preview(IEnumerable<string> approvedPaths = null)
        {
            long capturedRevision;
            Dictionary<string, object> install;
            Dictionary<string, string> exe;
            Dictionary<string, int> values;
            string[] walkerClosed;
            lock (gate)
            {
                capturedRevision = revision;
                install = new Dictionary<string, object>(installationTargets, StringComparer.Ordinal);
                exe = new Dictionary<string, string>(executableTargets, StringComparer.Ordinal);
                values = model == null ? new Dictionary<string, int>() : new Dictionary<string, int>(model.DraftValues, StringComparer.Ordinal);
                walkerClosed = walkerCloseRequests.ToArray();
            }
            UnifiedPendingPlan result = new UnifiedPendingPlan { Owner = this, Revision = capturedRevision };
            List<string> changes = new List<string>(), warnings = new List<string>(), conflicts = new List<string>();
            try
            {
                BackgroundOperationScope.Stage("正在核对全部待执行目标…");
                if (invalidationReason != null) throw new InvalidOperationException(invalidationReason);
                string root = application.TargetDirectory;
                if (UnifiedInstallationTransaction.NeedsRecovery(root)) throw new IOException("请先恢复未完成操作。");
                byte[] originalExe = application.OperationFiles.ReadAllBytes(Path.Combine(root, "Zeus.exe"));
                UnifiedExecutableState verifiedExe = UnifiedExecutableCore.Inspect(originalExe);
                if (!verifiedExe.Supported) throw new InvalidDataException(verifiedExe.Message);
                result.ExecutableOutput = originalExe;
                result.ExecutableFingerprint = ModelEditService.Sha256(originalExe);
                foreach (string id in walkerClosed) exe[id] = "original";
                ExecutablePatchPlan executable = exe.Count == 0 ? null : PrepareExecutable(exe, originalExe);
                if (executable != null)
                {
                    changes.Add(executable.Preview);
                    walkerClosed = WalkerSpeedModelRestore.ResolveClosedOptions(exe.Select(item => new ProfileExecutableIntent(item.Key, item.Value)),
                        executable, application.LoadExecutablePatchCatalog());
                }
                if (walkerClosed.Length > 0)
                {
                    EnsureModelObserved();
                    foreach (ModelValidationCapability target in WalkerSpeedModelRestore.Targets(application.LoadModelCapabilities(), walkerClosed))
                    {
                        int requested;
                        if (values.TryGetValue(target.Id, out requested) && requested != target.BaselineValue)
                            throw new InvalidDataException("行人移速关闭与待执行自定义数值冲突：" + target.ObjectName + " / " + target.Difficulty + " / Speed。");
                        values[target.Id] = target.BaselineValue;
                    }
                    warnings.Add("关闭行人移速同时恢复所选范围五难度 Model Speed 原版值，包含此前自定义值。");
                }
                if (values.Count > 0)
                {
                    RequireBoundModel();
                    result.ModelService = model;
                    result.ModelPlan = model.CreateDetachedPlan(values);
                    changes.Add(result.ModelPlan.Preview);
                    foreach (ModelBatchFileChange file in result.ModelPlan.FileChanges)
                        result.FileChanges.Add(new GameFileChangeSnapshot(file.RelativePath, file.InputBytes, file.OutputBytes));
                }
                if (install.Count > 0)
                {
                    UnifiedInstallerService installer = new UnifiedInstallerService(root);
                    UnifiedInstallInspection current = installer.Inspect();
                    if (!current.Supported || current.State == null) throw new InvalidDataException(current.Message);
                    if (!current.DDrawKnown && !install.ContainsKey("DDraw"))
                        throw new InvalidDataException("cnc-ddraw 实际状态未知；其它目标已保留，请明确选择无边框组件目标后重新检查。");
                    UnifiedTargetState target = current.State.Copy();
                    foreach (KeyValuePair<string, object> item in install) SetInstallationValue(target, item.Key, item.Value);
                    UnifiedInstallPlan mixed = installer.Preview(target, approvedPaths);
                    result.Installation = mixed;
                    changes.AddRange(mixed.Changes); warnings.AddRange(mixed.Warnings); conflicts.AddRange(mixed.Conflicts);
                    if (!mixed.CanApply && mixed.Conflicts.Count == 0) throw new InvalidDataException(mixed.Description);
                    if (mixed.Errors.Count > 0) throw new InvalidDataException(mixed.Description);
                    UnifiedCapturedFile captured;
                    if (!mixed.Captured.TryGetValue("Zeus.exe", out captured) || captured.Hash != result.ExecutableFingerprint)
                        throw new IOException("生成组合预览期间 EXE 已发生变化；请重新检查。");
                    if (executable != null)
                    {
                        UnifiedFileTransition installedExe;
                        byte[] input = mixed.Files.TryGetValue("Zeus.exe", out installedExe) ? installedExe.After : originalExe;
                        UnifiedExecutableState installed = UnifiedExecutableCore.Inspect(input);
                        if (!installed.Supported) throw new InvalidDataException(installed.Message);
                        ExecutablePatchCatalog destination = installed.Family == GameVersionFamily.ChineseCompact
                            ? ExecutablePatchCatalog.ForChineseCompact() : ExecutablePatchCatalog.ForEngGog();
                        byte[] composed = ExecutablePatchService.CreateCombinedPlan(input, destination, executable.TargetVariants).OutputBytes;
                        AddTransition(mixed, "Zeus.exe", originalExe, composed, "exe");
                        UpdateExecutableMetadata(mixed, composed);
                    }
                    UnifiedFileTransition finalExecutable;
                    if (mixed.Files.TryGetValue("Zeus.exe", out finalExecutable)) result.ExecutableOutput = finalExecutable.After;
                    foreach (GameFileChangeSnapshot file in result.FileChanges)
                        AddTransition(mixed, file.RelativePath, file.InputBytes, file.OutputBytes, "modification");
                    if (result.ModelPlan != null) CaptureModelInputs(mixed, result.ModelPlan);
                    mixed.CanApply = mixed.Errors.Count == 0 && mixed.Conflicts.Count == 0;
                    UnifiedInstallationTransaction.ValidateOperationPaths(root, mixed.Files.Values, mixed.CaptureInitial, mixed.ConfigBackup);
                }
                else if (executable != null)
                {
                    result.ExecutableOutput = executable.OutputBytes;
                    if (executable.InputFingerprint != executable.OutputFingerprint)
                        result.FileChanges.Add(new GameFileChangeSnapshot("Zeus.exe", executable.InputBytes, executable.OutputBytes));
                }
                result.SettingCount = install.Count + exe.Count + (result.ModelPlan == null ? 0 :
                    result.ModelPlan.Values.Count(item => item.ProposedValue.HasValue && item.ProposedValue.Value != item.CurrentValue));
                string[] paths = result.Installation == null ? result.FileChanges.Select(item => item.RelativePath).ToArray() : result.Installation.Files.Keys.ToArray();
                result.ChangedFiles = ReadOnly(paths.OrderBy(item => item, StringComparer.OrdinalIgnoreCase));
                result.Verified = conflicts.Count == 0 && Revision == capturedRevision;
                result.CanApply = result.Verified && (result.ChangedFiles.Count > 0 || (result.Installation != null && result.Installation.StateChanged));
                result.Description = "待执行设置 " + result.SettingCount + " 项；实际文件变化 " + result.ChangedFiles.Count + " 个。";
                if (Revision != capturedRevision) result.Description += "目标已变化，请重新检查。";
                else if (result.ChangedFiles.Count == 0) result.Description += "当前文件已符合目标，没有需要执行的修改。";
            }
            catch (Exception error)
            {
                if (error is OperationCanceledException) throw;
                result.Verified = false; result.CanApply = false; result.Description = "统一检查未通过：" + error.Message;
                warnings.Add(error.Message);
            }
            result.Changes = ReadOnly(changes); result.Warnings = ReadOnly(warnings); result.Conflicts = ReadOnly(conflicts);
            if (result.ChangedFiles == null) result.ChangedFiles = ReadOnly(new string[0]);
            return result;
        }

        internal UnifiedOperationResult Apply(UnifiedPendingPlan plan)
        {
            if (invalidationReason != null) return Failure(invalidationReason);
            if (plan == null || !Object.ReferenceEquals(plan.Owner, this) || !plan.CanApply || plan.Consumed || plan.Revision != Revision)
                return Failure("检查结果已失效，请重新检查全部待执行修改。");
            plan.Consumed = true;
            UnifiedOperationResult committed;
            using (GameTransactionLock.Acquire(application.TargetDirectory))
            {
                if (ModelEditService.Sha256(application.OperationFiles.ReadAllBytes(Path.Combine(application.TargetDirectory, "Zeus.exe"))) != plan.ExecutableFingerprint)
                    return Failure("检查后 EXE 已变化；没有写入，请重新检查。");
                string reason;
                if (plan.ModelPlan != null && !plan.ModelService.VerifyPlanInputs(plan.ModelPlan, out reason)) return Failure(reason);
                if (plan.Installation != null) committed = new UnifiedInstallerService(application.TargetDirectory).Apply(plan.Installation);
                else
                {
                    GameFileTransactionResult transaction = application.CreateFileTransaction().ApplyAtomically("统一待执行修改", plan.FileChanges);
                    committed = new UnifiedOperationResult { Succeeded = transaction.Succeeded, Message = transaction.Message };
                }
            }
            if (!committed.Succeeded) return committed;
            try { DiscardAll(); }
            catch (Exception error) { committed.Message += " 文件已提交，但界面更新失败：" + error.Message + "；请重新读取，勿重复执行。"; }
            try
            {
                if (plan.ModelPlan != null) plan.ModelService.AcceptVerifiedExternalPlan(plan.ModelPlan);
                application.ReconcileManagedRestore(plan.ChangedFiles);
            }
            catch (Exception error) { committed.Message += " 文件已提交，但编辑器状态重读失败：" + error.Message + "；请重新读取，勿重复执行。"; }
            return committed;
        }

        private ExecutablePatchPlan PrepareExecutable(IDictionary<string, string> targets, byte[] original)
        {
            ExecutablePatchCatalog catalog = application.LoadExecutablePatchCatalog();
            ExecutablePatchService service = application.CreateIsolatedExecutableEditor(catalog);
            Dictionary<string, bool> toggles = new Dictionary<string, bool>(StringComparer.Ordinal);
            Dictionary<string, string> variants = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> item in targets)
            {
                ExecutablePatchDefinition definition = catalog.Find(item.Key);
                if (definition.HasSelectableVariants) variants[item.Key] = item.Value;
                else if (item.Value == "original" || item.Value == "enabled") toggles[item.Key] = item.Value != "original";
                else throw new InvalidDataException("功能目标未登记：" + item.Key + "=" + item.Value);
            }
            ExecutableReadSnapshot snapshot = new ExecutableReadSnapshot(service, original, ExecutablePatchService.InspectBytes(original, catalog));
            return service.CreateUnifiedProfilePlanFromSnapshot(toggles, variants, false, snapshot);
        }

        // This entry is only called by background preparation, never by a setter.
        internal void EnsureModelObserved()
        {
            if (model == null) BindModel(application.CreateModelBatchEditor(application.LoadModelCapabilities(), application.LoadModelFieldSchema()));
            if (model.ObservedValues.Count == 0) model.ReadCurrent();
            if (quick == null) quick = application.CreateModelQuickToggleService(application.LoadModelCapabilities(), application.LoadModelFieldSchema());
        }

        private void AddTransition(UnifiedInstallPlan plan, string path, byte[] before, byte[] after, string category)
        { UnifiedInstallPlanComposition.AddTransition(application, plan, path, before, after, category); }

        private void CaptureModelInputs(UnifiedInstallPlan plan, ModelEditBatchPlan inputs)
        { UnifiedInstallPlanComposition.CaptureModelInputs(application, plan, inputs); }

        private static void UpdateExecutableMetadata(UnifiedInstallPlan plan, byte[] bytes)
        { UnifiedInstallPlanComposition.UpdateExecutableMetadata(plan, bytes); }

        private static readonly string[] InstallationFields = { "Chinese", "Resolution", "Animation", "DDraw", "Uncapped", "EntityCapacity", "CustomAdventure", "AnimationFreeze", "KeyboardRemapping", "CityExport" };
        private static object InstallationValue(UnifiedTargetState state, string field)
        {
            switch (field)
            {
                case "Chinese": return state.Chinese; case "Resolution": return state.Resolution;
                case "Animation": return state.Animation; case "DDraw": return state.DDraw; case "Uncapped": return state.Uncapped;
                case "EntityCapacity": return state.EffectiveCapacityRevision; case "CustomAdventure": return state.CustomAdventure; case "AnimationFreeze": return state.AnimationFreeze;
                case "KeyboardRemapping": return state.KeyboardRemapping; case "CityExport": return state.CityExport;
                default: throw new ArgumentException("未知安装设置：" + field);
            }
        }
        private static void SetInstallationValue(UnifiedTargetState state, string field, object value)
        {
            if (!InstallationFields.Contains(field)) throw new ArgumentException("未知安装设置：" + field);
            if (field == "Resolution")
            {
                if (value != null && !(value is string)) throw new ArgumentException("分辨率目标格式无效。");
                state.Resolution = UnifiedExecutableCore.NormalizeResolution((string)value); return;
            }
            if (field == "EntityCapacity") {
                int revision = value is bool ? ((bool)value ? 2 : 0) : value is int ? (int)value : -1;
                if (revision < 0 || revision > 2) throw new ArgumentException("容量目标版本未知。");
                state.EntityCapacity = revision != 0; state.CapacityRevision = revision; return;
            }
            if (!(value is bool)) throw new ArgumentException("开关目标必须明确启用或关闭。");
            bool enabled = (bool)value;
            switch (field)
            {
                case "Chinese": state.Chinese = enabled; break; case "Animation": state.Animation = enabled; break;
                case "DDraw": state.DDraw = enabled; break; case "Uncapped": state.Uncapped = enabled; break;
                case "EntityCapacity": state.EntityCapacity = enabled; break; case "CustomAdventure": state.CustomAdventure = enabled; break;
                case "AnimationFreeze": state.AnimationFreeze = enabled; break;
                case "KeyboardRemapping": state.KeyboardRemapping = enabled; break; case "CityExport": state.CityExport = enabled; break;
            }
        }
        private static ReadOnlyCollection<string> ReadOnly(IEnumerable<string> values)
        { return new ReadOnlyCollection<string>(values.ToList()); }
        private static UnifiedOperationResult Failure(string message)
        { return new UnifiedOperationResult { Succeeded = false, Message = message }; }
    }
}
