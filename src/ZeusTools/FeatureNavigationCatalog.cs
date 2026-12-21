using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeusTweaker
{
    internal sealed class FeatureNavigationEntry
    {
        internal string StableKey { get; private set; }
        internal string DisplayName { get; private set; }
        internal string Description { get; private set; }
        internal string PageId { get; private set; }
        internal string Group { get; private set; }
        internal string ParentKey { get; private set; }
        internal string Kind { get; private set; }
        internal string ImportantNotice { get; private set; }
        private readonly string searchAliases;

        internal FeatureNavigationEntry(string key, string name, string description, string pageId,
            string group, string parent, string kind, string notice, string aliases = null)
        {
            StableKey = key; DisplayName = name; Description = description; PageId = pageId;
            Group = group; ParentKey = parent; Kind = kind; ImportantNotice = notice;
            searchAliases = aliases ?? String.Empty;
        }

        internal bool Matches(string query)
        {
            return String.IsNullOrWhiteSpace(query) || (DisplayName + " " + Description + " " +
                ImportantNotice + " " + searchAliases).IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public override string ToString() { return DisplayName + "  ·  " + (PageId == "Exe" ? "修改与扩展" : Group); }
    }

    // Presentation-only registry. Stable keys match the reviewed visible inventory;
    // hidden historical recipes and the eight physical food targets stay hidden.
    internal static class FeatureNavigationCatalog
    {
        internal static readonly string[] GameplayGroups = { "生产/销售/存储类", "单位类", "住宅类", "战斗类", "扩展类", "机制类" };
        private static readonly string[] UnitOrder = {
            "model:single:military-max-health@player-combat", "model:single:military-max-attack@player-combat",
            "model:single:military-max-defense@player-combat", "model:single:military-max-speed@player-combat",
            "model:single:military-max-missile-range-32@player-combat", "model:single:military-max-missile-rate-50@player-combat",
            "walker-speed-maximum", "city-service-roam-distance", "market-delivery-roam-distance"
        };
        private static readonly ReadOnlyCollection<FeatureNavigationEntry> entries = Build();
        internal static ReadOnlyCollection<FeatureNavigationEntry> Entries { get { return entries; } }
        internal static IEnumerable<FeatureNavigationEntry> GameplayParents(string group)
        {
            // Keep the requested unit order; other groups retain the registry order.
            return group == "单位类" ? UnitOrder.Select(Find) :
                entries.Where(item => item.PageId == "Exe" && item.ParentKey.Length == 0 && item.Group == group);
        }
        internal static FeatureNavigationEntry Find(string key)
        {
            return entries.FirstOrDefault(item => String.Equals(item.StableKey, key, StringComparison.Ordinal));
        }
        internal static bool IsPending(UnifiedPendingChanges pending, string key)
        { return pending != null && (pending.IsFeaturePending(key) || key == "Animation" && pending.IsFeaturePending("AnimationFreeze")); }
        internal static bool IsEnabled(UnifiedPendingChanges pending, string key)
        { return pending != null && (pending.IsFeatureEnabled(key) || key == "Animation" && pending.IsFeatureEnabled("AnimationFreeze")); }

        internal static bool IsDisabled(UnifiedPendingChanges pending, string key)
        { return pending != null && (pending.IsFeatureDisabled(key) || key == "Animation" && pending.IsFeatureDisabled("AnimationFreeze")); }

        internal static IEnumerable<FeatureNavigationEntry> Search(string query)
        {
            return entries.Where(item => item.Matches(query));
        }
        private static ReadOnlyCollection<FeatureNavigationEntry> Build()
        {
            var rows = new List<FeatureNavigationEntry>
            {
                new FeatureNavigationEntry("sanctuary-count", "解除圣所上限", "解除最多4座圣所的建造上限。", "Exe", "扩展类", "", "Executable", "", "允许建造更多圣所。"),
                new FeatureNavigationEntry("trade-port-count", "解除贸易港上限", "解除最多10座贸易港的建造上限。", "Exe", "扩展类", "", "Executable", "", "允许建造更多贸易港。"),
                new FeatureNavigationEntry("hero-hall-requirements", "无视英雄府邸要求", "可无视招募条件直接邀请英雄。", "Exe", "机制类", "", "Executable", "", "建造英雄府邸时跳过相应要求。"),
                new FeatureNavigationEntry("load-pause-after-load", "载入后自动暂停", "新冒险或存档载入后自动暂停。", "Exe", "扩展类", "", "Executable", "", "指定场景载入后设为暂停，可手动继续；不冻结游戏时间。"),
                new FeatureNavigationEntry("new-storage-default-reject", "仓储设施默认不接受", "新建货栈和粮仓默认不接受货物。", "Exe", "扩展类", "", "Executable", "", "仅新建货栈和粮仓默认设为不接受；已有设施及自定义订单保持。"),
                new FeatureNavigationEntry("advanced-housing-no-build-requirements", "取消高级住宅放置要求", "无视要求直接放置高级住宅。", "Exe", "住宅类", "", "Executable", "", "取消高级住宅放置要求；其他放置规则及后续升级需求保持。"),
                new FeatureNavigationEntry("sanctuary-free-sacrifice", "圣所祭祀无需牲畜", "取消祭祀的牲畜需求。", "Exe", "机制类", "", "Executable", "", "免费补足圣所祭品库存，祭祀与祝福仍走原流程；关闭不回溯已补库存。"),
                new FeatureNavigationEntry("sanctuary-no-prayer-interval", "取消圣所祈祷间隔", "取消圣所祈祷的等待时间。", "Exe", "机制类", "", "Executable", "神灵忙碌、未完成请求和未领赏赐仍需等待，神谕所规则不变。可能影响神灵主动帮助的节奏。", "手动祈祷不受间隔限制；神灵忙碌、待处理请求和未领取奖励仍须完成。 手动祈祷不受间隔限制；神灵忙碌、待处理请求和未领取奖励仍须完成。神谕所规则保留；共享计时变化可能间接影响自动帮助节奏。关闭不补回已省去的间隔。"),
                new FeatureNavigationEntry("city-no-plague", "不会爆发瘟疫", "禁止触发瘟疫，包括阿波罗诅咒。", "Exe", "住宅类", "", "Executable", "", "阻止新的自然瘟疫和阿波罗引发的瘟疫；已有疫情按原规则结束，不恢复损失人口。 阻止新的自然瘟疫和阿波罗引发的瘟疫；已有疫情按原规则结束，不恢复损失人口。卫生数值与提示保留，关闭后恢复原触发规则。"),
                new FeatureNavigationEntry("walker-speed-maximum", "行人移速最大", "提高共39个单位的移动速度。", "Exe", "单位类", "", "Executable", "", "提高指定行人、服务人员及运输单位的移动速度。 指定39类单位移速增强，并包含公共跟随相位修复。市场摊贩与货摊伙计高速时仍可能显示异常，可关闭这两项。开启时保留原加成和自定义速度，不写Model；关闭时同时恢复EXE和五难度195个行人Speed的原版值，包含旧版残留及该范围自定义值。关闭按钮也可清理已关闭状态的旧移速残留。修改前退出游戏，完成后重开。"),
                new FeatureNavigationEntry("panhellenic-competition", "泛希腊竞赛修改", "可无视城市文化水平直接参赛或必定夺冠。", "Exe", "机制类", "", "Executable", "", "必定夺冠同时保证参赛；不提前举办竞赛，已取得奖励不撤回。"),
                new FeatureNavigationEntry("production-ordinary-all", "产量修改", "提高各产业每批生产的数量。", "Exe", "生产/销售/存储类", "", "Executable", "", "统一调整各产业单次产量，也可展开逐项设置。 统一设置13组普通产业产量，并将马匹设为一次6匹、战车一次4辆；档位只决定普通产业数量。可统一设置全部15组，也可展开逐项设置。 全产量修改"),
                new FeatureNavigationEntry("production-horse-maximum", "马匹产量", "一次最多生产 6 匹马。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", "", "一次最多生产 6 匹马。 一次产出最大值6匹"),
                new FeatureNavigationEntry("production-chariot-maximum", "战车产量", "一次最多生产 4 辆战车。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", "", "一次最多生产 4 辆战车。 一次产出最大值4辆"),
                new FeatureNavigationEntry("storage-storehouse-capacity", "货栈容量", "提高货栈的存储上限。", "Exe", "生产/销售/存储类", "", "Executable", "", "调整货栈可保存的货物数量。"),
                new FeatureNavigationEntry("storage-granary-capacity", "粮仓容量", "提高粮仓的存储上限。", "Exe", "生产/销售/存储类", "", "Executable", "", "调整粮仓可保存的食物数量。"),
                new FeatureNavigationEntry("market-stall-stock", "市场货摊备货量", "可修正市场进货问题或调整货摊备货上限。", "Exe", "生产/销售/存储类", "", "Executable", "", "修复市场采购与载量结算，并可提高备货目标。 修复采购与实际载量结算。食品目标为合计1100/2200/4400，其他商品400/800/1600，军事4/8/16单位；普通助手最多100点。2倍/4倍低于目标时继续补货。切低档保留库存；切回原版前先完成在途配送及返还，保存退出。"),
                new FeatureNavigationEntry("city-service-roam-distance", "城市服务巡游路程", "延长城市服务单位的巡游路程。", "Exe", "单位类", "", "Executable", "", "延长城市服务人员的巡游路程。"),
                new FeatureNavigationEntry("market-delivery-roam-distance", "市场配送巡游路程", "延长市场配送的巡游路程。", "Exe", "单位类", "", "Executable", "", "延长市场人员的配送巡游路程。"),
                new FeatureNavigationEntry("annual-trade-quantity", "年度贸易量", "提高每种商品的年度贸易量。", "Exe", "生产/销售/存储类", "", "Executable", "", "扩大各城市商品的年度贸易配额，保留已用量累计；无限制档持续清除年度已用量。"),
                new FeatureNavigationEntry("trade-storage-capacity", "贸易设施容量", "提高贸易设施的存储上限。", "Exe", "生产/销售/存储类", "", "Executable", "", "贸易站与贸易码头共用15格，每格8/16，总容量120/240。 贸易站与贸易码头共用15格，每格8/16，总容量120/240。关闭后保留超额库存的出库兼容。"),
                new FeatureNavigationEntry("storage-logistics-load", "仓储物流单次运输量", "将单次运输量从原版4单位提高到所选档位。", "Exe", "生产/销售/存储类", "", "Executable", "", "提高货栈、粮仓及贸易仓储人员的单次载量；原版4单位，支持8/16/32单位。 提高货栈、粮仓及贸易仓储人员的单次载量；原版4单位，支持8/16/32单位。受来源库存与目的地空间限制，雕像保持完整单位。"),
                new FeatureNavigationEntry("trade-logistics-load", "贸易物流单次运输量", "提高每轮贸易成交量以及商队每次到访的买卖额度。", "Exe", "生产/销售/存储类", "", "Executable", "", "同时提高每轮买卖数量和商人、商船单次到访的买卖额度；原年度配额仍单独限制贸易。 同时提高每轮买卖数量和商人、商船单次到访的买卖额度；原年度配额仍单独限制贸易。每单位沿用原价格和年度计数。"),
                new FeatureNavigationEntry("all-housing-supply", "住宅物资自动补充", "自动补充住宅所需的物资。", "Exe", "住宅类", "", "Executable", "", "一键启停全部住宅自动补充；展开后可分别设置食物和其他五项物资。 全住宅物资自动补充"),
                new FeatureNavigationEntry("housing-supply-food", "住宅食物自动补充", "自动补足住宅食物，仅补当前场景已开放的食品。", "Exe", "住宅类", "all-housing-supply", "Executable", "", "将八种食物住宅自动补充合并为一个开关；只补当前场景开放的食品。"),
                new FeatureNavigationEntry("all-industry-fast", "快速生产", "取消各产业的生产等待时间。", "Exe", "生产/销售/存储类", "", "Executable", "仍需足够原料、工人。果树仍需实际养护。", "一键启停全部快速生产功能；展开后可分别设置各产业。 一键启停全部快速生产功能；展开后可分别设置各产业。快产仍要求足够原料，产业原料自动补充需独立开启。 全产业快速生产"),
                new FeatureNavigationEntry("all-industry-input", "生产原料自动补充", "自动补充各产业生产原料。", "Exe", "生产/销售/存储类", "", "Executable", "", "一键启停全部产业原料自动补充功能；展开后可分别设置各产业。 全产业原料自动补充"),
                new FeatureNavigationEntry("auto-defense-tactics", "自动防御战术修正", "修正自动防御集结后的战术：近战主动接敌，远程原地射击。", "Exe", "战斗类", "", "Executable", "", "自动集结时近战主动接敌，远程站位射击；沿用原生追敌范围。 自动集结时近战主动接敌，远程站位射击；沿用原生追敌范围。需在游戏中开启自动防御，修改后重启游戏，并在下一次自动集结生效。关闭不撤销存档中已下达的军令。"),
                new FeatureNavigationEntry("enemy-invasion-size", "敌军进攻兵力", "增强入侵兵力。", "Exe", "战斗类", "", "Executable", "", "将单次陆路或海路入侵的正兵力设为所选目标人数，按原兵种数量分配并补齐取整余数；多个入侵事件可同时出现。 将单次陆路或海路入侵的正兵力设为所选目标人数，按原兵种数量分配并补齐取整余数；多个入侵事件可同时出现。零兵力和在场军队保持，实际生成受原版单位容量与入口条件限制。“自动完成外交物资请求”的免入侵效果优先。关闭后未来生成恢复原规则；修改后重启游戏。"),
                new FeatureNavigationEntry("enemy-invasion-frequency", "敌军进攻频率", "缩短入侵间隔，最短为1个月。", "Exe", "战斗类", "", "Executable", "", "缩短已有循环入侵重新排期时到原版下一日期的间隔，按月向上取整且至少1个月；首次和非循环事件按原规则，不会生成地图原本没有的入侵。 缩短已有循环入侵重新排期时到原版下一日期的间隔，按月向上取整且至少1个月；首次和非循环事件按原规则，不会生成地图原本没有的入侵。关闭后未来重新排期恢复，已排定日期不回溯；修改后重启游戏。"),
                new FeatureNavigationEntry("city-favor-maximum", "其他城邦好感度最大", "将其他城邦的好感度持续设为100。", "Exe", "机制类", "", "Executable", "", "将有效城邦的好感度维持在100；不改变外交关系类别。 将有效城邦的好感度维持在100；不改变外交关系类别。关闭后按游戏原逻辑自然变化，已存好感度不回写旧值。"),
                new FeatureNavigationEntry("map-desirability-maximum", "最大吸引力", "将地图各处的吸引力设为100。", "Exe", "机制类", "", "Executable", "", "将有效地图格点的最终吸引力设为100；关闭后由后续正常重算恢复，存档已有数据不立即改写。 地图最高吸引力"),
                new FeatureNavigationEntry("diplomatic-request-autocomplete", "自动完成物资请求", "自动完成外交物资请求，并将相关入侵兵力归零。", "Exe", "机制类", "", "Executable", "", "在原请求处理入口自动标记符合条件的经济请求完成，同时保留CT的入侵数量归零效果；军队与英雄请求不纳入，不即时补城市库存，关闭不回滚已有事件与存档状态。 自动完成外交物资请求"),
                new FeatureNavigationEntry("production-farm", "农场产量", "调整农场的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-workshop", "酒坊、油坊、铸像场、防具铺产量修改", "调整酒坊、油坊、铸像场、防具铺的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-grape", "葡萄产量", "调整葡萄的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-olive", "橄榄产量", "调整橄榄的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-fish", "鱼产量", "调整鱼的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-sea-urchin", "海胆产量", "调整海胆的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-hunting-meat", "猎人小屋产量", "调整猎人小屋的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-marble", "大理石与黑色大理石产量", "调整大理石与黑色大理石的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-bronze", "青铜产量", "调整青铜的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-orichalcum", "山铜产量", "调整山铜的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-timber", "木材产量", "调整木材的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-livestock", "羊毛场、奶品场、畜栏产量", "调整羊毛场、奶品场、畜栏的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("production-orange", "橙园工舍产量", "调整橙园工舍的单次产量。", "Exe", "生产/销售/存储类", "production-ordinary-all", "Executable", ""),
                new FeatureNavigationEntry("housing-supply-wool", "住宅羊毛自动补充", "自动补足住宅所需的羊毛。", "Exe", "住宅类", "all-housing-supply", "Executable", ""),
                new FeatureNavigationEntry("housing-supply-olive-oil", "住宅橄榄油自动补充", "自动补足住宅所需的橄榄油。", "Exe", "住宅类", "all-housing-supply", "Executable", ""),
                new FeatureNavigationEntry("housing-supply-wine", "住宅葡萄酒自动补充", "自动补足住宅所需的葡萄酒。", "Exe", "住宅类", "all-housing-supply", "Executable", ""),
                new FeatureNavigationEntry("housing-supply-armor", "住宅铠甲自动补充", "自动补足住宅所需的铠甲。", "Exe", "住宅类", "all-housing-supply", "Executable", ""),
                new FeatureNavigationEntry("housing-supply-mount", "住宅战马／战车自动补充", "自动补足住宅所需的战马／战车。", "Exe", "住宅类", "all-housing-supply", "Executable", ""),
                new FeatureNavigationEntry("production-fast-mint", "铸币场快速生产", "缩短生产时间。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "原料、雇工和产出规则不变；关闭后恢复原版速度。", "缩短生产进度；原料、雇工与产出仍由原版流程处理。 缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
                new FeatureNavigationEntry("production-fast-marble", "石料加工场快速生产", "缩短石料加工时间。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "采集、人员和库存规则不变；关闭后恢复原版速度。", "缩短生产进度；采集、人员和库存变化仍走原版流程。 缩短生产进度；采集、人员和库存变化仍走原版流程。关闭后恢复原版速度。"),
                new FeatureNavigationEntry("production-fast-lumber", "伐木场快速生产", "缩短伐木生产时间。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "人员和木材库存规则不变；关闭后恢复原版速度。", "缩短生产进度；人员和木材库存变化仍走原版流程。 缩短生产进度；人员和木材库存变化仍走原版流程。关闭后恢复原版速度。"),
                new FeatureNavigationEntry("production-fast-winery", "酒坊快速生产", "缩短生产时间。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "原料、雇工和产出规则不变；关闭后恢复原版速度。", "缩短生产进度；原料、雇工与产出仍由原版流程处理。 缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
                new FeatureNavigationEntry("production-fast-oil-press", "油坊快速生产", "缩短生产时间。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "原料、雇工和产出规则不变；关闭后恢复原版速度。", "缩短生产进度；原料、雇工与产出仍由原版流程处理。 缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
                new FeatureNavigationEntry("production-fast-sculptor", "铸像场快速生产", "缩短生产时间。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "原料、雇工和产出规则不变；关闭后恢复原版速度。", "缩短生产进度；原料、雇工与产出仍由原版流程处理。 缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
                new FeatureNavigationEntry("production-fast-armor", "防具铺快速生产", "缩短生产时间。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "原料、雇工和产出规则不变；关闭后恢复原版速度。", "缩短生产进度；原料、雇工与产出仍由原版流程处理。 缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
                new FeatureNavigationEntry("production-fast-chariot", "战车厂快速生产", "缩短战车生产时间。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "人员、产出和住宅战车供应规则不变。", "缩短生产进度；不改变住宅战车供应，人员和产出仍走原版流程。"),
                new FeatureNavigationEntry("production-fast-black-marble", "黑色大理石加工场快速生产", "缩短生产时间。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "原料、雇工和产出规则不变；关闭后恢复原版速度。", "缩短生产进度；原料、雇工与产出仍由原版流程处理。 缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
                new FeatureNavigationEntry("production-fast-farm", "农田快速成熟", "让小麦、洋葱和胡萝卜农田更快成熟；不影响葡萄藤、橄榄树和果树。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", ""),
                new FeatureNavigationEntry("production-fast-stud", "马场快速生产", "免去马场生产的特定日期限制。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "饲料、人员和产出规则不变。", "跳过马场生产的特定日期门槛；饲料、人员和产出仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-winery", "酒坊原料自动补充", "原料不足300时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工和产出规则不变；关闭仅停止补充。", "库存低于 300 时补至 300；更高库存保持原值。 库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，每批扣料、雇工和产出仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-oil-press", "油坊原料自动补充", "原料不足300时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工和产出规则不变；关闭仅停止补充。", "库存低于 300 时补至 300；更高库存保持原值。 库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，每批扣料、雇工和产出仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-sculptor", "铸像场原料自动补充", "原料不足400时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工和产出规则不变；关闭仅停止补充。", "库存低于 400 时补至 400；更高库存保持原值。 库存低于 400 时补至 400；更高库存保持原值。关闭后停止自动补充，每批扣料、雇工和产出仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-armory", "防具铺原料自动补充", "原料不足300时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工和产出规则不变；关闭仅停止补充。", "库存低于 300 时补至 300；更高库存保持原值。 库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，每批扣料、雇工和产出仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-stud", "马场原料自动补充", "原料不足300时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工、停工和产出规则不变；关闭仅停止补充。", "库存低于 300 时补至 300；更高库存保持原值。 库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，马匹生产、人员和停工仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-chariot", "战车厂原料自动补充", "原料不足300时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工、停工和产出规则不变；关闭仅停止补充。", "库存低于 300 时补至 300；更高库存保持原值。 库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，战车生产、人员和停工仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-mint", "铸币场原料自动补充", "原料不足300时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工和产出规则不变；关闭仅停止补充。", "库存低于 300 时补至 300；更高库存保持原值。 库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，原版配方和产出仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-marble", "石料加工场原料自动补充", "原料不足300时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工和产出规则不变；关闭仅停止补充。", "库存低于 300 时补至 300；更高库存保持原值。 库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，原版配方和产出仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-lumber", "伐木场原料自动补充", "原料不足300时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工和产出规则不变；关闭仅停止补充。", "库存低于 300 时补至 300；更高库存保持原值。 库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，原版配方和产出仍走原版流程。"),
                new FeatureNavigationEntry("industry-input-black-marble", "黑色大理石加工场原料自动补充", "原料不足300时自动补足，已有更多库存不变。", "Exe", "生产/销售/存储类", "all-industry-input", "Executable", "用料、雇工和产出规则不变；关闭仅停止补充。", "库存低于 300 时补至 300；更高库存保持原值。 库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，原版配方和产出仍走原版流程。"),
                new FeatureNavigationEntry("production-fast-gardener", "园丁小屋快速生产", "加快葡萄藤和橄榄树的养护、成熟与采收。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "仍需植物、工人和返程运输，季节清理不变；关闭不撤回成熟或采收成果。", "缩短葡萄藤、橄榄树的养护与采收等待，在真实养护完成后提前成熟；仍需实际植物、工人及正常返程运输。 缩短葡萄藤、橄榄树的养护与采收等待，在真实养护完成后提前成熟；仍需实际植物、工人及正常返程运输。原季节清理保留，关闭不回溯已成熟或采收状态。"),
                new FeatureNavigationEntry("production-fast-orange", "橙园工舍快速生产", "加快橙树的养护、成熟与采收。", "Exe", "生产/销售/存储类", "all-industry-fast", "Executable", "仍需植物、工人和返程运输，季节清理不变；关闭不撤回成熟或采收成果。", "缩短橙树的养护与采收等待，在真实养护完成后提前成熟；仍需实际植物、工人及正常返程运输。 缩短橙树的养护与采收等待，在真实养护完成后提前成熟；仍需实际植物、工人及正常返程运输。原季节清理保留，关闭不回溯已成熟或采收状态。"),
                new FeatureNavigationEntry("walker-speed-unit-1", "迁入移民", "提高迁入移民的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-2", "迁出移民", "提高迁出移民的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-3", "无家可归者", "提高无家可归者的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-4", "送货工", "提高送货工的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-5", "园丁", "提高园丁的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-7", "税务官", "提高税务官的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-8", "管理员", "提高管理员的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-9", "货栈管理员", "提高货栈管理员的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-15", "竞赛选手", "提高竞赛选手的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-16", "哲学家", "提高哲学家的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-17", "运动员", "提高运动员的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-18", "演员", "提高演员的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-19", "商队", "提高商队的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-20", "贸易船", "提高贸易船的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-21", "商队", "提高商队的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-25", "渔船", "提高渔船的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-26", "摊贩", "提高摊贩的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-30", "牧羊人", "提高牧羊人的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-31", "山羊牧人", "提高山羊牧人的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-32", "医师", "提高医师的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-33", "工人", "提高工人的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-36", "送货工", "提高送货工的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-37", "市场摊贩", "提高市场摊贩的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-38", "贵族", "提高贵族的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-44", "海胆采集者", "提高海胆采集者的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-47", "货摊伙计", "提高货摊伙计的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-53", "猎人", "提高猎人的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-55", "伐木工", "提高伐木工的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-56", "选手", "提高选手的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-58", "工匠", "提高工匠的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-60", "挑水工", "提高挑水工的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-61", "督察官", "提高督察官的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-62", "矿工", "提高矿工的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-65", "祭司", "提高祭司的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-72", "学者", "提高学者的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-73", "天文学家", "提高天文学家的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-74", "发明家", "提高发明家的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-75", "策展人", "提高策展人的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("walker-speed-unit-77", "牧场工人", "提高牧场工人的移动速度。", "Exe", "单位类", "walker-speed-maximum", "Executable", ""),
                new FeatureNavigationEntry("model:single:building-fire-off", "建筑不会起火", "将建筑的火灾风险设为零。", "Exe", "机制类", "", "ModelPreset", "", "消除有效建筑的火灾风险。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:single:building-collapse-off", "建筑不会倒塌", "将建筑的坍塌风险设为零。", "Exe", "机制类", "", "ModelPreset", "", "消除有效建筑的坍塌风险。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:attraction", "建筑吸引力", "去除建筑的负面吸引力或扩大建筑吸引力。", "Exe", "机制类", "", "ModelPreset", "", "消除建筑负吸引力，或提高建筑对周围的吸引力。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:building-cost", "建筑建造费用", "降低建筑建造费用。", "Exe", "机制类", "", "ModelPreset", "", "降低建筑所需资金；材料需求保持。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:regular-population", "普通住宅人口容量", "提高普通住宅的人口容量。", "Exe", "住宅类", "", "ModelPreset", "", "扩大普通住宅的人口容量。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:elite-population", "高级住宅人口容量", "提高高级住宅的人口容量、铠甲及战马／战车储量。", "Exe", "住宅类", "", "ModelPreset", "", "高级住宅人口容量、战马／战车储量和铠甲储量按同一档位联动。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:housing-tax", "住宅税收倍率", "提高住宅缴纳税金。", "Exe", "住宅类", "", "ModelPreset", "", "提高住宅税收，不改变全城税表。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:single:housing-crime-off", "不会发生动乱", "住宅无动乱风险。", "Exe", "住宅类", "", "ModelPreset", "", "消除住宅的正向犯罪风险。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:single:military-max-health@player-combat", "军事单位生命值最大", "提高己方军事单位的生命值。", "Exe", "单位类", "", "ModelPreset", "", "军事单位生命值最大，仅作用于己方军事对象。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。部分兵种共用数值记录，不能分别修改。采用原版记录中的最高数值作为候选值，游戏稳定上限尚未确认。"),
                new FeatureNavigationEntry("model:single:military-max-attack@player-combat", "军事单位攻击力最大", "提高己方军事单位的攻击力。", "Exe", "单位类", "", "ModelPreset", "", "军事单位攻击力最大，仅作用于己方军事对象。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。部分兵种共用数值记录，不能分别修改。采用原版记录中的最高数值作为候选值，游戏稳定上限尚未确认。"),
                new FeatureNavigationEntry("model:single:military-max-defense@player-combat", "军事单位防御力最大", "提高己方军事单位的防御力。", "Exe", "单位类", "", "ModelPreset", "", "军事单位防御力最大，仅作用于己方军事对象。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:single:military-max-speed@player-combat", "军事单位移速最大", "提高己方军事单位的移动速度。", "Exe", "单位类", "", "ModelPreset", "", "军事单位移速最大，仅作用于己方军事对象。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:single:military-max-missile-range-32@player-combat", "军事单位射程最大", "提高己方远程军事单位的射程。", "Exe", "单位类", "", "ModelPreset", "", "军事单位射程最大，仅作用于己方军事对象。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("model:single:military-max-missile-rate-50@player-combat", "军事单位射速最大", "提高己方远程军事单位的射速。", "Exe", "单位类", "", "ModelPreset", "", "军事单位射速最大，仅作用于己方军事对象。 以各难度原版值计算；与自定义表格共享同一目标，关闭恢复对应字段原版值。"),
                new FeatureNavigationEntry("Chinese", "简体中文汉化", "将游戏界面和文字切换为简体中文。", "Localization", "汉化", "", "Localization", ""),
                new FeatureNavigationEntry("Resolution", "游戏内分辨率", "启用后在游戏显示选项中选择分辨率，或使用 F7 / Shift+F7 切换。支持 800×600 至 3840×2160，各档共用素材。", "Localization", "显示", "", "Localization", ""),
                new FeatureNavigationEntry("DDraw", "无边框\\窗口模式", "支持窗口和无边框显示，便于切换桌面。", "Localization", "显示", "", "Localization", "使用游戏目录cnc-ddraw config.exe切换显示模式。"),
                new FeatureNavigationEntry("Uncapped", "解除帧率上限", "解除游戏帧率限制。", "Localization", "显示", "", "Localization", ""),
                new FeatureNavigationEntry("Animation", "动画修复", "修复动画速度不正常和长期开机后的动画静止问题。", "Localization", "修复", "", "Localization", "", "修复慢动画和长期开机后的动画静止问题。"),
                new FeatureNavigationEntry("CustomAdventure", "自定义冒险读取修复", "修复自定义冒险读取问题，支持文件夹名与冒险名不一致。", "Localization", "修复", "", "Localization", "", "修复部分自定义冒险无法正常读取的问题。"),
                new FeatureNavigationEntry("EntityCapacity", "数据上限翻倍", "实体2000→4000、寻路1000→2000、建筑4000→8000、军队编组100→200。", "Localization", "修复", "", "Localization", "新扩容存档不能直接退回原版，关闭功能不会转换存档。旧3000档可明确升级。", "实体2000→4000、寻路1000→2000、建筑4000→8000、军队编组100→200。 扩容存档无法用原版读取，关闭此功能也不会转换存档。"),
                new FeatureNavigationEntry("KeyboardRemapping", "自定义键位绑定", "在游戏选项中自定义常用快捷键和地图滚动按键。", "Localization", "便捷功能", "", "Localization", "关闭后保留已保存的键位设置。"),
                new FeatureNavigationEntry("CityExport", "城市全景图导出", "在游戏文件菜单中，将当前朝向的完整城市导出为PNG图片。", "Localization", "便捷功能", "", "Localization", "需先载入城市；导出期间请等待完成，关闭功能不删除图片。"),
                new FeatureNavigationEntry("custom:BUILDINGS", "建筑数值", "逐难度编辑对象数值，支持多选批量设置、原版值还原与导出。", "Model", "自定义数值", "", "Custom", ""),
                new FeatureNavigationEntry("custom:HOUSES", "住宅数值", "逐难度编辑对象数值，支持多选批量设置、原版值还原与导出。", "Model", "自定义数值", "", "Custom", ""),
                new FeatureNavigationEntry("custom:ALL FIGURES", "己方单位", "逐难度编辑对象数值，支持多选批量设置、原版值还原与导出。", "Model", "自定义数值", "", "Custom", ""),
                new FeatureNavigationEntry("custom:ALL ENEMIES", "敌方单位", "逐难度编辑对象数值，支持多选批量设置、原版值还原与导出。", "Model", "自定义数值", "", "Custom", "")
            };
            if (rows.Select(item => item.StableKey).Distinct(StringComparer.Ordinal).Count() != rows.Count)
                throw new InvalidOperationException("功能导航包含重复标识。");
            return new ReadOnlyCollection<FeatureNavigationEntry>(rows);
        }
    }
}
