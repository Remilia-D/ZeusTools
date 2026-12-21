using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeusTweaker
{
    internal sealed class ModelQuickToggleUiOption
    {
        internal readonly ModelQuickToggleDefinition Definition;
        internal readonly string Text;

        internal ModelQuickToggleUiOption(ModelQuickToggleDefinition definition, string text)
        {
            Definition = definition;
            Text = text ?? String.Empty;
        }

        public override string ToString() { return Text; }
    }

    internal sealed class ModelQuickToggleUiGroup
    {
        internal readonly string Id;
        internal readonly string Name;
        internal readonly ReadOnlyCollection<ModelQuickToggleUiOption> Options;

        internal ModelQuickToggleUiGroup(string id, string name, IList<ModelQuickToggleUiOption> options)
        {
            Id = id;
            Name = name;
            Options = new ReadOnlyCollection<ModelQuickToggleUiOption>(new List<ModelQuickToggleUiOption>(options));
        }

        internal bool HasTiers { get { return Options.Count > 1; } }
    }

    internal sealed class ModelEditorDifficultyOption
    {
        internal readonly string Id;
        internal readonly string Name;

        internal ModelEditorDifficultyOption(string id, string name)
        {
            Id = id;
            Name = name;
        }

        public override string ToString() { return Name; }
    }

    internal sealed class ModelEditorFileOption
    {
        internal readonly string Purpose;
        internal readonly string RelativePath;
        internal readonly string DisplayText;
        internal readonly int Order;
        internal readonly ReadOnlyCollection<string> RelativePaths;
        internal readonly bool IsAllDifficulty;
        internal readonly string ToolTipText;

        internal ModelEditorFileOption(string purpose, string relativePath, int order)
            : this(purpose, relativePath, order, new[] { relativePath }, false, 1)
        {
        }

        internal ModelEditorFileOption(string purpose, string relativePath, int order,
            IEnumerable<string> relativePaths, bool isAllDifficulty, int difficultyCount)
        {
            Purpose = purpose;
            RelativePath = relativePath;
            Order = order;
            RelativePaths = new ReadOnlyCollection<string>((relativePaths ?? new string[0]).Distinct(
                StringComparer.OrdinalIgnoreCase).ToList());
            IsAllDifficulty = isAllDifficulty;
            string displayPurpose = purpose == "建筑与住宅" ? "建筑" : purpose == "单位与人物" ? "单位" : purpose;
            DisplayText = isAllDifficulty
                ? displayPurpose + (difficultyCount == 5 ? "（全难度）" : "（对应 " + difficultyCount + "/5 难度，不完整）")
                : displayPurpose;
            ToolTipText = String.Join(Environment.NewLine, RelativePaths.ToArray());
        }

        public override string ToString() { return DisplayText; }
    }

    internal sealed class ModelEditorSectionOption
    {
        internal readonly string Id;
        internal readonly string Name;

        internal ModelEditorSectionOption(string id)
        {
            Id = id ?? String.Empty;
            switch (Id.ToUpperInvariant())
            {
                case "BUILDINGS": Name = "建筑数值"; break;
                case "HOUSES": Name = "住宅数值"; break;
                case "ALL FIGURES": Name = "己方单位"; break;
                case "ALL ENEMIES": Name = "敌方单位"; break;
                case "TAX": Name = "税率与民意"; break;
                default: Name = String.IsNullOrWhiteSpace(Id) ? "未命名分类" : "其它分类（" + Id + "）"; break;
            }
        }

        public override string ToString() { return Name; }
    }

    /// <summary>
    /// Keeps the compact Model UI's explicit tier choices and localized control names
    /// together. Tier membership is based on known shared target fields, not the older
    /// broad preset groups such as building-risk or housing-risk.
    /// </summary>
    internal static class ModelEditorUiCatalog
    {
        internal const string AllDifficultyMixedValueText = "各难度不同";
        internal const string AllDifficultyMixedDraftText = "各难度不同（难度间草稿不同）";

        // Short player-facing copy only. Stable addresses, capabilities and input bounds
        // remain in the original schema and are never inferred from these descriptions.
        internal static string GetCompactLabel(ModelDisplayLabel label)
        {
            if (label == null) return "未命名";
            if (!String.IsNullOrWhiteSpace(label.ChineseName)) return label.ChineseName;
            return (String.IsNullOrWhiteSpace(label.OriginalId) ? label.EnglishName : label.OriginalId) + "（待确认）";
        }

        internal static string GetFieldDescription(string field)
        {
            switch ((field ?? String.Empty).ToUpperInvariant())
            {
                case "CST": return "建造这类建筑需要支付的费用。";
                case "EMP": return "这类建筑需要的工人数。";
                case "DES": return "建筑对周边吸引力的影响。";
                case "RGE": return "建筑吸引力影响周边的范围。";
                case "STP": return "吸引力随距离变化的间隔。";
                case "SZE": return "吸引力每个距离间隔的变化量。";
                case "DRI": return "建筑的坍塌风险参数。";
                case "FRI": return "建筑的火灾风险参数。";
                case "RRD": return "降低建筑风险的参数。";
                case "EVO_CAPACITY": return "该等级住宅可容纳的人口数量。";
                case "EVO_DES_HIG": return "住宅升级需要达到的吸引力。";
                case "EVO_DES_LOW": return "住宅降级对应的吸引力门槛。";
                case "EVO_H2O": return "住宅升级对供水服务的要求。";
                case "EVO_FOOD_TYPES": return "住宅升级需要的食物种类数。";
                case "EVO_FLEECE": return "住宅升级对羊毛供应的要求。";
                case "EVO_OLIVE_OIL": return "住宅升级对橄榄油供应的要求。";
                case "EVO_WINE": return "住宅升级对葡萄酒供应的要求。";
                case "EVO_CULTURE": return "住宅升级对文化或科学服务的要求。";
                case "EVO_EDU": return "住宅升级对露天运动场或博物馆服务的要求。";
                case "EVO_ARMS": return "住宅升级对铠甲供应的要求。";
                case "EVO_HORSES": return "住宅升级对战马或战车供应的要求。";
                case "EVO_MAX_ARMOR": return "住宅可储存的铠甲数量。";
                case "EVO_MAX_HORSES": return "住宅可储存的战马或战车数量。";
                case "EVO_PER_SOLDIERS": return "住宅居民中可参军的人口比例。";
                case "EVO_TAX_RATE": return "该等级住宅的税收倍率，与全城税率分别设置。";
                case "EVO_CRIME_BASE": return "该等级住宅的基础犯罪风险。";
                case "EVO_CRIME_INC": return "住宅犯罪风险的增长参数。";
                case "EVO_DISEASE_INC": return "住宅疾病风险的增长参数。";
                case "HITPOINTS": return "单位的生命值。";
                case "ATTACK": return "单位的近战攻击数值。";
                case "ARMOR": return "单位抵挡近战攻击的护甲数值。";
                case "MISSILEATTACK": return "单位的远程攻击数值。";
                case "MISSILEARMOR": return "单位抵挡远程攻击的护甲数值。";
                case "MISSILERANGE": return "单位的远程攻击范围。";
                case "MISSILERATE": return "单位的远程攻击频率参数。";
                case "SPEED": return "单位的移动速度参数。";
                case "DEFENSIVEMORALE": return "单位转入防御时的士气门槛。";
                case "SPECIALCHANCE": return "单位使用特殊战术的概率参数。";
                case "SPECIALRANGE": return "单位使用特殊战术的范围参数。";
                case "TYPE": return "单位的战斗类型编号。";
                case "FREQUENCY": return "单位记录中的频率参数。";
                case "TAX_RATE": return "当前税收档位对应的全城税率。";
                case "SENTIMENT": return "当前税收档位对居民民意的影响。";
                default: return "调整该项数值；可用范围见下方。";
            }
        }

        internal static bool IsCustomFieldVisible(string fieldId)
        {
            return !String.IsNullOrWhiteSpace(fieldId) &&
                !String.Equals(fieldId, "RES", StringComparison.OrdinalIgnoreCase) &&
                !fieldId.StartsWith("UNUSED", StringComparison.OrdinalIgnoreCase) &&
                !fieldId.StartsWith("UNKNOWN", StringComparison.OrdinalIgnoreCase) &&
                !fieldId.StartsWith("UNMAPPED", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsCustomFieldVisible(ModelFieldSchemaEntry entry)
        {
            return entry != null && entry.IsKnownField && IsCustomFieldVisible(entry.Field);
        }

        internal static bool IsUntouchedAllDifficultyMixedValue(string proposedText, string formattedText,
            bool isCurrentCellDirty)
        {
            return !isCurrentCellDirty &&
                String.Equals(proposedText, AllDifficultyMixedValueText, StringComparison.Ordinal) &&
                String.Equals(formattedText, AllDifficultyMixedValueText, StringComparison.Ordinal);
        }

        private sealed class Tier
        {
            internal readonly string Id;
            internal readonly string Name;
            internal readonly string Choice;

            internal Tier(string id, string name, string choice)
            {
                Id = id;
                Name = name;
                Choice = choice;
            }
        }

        private static readonly Dictionary<string, Tier> tiers = CreateTiers();
        private static readonly ReadOnlyCollection<ModelEditorDifficultyOption> difficulties =
            new ReadOnlyCollection<ModelEditorDifficultyOption>(new List<ModelEditorDifficultyOption>
            {
                new ModelEditorDifficultyOption("All", "全难度"),
                new ModelEditorDifficultyOption("VeryEasy", "极易"),
                new ModelEditorDifficultyOption("Easy", "容易"),
                new ModelEditorDifficultyOption("Normal", "普通"),
                new ModelEditorDifficultyOption("Hard", "困难"),
                new ModelEditorDifficultyOption("VeryHard", "极难")
            });

        internal static ReadOnlyCollection<ModelEditorDifficultyOption> Difficulties { get { return difficulties; } }

        internal static ReadOnlyCollection<ModelQuickToggleUiGroup> BuildQuickToggleGroups(
            IEnumerable<ModelQuickToggleDefinition> definitions)
        {
            if (definitions == null) throw new ArgumentNullException("definitions");
            List<ModelQuickToggleUiGroup> result = new List<ModelQuickToggleUiGroup>();
            Dictionary<string, List<ModelQuickToggleUiOption>> optionsByGroup =
                new Dictionary<string, List<ModelQuickToggleUiOption>>(StringComparer.Ordinal);
            Dictionary<string, string> namesByGroup = new Dictionary<string, string>(StringComparer.Ordinal);
            List<string> orderedGroupIds = new List<string>();
            foreach (ModelQuickToggleDefinition definition in definitions)
            {
                Tier tier;
                string groupId;
                string groupName;
                string optionText;
                if (tiers.TryGetValue(definition.PresetId, out tier))
                {
                    groupId = tier.Id;
                    groupName = tier.Name;
                    optionText = tier.Choice;
                }
                else
                {
                    groupId = "single:" + definition.Id;
                    groupName = GetIndependentName(definition);
                    optionText = groupName;
                }

                List<ModelQuickToggleUiOption> options;
                if (!optionsByGroup.TryGetValue(groupId, out options))
                {
                    options = new List<ModelQuickToggleUiOption>();
                    optionsByGroup.Add(groupId, options);
                    namesByGroup.Add(groupId, groupName);
                    orderedGroupIds.Add(groupId);
                }
                options.Add(new ModelQuickToggleUiOption(definition, optionText));
            }
            foreach (string groupId in orderedGroupIds)
                result.Add(new ModelQuickToggleUiGroup(groupId, namesByGroup[groupId], optionsByGroup[groupId]));
            return new ReadOnlyCollection<ModelQuickToggleUiGroup>(result);
        }

        internal static ReadOnlyCollection<ModelEditorFileOption> BuildFileOptions(
            IEnumerable<ModelFieldSchemaEntry> entries, string difficulty)
        {
            if (entries == null) throw new ArgumentNullException("entries");
            List<ModelEditorFileOption> options = new List<ModelEditorFileOption>();
            ModelFieldSchemaEntry[] allEntries = entries.ToArray();
            HashSet<string> hiddenTaxPaths = new HashSet<string>(allEntries.Where(entry =>
                String.Equals(entry.Section, "TAX", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(entry.RowCategory, "shared-tax-rate", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(entry.RowCategory, "tax-sentiment", StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.ModelRelativePath), StringComparer.OrdinalIgnoreCase);
            ModelFieldSchemaEntry[] visibleEntries = allEntries.Where(entry =>
                !hiddenTaxPaths.Contains(entry.ModelRelativePath) &&
                (String.Equals(entry.Difficulty, "Shared", StringComparison.OrdinalIgnoreCase) ||
                 String.Equals(CanonicalDifficulty(difficulty), "All", StringComparison.OrdinalIgnoreCase) ||
                 String.Equals(CanonicalDifficulty(entry.Difficulty), CanonicalDifficulty(difficulty), StringComparison.OrdinalIgnoreCase))).ToArray();
            IEnumerable<IGrouping<string, ModelFieldSchemaEntry>> files = String.Equals(
                CanonicalDifficulty(difficulty), "All", StringComparison.OrdinalIgnoreCase)
                ? visibleEntries.GroupBy(entry => String.Equals(entry.Difficulty, "Shared", StringComparison.OrdinalIgnoreCase)
                    ? entry.ModelRelativePath : GetDifficultyFamilyPath(entry.ModelRelativePath), StringComparer.OrdinalIgnoreCase)
                : visibleEntries.GroupBy(entry => entry.ModelRelativePath, StringComparer.OrdinalIgnoreCase);
            foreach (IGrouping<string, ModelFieldSchemaEntry> file in files)
            {
                string purpose;
                int order;
                if (file.Any(entry => entry.RowCategory == "shared-tax-rate" || entry.RowCategory == "tax-sentiment"))
                {
                    purpose = "共享税表";
                    order = 2;
                }
                else if (file.Any(entry => !String.IsNullOrEmpty(entry.FigureGroupId)))
                {
                    purpose = "单位与人物";
                    order = 1;
                }
                else
                {
                    purpose = "建筑与住宅";
                    order = 0;
                }
                bool allDifficulty = String.Equals(CanonicalDifficulty(difficulty), "All", StringComparison.OrdinalIgnoreCase) && order != 2;
                string[] paths = file.Select(entry => entry.ModelRelativePath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                int difficultyCount = file.Select(entry => CanonicalDifficulty(entry.Difficulty))
                    .Where(value => !String.Equals(value, "Shared", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count();
                options.Add(new ModelEditorFileOption(purpose, file.Key, order, paths, allDifficulty, difficultyCount));
            }
            return new ReadOnlyCollection<ModelEditorFileOption>(options.OrderBy(item => item.Order)
                .ThenBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase).ToList());
        }

        internal static string CanonicalDifficulty(string difficulty)
        {
            if (String.Equals(difficulty, "All", StringComparison.OrdinalIgnoreCase)) return "All";
            if (String.Equals(difficulty, "Impossible", StringComparison.OrdinalIgnoreCase)) return "VeryHard";
            if (String.Equals(difficulty, "Very Easy", StringComparison.OrdinalIgnoreCase)) return "VeryEasy";
            return difficulty ?? String.Empty;
        }

        internal static string GetDifficultyFamilyPath(string relativePath)
        {
            string path = relativePath ?? String.Empty;
            string[] suffixes = { "_VeryEasy.txt", "_Easy.txt", "_Normal.txt", "_Hard.txt", "_Impossible.txt" };
            foreach (string suffix in suffixes)
                if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return path.Substring(0, path.Length - suffix.Length) + "_{difficulty}.txt";
            return path;
        }

        internal static string GetDifficultyName(string difficulty)
        {
            string canonical = CanonicalDifficulty(difficulty);
            ModelEditorDifficultyOption option = difficulties.FirstOrDefault(item =>
                String.Equals(item.Id, canonical, StringComparison.OrdinalIgnoreCase));
            return option == null ? (difficulty ?? String.Empty) : option.Name;
        }

        private static string GetIndependentName(ModelQuickToggleDefinition definition)
        {
            string name = GetChinesePresetName(definition);
            if (String.IsNullOrWhiteSpace(definition.FigureGroupId)) return name;
            if (FigureTargetGroupCatalog.IsMilitaryMaximumPreset(definition.PresetId)) return name;
            if (String.Equals(definition.PresetId, "figure-service-speed", StringComparison.Ordinal)) return name;
            FigureTargetGroupDefinition group = FigureTargetGroupCatalog.Groups.FirstOrDefault(item =>
                String.Equals(item.Id, definition.FigureGroupId, StringComparison.Ordinal));
            string groupName = group == null && String.Equals(definition.FigureGroupId,
                FigureTargetGroupCatalog.PlayerCombatGroupId, StringComparison.Ordinal)
                ? "玩家主力（共用记录）+守卫+玩家战船"
                : group == null ? definition.FigureGroupId : group.Name;
            return name + " · " + groupName;
        }

        private static string GetChinesePresetName(ModelQuickToggleDefinition definition)
        {
            switch (definition.PresetId)
            {
                case "building-fire-off": return "建筑不会起火";
                case "building-collapse-off": return "建筑不会倒塌";
                case "housing-crime-off": return "不会发生动乱";
                case "housing-disease-off": return "住宅无疾病风险";
                case "figure-high-health": return "人物血量基准 2 倍";
                case "figure-high-attack": return "人物攻击字段基准 2 倍";
                case "figure-high-defense": return "人物防御字段基准 2 倍";
                case "figure-high-speed": return "人物移动速度设为 18";
                case "figure-high-missile-rate": return "射速字段数值基准 2 倍";
                case "figure-service-speed": return "还原旧版行人移速Model";
                default: return definition.Name;
            }
        }

        private static Dictionary<string, Tier> CreateTiers()
        {
            Dictionary<string, Tier> result = new Dictionary<string, Tier>(StringComparer.Ordinal);
            AddTier(result, "building-cost-half", "building-cost", "建筑建造费用", "减半");
            AddTier(result, "building-cost-quarter", "building-cost", "建筑建造费用", "四分之一");
            AddTier(result, "building-cost-free", "building-cost", "建筑建造费用", "免费");
            AddTier(result, "regular-population-2x", "regular-population", "普通住宅人口容量", "2 倍");
            AddTier(result, "regular-population-4x", "regular-population", "普通住宅人口容量", "4 倍");
            AddTier(result, "elite-population-2x", "elite-population", "高级住宅人口容量", "2 倍");
            AddTier(result, "elite-population-4x", "elite-population", "高级住宅人口容量", "4 倍");
            AddTier(result, "horse-storage-2x", "horse-storage", "高级住宅战马／战车储量", "2 倍");
            AddTier(result, "horse-storage-4x", "horse-storage", "高级住宅战马／战车储量", "4 倍");
            AddTier(result, "armor-storage-2x", "armor-storage", "高级住宅铠甲储量", "2 倍");
            AddTier(result, "armor-storage-4x", "armor-storage", "高级住宅铠甲储量", "4 倍");
            AddTier(result, "housing-tax-2x", "housing-tax", "住宅税收倍率", "2 倍");
            AddTier(result, "housing-tax-4x", "housing-tax", "住宅税收倍率", "4 倍");
            AddTier(result, "housing-tax-8x", "housing-tax", "住宅税收倍率", "8 倍");
            AddTier(result, "negative-attraction-off", "attraction", "建筑吸引力", "不会降低吸引力");
            AddTier(result, "high-attraction", "attraction", "建筑吸引力", "自带极高吸引力");
            return result;
        }

        private static void AddTier(IDictionary<string, Tier> tiersByPreset, string presetId,
            string id, string name, string choice)
        {
            tiersByPreset.Add(presetId, new Tier(id, name, choice));
        }
    }
}
