using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal static class AnnualTradePatchCatalog
    {
        internal const string QuantityId = "annual-trade-quantity";
        internal const string UnlimitedId = "annual-trade-unlimited";
        internal const int CodeStart = 0x920;
        internal const int SlotLength = 0x60;
        internal const int ResetSlot = CodeStart + 6 * SlotLength;
        internal const int CodeEnd = ResetSlot + 0xA0;

        internal static bool IsCandidateId(string id)
        { return id == QuantityId || id == UnlimitedId; }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            uint rva, raw;
            if (family == GameVersionFamily.EngGog)
            { rva = PeSectionService.EngGogContainerRva; raw = PeSectionService.EngGogContainerFileOffset; }
            else if (family == GameVersionFamily.ChineseCompact)
            { rva = PeSectionService.ChineseCompactContainerRva; raw = PeSectionService.ChineseCompactContainerFileOffset; }
            else throw new ArgumentOutOfRangeException("family");

            var twice = QuantityVariant("2", 1, rva, raw);
            var unlimited = UnlimitedVariant(rva, raw);
            return new[]
            {
                ExecutablePatchDefinition.CreateVariantComposite(QuantityId, "年度贸易量", false, "2",
                    Original(twice), twice, QuantityVariant("4", 2, rva, raw)),
                ExecutablePatchDefinition.CreateVariantComposite(UnlimitedId, "取消年度贸易量限制（实验）", false, "enabled",
                    Original(unlimited), unlimited)
            };
        }

        private static ExecutablePatchVariant Original(ExecutablePatchVariant variant)
        { return ExecutablePatchVariant.Create("original", "原版", variant.Ranges.Select(r =>
            ExecutablePatchRange.Create(r.FileOffset, r.OriginalBytes, r.OriginalBytes)).ToArray()); }

        private static ExecutablePatchVariant QuantityVariant(string id, byte shift, uint rva, uint raw)
        {
            var ranges = new List<ExecutablePatchRange>();
            for (int i = 0; i < 4; i++)
            {
                int offset = new[] { 0x1B9323, 0x1B9975, 0x1B3F0B, 0x1B42DA }[i];
                byte[] load = i == 0 ? new byte[] { 0x8A, 0x4C, 0x06, 0x60 } :
                    i == 1 ? new byte[] { 0x8A, 0x5C, 0x08, 0x60 } : new byte[] { 0x8A, 0x4C, 0x2B, 0x60 };
                byte[] original = load.Concat(i < 2 ? new byte[] { 0x3A, i == 0 ? (byte)0xD1 : (byte)0xD3 } :
                    new byte[] { 0x51, 0x68, 0x94, 0, 0, 0 }).ToArray();
                int slot = CodeStart + i * SlotLength;
                var code = new List<byte>();
                if (i >= 2) code.Add(0x9C); // Display MOV/PUSH must leave flags unchanged.
                code.AddRange(load);
                code.Add(0x50); // Save EAX; the quota byte's other register bits survive.
                code.AddRange(new byte[] { 0x0F, 0xB6, i == 1 ? (byte)0xC3 : (byte)0xC1,
                    0xC1, 0xE0, shift, 0x3D, 0xFF, 0, 0, 0, 0x76, 5, 0xB8, 0xFF, 0, 0, 0,
                    0x8A, i == 1 ? (byte)0xD8 : (byte)0xC8, 0x58 });
                if (i < 2) code.AddRange(new byte[] { 0x3A, i == 0 ? (byte)0xD1 : (byte)0xD3, 0xC3 });
                else
                {
                    code.AddRange(new byte[] { 0x9D, 0x51, 0x68, 0x94, 0, 0, 0 });
                    code.AddRange(PeSectionService.NearJump(rva + (uint)slot + (uint)code.Count, (uint)(offset + original.Length)));
                }
                AddHook(ranges, offset, original, slot, code, SlotLength, i < 2, rva, raw);
            }
            return ExecutablePatchVariant.Create(id, id + " 倍", ranges.ToArray());
        }

        private static ExecutablePatchVariant UnlimitedVariant(uint rva, uint raw)
        {
            var ranges = new List<ExecutablePatchRange>();
            // Shared land/sea gates: clear the current commodity immediately, so
            // an exhausted record cannot remain blocked until the world scheduler runs.
            for (int i = 0; i < 2; i++)
            {
                int slot = CodeStart + (4 + i) * SlotLength;
                int offset = i == 0 ? 0x1B931C : 0x1B996D;
                byte sib = i == 0 ? (byte)0x06 : (byte)0x08;
                byte[] original = { 0x8A, 0x94, sib, 0x84, 0, 0, 0 };
                var code = new List<byte> { 0x9C, 0x83, i == 0 ? (byte)0xF8 : (byte)0xF9, 1, 0x72, 13,
                    0x83, i == 0 ? (byte)0xF8 : (byte)0xF9, 22, 0x77, 8,
                    0xC6, 0x84, sib, 0x84, 0, 0, 0, 0, 0x9D };
                code.AddRange(original); code.Add(0xC3);
                AddHook(ranges, offset, original, slot, code, SlotLength, true, rva, raw);
            }
            // CT's scheduler hook, corrected to visit every city before its original
            // loop can return early. Clear exactly commodity 1..22, valid cities only.
            var reset = new List<byte> { 0x9C, 0x60, 0xBF, 0xC0, 0xBA, 0x8F, 0, 0xB9, 22, 0, 0, 0 };
            int loop = reset.Count;
            reset.AddRange(new byte[] { 0x80, 0x3F, 0, 0x74, 0 });
            int skip = reset.Count - 1;
            for (int j = 0; j < 5; j++)
                reset.AddRange(new byte[] { 0xC7, 0x87 }.Concat(BitConverter.GetBytes(0x85 + j * 4)).Concat(new byte[4]));
            reset.AddRange(new byte[] { 0x66, 0xC7, 0x87, 0x99, 0, 0, 0, 0, 0 });
            int next = reset.Count;
            reset[skip] = checked((byte)(next - skip - 1));
            reset.AddRange(new byte[] { 0x81, 0xC7, 0x3C, 2, 0, 0, 0xE2 });
            reset.Add(unchecked((byte)(sbyte)(loop - reset.Count - 1)));
            reset.AddRange(new byte[] { 0x61, 0x9D, 0x80, 0x3E, 0, 0x0F, 0x84 });
            reset.AddRange(BitConverter.GetBytes(unchecked((int)(0x1BA206 - (rva + (uint)ResetSlot + (uint)reset.Count + 4)))));
            reset.AddRange(PeSectionService.NearJump(rva + (uint)ResetSlot + (uint)reset.Count, 0x1BA026));
            AddHook(ranges, 0x1BA01D, new byte[] { 0x80, 0x3E, 0, 0x0F, 0x84, 0xE0, 1, 0, 0 },
                ResetSlot, reset, 0xA0, false, rva, raw);
            return ExecutablePatchVariant.Create("enabled", "启用（实验）", ranges.ToArray());
        }

        private static void AddHook(List<ExecutablePatchRange> ranges, int offset, byte[] original,
            int slot, List<byte> code, int length, bool call, uint rva, uint raw)
        {
            if (code.Count > length) throw new InvalidOperationException("年度贸易代码超出已登记区域。");
            byte[] transfer = call ? PeSectionService.NearCall((uint)offset, rva + (uint)slot) :
                PeSectionService.NearJump((uint)offset, rva + (uint)slot);
            ranges.Add(ExecutablePatchRange.Create(offset, original,
                transfer.Concat(Enumerable.Repeat((byte)0x90, original.Length - transfer.Length)).ToArray()));
            ranges.Add(ExecutablePatchRange.Create(checked((int)raw + slot), new byte[length],
                code.Concat(Enumerable.Repeat((byte)0x90, length - code.Count)).ToArray()));
        }
    }
}
