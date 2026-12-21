using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    public enum ModelPresetValueState
    {
        Original,
        Preset,
        Custom,
        Mixed,
        Unavailable
    }

    public sealed class ModelPresetDefinition
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public string Group { get; private set; }
        public string Description { get; private set; }

        internal ModelPresetDefinition(string id, string name, string group, string description)
        {
            Id = id;
            Name = name;
            Group = group;
            Description = description;
        }
    }

    /// <summary>
    /// Calculates baseline-derived T04 and T06 targets and commits them to the same
    /// draft used by the simple and advanced editors. Trial targets are clearly
    /// separate from gameplay evidence and remain behind the normal file-state checks.
    /// </summary>
    public static class ModelPresetEngine
    {
        private static readonly ReadOnlyCollection<ModelPresetDefinition> definitions =
            new ReadOnlyCollection<ModelPresetDefinition>(new List<ModelPresetDefinition>
            {
                new ModelPresetDefinition("building-fire-off", "消除火灾风险", "building-risk", "将选中有效建筑的火灾风险字段 FRI 设为 0。"),
                new ModelPresetDefinition("building-collapse-off", "坍塌风险关闭", "building-risk", "将选中有效建筑的 DRI 设为 0。"),
                new ModelPresetDefinition("negative-attraction-off", "消除负吸引力", "attraction", "仅对原版 DES 为负的建筑，将 DES/STP/SZE/RGE 设为 0。"),
                new ModelPresetDefinition("high-attraction", "高吸引力", "attraction", "固定候选值 DES=30、STP=2、SZE=-2、RGE=6。"),
                new ModelPresetDefinition("building-cost-half", "建造费用半价", "building-cost", "按各难度基准 CST 向上取整折半；原值 0 保持 0。"),
                new ModelPresetDefinition("building-cost-quarter", "建造费用四分之一", "building-cost", "按各难度基准 CST 向上取整至四分之一；原值 0 保持 0。"),
                new ModelPresetDefinition("building-cost-free", "免费建造", "building-cost", "仅将 CST 设为 0，不修改材料需求。"),
                new ModelPresetDefinition("regular-population-2x", "普通住宅人口 2 倍", "regular-population", "按所选难度的普通住宅基准人口计算。"),
                new ModelPresetDefinition("regular-population-4x", "普通住宅人口 4 倍", "regular-population", "按所选难度的普通住宅基准人口计算。"),
                new ModelPresetDefinition("elite-population-2x", "高级住宅人口容量 2 倍", "elite-population", "按所选难度的高级住宅基准人口计算。"),
                new ModelPresetDefinition("elite-population-4x", "高级住宅人口容量 4 倍", "elite-population", "按所选难度的高级住宅基准人口计算。"),
                new ModelPresetDefinition("horse-storage-2x", "高级住宅战马／战车储量 2 倍", "horse-storage", "按各难度原版 EVO_MAX_HORSES 计算，不累乘。"),
                new ModelPresetDefinition("horse-storage-4x", "高级住宅战马／战车储量 4 倍", "horse-storage", "按各难度原版 EVO_MAX_HORSES 计算，不累乘。"),
                new ModelPresetDefinition("armor-storage-2x", "高级住宅铠甲储量 2 倍", "armor-storage", "按各难度原版 EVO_MAX_ARMOR 计算，不累乘。"),
                new ModelPresetDefinition("armor-storage-4x", "高级住宅铠甲储量 4 倍", "armor-storage", "按各难度原版 EVO_MAX_ARMOR 计算，不累乘。"),
                new ModelPresetDefinition("housing-tax-2x", "住宅税收倍率 2 倍", "housing-tax", "按各难度原版 EVO_TAX_RATE 计算，不改全城税表。"),
                new ModelPresetDefinition("housing-tax-4x", "住宅税收倍率 4 倍", "housing-tax", "按各难度原版 EVO_TAX_RATE 计算，不改全城税表。"),
                new ModelPresetDefinition("housing-tax-8x", "住宅税收倍率 8 倍", "housing-tax", "按各难度原版 EVO_TAX_RATE 计算，不改全城税表。"),
                new ModelPresetDefinition("housing-crime-off", "住宅犯罪风险关闭", "housing-risk", "将住宅正的犯罪风险增量与基值设为 0，负值保留。"),
                new ModelPresetDefinition("housing-disease-off", "住宅疾病风险关闭", "housing-risk", "将住宅正的疾病风险增量设为 0，负值保留。"),
                new ModelPresetDefinition("figure-high-health", "人物血量基准 2 倍", "figure-health", "逐对象、逐难度将正 HitPoints 基准值乘 2。"),
                new ModelPresetDefinition("figure-high-attack", "人物攻击字段基准 2 倍", "figure-attack", "将对象原本为正的 Attack 与 MissileAttack 分别乘 2。"),
                new ModelPresetDefinition("figure-high-defense", "人物防御字段基准 2 倍", "figure-defense", "将对象原本为正的 Armor 与 MissileArmor 分别乘 2。"),
                new ModelPresetDefinition("figure-high-speed", "人物 Speed 设为 18", "figure-speed", "仅将正值且低于 18 的 Speed 设为 18；0 与不低于 18 的值不改。"),
                new ModelPresetDefinition("figure-high-missile-rate", "射速字段数值基准 2 倍", "figure-missile-rate", "远程攻击为正且 MissileRate 为正时将该字段乘 2；数值增大不代表射击变快。"),
                new ModelPresetDefinition("military-max-health", "军事单位生命值最大", "military-health-max", "仅玩家主力、守卫和玩家战船；以原版单位记录最高生命值 500 为候选目标，未确认稳定上限；基准已达到或超过候选值则保留。"),
                new ModelPresetDefinition("military-max-attack", "军事单位攻击力最大", "military-attack-max", "仅玩家主力、守卫和玩家战船；原版单位记录最高攻击字段候选为近战 120、远程 60，未确认稳定上限；保留已高于候选值的基准。"),
                new ModelPresetDefinition("military-max-defense", "军事单位防御力最大", "military-defense-max", "仅玩家主力、守卫和玩家战船；近战护甲与抗远程护甲字段候选值设为 19，静态消费路径有 clamp 证据。"),
                new ModelPresetDefinition("military-max-speed", "军事单位移速最大", "military-speed-max", "仅玩家主力、守卫和玩家战船；仅提升正值且低于原版注释最高档 18 的移速；0 与已达 18 的值保留。"),
                new ModelPresetDefinition("military-max-missile-range-32", "军事单位射程最大", "military-missile-range-max", "仅己方有远程能力的主力、守卫和战船，将低于32的正射程设为32；原值为0或已达到32的记录保持。"),
                new ModelPresetDefinition("military-max-missile-rate-50", "军事单位射速最大", "military-missile-rate-max", "仅己方原有远程能力的军事对象，将高于原版最小正值50的射速计时字段设为50。"),
                new ModelPresetDefinition("figure-service-speed", "旧版行人移速Model记录", "figure-speed", "仅保留旧范围识别与显式还原；行人移速最大已迁到EXE修改，不再通过此预设开启。")
            });

        public static ReadOnlyCollection<ModelPresetDefinition> Definitions { get { return definitions; } }

        public static ModelPresetDefinition Find(string presetId)
        {
            ModelPresetDefinition definition = definitions.FirstOrDefault(item =>
                String.Equals(item.Id, presetId, StringComparison.Ordinal));
            if (definition == null) throw new KeyNotFoundException("未知 Model 预设：" + presetId);
            return definition;
        }

        internal static bool IsMilitaryMaximumPreset(string presetId)
        {
            return FigureTargetGroupCatalog.IsMilitaryMaximumPreset(presetId);
        }

        public static string[] SelectApplicableCapabilityIds(string presetId,
            IEnumerable<ModelValidationCapability> candidates)
        {
            Find(presetId);
            if (candidates == null) throw new ArgumentNullException("candidates");
            return SelectApplicableCapabilityIds(presetId, candidates,
                (IDictionary<string, List<ModelValidationCapability>>)null);
        }

        internal static string[] SelectApplicableCapabilityIds(string presetId,
            IEnumerable<ModelValidationCapability> candidates,
            IDictionary<string, List<ModelValidationCapability>> candidatesByRecord)
        {
            Find(presetId);
            if (candidates == null) throw new ArgumentNullException("candidates");
            if (FigureTargetGroupCatalog.IsCombatPreset(presetId)) return new string[0];
            ModelValidationCapability[] candidateList = candidates.Where(item => item != null).ToArray();
            List<string> result = new List<string>();
            IDictionary<string, List<ModelValidationCapability>> recordIndex = candidatesByRecord ??
                BuildRecordIndex(candidateList);
            foreach (ModelValidationCapability capability in candidateList)
            {
                // A catalog filter rejects most capabilities. Keep that path non-throwing;
                // explicit invalid selections still go through ValidatePresetField below.
                if (!IsPresetFieldApplicable(presetId, capability)) continue;
                if (presetId == "negative-attraction-off")
                {
                    List<ModelValidationCapability> record;
                    if (!recordIndex.TryGetValue(RecordKey(capability), out record)) continue;
                    List<ModelValidationCapability> desirabilityFields = record.Where(item =>
                        String.Equals(item.Section, "BUILDINGS", StringComparison.OrdinalIgnoreCase) &&
                        String.Equals(item.Field, "DES", StringComparison.OrdinalIgnoreCase)).ToList();
                    if (desirabilityFields.Count != 1 || desirabilityFields[0].BaselineValue >= 0) continue;
                }
                result.Add(capability.Id);
            }
            return result.Distinct(StringComparer.Ordinal).ToArray();
        }

        public static string[] SelectApplicableCapabilityIds(string presetId,
            IEnumerable<ModelValidationCapability> candidates, ModelEditBatchService service)
        {
            if (service == null) throw new ArgumentNullException("service");
            Find(presetId);
            if (!FigureTargetGroupCatalog.IsCombatPreset(presetId))
                return SelectApplicableCapabilityIds(presetId, candidates);
            if (candidates == null) throw new ArgumentNullException("candidates");
            ModelValidationCapability[] candidateList = candidates.Where(item => item != null).ToArray();
            if (candidateList.Length == 0) return new string[0];
            IList<ModelFieldSchemaEntry> schemaEntries = service.GetFieldSchemaEntriesForRecord(candidateList[0]);
            ModelFieldSchemaEntry representative = schemaEntries.FirstOrDefault();
            if (representative == null || !FigureTargetGroupCatalog.CanUseSimplePreset(representative.RowCategory, presetId))
                return new string[0];
            List<ModelFieldSchemaEntry> required = GetFigureRequiredFields(service, candidateList[0], presetId);
            if (required.Count == 0) return new string[0];
            Dictionary<string, ModelValidationCapability> byAddress = candidateList.ToDictionary(
                item => item.StableAddress, StringComparer.OrdinalIgnoreCase);
            List<string> result = new List<string>();
            foreach (ModelFieldSchemaEntry entry in required)
            {
                ModelValidationCapability capability;
                if (!byAddress.TryGetValue(entry.StableAddress, out capability)) return new string[0];
                result.Add(capability.Id);
            }
            return result.Distinct(StringComparer.Ordinal).ToArray();
        }

        /// <summary>
        /// The selected capabilities identify object/difficulty targets. For linked
        /// recipes, every required field on each selected record must be present.
        /// Validation is completed for the entire target set before SetValues runs.
        /// </summary>
        public static ReadOnlyDictionary<string, int> ApplyPresetDraft(ModelEditBatchService service,
            string presetId, IEnumerable<string> selectedCapabilityIds)
        {
            if (service == null) throw new ArgumentNullException("service");
            RequireActivePreset(presetId);
            Dictionary<string, int> targets = BuildTargets(service, presetId, selectedCapabilityIds);
            EnsureTargetsAllowed(service, targets, presetId);
            service.SetValues(targets);
            return new ReadOnlyDictionary<string, int>(targets);
        }

        public static bool CanApplyPreset(ModelEditBatchService service, string presetId,
            IEnumerable<string> selectedCapabilityIds, out string reason)
        {
            if (service == null) throw new ArgumentNullException("service");
            try
            {
                RequireActivePreset(presetId);
                service.ReadCurrent();
                Dictionary<string, int> targets = BuildTargets(service, presetId, selectedCapabilityIds);
                EnsureTargetsAllowed(service, targets, presetId);
                reason = String.Empty;
                return true;
            }
            catch (Exception error)
            {
                reason = error.Message;
                return false;
            }
        }

        private static void RequireActivePreset(string presetId)
        {
            if (presetId == "figure-service-speed")
                throw new InvalidOperationException("行人移速最大已迁到EXE修改；旧Model预设仅允许读取和还原。");
        }

        public static ReadOnlyDictionary<string, int> RestoreGroupOriginalDraft(ModelEditBatchService service,
            string presetId, IEnumerable<string> selectedCapabilityIds)
        {
            if (service == null) throw new ArgumentNullException("service");
            Dictionary<string, int> originals = BuildRestoreTargets(service, presetId, selectedCapabilityIds);
            service.SetValues(originals);
            return new ReadOnlyDictionary<string, int>(originals);
        }

        public static bool CanRestoreGroupOriginal(ModelEditBatchService service, string presetId,
            IEnumerable<string> selectedCapabilityIds, out string reason)
        {
            if (service == null) throw new ArgumentNullException("service");
            try
            {
                BuildRestoreTargets(service, presetId, selectedCapabilityIds);
                reason = String.Empty;
                return true;
            }
            catch (Exception error)
            {
                reason = error.Message;
                return false;
            }
        }

        public static ModelPresetValueState GetState(ModelEditBatchService service, string presetId,
            IEnumerable<string> selectedCapabilityIds)
        {
            if (service == null) throw new ArgumentNullException("service");
            try
            {
                Dictionary<string, int> targets = BuildTargets(service, presetId, selectedCapabilityIds);
                if (targets.Count == 0) return ModelPresetValueState.Unavailable;

                EnsureTargetsAllowed(service, targets, presetId);

                Dictionary<string, ModelValidationCapability> capabilities = service.Capabilities
                    .ToDictionary(item => item.Id, StringComparer.Ordinal);

                Dictionary<string, ModelBatchValueSnapshot> current = service.ReadCurrent()
                    .ToDictionary(item => item.CapabilityId, StringComparer.Ordinal);
                List<ModelPresetValueState> recordStates = new List<ModelPresetValueState>();
                foreach (IGrouping<string, string> recordGroup in targets.Keys.GroupBy(
                    id => RecordKey(capabilities[id]), StringComparer.OrdinalIgnoreCase))
                {
                    bool allOriginal = true;
                    bool allPreset = true;
                    foreach (string id in recordGroup)
                    {
                        int actual = current[id].ProposedValue.HasValue
                            ? current[id].ProposedValue.Value
                            : current[id].CurrentValue;
                        if (actual != capabilities[id].BaselineValue) allOriginal = false;
                        if (actual != targets[id]) allPreset = false;
                    }
                    recordStates.Add(allOriginal ? ModelPresetValueState.Original :
                        allPreset ? ModelPresetValueState.Preset : ModelPresetValueState.Custom);
                }
                if (recordStates.Distinct().Count() > 1) return ModelPresetValueState.Mixed;
                return recordStates[0];
            }
            catch (Exception) { return ModelPresetValueState.Unavailable; }
        }

        internal static Dictionary<string, int> BuildTargets(ModelEditBatchService service, string presetId,
            IEnumerable<string> selectedCapabilityIds)
        {
            ModelPresetDefinition definition = Find(presetId);
            if (selectedCapabilityIds == null) throw new ArgumentNullException("selectedCapabilityIds");
            Dictionary<string, ModelValidationCapability> all = service.Capabilities
                .ToDictionary(item => item.Id, StringComparer.Ordinal);
            Dictionary<string, List<ModelValidationCapability>> allByRecord = BuildRecordIndex(all.Values);
            return BuildTargets(service, definition, selectedCapabilityIds, all, allByRecord);
        }

        internal static Dictionary<string, int> BuildTargets(ModelEditBatchService service, string presetId,
            IEnumerable<string> selectedCapabilityIds,
            IDictionary<string, ModelValidationCapability> capabilitiesById,
            IDictionary<string, List<ModelValidationCapability>> capabilitiesByRecord)
        {
            return BuildTargets(service, Find(presetId), selectedCapabilityIds,
                capabilitiesById, capabilitiesByRecord);
        }

        private static Dictionary<string, int> BuildTargets(ModelEditBatchService service,
            ModelPresetDefinition definition, IEnumerable<string> selectedCapabilityIds,
            IDictionary<string, ModelValidationCapability> all,
            IDictionary<string, List<ModelValidationCapability>> allByRecord)
        {
            if (service == null) throw new ArgumentNullException("service");
            if (selectedCapabilityIds == null) throw new ArgumentNullException("selectedCapabilityIds");
            if (all == null) throw new ArgumentNullException("capabilitiesById");
            if (allByRecord == null) throw new ArgumentNullException("capabilitiesByRecord");
            List<ModelValidationCapability> selected = new List<ModelValidationCapability>();
            HashSet<string> selectedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in selectedCapabilityIds)
            {
                ModelValidationCapability capability;
                if (String.IsNullOrEmpty(id) || !all.TryGetValue(id, out capability))
                    throw new InvalidOperationException("选择中含有未登记的 Model 能力 ID。" );
                if (selectedIds.Add(id)) selected.Add(capability);
            }
            if (selected.Count == 0) throw new InvalidOperationException("请先选择可编辑字段或对象。" );

            Dictionary<string, int> targets = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, List<ModelValidationCapability>> records = new Dictionary<string, List<ModelValidationCapability>>(StringComparer.OrdinalIgnoreCase);
            foreach (ModelValidationCapability capability in selected)
            {
                string recordKey = RecordKey(capability);
                List<ModelValidationCapability> record;
                if (!records.TryGetValue(recordKey, out record))
                {
                    if (!allByRecord.TryGetValue(recordKey, out record))
                        throw new InvalidOperationException("能力目录缺少对象字段组：" + capability.StableAddress);
                    records.Add(recordKey, record);
                }
                AddPresetTargets(service, definition.Id, capability, record, targets);
            }
            if (targets.Count == 0) throw new InvalidOperationException("所选字段不适用于此预设。" );
            return targets;
        }

        private static Dictionary<string, int> BuildRestoreTargets(ModelEditBatchService service,
            string presetId, IEnumerable<string> selectedCapabilityIds)
        {
            Find(presetId);
            if (selectedCapabilityIds == null) throw new ArgumentNullException("selectedCapabilityIds");
            Dictionary<string, ModelValidationCapability> all = service.Capabilities
                .ToDictionary(item => item.Id, StringComparer.Ordinal);
            Dictionary<string, List<ModelValidationCapability>> allByRecord = BuildRecordIndex(all.Values);
            List<ModelValidationCapability> selected = new List<ModelValidationCapability>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in selectedCapabilityIds)
            {
                ModelValidationCapability capability;
                if (String.IsNullOrEmpty(id) || !all.TryGetValue(id, out capability))
                    throw new InvalidOperationException("选择中含有未登记的 Model 能力 ID。" );
                if (seen.Add(id)) selected.Add(capability);
            }
            if (selected.Count == 0) throw new InvalidOperationException("请先选择已验证的字段或对象。" );

            Dictionary<string, int> originals = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (ModelValidationCapability capability in selected)
            {
                List<ModelValidationCapability> record;
                if (!allByRecord.TryGetValue(RecordKey(capability), out record))
                    throw new InvalidOperationException("能力目录缺少对象字段组：" + capability.StableAddress);
                if (FigureTargetGroupCatalog.IsCombatPreset(presetId))
                {
                    AddFigureOriginalTargets(service, presetId, capability, record, originals);
                    continue;
                }
                if (presetId == "high-attraction" || presetId == "negative-attraction-off")
                {
                    if (!IsEditableBuildingName(capability.ObjectName) || capability.Section.ToUpperInvariant() != "BUILDINGS" ||
                        !new string[] { "DES", "STP", "SZE", "RGE" }.Contains(capability.Field.ToUpperInvariant()))
                        InvalidSelection(presetId, capability);
                    foreach (string field in new string[] { "DES", "STP", "SZE", "RGE" })
                    {
                        ModelValidationCapability linked = RequireField(record, "BUILDINGS", field, capability, presetId);
                        originals[linked.Id] = linked.BaselineValue;
                    }
                }
                else if (presetId == "housing-crime-off")
                {
                    if (capability.Section.ToUpperInvariant() != "HOUSES" || !IsEligibleHouse(capability.ObjectName) ||
                        !new string[] { "EVO_CRIME_INC", "EVO_CRIME_BASE" }.Contains(capability.Field.ToUpperInvariant()))
                        InvalidSelection(presetId, capability);
                    foreach (string field in new string[] { "EVO_CRIME_INC", "EVO_CRIME_BASE" })
                    {
                        ModelValidationCapability linked = RequireField(record, "HOUSES", field, capability, presetId);
                        originals[linked.Id] = linked.BaselineValue;
                    }
                }
                else
                {
                    ValidatePresetField(presetId, capability);
                    originals[capability.Id] = capability.BaselineValue;
                }
            }
            return originals;
        }

        private static List<ModelFieldSchemaEntry> GetFigureRequiredFields(ModelEditBatchService service,
            ModelValidationCapability capability, string presetId)
        {
            IList<ModelFieldSchemaEntry> recordEntries = service.GetFieldSchemaEntriesForRecord(capability);
            ModelFieldSchemaEntry representative = recordEntries.FirstOrDefault();
            if (representative == null || !FigureTargetGroupCatalog.CanUseSimplePreset(representative.RowCategory, presetId))
                InvalidSelection(presetId, capability);

            Dictionary<string, ModelFieldSchemaEntry> fields = recordEntries
                .Where(entry => entry.IsKnownField && entry.IsCapabilityEligible)
                .GroupBy(entry => entry.Field, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);
            List<string> requestedFields = new List<string>();
            switch (presetId)
            {
                case "military-max-health": requestedFields.Add("HitPoints"); break;
                case "military-max-attack": requestedFields.Add("Attack"); requestedFields.Add("MissileAttack"); break;
                case "military-max-defense": requestedFields.Add("Armor"); requestedFields.Add("MissileArmor"); break;
                case "military-max-speed": requestedFields.Add("Speed"); break;
                case "military-max-missile-range-32":
                case "military-max-missile-rate-50":
                    ModelFieldSchemaEntry maxMissileAttack;
                    int maxMissileValue;
                    if (!fields.TryGetValue("MissileAttack", out maxMissileAttack) ||
                        !Int32.TryParse(maxMissileAttack.BaselineText, NumberStyles.AllowLeadingSign,
                            CultureInfo.InvariantCulture, out maxMissileValue) || maxMissileValue <= 0)
                        return new List<ModelFieldSchemaEntry>();
                    requestedFields.Add(presetId == "military-max-missile-range-32" ? "MissileRange" : "MissileRate");
                    break;
                case "figure-high-health": requestedFields.Add("HitPoints"); break;
                case "figure-high-attack": requestedFields.Add("Attack"); requestedFields.Add("MissileAttack"); break;
                case "figure-high-defense": requestedFields.Add("Armor"); requestedFields.Add("MissileArmor"); break;
                case "figure-high-speed":
                case "figure-service-speed": requestedFields.Add("Speed"); break;
                case "figure-high-missile-rate":
                    ModelFieldSchemaEntry missileAttack;
                    int missileValue;
                    if (!fields.TryGetValue("MissileAttack", out missileAttack) ||
                        !Int32.TryParse(missileAttack.BaselineText, NumberStyles.AllowLeadingSign,
                            CultureInfo.InvariantCulture, out missileValue) || missileValue <= 0)
                        return new List<ModelFieldSchemaEntry>();
                    requestedFields.Add("MissileRate");
                    break;
                default: InvalidSelection(presetId, capability); break;
            }

            List<ModelFieldSchemaEntry> result = new List<ModelFieldSchemaEntry>();
            foreach (string name in requestedFields)
            {
                ModelFieldSchemaEntry entry;
                if (!fields.TryGetValue(name, out entry)) continue;
                int baseline;
                if (!Int32.TryParse(entry.BaselineText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out baseline))
                    throw new InvalidDataException("人物字段基准值不是有效整数：" + entry.StableAddress);
                if (IsMilitaryMaximumPreset(presetId))
                {
                    int candidateTarget = MilitaryMaximumTarget(presetId, entry.Field);
                    bool applicable = presetId == "military-max-defense"
                        ? baseline >= 0 && baseline < candidateTarget
                        : presetId == "military-max-speed"
                            ? baseline > 0 && baseline < candidateTarget
                            : presetId == "military-max-missile-rate-50"
                                ? baseline > candidateTarget
                                : baseline > 0 && baseline < candidateTarget;
                    if (applicable) result.Add(entry);
                }
                else if (baseline > 0 && ((presetId != "figure-high-speed" && presetId != "figure-service-speed") ||
                    baseline < 18)) result.Add(entry);
            }
            return result;
        }

        private static void AddFigurePresetTargets(ModelEditBatchService service, string presetId,
            ModelValidationCapability selected, IList<ModelValidationCapability> record,
            IDictionary<string, int> targets)
        {
            List<ModelFieldSchemaEntry> required = GetFigureRequiredFields(service, selected, presetId);
            if (required.Count == 0) throw new InvalidOperationException("该对象没有适用于此预设的正值原版属性。");
            Dictionary<string, ModelValidationCapability> byAddress = record.ToDictionary(
                item => item.StableAddress, StringComparer.OrdinalIgnoreCase);
            if (!required.Any(entry => String.Equals(entry.StableAddress, selected.StableAddress,
                StringComparison.OrdinalIgnoreCase))) InvalidSelection(presetId, selected);
            foreach (ModelFieldSchemaEntry entry in required)
            {
                ModelValidationCapability capability;
                if (!byAddress.TryGetValue(entry.StableAddress, out capability))
                    throw new InvalidOperationException("该对象的预设需要完整字段能力，但能力目录缺少：" + entry.Field + "。");
                int value;
                if (!service.TryGetValidatedPresetTarget(presetId, capability.Id, out value) &&
                    !TryCreateFigureTrialTarget(presetId, capability, entry, out value))
                    throw new InvalidOperationException("该人物字段没有已验证目标或适用的固定试用配置：" + capability.StableAddress);
                if (!capability.IsValueAllowed(value))
                    throw new InvalidOperationException("人物预设目标不在该字段允许的实测值或 Int32 试用输入内：" + capability.StableAddress);
                targets[capability.Id] = value;
            }
        }

        private static bool TryCreateFigureTrialTarget(string presetId, ModelValidationCapability capability,
            ModelFieldSchemaEntry entry, out int value)
        {
            value = 0;
            if (capability == null || entry == null || !capability.TrialAvailable ||
                !entry.IsKnownField || !entry.IsCapabilityEligible ||
                !String.Equals(capability.StableAddress, entry.StableAddress, StringComparison.OrdinalIgnoreCase))
                return false;
            int baseline;
            if (!Int32.TryParse(entry.BaselineText, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out baseline) || baseline != capability.BaselineValue)
                return false;
            string field = capability.Field.ToUpperInvariant();
            if (IsMilitaryMaximumPreset(presetId))
            {
                if (!TryCreateMilitaryMaximumTarget(presetId, field, baseline, out value)) return false;
                return value != baseline && capability.IsValueAllowed(value);
            }
            switch (presetId)
            {
                case "figure-high-health":
                    if (field != "HITPOINTS" || baseline <= 0) return false;
                    value = checked(baseline * 2);
                    break;
                case "figure-high-attack":
                    if ((field != "ATTACK" && field != "MISSILEATTACK") || baseline <= 0) return false;
                    value = checked(baseline * 2);
                    break;
                case "figure-high-defense":
                    if ((field != "ARMOR" && field != "MISSILEARMOR") || baseline <= 0) return false;
                    value = checked(baseline * 2);
                    break;
                case "figure-high-speed":
                case "figure-service-speed":
                    if (field != "SPEED" || baseline <= 0 || baseline >= 18) return false;
                    value = 18;
                    break;
                case "figure-high-missile-rate":
                    if (field != "MISSILERATE" || baseline <= 0) return false;
                    value = checked(baseline * 2);
                    break;
                default:
                    return false;
            }
            return value != baseline && capability.IsValueAllowed(value);
        }

        private static int MilitaryMaximumTarget(string presetId, string field)
        {
            switch (presetId)
            {
                case "military-max-health": return 500;
                case "military-max-attack": return String.Equals(field, "MissileAttack", StringComparison.OrdinalIgnoreCase)
                    ? 60 : 120;
                case "military-max-defense": return 19;
                case "military-max-speed": return 18;
                case "military-max-missile-range-32": return 32;
                case "military-max-missile-rate-50": return 50;
                default: throw new ArgumentException("未知军事最高候选预设。", "presetId");
            }
        }

        private static bool TryCreateMilitaryMaximumTarget(string presetId, string field, int baseline, out int value)
        {
            value = baseline;
            int candidate = MilitaryMaximumTarget(presetId, field);
            if (presetId == "military-max-missile-rate-50")
            {
                if (field != "MISSILERATE" || baseline <= candidate) return false;
                value = candidate;
                return true;
            }
            if (presetId == "military-max-defense")
            {
                if ((field != "ARMOR" && field != "MISSILEARMOR") || baseline < 0) return false;
                value = Math.Max(baseline, candidate);
                return true;
            }
            if (presetId == "military-max-health" && (field != "HITPOINTS" || baseline <= 0)) return false;
            if (presetId == "military-max-attack" &&
                ((field != "ATTACK" && field != "MISSILEATTACK") || baseline <= 0)) return false;
            if (presetId == "military-max-speed" && (field != "SPEED" || baseline <= 0)) return false;
            if (presetId == "military-max-missile-range-32" && (field != "MISSILERANGE" || baseline <= 0)) return false;
            value = Math.Max(baseline, candidate);
            return true;
        }

        private static void AddFigureOriginalTargets(ModelEditBatchService service, string presetId,
            ModelValidationCapability selected, IList<ModelValidationCapability> record,
            IDictionary<string, int> targets)
        {
            List<ModelFieldSchemaEntry> required = GetFigureRequiredFields(service, selected, presetId);
            if (required.Count == 0 || !required.Any(entry => String.Equals(entry.StableAddress,
                selected.StableAddress, StringComparison.OrdinalIgnoreCase))) InvalidSelection(presetId, selected);
            Dictionary<string, ModelValidationCapability> byAddress = record.ToDictionary(
                item => item.StableAddress, StringComparer.OrdinalIgnoreCase);
            foreach (ModelFieldSchemaEntry entry in required)
            {
                ModelValidationCapability capability;
                if (!byAddress.TryGetValue(entry.StableAddress, out capability))
                    throw new InvalidOperationException("该人物预设组无法完整定位原版字段：" + entry.Field + "。");
                targets[capability.Id] = capability.BaselineValue;
            }
        }

        private static void ValidatePresetField(string presetId, ModelValidationCapability capability)
        {
            if (!IsPresetFieldApplicable(presetId, capability)) InvalidSelection(presetId, capability);
        }

        private static bool IsPresetFieldApplicable(string presetId, ModelValidationCapability capability)
        {
            string section = capability.Section;
            string field = capability.Field;
            bool valid = false;
            switch (presetId)
            {
                case "figure-high-health": valid = IsFigureSection(section) && EqualsIgnoreCase(field, "HITPOINTS"); break;
                case "figure-high-attack": valid = IsFigureSection(section) &&
                    (EqualsIgnoreCase(field, "ATTACK") || EqualsIgnoreCase(field, "MISSILEATTACK")); break;
                case "figure-high-defense": valid = IsFigureSection(section) &&
                    (EqualsIgnoreCase(field, "ARMOR") || EqualsIgnoreCase(field, "MISSILEARMOR")); break;
                case "figure-high-speed":
                case "figure-service-speed": valid = IsFigureSection(section) && EqualsIgnoreCase(field, "SPEED"); break;
                case "figure-high-missile-rate": valid = IsFigureSection(section) && EqualsIgnoreCase(field, "MISSILERATE"); break;
                case "military-max-health": valid = EqualsIgnoreCase(section, "ALL FIGURES") && EqualsIgnoreCase(field, "HITPOINTS"); break;
                case "military-max-attack": valid = EqualsIgnoreCase(section, "ALL FIGURES") &&
                    (EqualsIgnoreCase(field, "ATTACK") || EqualsIgnoreCase(field, "MISSILEATTACK")); break;
                case "military-max-defense": valid = EqualsIgnoreCase(section, "ALL FIGURES") &&
                    (EqualsIgnoreCase(field, "ARMOR") || EqualsIgnoreCase(field, "MISSILEARMOR")); break;
                case "military-max-speed": valid = EqualsIgnoreCase(section, "ALL FIGURES") && EqualsIgnoreCase(field, "SPEED"); break;
                case "military-max-missile-range-32": valid = EqualsIgnoreCase(section, "ALL FIGURES") && EqualsIgnoreCase(field, "MISSILERANGE"); break;
                case "military-max-missile-rate-50": valid = EqualsIgnoreCase(section, "ALL FIGURES") && EqualsIgnoreCase(field, "MISSILERATE"); break;
                case "building-fire-off": valid = EqualsIgnoreCase(section, "BUILDINGS") && IsEditableBuildingName(capability.ObjectName) && EqualsIgnoreCase(field, "FRI"); break;
                case "building-collapse-off": valid = EqualsIgnoreCase(section, "BUILDINGS") && IsEditableBuildingName(capability.ObjectName) && EqualsIgnoreCase(field, "DRI"); break;
                case "building-cost-half":
                case "building-cost-quarter":
                case "building-cost-free": valid = EqualsIgnoreCase(section, "BUILDINGS") && IsEditableBuildingName(capability.ObjectName) && EqualsIgnoreCase(field, "CST"); break;
                case "negative-attraction-off":
                case "high-attraction": valid = EqualsIgnoreCase(section, "BUILDINGS") && IsEditableBuildingName(capability.ObjectName) &&
                    (EqualsIgnoreCase(field, "DES") || EqualsIgnoreCase(field, "STP") ||
                     EqualsIgnoreCase(field, "SZE") || EqualsIgnoreCase(field, "RGE")); break;
                case "regular-population-2x":
                case "regular-population-4x": valid = EqualsIgnoreCase(section, "HOUSES") && IsRegularHouse(capability.ObjectName) && EqualsIgnoreCase(field, "EVO_CAPACITY"); break;
                case "elite-population-2x":
                case "elite-population-4x": valid = EqualsIgnoreCase(section, "HOUSES") && IsEliteHouse(capability.ObjectName) && EqualsIgnoreCase(field, "EVO_CAPACITY"); break;
                case "horse-storage-2x":
                case "horse-storage-4x": valid = EqualsIgnoreCase(section, "HOUSES") && IsEligibleHouse(capability.ObjectName) && EqualsIgnoreCase(field, "EVO_MAX_HORSES"); break;
                case "armor-storage-2x":
                case "armor-storage-4x": valid = EqualsIgnoreCase(section, "HOUSES") && IsEligibleHouse(capability.ObjectName) && EqualsIgnoreCase(field, "EVO_MAX_ARMOR"); break;
                case "housing-tax-2x":
                case "housing-tax-4x":
                case "housing-tax-8x": valid = EqualsIgnoreCase(section, "HOUSES") && IsEligibleHouse(capability.ObjectName) && EqualsIgnoreCase(field, "EVO_TAX_RATE"); break;
                case "housing-disease-off": valid = EqualsIgnoreCase(section, "HOUSES") && IsEligibleHouse(capability.ObjectName) && EqualsIgnoreCase(field, "EVO_DISEASE_INC"); break;
                case "housing-crime-off": valid = EqualsIgnoreCase(section, "HOUSES") && IsEligibleHouse(capability.ObjectName) &&
                    (EqualsIgnoreCase(field, "EVO_CRIME_INC") || EqualsIgnoreCase(field, "EVO_CRIME_BASE")); break;
            }
            return valid;
        }

        private static void EnsureTargetsAllowed(ModelEditBatchService service,
            IDictionary<string, int> targets, string presetId)
        {
            Dictionary<string, ModelValidationCapability> capabilities = service.Capabilities
                .ToDictionary(item => item.Id, StringComparer.Ordinal);
            EnsureTargetsAllowed(targets, presetId, capabilities);
        }

        internal static void EnsureTargetsAllowed(IDictionary<string, int> targets, string presetId,
            IDictionary<string, ModelValidationCapability> capabilities)
        {
            if (targets == null) throw new ArgumentNullException("targets");
            if (capabilities == null) throw new ArgumentNullException("capabilities");
            foreach (KeyValuePair<string, int> target in targets)
            {
                ModelValidationCapability capability = capabilities[target.Key];
                if (!capability.IsValueAllowed(target.Value))
                    throw new InvalidOperationException("预设“" + Find(presetId).Name + "”目标值未通过输入约束：" +
                        target.Value.ToString(CultureInfo.InvariantCulture) + " / " + capability.StableAddress);
            }
        }

        private static void AddPresetTargets(ModelEditBatchService service, string presetId, ModelValidationCapability selected,
            IList<ModelValidationCapability> record, IDictionary<string, int> targets)
        {
            if (FigureTargetGroupCatalog.IsCombatPreset(presetId))
            {
                AddFigurePresetTargets(service, presetId, selected, record, targets);
                return;
            }
            string section = selected.Section.ToUpperInvariant();
            string field = selected.Field.ToUpperInvariant();
            switch (presetId)
            {
                case "building-fire-off":
                    AddSingleFieldTarget(selected, section == "BUILDINGS" && IsEditableBuildingName(selected.ObjectName) && field == "FRI", 0, targets, presetId);
                    return;
                case "building-collapse-off":
                    AddSingleFieldTarget(selected, section == "BUILDINGS" && IsEditableBuildingName(selected.ObjectName) && field == "DRI", 0, targets, presetId);
                    return;
                case "building-cost-half":
                case "building-cost-quarter":
                case "building-cost-free":
                    if (section != "BUILDINGS" || !IsEditableBuildingName(selected.ObjectName) || field != "CST") InvalidSelection(presetId, selected);
                    int cost = selected.BaselineValue;
                    int costTarget;
                    if (presetId == "building-cost-free") costTarget = 0;
                    else costTarget = DiscountCost(cost, presetId == "building-cost-half" ? 2 : 4);
                    targets[selected.Id] = costTarget;
                    return;
                case "regular-population-2x":
                case "regular-population-4x":
                    AddSingleFieldTarget(selected, section == "HOUSES" && IsRegularHouse(selected.ObjectName) && field == "EVO_CAPACITY",
                        MultiplyBaseline(selected.BaselineValue, presetId == "regular-population-2x" ? 2 : 4), targets, presetId);
                    return;
                case "elite-population-2x":
                case "elite-population-4x":
                    AddSingleFieldTarget(selected, section == "HOUSES" && IsEliteHouse(selected.ObjectName) && field == "EVO_CAPACITY",
                        MultiplyBaseline(selected.BaselineValue, presetId == "elite-population-2x" ? 2 : 4), targets, presetId);
                    return;
                case "horse-storage-2x":
                case "horse-storage-4x":
                    AddSingleFieldTarget(selected, section == "HOUSES" && IsEligibleHouse(selected.ObjectName) && field == "EVO_MAX_HORSES",
                        MultiplyBaseline(selected.BaselineValue, presetId == "horse-storage-2x" ? 2 : 4), targets, presetId);
                    return;
                case "armor-storage-2x":
                case "armor-storage-4x":
                    AddSingleFieldTarget(selected, section == "HOUSES" && IsEligibleHouse(selected.ObjectName) && field == "EVO_MAX_ARMOR",
                        MultiplyBaseline(selected.BaselineValue, presetId == "armor-storage-2x" ? 2 : 4), targets, presetId);
                    return;
                case "housing-tax-2x":
                case "housing-tax-4x":
                case "housing-tax-8x":
                    int multiplier = presetId == "housing-tax-2x" ? 2 : presetId == "housing-tax-4x" ? 4 : 8;
                    AddSingleFieldTarget(selected, section == "HOUSES" && IsEligibleHouse(selected.ObjectName) && field == "EVO_TAX_RATE",
                        MultiplyBaseline(selected.BaselineValue, multiplier), targets, presetId);
                    return;
                case "housing-disease-off":
                    AddSingleFieldTarget(selected, section == "HOUSES" && IsEligibleHouse(selected.ObjectName) && field == "EVO_DISEASE_INC",
                        selected.BaselineValue > 0 ? 0 : selected.BaselineValue, targets, presetId);
                    return;
                case "negative-attraction-off":
                case "high-attraction":
                    AddAttractionTargets(selected, record, presetId, targets);
                    return;
                case "housing-crime-off":
                    AddCrimeTargets(selected, record, targets, presetId);
                    return;
                default:
                    throw new KeyNotFoundException("未实现 Model 预设计算：" + presetId);
            }
        }

        private static void AddAttractionTargets(ModelValidationCapability selected,
            IList<ModelValidationCapability> record, string presetId, IDictionary<string, int> targets)
        {
            if (!IsEditableBuildingName(selected.ObjectName)) InvalidSelection(presetId, selected);
            string field = selected.Field.ToUpperInvariant();
            if (selected.Section.ToUpperInvariant() != "BUILDINGS" ||
                (field != "DES" && field != "STP" && field != "SZE" && field != "RGE")) InvalidSelection(presetId, selected);
            ModelValidationCapability desirability = RequireField(record, "BUILDINGS", "DES", selected, presetId);
            if (presetId == "negative-attraction-off" && desirability.BaselineValue >= 0)
            {
                throw new InvalidOperationException("预设“消除负吸引力”只适用于原版 DES 小于 0 的建筑：" +
                    selected.Difficulty + " / " + selected.ObjectName + "。整个所选集合均未修改。" );
            }
            int[] values = presetId == "high-attraction" ? new int[] { 30, 2, -2, 6 } : new int[] { 0, 0, 0, 0 };
            string[] fields = { "DES", "STP", "SZE", "RGE" };
            for (int i = 0; i < fields.Length; i++)
            {
                ModelValidationCapability capability = RequireField(record, "BUILDINGS", fields[i], selected, presetId);
                targets[capability.Id] = values[i];
            }
        }

        private static void AddCrimeTargets(ModelValidationCapability selected,
            IList<ModelValidationCapability> record, IDictionary<string, int> targets, string presetId)
        {
            if (selected.Section.ToUpperInvariant() != "HOUSES" || !IsEligibleHouse(selected.ObjectName) ||
                (selected.Field.ToUpperInvariant() != "EVO_CRIME_INC" && selected.Field.ToUpperInvariant() != "EVO_CRIME_BASE"))
                InvalidSelection(presetId, selected);
            foreach (string name in new string[] { "EVO_CRIME_INC", "EVO_CRIME_BASE" })
            {
                ModelValidationCapability capability = RequireField(record, "HOUSES", name, selected, presetId);
                targets[capability.Id] = capability.BaselineValue > 0 ? 0 : capability.BaselineValue;
            }
        }

        private static ModelValidationCapability RequireField(IList<ModelValidationCapability> record,
            string section, string field, ModelValidationCapability selected, string presetId)
        {
            List<ModelValidationCapability> matches = record.Where(item =>
                String.Equals(item.Section, section, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(item.Field, field, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count != 1)
                throw new InvalidOperationException("预设“" + Find(presetId).Name + "”缺少唯一字段能力：" +
                    selected.Difficulty + " / " + selected.ObjectName + " / " + field + "。" );
            return matches[0];
        }

        private static void AddSingleFieldTarget(ModelValidationCapability selected, bool applies,
            int target, IDictionary<string, int> targets, string presetId)
        {
            if (!applies) InvalidSelection(presetId, selected);
            targets[selected.Id] = target;
        }

        private static int DiscountCost(int baseline, int divisor)
        {
            if (baseline < 0) throw new InvalidOperationException("负建造费用没有已定义的折扣规则；预设未应用。" );
            if (baseline == 0) return 0;
            long result = ((long)baseline + divisor - 1L) / divisor;
            if (result < 1L) result = 1L;
            if (result > Int32.MaxValue) throw new OverflowException("建造费用折扣结果超出整数范围。" );
            return (int)result;
        }

        private static int MultiplyBaseline(int baseline, int multiplier)
        {
            if (baseline <= 0)
                throw new InvalidOperationException("倍率预设仅适用于正数基准；当前非正基准没有可验证的扩容结果。" );
            long result = (long)baseline * multiplier;
            if (result > Int32.MaxValue) throw new OverflowException("住宅字段倍率结果超出整数范围。" );
            return (int)result;
        }

        private static bool IsRegularHouse(string name) { return RegularHouseLevel(name) >= 1; }

        private static int RegularHouseLevel(string name)
        {
            if (String.IsNullOrEmpty(name)) return 0;
            int colon = name.IndexOf(':');
            if (colon <= 0) return 0;
            int level;
            if (!Int32.TryParse(name.Substring(0, colon).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out level) ||
                level < 1 || level > 7) return 0;
            return level;
        }

        private static bool IsEliteHouse(string name)
        {
            return !String.IsNullOrEmpty(name) && name.StartsWith("Elite ", StringComparison.OrdinalIgnoreCase) &&
                (name.IndexOf(": Residence", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 name.IndexOf(": Mansion", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 name.IndexOf(": Manor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 name.IndexOf(": Estate", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool IsEligibleHouse(string name) { return IsRegularHouse(name) || IsEliteHouse(name); }

        private static bool IsEditableBuildingName(string name)
        {
            if (String.IsNullOrEmpty(name)) return false;
            return name.StartsWith("BUILD_", StringComparison.OrdinalIgnoreCase) &&
                !EqualsIgnoreCase(name, "BUILD_NOTHING") && !EqualsIgnoreCase(name, "BUILD_UNDO") &&
                name.IndexOf("UNUSED", StringComparison.OrdinalIgnoreCase) < 0 &&
                name.IndexOf("SUBMENU", StringComparison.OrdinalIgnoreCase) < 0 &&
                !name.StartsWith("BUILD_MAP_", StringComparison.OrdinalIgnoreCase) &&
                !EqualsIgnoreCase(name, "BUILD_EMPTY_VENDOR") && !EqualsIgnoreCase(name, "BUILD_NO_ACCESS") &&
                !EqualsIgnoreCase(name, "BUILD_LIGHTNING") && !EqualsIgnoreCase(name, "BUILD_THINGAMABOB") &&
                !EqualsIgnoreCase(name, "BUILD_GOAT") && !EqualsIgnoreCase(name, "BUILD_SHEEP") &&
                !EqualsIgnoreCase(name, "BUILD_CATTLE");
        }

        private static bool IsFigureSection(string section)
        {
            return EqualsIgnoreCase(section, "ALL FIGURES") || EqualsIgnoreCase(section, "ALL ENEMIES");
        }

        private static bool EqualsIgnoreCase(string left, string right)
        {
            return String.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        internal static string RecordKey(ModelValidationCapability capability)
        {
            return capability.ModelRelativePath + "|" + capability.Difficulty + "|" + capability.Section + "|" +
                capability.ObjectName + "#" + capability.OccurrenceIndex.ToString(CultureInfo.InvariantCulture);
        }

        internal static Dictionary<string, List<ModelValidationCapability>> BuildRecordIndex(
            IEnumerable<ModelValidationCapability> capabilities)
        {
            Dictionary<string, List<ModelValidationCapability>> result =
                new Dictionary<string, List<ModelValidationCapability>>(StringComparer.OrdinalIgnoreCase);
            foreach (ModelValidationCapability capability in capabilities)
            {
                if (capability == null) continue;
                string key = RecordKey(capability);
                List<ModelValidationCapability> record;
                if (!result.TryGetValue(key, out record))
                {
                    record = new List<ModelValidationCapability>();
                    result.Add(key, record);
                }
                record.Add(capability);
            }
            return result;
        }

        private static void InvalidSelection(string presetId, ModelValidationCapability capability)
        {
            throw new InvalidOperationException("字段“" + capability.StableAddress + "”不适用于预设“" +
                Find(presetId).Name + "”。" );
        }
    }
}
