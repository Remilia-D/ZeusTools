using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Original-location convenience rules verified against the registered ENG GOG
    /// and ChineseCompact executable families.
    /// </summary>
    internal static class ConvenienceRulePatchCatalog
    {
        internal const string LoadPauseAfterLoadId = "load-pause-after-load";
        internal const string NewStorageDefaultRejectId = "new-storage-default-reject";
        internal const string AdvancedHousingNoBuildRequirementsId = "advanced-housing-no-build-requirements";

        internal static bool IsCandidateId(string id)
        {
            return id == LoadPauseAfterLoadId ||
                id == NewStorageDefaultRejectId ||
                id == AdvancedHousingNoBuildRequirementsId;
        }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            if (family != GameVersionFamily.EngGog && family != GameVersionFamily.ChineseCompact)
                throw new ArgumentException("此版本未登记载入暂停、仓储默认指令和高级住宅资格修改。", "family");

            // RVA-to-file mappings were derived independently from the PE sections
            // of both registered baselines. Their current .text layouts happen to
            // produce matching numbers for these file offsets.
            return new[]
            {
                CreateLoadPauseDefinition(family),

                ExecutablePatchDefinition.CreateVariantComposite(
                    NewStorageDefaultRejectId, "仓储设施默认不接受", false, "enabled",
                    ExecutablePatchVariant.Create("original", "原版",
                        ExecutablePatchRange.Create(0x94AB6,
                            new byte[] { 0xC6, 0x84, 0x28, 0x02, 0x15, 0x92, 0x00, 0x00 },
                            new byte[] { 0xC6, 0x84, 0x28, 0x02, 0x15, 0x92, 0x00, 0x00 }),
                        ExecutablePatchRange.Create(0x94B9F,
                            new byte[] { 0xC6, 0x84, 0x2A, 0x02, 0x15, 0x92, 0x00, 0x00 },
                            new byte[] { 0xC6, 0x84, 0x2A, 0x02, 0x15, 0x92, 0x00, 0x00 })),
                    ExecutablePatchVariant.Create("enabled", "已开启",
                        ExecutablePatchRange.Create(0x94AB6,
                            new byte[] { 0xC6, 0x84, 0x28, 0x02, 0x15, 0x92, 0x00, 0x00 },
                            new byte[] { 0xC6, 0x84, 0x28, 0x02, 0x15, 0x92, 0x00, 0x01 }),
                        ExecutablePatchRange.Create(0x94B9F,
                            new byte[] { 0xC6, 0x84, 0x2A, 0x02, 0x15, 0x92, 0x00, 0x00 },
                            new byte[] { 0xC6, 0x84, 0x2A, 0x02, 0x15, 0x92, 0x00, 0x01 }))),

                ExecutablePatchDefinition.CreateVariantComposite(
                    AdvancedHousingNoBuildRequirementsId, "取消高级住宅放置要求", false, "enabled",
                    ExecutablePatchVariant.Create("original", "原版",
                        ExecutablePatchRange.Create(0x998E3,
                            new byte[] { 0x0F, 0x84, 0xFF, 0xFC, 0xFF, 0xFF },
                            new byte[] { 0x0F, 0x84, 0xFF, 0xFC, 0xFF, 0xFF })),
                    ExecutablePatchVariant.Create("enabled", "已开启",
                        ExecutablePatchRange.Create(0x998E3,
                            new byte[] { 0x0F, 0x84, 0xFF, 0xFC, 0xFF, 0xFF },
                            new byte[] { 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 })))
            };
        }
        // Original successful new-scenario initialization uses 0x51D2B0, while
        // saved games use 0x510ED0. The old recipe covered only the latter.
        internal const int LoadPauseCodeSlot = 0x3D80;
        internal const int LoadPauseCodeLength = 0x40;

        private static ExecutablePatchDefinition CreateLoadPauseDefinition(GameVersionFamily family)
        {
            uint raw = family == GameVersionFamily.EngGog
                ? PeSectionService.EngGogContainerFileOffset : PeSectionService.ChineseCompactContainerFileOffset;
            uint rva = family == GameVersionFamily.EngGog
                ? PeSectionService.EngGogContainerRva : PeSectionService.ChineseCompactContainerRva;
            byte[] saveOriginal = PatchCode.Hex("C6 05 68 A7 F2 00 00");
            byte[] saveEnabled = PatchCode.Hex("C6 05 68 A7 F2 00 01");
            byte[] finish = PatchCode.Hex("83 C4 10 5F 5E C3");
            var code = new PatchCode(rva + LoadPauseCodeSlot);
            // The same initializer can serve the adventure editor. Leave that
            // mode untouched; ordinary new adventures start with pause = 1.
            code.Emit("83 3D 2C 5E 66 00 00");
            code.Branch(0x75, "finish");
            code.Emit("C6 05 68 A7 F2 00 01");
            code.Label("finish");
            // Original stack cleanup and saved registers, including ADD flags.
            code.Emit("83 C4 10 5F 5E C3");
            var enabled = ExecutablePatchVariant.Create("enabled", "已开启",
                ExecutablePatchRange.Create(0x11168E, saveOriginal, saveEnabled),
                ExecutablePatchRange.Create(0x11D418, finish,
                    PeSectionService.JumpWithPadding(0x11D418, rva + LoadPauseCodeSlot, finish.Length)),
                ExecutablePatchRange.Create(checked((int)raw + LoadPauseCodeSlot),
                    new byte[LoadPauseCodeLength], code.Finish(LoadPauseCodeLength)));
            var original = ExecutablePatchVariant.Create("original", "原版", enabled.Ranges.Select(range =>
                ExecutablePatchRange.Create(range.FileOffset, range.OriginalBytes, range.OriginalBytes)).ToArray());
            // Exact previous save-only recipe remains recognized and restorable.
            // Canonical ID stays enabled so existing profiles and layer rebuilds
            // preserve the setting. Inspection marks its byte layout for upgrade.
            var legacy = ExecutablePatchVariant.Create("enabled", "旧版（仅存档）", enabled.Ranges.Select(range =>
                ExecutablePatchRange.Create(range.FileOffset, range.OriginalBytes,
                    range.FileOffset == 0x11168E ? saveEnabled : range.OriginalBytes)).ToArray());
            return ExecutablePatchDefinition.CreateVariantComposite(LoadPauseAfterLoadId,
                "载入后自动暂停", false, "enabled", original, enabled).WithLegacyRecognition(legacy);
        }

    }
}
