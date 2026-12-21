using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    // Explicitly closing a walker option restores its five Model Speed values,
    // including old preset residues and custom values in that option's scope.
    internal static class WalkerSpeedModelRestore
    {
        internal static string[] ClosedOptions(IEnumerable<ProfileExecutableIntent> intents)
        {
            var source = intents.ToArray();
            var closed = new HashSet<string>(StringComparer.Ordinal);
            var group = source.SingleOrDefault(item => item.PatchId == WalkerSpeedPatchCatalog.Id);
            if (group != null && IsOriginal(group))
                closed.UnionWith(WalkerSpeedPatchCatalog.Options.Select(item => item.Id));
            foreach (var option in WalkerSpeedPatchCatalog.Options)
            {
                var intent = source.SingleOrDefault(item => item.PatchId == option.Id);
                if (intent == null) continue;
                if (IsOriginal(intent)) closed.Add(option.Id);
                else closed.Remove(option.Id); // Explicit children override the aggregate.
            }
            return closed.OrderBy(id => id, StringComparer.Ordinal).ToArray();
        }

        private static bool IsOriginal(ProfileExecutableIntent intent)
        {
            return intent.VariantId == "original" || (intent.VariantId == null && !intent.Enable);
        }

        internal static string[] ResolveClosedOptions(IEnumerable<ProfileExecutableIntent> intents,
            ExecutablePatchPlan executablePlan, ExecutablePatchCatalog catalog)
        {
            var closed = ClosedOptions(intents);
            if (closed.Length == 0) return closed;
            if (executablePlan == null) throw new InvalidDataException("关闭行人移速缺少已核验的EXE组合计划。");
            var target = ExecutablePatchService.InspectBytes(executablePlan.OutputBytes, catalog);
            if (!target.SupportedVersion) throw new InvalidDataException("关闭行人移速的目标EXE未通过识别。");
            // A last-option close also cleans residues on options already off.
            if (WalkerSpeedPatchCatalog.Options.All(option => target.StateFor(option.Id) == ExecutablePatchState.Original))
                return WalkerSpeedPatchCatalog.Options.Select(option => option.Id).ToArray();
            return closed;
        }

        internal static IList<ModelValidationCapability> Targets(ModelCapabilityCatalog catalog,
            IEnumerable<string> optionIds)
        {
            var result = new List<ModelValidationCapability>();
            foreach (string id in optionIds)
            {
                var option = WalkerSpeedPatchCatalog.Options.Single(item => item.Id == id);
                var fields = catalog.Capabilities.Where(item => item.Section == "ALL FIGURES" &&
                    item.OccurrenceIndex == 0 && item.Field == "Speed" &&
                    item.ObjectName == option.NativeName).ToList();
                if (fields.Count != 5 || fields.Select(item => item.Difficulty).Distinct().Count() != 5 ||
                    fields.Select(item => item.ModelRelativePath).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 5)
                    throw new InvalidDataException("行人原版移速目录未覆盖五个难度：" + option.DisplayName);
                result.AddRange(fields);
            }
            return result;
        }

        internal static IList<ProfileModelValueIntent> CompleteValues(ModelCapabilityCatalog catalog,
            ZeusUserProfile profile, IEnumerable<string> closedOptions)
        {
            var values = profile.ModelValues.ToDictionary(item => item.CapabilityId, StringComparer.Ordinal);
            foreach (var field in Targets(catalog, closedOptions))
            {
                ProfileModelValueIntent supplied;
                if (values.TryGetValue(field.Id, out supplied) && supplied.Value != field.BaselineValue)
                    throw new InvalidDataException("关闭行人移速与方案中的非原版Speed冲突：" + field.ObjectName + " / " + field.Difficulty);
                if (!values.ContainsKey(field.Id))
                    values.Add(field.Id, new ProfileModelValueIntent(field.Id, field.StableAddress,
                        field.Difficulty, field.BaselineValue));
            }
            return values.Values.OrderBy(item => item.CapabilityId, StringComparer.Ordinal).ToList();
        }

        internal static bool VerifyOriginal(ModelEditBatchService model, ExecutablePatchService executable,
            IEnumerable<string> closedOptions, ModelEditBatchPlan plan)
        {
            var ids = closedOptions.ToArray();
            if (ids.Length == 0) return true;
            if (model == null || executable == null || plan == null) return false;
            var inspection = executable.Inspect();
            if (!inspection.SupportedVersion || ids.Any(id => inspection.StateFor(id) != ExecutablePatchState.Original))
                return false;
            if (WalkerSpeedPatchCatalog.Options.All(option => inspection.StateFor(option.Id) == ExecutablePatchState.Original) &&
                inspection.StateFor(WalkerSpeedPatchCatalog.ComponentId) != ExecutablePatchState.Original)
                return false;
            var names = new HashSet<string>(WalkerSpeedPatchCatalog.Options.Where(option => ids.Contains(option.Id))
                .Select(option => option.NativeName), StringComparer.Ordinal);
            var targets = plan.Values.Where(item => item.Field == "Speed" && names.Contains(item.ObjectName) &&
                item.ProposedValue == item.BaselineValue).ToList();
            var current = model.ReadCurrent().ToDictionary(item => item.CapabilityId, StringComparer.Ordinal);
            return targets.Count == ids.Length * 5 && targets.All(item =>
                current[item.CapabilityId].CurrentValue == item.BaselineValue);
        }

        internal static ProfilePreparation Prepare(ZeusApplicationService application, ExecutableFeatureUiIntent intent)
        {
            var identity = application.InspectVersionIdentity();
            if (identity == null || !identity.SupportsModelEditing)
                throw new InvalidDataException("当前版本没有登记的行人原版移速基准。");
            var baseline = application.LoadVersionIdentityCatalog().Find(identity.BaselineSha256);
            if (baseline == null) throw new InvalidDataException("当前版本的原版身份未登记。");
            var executable = intent.ToggleIntents.Select(item => new ProfileExecutableIntent(item.Key, item.Value))
                .Concat(intent.CandidateIntents.Select(item => new ProfileExecutableIntent(item.Key, item.Value))).ToArray();
            var profile = new ZeusUserProfile("关闭并恢复行人原版移速", baseline.Edition, baseline.Sha256,
                new ProfileModelValueIntent[0], executable, null);
            return application.CreateUserProfileService(false, true).ValidateAndPrepareIsolated(profile);
        }
    }
}
