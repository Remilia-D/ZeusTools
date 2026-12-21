using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// ENG GOG-bound T09 storehouse candidates. The feature remains gameplay-gated;
    /// these mutually exclusive byte plans are exposed only by the candidate test surface.
    /// </summary>
    internal static class LegacyStorehouseIdentityCatalog
    {
        internal const string StorehouseCapacityId = "storage-storehouse-capacity";
        internal const int ImageStageHookOffset = 0x89AA9;
        internal const int ImageStageCaveOffset = 0x1D7444;
        internal const int ImageStageCaveLength = 0xA0;
        internal const int ReserveStepHookOffset = 0x1B15A1;
        internal const int ReserveStepCaveOffset = 0x1D74E4;
        internal const int ReserveStepCaveLength = 0x40;
        internal const int FullnessHookOffset = 0x8B0AF;
        internal const int FullnessCaveOffset = 0x1D7524;
        internal const int FullnessCaveLength = 0x40;
        internal const int SharedBayLimitHookOffset = 0x89836;
        internal const int SharedBayLimitCaveOffset = 0x1D7564;
        internal const int SharedBayLimitCaveLength = 0x40;
        internal const int SharedFreeSpaceAddHookOffset = 0x8A733;
        internal const int SharedFreeSpaceAddCaveOffset = 0x1D75A4;
        internal const int SharedFreeSpaceAddCaveLength = 0x40;
        internal const int SharedFreeSpaceBaseHookOffset = 0x8A749;
        internal const int SharedFreeSpaceBaseCaveOffset = 0x1D75E4;
        internal const int SharedFreeSpaceBaseCaveLength = 0x40;
        internal const int SharedWithdrawalSelectorHookOffset = 0x89D25;
        internal const int SharedWithdrawalSelectorCaveOffset = 0x1D7624;
        internal const int SharedWithdrawalSelectorCaveLength = 0x40;

        internal static readonly IList<string> TierIds = new List<string>
        {
            "64", "128", "256"
        }.AsReadOnly();

        internal static bool IsCandidateId(string id)
        {
            return String.Equals(id, StorehouseCapacityId, StringComparison.Ordinal);
        }

        internal static IList<ExecutablePatchDefinition> CreateDefinitions()
        {
            return new List<ExecutablePatchDefinition>
            {
                CreateStorehouseDefinition()
            }.AsReadOnly();
        }

        private static ExecutablePatchDefinition CreateStorehouseDefinition()
        {
            int[] tiers = new[] { 64, 128, 256 };
            List<ExecutablePatchVariant> variants = new List<ExecutablePatchVariant>();
            List<ExecutablePatchRange> originalRanges = null;

            foreach (int tier in tiers)
            {
                int factor = tier / 32;
                int bayCapacity = checked(400 * factor);
                int totalCapacity = checked(bayCapacity * 8);
                List<ExecutablePatchRange> ranges = CreateTierRanges(factor, bayCapacity, totalCapacity);

                if (originalRanges == null)
                {
                    originalRanges = ranges.Select(range => Range(range.FileOffset,
                        range.OriginalBytes, range.OriginalBytes)).ToList();
                }

                variants.Add(ExecutablePatchVariant.Create(tier.ToString(),
                    tier + " 单位（8 格 × " + bayCapacity + "，总量 " + totalCapacity + "）",
                    ranges.ToArray()));
            }

            variants.Insert(0, ExecutablePatchVariant.Create("original", "原版",
                originalRanges.ToArray()));
            return ExecutablePatchDefinition.CreateVariantComposite(
                StorehouseCapacityId,
                "货栈容量（单隔间、总量、运输与界面）",
                false, "original", variants.ToArray());
        }

        private static List<ExecutablePatchRange> CreateTierRanges(int factor, int bayCapacity, int totalCapacity)
        {
            List<ExecutablePatchRange> ranges = new List<ExecutablePatchRange>();

            // Type-3A storehouse bays use an 8-slot, 400-unit base. These are the
            // inbound free-space checks and the outbound 400+1 bay-selection bound.
            ranges.Add(Range(SharedBayLimitHookOffset, "66 81 FA 90 01",
                JumpWithPadding(SharedBayLimitHookOffset, SharedBayLimitCaveOffset, 5)));
            ranges.Add(Range(SharedBayLimitCaveOffset, new byte[SharedBayLimitCaveLength],
                SharedBayLimitCave(bayCapacity)));
            ranges.Add(Range(0x89323, "81 C6 90 01 00 00", AddImmediate(0x81, 0xC6, bayCapacity)));
            ranges.Add(Range(0x89339, "BA 90 01 00 00", MovImmediate(0xBA, bayCapacity)));
            ranges.Add(Range(SharedFreeSpaceAddHookOffset, "81 C7 90 01 00 00",
                JumpWithPadding(SharedFreeSpaceAddHookOffset, SharedFreeSpaceAddCaveOffset, 6)));
            ranges.Add(Range(SharedFreeSpaceAddCaveOffset, new byte[SharedFreeSpaceAddCaveLength],
                SharedFreeSpaceAddCave(bayCapacity)));
            ranges.Add(Range(SharedFreeSpaceBaseHookOffset, "B8 90 01 00 00",
                JumpWithPadding(SharedFreeSpaceBaseHookOffset, SharedFreeSpaceBaseCaveOffset, 5)));
            ranges.Add(Range(SharedFreeSpaceBaseCaveOffset, new byte[SharedFreeSpaceBaseCaveLength],
                SharedFreeSpaceBaseCave(bayCapacity)));
            ranges.Add(Range(SharedWithdrawalSelectorHookOffset, "BA 91 01 00 00",
                JumpWithPadding(SharedWithdrawalSelectorHookOffset, SharedWithdrawalSelectorCaveOffset, 5)));
            ranges.Add(Range(SharedWithdrawalSelectorCaveOffset, new byte[SharedWithdrawalSelectorCaveLength],
                SharedWithdrawalSelectorCave(checked(bayCapacity + 1))));

            // Keep the original SHL-by-4 operations. Only explicit 0x3A branches
            // scale the 8-bay base by 2/4/8; shared trading/dock formulas stay intact.
            int scaledBayBase = checked(8 * factor);
            ranges.Add(Range(0x896CC, "B8 08 00 00 00", MovImmediate(0xB8, scaledBayBase)));
            ranges.Add(Range(0x94A37, "B9 08 00 00 00", MovImmediate(0xB9, scaledBayBase)));
            ranges.Add(Range(0x112724, "B8 08 00 00 00", MovImmediate(0xB8, scaledBayBase)));
            ranges.Add(Range(0x1B1556, "B8 08 00 00 00", MovImmediate(0xB8, scaledBayBase)));
            ranges.Add(Range(0x1B28C7, "BA 08 00 00 00", MovImmediate(0xBA, scaledBayBase)));
            ranges.Add(Range(0x1B29B2, "B8 08 00 00 00", MovImmediate(0xB8, scaledBayBase)));
            ranges.Add(Range(0x1B46BB, "BA 08 00 00 00", MovImmediate(0xBA, scaledBayBase)));

            // This compare follows a shared 8/15-slot loop. Re-read the owner type
            // and raise the full-store threshold only for BUILD_STOREHOUSE (0x3A).
            ranges.Add(Range(FullnessHookOffset, "81 FF 80 0C 00 00",
                JumpWithPadding(FullnessHookOffset, FullnessCaveOffset, 6)));
            ranges.Add(Range(FullnessCaveOffset, new byte[FullnessCaveLength],
                FullnessCave(totalCapacity)));

            // The old 128 recipe changed the global 5B14B0 default step and the
            // non-3A slider cap. Instead scale only the step returned to a 0x3A
            // selected building; the original shared helper and other caps remain.
            ranges.Add(Range(ReserveStepHookOffset, "8B 0D F8 35 F1 00",
                JumpWithPadding(ReserveStepHookOffset, ReserveStepCaveOffset, 6)));
            ranges.Add(Range(ReserveStepCaveOffset, new byte[ReserveStepCaveLength],
                ReserveStepCave(factor)));

            // At the shared image-helper call, resolve its owner index directly
            // from the still-live first argument. Only 0x3A/0x3B records use the
            // expanded warehouse thresholds; other building types call the
            // original shared helper unchanged.
            ranges.Add(Range(ImageStageHookOffset, "E8 A2 00 00 00",
                JumpWithPadding(ImageStageHookOffset, ImageStageCaveOffset, 5)));
            ranges.Add(Range(ImageStageCaveOffset, new byte[ImageStageCaveLength],
                ImageStageCave(factor)));

            return ranges;
        }

        private static byte[] ImageStageCave(int factor)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("51 52")); // preserve ECX/EDX; the original helper preserves both
            code.AddRange(Hex("8B 44 24 18")); // owner/bay index at the original helper's arg1
            code.AddRange(Hex("8D 0C C5 00 00 00 00 2B C8 8D 0C 89 C1 E1 03")); // ecx = index * 0x118
            code.AddRange(Hex("66 83 B9 68 E6 92 00 3A"));
            int owner = AddShortBranch(code, 0x74);
            code.AddRange(Hex("66 83 B9 68 E6 92 00 3B"));
            int vanilla = AddShortBranch(code, 0x75);

            int storehouseOffset = code.Count;
            code.AddRange(Hex("5A 59")); // restore registers before calculating a frame
            AddSignedCompare(code, checked(400 * factor));
            int stage3 = AddShortBranch(code, 0x74); // exact full capacity retains vanilla's final frame
            int aboveCapacity = AddShortBranch(code, 0x77); // over-capacity values fall back to frame 0
            AddSignedCompare(code, checked(300 * factor));
            int stage2 = AddShortBranch(code, 0x73);
            AddSignedCompare(code, checked(200 * factor));
            int stage1 = AddShortBranch(code, 0x73);
            int stage0Offset = code.Count;
            code.AddRange(Hex("33 C0")); // amount < first threshold: stage 0
            code.AddRange(NearJump(ImageStageCaveOffset + code.Count, ImageStageHookOffset + 5));

            int stage1Offset = code.Count;
            code.AddRange(Hex("B8 01 00 00 00"));
            code.AddRange(NearJump(ImageStageCaveOffset + code.Count, ImageStageHookOffset + 5));

            int stage2Offset = code.Count;
            code.AddRange(Hex("B8 02 00 00 00"));
            code.AddRange(NearJump(ImageStageCaveOffset + code.Count, ImageStageHookOffset + 5));

            int stage3Offset = code.Count;
            code.AddRange(Hex("B8 03 00 00 00"));
            code.AddRange(NearJump(ImageStageCaveOffset + code.Count, ImageStageHookOffset + 5));

            int vanillaOffset = code.Count;
            code.AddRange(Hex("5A 59")); // restore registers for the original shared helper
            code.AddRange(NearCall(ImageStageCaveOffset + code.Count, 0x89B50));
            code.AddRange(NearJump(ImageStageCaveOffset + code.Count, ImageStageHookOffset + 5));

            PatchShortBranch(code, owner, storehouseOffset);
            PatchShortBranch(code, vanilla, vanillaOffset);
            PatchShortBranch(code, stage1, stage1Offset);
            PatchShortBranch(code, stage2, stage2Offset);
            PatchShortBranch(code, stage3, stage3Offset);
            PatchShortBranch(code, aboveCapacity, stage0Offset);
            PadCode(code, ImageStageCaveLength, "T09 图像分档");
            return code.ToArray();
        }

        private static byte[] ReserveStepCave(int factor)
        {
            List<byte> code = new List<byte>();
            code.Add(0x9C); // keep the original MOV's incoming EFLAGS across type/scale checks
            code.Add(0x52); // preserve EDX; the original instruction only wrote ECX
            code.AddRange(Hex("8B 15 58 A1 FF 00")); // selected building index
            code.AddRange(Hex("8D 0C D5 00 00 00 00 2B CA 8D 0C 89")); // ecx = index * 0x118
            code.AddRange(Hex("66 83 3C CD 68 E6 92 00 3A")); // type == BUILD_STOREHOUSE
            int skipScale = AddShortBranch(code, 0x75);
            if (factor == 2) code.AddRange(Hex("D1 E0"));
            else code.AddRange(new byte[] { 0xC1, 0xE0, (byte)(factor == 4 ? 2 : 3) });
            int resume = code.Count;
            code.AddRange(Hex("5A 9D")); // restore EDX and incoming EFLAGS on both paths
            code.AddRange(Hex("8B 0D F8 35 F1 00")); // replay mov ecx,[0xF135F8]
            code.AddRange(NearJump(ReserveStepCaveOffset + code.Count, ReserveStepHookOffset + 6));
            PatchShortBranch(code, skipScale, resume);
            PadCode(code, ReserveStepCaveLength, "T09 储备步长守卫");
            return code.ToArray();
        }

        private static byte[] FullnessCave(int totalCapacity)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("50 51")); // preserve EAX/ECX; the following return path uses EAX
            code.AddRange(Hex("8B 44 24 18")); // original arg1: owner building index
            code.AddRange(Hex("8D 0C C5 00 00 00 00 2B C8 8D 0C 89 C1 E1 03")); // ecx = index * 0x118
            code.AddRange(Hex("66 83 B9 68 E6 92 00 3A"));
            int nonStorehouse = AddShortBranch(code, 0x75);
            code.AddRange(AddImmediate(0x81, 0xFF, totalCapacity)); // cmp edi, tier total
            code.AddRange(Hex("59 58")); // pop instructions preserve the compare flags
            code.AddRange(NearJump(FullnessCaveOffset + code.Count, FullnessHookOffset + 6));
            int original = code.Count;
            code.AddRange(Hex("81 FF 80 0C 00 00")); // replay cmp edi,3200 for all other types
            code.AddRange(Hex("59 58"));
            code.AddRange(NearJump(FullnessCaveOffset + code.Count, FullnessHookOffset + 6));
            PatchShortBranch(code, nonStorehouse, original);
            PadCode(code, FullnessCaveLength, "T09 满仓守卫");
            return code.ToArray();
        }

        private static byte[] SharedBayLimitCave(int bayCapacity)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("50 51 52")); // preserve loop pointer, index and quantity
            code.AddRange(Hex("8B 44 24 24")); // resolved owner index saved at [esp+0x18]
            code.AddRange(Hex("8D 0C C5 00 00 00 00 2B C8 8D 0C 89 C1 E1 03"));
            code.AddRange(Hex("66 83 B9 68 E6 92 00 3A")); // owner type == 0x3A
            int original = AddShortBranch(code, 0x75);
            code.AddRange(Hex("66 81 FA"));
            code.AddRange(U16(bayCapacity));
            int compared = code.Count;
            code.AddRange(Hex("5A 59 58")); // pops preserve final CMP flags
            code.AddRange(NearJump(SharedBayLimitCaveOffset + code.Count, SharedBayLimitHookOffset + 5));
            int vanilla = code.Count;
            code.AddRange(Hex("66 81 FA 90 01")); // replay cmp dx,400 for every other type
            code.AddRange(Hex("5A 59 58"));
            code.AddRange(NearJump(SharedBayLimitCaveOffset + code.Count, SharedBayLimitHookOffset + 5));
            PatchShortBranch(code, original, vanilla);
            PadCode(code, SharedBayLimitCaveLength, "T09 共享隔间上限守卫");
            return code.ToArray();
        }

        private static byte[] SharedFreeSpaceAddCave(int bayCapacity)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("66 83 BD 68 E6 92 00 3A")); // owner type from EBP's record base
            int vanilla = AddShortBranch(code, 0x75);
            code.AddRange(AddImmediate(0x81, 0xC7, bayCapacity));
            code.AddRange(NearJump(SharedFreeSpaceAddCaveOffset + code.Count,
                SharedFreeSpaceAddHookOffset + 6));
            int original = code.Count;
            code.AddRange(Hex("81 C7 90 01 00 00"));
            code.AddRange(NearJump(SharedFreeSpaceAddCaveOffset + code.Count,
                SharedFreeSpaceAddHookOffset + 6));
            PatchShortBranch(code, vanilla, original);
            PadCode(code, SharedFreeSpaceAddCaveLength, "T09 共享空位累计守卫");
            return code.ToArray();
        }

        private static byte[] SharedFreeSpaceBaseCave(int bayCapacity)
        {
            List<byte> code = new List<byte>();
            code.Add(0x9C); // original MOV must preserve the caller's flags
            code.AddRange(Hex("66 83 BD 68 E6 92 00 3A")); // same owner base as 0x48A733
            int vanilla = AddShortBranch(code, 0x75);
            code.AddRange(MovImmediate(0xB8, bayCapacity));
            code.Add(0x9D);
            code.AddRange(NearJump(SharedFreeSpaceBaseCaveOffset + code.Count,
                SharedFreeSpaceBaseHookOffset + 5));
            int original = code.Count;
            code.AddRange(Hex("B8 90 01 00 00"));
            code.Add(0x9D);
            code.AddRange(NearJump(SharedFreeSpaceBaseCaveOffset + code.Count,
                SharedFreeSpaceBaseHookOffset + 5));
            PatchShortBranch(code, vanilla, original);
            PadCode(code, SharedFreeSpaceBaseCaveLength, "T09 共享剩余空间基数守卫");
            return code.ToArray();
        }

        private static byte[] SharedWithdrawalSelectorCave(int selectedLimit)
        {
            List<byte> code = new List<byte>();
            code.Add(0x9C); // preserve flags set by cmp word [esi],0x3C
            code.AddRange(Hex("66 83 F9 3A")); // CX still contains the owner type
            int vanilla = AddShortBranch(code, 0x75);
            code.AddRange(MovImmediate(0xBA, selectedLimit));
            int restore = code.Count;
            code.Add(0x9D);
            code.AddRange(NearJump(SharedWithdrawalSelectorCaveOffset + code.Count,
                SharedWithdrawalSelectorHookOffset + 5));
            int original = code.Count;
            code.AddRange(Hex("BA 91 01 00 00")); // replay mov edx,401 for 0x3D/0x3E
            code.Add(0x9D);
            code.AddRange(NearJump(SharedWithdrawalSelectorCaveOffset + code.Count,
                SharedWithdrawalSelectorHookOffset + 5));
            PatchShortBranch(code, vanilla, original);
            PadCode(code, SharedWithdrawalSelectorCaveLength, "T09 共享出库选择守卫");
            return code.ToArray();
        }

        private static void AddSignedCompare(List<byte> code, int amount)
        {
            code.AddRange(Hex("81 3C 24")); // cmp dword ptr [esp], imm32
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
                throw new InvalidOperationException("T09 代码洞内的短跳转超出范围。");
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

        private static byte[] NearJump(int instructionOffset, int destinationOffset)
        {
            return NearBranch(0xE9, instructionOffset, destinationOffset);
        }

        private static byte[] NearCall(int instructionOffset, int destinationOffset)
        {
            return NearBranch(0xE8, instructionOffset, destinationOffset);
        }

        private static byte[] NearBranch(byte opcode, int instructionOffset, int destinationOffset)
        {
            int displacement = checked(destinationOffset - (instructionOffset + 5));
            byte[] result = new byte[5];
            result[0] = opcode;
            Buffer.BlockCopy(BitConverter.GetBytes(displacement), 0, result, 1, 4);
            return result;
        }

        private static byte[] JumpWithPadding(int entryOffset, int caveOffset, int overwrittenLength)
        {
            if (overwrittenLength < 5) throw new ArgumentOutOfRangeException("overwrittenLength");
            byte[] result = new byte[overwrittenLength];
            Buffer.BlockCopy(NearJump(entryOffset, caveOffset), 0, result, 0, 5);
            for (int i = 5; i < result.Length; i++) result[i] = 0x90;
            return result;
        }

        private static void PadCode(List<byte> code, int length, string label)
        {
            if (code.Count > length) throw new InvalidOperationException(label + "超出 ENG 代码洞。");
            code.AddRange(new byte[length - code.Count]);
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
            string[] parts = value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            byte[] bytes = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                bytes[i] = Byte.Parse(parts[i], System.Globalization.NumberStyles.HexNumber);
            return bytes;
        }
    }
}
