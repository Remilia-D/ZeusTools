using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Builds an isolated plan that returns every currently managed Model value
    /// and EXE feature to its registered original state. It deliberately has no
    /// resolution or animation intent, because those regions belong to the
    /// localization project.
    /// </summary>
    public sealed class ManagedOriginalResetService
    {
        private const string ProfileName = "恢复本修改器管理的原版状态";
        private readonly ZeusApplicationService application;

        public ManagedOriginalResetService(ZeusApplicationService application)
        {
            if (application == null) throw new ArgumentNullException("application");
            this.application = application;
        }

        public ManagedOriginalResetPreparation Prepare()
        {
            try
            {
                ZeusUserProfileService profiles = application.CreateUserProfileService(false, true);
                ZeusUserProfile firstCapture = profiles.CaptureAppliedState(ProfileName);
                GameVersionIdentity sourceIdentity = application.LoadVersionIdentityCatalog()
                    .Find(firstCapture.BaselineExecutableSha256);
                if (sourceIdentity == null || !sourceIdentity.SupportsModelEditing ||
                    (sourceIdentity.Family != GameVersionFamily.EngGog &&
                     sourceIdentity.Family != GameVersionFamily.ChineseCompact))
                    throw new InvalidOperationException("当前版本没有完整登记的 Model 与 EXE 原版基准；没有生成恢复计划。");

                ModelCapabilityCatalog modelCatalog = application.LoadModelCapabilities();
                List<ProfileModelValueIntent> modelIntents = modelCatalog.Capabilities
                    .Select(capability => new ProfileModelValueIntent(capability.Id,
                        capability.StableAddress, capability.Difficulty, capability.BaselineValue))
                    .ToList();

                ExecutablePatchCatalog executableCatalog = application.LoadExecutablePatchCatalog(sourceIdentity.Family);
                List<ExecutablePatchDefinition> managedDefinitions = executableCatalog.Definitions
                    .Where(IsManagedResetFeature).ToList();
                if (managedDefinitions.Count == 0)
                    throw new InvalidOperationException("当前版本没有可恢复的本修改器 EXE 功能目录。");

                List<ProfileExecutableIntent> executableIntents = managedDefinitions
                    .Select(CreateOriginalIntent).ToList();

                ZeusUserProfile resetProfile = new ZeusUserProfile(ProfileName,
                    firstCapture.GameEdition, firstCapture.BaselineExecutableSha256,
                    modelIntents, executableIntents, null);
                ProfilePreparation preparation = profiles.ValidateAndPrepareIsolated(resetProfile);
                ZeusUserProfile secondCapture = profiles.CaptureAppliedState(ProfileName);
                if (!HasSameManagedState(firstCapture, secondCapture))
                    throw new InvalidOperationException("恢复计划生成期间受管理的 Model 或 EXE 状态发生变化；请重新读取后再预览。");

                if (preparation.Issues.Count != 0)
                    return ManagedOriginalResetPreparation.Blocked(preparation,
                        preparation.Issues.ToList(), firstCapture.ModelValues.Count,
                        CountExecutableChanges(firstCapture, managedDefinitions));

                return ManagedOriginalResetPreparation.Ready(preparation,
                    CountModelChanges(preparation), CountExecutableChanges(firstCapture, managedDefinitions, preparation),
                    firstCapture.ExecutableIntents.Any(item => TradeStoragePatchCatalog.IsCandidateId(item.PatchId)),
                    preparation.ExecutablePlans.Any(plan => RetiredMarketPatchCatalog.HasApplied(
                        ExecutablePatchService.InspectBytes(plan.InputBytes, executableCatalog))));
            }
            catch (Exception error)
            {
                return ManagedOriginalResetPreparation.Blocked(null,
                    new[] { "无法生成恢复原版预览：" + error.Message }, 0, 0);
            }
        }

        private static bool IsManagedResetFeature(ExecutablePatchDefinition definition)
        {
            if (definition == null) return false;
            string id = definition.Id ?? String.Empty;
            return !String.Equals(id, ExecutablePatchService.AnimationPatchId, StringComparison.Ordinal) &&
                !String.Equals(id, "resolution", StringComparison.OrdinalIgnoreCase) &&
                !id.StartsWith("resolution-", StringComparison.OrdinalIgnoreCase);
        }

        private static ProfileExecutableIntent CreateOriginalIntent(ExecutablePatchDefinition definition)
        {
            if (definition.HasSelectableVariants)
            {
                if (definition.FindVariant("original") == null)
                    throw new InvalidOperationException("EXE 功能没有登记原版档位；拒绝生成不完整恢复计划：" + definition.Id);
                return new ProfileExecutableIntent(definition.Id, "original");
            }
            return new ProfileExecutableIntent(definition.Id, false);
        }

        private static int CountModelChanges(ProfilePreparation preparation)
        {
            if (preparation == null || preparation.ModelPlan == null) return 0;
            return preparation.ModelPlan.Values.Count(value => value.ProposedValue.HasValue &&
                value.ProposedValue.Value != value.CurrentValue);
        }

        private static int CountExecutableChanges(ZeusUserProfile currentState,
            IEnumerable<ExecutablePatchDefinition> managedDefinitions, ProfilePreparation preparation = null)
        {
            if (currentState == null) return 0;
            HashSet<string> managedIds = new HashSet<string>(managedDefinitions.Select(item => item.Id),
                StringComparer.Ordinal);
            int count = currentState.ExecutableIntents.Where(intent =>
                !WalkerSpeedPatchCatalog.Options.Any(x=>x.Id==intent.PatchId) || intent.VariantId!="original").SelectMany(intent =>
                ExecutableFeatureGroupRules.IsGroupId(intent.PatchId)
                    ? ExecutableFeatureGroupRules.TargetIds(intent.PatchId) : new[] { intent.PatchId })
                .Distinct(StringComparer.Ordinal).Count(managedIds.Contains);
            // A previously restored empty container still needs one structural
            // reset. Semantic feature counts alone cannot hide that real plan.
            if (count == 0 && preparation != null && preparation.ExecutablePlans.Any(plan =>
                !String.Equals(plan.InputFingerprint, plan.OutputFingerprint, StringComparison.OrdinalIgnoreCase)))
                return 1;
            return count;
        }

        private static bool HasSameManagedState(ZeusUserProfile left, ZeusUserProfile right)
        {
            if (left == null || right == null ||
                !String.Equals(left.GameEdition, right.GameEdition, StringComparison.Ordinal) ||
                !String.Equals(left.BaselineExecutableSha256, right.BaselineExecutableSha256,
                    StringComparison.OrdinalIgnoreCase) ||
                left.ModelValues.Count != right.ModelValues.Count ||
                left.ExecutableIntents.Count != right.ExecutableIntents.Count)
                return false;

            Dictionary<string, ProfileModelValueIntent> rightModel = right.ModelValues
                .ToDictionary(item => item.CapabilityId, StringComparer.Ordinal);
            foreach (ProfileModelValueIntent item in left.ModelValues)
            {
                ProfileModelValueIntent other;
                if (!rightModel.TryGetValue(item.CapabilityId, out other) ||
                    !String.Equals(item.StableAddress, other.StableAddress, StringComparison.OrdinalIgnoreCase) ||
                    !String.Equals(item.Difficulty, other.Difficulty, StringComparison.OrdinalIgnoreCase) ||
                    item.Value != other.Value)
                    return false;
            }

            Dictionary<string, ProfileExecutableIntent> rightExecutable = right.ExecutableIntents
                .ToDictionary(item => item.PatchId, StringComparer.Ordinal);
            foreach (ProfileExecutableIntent item in left.ExecutableIntents)
            {
                ProfileExecutableIntent other;
                if (!rightExecutable.TryGetValue(item.PatchId, out other) ||
                    item.Enable != other.Enable ||
                    !String.Equals(item.VariantId, other.VariantId, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Immutable result of preparing a managed-original reset. Apply delegates
    /// to the existing unified profile transaction, preserving its lock, CAS,
    /// transient staging and rollback behavior.
    /// </summary>
    public sealed class ManagedOriginalResetPreparation
    {
        private readonly ProfilePreparation profilePreparation;
        internal ProfilePreparation PreparedProfile { get { return profilePreparation; } }

        public bool HasChanges { get; private set; }
        public bool CanApply { get; private set; }
        public string Preview { get; private set; }
        public int ModelChangeCount { get; private set; }
        public int ExeChangeCount { get; private set; }
        public ReadOnlyCollection<string> Issues { get; private set; }

        private ManagedOriginalResetPreparation(ProfilePreparation preparation,
            IEnumerable<string> issues, int modelChangeCount, int exeChangeCount, bool tradeStorage = false,
            bool marketCargo = false)
        {
            profilePreparation = preparation;
            Issues = new ReadOnlyCollection<string>(issues == null
                ? new List<string>() : new List<string>(issues));
            ModelChangeCount = Math.Max(0, modelChangeCount);
            ExeChangeCount = Math.Max(0, exeChangeCount);
            HasChanges = ModelChangeCount > 0 || ExeChangeCount > 0;
            CanApply = HasChanges && Issues.Count == 0 && preparation != null && preparation.CanApplyAll;

            List<string> lines = new List<string>();
            if (Issues.Count > 0)
            {
                lines.AddRange(Issues.Select(issue => "不可用：" + issue));
            }
            else if (!HasChanges)
            {
                lines.Add("当前没有本修改器管理的 Model 数值或 EXE 功能需要恢复。无需恢复。");
            }
            else
            {
                lines.Add("恢复本修改器管理的原版状态：Model 字段 " +
                    ModelChangeCount.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    " 项，EXE 功能或布局 " +
                    ExeChangeCount.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    " 项。【汉化与修复】当前设置保留。");
                if (preparation != null) lines.Add(BuildAffectedPreview(preparation));
                if (tradeStorage)
                    lines.Add("贸易设施库存兼容代码也将撤销。建议先关闭贸易设施容量，进入游戏让订单回到原上限，并将超额库存出库、保存后再恢复原版；本工具不修改存档。");
                if (marketCargo)
                    lines.Add("市场备货量及采购结算代码将恢复原版。请先在当前档完成在途配送及返还，保存并退出游戏，再执行恢复；本工具不修改存档。");
                if (!CanApply) lines.Add("当前计划未通过统一事务复核，不能应用。");
            }
            Preview = String.Join(Environment.NewLine + Environment.NewLine, lines.ToArray());
        }

        internal static ManagedOriginalResetPreparation Ready(ProfilePreparation preparation,
            int modelChangeCount, int exeChangeCount, bool tradeStorage = false, bool marketCargo = false)
        {
            return new ManagedOriginalResetPreparation(preparation, null,
                modelChangeCount, exeChangeCount, tradeStorage, marketCargo);
        }

        internal static ManagedOriginalResetPreparation Blocked(ProfilePreparation preparation,
            IEnumerable<string> issues, int modelChangeCount, int exeChangeCount)
        {
            return new ManagedOriginalResetPreparation(preparation, issues,
                modelChangeCount, exeChangeCount);
        }

        private static string BuildAffectedPreview(ProfilePreparation preparation)
        {
            List<string> lines = new List<string>();
            if (preparation.ModelPlan != null)
            {
                List<ModelBatchValueSnapshot> changes = preparation.ModelPlan.Values
                    .Where(value => value.ProposedValue.HasValue &&
                        value.ProposedValue.Value != value.CurrentValue).ToList();
                if (changes.Count > 0)
                {
                    lines.Add("Model 实际变化字段：");
                    foreach (ModelBatchValueSnapshot value in changes)
                        lines.Add("  " + value.Difficulty + " / " + value.ObjectName + " / " + value.Field +
                            "：" + value.CurrentValue.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                            " → " + value.ProposedValue.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                if (preparation.ModelPlan.FileChanges.Count > 0)
                {
                    lines.Add("Model 变更文件：");
                    foreach (ModelBatchFileChange file in preparation.ModelPlan.FileChanges)
                    {
                        int changedBytes = CountChangedBytes(file.InputBytes, file.OutputBytes);
                        lines.Add("  " + file.RelativePath + "（变化字节 " +
                            changedBytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + "；输入 SHA-256=" +
                            file.InputFingerprint + "；输出 SHA-256=" + file.OutputFingerprint + "）");
                    }
                }
            }
            if (preparation.ExecutablePlans.Count > 0)
            {
                lines.Add("EXE 计划：");
                foreach (ExecutablePatchPlan plan in preparation.ExecutablePlans)
                    lines.Add(plan.Preview);
            }
            lines.Add("保留区域：【汉化与修复】当前设置（包括自定义键位绑定、城市全景图导出）及本修改器未登记的字节。");
            return String.Join(Environment.NewLine + Environment.NewLine, lines.ToArray());
        }

        private static int CountChangedBytes(byte[] input, byte[] output)
        {
            int count = Math.Abs(input.Length - output.Length);
            int commonLength = Math.Min(input.Length, output.Length);
            for (int i = 0; i < commonLength; i++)
                if (input[i] != output[i]) count++;
            return count;
        }

        public ProfileApplyResult Apply(GameFileTransaction transaction)
        {
            if (transaction == null) throw new ArgumentNullException("transaction");
            if (!CanApply || profilePreparation == null)
                return new ProfileApplyResult(false, true,
                    Issues.Count > 0 ? String.Join("；", Issues.ToArray()) :
                    "当前没有可应用的恢复变更；没有修改任何目标文件。",
                    new List<string>(), new List<string>(), new List<string>(), new List<string>());
            if (profilePreparation.ModelService == null ||
                !String.Equals(profilePreparation.ModelService.TargetDirectory,
                    transaction.TargetDirectory, StringComparison.OrdinalIgnoreCase))
                return new ProfileApplyResult(false, false,
                    "恢复预览与事务服务不属于同一游戏目录；没有修改任何目标文件。",
                    new List<string>(), new List<string>(), new List<string>(), new List<string>());

            using (GameTransactionLock.Acquire(transaction.TargetDirectory))
            {
                string reason;
                if (!profilePreparation.VerifyInputsCurrent(out reason))
                    return new ProfileApplyResult(false, false,
                        "恢复预览已过期；没有应用任何模块。" + reason,
                        new List<string>(), new List<string>(), new List<string>(), new List<string>());
                return profilePreparation.ApplyAll(transaction.ForRecovery());
            }
        }
    }
}
