using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Version-bound T08 candidates. These values are static patch hypotheses only;
    /// the ENG gameplay gate remains closed until the manual production matrix passes.
    /// </summary>
    internal static class LegacyProductionIdentityCatalog
    {
        internal const string OrdinaryProductionId = "production-fixed-presets";
        internal const string HorseMaximumId = "production-horse-maximum";
        internal const string ChariotMaximumId = "production-chariot-maximum";
        internal const int GuardHookOffset = 0xF70E1;
        internal const int GuardCaveOffset = 0x1D7404;
        internal const int GuardCaveLength = 0x40;
        internal const int StadiumRuntimeType = 80;

        internal static readonly IList<string> TierIds = new List<string>
        {
            "16", "32", "64", "128"
        }.AsReadOnly();

        internal static bool IsCandidateId(string id)
        {
            return String.Equals(id, OrdinaryProductionId, StringComparison.Ordinal) ||
                String.Equals(id, HorseMaximumId, StringComparison.Ordinal) ||
                String.Equals(id, ChariotMaximumId, StringComparison.Ordinal);
        }

        internal static IList<ExecutablePatchDefinition> CreateDefinitions()
        {
            return new List<ExecutablePatchDefinition>
            {
                CreateOrdinaryProductionDefinition(),
                CreateHorseDefinition(),
                CreateChariotDefinition()
            }.AsReadOnly();
        }

        private static ExecutablePatchDefinition CreateHorseDefinition()
        {
            ExecutablePatchRange original = Range(0x90D4D,
                "BF 01 00 00 00", Hex("BF 01 00 00 00"));
            ExecutablePatchRange maximum = Range(0x90D4D,
                "BF 01 00 00 00", Hex("BF 06 00 00 00"));
            return ExecutablePatchDefinition.CreateVariantComposite(HorseMaximumId,
                "马匹产量：原版 / 一键最大 6 匹", false, "maximum",
                ExecutablePatchVariant.Create("original", "原版", original),
                ExecutablePatchVariant.Create("maximum", "一键最大（6 匹）", maximum));
        }

        private static ExecutablePatchDefinition CreateChariotDefinition()
        {
            ExecutablePatchRange originalEntry = Range(0x8EFFA,
                "66 01 86 34 E7 92 00", Hex("66 01 86 34 E7 92 00"));
            ExecutablePatchRange originalCave = Range(0x1D73F6,
                new byte[14], new byte[14]);
            ExecutablePatchVariant original = ExecutablePatchVariant.Create("original", "原版",
                originalEntry, originalCave);
            ExecutablePatchVariant maximum = ExecutablePatchVariant.Create("maximum", "一键最大（4 辆）",
                Range(0x8EFFA, "66 01 86 34 E7 92 00", JumpWithPadding(0x8EFFA, 0x1D73F6, 7)),
                Range(0x1D73F6, new byte[14], ChariotMaximumCave()));
            return ExecutablePatchDefinition.CreateVariantComposite(ChariotMaximumId,
                "战车产量：原版 / 一键最大 4 辆", false, "maximum", original, maximum);
        }

        private static ExecutablePatchDefinition CreateOrdinaryProductionDefinition()
        {
            int[] tiers = new[] { 16, 32, 64, 128 };
            List<ExecutablePatchVariant> variants = new List<ExecutablePatchVariant>();
            List<ExecutablePatchRange> originalRanges = null;
            foreach (int tier in tiers)
            {
                List<ExecutablePatchRange> ranges = new List<ExecutablePatchRange>();
                int resourceUnitsTimes100 = checked(tier * 100);

                ranges.Add(Range(0xA9A72, "C1 E3 03", new byte[] { 0xC1, 0xE3, (byte)(tier == 16 ? 4 : tier == 32 ? 5 : tier == 64 ? 6 : 7) }));
                ranges.Add(Range(0x8D459, "81 E7 D4 FE FF FF 81 C7 90 01 00 00",
                    Hex("81 E7 00 00 00 00 81 C7").Concat(BitConverter.GetBytes(resourceUnitsTimes100)).ToArray()));

                AddMovEdiPair(ranges, 0x8DB73, 0x8DB7C, resourceUnitsTimes100);
                AddJumpToImmediateStub(ranges, 0x8DA9A, 0x1D73A4,
                    "8B 0D 40 39 F1 00", resourceUnitsTimes100);
                AddJumpToImmediateStub(ranges, 0x90981, 0x1D73B4,
                    "8B 0D BC 97 FE 00", resourceUnitsTimes100);
                AddJumpToImmediateStub(ranges, 0x906BD, 0x1D73C4,
                    "8B 15 B8 97 FE 00", resourceUnitsTimes100);
                AddMovEdiPair(ranges, 0x8F21A, 0x8F223, resourceUnitsTimes100);
                AddJumpToMarbleStub(ranges, 0x8F9E2, 0x1D73D4, resourceUnitsTimes100);
                AddMovEdiPair(ranges, 0x8F654, 0x8F65D, resourceUnitsTimes100);
                AddMovEdiPair(ranges, 0x8F767, 0x8F770, resourceUnitsTimes100);
                AddJumpToImmediateStub(ranges, 0x8D6E1, 0x1D73E6,
                    "8B 0D 40 39 F1 00", resourceUnitsTimes100);
                AddMovEdiPair(ranges, 0x8DD1B, 0x8DD24, resourceUnitsTimes100);

                ranges.Add(Range(GuardHookOffset, "80 BE 9B E6 92 00 04", GuardHook()));
                ranges.Add(Range(GuardCaveOffset, new byte[GuardCaveLength], TypeGuardCave(resourceUnitsTimes100)));

                if (originalRanges == null)
                    originalRanges = ranges.Select(range => Range(range.FileOffset,
                        range.OriginalBytes, range.OriginalBytes)).ToList();

                variants.Add(ExecutablePatchVariant.Create(tier.ToString(),
                    tier + " 资源单位" + (tier == 128 ? "（雕像 32 件）" : tier == 64 ? "（雕像 16 件）" :
                        tier == 32 ? "（雕像 8 件）" : "（雕像 4 件）"), ranges.ToArray()));
            }

            variants.Insert(0, ExecutablePatchVariant.Create("original", "原版", originalRanges.ToArray()));

            return ExecutablePatchDefinition.CreateVariantComposite(
                OrdinaryProductionId,
                "普通资源建筑产量（农场、果园、畜牧、渔业、采掘、加工；雕像按 4:1 折算）",
                false, "64", variants.ToArray());
        }

        private static void AddMovEdiPair(ICollection<ExecutablePatchRange> ranges,
            int firstOffset, int secondOffset, int amount)
        {
            ranges.Add(Range(firstOffset, "BF 64 00 00 00", MovEdi(amount)));
            ranges.Add(Range(secondOffset, "BF 90 01 00 00", MovEdi(amount)));
        }

        private static void AddJumpToImmediateStub(ICollection<ExecutablePatchRange> ranges,
            int entryOffset, int caveOffset, string replayInstructionHex, int amount)
        {
            byte[] replay = Hex(replayInstructionHex);
            int entryLength = replay.Length;
            List<byte> cave = new List<byte>();
            cave.AddRange(MovEdi(amount));
            cave.AddRange(replay);
            cave.AddRange(NearJump(caveOffset + cave.Count, entryOffset + entryLength));
            ranges.Add(Range(entryOffset, replay, JumpWithPadding(entryOffset, caveOffset, entryLength)));
            ranges.Add(Range(caveOffset, new byte[cave.Count], cave.ToArray()));
        }

        private static void AddJumpToMarbleStub(ICollection<ExecutablePatchRange> ranges,
            int entryOffset, int caveOffset, int amount)
        {
            byte[] replay = Hex("66 83 AE 94 E6 92 00 64");
            List<byte> cave = new List<byte>();
            cave.AddRange(MovEdi(amount));
            cave.AddRange(replay);
            cave.AddRange(NearJump(caveOffset + cave.Count, entryOffset + 7));
            ranges.Add(Range(entryOffset, "66 29 BE 94 E6 92 00", JumpWithPadding(entryOffset, caveOffset, 7)));
            ranges.Add(Range(caveOffset, new byte[cave.Count], cave.ToArray()));
        }

        private static byte[] TypeGuardCave(int amount)
        {
            List<byte> code = new List<byte>();
            code.Add(0x50); // preserve EAX used as AL by the preceding status test
            code.AddRange(Hex("66 8B 86 68 E6 92 00")); // mov ax,[esi+building.type]
            code.AddRange(Hex("66 83 F8 29")); // cmp ax,41
            int sheepBranch = AddShortBranch(code, 0x74); // je set-output
            code.AddRange(Hex("66 83 F8 2A")); // cmp ax,42
            int goatBranch = AddShortBranch(code, 0x74); // je set-output
            code.AddRange(Hex("66 3D D8 00")); // cmp ax,216
            int otherBranch = AddShortBranch(code, 0x75); // jne keep-original-output
            int setOutput = code.Count;
            code.AddRange(MovEdi(amount));
            int keepOriginalOutput = code.Count;
            code.Add(0x58); // pop eax
            code.AddRange(Hex("80 BE 9B E6 92 00 04")); // replay original cmp byte [esi+0x92e69b],4
            code.AddRange(NearJump(GuardCaveOffset + code.Count, GuardHookOffset + 7));
            PatchShortBranch(code, sheepBranch, setOutput);
            PatchShortBranch(code, goatBranch, setOutput);
            PatchShortBranch(code, otherBranch, keepOriginalOutput);
            if (code.Count > GuardCaveLength)
                throw new InvalidOperationException("T08 类型守卫超出 ENG 代码洞。");
            code.AddRange(new byte[GuardCaveLength - code.Count]);
            return code.ToArray();
        }

        private static int AddShortBranch(IList<byte> code, byte opcode)
        {
            code.Add(opcode);
            int displacementIndex = code.Count;
            code.Add(0);
            return displacementIndex;
        }

        private static void PatchShortBranch(IList<byte> code, int displacementIndex, int targetOffset)
        {
            int displacement = targetOffset - (displacementIndex + 1);
            if (displacement < -128 || displacement > 127)
                throw new InvalidOperationException("T08 类型守卫的短跳转超出范围。");
            code[displacementIndex] = unchecked((byte)(sbyte)displacement);
        }

        private static byte[] GuardHook()
        {
            byte[] jump = NearJump(GuardHookOffset, GuardCaveOffset);
            return jump.Concat(new byte[] { 0x90, 0x90 }).ToArray();
        }

        private static byte[] ChariotMaximumCave()
        {
            List<byte> code = new List<byte>(Hex("66 81 86 34 E7 92 00 90 01"));
            code.AddRange(NearJump(0x1D73F6 + code.Count, 0x8EFFA + 7));
            return code.ToArray();
        }

        private static byte[] JumpWithPadding(int entryOffset, int caveOffset, int overwrittenLength)
        {
            if (overwrittenLength < 5) throw new ArgumentOutOfRangeException("overwrittenLength");
            byte[] jump = NearJump(entryOffset, caveOffset);
            byte[] result = new byte[overwrittenLength];
            Buffer.BlockCopy(jump, 0, result, 0, jump.Length);
            for (int i = jump.Length; i < result.Length; i++) result[i] = 0x90;
            return result;
        }

        private static byte[] NearJump(int instructionOffset, int destinationOffset)
        {
            int displacement = checked(destinationOffset - (instructionOffset + 5));
            byte[] result = new byte[5];
            result[0] = 0xE9;
            Buffer.BlockCopy(BitConverter.GetBytes(displacement), 0, result, 1, 4);
            return result;
        }

        private static byte[] MovEdi(int amount)
        {
            List<byte> result = new List<byte> { 0xBF };
            result.AddRange(BitConverter.GetBytes(amount));
            return result.ToArray();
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
            for (int i = 0; i < parts.Length; i++) bytes[i] = Byte.Parse(parts[i], System.Globalization.NumberStyles.HexNumber);
            return bytes;
        }
    }
}
