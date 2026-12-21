using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Chinese presentation and pure intent construction for the registered EXE mechanisms.
    /// Stable patch and variant IDs stay inside the implementation and plan contracts.
    /// </summary>
    internal sealed class ExecutableFeatureUiOption
    {
        internal string VariantId { get; private set; }
        internal string DisplayText { get; private set; }

        internal ExecutableFeatureUiOption(string variantId, string displayText)
        {
            if (String.IsNullOrWhiteSpace(variantId) || String.IsNullOrWhiteSpace(displayText))
                throw new ArgumentException("EXE界面档位定义不能为空。");
            VariantId = variantId;
            DisplayText = displayText;
        }

        public override string ToString()
        {
            return DisplayText;
        }
    }

    internal sealed class ExecutableFeatureUiDefinition
    {
        internal string PatchId { get; private set; }
        internal string DisplayName { get; private set; }
        internal bool HasTierSelector { get { return Options.Count > 0; } }
        internal string EnabledVariantId { get; private set; }
        internal string FixedEffectText { get; private set; }
        internal IList<ExecutableFeatureUiOption> Options { get; private set; }

        internal ExecutableFeatureUiDefinition(string patchId, string displayName,
            string enabledVariantId, string fixedEffectText,
            IEnumerable<ExecutableFeatureUiOption> options)
        {
            if (String.IsNullOrWhiteSpace(patchId) || String.IsNullOrWhiteSpace(displayName) ||
                String.IsNullOrWhiteSpace(enabledVariantId))
                throw new ArgumentException("EXE界面功能定义不完整。");
            PatchId = patchId;
            DisplayName = displayName;
            EnabledVariantId = enabledVariantId;
            FixedEffectText = fixedEffectText ?? String.Empty;
            List<ExecutableFeatureUiOption> optionList = options == null
                ? new List<ExecutableFeatureUiOption>() : new List<ExecutableFeatureUiOption>(options);
            if (optionList.Select(option => option.VariantId).Distinct(StringComparer.Ordinal).Count() != optionList.Count)
                throw new ArgumentException("EXE界面功能包含重复档位。");
            Options = new ReadOnlyCollection<ExecutableFeatureUiOption>(optionList);
        }

        internal ExecutableFeatureUiOption FindOption(string variantId)
        {
            return Options.FirstOrDefault(option => String.Equals(option.VariantId, variantId, StringComparison.Ordinal));
        }
    }

    internal sealed class ExecutableFeatureUiIntent
    {
        internal ExecutableFeatureUiDefinition Definition { get; private set; }
        internal bool Enabled { get; private set; }
        internal string VariantId { get; private set; }
        internal IDictionary<string, bool> ToggleIntents { get; private set; }
        internal IDictionary<string, string> CandidateIntents { get; private set; }
        internal IDictionary<string, string> MemoryPlanTargets { get; private set; }

        internal ExecutableFeatureUiIntent(ExecutableFeatureUiDefinition definition, bool enabled,
            string variantId, IDictionary<string, bool> toggleIntents,
            IDictionary<string, string> candidateIntents, IDictionary<string, string> memoryPlanTargets)
        {
            Definition = definition;
            Enabled = enabled;
            VariantId = variantId;
            ToggleIntents = new ReadOnlyDictionary<string, bool>(
                new Dictionary<string, bool>(toggleIntents, StringComparer.Ordinal));
            CandidateIntents = new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(candidateIntents, StringComparer.Ordinal));
            MemoryPlanTargets = new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(memoryPlanTargets, StringComparer.Ordinal));
        }
    }

    internal static class ExecutableFeatureUiPresentation
    {
        private static readonly IList<ExecutableFeatureUiDefinition> definitions = CreateDefinitions();

        private static IList<ExecutableFeatureUiDefinition> CreateDefinitions()
        {
            List<ExecutableFeatureUiDefinition> items = new List<ExecutableFeatureUiDefinition>
            {
                new ExecutableFeatureUiDefinition("sanctuary-count", "解除圣所上限", "enabled",
                    String.Empty, null),
                new ExecutableFeatureUiDefinition(GameplayRulePatchCatalog.TradePortCountId,
                    "解除贸易港上限", "enabled", String.Empty, null),
                new ExecutableFeatureUiDefinition(GameplayRulePatchCatalog.HeroHallRequirementsId,
                    "无视英雄府邸要求", "enabled", String.Empty, null),
                new ExecutableFeatureUiDefinition("load-pause-after-load", "载入后自动暂停", "enabled",
                    "新冒险或存档载入后自动暂停。", null),
                new ExecutableFeatureUiDefinition("new-storage-default-reject", "仓储设施默认不接受", "enabled",
                    "仅新建货栈和粮仓默认设为不接受；已有设施及自定义订单保持。", null),
                new ExecutableFeatureUiDefinition("advanced-housing-no-build-requirements", "取消高级住宅放置要求", "enabled",
                    "取消高级住宅放置要求；其他放置规则及后续升级需求保持。", null),
                new ExecutableFeatureUiDefinition("sanctuary-free-sacrifice", "圣所祭祀无需牲畜", "enabled",
                    "免费补足圣所祭品库存，祭祀与祝福仍走原流程；关闭不回溯已补库存。", null),
                new ExecutableFeatureUiDefinition("sanctuary-no-prayer-interval", "取消圣所祈祷间隔", "enabled",
                    "手动祈祷不受间隔限制；神灵忙碌、待处理请求和未领取奖励仍须完成。神谕所规则保留；共享计时变化可能间接影响自动帮助节奏。关闭不补回已省去的间隔。", null),
                new ExecutableFeatureUiDefinition(PlaguePreventionPatchCatalog.PlaguePreventionId,
                    "不会爆发瘟疫", "enabled",
                    "阻止新的自然瘟疫和阿波罗引发的瘟疫；已有疫情按原规则结束，不恢复损失人口。卫生数值与提示保留，关闭后恢复原触发规则。", null),
                new ExecutableFeatureUiDefinition(WalkerSpeedPatchCatalog.Id,"行人移速最大","enabled",
                    "指定39类单位移速增强，并包含公共跟随相位修复。市场摊贩与货摊伙计高速时仍可能显示异常，可关闭这两项。开启时保留原加成和自定义速度，不写Model；关闭时同时恢复EXE和五难度195个行人Speed的原版值，包含旧版残留及该范围自定义值。右键可直接关闭并清理已关闭状态的残留。修改前退出游戏，完成后重开。",null),
                new ExecutableFeatureUiDefinition("panhellenic-competition", "泛希腊竞赛修改", "participate",
                    "必定夺冠同时保证参赛；不提前举办竞赛，已取得奖励不撤回。", new[]
                    {
                        new ExecutableFeatureUiOption("participate", "必定参赛"),
                        new ExecutableFeatureUiOption("win", "必定夺冠")
                    }),
                new ExecutableFeatureUiDefinition(ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId,
                    "产量修改", "64",
                    "统一设置13组普通产业产量，并将马匹设为一次6匹、战车一次4辆；档位只决定普通产业数量。按钮按实际聚合状态开关全部15组。",
                    CreateOrdinaryTierOptions(true))
            };

            foreach (ProductionPatchCandidateCatalog.OrdinaryGroup group in
                ProductionPatchCandidateCatalog.OrdinaryGroups)
                items.Add(new ExecutableFeatureUiDefinition(group.Id, DisplayNameFor(group), "64",
                    ScopeDescriptionFor(group), CreateOrdinaryTierOptions(group.Id == ProductionPatchCandidateCatalog.WorkshopId)));

            items.Add(new ExecutableFeatureUiDefinition(ProductionPatchCandidateCatalog.HorseMaximumId,
                "马匹产量", "maximum", "一次产出最大值6匹", null));
            items.Add(new ExecutableFeatureUiDefinition(ProductionPatchCandidateCatalog.ChariotMaximumId,
                "战车产量", "maximum", "一次产出最大值4辆", null));
            items.Add(new ExecutableFeatureUiDefinition(StorehousePatchCandidateCatalog.StorehouseCapacityId,
                "货栈容量", "128", String.Empty, new[]
                {
                    new ExecutableFeatureUiOption("64", "64 单位"),
                    new ExecutableFeatureUiOption("128", "128 单位"),
                    new ExecutableFeatureUiOption("256", "256 单位")
                }));
            items.Add(new ExecutableFeatureUiDefinition(GranaryPatchCandidateCatalog.GranaryCapacityId,
                "粮仓容量", "64", String.Empty, new[]
                {
                    new ExecutableFeatureUiOption("64", "64 单位"),
                    new ExecutableFeatureUiOption("128", "128 单位"),
                    new ExecutableFeatureUiOption("256", "256 单位")
                }));
            items.Add(new ExecutableFeatureUiDefinition(RetiredMarketPatchCatalog.StockId,
                "市场货摊备货量", "repair-v3", "修复采购与实际载量结算。食品目标为合计1100/2200/4400，其他商品400/800/1600，军事4/8/16单位；普通助手最多100点。2倍/4倍低于目标时继续补货。切低档保留库存；切回原版前先完成在途配送及返还，保存退出。", new[] {
                    new ExecutableFeatureUiOption("repair-v3","修复"),
                    new ExecutableFeatureUiOption("2-v3","2倍"),
                    new ExecutableFeatureUiOption("4-v3","4倍")
                }));
            items.Add(new ExecutableFeatureUiDefinition(RoamingDistancePatchCatalog.CityServiceId,
                "城市服务巡游路程", "2", String.Empty, new[]
                {
                    new ExecutableFeatureUiOption("2", "2 倍"),
                    new ExecutableFeatureUiOption("3", "3 倍")
                }));
            items.Add(new ExecutableFeatureUiDefinition(RoamingDistancePatchCatalog.MarketDeliveryId,
                "市场配送巡游路程", "2", String.Empty, new[]
                {
                    new ExecutableFeatureUiOption("2", "2 倍"),
                    new ExecutableFeatureUiOption("3", "3 倍")
                }));
            items.Add(new ExecutableFeatureUiDefinition(AnnualTradePatchCatalog.QuantityId,
                "年度贸易量", "2", "扩大各城市商品的年度贸易配额，保留已用量累计；无限制档持续清除年度已用量。", new[]
                {
                    new ExecutableFeatureUiOption("2", "2 倍"),
                    new ExecutableFeatureUiOption("4", "4 倍"),
                    new ExecutableFeatureUiOption("unlimited", "无限")
                }));
            items.Add(new ExecutableFeatureUiDefinition(TradeStoragePatchCatalog.CapacityId,
                "贸易设施容量", "2", "贸易站与贸易码头共用15格，每格8/16，总容量120/240。关闭后保留超额库存的出库兼容。", new[]
                {
                    new ExecutableFeatureUiOption("2", "2 倍（120 单位）"),
                    new ExecutableFeatureUiOption("4", "4 倍（240 单位）")
                }));
            items.Add(new ExecutableFeatureUiDefinition("storage-logistics-load",
                "仓储物流单次运输量", "2", "提高货栈、粮仓及贸易仓储人员的单次载量；原版4单位，支持8/16/32单位。受来源库存与目的地空间限制，雕像保持完整单位。", new[]
                {
                    new ExecutableFeatureUiOption("2", "2 倍"),
                    new ExecutableFeatureUiOption("4", "4 倍"),
                    new ExecutableFeatureUiOption("8", "8 倍")
                }));
            items.Add(new ExecutableFeatureUiDefinition("trade-logistics-load",
                "贸易物流单次运输量", "2", "同时提高每轮买卖数量和商人、商船单次到访的买卖额度；原年度配额仍单独限制贸易。每单位沿用原价格和年度计数。", new[]
                {
                    new ExecutableFeatureUiOption("2", "2 倍"),
                    new ExecutableFeatureUiOption("4", "4 倍")
                }));
            items.Add(new ExecutableFeatureUiDefinition(ExecutableFeatureGroupRules.AllHousingId,
                "住宅物资自动补充", "enabled", "一键启停全部住宅自动补充；展开后可分别设置食物和其他五项物资。", null));
            items.Add(new ExecutableFeatureUiDefinition(ExecutableFeatureGroupRules.FoodId,
                "住宅食物自动补充", "enabled", "将八种食物住宅自动补充合并为一个开关；只补当前场景开放的食品。", null));
            HashSet<string> foodIds = new HashSet<string>(
                ExecutableFeatureGroupRules.TargetIds(ExecutableFeatureGroupRules.FoodId), StringComparer.Ordinal);
            foreach (HousingSupplyPatchCatalog.Option option in HousingSupplyPatchCatalog.Options
                .Where(option => !foodIds.Contains(option.Id)))
                items.Add(new ExecutableFeatureUiDefinition(option.Id, NormalizeUiTerms(option.DisplayName),
                    "enabled", NormalizeUiTerms(option.Description), null));

            items.Add(new ExecutableFeatureUiDefinition(ExecutableFeatureGroupRules.AllFastId,
                "快速生产", "enabled", "一键启停全部快速生产功能；展开后可分别设置各产业。快产仍要求足够原料，产业原料自动补充需独立开启。", null));
            foreach (IndustrySupplyPatchCatalog.Option option in IndustrySupplyPatchCatalog.Options
                .Where(option => option.Id.StartsWith("production-fast-", StringComparison.Ordinal)))
                items.Add(new ExecutableFeatureUiDefinition(option.Id, option.DisplayName,
                    "enabled", String.IsNullOrWhiteSpace(option.Description)
                        ? "快产仍要求足够原料，产业原料自动补充需独立开启。"
                        : NormalizeUiTerms(option.Description) + "；快产仍要求足够原料，产业原料自动补充需独立开启。", null));

            items.Add(new ExecutableFeatureUiDefinition(ExecutableFeatureGroupRules.AllInputId,
                "生产原料自动补充", "enabled", "一键启停全部产业原料自动补充功能；展开后可分别设置各产业。", null));
            foreach (IndustrySupplyPatchCatalog.Option option in IndustrySupplyPatchCatalog.Options
                .Where(option => option.Id.StartsWith("industry-input-", StringComparison.Ordinal)))
                items.Add(new ExecutableFeatureUiDefinition(option.Id, NormalizeUiTerms(option.DisplayName),
                    "enabled", NormalizeUiTerms(option.Description), null));

            items.Add(new ExecutableFeatureUiDefinition(AutomaticDefensePatchCatalog.Id,
                AutomaticDefensePatchCatalog.Name, "enabled",
                "自动集结时近战主动接敌，远程站位射击；沿用原生追敌范围。需在游戏中开启自动防御，修改后重启游戏，并在下一次自动集结生效。关闭不撤销存档中已下达的军令。", null));
            items.Add(new ExecutableFeatureUiDefinition(EnemyInvasionPatchCatalog.SizeId,
                EnemyInvasionPatchCatalog.SizeName, "64",
                "将单次陆路或海路入侵的正兵力设为所选目标人数，按原兵种数量分配并补齐取整余数；多个入侵事件可同时出现。零兵力和在场军队保持，实际生成受原版单位容量与入口条件限制。“自动完成物资请求”的免入侵效果优先。关闭后未来生成恢复原规则；修改后重启游戏。", new[]
                {
                    new ExecutableFeatureUiOption("64", "64 人"),
                    new ExecutableFeatureUiOption("128", "128 人"),
                    new ExecutableFeatureUiOption("256", "256 人")
                }));
            items.Add(new ExecutableFeatureUiDefinition(EnemyInvasionPatchCatalog.FrequencyId,
                EnemyInvasionPatchCatalog.FrequencyName, "2",
                "缩短已有循环入侵重新排期时到原版下一日期的间隔，按月向上取整且至少1个月；首次和非循环事件按原规则，不会生成地图原本没有的入侵。关闭后未来重新排期恢复，已排定日期不回溯；修改后重启游戏。", new[]
                {
                    new ExecutableFeatureUiOption("2", "间隔为原来的 1/2"),
                    new ExecutableFeatureUiOption("3", "间隔为原来的 1/3")
                }));
            items.Add(new ExecutableFeatureUiDefinition("city-favor-maximum", "其他城邦好感度最大", "enabled",
                "将有效城邦的好感度维持在100；不改变外交关系类别。关闭后按游戏原逻辑自然变化，已存好感度不回写旧值。", null));
            items.Add(new ExecutableFeatureUiDefinition("map-desirability-maximum", "最大吸引力", "enabled",
                "将有效地图格点的最终吸引力设为100；关闭后由后续正常重算恢复，存档已有数据不立即改写。", null));
            items.Add(new ExecutableFeatureUiDefinition("diplomatic-request-autocomplete", "自动完成物资请求", "enabled",
                "在原请求处理入口自动标记符合条件的经济请求完成，同时保留CT的入侵数量归零效果；军队与英雄请求不纳入，不即时补城市库存，关闭不回滚已有事件与存档状态。", null));
            foreach(var option in WalkerSpeedPatchCatalog.Options)
                items.Add(new ExecutableFeatureUiDefinition(option.Id,option.DisplayName,"enabled",
                    "增强该类型的基础移速；开启不写Model，关闭同时恢复该类型五难度Speed原版值，包含自定义值。原名称："+option.NativeName+"。同类型全部实例生效；右键可直接关闭并清理残留。修改前退出游戏，完成后重开。",null));
            return new ReadOnlyCollection<ExecutableFeatureUiDefinition>(items);
        }

        private static IList<ExecutableFeatureUiOption> CreateOrdinaryTierOptions(bool includesSculpture)
        {
            return new List<ExecutableFeatureUiOption>
            {
                new ExecutableFeatureUiOption("16", includesSculpture ? "16 单位（4 雕像）" : "16 单位"),
                new ExecutableFeatureUiOption("32", includesSculpture ? "32 单位（8 雕像）" : "32 单位"),
                new ExecutableFeatureUiOption("64", includesSculpture ? "64 单位（16 雕像）" : "64 单位"),
                new ExecutableFeatureUiOption("128", includesSculpture ? "128 单位（32 雕像）" : "128 单位")
            }.AsReadOnly();
        }

        private static string DisplayNameFor(ProductionPatchCandidateCatalog.OrdinaryGroup group)
        {
            if (group.Id == ProductionPatchCandidateCatalog.FishId) return "鱼产量";
            if (group.Id == ProductionPatchCandidateCatalog.HuntingMeatId) return "猎人小屋产量";
            if (group.Id == ProductionPatchCandidateCatalog.LivestockId) return "羊毛场、奶品场、畜栏产量";
            return NormalizeUiTerms(group.DisplayName);
        }

        private static string ScopeDescriptionFor(ProductionPatchCandidateCatalog.OrdinaryGroup group)
        {
            switch (group.Id)
            {
                case ProductionPatchCandidateCatalog.GrapeId:
                    return "园丁小屋的葡萄产量可单独设档。";
                case ProductionPatchCandidateCatalog.OliveId:
                    return "园丁小屋的橄榄产量可单独设档。";
                case ProductionPatchCandidateCatalog.FishId:
                    return "渔场鱼产量可单独设档。";
                case ProductionPatchCandidateCatalog.SeaUrchinId:
                    return "海胆加工场产量可单独设档。";
                case ProductionPatchCandidateCatalog.HuntingMeatId:
                    return "猎人小屋产量可单独设档。";
                case ProductionPatchCandidateCatalog.MarbleId:
                    return "石料加工场与黑色大理石加工场共用同一设置，不能分别选档。";
                case ProductionPatchCandidateCatalog.BronzeId:
                    return "铸造场青铜产量可单独设档。";
                case ProductionPatchCandidateCatalog.OrichalcumId:
                    return "冶炼坊山铜产量可单独设档。";
                case ProductionPatchCandidateCatalog.TimberId:
                    return "伐木场木材产量可单独设档。";
                case ProductionPatchCandidateCatalog.LivestockId:
                    return "羊毛场、奶品场和畜栏共用同一设置；露天运动场仍采用原有数值。";
                case ProductionPatchCandidateCatalog.OrangeProductionId:
                    return "橙园工舍的橙子产量可单独设档；与农场共用果树状态处理路径。";
                default:
                    return NormalizeUiTerms(group.ScopeDescription);
            }
        }

        private static string NormalizeUiTerms(string text)
        {
            return (text ?? String.Empty).Replace("补给", "自动补充")
                .Replace("橄榄油坊", "油坊");
        }

        internal static IList<ExecutableFeatureUiDefinition> Definitions { get { return definitions; } }

        internal static ExecutableFeatureUiDefinition Find(string patchId)
        {
            return definitions.FirstOrDefault(item => String.Equals(item.PatchId, patchId, StringComparison.Ordinal));
        }

        internal static ExecutableFeatureUiIntent BuildIntent(ExecutableFeatureUiDefinition definition,
            bool enabled, string selectedVariantId)
        {
            if (definition == null) throw new ArgumentNullException("definition");
            string targetVariant;
            Dictionary<string, bool> toggles = new Dictionary<string, bool>(StringComparer.Ordinal);
            Dictionary<string, string> candidates = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, string> memoryTargets = new Dictionary<string, string>(StringComparer.Ordinal);

            if (UsesGroupRules(definition.PatchId))
            {
                if (definition.HasTierSelector && enabled && definition.FindOption(selectedVariantId) == null)
                    throw new ArgumentException("请选择此功能已登记的中文档位。", "selectedVariantId");
                targetVariant = enabled
                    ? definition.HasTierSelector ? selectedVariantId : definition.EnabledVariantId
                    : "original";
                Dictionary<string, string> logicalTargets = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { definition.PatchId, targetVariant }
                };
                foreach (KeyValuePair<string, string> target in
                    ExecutableFeatureGroupRules.ExpandTargets(logicalTargets))
                {
                    candidates.Add(target.Key, target.Value);
                }
            }
            else if (definition.HasTierSelector)
            {
                if (enabled && definition.FindOption(selectedVariantId) == null)
                    throw new ArgumentException("请选择此功能已登记的中文档位。", "selectedVariantId");
                targetVariant = enabled ? selectedVariantId : "original";
                if (definition.PatchId == ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId)
                {
                    foreach (string groupId in ProductionPatchCandidateCatalog.OrdinaryGroupIds)
                        candidates.Add(groupId, targetVariant);
                    candidates.Add(ProductionPatchCandidateCatalog.HorseMaximumId, enabled ? "maximum" : "original");
                    candidates.Add(ProductionPatchCandidateCatalog.ChariotMaximumId, enabled ? "maximum" : "original");
                }
                else candidates.Add(definition.PatchId, targetVariant);
            }
            else
            {
                targetVariant = enabled ? definition.EnabledVariantId : "original";
                toggles.Add(definition.PatchId, enabled);
            }
            foreach (KeyValuePair<string, string> candidate in candidates)
                memoryTargets.Add(candidate.Key, candidate.Value);
            if (candidates.Count == 0) memoryTargets.Add(definition.PatchId, targetVariant);
            return new ExecutableFeatureUiIntent(definition, enabled, targetVariant,
                toggles, candidates, memoryTargets);
        }

        internal static ExecutableFeatureUiIntent BuildToggleIntent(
            ExecutableFeatureUiDefinition definition, ExecutablePatchInspection inspection,
            string selectedVariantId)
        {
            if (definition == null || inspection == null) throw new ArgumentNullException();
            ExecutablePatchState state = StateFor(definition, inspection);
            if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied)
                throw new InvalidOperationException("当前EXE状态不可用于切换界面功能。");

            if (definition.PatchId == RetiredMarketPatchCatalog.StockId &&
                inspection.RequiresByteLayoutUpgrade(definition.PatchId) &&
                !MarketStockGeneration3.IsCurrent(inspection.VariantFor(definition.PatchId)))
                return BuildIntent(definition, false, "original");

            // Logical batch rows fill every child when mixed; the existing ordinary-production row
            // keeps its established close-all behavior for partial production states.
            bool opensMixedGroup = ExecutableFeatureGroupRules.IsGroupId(definition.PatchId) &&
                IsMixed(definition, inspection);
            bool enabled = state == ExecutablePatchState.Original || opensMixedGroup ||
                (definition.PatchId != TradeLogisticsPatchCatalog.TradeLogisticsId &&
                 inspection.RequiresByteLayoutUpgrade(definition.PatchId)) ||
                (definition.PatchId==WalkerSpeedPatchCatalog.Id && inspection.RequiresByteLayoutUpgrade(WalkerSpeedPatchCatalog.ComponentId));
            return BuildIntent(definition, enabled, enabled ? selectedVariantId : null);
        }

        internal static ExecutableFeatureUiIntent BuildTierSelectionIntent(
            ExecutableFeatureUiDefinition definition, ExecutablePatchInspection inspection,
            string selectedVariantId)
        {
            if (definition == null || inspection == null) throw new ArgumentNullException();
            if (!definition.HasTierSelector)
                throw new ArgumentException("此功能没有档位选择器。", "definition");
            if (definition.FindOption(selectedVariantId) == null)
                throw new ArgumentException("请选择此功能已登记的中文档位。", "selectedVariantId");

            ExecutablePatchState state = StateFor(definition, inspection);
            if (state == ExecutablePatchState.Original) return null;
            if (state != ExecutablePatchState.Applied)
                throw new InvalidOperationException("当前EXE状态不可用于切换档位。");

            // VariantFor(All) is populated only when every physical group is active at one tier.
            // An explicit tier choice resolves any active/mixed aggregate to the chosen tier.
            if (!inspection.RequiresByteLayoutUpgrade(definition.PatchId) &&
                String.Equals(selectedVariantId, VariantFor(definition, inspection), StringComparison.Ordinal))
                return null;
            return BuildIntent(definition, true, selectedVariantId);
        }

        internal static ExecutableFeatureUiIntent BuildIntentFromCurrentState(
            ExecutableFeatureUiDefinition definition, ExecutablePatchInspection inspection,
            string pendingVariantId)
        {
            if (inspection == null) throw new ArgumentNullException("inspection");
            ExecutablePatchState state = StateFor(definition, inspection);
            if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied)
                throw new InvalidOperationException("当前EXE状态不可用于生成界面预览。");
            bool enabled = state == ExecutablePatchState.Applied;
            string variant = enabled && definition.HasTierSelector
                ? VariantFor(definition, inspection) ?? pendingVariantId : pendingVariantId;
            return BuildIntent(definition, enabled, variant);
        }

        internal static string DescribeCurrentState(ExecutableFeatureUiDefinition definition,
            ExecutablePatchInspection inspection)
        {
            if (definition == null || inspection == null) throw new ArgumentNullException();
            ExecutablePatchState state = StateFor(definition, inspection);
            if (definition.PatchId == ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId)
            {
                if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied)
                    return "状态不可用；" + DescribeProductionGroups(inspection);
                return "产量修改：" + (IsMixed(definition, inspection) ? "混合状态；" : String.Empty) +
                    DescribeProductionGroups(inspection);
            }
            if (ExecutableFeatureGroupRules.IsGroupId(definition.PatchId))
            {
                if(definition.PatchId==WalkerSpeedPatchCatalog.Id && inspection.RequiresByteLayoutUpgrade(WalkerSpeedPatchCatalog.ComponentId))
                    return "旧移速布局；已开启 "+WalkerSpeedPatchCatalog.Options.Count(x=>inspection.StateFor(x.Id)==ExecutablePatchState.Applied)+"/39 项，修改时保留单位选择，撤除市场附加调度";
                if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied)
                    return "状态不可用；组内子项状态不可确认";
                if (state == ExecutablePatchState.Original) return "已关闭（原版值）";
                if (IsMixed(definition, inspection))
                    return "自定义状态；部分子项已开启";
                return "已开启";
            }
            if (definition.PatchId == AnnualTradePatchCatalog.QuantityId &&
                state == ExecutablePatchState.Applied)
                return "已开启；当前档位：" + DescribeVariant(definition,
                    VariantFor(definition, inspection));
            switch (state)
            {
                case ExecutablePatchState.Original:
                    return "已关闭（原版值）";
                case ExecutablePatchState.Applied:
                    if (definition.PatchId == ConvenienceRulePatchCatalog.LoadPauseAfterLoadId &&
                        inspection.RequiresByteLayoutUpgrade(definition.PatchId))
                        return "旧版暂停：仅覆盖存档载入，请更新修复。";
                    if (definition.PatchId == WalkerSpeedPatchCatalog.Id &&
                        inspection.RequiresByteLayoutUpgrade(definition.PatchId))
                        return "已开启；旧移速布局（点击精简更新；恢复原版可关闭）";
                    if (definition.PatchId == TradeLogisticsPatchCatalog.TradeLogisticsId &&
                        inspection.RequiresByteLayoutUpgrade(definition.PatchId))
                        return "已开启；旧3倍（选择档位后更新，或关闭恢复原版）";
                    if (!definition.HasTierSelector) return "已开启";
                    return "已开启；当前档位：" + DescribeVariant(definition,
                        inspection.VariantFor(definition.PatchId));
                case ExecutablePatchState.PartiallyApplied:
                    return "部分应用；操作不可用";
                case ExecutablePatchState.Conflict:
                    return "检测到冲突；操作不可用";
                default:
                    return inspection.SupportedVersion ? "状态未知；操作不可用" : "版本未知；操作不可用";
            }
        }

        internal static IList<string> CurrentStateMigrationNotes(
            ExecutablePatchInspection inspection, IDictionary<string,string> targets)
        {
            var notes=new List<string>();
            string target;
            if(inspection.RequiresByteLayoutUpgrade(TradeLogisticsPatchCatalog.TradeLogisticsId) &&
                targets.TryGetValue(TradeLogisticsPatchCatalog.TradeLogisticsId,out target) && target != "original")
                notes.Add("贸易物流单次运输量：旧3倍 → "+target+"倍（本次导出更新）");
            if(RetiredMarketPatchCatalog.HasLegacy(inspection) && targets.Keys.Any(RetiredMarketPatchCatalog.IsCandidateId))
                notes.Add(RetiredMarketPatchCatalog.RecoveryNotice);
            if(inspection.RequiresByteLayoutUpgrade(WalkerSpeedPatchCatalog.ComponentId) &&
                targets.TryGetValue(WalkerSpeedPatchCatalog.ComponentId,out target) && target != "original")
                notes.Add("单位移速：保留单位选择，撤除市场附加调度");
            int unnamed=0;
            foreach(string id in inspection.LegacyByteLayoutFeatureIds)
            {
                if(id==TradeLogisticsPatchCatalog.TradeLogisticsId ||
                    RetiredMarketPatchCatalog.IsCandidateId(id) ||
                    id==WalkerSpeedPatchCatalog.ComponentId ||
                    !targets.TryGetValue(id,out target) || target=="original") continue;
                ExecutableFeatureUiDefinition definition=Find(id);
                if(definition==null) { unnamed++;continue; }
                notes.Add(definition.DisplayName+"：本次导出更新旧布局；目标为"+
                    DescribePlanTarget(definition,target));
            }
            if(unnamed>0) notes.Add("其他已启用功能：本次导出更新旧布局（"+unnamed+"项）");
            return notes;
        }

        internal static ExecutablePatchState StateFor(ExecutableFeatureUiDefinition definition,
            ExecutablePatchInspection inspection)
        {
            if (definition == null || inspection == null) throw new ArgumentNullException();
            if (UsesGroupRules(definition.PatchId))
                return ExecutableFeatureGroupRules.StateFor(definition.PatchId, inspection);
            if (definition.PatchId != ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId)
                return inspection.StateFor(definition.PatchId);
            return AggregateProductionState(inspection);
        }

        internal static string DescribeCompactCurrentState(ExecutableFeatureUiDefinition definition,
            ExecutablePatchInspection inspection)
        {
            if (ExecutableFeatureGroupRules.IsGroupId(definition.PatchId))
            {
                ExecutablePatchState groupState = StateFor(definition, inspection);
                if (groupState == ExecutablePatchState.Original) return "已关闭（原版值）";
                if (groupState != ExecutablePatchState.Applied) return "状态不可用";
                if (IsMixed(definition, inspection))
                    return "自定义状态 · 部分开启";
                return "全部已开启";
            }
            if (definition.PatchId == AnnualTradePatchCatalog.QuantityId)
            {
                ExecutablePatchState tradeState = StateFor(definition, inspection);
                if (tradeState == ExecutablePatchState.Original) return "已关闭（原版值）";
                if (tradeState != ExecutablePatchState.Applied) return "状态不可用";
                return "已开启 · " + DescribeVariant(definition, VariantFor(definition, inspection));
            }
            if (definition.PatchId != ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId)
                return DescribeCurrentState(definition, inspection);
            ExecutablePatchState state = StateFor(definition, inspection);
            if (state == ExecutablePatchState.Original) return "已关闭（原版值）";
            if (state != ExecutablePatchState.Applied) return "状态不可用";
            string variant = VariantFor(definition, inspection);
            return variant == null
                ? "混合状态 · 开启 " + ProductionPatchCandidateCatalog.AllProductionIds.Count(id =>
                    inspection.StateFor(id) == ExecutablePatchState.Applied) + "/15"
                : "全部已开启 · " + variant + " 单位；马匹6匹、战车4辆";
        }

        internal static string VariantFor(ExecutableFeatureUiDefinition definition,
            ExecutablePatchInspection inspection)
        {
            if (definition == null || inspection == null) throw new ArgumentNullException();
            if (UsesGroupRules(definition.PatchId))
            {
                if (definition.PatchId == AnnualTradePatchCatalog.QuantityId)
                {
                    if (inspection.StateFor(AnnualTradePatchCatalog.UnlimitedId) == ExecutablePatchState.Applied)
                        return "unlimited";
                    return inspection.VariantFor(AnnualTradePatchCatalog.QuantityId);
                }
                return ExecutableFeatureGroupRules.VariantFor(definition.PatchId, inspection);
            }
            if (definition.PatchId != ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId)
                return inspection.VariantFor(definition.PatchId);
            string sharedVariant = null;
            foreach (string id in ProductionPatchCandidateCatalog.OrdinaryGroupIds)
            {
                if (inspection.StateFor(id) != ExecutablePatchState.Applied) return null;
                string variant = inspection.VariantFor(id);
                if (String.IsNullOrEmpty(variant)) return null;
                if (sharedVariant == null) sharedVariant = variant;
                else if (!String.Equals(sharedVariant, variant, StringComparison.Ordinal)) return null;
            }
            if (new[] { ProductionPatchCandidateCatalog.HorseMaximumId, ProductionPatchCandidateCatalog.ChariotMaximumId }
                .Any(id => inspection.StateFor(id) != ExecutablePatchState.Applied || inspection.VariantFor(id) != "maximum"))
                return null;
            return sharedVariant;
        }

        internal static bool IsMixed(ExecutableFeatureUiDefinition definition,
            ExecutablePatchInspection inspection)
        {
            if (definition == null || inspection == null) throw new ArgumentNullException();
            if (UsesGroupRules(definition.PatchId))
            {
                if (definition.PatchId == AnnualTradePatchCatalog.QuantityId) return false;
                return ExecutableFeatureGroupRules.IsMixed(definition.PatchId, inspection);
            }
            if (definition.PatchId != ProductionPatchCandidateCatalog.AllOrdinaryProductionUiId) return false;
            ExecutablePatchState aggregate = AggregateProductionState(inspection);
            if (aggregate != ExecutablePatchState.Original && aggregate != ExecutablePatchState.Applied) return false;
            return aggregate == ExecutablePatchState.Applied && VariantFor(definition, inspection) == null;
        }

        internal static bool UsesGroupRules(string patchId)
        {
            return ExecutableFeatureGroupRules.IsGroupId(patchId) ||
                String.Equals(patchId, AnnualTradePatchCatalog.QuantityId, StringComparison.Ordinal);
        }

        private static ExecutablePatchState AggregateProductionState(ExecutablePatchInspection inspection)
        {
            bool anyActive = false;
            foreach (string id in ProductionPatchCandidateCatalog.AllProductionIds)
            {
                ExecutablePatchState state = inspection.StateFor(id);
                if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied) return state;
                anyActive = anyActive || state == ExecutablePatchState.Applied;
            }
            return anyActive ? ExecutablePatchState.Applied : ExecutablePatchState.Original;
        }

        private static string DescribeProductionGroups(ExecutablePatchInspection inspection)
        {
            return String.Join("；", ProductionPatchCandidateCatalog.AllProductionIds.Select(id =>
            {
                ExecutableFeatureUiDefinition definition = Find(id);
                return definition.DisplayName + "=" + DescribeCurrentState(definition, inspection);
            }).ToArray());
        }

        internal static string DescribeVariant(ExecutableFeatureUiDefinition definition, string variantId)
        {
            if (String.Equals(variantId, "original", StringComparison.Ordinal)) return "原版值";
            ExecutableFeatureUiOption option = definition.FindOption(variantId);
            if (option != null) return option.DisplayText;
            if (String.Equals(variantId, definition.EnabledVariantId, StringComparison.Ordinal))
                return String.IsNullOrEmpty(definition.FixedEffectText) ? "已登记效果" : definition.FixedEffectText;
            return "档位未知";
        }

        internal static string DescribePlanTarget(ExecutableFeatureUiDefinition definition, string variantId)
        {
            if (String.Equals(variantId, "original", StringComparison.Ordinal))
                return "关闭（保留原版值）";
            return "开启（" + DescribeVariant(definition, variantId) + "）";
        }

        internal static string LocalizeServiceMessage(string message)
        {
            if (String.IsNullOrEmpty(message)) return String.Empty;
            string localized = message;
            foreach (ExecutableFeatureUiDefinition definition in definitions)
            {
                ProductionPatchCandidateCatalog.OrdinaryGroup originalGroup =
                    ProductionPatchCandidateCatalog.OrdinaryGroups.FirstOrDefault(group => group.Id == definition.PatchId);
                if (originalGroup != null)
                    localized = localized.Replace(originalGroup.DisplayName, definition.DisplayName);
                localized = localized.Replace("：" + definition.PatchId,
                    "：" + definition.DisplayName)
                    .Replace(": " + definition.PatchId, ": " + definition.DisplayName);
                localized = localized.Replace(definition.DisplayName + "=original",
                    definition.DisplayName + "=原版值")
                    .Replace(definition.DisplayName + "=enabled", definition.DisplayName + "=开启")
                    .Replace(definition.DisplayName + "=maximum", definition.DisplayName + "=最大效果");
                foreach (ExecutableFeatureUiOption option in definition.Options)
                    localized = localized.Replace(definition.DisplayName + "=" + option.VariantId,
                        definition.DisplayName + "=" + option.DisplayText);
            }
            localized = localized.Replace(ProductionPatchCandidateCatalog.LegacyOrdinaryProductionId,
                "产量修改");
            localized = localized.Replace(ProductionPatchCandidateCatalog.LegacyRemainingOrdinaryProductionId,
                "其余普通产业产量（兼容旧方案）");
            ExecutableFeatureUiDefinition food = Find(ExecutableFeatureGroupRules.FoodId);
            foreach (string foodId in ExecutableFeatureGroupRules.TargetIds(ExecutableFeatureGroupRules.FoodId))
                localized = localized.Replace(foodId, food.DisplayName);
            localized = localized.Replace(AnnualTradePatchCatalog.UnlimitedId, "年度贸易量（无限）");
            return NormalizeUiTerms(localized);
        }
    }
}
