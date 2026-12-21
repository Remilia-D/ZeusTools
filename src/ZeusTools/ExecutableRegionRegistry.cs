using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ZeusTweaker
{
    public enum ExecutableRegionOwner
    {
        OriginalCode,
        ChineseLocalization,
        TweakerHook,
        TweakerContainer,
        LegacyCodeCave,
        SharedPeHeader,
        AnimationRepair,
        QolRuntime
    }

    public enum ExecutableRegionType
    {
        Hook,
        Cave,
        Table,
        Data,
        Header,
        Section,
        Fill,
        Restore
    }

    public sealed class ExecutableRegion
    {
        public string Id { get; private set; }
        public string FeatureId { get; private set; }
        public ExecutableRegionOwner Owner { get; private set; }
        public ExecutableRegionType Type { get; private set; }
        public GameVersionFamily Family { get; private set; }
        public uint Rva { get; private set; }
        public uint FileOffset { get; private set; }
        public int Length { get; private set; }
        public byte[] ExpectedOriginalBytes { get; private set; }
        public string Description { get; private set; }
        public bool HasFileRange { get; private set; }

        public ExecutableRegion(string id, string featureId, ExecutableRegionOwner owner,
            ExecutableRegionType type, GameVersionFamily family, uint rva, uint fileOffset,
            int length, byte[] expectedOriginalBytes, string description, bool hasFileRange = true)
        {
            Id = id ?? String.Empty;
            FeatureId = featureId ?? String.Empty;
            Owner = owner;
            Type = type;
            Family = family;
            Rva = rva;
            FileOffset = fileOffset;
            Length = length;
            ExpectedOriginalBytes = expectedOriginalBytes != null ? (byte[])expectedOriginalBytes.Clone() : new byte[0];
            Description = description ?? String.Empty;
            HasFileRange = hasFileRange;
        }

        public bool OverlapsWith(ExecutableRegion other)
        {
            if (other == null) return false;
            bool sameFamily = (Family == GameVersionFamily.Unknown || other.Family == GameVersionFamily.Unknown ||
                               Family == other.Family);
            if (sameFamily)
            {
                bool rvaOverlap = (Rva < checked(other.Rva + (uint)other.Length)) && (other.Rva < checked(Rva + (uint)Length));
                bool fileOverlap = HasFileRange && other.HasFileRange &&
                    (FileOffset < checked(other.FileOffset + (uint)other.Length)) && (other.FileOffset < checked(FileOffset + (uint)Length));
                return rvaOverlap || fileOverlap;
            }
            return false;
        }
    }

    public static class ExecutableRegionRegistry
    {
        private static readonly List<ExecutableRegion> regions = new List<ExecutableRegion>();

        static ExecutableRegionRegistry()
        {
            RegisterLocalizationRegions();
            RegisterLegacyCodeCaveRegions();
            RegisterTweakerRegions();
            RegisterGeneratedRanges();
            RegisterAnimationRegions();
            regions.AddRange(ExecutableCompatibilityLayers.CustomAdventureRegions());
            regions.AddRange(ExecutableCompatibilityLayers.Installer17Regions());
            regions.AddRange(QolCompatibility.Regions());
            ValidateNoLocalizationOverlap();
        }

        public static ReadOnlyCollection<ExecutableRegion> AllRegions
        {
            get { return regions.AsReadOnly(); }
        }

        private static void RegisterLocalizationRegions()
        {
            // 汉化 4 个独立附加节
            regions.Add(new ExecutableRegion("zh-section-krfnt", "localization-font",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Section,
                GameVersionFamily.ChineseCompact, 0x01211000, 0x00269000, 0x21000, null, "汉化字库节 .krfnt"));

            regions.Add(new ExecutableRegion("zh-section-krascii", "localization-ascii",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Section,
                GameVersionFamily.ChineseCompact, 0x0137B000, 0x0028A000, 0x3000, null, "汉化 ASCII 映射节 .krascii"));

            regions.Add(new ExecutableRegion("zh-section-zh017", "localization-zh017",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Section,
                GameVersionFamily.ChineseCompact, 0x01423000, 0x0028D000, 0x296000, null, "汉化主代码及数据节 .zh017"));

            regions.Add(new ExecutableRegion("zh-section-zhtail", "localization-zhtail",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Section,
                GameVersionFamily.ChineseCompact, 0x019F1000, 0x00523000, 0x3000, null, "汉化尾部节 .zhtail"));

            // 汉化工具 1.3 局部显示修复；区域与共享契约逐项核对。
            regions.Add(new ExecutableRegion("zh-ui-hero-cavalry-format", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0xFADA1, 0xFADA1, 4, null, "1.3 hero-cavalry-format"));
            regions.Add(new ExecutableRegion("zh-ui-hero-infantry-format", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0xFAF66, 0xFAF66, 4, null, "1.3 hero-infantry-format"));
            regions.Add(new ExecutableRegion("zh-ui-hero-general-soldier-label", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0xFAE5E, 0xFAE5E, 1, null, "1.3 hero-general-soldier-label"));
            regions.Add(new ExecutableRegion("zh-ui-hero-general-format", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0xFAE74, 0xFAE74, 4, null, "1.3 hero-general-format"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-0", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED820, 0x1ED820, 8, null, "1.3 editor-field-0"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-1", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED83C, 0x1ED83C, 8, null, "1.3 editor-field-1"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-3", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED874, 0x1ED874, 8, null, "1.3 editor-field-3"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-4", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED890, 0x1ED890, 8, null, "1.3 editor-field-4"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-5", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED8AC, 0x1ED8AC, 8, null, "1.3 editor-field-5"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-7", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED8E4, 0x1ED8E4, 8, null, "1.3 editor-field-7"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-8", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED900, 0x1ED900, 8, null, "1.3 editor-field-8"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-9", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED91C, 0x1ED91C, 8, null, "1.3 editor-field-9"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-13", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED98C, 0x1ED98C, 8, null, "1.3 editor-field-13"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-14", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED9A8, 0x1ED9A8, 8, null, "1.3 editor-field-14"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-15", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED9C4, 0x1ED9C4, 8, null, "1.3 editor-field-15"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-16", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1ED9E0, 0x1ED9E0, 8, null, "1.3 editor-field-16"));
            regions.Add(new ExecutableRegion("zh-ui-editor-field-18", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1EDA18, 0x1EDA18, 8, null, "1.3 editor-field-18"));
            regions.Add(new ExecutableRegion("zh-ui-editor-leader-small-font", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1C0ACD, 0x1C0ACD, 29, null, "1.3 editor-leader-small-font"));
            regions.Add(new ExecutableRegion("zh-ui-editor-property-small-font", "localization-ui",
                ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                GameVersionFamily.ChineseCompact, 0x1C0B12, 0x1C0B12, 21, null, "1.3 editor-property-small-font"));

            // 汉化在 .text 节内的全量 304 个散落钩子、文字绘制、宽度计算、显示修复及代码洞/数据表
            for (int i = 0; i < ZhTextDiffOffsets.Length; i++)
            {
                uint offset = ZhTextDiffOffsets[i];
                int len = ZhTextDiffLengths[i];
                string desc = offset >= 0x1D7400
                    ? "汉化 compact 代码洞/重定位表/禁则数据"
                    : "汉化文本/字宽/显示修复钩子 @ 0x" + offset.ToString("X");
                regions.Add(new ExecutableRegion(
                    "zh-text-diff-" + i.ToString("D3"),
                    "localization-text",
                    ExecutableRegionOwner.ChineseLocalization,
                    ExecutableRegionType.Hook,
                    GameVersionFamily.ChineseCompact,
                    offset, offset, len, null, desc
                ));
            }
        }

        private static void RegisterLegacyCodeCaveRegions()
        {
            regions.Add(new ExecutableRegion("legacy-t08-production-caves", "production-fixed-presets",
                ExecutableRegionOwner.LegacyCodeCave, ExecutableRegionType.Cave,
                GameVersionFamily.EngGog, 0x1D73A4, 0x1D73A4, 0xA0, null, "旧 T08 产量代码洞（废弃）"));

            regions.Add(new ExecutableRegion("legacy-t08-chariot-cave", "production-chariot-maximum",
                ExecutableRegionOwner.LegacyCodeCave, ExecutableRegionType.Cave,
                GameVersionFamily.EngGog, 0x1D73F6, 0x1D73F6, 14, null, "旧 T08 战车代码洞（废弃）"));

            regions.Add(new ExecutableRegion("legacy-t09-storehouse-caves", "storage-storehouse-capacity",
                ExecutableRegionOwner.LegacyCodeCave, ExecutableRegionType.Cave,
                GameVersionFamily.EngGog, 0x1D7444, 0x1D7444, 0x220, null, "旧 T09 货栈代码洞（与汉化冲突，废弃）"));

            regions.Add(new ExecutableRegion("legacy-t10-eng-granary-caves", "storage-granary-capacity",
                ExecutableRegionOwner.LegacyCodeCave, ExecutableRegionType.Cave,
                GameVersionFamily.EngGog, 0x1D7664, 0x1D7664, 0x340, null, "旧 T10 ENG 粮仓代码洞（与汉化冲突，废弃）"));

            regions.Add(new ExecutableRegion("legacy-t10-zh-granary-caves", "storage-granary-capacity",
                ExecutableRegionOwner.LegacyCodeCave, ExecutableRegionType.Cave,
                GameVersionFamily.ChineseCompact, 0x1D7510, 0x1D7510, 0x40, null, "旧 T10 汉化粮仓试验洞 1（废弃）"));

            regions.Add(new ExecutableRegion("legacy-t10-zh-granary-caves-tail", "storage-granary-capacity",
                ExecutableRegionOwner.LegacyCodeCave, ExecutableRegionType.Cave,
                GameVersionFamily.ChineseCompact, 0x1D7B60, 0x1D7B60, 0x290, null, "旧 T10 汉化粮仓试验洞 2（废弃）"));
        }

        private static void RegisterTweakerRegions()
        {
            // 独立修改器专用节 .ztw01 (ENG GOG)
            regions.Add(new ExecutableRegion("tweaker-container-eng", "tweaker-container",
                ExecutableRegionOwner.TweakerContainer, ExecutableRegionType.Section,
                GameVersionFamily.EngGog, PeSectionService.EngGogContainerRva,
                PeSectionService.EngGogContainerFileOffset, (int)PeSectionService.ContainerRawSize,
                null, "ENG GOG 独立修改器专用节 .ztw01"));

            // 独立修改器专用节 .ztw01 (Chinese Compact)
            regions.Add(new ExecutableRegion("tweaker-container-zh", "tweaker-container",
                ExecutableRegionOwner.TweakerContainer, ExecutableRegionType.Section,
                GameVersionFamily.ChineseCompact, PeSectionService.ChineseCompactContainerRva,
                PeSectionService.ChineseCompactContainerFileOffset, (int)PeSectionService.ContainerRawSize,
                null, "波塞冬汉化版 compact 独立修改器专用节 .ztw01"));

            // 圣所
            AddHook(GameplayRulePatchCatalog.TradePortCountId, "trade-port-count-branch", 0x994BB, 2,
                Hex("7C 16"), "贸易港10座建造限制分支；保留内部统计列表边界");
            AddHook(GameplayRulePatchCatalog.HeroHallRequirementsId, "hero-hall-condition-clear", 0xFBB0D, 3,
                Hex("88 5E 12"), "英雄府邸条件失败清零；有效对象检查不变");

            // 圣所
            AddHook("sanctuary-count", "sanctuary-hook", 0xE5F60, 9,
                Hex("56 57 33 FF BE D8 5D EF 00"), "圣所上限解除钩子");

            // 马匹
            AddHook("production-horse-maximum", "horse-hook", 0x90D4D, 5,
                Hex("BF 01 00 00 00"), "马匹最大产量钩子");

            // 战车
            AddHook("production-chariot-maximum", "chariot-hook", 0x8EFFA, 7,
                Hex("66 01 86 34 E7 92 00"), "战车最大产量钩子");

            // 普通产量；每个完整控制流分组归属到单独 physical feature。
            AddHook(ProductionPatchCandidateCatalog.FarmId, "prod-farm-workshop-shl", 0xA9A72, 3,
                Hex("C1 E3 03"), "农场/加工复合路径 shl；静态分派还列入35/36果树类型");
            AddHook(ProductionPatchCandidateCatalog.WorkshopId, "prod-farm-workshop-and-add", 0x8D459, 12,
                Hex("81 E7 D4 FE FF FF 81 C7 90 01 00 00"), "农场/加工共享路径 and/add edi");
            AddHook(ProductionPatchCandidateCatalog.GrapeId, "prod-grape-entry", 0x8DA9A, 6,
                Hex("8B 0D 40 39 F1 00"), "葡萄产量入口；代码洞由该功能独占");
            AddHook(ProductionPatchCandidateCatalog.OliveId, "prod-olive-mov-a", 0x8DB73, 5,
                Hex("BF 64 00 00 00"), "橄榄分支产量写入 A");
            AddHook(ProductionPatchCandidateCatalog.OliveId, "prod-olive-mov-b", 0x8DB7C, 5,
                Hex("BF 90 01 00 00"), "橄榄分支产量写入 B");
            AddHook(ProductionPatchCandidateCatalog.FishId, "prod-fish-entry", 0x90981, 6,
                Hex("8B 0D BC 97 FE 00"), "鱼肉产量入口；代码洞由该功能独占");
            AddHook(ProductionPatchCandidateCatalog.SeaUrchinId, "prod-urchin-entry", 0x906BD, 6,
                Hex("8B 15 B8 97 FE 00"), "海胆产量入口；代码洞由该功能独占");
            AddHook(ProductionPatchCandidateCatalog.HuntingMeatId, "prod-hunting-mov-a", 0x8F21A, 5,
                Hex("BF 64 00 00 00"), "狩猎肉分支产量写入 A");
            AddHook(ProductionPatchCandidateCatalog.HuntingMeatId, "prod-hunting-mov-b", 0x8F223, 5,
                Hex("BF 90 01 00 00"), "狩猎肉分支产量写入 B");
            AddHook(ProductionPatchCandidateCatalog.MarbleId, "prod-marble-entry", 0x8F9E2, 7,
                Hex("66 29 BE 94 E6 92 00"), "大理石与黑色大理石共用产量更新入口；代码洞由该组独占");
            AddHook(ProductionPatchCandidateCatalog.BronzeId, "prod-bronze-mov-a", 0x8F654, 5,
                Hex("BF 64 00 00 00"), "青铜分支产量写入 A");
            AddHook(ProductionPatchCandidateCatalog.BronzeId, "prod-bronze-mov-b", 0x8F65D, 5,
                Hex("BF 90 01 00 00"), "青铜分支产量写入 B");
            AddHook(ProductionPatchCandidateCatalog.OrichalcumId, "prod-orichalcum-mov-a", 0x8F767, 5,
                Hex("BF 64 00 00 00"), "山铜分支产量写入 A");
            AddHook(ProductionPatchCandidateCatalog.OrichalcumId, "prod-orichalcum-mov-b", 0x8F770, 5,
                Hex("BF 90 01 00 00"), "山铜分支产量写入 B");
            AddHook(ProductionPatchCandidateCatalog.TimberId, "prod-timber-entry", 0x8D6E1, 6,
                Hex("8B 0D 40 39 F1 00"), "木材产量入口；代码洞由该功能独占");
            AddHook(ProductionPatchCandidateCatalog.LivestockId, "prod-livestock-guard", 0xF70E1, 7,
                Hex("80 BE 9B E6 92 00 04"), "绵羊牧场/山羊牧场/围栏屠宰场类型守卫；静态HTML还列竞技场类型80");
            AddHook(ProductionPatchCandidateCatalog.OrangeProductionId, "prod-orange-mov-a", 0x8DD1B, 5,
                Hex("BF 64 00 00 00"), "橙园工舍产量写入 A");
            AddHook(ProductionPatchCandidateCatalog.OrangeProductionId, "prod-orange-mov-b", 0x8DD24, 5,
                Hex("BF 90 01 00 00"), "橙园工舍产量写入 B");

            // 货栈容量
            AddHook("storage-storehouse-capacity", "sh-bay-add", 0x89323, 6, Hex("81 C6 90 01 00 00"), "货栈隔间累加");
            AddHook("storage-storehouse-capacity", "sh-bay-mov", 0x89339, 5, Hex("BA 90 01 00 00"), "货栈隔间写入");
            AddHook("storage-storehouse-capacity", "sh-base-896CC", 0x896CC, 5, Hex("B8 08 00 00 00"), "货栈基础格数 1");
            AddHook("storage-storehouse-capacity", "sh-base-94A37", 0x94A37, 5, Hex("B9 08 00 00 00"), "货栈基础格数 2");
            AddHook("storage-storehouse-capacity", "sh-base-112724", 0x112724, 5, Hex("B8 08 00 00 00"), "货栈基础格数 3");
            AddHook("storage-storehouse-capacity", "sh-base-1B1556", 0x1B1556, 5, Hex("B8 08 00 00 00"), "货栈基础格数 4");
            AddHook("storage-storehouse-capacity", "sh-base-1B28C7", 0x1B28C7, 5, Hex("BA 08 00 00 00"), "货栈基础格数 5");
            AddHook("storage-storehouse-capacity", "sh-base-1B29B2", 0x1B29B2, 5, Hex("B8 08 00 00 00"), "货栈基础格数 6");
            AddHook("storage-storehouse-capacity", "sh-base-1B46BB", 0x1B46BB, 5, Hex("BA 08 00 00 00"), "货栈基础格数 7");
            AddHook("storage-storehouse-capacity", "sh-image-stage", 0x89AA9, 5, Hex("E8 A2 00 00 00"), "货栈图像分档跳板");
            AddHook("storage-storehouse-capacity", "sh-image-type", 0x898D5, 7, Hex("66 8B B8 94 E6 92 00"), "货物绘制早期真实类型捕获跳板");
            AddHook("storage-storehouse-capacity", "sh-reserve-step", 0x1B15A1, 6, Hex("8B 0D F8 35 F1 00"), "货栈储备步长跳板");
            AddHook("storage-storehouse-capacity", "sh-fullness", 0x8B0AF, 6, Hex("81 FF 80 0C 00 00"), "货栈满仓阈值跳板");
            AddHook("storage-storehouse-capacity", "sh-bay-limit", 0x89836, 5, Hex("66 81 FA 90 01"), "货栈隔间上限跳板");
            AddHook("storage-storehouse-capacity", "sh-space-add", 0x8A733, 6, Hex("81 C7 90 01 00 00"), "货栈剩余空间累加跳板");
            AddHook("storage-storehouse-capacity", "sh-space-base", 0x8A749, 5, Hex("B8 90 01 00 00"), "货栈剩余空间基数跳板");
            AddHook("storage-storehouse-capacity", "sh-withdrawal", 0x89D25, 5, Hex("BA 91 01 00 00"), "货栈出库选择跳板");

            // 粮仓容量
            AddHook("storage-granary-capacity", "gr-direct-576CD", 0x576CD, 5, Hex("B8 80 0C 00 00"), "粮仓直接容量 1");
            AddHook("storage-granary-capacity", "gr-direct-57706", 0x57706, 5, Hex("B8 80 0C 00 00"), "粮仓直接容量 2");
            AddHook("storage-granary-capacity", "gr-direct-5773D", 0x5773D, 6, Hex("81 C2 90 01 00 00"), "粮仓直接分区 1");
            AddHook("storage-granary-capacity", "gr-direct-57744", 0x57744, 6, Hex("81 FA 10 0E 00 00"), "粮仓渲染上限");
            AddHook("storage-granary-capacity", "gr-direct-57757", 0x57757, 5, Hex("66 81 FF 90 01"), "粮仓直接分区 2");
            AddHook("storage-granary-capacity", "gr-direct-57760", 0x57760, 5, Hex("B9 90 01 00 00"), "粮仓直接分区 3");
            AddHook("storage-granary-capacity", "gr-direct-57791", 0x57791, 5, Hex("B9 90 01 00 00"), "粮仓直接分区 4");
            AddHook("storage-granary-capacity", "gr-direct-9430A", 0x9430A, 9, Hex("66 C7 86 AE E6 92 00 80 0C"), "粮仓初始化容量");
            AddHook("storage-granary-capacity", "gr-direct-E9E8B", 0xE9E8B, 5, Hex("B8 80 0C 00 00"), "粮仓贸易上限");
            AddHook("storage-granary-capacity", "gr-direct-EA0A7", 0xEA0A7, 5, Hex("BD 80 0C 00 00"), "粮仓采购上限");

            AddHook("storage-granary-capacity", "gr-guard-94B17", 0x94B17, 5, Hex("B9 80 0C 00 00"), "粮仓限额守卫 1");
            AddHook("storage-granary-capacity", "gr-guard-94B50", 0x94B50, 5, Hex("B9 80 0C 00 00"), "粮仓限额守卫 2");
            AddHook("storage-granary-capacity", "gr-guard-110238", 0x110238, 5, Hex("B8 80 0C 00 00"), "粮仓装载守卫");
            AddHook("storage-granary-capacity", "gr-guard-112703", 0x112703, 5, Hex("B8 80 0C 00 00"), "粮仓容量助手守卫");
            AddHook("storage-granary-capacity", "gr-guard-112348", 0x112348, 5, Hex("B9 80 0C 00 00"), "粮仓空位守卫 1");
            AddHook("storage-granary-capacity", "gr-guard-112385", 0x112385, 5, Hex("B8 80 0C 00 00"), "粮仓空位守卫 2");
            AddHook("storage-granary-capacity", "gr-guard-896B2", 0x896B2, 5, Hex("B8 80 0C 00 00"), "粮仓仓储候选守卫");
            AddHook("storage-granary-capacity", "gr-guard-1B153C", 0x1B153C, 5, Hex("BD 80 0C 00 00"), "粮仓滑条上限守卫");
            AddHook("storage-granary-capacity", "gr-guard-1B28AF", 0x1B28AF, 5, Hex("BA 80 0C 00 00"), "粮仓界面平衡守卫 1");
            AddHook("storage-granary-capacity", "gr-guard-1B2998", 0x1B2998, 5, Hex("B8 80 0C 00 00"), "粮仓界面平衡守卫 2");
            AddHook("storage-granary-capacity", "gr-guard-1B46A3", 0x1B46A3, 5, Hex("BA 80 0C 00 00"), "粮仓界面平衡守卫 3");
            AddHook("storage-granary-capacity", "gr-post-fullness", 0x8B0B5, 5, Hex("B8 01 00 00 00"), "粮仓后满仓守卫跳板");
            AddHook("storage-granary-capacity", "gr-post-slider", 0x1B15A7, 6, Hex("83 C4 18 83 F9 01"), "粮仓后滑条守卫跳板");
        }

        private static void AddHook(string featureId, string id, uint rva, int length, byte[] origBytes, string desc)
        {
            regions.Add(new ExecutableRegion(id, featureId, ExecutableRegionOwner.TweakerHook,
                ExecutableRegionType.Hook, GameVersionFamily.Unknown, rva, rva, length, origBytes, desc));
        }

        private static void RegisterGeneratedRanges()
        {
            foreach (GameVersionFamily family in new[] { GameVersionFamily.EngGog, GameVersionFamily.ChineseCompact })
            {
                ExecutablePatchCatalog catalog = family == GameVersionFamily.EngGog ?
                    ExecutablePatchCatalog.ForEngGog() : ExecutablePatchCatalog.ForChineseCompact();
                uint raw = family == GameVersionFamily.EngGog ? PeSectionService.EngGogContainerFileOffset : PeSectionService.ChineseCompactContainerFileOffset;
                uint rva = family == GameVersionFamily.EngGog ? PeSectionService.EngGogContainerRva : PeSectionService.ChineseCompactContainerRva;
                int originalSections = family == GameVersionFamily.EngGog ? 4 : 8;
                regions.Add(new ExecutableRegion(family + "-section-count", "tweaker-container",
                    ExecutableRegionOwner.SharedPeHeader, ExecutableRegionType.Header, family,
                    0x126, 0x126, 2, BitConverter.GetBytes((ushort)originalSections), "新增/移除容器节的节数修改及恢复"));
                regions.Add(new ExecutableRegion(family + "-image-size", "tweaker-container",
                    ExecutableRegionOwner.SharedPeHeader, ExecutableRegionType.Header, family,
                    0x170, 0x170, 4, BitConverter.GetBytes(rva), "新增/移除容器节的 ImageSize 修改及恢复"));
                uint tableOffset = checked(0x218U + (uint)originalSections * 40U);
                regions.Add(new ExecutableRegion(family + "-section-entry", "tweaker-container",
                    ExecutableRegionOwner.SharedPeHeader, ExecutableRegionType.Header, family,
                    tableOffset, tableOffset, 40, new byte[40], "独立节表项新增及恢复；基准空白严格由身份核验"));
                regions.Add(new ExecutableRegion(family + "-frame-state-entry", "internal-walker-speed",
                    ExecutableRegionOwner.SharedPeHeader, ExecutableRegionType.Header, family,
                    tableOffset + 40, tableOffset + 40, 40, new byte[40], "历史帧状态节表项；精简迁移时移除"));
                regions.Add(new ExecutableRegion(family + "-bss-size", "internal-walker-speed",
                    ExecutableRegionOwner.SharedPeHeader, ExecutableRegionType.Header, family,
                    0x144, 0x144, 4, null, "SizeOfUninitializedData；历史状态节撤除时减少0x1000，基准由身份核验"));
                regions.Add(new ExecutableRegion(family + "-frame-state", "internal-walker-speed",
                    ExecutableRegionOwner.TweakerContainer, ExecutableRegionType.Data, family,
                    rva + PeSectionService.ContainerVirtualSize, 0, (int)ManagedFrameState.Size, null,
                    "历史.ztws01 RW零初始化状态；新配方不分配，精简迁移时严格核验并撤除", false));
                foreach (ExecutablePatchDefinition definition in catalog.Definitions)
                {
                    foreach (ExecutablePatchRange range in definition.Ranges)
                    {
                        uint offset = checked((uint)range.FileOffset);
                        bool inContainer = offset >= raw;
                        uint address = inContainer ? checked(rva + offset - raw) : offset;
                        string id = family + "-" + definition.Id + "-" + offset.ToString("X");
                        regions.Add(new ExecutableRegion(id, definition.Id,
                            inContainer ? ExecutableRegionOwner.TweakerContainer : ExecutableRegionOwner.TweakerHook,
                            inContainer ? ExecutableRegionType.Cave : ExecutableRegionType.Hook,
                            family, address, offset, range.Length, range.OriginalBytes, "由实际候选目录登记；含代码及固定长度填充"));
                        regions.Add(new ExecutableRegion(id + "-restore", definition.Id,
                            inContainer ? ExecutableRegionOwner.TweakerContainer : ExecutableRegionOwner.TweakerHook,
                            ExecutableRegionType.Restore, family, address, offset, range.Length,
                            range.OriginalBytes, "关闭功能恢复范围，由候选目录共享生成"));
                    }
                }
                bool[] allocated = new bool[(int)PeSectionService.ContainerRawSize];
                foreach (var range in catalog.Definitions.SelectMany(definition => definition.Ranges))
                    if (range.FileOffset >= raw)
                        for (int offset = range.FileOffset - (int)raw;
                            offset < range.FileOffset - (int)raw + range.Length; offset++)
                        {
                            if (offset >= allocated.Length) throw new InvalidOperationException("登记代码超出容器。");
                            allocated[offset] = true;
                        }
                for (int start = 0; start < allocated.Length;)
                {
                    if (allocated[start]) { start++; continue; }
                    int end = start + 1;
                    while (end < allocated.Length && !allocated[end]) end++;
                    regions.Add(new ExecutableRegion(family + "-padding-" + start.ToString("X"), "tweaker-container",
                        ExecutableRegionOwner.TweakerContainer, ExecutableRegionType.Fill, family,
                        checked(rva + (uint)start), checked(raw + (uint)start), end - start, new byte[end - start], "未分配范围严格为零"));
                    start = end;
                }
            }
        }

        private static void RegisterAnimationRegions()
        {
            foreach (GameVersionFamily family in new[] { GameVersionFamily.EngGog, GameVersionFamily.ChineseCompact })
            {
                foreach (AnimationTimingSection.Hook hook in AnimationTimingData.Hooks)
                    regions.Add(new ExecutableRegion(family + "-animation-hook-" + hook.Offset.ToString("X"),
                        "animation-combined", ExecutableRegionOwner.AnimationRepair, ExecutableRegionType.Hook,
                        family, (uint)hook.Offset, (uint)hook.Offset, hook.Before.Length, hook.Before,
                        "汉化工具组合动画钩子；关闭恢复登记原字节"));
                // Raw placement follows the current registered base/.ztw01;
                // these entries describe only VA ownership, including BSS.
                // Reserve the optional frame-state page for the tweaker. The
                // actual animation composer starts padding at SizeOfImage, so
                // that page is part of zero padding only while state is absent.
                uint paddingStart = checked((family == GameVersionFamily.EngGog
                    ? PeSectionService.EngGogContainerRva : PeSectionService.ChineseCompactContainerRva)
                    + PeSectionService.ContainerVirtualSize + ManagedFrameState.Size);
                regions.Add(new ExecutableRegion(family + "-animation-padding", "animation-combined",
                    ExecutableRegionOwner.AnimationRepair, ExecutableRegionType.Fill, family,
                    paddingStart, 0, checked((int)(AnimationTimingSection.CodeRva - paddingStart)), null,
                    "动画节前的零初始化虚拟填充；不占磁盘数据，起点随已登记容器组合调整", false));
                regions.Add(new ExecutableRegion(family + "-animation-code", "animation-combined",
                    ExecutableRegionOwner.AnimationRepair, ExecutableRegionType.Section, family,
                    AnimationTimingSection.CodeRva, 0, 0x1000, null, "动画 RX 代码及恢复描述；Raw 随组合定位", false));
                regions.Add(new ExecutableRegion(family + "-animation-state", "animation-combined",
                    ExecutableRegionOwner.AnimationRepair, ExecutableRegionType.Data, family,
                    AnimationTimingSection.StateRva, 0, (int)AnimationTimingSection.StateSize, null,
                    "动画 RW 零初始化状态；无磁盘数据", false));
            }
        }

        public static void ValidateNoLocalizationOverlap()
        {
            List<ExecutableRegion> zhRegions = regions.Where(r => r.Owner == ExecutableRegionOwner.ChineseLocalization).ToList();
            List<ExecutableRegion> tweakerRegions = regions.Where(r => r.Owner == ExecutableRegionOwner.TweakerHook ||
                r.Owner == ExecutableRegionOwner.TweakerContainer).ToList();

            foreach (ExecutableRegion tw in tweakerRegions)
            {
                foreach (ExecutableRegion zh in zhRegions)
                {
                    if (tw.OverlapsWith(zh))
                    {
                        throw new InvalidOperationException("静态区域归属冲突：修改器区域 [" + tw.Id +
                            "] (0x" + tw.FileOffset.ToString("X") + ".." + (tw.FileOffset + (uint)tw.Length).ToString("X") +
                            ") 与汉化专属区域 [" + zh.Id + "] (0x" + zh.FileOffset.ToString("X") + ".." +
                            (zh.FileOffset + (uint)zh.Length).ToString("X") + ") 发生重叠！");
                    }
                }
            }
            foreach (ExecutableRegion animation in regions.Where(r => r.Owner == ExecutableRegionOwner.AnimationRepair))
                foreach (ExecutableRegion other in zhRegions.Concat(tweakerRegions))
                    if (animation.OverlapsWith(other))
                        throw new InvalidOperationException("组合动画与汉化／修改器区域重叠：" + animation.Id + " / " + other.Id);
            foreach (ExecutableRegion qol in regions.Where(r => r.Owner == ExecutableRegionOwner.QolRuntime))
                foreach (ExecutableRegion other in regions.Where(r => r.Owner != ExecutableRegionOwner.QolRuntime &&
                    r.Owner != ExecutableRegionOwner.SharedPeHeader && r.Owner != ExecutableRegionOwner.OriginalCode &&
                    r.Type != ExecutableRegionType.Restore))
                    if (qol.OverlapsWith(other))
                        throw new InvalidOperationException("快捷键／城市导出与已有区域重叠：" + qol.Id + " / " + other.Id);
        }

        public static bool IsLegacyCodeCavePatched(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 0x1D8000) return false;

            // 1. Chariot legacy cave @ 0x1D73F6 or 0x1D7400 (14 bytes)
            byte[] chariotLegacy = Hex("66 81 86 34 E7 92 00 90 01");
            if (MatchesPrefix(bytes, 0x1D73F6, chariotLegacy) || MatchesPrefix(bytes, 0x1D7400, chariotLegacy)) return true;

            // 2. Production guard cave @ 0x1D7404 (64 bytes)
            byte[] guardLegacy = Hex("50 66 8B 86 68 E6 92 00 66 83 F8 29");
            if (MatchesPrefix(bytes, 0x1D7404, guardLegacy)) return true;

            // 3. Storehouse image stage cave @ 0x1D7444 (160 bytes)
            byte[] shLegacy = Hex("51 52 8B 44 24 18 8D 0C C5 00 00 00 00 2B C8");
            if (MatchesPrefix(bytes, 0x1D7444, shLegacy)) return true;

            // 4. Granary legacy cave @ 0x1D7664
            byte[] grLegacy = Hex("9C 83 F8 39");
            if (MatchesPrefix(bytes, 0x1D7664, grLegacy)) return true;

            // 5. Post fullness legacy cave @ 0x1D7924
            byte[] postFLegacy = Hex("9C 50 51 8B 44 24 1C");
            if (MatchesPrefix(bytes, 0x1D7924, postFLegacy)) return true;

            // 6. Post slider legacy cave @ 0x1D7964
            byte[] postSLegacy = Hex("83 C4 18 52 51");
            if (MatchesPrefix(bytes, 0x1D7964, postSLegacy)) return true;

            if (MatchesPrefix(bytes, 0x1D7510, Hex("8B 44 24 08 3D")) ||
                MatchesPrefix(bytes, 0x1D7B60, Hex("9C 83 F9 39"))) return true;
            return false;
        }

        private static bool MatchesPrefix(byte[] bytes, int offset, byte[] prefix)
        {
            if (offset + prefix.Length > bytes.Length) return false;
            for (int i = 0; i < prefix.Length; i++)
            {
                if (bytes[offset + i] != prefix[i]) return false;
            }
            return true;
        }

        private static byte[] Hex(string value)
        {
            return PeSectionService.Hex(value);
        }

        public static readonly uint[] ZhTextDiffOffsets = new uint[] {
            0x00004E, 0x000069, 0x000126, 0x000141, 0x000171, 0x0001AC, 0x000220, 0x000248,
            0x000298, 0x0002B8, 0x0002C1, 0x0002C5, 0x0002C9, 0x0002CD, 0x0002DC, 0x0002DF,
            0x0002E9, 0x0002ED, 0x0002F1, 0x0002F5, 0x000304, 0x000307, 0x000311, 0x000315,
            0x000319, 0x00031D, 0x00032C, 0x00032F, 0x000338, 0x00033D, 0x000341, 0x000345,
            0x000354, 0x000357, 0x0246C6, 0x030407, 0x033E7E, 0x0B395D, 0x0B3992, 0x0B5642,
            0x0B5AED, 0x0B5DE5, 0x0B65FF, 0x0B69B7, 0x0B91D6, 0x0B9AB2, 0x0B9AFB, 0x0B9B7C,
            0x0B9DB1, 0x0BA007, 0x0BAC20, 0x0BAC31, 0x0BAC42, 0x0BAC53, 0x0BB1F4, 0x0BB381,
            0x0BB3E5, 0x0BB40B, 0x0BB431, 0x0BB457, 0x0BB47D, 0x0BB4A3, 0x0BB4C9, 0x0BB4EC,
            0x0BB50F, 0x0BB532, 0x0BB593, 0x0BB5AD, 0x0BB5C7, 0x0BB5E4, 0x0BB656, 0x0BD331,
            0x0BD349, 0x0BD3B2, 0x0BDC62, 0x0BDC7F, 0x0BDC9C, 0x0BDCB9, 0x0BDD2F, 0x0BDDD7,
            0x0BDE5A, 0x0BDE9F, 0x0BDEE4, 0x0BDF29, 0x0BDF6E, 0x0BDFB3, 0x0BDFF8, 0x0BE03D,
            0x0BE082, 0x0BE0C7, 0x0BFC43, 0x0BFDF8, 0x0BFF47, 0x0C26D1, 0x0C2740, 0x0C28E3,
            0x0C2904, 0x0C2BD8, 0x0C3A78, 0x0C8415, 0x0C84FC, 0x0C9DEC, 0x0C9E80, 0x0CB1D7,
            0x0CB1F0, 0x0CB23F, 0x0F3F2C, 0x0F4131, 0x0F4194, 0x0F419F, 0x0F5382, 0x0F581D,
            0x0F5832, 0x0F590A, 0x0F592B, 0x1051FA, 0x105212, 0x107DA0, 0x107F20, 0x108955,
            0x1091CB, 0x10BA29, 0x10BA2E, 0x10BD03, 0x10BD0D, 0x114634, 0x114639, 0x117136,
            0x117B69, 0x119DA5, 0x11A042, 0x11A917, 0x11A91C, 0x11A922, 0x11CC1E, 0x11CC29,
            0x11CC2B, 0x18E2BE, 0x18E2CA, 0x18E2F7, 0x18E30A, 0x18EF7C, 0x19038C, 0x190391,
            0x1903AD, 0x19EBFB, 0x19EC31, 0x1C459E, 0x1D7400, 0x1D7414, 0x1D7460, 0x1D7470,
            0x1D74A2, 0x1D74A5, 0x1D74D7, 0x1D74E2, 0x1D74F0, 0x1D7600, 0x1D7604, 0x1D7608,
            0x1D760C, 0x1D7610, 0x1D7614, 0x1D7618, 0x1D761C, 0x1D7620, 0x1D7624, 0x1D7628,
            0x1D762C, 0x1D7630, 0x1D7634, 0x1D7638, 0x1D763C, 0x1D7640, 0x1D7644, 0x1D7648,
            0x1D764C, 0x1D7650, 0x1D7654, 0x1D7658, 0x1D765C, 0x1D7660, 0x1D7664, 0x1D7668,
            0x1D766C, 0x1D7670, 0x1D7674, 0x1D7678, 0x1D767C, 0x1D7680, 0x1D7684, 0x1D7688,
            0x1D768C, 0x1D7690, 0x1D7694, 0x1D7698, 0x1D769C, 0x1D76A0, 0x1D76A4, 0x1D76A8,
            0x1D76AC, 0x1D76B0, 0x1D76B4, 0x1D76B8, 0x1D76BC, 0x1D76C8, 0x1D76D8, 0x1D76E5,
            0x1D76F8, 0x1D7709, 0x1D7721, 0x1D772A, 0x1D773F, 0x1D774C, 0x1D775C, 0x1D7771,
            0x1D7787, 0x1D7796, 0x1D77A5, 0x1D77B0, 0x1D77C3, 0x1D77D0, 0x1D77E3, 0x1D77F0,
            0x1D7802, 0x1D780F, 0x1D7825, 0x1D7834, 0x1D784E, 0x1D7857, 0x1D7871, 0x1D787C,
            0x1D788C, 0x1D789B, 0x1D78B3, 0x1D78C6, 0x1D78D9, 0x1D78E6, 0x1D78FB, 0x1D790A,
            0x1D791F, 0x1D792E, 0x1D7942, 0x1D7951, 0x1D7966, 0x1D7973, 0x1D7988, 0x1D7991,
            0x1D799D, 0x1D79A4, 0x1D79BC, 0x1D79CD, 0x1D79E0, 0x1D7A00, 0x1D7A15, 0x1D7A21,
            0x1D7AA2, 0x1D7C00, 0x1D7E00, 0x1D7E40, 0x1D7E4A, 0x1D7E50, 0x1D7E52, 0x1D7E54,
            0x1D7E60, 0x1D7E75, 0x1D7E7B, 0x1D7E81, 0x1D7E87, 0x1D7E8F, 0x1D7E94, 0x1D7E97,
            0x1D7E9D, 0x1D7EA3, 0x1D7EA9, 0x1D7EAE, 0x1D7EB5, 0x1D7EBF, 0x1D7EC6, 0x1D7ECD,
            0x1D7ED4, 0x1D7EDB, 0x1D7EE5, 0x1D7EF0, 0x1D7EFD, 0x1D7F08, 0x1D7F0D, 0x1D7F17,
            0x1D7F22, 0x1D7F2F, 0x1D7F3A, 0x1D7F3C, 0x1D7F3F, 0x1D7F4B, 0x1D7F56, 0x1D7F6B,
            0x1D7F77, 0x1D7FA0, 0x1D7FA5, 0x1D7FAD, 0x1D7FAF, 0x1D7FB1, 0x1D7FCE, 0x1D7FD6,
        };

        public static readonly ushort[] ZhTextDiffLengths = new ushort[] {
            26, 11, 1, 3, 2, 1, 2, 2, 1, 6, 2, 3,
            2, 2, 1, 9, 2, 3, 1, 2, 1, 7, 2, 3,
            2, 2, 1, 8, 2, 3, 1, 2, 1, 1, 3, 1,
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
            1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 5, 7,
            8, 1, 6, 6, 5, 4, 5, 2, 2, 9, 6, 6,
            5, 2, 2, 2, 2, 2, 2, 1, 6, 4, 4, 1,
            1, 2, 2, 1, 1, 2, 2, 2, 2, 2, 2, 2,
            6, 2, 4, 2, 17, 11, 13, 49, 2, 49, 10, 13,
            21, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
            3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
            3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
            3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3,
            3, 15, 12, 18, 16, 23, 8, 20, 12, 15, 20, 21,
            14, 14, 10, 18, 12, 18, 12, 17, 12, 21, 14, 25,
            8, 25, 10, 15, 14, 23, 18, 18, 12, 20, 14, 20,
            14, 19, 14, 20, 12, 20, 8, 11, 6, 23, 16, 18,
            14, 18, 9, 126, 182, 175, 10, 8, 5, 1, 1, 10,
            19, 4, 3, 4, 6, 4, 1, 3, 4, 3, 3, 5,
            8, 5, 5, 5, 5, 8, 7, 11, 7, 3, 8, 9,
            11, 9, 1, 1, 10, 10, 19, 10, 5, 3, 7, 1,
            1, 27, 6, 15
        };
    }
}
