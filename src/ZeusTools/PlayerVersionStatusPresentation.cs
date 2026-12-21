using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal static class PlayerVersionStatusPresentation
    {
        internal static string DescribeVersion(GameVersionIdentity identity)
        {
            if (identity == null) return "游戏版本：未知版本";
            switch (identity.Family)
            {
                case GameVersionFamily.EngGog:
                    return "游戏版本：宙斯与波塞冬（GOG 原版）";
                case GameVersionFamily.ChineseCompact:
                    return "游戏版本：宙斯与波塞冬（汉化版）";
                case GameVersionFamily.OfficialChinese:
                    return "游戏版本：宙斯：众神之王（官方中文版，无波塞冬资料片）";
                case GameVersionFamily.ChineseB042:
                    return "游戏版本：宙斯与波塞冬（旧汉化版）";
                default:
                    return "游戏版本：未知版本";
            }
        }

        internal static IList<string> DescribeModelChanges(IList<ModelBatchValueSnapshot> values,
            ModelQuickToggleService toggles, IList<ModelQuickToggleState> observedStates = null)
        {
            List<string> lines = new List<string>();
            List<ModelBatchValueSnapshot> modified = values.Where(value =>
                value.CurrentValue != value.BaselineValue).ToList();
            if (modified.Count == 0) return lines;
            Dictionary<string, ModelQuickToggleState> states = (observedStates ?? toggles.ReadCachedStates(false)).ToDictionary(
                state => state.Definition.Id, StringComparer.Ordinal);
            HashSet<string> coveredIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (ModelQuickToggleUiGroup group in GameplayModelPresetCatalog.BuildGroups(toggles.Definitions))
            {
                var combinedStates = GameplayModelPresetCatalog.ReadStates(group, states)
                    .ToDictionary(item => item.Definition.Id, StringComparer.Ordinal);
                foreach (ModelQuickToggleUiOption option in group.Options)
                {
                    ModelQuickToggleState state = combinedStates[option.Definition.Id];
                    if (!state.Available || !state.Enabled) continue;
                    lines.Add("Model：" + group.Name + (group.HasTiers ? "（" + option.Text + "）" : String.Empty));
                    foreach (string id in GameplayModelPresetCatalog.DefinitionIds(option.Definition.Id))
                        coveredIds.UnionWith(toggles.GetRecipeTargetIds(id));
                }
            }
            int customCount = modified.Count(value => !coveredIds.Contains(value.CapabilityId));
            if (customCount > 0) lines.Add("Model 自定义数值：" + customCount + " 个字段已修改");
            return lines;
        }

        internal static IList<string> DescribeExecutableChanges(ExecutablePatchInspection inspection,
            ExecutablePatchCatalog catalog)
        {
            List<string> lines = new List<string>();
            if (!inspection.SupportedVersion) return lines;
            ExecutableFeatureUiDefinition all = ExecutableFeatureUiPresentation.Find(
                ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId);
            string sharedVariant = ExecutableFeatureUiPresentation.VariantFor(all, inspection);
            bool allProduction = sharedVariant != null;
            if (allProduction)
                lines.Add(DescribeAppliedFeature(all, sharedVariant) + "；马匹6匹、战车4辆");
            HashSet<string> summarized = new HashSet<string>(StringComparer.Ordinal);
            foreach (string groupId in new[] { ExecutableFeatureGroupRules.AllHousingId,
                ExecutableFeatureGroupRules.AllFastId, ExecutableFeatureGroupRules.AllInputId,
                ExecutableFeatureGroupRules.FoodId })
            {
                IList<string> targets = ExecutableFeatureGroupRules.TargetIds(groupId);
                if (targets.All(id => summarized.Contains(id)) ||
                    ExecutableFeatureGroupRules.VariantFor(groupId, inspection) == null) continue;
                lines.Add(DescribeAppliedFeature(ExecutableFeatureUiPresentation.Find(groupId), "enabled"));
                summarized.UnionWith(targets);
            }
            ExecutableFeatureUiDefinition annual = ExecutableFeatureUiPresentation.Find(AnnualTradePatchCatalog.QuantityId);
            if (ExecutableFeatureUiPresentation.StateFor(annual, inspection) == ExecutablePatchState.Applied)
            {
                lines.Add(DescribeAppliedFeature(annual, ExecutableFeatureUiPresentation.VariantFor(annual, inspection)));
                summarized.UnionWith(ExecutableFeatureGroupRules.TargetIds(AnnualTradePatchCatalog.QuantityId));
            }
            foreach (ExecutablePatchDefinition definition in catalog.Definitions)
            {
                if (definition.Id == ResourceRequestPatchCatalog.GlobalResourceUnlockId ||
                    inspection.StateFor(definition.Id) != ExecutablePatchState.Applied ||
                    (RetiredMarketPatchCatalog.IsCandidateId(definition.Id) &&
                        (definition.Id != RetiredMarketPatchCatalog.StockId || !MarketStockGeneration3.IsCurrent(inspection.VariantFor(definition.Id)))) ||
                    definition.Id.StartsWith("internal-", StringComparison.Ordinal) || summarized.Contains(definition.Id) ||
                    (allProduction && ProductionPatchCandidateCatalog.AllProductionIds.Contains(definition.Id))) continue;
                ExecutableFeatureUiDefinition presentation = ExecutableFeatureUiPresentation.Find(definition.Id);
                if (presentation != null)
                    lines.Add(DescribeAppliedFeature(presentation, inspection.VariantFor(definition.Id)));
                else
                    lines.Add("EXE：" + definition.DisplayName);
            }
            if (RetiredMarketPatchCatalog.HasLegacy(inspection))
                lines.Add("旧市场备货量补丁待清理；执行EXE修改或恢复原版时移除。");
            if (inspection.RequiresByteLayoutUpgrade(RetiredMarketPatchCatalog.StockId) &&
                MarketStockGeneration3.IsCurrent(inspection.VariantFor(RetiredMarketPatchCatalog.StockId)))
                lines.Add("市场马匹采购修复待更新；执行EXE修改时保留当前档位并更新。");
            return lines;
        }

        private static string DescribeAppliedFeature(ExecutableFeatureUiDefinition feature, string variant)
        {
            if (!feature.HasTierSelector) return "EXE：" + feature.DisplayName;
            return "EXE：" + feature.DisplayName + "（" +
                (String.IsNullOrEmpty(variant) ? "已开启" :
                    ExecutableFeatureUiPresentation.DescribeVariant(feature, variant)) + "）";
        }

        // All arguments are already observed on the preparation worker. This method
        // deliberately has no services, paths, draft values, or file operations.
        internal static IList<PlayerFeatureStatus> DescribeFeatures(GameVersionIdentity identity,
            UnifiedInstallInspection installation, IList<ModelQuickToggleState> modelStates,
            IList<ModelBatchValueSnapshot> modelValues, ModelCapabilityCatalog modelCatalog,
            ExecutablePatchInspection executable)
        {
            Dictionary<string, ModelQuickToggleState> states = (modelStates ?? new List<ModelQuickToggleState>())
                .ToDictionary(item => item.Definition.Id, StringComparer.Ordinal);
            Dictionary<string, ModelQuickToggleUiGroup> groups = GameplayModelPresetCatalog.BuildGroups(
                states.Values.Select(item => item.Definition).ToList()).ToDictionary(item => item.Id, StringComparer.Ordinal);
            Dictionary<string, ModelValidationCapability> capabilities = modelCatalog == null
                ? new Dictionary<string, ModelValidationCapability>(StringComparer.Ordinal)
                : modelCatalog.Capabilities.ToDictionary(item => item.Id, StringComparer.Ordinal);
            List<PlayerFeatureStatus> result = new List<PlayerFeatureStatus>();
            foreach (FeatureNavigationEntry entry in FeatureNavigationCatalog.Entries)
            {
                if (entry.Kind == "Localization") result.Add(DescribeInstallation(entry, identity, installation));
                else if (entry.Kind == "ModelPreset") result.Add(DescribePreset(entry, identity, groups, states));
                else if (entry.Kind == "Custom")
                {
                    PlayerFeatureStatus missing = MissingModel(entry, identity, modelValues != null && modelCatalog != null);
                    if (missing != null) { result.Add(missing); continue; }
                    string section = entry.StableKey.Substring("custom:".Length);
                    int changed = modelValues.Count(item => capabilities.ContainsKey(item.CapabilityId) &&
                        capabilities[item.CapabilityId].Section == section && item.CurrentValue != item.BaselineValue);
                    result.Add(new PlayerFeatureStatus(entry, changed == 0 ? PlayerFeatureState.Disabled : PlayerFeatureState.Value,
                        changed == 0 ? "原版值" : changed + " 个数值已修改"));
                }
                else result.Add(DescribeExecutable(entry, identity, executable));
            }
            return new System.Collections.ObjectModel.ReadOnlyCollection<PlayerFeatureStatus>(result);
        }

        private static PlayerFeatureStatus DescribeInstallation(FeatureNavigationEntry entry, GameVersionIdentity identity,
            UnifiedInstallInspection inspection)
        {
            if (entry.StableKey == "DDraw" && inspection != null && inspection.State != null && inspection.DDrawKnown)
                return Toggle(entry, inspection.State.DDraw);
            if (inspection == null || !inspection.Supported || inspection.State == null)
            {
                // A registered identity still describes these fields when the
                // installation editor does not support this edition.
                if (KnownIdentity(identity))
                {
                    if (entry.StableKey == "Chinese" && (identity.Language == "Chinese" || identity.Language == "English"))
                        return Toggle(entry, identity.Language == "Chinese");
                    if (entry.StableKey == "Resolution" && !String.IsNullOrEmpty(identity.Resolution) && identity.Resolution != "unknown")
                        return Toggle(entry, identity.Resolution != "original");
                    if (entry.StableKey == "Animation") return identity.AnimationFrameFix
                        ? new PlayerFeatureStatus(entry, PlayerFeatureState.Unknown, "慢动画已启用，静止修复未知", true)
                        : Unavailable(entry, false);
                    if (entry.StableKey == "Uncapped") return identity.Fps60
                        ? new PlayerFeatureStatus(entry, PlayerFeatureState.Value, "60 FPS（旧设置）") : Toggle(entry, identity.UncappedFrameRate);
                }
                return Unavailable(entry, entry.StableKey != "DDraw" && KnownIdentity(identity) &&
                    identity.Family != GameVersionFamily.EngGog && identity.Family != GameVersionFamily.ChineseCompact);
            }
            if (entry.StableKey == "DDraw" && !inspection.DDrawKnown) return Unavailable(entry, false);
            UnifiedTargetState value = inspection.State;
            if (entry.StableKey == "Resolution")
                return value.Resolution == "unknown" ? Unavailable(entry, false) :
                    Toggle(entry, !String.IsNullOrEmpty(value.Resolution) && value.Resolution != "original");
            if (entry.StableKey == "Uncapped" && inspection.LegacyFps60)
                return new PlayerFeatureStatus(entry, PlayerFeatureState.Value, "60 FPS（旧设置）");
            if (entry.StableKey == "Animation")
                return value.Animation == value.AnimationFreeze ? Toggle(entry, value.Animation)
                    : new PlayerFeatureStatus(entry, PlayerFeatureState.Partial, "部分启用");
            if (entry.StableKey == "EntityCapacity" && value.EffectiveCapacityRevision == 1)
                return new PlayerFeatureStatus(entry, PlayerFeatureState.Value, "旧3000档（可升级）");
            bool enabled;
            switch (entry.StableKey)
            {
                case "Chinese": enabled = value.Chinese; break;
                case "DDraw": enabled = value.DDraw; break;
                case "Animation": enabled = value.Animation; break;
                case "AnimationFreeze": enabled = value.AnimationFreeze; break;
                case "Uncapped": enabled = value.Uncapped; break;
                case "EntityCapacity": enabled = value.EntityCapacity; break;
                case "CustomAdventure": enabled = value.CustomAdventure; break;
                case "KeyboardRemapping": enabled = value.KeyboardRemapping; break;
                case "CityExport": enabled = value.CityExport; break;
                default: return Unavailable(entry, false);
            }
            return Toggle(entry, enabled);
        }

        private static PlayerFeatureStatus DescribePreset(FeatureNavigationEntry entry, GameVersionIdentity identity,
            IDictionary<string, ModelQuickToggleUiGroup> groups, IDictionary<string, ModelQuickToggleState> states)
        {
            ModelQuickToggleUiGroup group;
            if (!groups.TryGetValue(entry.StableKey.Substring("model:".Length), out group))
                return MissingModel(entry, identity, false);
            IList<ModelQuickToggleState> options = GameplayModelPresetCatalog.ReadStates(group, states);
            ModelQuickToggleUiOption active = group.Options.FirstOrDefault(item =>
                options.Any(state => state.Definition.Id == item.Definition.Id && state.Available && state.Enabled));
            if (active != null) return new PlayerFeatureStatus(entry, group.HasTiers ? PlayerFeatureState.Value : PlayerFeatureState.Enabled,
                group.HasTiers ? active.Text : "启用");
            if (!options.Any(item => item.Available))
                return Unavailable(entry, options.All(item => item.StatusText.StartsWith("不可用：", StringComparison.Ordinal)));
            if (options.Any(item => item.NeedsScopeUpdate)) return new PlayerFeatureStatus(entry, PlayerFeatureState.Partial, "启用（旧设置）");
            if (options.Where(item => item.Available).All(item => item.StatusText == "已关闭（原版值）")) return Toggle(entry, false);
            return new PlayerFeatureStatus(entry, PlayerFeatureState.Partial, "自定义／混合值");
        }

        private static PlayerFeatureStatus DescribeExecutable(FeatureNavigationEntry entry, GameVersionIdentity identity,
            ExecutablePatchInspection inspection)
        {
            if (inspection == null) return Unavailable(entry, KnownIdentity(identity) &&
                identity.Family != GameVersionFamily.EngGog && identity.Family != GameVersionFamily.ChineseCompact);
            if (!inspection.SupportedVersion) return Unavailable(entry, false);
            ExecutableFeatureUiDefinition definition = ExecutableFeatureUiPresentation.Find(entry.StableKey);
            ExecutablePatchState state = definition == null ? inspection.StateFor(entry.StableKey) :
                ExecutableFeatureUiPresentation.StateFor(definition, inspection);
            if (state == ExecutablePatchState.Original) return Toggle(entry, false);
            if (state != ExecutablePatchState.Applied) return Unavailable(entry, false);
            if (definition != null && ExecutableFeatureUiPresentation.IsMixed(definition, inspection))
                return new PlayerFeatureStatus(entry, PlayerFeatureState.Partial,
                    definition.HasTierSelector ? "部分开启／档位不同" : "部分开启");
            if (definition != null && definition.HasTierSelector)
            {
                string variant = ExecutableFeatureUiPresentation.VariantFor(definition, inspection);
                ExecutableFeatureUiOption option = definition.FindOption(variant);
                return new PlayerFeatureStatus(entry, option == null ? PlayerFeatureState.Unknown : PlayerFeatureState.Value,
                    option == null ? "档位未知" : option.DisplayText);
            }
            return Toggle(entry, true);
        }

        private static bool KnownIdentity(GameVersionIdentity identity)
        { return identity != null && identity.Family != GameVersionFamily.Unknown; }
        private static PlayerFeatureStatus MissingModel(FeatureNavigationEntry entry, GameVersionIdentity identity, bool observed)
        { return observed ? null : Unavailable(entry, KnownIdentity(identity) && !identity.SupportsModelEditing); }
        private static PlayerFeatureStatus Unavailable(FeatureNavigationEntry entry, bool unsupported)
        { return new PlayerFeatureStatus(entry, unsupported ? PlayerFeatureState.Unsupported : PlayerFeatureState.Unknown, unsupported ? "不支持" : "未知"); }
        private static PlayerFeatureStatus Toggle(FeatureNavigationEntry entry, bool enabled)
        { return new PlayerFeatureStatus(entry, enabled ? PlayerFeatureState.Enabled : PlayerFeatureState.Disabled, enabled ? "启用" : "关闭"); }
    }
}
