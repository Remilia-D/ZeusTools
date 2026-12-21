using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeusTweaker
{
    // Value 18 alone cannot prove provenance. The user must choose each field.
    public sealed class LegacyWalkerModelRepairService
    {
        private readonly ZeusApplicationService application;
        public LegacyWalkerModelRepairService(ZeusApplicationService application)
        {
            if (application == null) throw new ArgumentNullException("application");
            this.application = application;
        }

        public ReadOnlyCollection<ModelBatchValueSnapshot> ReadCandidates()
        {
            ModelCapabilityCatalog catalog = application.LoadModelCapabilities();
            HashSet<string> eligible = new HashSet<string>(catalog.Capabilities
                .Where(IsEligible).Select(item => item.Id), StringComparer.Ordinal);
            return new ReadOnlyCollection<ModelBatchValueSnapshot>(application
                .CreateIsolatedModelBatchEditor(catalog, application.LoadModelFieldSchema())
                .ReadCurrent().Where(item => eligible.Contains(item.CapabilityId) &&
                    item.CurrentValue == 18 && item.BaselineValue != 18).ToList());
        }

        private static bool IsEligible(ModelValidationCapability item)
        {
            return item.Field == "Speed" && item.Section == "ALL FIGURES" &&
                item.OccurrenceIndex == 0 && WalkerSpeedPatchCatalog.Options.Any(
                    option => String.Equals(option.NativeName, item.ObjectName, StringComparison.Ordinal));
        }

        public ProfilePreparation Prepare(IEnumerable<string> selectedIds)
        {
            if (selectedIds == null) throw new ArgumentNullException("selectedIds");
            HashSet<string> selected = new HashSet<string>(selectedIds, StringComparer.Ordinal);
            if (selected.Count == 0) throw new InvalidOperationException("请先勾选需要恢复的旧移速字段。");
            Dictionary<string, ModelBatchValueSnapshot> candidates = ReadCandidates()
                .ToDictionary(item => item.CapabilityId, StringComparer.Ordinal);
            if (selected.Any(id => !candidates.ContainsKey(id)))
                throw new InvalidOperationException("选中字段已变化或不属于可修复行人；请重新读取后选择。");
            GameVersionIdentity identity = application.InspectVersionIdentity();
            GameVersionIdentity baseline = identity == null ? null : application.LoadVersionIdentityCatalog()
                .Find(identity.BaselineSha256);
            if (baseline == null || !baseline.SupportsModelEditing)
                throw new InvalidOperationException("当前目录没有登记的 Model 原版基准。");
            List<ProfileModelValueIntent> intents = selected.OrderBy(id => id, StringComparer.Ordinal)
                .Select(id => candidates[id]).Select(item => new ProfileModelValueIntent(
                    item.CapabilityId, item.StableAddress, item.Difficulty, item.BaselineValue)).ToList();
            ProfilePreparation plan = application.CreateUserProfileService(false, true)
                .ValidateAndPrepareIsolated(new ZeusUserProfile("选择性修复旧版行人 Model 移速",
                    baseline.Edition, baseline.Sha256, intents, new ProfileExecutableIntent[0], null));
            // Check the plan's own snapshot, then rely on the shared transaction's
            // file hashes and rollback. A changed choice is never silently reset.
            if (plan.ModelPlan != null && plan.ModelPlan.Values.Any(item =>
                item.ProposedValue.HasValue && (item.CurrentValue != 18 || !selected.Contains(item.CapabilityId))))
                throw new InvalidOperationException("预览生成期间字段发生变化；请重新读取后选择。");
            return plan;
        }
    }
}
