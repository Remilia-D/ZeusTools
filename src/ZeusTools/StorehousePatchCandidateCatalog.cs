using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Version-bound T09 storehouse candidates using dedicated .ztw01 PE section container.
    /// Supports both ENG GOG and Chinese Compact while leaving localization caves intact.
    /// </summary>
    internal static class StorehousePatchCandidateCatalog
    {
        private enum ImageLayout
        {
            FacilityGuard,
            LegacyTypeGuard,
            LegacyResourceIndex
        }

        internal const string StorehouseCapacityId = "storage-storehouse-capacity";
        internal const int ImageStageHookOffset = 0x89AA9;
        internal const int ImageStageCaveLength = 0xA0;
        internal const int ImageTypeCaptureHookOffset = 0x898D5;
        internal const int ImageTypeCaptureCaveRelativeOffset = 0x80;
        internal const int ReserveStepHookOffset = 0x1B15A1;
        internal const int ReserveStepCaveLength = 0x40;
        internal const int FullnessHookOffset = 0x8B0AF;
        internal const int FullnessCaveLength = 0x40;
        internal const int SharedBayLimitHookOffset = 0x89836;
        internal const int SharedBayLimitCaveLength = 0x40;
        internal const int SharedFreeSpaceAddHookOffset = 0x8A733;
        internal const int SharedFreeSpaceAddCaveLength = 0x40;
        internal const int SharedFreeSpaceBaseHookOffset = 0x8A749;
        internal const int SharedFreeSpaceBaseCaveLength = 0x40;
        internal const int SharedWithdrawalSelectorHookOffset = 0x89D25;
        internal const int SharedWithdrawalSelectorCaveLength = 0x40;

        internal static readonly IList<string> TierIds = new List<string>
        {
            "64", "128", "256"
        }.AsReadOnly();

        internal static bool IsCandidateId(string id)
        {
            return String.Equals(id, StorehouseCapacityId, StringComparison.Ordinal);
        }

        internal static IList<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family = GameVersionFamily.EngGog)
        {
            uint containerRva;
            uint containerRaw;
            if (family == GameVersionFamily.EngGog)
            {
                containerRva = PeSectionService.EngGogContainerRva;
                containerRaw = PeSectionService.EngGogContainerFileOffset;
            }
            else if (family == GameVersionFamily.ChineseCompact)
            {
                containerRva = PeSectionService.ChineseCompactContainerRva;
                containerRaw = PeSectionService.ChineseCompactContainerFileOffset;
            }
            else
            {
                throw new ArgumentOutOfRangeException("family", "修改器功能候选仅支持 ENG GOG 及波塞冬汉化版 compact。");
            }

            return new List<ExecutablePatchDefinition>
            {
                CreateStorehouseDefinition(containerRva, containerRaw)
            }.AsReadOnly();
        }

        private static ExecutablePatchDefinition CreateStorehouseDefinition(uint containerRva, uint containerRaw)
        {
            int[] tiers = new[] { 64, 128, 256 };
            List<ExecutablePatchVariant> variants = new List<ExecutablePatchVariant>();
            List<ExecutablePatchVariant> historical = new List<ExecutablePatchVariant>();
            List<ExecutablePatchRange> originalRanges = null;

            foreach (int tier in tiers)
            {
                int factor = tier / 32;
                int bayCapacity = checked(400 * factor);
                int totalCapacity = checked(bayCapacity * 8);
                List<ExecutablePatchRange> ranges = CreateTierRanges(factor, bayCapacity, totalCapacity, containerRva, containerRaw);

                if (originalRanges == null)
                {
                    originalRanges = ranges.Select(range => Range(range.FileOffset,
                        range.OriginalBytes, range.OriginalBytes)).ToList();
                }

                variants.Add(ExecutablePatchVariant.Create(tier.ToString(),
                    tier + " 单位（8 格 × " + bayCapacity + "，总量 " + totalCapacity + "）",
                    ranges.ToArray()));
                historical.Add(ExecutablePatchVariant.Create(tier.ToString(),
                    tier + " 单位（旧绘制，仅识别）",
                    CreateTierRanges(factor, bayCapacity, totalCapacity, containerRva, containerRaw,
                        ImageLayout.LegacyResourceIndex).ToArray()));
                historical.Add(ExecutablePatchVariant.Create(tier.ToString(),
                    tier + " 单位（0.5绘制，仅识别）",
                    CreateTierRanges(factor, bayCapacity, totalCapacity, containerRva, containerRaw,
                        ImageLayout.LegacyTypeGuard).ToArray()));
            }

            variants.Insert(0, ExecutablePatchVariant.Create("original", "原版",
                originalRanges.ToArray()));
            return ExecutablePatchDefinition.CreateVariantComposite(
                StorehouseCapacityId,
                "货栈容量（单隔间、总量、运输与界面）",
                false, "original", variants.ToArray()).WithLegacyRecognition(historical.ToArray());
        }

        private static List<ExecutablePatchRange> CreateTierRanges(int factor, int bayCapacity, int totalCapacity,
            uint containerRva, uint containerRaw, ImageLayout imageLayout = ImageLayout.FacilityGuard)
        {
            List<ExecutablePatchRange> ranges = new List<ExecutablePatchRange>();

            uint bayLimitCaveRva = containerRva + 0x1E0;
            uint bayLimitCaveRaw = containerRaw + 0x1E0;
            ranges.Add(Range(SharedBayLimitHookOffset, "66 81 FA 90 01",
                PeSectionService.JumpWithPadding(SharedBayLimitHookOffset, bayLimitCaveRva, 5)));
            ranges.Add(Range((int)bayLimitCaveRaw, new byte[SharedBayLimitCaveLength],
                SharedBayLimitCave(bayCapacity, bayLimitCaveRva)));

            ranges.Add(Range(0x89323, "81 C6 90 01 00 00", AddImmediate(0x81, 0xC6, bayCapacity)));
            ranges.Add(Range(0x89339, "BA 90 01 00 00", MovImmediate(0xBA, bayCapacity)));

            uint freeSpaceAddCaveRva = containerRva + 0x220;
            uint freeSpaceAddCaveRaw = containerRaw + 0x220;
            ranges.Add(Range(SharedFreeSpaceAddHookOffset, "81 C7 90 01 00 00",
                PeSectionService.JumpWithPadding(SharedFreeSpaceAddHookOffset, freeSpaceAddCaveRva, 6)));
            ranges.Add(Range((int)freeSpaceAddCaveRaw, new byte[SharedFreeSpaceAddCaveLength],
                SharedFreeSpaceAddCave(bayCapacity, freeSpaceAddCaveRva)));

            uint freeSpaceBaseCaveRva = containerRva + 0x260;
            uint freeSpaceBaseCaveRaw = containerRaw + 0x260;
            ranges.Add(Range(SharedFreeSpaceBaseHookOffset, "B8 90 01 00 00",
                PeSectionService.JumpWithPadding(SharedFreeSpaceBaseHookOffset, freeSpaceBaseCaveRva, 5)));
            ranges.Add(Range((int)freeSpaceBaseCaveRaw, new byte[SharedFreeSpaceBaseCaveLength],
                SharedFreeSpaceBaseCave(bayCapacity, freeSpaceBaseCaveRva)));

            uint withdrawalCaveRva = containerRva + 0x2A0;
            uint withdrawalCaveRaw = containerRaw + 0x2A0;
            ranges.Add(Range(SharedWithdrawalSelectorHookOffset, "BA 91 01 00 00",
                PeSectionService.JumpWithPadding(SharedWithdrawalSelectorHookOffset, withdrawalCaveRva, 5)));
            ranges.Add(Range((int)withdrawalCaveRaw, new byte[SharedWithdrawalSelectorCaveLength],
                SharedWithdrawalSelectorCave(checked(bayCapacity + 1), withdrawalCaveRva)));

            int scaledBayBase = checked(8 * factor);
            ranges.Add(Range(0x896CC, "B8 08 00 00 00", MovImmediate(0xB8, scaledBayBase)));
            ranges.Add(Range(0x94A37, "B9 08 00 00 00", MovImmediate(0xB9, scaledBayBase)));
            ranges.Add(Range(0x112724, "B8 08 00 00 00", MovImmediate(0xB8, scaledBayBase)));
            ranges.Add(Range(0x1B1556, "B8 08 00 00 00", MovImmediate(0xB8, scaledBayBase)));
            ranges.Add(Range(0x1B28C7, "BA 08 00 00 00", MovImmediate(0xBA, scaledBayBase)));
            ranges.Add(Range(0x1B29B2, "B8 08 00 00 00", MovImmediate(0xB8, scaledBayBase)));
            ranges.Add(Range(0x1B46BB, "BA 08 00 00 00", MovImmediate(0xBA, scaledBayBase)));

            uint fullnessCaveRva = containerRva + 0x1A0;
            uint fullnessCaveRaw = containerRaw + 0x1A0;
            ranges.Add(Range(FullnessHookOffset, "81 FF 80 0C 00 00",
                PeSectionService.JumpWithPadding(FullnessHookOffset, fullnessCaveRva, 6)));
            ranges.Add(Range((int)fullnessCaveRaw, new byte[FullnessCaveLength],
                FullnessCave(totalCapacity, fullnessCaveRva)));

            uint reserveStepCaveRva = containerRva + 0x160;
            uint reserveStepCaveRaw = containerRaw + 0x160;
            ranges.Add(Range(ReserveStepHookOffset, "8B 0D F8 35 F1 00",
                PeSectionService.JumpWithPadding(ReserveStepHookOffset, reserveStepCaveRva, 6)));
            ranges.Add(Range((int)reserveStepCaveRaw, new byte[ReserveStepCaveLength],
                ReserveStepCave(factor, reserveStepCaveRva)));

            uint imageStageCaveRva = containerRva + 0x0C0;
            uint imageStageCaveRaw = containerRaw + 0x0C0;
            byte[] originalCapture = Hex("66 8B B8 94 E6 92 00");
            ranges.Add(Range(ImageTypeCaptureHookOffset, originalCapture,
                imageLayout == ImageLayout.LegacyResourceIndex ? originalCapture : PeSectionService.JumpWithPadding(ImageTypeCaptureHookOffset,
                    imageStageCaveRva + ImageTypeCaptureCaveRelativeOffset, 7)));
            ranges.Add(Range(ImageStageHookOffset, "E8 A2 00 00 00",
                PeSectionService.JumpWithPadding(ImageStageHookOffset, imageStageCaveRva, 5)));
            ranges.Add(Range((int)imageStageCaveRaw, new byte[ImageStageCaveLength],
                imageLayout == ImageLayout.LegacyResourceIndex ? LegacyImageStageCave(factor, imageStageCaveRva) :
                    ImageStageCave(factor, imageStageCaveRva, imageLayout)));

            return ranges;
        }

        private static byte[] ImageStageCave(int factor, uint caveRva, ImageLayout imageLayout)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("51 52"));
            // Capture precedes resource mapping: CL is the record type, CH its
            // creation facility (+0x45). DI remains the signed inventory amount.
            bool legacyTypeGuard = imageLayout == ImageLayout.LegacyTypeGuard;
            code.AddRange(Hex(legacyTypeGuard ? "8B CF C1 E9 10 83 F9 3A" : "8B CF C1 E9 10 80 F9 3A"));
            int owner = AddShortBranch(code, 0x74);
            code.AddRange(Hex(legacyTypeGuard ? "83 F9 3B" : "80 F9 3B"));
            int vanilla = AddShortBranch(code, 0x75);
            int otherFacility = -1;
            if (!legacyTypeGuard)
            {
                // Trade facilities also create 3B bays. Only a storehouse's bays
                // use scaled stages; trade and unknown origins keep the helper.
                code.AddRange(Hex("80 FD 3A"));
                otherFacility = AddShortBranch(code, 0x75);
            }

            int storehouseOffset = code.Count;
            code.AddRange(Hex("5A 59"));
            AddSignedCompare(code, checked(400 * factor));
            int stage3 = AddShortBranch(code, 0x74);
            int aboveCapacity = AddShortBranch(code, 0x77);
            AddSignedCompare(code, checked(300 * factor));
            int stage2 = AddShortBranch(code, 0x73);
            AddSignedCompare(code, checked(200 * factor));
            int stage1 = AddShortBranch(code, 0x73);
            int stage0Offset = code.Count;
            code.AddRange(Hex("33 C0"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            int stage1Offset = code.Count;
            code.AddRange(Hex("B8 01 00 00 00"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            int stage2Offset = code.Count;
            code.AddRange(Hex("B8 02 00 00 00"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            int stage3Offset = code.Count;
            code.AddRange(Hex("B8 03 00 00 00"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            int vanillaOffset = code.Count;
            code.AddRange(Hex("5A 59"));
            code.AddRange(PeSectionService.NearCall((uint)(caveRva + code.Count), 0x89B50));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            PatchShortBranch(code, owner, storehouseOffset);
            PatchShortBranch(code, vanilla, vanillaOffset);
            if (otherFacility >= 0) PatchShortBranch(code, otherFacility, vanillaOffset);
            PatchShortBranch(code, stage1, stage1Offset);
            PatchShortBranch(code, stage2, stage2Offset);
            PatchShortBranch(code, stage3, stage3Offset);
            PatchShortBranch(code, aboveCapacity, stage0Offset);
            PadCode(code, ImageTypeCaptureCaveRelativeOffset, "T69 图像分档");
            // EAX is still the actual record offset here; preserve ECX and the low DI
            // inventory value, while reusing only the saved callee-owned EDI high word.
            code.AddRange(Hex("51 0F B7 88 68 E6 92 00"));
            if (!legacyTypeGuard) code.AddRange(Hex("8A A8 9D E6 92 00"));
            code.AddRange(Hex("C1 E1 10 0F B7 B8 94 E6 92 00 0B F9 59"));
            code.AddRange(PeSectionService.NearJump(caveRva + (uint)code.Count,
                ImageTypeCaptureHookOffset + 7));
            PadCode(code, ImageStageCaveLength, "T69 图像分档及真实类型捕获");
            return code.ToArray();
        }

        private static byte[] LegacyImageStageCave(int factor, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("51 52"));
            code.AddRange(Hex("8B 44 24 18"));
            code.AddRange(Hex("8D 0C C5 00 00 00 00 2B C8 8D 0C 89 C1 E1 03"));
            code.AddRange(Hex("66 83 B9 68 E6 92 00 3A"));
            int owner = AddShortBranch(code, 0x74);
            code.AddRange(Hex("66 83 B9 68 E6 92 00 3B"));
            int vanilla = AddShortBranch(code, 0x75);

            int storehouseOffset = code.Count;
            code.AddRange(Hex("5A 59"));
            AddSignedCompare(code, checked(400 * factor));
            int stage3 = AddShortBranch(code, 0x74);
            int aboveCapacity = AddShortBranch(code, 0x77);
            AddSignedCompare(code, checked(300 * factor));
            int stage2 = AddShortBranch(code, 0x73);
            AddSignedCompare(code, checked(200 * factor));
            int stage1 = AddShortBranch(code, 0x73);
            int stage0Offset = code.Count;
            code.AddRange(Hex("33 C0"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            int stage1Offset = code.Count;
            code.AddRange(Hex("B8 01 00 00 00"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            int stage2Offset = code.Count;
            code.AddRange(Hex("B8 02 00 00 00"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            int stage3Offset = code.Count;
            code.AddRange(Hex("B8 03 00 00 00"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            int vanillaOffset = code.Count;
            code.AddRange(Hex("5A 59"));
            code.AddRange(PeSectionService.NearCall((uint)(caveRva + code.Count), 0x89B50));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ImageStageHookOffset + 5));

            PatchShortBranch(code, owner, storehouseOffset);
            PatchShortBranch(code, vanilla, vanillaOffset);
            PatchShortBranch(code, stage1, stage1Offset);
            PatchShortBranch(code, stage2, stage2Offset);
            PatchShortBranch(code, stage3, stage3Offset);
            PatchShortBranch(code, aboveCapacity, stage0Offset);
            PadCode(code, ImageStageCaveLength, "T09 图像分档");
            return code.ToArray();
        }

        private static byte[] ReserveStepCave(int factor, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.Add(0x9C);
            code.Add(0x52);
            code.AddRange(Hex("8B 15 58 A1 FF 00"));
            code.AddRange(Hex("8D 0C D5 00 00 00 00 2B CA 8D 0C 89"));
            code.AddRange(Hex("66 83 3C CD 68 E6 92 00 3A"));
            int skipScale = AddShortBranch(code, 0x75);
            if (factor == 2) code.AddRange(Hex("D1 E0"));
            else code.AddRange(new byte[] { 0xC1, 0xE0, (byte)(factor == 4 ? 2 : 3) });
            int resume = code.Count;
            code.AddRange(Hex("5A 9D"));
            code.AddRange(Hex("8B 0D F8 35 F1 00"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), ReserveStepHookOffset + 6));
            PatchShortBranch(code, skipScale, resume);
            PadCode(code, ReserveStepCaveLength, "T09 储备步长守卫");
            return code.ToArray();
        }

        private static byte[] FullnessCave(int totalCapacity, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("50 51"));
            code.AddRange(Hex("8B 44 24 18"));
            code.AddRange(Hex("8D 0C C5 00 00 00 00 2B C8 8D 0C 89 C1 E1 03"));
            code.AddRange(Hex("66 83 B9 68 E6 92 00 3A"));
            int nonStorehouse = AddShortBranch(code, 0x75);
            code.AddRange(AddImmediate(0x81, 0xFF, totalCapacity));
            code.AddRange(Hex("59 58"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), FullnessHookOffset + 6));
            int original = code.Count;
            code.AddRange(Hex("81 FF 80 0C 00 00"));
            code.AddRange(Hex("59 58"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), FullnessHookOffset + 6));
            PatchShortBranch(code, nonStorehouse, original);
            PadCode(code, FullnessCaveLength, "T09 满仓守卫");
            return code.ToArray();
        }

        private static byte[] SharedBayLimitCave(int bayCapacity, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("50 51 52"));
            code.AddRange(Hex("8B 44 24 24"));
            code.AddRange(Hex("8D 0C C5 00 00 00 00 2B C8 8D 0C 89 C1 E1 03"));
            code.AddRange(Hex("66 83 B9 68 E6 92 00 3A"));
            int original = AddShortBranch(code, 0x75);
            code.AddRange(Hex("66 81 FA"));
            code.AddRange(U16(bayCapacity));
            int compared = code.Count;
            code.AddRange(Hex("5A 59 58"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), SharedBayLimitHookOffset + 5));
            int vanilla = code.Count;
            code.AddRange(Hex("66 81 FA 90 01"));
            code.AddRange(Hex("5A 59 58"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), SharedBayLimitHookOffset + 5));
            PatchShortBranch(code, original, vanilla);
            PadCode(code, SharedBayLimitCaveLength, "T09 共享隔间上限守卫");
            return code.ToArray();
        }

        private static byte[] SharedFreeSpaceAddCave(int bayCapacity, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("66 83 BD 68 E6 92 00 3A"));
            int vanilla = AddShortBranch(code, 0x75);
            code.AddRange(AddImmediate(0x81, 0xC7, bayCapacity));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), SharedFreeSpaceAddHookOffset + 6));
            int original = code.Count;
            code.AddRange(Hex("81 C7 90 01 00 00"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), SharedFreeSpaceAddHookOffset + 6));
            PatchShortBranch(code, vanilla, original);
            PadCode(code, SharedFreeSpaceAddCaveLength, "T09 共享空位累计守卫");
            return code.ToArray();
        }

        private static byte[] SharedFreeSpaceBaseCave(int bayCapacity, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.Add(0x9C);
            code.AddRange(Hex("66 83 BD 68 E6 92 00 3A"));
            int vanilla = AddShortBranch(code, 0x75);
            code.AddRange(MovImmediate(0xB8, bayCapacity));
            code.Add(0x9D);
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), SharedFreeSpaceBaseHookOffset + 5));
            int original = code.Count;
            code.AddRange(Hex("B8 90 01 00 00"));
            code.Add(0x9D);
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), SharedFreeSpaceBaseHookOffset + 5));
            PatchShortBranch(code, vanilla, original);
            PadCode(code, SharedFreeSpaceBaseCaveLength, "T09 共享剩余空间基数守卫");
            return code.ToArray();
        }

        private static byte[] SharedWithdrawalSelectorCave(int selectedLimit, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.Add(0x9C);
            code.AddRange(Hex("66 83 F9 3A"));
            int vanilla = AddShortBranch(code, 0x75);
            code.AddRange(MovImmediate(0xBA, selectedLimit));
            int restore = code.Count;
            code.Add(0x9D);
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), SharedWithdrawalSelectorHookOffset + 5));
            int original = code.Count;
            code.AddRange(Hex("BA 91 01 00 00"));
            code.Add(0x9D);
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), SharedWithdrawalSelectorHookOffset + 5));
            PatchShortBranch(code, vanilla, original);
            PadCode(code, SharedWithdrawalSelectorCaveLength, "T09 共享出库选择守卫");
            return code.ToArray();
        }

        private static void AddSignedCompare(List<byte> code, int amount)
        {
            code.AddRange(Hex("81 3C 24"));
            foreach (byte value in BitConverter.GetBytes(amount)) code.Add(value);
        }

        private static int AddShortBranch(ICollection<byte> code, byte opcode)
        {
            code.Add(opcode);
            int displacementIndex = code.Count;
            code.Add(0);
            return displacementIndex;
        }

        private static void PatchShortBranch(IList<byte> code, int displacementIndex, int targetIndex)
        {
            int displacement = targetIndex - (displacementIndex + 1);
            if (displacement < -128 || displacement > 127)
                throw new InvalidOperationException("T09 容器跳板内的短跳转超出范围。");
            code[displacementIndex] = unchecked((byte)(sbyte)displacement);
        }

        private static byte[] MovImmediate(byte opcode, int amount)
        {
            List<byte> bytes = new List<byte> { opcode };
            bytes.AddRange(BitConverter.GetBytes(amount));
            return bytes.ToArray();
        }

        private static byte[] AddImmediate(byte firstOpcode, byte secondOpcode, int amount)
        {
            List<byte> bytes = new List<byte> { firstOpcode, secondOpcode };
            bytes.AddRange(BitConverter.GetBytes(amount));
            return bytes.ToArray();
        }

        private static byte[] U16(int amount)
        {
            return BitConverter.GetBytes(checked((ushort)amount));
        }

        private static void PadCode(List<byte> code, int length, string label)
        {
            if (code.Count > length) throw new InvalidOperationException(label + "超出分配的容器区间。");
            while (code.Count < length) code.Add(0x00);
        }

        private static ExecutablePatchRange Range(int offset, string original, byte[] patched)
        {
            return ExecutablePatchRange.Create(offset, Hex(original), patched);
        }

        private static ExecutablePatchRange Range(int offset, byte[] original, byte[] patched)
        {
            return ExecutablePatchRange.Create(offset, original, patched);
        }

        private static byte[] Hex(string value)
        {
            return PeSectionService.Hex(value);
        }
    }
}
