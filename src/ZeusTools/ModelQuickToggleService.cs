using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeusTweaker
{
    public sealed class ModelQuickToggleDefinition
    {
        public string Id { get; private set; }
        public string PresetId { get; private set; }
        public string FigureGroupId { get; private set; }
        public string Group { get; private set; }
        public string Name { get; private set; }
        public string Description { get; private set; }

        internal ModelQuickToggleDefinition(string id, ModelPresetDefinition preset, string figureGroupId)
        {
            Id = id;
            PresetId = preset.Id;
            FigureGroupId = figureGroupId ?? String.Empty;
            Group = preset.Group;
            Name = preset.Name;
            Description = preset.Description;
        }
    }

    public sealed class ModelQuickToggleState
    {
        public ModelQuickToggleDefinition Definition { get; private set; }
        public bool Available { get; private set; }
        public bool Enabled { get; private set; }
        public bool NeedsScopeUpdate { get; private set; }
        public string StatusText { get; private set; }

        internal ModelQuickToggleState(ModelQuickToggleDefinition definition, bool available,
            bool enabled, string statusText, bool needsScopeUpdate = false)
        {
            Definition = definition;
            Available = available;
            Enabled = enabled;
            NeedsScopeUpdate = needsScopeUpdate;
            StatusText = statusText ?? String.Empty;
        }
    }

    /// <summary>
    /// Owns the fixed one-click Model feature catalog. Recipes are calculated from
    /// ModelPresetEngine's baseline rules and committed outside the shared custom draft.
    /// </summary>
    public sealed class ModelQuickToggleService
    {
        private sealed class TargetFamily
        {
            internal string Id;
            internal readonly List<ModelQuickToggleDefinition> Members = new List<ModelQuickToggleDefinition>();
            internal readonly Dictionary<string, int> BaselineTargets = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        private readonly ModelEditBatchService service;
        private readonly ReadOnlyCollection<ModelQuickToggleDefinition> definitions;
        private readonly Dictionary<string, ModelQuickToggleDefinition> definitionsById =
            new Dictionary<string, ModelQuickToggleDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, int>> recipeTargets =
            new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> unavailableReasons =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, TargetFamily> familiesByDefinitionId =
            new Dictionary<string, TargetFamily>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> activeDefinitionByFamily =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, ModelValidationCapability> capabilitiesById;
        private readonly Dictionary<string, List<ModelValidationCapability>> capabilitiesByRecord;
        private readonly Dictionary<string, ModelFieldSchemaEntry> schemaByCapabilityId;

        public ReadOnlyCollection<ModelQuickToggleDefinition> Definitions { get { return definitions; } }

        public ModelQuickToggleService(ModelEditBatchService modelEditBatchService)
        {
            if (modelEditBatchService == null) throw new ArgumentNullException("modelEditBatchService");
            service = modelEditBatchService;
            List<ModelQuickToggleDefinition> rows = CreateDefinitions();
            foreach (ModelQuickToggleDefinition definition in rows) definitionsById.Add(definition.Id, definition);
            definitions = new ReadOnlyCollection<ModelQuickToggleDefinition>(rows);
            capabilitiesById = service.Capabilities.ToDictionary(item => item.Id, StringComparer.Ordinal);
            capabilitiesByRecord = ModelPresetEngine.BuildRecordIndex(service.Capabilities);
            schemaByCapabilityId = new Dictionary<string, ModelFieldSchemaEntry>(StringComparer.Ordinal);
            foreach (ModelValidationCapability capability in service.Capabilities)
            {
                ModelFieldSchemaEntry entry;
                if (service.TryGetFieldSchemaEntry(capability.Id, out entry))
                    schemaByCapabilityId.Add(capability.Id, entry);
            }
            BuildRecipeTargets();
            BuildAddressOverlapFamilies();
        }

        public ReadOnlyCollection<ModelQuickToggleState> ReadStates()
        {
            IList<ModelBatchValueSnapshot> snapshots = service.ReadCurrent();
            Dictionary<string, ModelBatchValueSnapshot> snapshotsById = snapshots.ToDictionary(
                item => item.CapabilityId, StringComparer.Ordinal);
            List<ModelQuickToggleState> states = BuildStates(snapshotsById);
            UpdateActiveDefinitions(states);
            return new ReadOnlyCollection<ModelQuickToggleState>(states);
        }

        internal ReadOnlyCollection<string> GetRecipeTargetIds(string definitionId)
        {
            ModelQuickToggleDefinition definition = FindDefinition(definitionId);
            Dictionary<string, int> targets;
            if (!recipeTargets.TryGetValue(definition.Id, out targets))
                return new ReadOnlyCollection<string>(new List<string>());
            return new ReadOnlyCollection<string>(targets.Keys.OrderBy(id => id, StringComparer.Ordinal).ToList());
        }

        // Pure target calculation for the unified pending editor. No file reads or writes.
        internal IDictionary<string, int> GetPendingTargets(string definitionId, bool enabled)
        {
            ModelQuickToggleDefinition definition = FindDefinition(definitionId);
            Dictionary<string, int> recipe;
            if (!recipeTargets.TryGetValue(definition.Id, out recipe))
                throw new InvalidOperationException("预设当前不可用：" + unavailableReasons[definition.Id]);
            TargetFamily family = familiesByDefinitionId[definition.Id];
            Dictionary<string, int> targets = new Dictionary<string, int>(family.BaselineTargets, StringComparer.Ordinal);
            if (enabled) foreach (KeyValuePair<string, int> item in recipe) targets[item.Key] = item.Value;
            return targets;
        }

        internal ReadOnlyCollection<ModelQuickToggleState> ReadCachedStates(bool includePending)
        {
            IDictionary<string, int> observed = service.ObservedValues;
            IDictionary<string, int> draft = service.DraftValues;
            if (observed.Count != capabilitiesById.Count)
                return new ReadOnlyCollection<ModelQuickToggleState>(definitions.Select(item =>
                    new ModelQuickToggleState(item, false, false, "尚未读取实际数值。")).ToList());
            Dictionary<string, ModelBatchValueSnapshot> snapshots = new Dictionary<string, ModelBatchValueSnapshot>(StringComparer.Ordinal);
            foreach (ModelValidationCapability capability in service.Capabilities)
            {
                int target;
                int current = includePending && draft.TryGetValue(capability.Id, out target) ? target : observed[capability.Id];
                snapshots[capability.Id] = new ModelBatchValueSnapshot(capability,
                    System.IO.Path.Combine(service.TargetDirectory, capability.ModelRelativePath), current, null);
            }
            return new ReadOnlyCollection<ModelQuickToggleState>(BuildStates(snapshots));
        }

        internal bool HasPendingChanges(string definitionId)
        {
            ModelQuickToggleDefinition definition = FindDefinition(definitionId);
            TargetFamily family;
            IDictionary<string, int> draft = service.DraftValues;
            return familiesByDefinitionId.TryGetValue(definition.Id, out family) &&
                family.BaselineTargets.Keys.Any(id => draft.ContainsKey(id));
        }

        public ModelBatchOperationResult Enable(string definitionId)
        {
            ModelQuickToggleDefinition definition = FindDefinition(definitionId);
            if (definition.PresetId == "figure-service-speed")
                return CreateFailure("行人移速最大已迁到EXE修改；此Model入口仅用于还原旧版修改。");
            Dictionary<string, int> recipe;
            if (!recipeTargets.TryGetValue(definition.Id, out recipe))
                return CreateFailure("一键功能当前不可用：" + unavailableReasons[definition.Id]);
            TargetFamily family = familiesByDefinitionId[definition.Id];
            Dictionary<string, int> targets = new Dictionary<string, int>(family.BaselineTargets,
                StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> target in recipe) targets[target.Key] = target.Value;
            ModelBatchOperationResult result = service.ApplyTargetValuesImmediately(targets);
            if (result.Succeeded) activeDefinitionByFamily[family.Id] = definition.Id;
            return result;
        }

        public ModelBatchOperationResult Disable(string definitionId)
        {
            ModelQuickToggleDefinition definition = FindDefinition(definitionId);
            Dictionary<string, int> recipe;
            if (!recipeTargets.TryGetValue(definition.Id, out recipe))
                return CreateFailure("一键功能当前不可用：" + unavailableReasons[definition.Id]);
            TargetFamily family = familiesByDefinitionId[definition.Id];

            // Read only committed values. This also recovers the active option if the
            // form was reopened after a successful option switch.
            IList<ModelBatchValueSnapshot> snapshots = service.ReadCurrent();
            Dictionary<string, ModelBatchValueSnapshot> snapshotsById = snapshots.ToDictionary(
                item => item.CapabilityId, StringComparer.Ordinal);
            List<ModelQuickToggleState> states = BuildStates(snapshotsById);
            UpdateActiveDefinitions(states);
            string activeDefinition;
            if (activeDefinitionByFamily.TryGetValue(family.Id, out activeDefinition) &&
                !String.Equals(activeDefinition, definition.Id, StringComparison.Ordinal))
            {
                return CreateSuccessNoOp("该字段组当前由另一固定功能接管；旧功能关闭未改动新方案。");
            }

            Dictionary<string, int> baselineTargets = new Dictionary<string, int>(family.BaselineTargets,
                StringComparer.Ordinal);
            ModelBatchOperationResult result = service.ApplyTargetValuesImmediately(baselineTargets);
            if (result.Succeeded) activeDefinitionByFamily.Remove(family.Id);
            return result;
        }

        private void BuildRecipeTargets()
        {
            foreach (ModelQuickToggleDefinition definition in definitions)
            {
                try
                {
                    string[] selectedIds = IsFigurePreset(definition.PresetId)
                        ? GetFigureRepresentativeIds(definition)
                        : ModelPresetEngine.SelectApplicableCapabilityIds(definition.PresetId,
                            service.Capabilities, capabilitiesByRecord);
                    if (RequiresPositiveStorageBaseline(definition.PresetId))
                        selectedIds = selectedIds.Where(id => capabilitiesById[id].BaselineValue > 0).ToArray();
                    Dictionary<string, int> targets = ModelPresetEngine.BuildTargets(service,
                        definition.PresetId, selectedIds, capabilitiesById, capabilitiesByRecord);
                    foreach (string id in targets.Keys)
                    {
                        ModelValidationCapability capability;
                        if (!capabilitiesById.TryGetValue(id, out capability))
                            throw new InvalidOperationException("预设返回了未登记字段能力：" + id);
                        if (!capability.IsValueAllowed(targets[id]))
                            throw new InvalidOperationException("目标值不符合该字段的输入约束：" + capability.StableAddress);
                    }
                    recipeTargets.Add(definition.Id, targets);
                }
                catch (Exception error)
                {
                    unavailableReasons[definition.Id] = error.Message;
                }
            }
        }

        private string[] GetFigureRepresentativeIds(ModelQuickToggleDefinition definition)
        {
            List<string> selected = new List<string>();
            foreach (KeyValuePair<string, List<ModelValidationCapability>> record in capabilitiesByRecord)
            {
                ModelValidationCapability representative = null;
                ModelFieldSchemaEntry representativeEntry = null;
                int selectedRank = Int32.MaxValue;
                foreach (ModelValidationCapability capability in record.Value)
                {
                    ModelFieldSchemaEntry entry;
                    if (!schemaByCapabilityId.TryGetValue(capability.Id, out entry) ||
                        !(String.Equals(definition.FigureGroupId, FigureTargetGroupCatalog.PlayerCombatGroupId,
                            StringComparison.Ordinal)
                            ? FigureTargetGroupCatalog.IsPlayerCombatGroup(entry.FigureGroupId)
                            : String.Equals(entry.FigureGroupId, definition.FigureGroupId, StringComparison.Ordinal)) ||
                        !FigureTargetGroupCatalog.CanUseSimplePreset(entry.RowCategory, definition.PresetId))
                        continue;
                    int rank = FigureFieldRank(definition.PresetId, capability.Field);
                    if (rank < 0 || !CanTriggerFigureRecipe(definition.PresetId, capability, record.Value)) continue;
                    if (rank < selectedRank)
                    {
                        representative = capability;
                        representativeEntry = entry;
                        selectedRank = rank;
                    }
                }
                if (representative != null && representativeEntry != null) selected.Add(representative.Id);
            }
            return selected.ToArray();
        }

        private static int FigureFieldRank(string presetId, string field)
        {
            string normalized = field ?? String.Empty;
            switch (presetId)
            {
                case "military-max-health": return normalized == "HitPoints" ? 0 : -1;
                case "military-max-attack": return normalized == "Attack" ? 0 : normalized == "MissileAttack" ? 1 : -1;
                case "military-max-defense": return normalized == "Armor" ? 0 : normalized == "MissileArmor" ? 1 : -1;
                case "military-max-speed": return normalized == "Speed" ? 0 : -1;
                case "military-max-missile-range-32": return normalized == "MissileRange" ? 0 : -1;
                case "military-max-missile-rate-50": return normalized == "MissileRate" ? 0 : -1;
                case "figure-high-health": return normalized == "HitPoints" ? 0 : -1;
                case "figure-high-attack": return normalized == "Attack" ? 0 : normalized == "MissileAttack" ? 1 : -1;
                case "figure-high-defense": return normalized == "Armor" ? 0 : normalized == "MissileArmor" ? 1 : -1;
                case "figure-high-speed":
                case "figure-service-speed": return normalized == "Speed" ? 0 : -1;
                case "figure-high-missile-rate": return normalized == "MissileRate" ? 0 : -1;
                default: return -1;
            }
        }

        private static bool CanTriggerFigureRecipe(string presetId, ModelValidationCapability capability,
            IList<ModelValidationCapability> record)
        {
            if (presetId == "military-max-health")
                return capability.Field == "HitPoints" && capability.BaselineValue > 0 && capability.BaselineValue < 500;
            if (presetId == "military-max-attack")
                return (capability.Field == "Attack" && capability.BaselineValue > 0 && capability.BaselineValue < 120) ||
                    (capability.Field == "MissileAttack" && capability.BaselineValue > 0 && capability.BaselineValue < 60);
            if (presetId == "military-max-defense")
                return (capability.Field == "Armor" || capability.Field == "MissileArmor") &&
                    capability.BaselineValue >= 0 && capability.BaselineValue < 19;
            if (presetId == "military-max-speed")
                return capability.Field == "Speed" && capability.BaselineValue > 0 && capability.BaselineValue < 18;
            if (presetId == "military-max-missile-range-32")
                return capability.Field == "MissileRange" && capability.BaselineValue > 0 &&
                    capability.BaselineValue < 32 && record.Any(item => item.Field == "MissileAttack" && item.BaselineValue > 0);
            if (presetId == "military-max-missile-rate-50")
            {
                if (capability.Field != "MissileRate" || capability.BaselineValue <= 50) return false;
                return record.Any(item => item.Field == "MissileAttack" && item.BaselineValue > 0);
            }
            if (presetId == "figure-high-speed" || presetId == "figure-service-speed")
                return capability.BaselineValue > 0 && capability.BaselineValue < 18;
            if (presetId == "figure-high-missile-rate")
            {
                if (capability.BaselineValue <= 0) return false;
                return record.Any(item => item.Field == "MissileAttack" && item.BaselineValue > 0);
            }
            return capability.BaselineValue > 0;
        }

        private void BuildAddressOverlapFamilies()
        {
            int[] parent = Enumerable.Range(0, definitions.Count).ToArray();
            Dictionary<string, int> indexByDefinitionId = definitions.Select((item, index) =>
                new { item.Id, Index = index }).ToDictionary(item => item.Id, item => item.Index,
                    StringComparer.Ordinal);
            Dictionary<string, List<int>> ownersByCapabilityId =
                new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (ModelQuickToggleDefinition definition in definitions)
            {
                Dictionary<string, int> targets;
                if (!recipeTargets.TryGetValue(definition.Id, out targets)) continue;
                int definitionIndex = indexByDefinitionId[definition.Id];
                foreach (string capabilityId in targets.Keys)
                {
                    List<int> owners;
                    if (!ownersByCapabilityId.TryGetValue(capabilityId, out owners))
                    {
                        owners = new List<int>();
                        ownersByCapabilityId.Add(capabilityId, owners);
                    }
                    owners.Add(definitionIndex);
                }
            }
            foreach (List<int> owners in ownersByCapabilityId.Values)
                for (int i = 1; i < owners.Count; i++) Union(parent, owners[0], owners[i]);

            Dictionary<int, TargetFamily> families = new Dictionary<int, TargetFamily>();
            foreach (ModelQuickToggleDefinition definition in definitions)
            {
                if (!recipeTargets.ContainsKey(definition.Id)) continue;
                int index = indexByDefinitionId[definition.Id];
                int root = Find(parent, index);
                TargetFamily family;
                if (!families.TryGetValue(root, out family))
                {
                    family = new TargetFamily { Id = definition.Id };
                    families.Add(root, family);
                }
                family.Members.Add(definition);
                familiesByDefinitionId.Add(definition.Id, family);
                foreach (string capabilityId in recipeTargets[definition.Id].Keys)
                {
                    ModelValidationCapability capability = capabilitiesById[capabilityId];
                    family.BaselineTargets[capabilityId] = capability.BaselineValue;
                }
                if (definition.PresetId == "military-max-missile-rate-50")
                {
                    // Restore all fields the retired zero-rate preset owned, including
                    // the three whose original value already equals the new target.
                    foreach (List<ModelValidationCapability> record in capabilitiesByRecord.Values)
                    {
                        ModelValidationCapability rate = record.FirstOrDefault(item => item.Field == "MissileRate" && item.BaselineValue > 0);
                        ModelFieldSchemaEntry entry;
                        if (rate != null && record.Any(item => item.Field == "MissileAttack" && item.BaselineValue > 0) &&
                            schemaByCapabilityId.TryGetValue(rate.Id, out entry) &&
                            FigureTargetGroupCatalog.IsPlayerCombatGroup(entry.FigureGroupId))
                            family.BaselineTargets[rate.Id] = rate.BaselineValue;
                    }
                }
            }
        }

        private List<ModelQuickToggleState> BuildStates(
            IDictionary<string, ModelBatchValueSnapshot> snapshotsById)
        {
            List<ModelQuickToggleState> states = new List<ModelQuickToggleState>();
            foreach (ModelQuickToggleDefinition definition in definitions)
            {
                Dictionary<string, int> recipe;
                if (!recipeTargets.TryGetValue(definition.Id, out recipe))
                {
                    states.Add(new ModelQuickToggleState(definition, false, false,
                        "不可用：" + unavailableReasons[definition.Id]));
                    continue;
                }
                TargetFamily family = familiesByDefinitionId[definition.Id];
                Dictionary<string, int> effectiveTargets = GetEffectiveTargets(definition, family);
                bool targetMatches = MatchesCommittedValues(effectiveTargets, snapshotsById);
                bool baselineMatches = MatchesCommittedValues(family.BaselineTargets, snapshotsById);
                bool enabled = targetMatches && !baselineMatches;
                bool legacyRate = definition.PresetId == "military-max-missile-rate-50" &&
                    MatchesCommittedValues(family.BaselineTargets.ToDictionary(item => item.Key, item => 0, StringComparer.Ordinal), snapshotsById);
                bool legacyRange = definition.PresetId == "military-max-missile-range-32" &&
                    MatchesCommittedValues(recipe.ToDictionary(item => item.Key, item => Math.Max(capabilitiesById[item.Key].BaselineValue, 13), StringComparer.Ordinal), snapshotsById);
                bool needsScopeUpdate = !targetMatches && (legacyRate || legacyRange || MatchesLegacyServiceScope(definition, recipe, snapshotsById));
                string state = enabled ? "已开启" : legacyRate ? "旧射速值0；可更新为50" : legacyRange ? "旧射程值13；可更新为32" : needsScopeUpdate ? "已开启旧范围；可更新范围" :
                    baselineMatches ? "已关闭（原版值）" : "自定义/混合值";
                states.Add(new ModelQuickToggleState(definition, true, enabled, state, needsScopeUpdate));
            }
            return states;
        }

        private bool MatchesLegacyServiceScope(ModelQuickToggleDefinition definition,
            IDictionary<string, int> recipe, IDictionary<string, ModelBatchValueSnapshot> snapshots)
        {
            if (definition.Id != "figure-service-speed@service-staff" || recipe.Count != 195) return false;
            HashSet<string> latestObjects = new HashSet<string>(new[]
            { "Trade ship from", "Fishing boat", "Nobleman", "Contestant" }, StringComparer.Ordinal);
            Dictionary<string, int> scope130 = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, int> scope170 = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, int> scope175 = new Dictionary<string, int>(StringComparer.Ordinal);
            int count130 = 0, count170 = 0, count175 = 0;
            foreach (KeyValuePair<string, int> target in recipe)
            {
                ModelFieldSchemaEntry entry;
                if (!schemaByCapabilityId.TryGetValue(target.Key, out entry)) return false;
                bool latest = latestObjects.Contains(entry.ObjectName);
                bool before170 = !latest && entry.RowCategory != "city-service-speed-only";
                bool before175 = !latest && entry.ObjectName != "Competitor";
                int baseline = capabilitiesById[target.Key].BaselineValue;
                scope130.Add(target.Key, before170 ? target.Value : baseline);
                scope170.Add(target.Key, before175 ? target.Value : baseline);
                scope175.Add(target.Key, latest ? baseline : target.Value);
                if (before170) count130++;
                if (before175) count170++;
                if (!latest) count175++;
            }
            return count130 == 130 && count170 == 170 && count175 == 175 &&
                (MatchesCommittedValues(scope130, snapshots) || MatchesCommittedValues(scope170, snapshots) ||
                    MatchesCommittedValues(scope175, snapshots));
        }

        private Dictionary<string, int> GetEffectiveTargets(ModelQuickToggleDefinition definition,
            TargetFamily family)
        {
            Dictionary<string, int> result = new Dictionary<string, int>(family.BaselineTargets,
                StringComparer.Ordinal);
            Dictionary<string, int> recipe = recipeTargets[definition.Id];
            foreach (KeyValuePair<string, int> target in recipe) result[target.Key] = target.Value;
            return result;
        }

        private void UpdateActiveDefinitions(IList<ModelQuickToggleState> states)
        {
            Dictionary<string, List<ModelQuickToggleState>> enabledByFamily =
                new Dictionary<string, List<ModelQuickToggleState>>(StringComparer.Ordinal);
            foreach (ModelQuickToggleState state in states)
            {
                if (!state.Available || !state.Enabled) continue;
                TargetFamily family = familiesByDefinitionId[state.Definition.Id];
                List<ModelQuickToggleState> enabled;
                if (!enabledByFamily.TryGetValue(family.Id, out enabled))
                {
                    enabled = new List<ModelQuickToggleState>();
                    enabledByFamily.Add(family.Id, enabled);
                }
                enabled.Add(state);
            }
            foreach (KeyValuePair<string, TargetFamily> familyEntry in familiesByDefinitionId
                .Values.Distinct().ToDictionary(item => item.Id, item => item, StringComparer.Ordinal))
            {
                List<ModelQuickToggleState> enabled;
                if (!enabledByFamily.TryGetValue(familyEntry.Key, out enabled) || enabled.Count == 0)
                {
                    activeDefinitionByFamily.Remove(familyEntry.Key);
                    continue;
                }
                string currentOwner;
                if (enabled.Count == 1)
                    activeDefinitionByFamily[familyEntry.Key] = enabled[0].Definition.Id;
                else if (!activeDefinitionByFamily.TryGetValue(familyEntry.Key, out currentOwner) ||
                    !enabled.Any(item => String.Equals(item.Definition.Id, currentOwner, StringComparison.Ordinal)))
                    activeDefinitionByFamily.Remove(familyEntry.Key);
            }
        }

        private static bool MatchesCommittedValues(IDictionary<string, int> values,
            IDictionary<string, ModelBatchValueSnapshot> snapshotsById)
        {
            foreach (KeyValuePair<string, int> value in values)
            {
                ModelBatchValueSnapshot snapshot;
                if (!snapshotsById.TryGetValue(value.Key, out snapshot) || snapshot.CurrentValue != value.Value)
                    return false;
            }
            return true;
        }

        private ModelQuickToggleDefinition FindDefinition(string definitionId)
        {
            ModelQuickToggleDefinition definition;
            if (String.IsNullOrEmpty(definitionId) || !definitionsById.TryGetValue(definitionId, out definition))
                throw new KeyNotFoundException("一键功能目录中没有该固定项：" + definitionId);
            return definition;
        }

        private static List<ModelQuickToggleDefinition> CreateDefinitions()
        {
            List<ModelQuickToggleDefinition> result = new List<ModelQuickToggleDefinition>();
            foreach (ModelPresetDefinition preset in ModelPresetEngine.Definitions)
            {
                // Removed presets retain their field identities for old profiles
                // and global original restoration, but have no one-click entry.
                if (preset.Id == "housing-disease-off" || preset.Id == "figure-service-speed") continue;
                if (ModelPresetEngine.IsMilitaryMaximumPreset(preset.Id))
                {
                    result.Add(new ModelQuickToggleDefinition(preset.Id + "@" + FigureTargetGroupCatalog.PlayerCombatGroupId,
                        preset, FigureTargetGroupCatalog.PlayerCombatGroupId));
                }
                else if (FigureTargetGroupCatalog.IsCombatPreset(preset.Id))
                {
                    // The earlier倍率 recipes remain available through ModelPresetEngine with their original IDs,
                    // but the fixed one-click rows use the researched documented-value candidates below.
                    continue;
                }
                else
                {
                    result.Add(new ModelQuickToggleDefinition(preset.Id, preset, String.Empty));
                }
            }
            return result;
        }

        private static bool IsFigurePreset(string presetId)
        {
            return FigureTargetGroupCatalog.IsCombatPreset(presetId);
        }

        private static bool RequiresPositiveStorageBaseline(string presetId)
        {
            return presetId == "horse-storage-2x" || presetId == "horse-storage-4x" ||
                presetId == "armor-storage-2x" || presetId == "armor-storage-4x";
        }

        private static int Find(int[] parents, int item)
        {
            if (parents[item] != item) parents[item] = Find(parents, parents[item]);
            return parents[item];
        }

        private static void Union(int[] parents, int left, int right)
        {
            int leftRoot = Find(parents, left);
            int rightRoot = Find(parents, right);
            if (leftRoot != rightRoot) parents[rightRoot] = leftRoot;
        }

        private static ModelBatchOperationResult CreateFailure(string message)
        {
            return new ModelBatchOperationResult(false, false, message, new List<string>());
        }

        private static ModelBatchOperationResult CreateSuccessNoOp(string message)
        {
            return new ModelBatchOperationResult(true, true, message, new List<string>());
        }
    }
}
