using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    internal sealed partial class UnifiedPendingChanges
    {
        // Explicit background read. Setters and search never call this method.
        internal void RefreshObservedState()
        {
            application.InspectVersionIdentity();
            ObserveInstallation(new UnifiedInstallerService(application.TargetDirectory).Inspect());
            ExecutablePatchCatalog catalog = application.LoadExecutablePatchCatalog();
            ObserveExecutable(application.CreateIsolatedExecutableEditor(catalog).Inspect());
            EnsureModelObserved();
            if (quick == null) quick = application.CreateModelQuickToggleService(application.LoadModelCapabilities(), application.LoadModelFieldSchema());
        }

        internal void BindQuick(ModelQuickToggleService service) { quick = service; }

        internal byte[] GetExecutableOutput(UnifiedPendingPlan plan)
        {
            if (invalidationReason != null || plan == null || !Object.ReferenceEquals(plan.Owner, this) ||
                !plan.Verified || plan.Consumed || plan.Revision != Revision || plan.ExecutableOutput == null)
                throw new InvalidOperationException("检查结果已失效，请重新检查后导出。");
            return (byte[])plan.ExecutableOutput.Clone();
        }

        internal UnifiedPendingProfile PrepareProfile(ZeusUserProfile profile)
        {
            if (profile == null) throw new ArgumentNullException("profile");
            long before = Revision;
            ProfilePreparation prepared = application.CreateUserProfileService(false, true).ValidateAndPrepareIsolated(profile);
            var candidate = new UnifiedPendingProfile { Owner = this, Revision = before, Name = profile.Name };
            candidate.ExplicitModelKeys.UnionWith(profile.ModelValues.Select(item => item.CapabilityId));
            var issues = new List<string>(prepared.Issues);
            var rows = new List<UnifiedPendingProfileRow>();
            if (issues.Count == 0)
            {
                EnsureModelObserved();
                // Refresh actual values without changing pending targets. The isolated validator
                // protects retired intents, source identity, field address and difficulty.
                model.ReadCurrent();
                cachedActualModelStates = null; enabledFeatures.Clear();
                IDictionary<string, int> draft = model.DraftValues;
                if (prepared.ModelPlan != null)
                    foreach (ModelBatchValueSnapshot value in prepared.ModelPlan.Values.Where(item => item.ProposedValue.HasValue))
                    {
                        int proposed = value.ProposedValue.Value, existing;
                        candidate.ModelTargets[value.CapabilityId] = proposed;
                        bool has = draft.TryGetValue(value.CapabilityId, out existing);
                        if (value.CurrentValue == proposed && !has) continue;
                        rows.Add(new UnifiedPendingProfileRow { Key = "model:" + value.CapabilityId,
                            DisplayName = value.ObjectName + " / " + value.Difficulty + " / " + value.Field,
                            CurrentValue = value.CurrentValue.ToString(CultureInfo.InvariantCulture),
                            ExistingTarget = has ? existing.ToString(CultureInfo.InvariantCulture) : "无",
                            ProfileTarget = proposed.ToString(CultureInfo.InvariantCulture), IsConflict = has && existing != proposed });
                    }
                ExecutablePatchCatalog catalog = application.LoadExecutablePatchCatalog();
                HashSet<string> requestedExecutableKeys = RequestedExecutableKeys(profile);
                foreach (ExecutablePatchPlan plan in prepared.ExecutablePlans)
                {
                    ExecutablePatchInspection actual = ExecutablePatchService.InspectBytes(plan.InputBytes, catalog);
                    ObserveExecutable(actual);
                    foreach (KeyValuePair<string, string> target in plan.TargetVariants.Where(item => requestedExecutableKeys.Contains(item.Key)))
                    {
                        string existing, current;
                        bool has = executableTargets.TryGetValue(target.Key, out existing);
                        observedExecutable.TryGetValue(target.Key, out current);
                        candidate.ExecutableTargets[target.Key] = target.Value;
                        if (current == target.Value && !has) continue;
                        ExecutableFeatureUiDefinition ui = ExecutableFeatureUiPresentation.Find(target.Key);
                        rows.Add(new UnifiedPendingProfileRow { Key = "exe:" + target.Key,
                            DisplayName = ui == null ? catalog.Find(target.Key).DisplayName : ui.DisplayName,
                            CurrentValue = current ?? "未知", ExistingTarget = has ? existing : "无", ProfileTarget = target.Value,
                            IsConflict = has && existing != target.Value });
                    }
                }
            }
            if (Revision != before) issues.Add("准备方案期间待执行目标发生变化；请重新载入。");
            candidate.Rows = new ReadOnlyCollection<UnifiedPendingProfileRow>(rows);
            candidate.Issues = new ReadOnlyCollection<string>(issues);
            return candidate;
        }

        private static HashSet<string> RequestedExecutableKeys(ZeusUserProfile profile)
        {
            var explicitTargets = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ProfileExecutableIntent item in profile.ExecutableIntents)
            {
                // Values are normalized by the existing validator; this expansion only
                // identifies user-owned physical keys and never imports inferred components.
                string value = item.VariantId ?? (item.Enable ? "enabled" : "original");
                if (item.VariantId == null && item.Enable && (ProductionPatchCandidateCatalog.IsOrdinaryGroupId(item.PatchId) ||
                    item.PatchId == ProductionPatchCandidateCatalog.LegacyOrdinaryProductionId ||
                    item.PatchId == ProductionPatchCandidateCatalog.LegacyRemainingOrdinaryProductionId ||
                    item.PatchId == ProductionPatchCandidateCatalog.FarmWorkshopId)) value = "64";
                explicitTargets[item.PatchId] = value;
            }
            var expanded = ProductionPatchCandidateCatalog.ExpandLegacyOrdinaryTargetMap(ExecutableFeatureGroupRules.ExpandTargets(explicitTargets));
            return new HashSet<string>(expanded.Keys.Where(id => !BatchBComponentRules.IsComponentId(id) &&
                id != RetiredMarketPatchCatalog.CargoId && id != TradeStoragePatchCatalog.CompatibilityId), StringComparer.Ordinal);
        }

        // Pure staging. Unselected conflicts keep their existing targets; imported items
        // equal to actual values remove a previous target only after explicit replacement.
        internal void StageProfile(UnifiedPendingProfile candidate, IEnumerable<string> replaceConflictKeys)
        {
            if (candidate == null || !Object.ReferenceEquals(candidate.Owner, this) || !candidate.CanStage || candidate.Revision != Revision)
                throw new InvalidOperationException("方案差异已失效，请重新载入。");
            if (invalidationReason != null) throw new InvalidOperationException(invalidationReason);
            HashSet<string> replace = new HashSet<string>(replaceConflictKeys ?? new string[0], StringComparer.Ordinal);
            HashSet<string> keep = new HashSet<string>(candidate.Rows.Where(item => item.IsConflict && !replace.Contains(item.Key)).Select(item => item.Key), StringComparer.Ordinal);
            var values = candidate.ModelTargets.Where(item => candidate.ExplicitModelKeys.Contains(item.Key) && !keep.Contains("model:" + item.Key)).ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
            lock (gate)
            {
                foreach (string id in values.Keys) { walkerPreviousTargets.Remove(id); walkerIndependentFields.Add(id); }
                discarding = true;
                try { if (values.Count > 0) model.SetValues(values); }
                finally { discarding = false; }
                foreach (KeyValuePair<string, string> target in candidate.ExecutableTargets)
                {
                    if (keep.Contains("exe:" + target.Key)) continue;
                    string actual;
                    if (observedExecutable.TryGetValue(target.Key, out actual) && actual == target.Value) executableTargets.Remove(target.Key);
                    else executableTargets[target.Key] = target.Value;
                    if (WalkerSpeedPatchCatalog.Options.Any(option => option.Id == target.Key))
                    {
                        if (target.Value == "original") walkerCloseRequests.Add(target.Key);
                        else walkerCloseRequests.Remove(target.Key);
                    }
                }
                var stagedWalker = candidate.ExecutableTargets.Where(item => !keep.Contains("exe:" + item.Key) &&
                    WalkerSpeedPatchCatalog.Options.Any(option => option.Id == item.Key)).ToArray();
                if (stagedWalker.Length > 0)
                {
                    var protectedFields = new HashSet<string>(values.Keys, StringComparer.Ordinal);
                    protectedFields.UnionWith(keep.Where(key => key.StartsWith("model:", StringComparison.Ordinal)).Select(key => key.Substring(6)));
                    ReconcileWalkerModelTargets(protectedFields, stagedWalker.Any(item => item.Value == "original"));
                }
            }
            Touch();
        }
    }
}
