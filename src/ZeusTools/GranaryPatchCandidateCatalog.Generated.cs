using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Version-bound T10 granary candidates using dedicated .ztw01 PE section container.
    /// Supports both ENG GOG and Chinese Compact without consuming localization code caves.
    /// </summary>
    internal static class GranaryPatchCandidateCatalog
    {
        internal const string GranaryCapacityId = "storage-granary-capacity";
        internal const string ChineseBaselineSha256 = "bb2199df9ef654d3e5db87f2fbb411088564c883eeefe3b26477c7e3d55f19fd";
        internal static readonly IList<string> TierIds = new List<string> { "64", "128", "256" }.AsReadOnly();

        private struct GuardDefinition
        {
            public string Label;
            public uint Address;
            public byte Opcode;
            public string Register;

            public GuardDefinition(string label, uint address, byte opcode, string register)
            {
                Label = label;
                Address = address;
                Opcode = opcode;
                Register = register;
            }
        }

        private static readonly GuardDefinition[] Guards = new GuardDefinition[]
        {
            new GuardDefinition("limit table A", 0x94B17, 0xB9, "eax"),
            new GuardDefinition("limit table B", 0x94B50, 0xB9, "eax"),
            new GuardDefinition("load table limit", 0x110238, 0xB8, "eax"),
            new GuardDefinition("capacity helper", 0x112703, 0xB8, "eax"),
            new GuardDefinition("free-space helper A", 0x112348, 0xB9, "eax"),
            new GuardDefinition("free-space helper B", 0x112385, 0xB8, "eax"),
            new GuardDefinition("storage candidate limit", 0x896B2, 0xB8, "eax"),
            new GuardDefinition("slider cap", 0x1B153C, 0xBD, "eax"),
            new GuardDefinition("UI balance A", 0x1B28AF, 0xBA, "eax"),
            new GuardDefinition("UI balance B", 0x1B2998, 0xB8, "eax"),
            new GuardDefinition("UI balance C", 0x1B46A3, 0xBA, "ecx"),
        };

        internal static bool IsCandidateId(string id)
        {
            return String.Equals(id, GranaryCapacityId, StringComparison.Ordinal);
        }

        internal static ExecutablePatchDefinition CreateEngDefinition()
        {
            return CreateDefinition(GameVersionFamily.EngGog);
        }

        internal static ExecutablePatchDefinition CreateChineseDefinition()
        {
            return CreateDefinition(GameVersionFamily.ChineseCompact);
        }

        internal static ExecutablePatchDefinition CreateDefinition(GameVersionFamily family = GameVersionFamily.EngGog)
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

            int[] tiers = new[] { 64, 128, 256 };
            List<ExecutablePatchVariant> variants = new List<ExecutablePatchVariant>();
            List<ExecutablePatchRange> originalRanges = null;

            foreach (int tier in tiers)
            {
                List<ExecutablePatchRange> ranges = CreateTierRanges(tier, containerRva, containerRaw);
                if (originalRanges == null)
                {
                    originalRanges = ranges.Select(r => Range(r.FileOffset, r.OriginalBytes, r.OriginalBytes)).ToList();
                }
                string display = tier + " 单位（9 个绘制区间）";
                variants.Add(ExecutablePatchVariant.Create(tier.ToString(), display, ranges.ToArray()));
            }

            variants.Insert(0, ExecutablePatchVariant.Create("original", "原版容量", originalRanges.ToArray()));

            return ExecutablePatchDefinition.CreateVariantComposite(
                GranaryCapacityId,
                "粮仓容量（真实上限、九区绘制与取出）",
                false, "original", variants.ToArray());
        }

        private static List<ExecutablePatchRange> CreateTierRanges(int tier, uint containerRva, uint containerRaw)
        {
            int capacity = checked(tier * 100);
            int region = capacity / 8;
            List<ExecutablePatchRange> ranges = new List<ExecutablePatchRange>();

            // Direct patches (10 locations)
            ranges.Add(Range(0x576CD, "B8 80 0C 00 00", MovImmediate(0xB8, capacity)));
            ranges.Add(Range(0x57706, "B8 80 0C 00 00", MovImmediate(0xB8, capacity)));
            ranges.Add(Range(0x5773D, "81 C2 90 01 00 00", AddImmediate(0x81, 0xC2, region)));
            ranges.Add(Range(0x57744, "81 FA 10 0E 00 00", CmpImmediate(0x81, 0xFA, checked(region * 9))));
            ranges.Add(Range(0x57757, "66 81 FF 90 01", Hex("66 81 FF").Concat(BitConverter.GetBytes(checked((ushort)region))).ToArray()));
            ranges.Add(Range(0x57760, "B9 90 01 00 00", MovImmediate(0xB9, region)));
            ranges.Add(Range(0x57791, "B9 90 01 00 00", MovImmediate(0xB9, region)));
            ranges.Add(Range(0x9430A, "66 C7 86 AE E6 92 00 80 0C", Hex("66 C7 86 AE E6 92 00").Concat(BitConverter.GetBytes(checked((ushort)capacity))).ToArray()));
            ranges.Add(Range(0xE9E8B, "B8 80 0C 00 00", MovImmediate(0xB8, capacity)));
            ranges.Add(Range(0xEA0A7, "BD 80 0C 00 00", MovImmediate(0xBD, capacity)));

            // 11 GuardMov caves (container 0x2E0 .. 0x560)
            for (int i = 0; i < Guards.Length; i++)
            {
                GuardDefinition guard = Guards[i];
                uint localOffset = (uint)(0x2E0 + i * 0x40);
                uint caveRva = checked(containerRva + localOffset);
                uint caveRaw = checked(containerRaw + localOffset);

                byte[] origMov = new byte[] { guard.Opcode, 0x80, 0x0C, 0x00, 0x00 };
                byte[] hookPat = PeSectionService.JumpWithPadding(guard.Address, caveRva, 5);

                byte[] cavePat = BuildGuardMovCave(guard, capacity, caveRva);
                ranges.Add(Range((int)guard.Address, origMov, hookPat));
                ranges.Add(Range((int)caveRaw, new byte[0x40], cavePat));
            }

            // Post-fullness cave (0x5A0)
            uint pfCaveRva = checked(containerRva + 0x5A0);
            uint pfCaveRaw = checked(containerRaw + 0x5A0);
            byte[] origPostF = Hex("B8 01 00 00 00");
            ranges.Add(Range(0x8B0B5, origPostF, PeSectionService.JumpWithPadding(0x8B0B5, pfCaveRva, 5)));
            ranges.Add(Range((int)pfCaveRaw, new byte[0x40], BuildPostFullnessCave(capacity, pfCaveRva)));

            // Post-slider cave (0x5E0)
            uint psCaveRva = checked(containerRva + 0x5E0);
            uint psCaveRaw = checked(containerRaw + 0x5E0);
            byte[] origPostS = Hex("83 C4 18 83 F9 01");
            ranges.Add(Range(0x1B15A7, origPostS, PeSectionService.JumpWithPadding(0x1B15A7, psCaveRva, 6)));
            ranges.Add(Range((int)psCaveRaw, new byte[0x40], BuildPostSliderCave(region, psCaveRva)));

            return ranges;
        }

        private static byte[] BuildGuardMovCave(GuardDefinition guard, int capacity, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.Add(0x9C); // pushfd
            if (guard.Register == "eax") code.AddRange(Hex("83 F8 39")); // cmp eax,39
            else code.AddRange(Hex("83 F9 39")); // cmp ecx,39

            int vanBranch = AddShortBranch(code, 0x75); // jne vanilla
            code.Add(guard.Opcode);
            code.AddRange(BitConverter.GetBytes(capacity));
            code.Add(0x9D); // popfd
            code.AddRange(PeSectionService.NearJump(checked((uint)(caveRva + code.Count)), checked(guard.Address + 5)));

            int vanilla = code.Count;
            code.Add(guard.Opcode);
            code.AddRange(Hex("80 0C 00 00"));
            code.Add(0x9D); // popfd
            code.AddRange(PeSectionService.NearJump(checked((uint)(caveRva + code.Count)), checked(guard.Address + 5)));

            PatchShortBranch(code, vanBranch, vanilla);
            PadCode(code, 0x40, "粮仓 GuardMov 跳板");
            return code.ToArray();
        }

        private static byte[] BuildPostFullnessCave(int capacity, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("9C 50 51 8B 44 24 1C 8D 0C C5 00 00 00 00 2B C8 8D 0C 89 C1 E1 03 66 83 B9 68 E6 92 00 39"));
            int vanBranch = AddShortBranch(code, 0x75);
            code.AddRange(Hex("59 58 9D"));
            code.AddRange(Hex("81 FF"));
            code.AddRange(BitConverter.GetBytes(capacity));
            code.AddRange(Hex("B8 01 00 00 00"));
            code.AddRange(PeSectionService.NearJump(checked((uint)(caveRva + code.Count)), 0x8B0B5 + 5));

            int vanilla = code.Count;
            code.AddRange(Hex("59 58 9D B8 01 00 00 00"));
            code.AddRange(PeSectionService.NearJump(checked((uint)(caveRva + code.Count)), 0x8B0B5 + 5));

            PatchShortBranch(code, vanBranch, vanilla);
            PadCode(code, 0x40, "粮仓 PostFullness 跳板");
            return code.ToArray();
        }

        private static byte[] BuildPostSliderCave(int region, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.AddRange(Hex("83 C4 18 52 51 8B 15 58 A1 FF 00 8D 0C D5 00 00 00 00 2B CA 8D 0C 89 66 83 3C CD 68 E6 92 00 39"));
            int r1Branch = AddShortBranch(code, 0x75);
            code.AddRange(Hex("3D 90 01 00 00"));
            int r2Branch = AddShortBranch(code, 0x75);
            code.Add(0xB8);
            code.AddRange(BitConverter.GetBytes(region));

            int replay = code.Count;
            code.AddRange(Hex("59 5A 83 F9 01"));
            code.AddRange(PeSectionService.NearJump(checked((uint)(caveRva + code.Count)), 0x1B15A7 + 6));

            PatchShortBranch(code, r1Branch, replay);
            PatchShortBranch(code, r2Branch, replay);
            PadCode(code, 0x40, "粮仓 PostSlider 跳板");
            return code.ToArray();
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
                throw new InvalidOperationException("粮仓容器跳板内的短跳转超出范围。");
            code[displacementIndex] = unchecked((byte)(sbyte)displacement);
        }

        private static byte[] MovImmediate(byte opcode, int amount)
        {
            List<byte> bytes = new List<byte> { opcode };
            bytes.AddRange(BitConverter.GetBytes(amount));
            return bytes.ToArray();
        }

        private static byte[] AddImmediate(byte op1, byte op2, int amount)
        {
            List<byte> bytes = new List<byte> { op1, op2 };
            bytes.AddRange(BitConverter.GetBytes(amount));
            return bytes.ToArray();
        }

        private static byte[] CmpImmediate(byte op1, byte op2, int amount)
        {
            List<byte> bytes = new List<byte> { op1, op2 };
            bytes.AddRange(BitConverter.GetBytes(amount));
            return bytes.ToArray();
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
