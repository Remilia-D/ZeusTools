using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal static class WorldRulePatchCatalog
    {
        internal const string CityFavorMaximumId = "city-favor-maximum";
        internal const string MapDesirabilityMaximumId = "map-desirability-maximum";

        private const int CityFavorSlot = 0x2000;
        private const int MapInitializeSlot = 0x2020;
        private const int MapContributionSlot = 0x2120;
        private const int CityFavorSetterSlot = 0x2220;
        private const int CityFavorGetterSlot = 0x22A0;
        private const int CityFavorConsumerSlot = 0x22E0;
        private const int MapSlotLength = 0x100;
        private const int MapCellCount = 228 * 228;
        private const uint MapArrayAddress = 0x00C9B4E8;
        private const uint MapWidthAddress = 0x00DA2F78;
        private const uint MapHeightAddress = 0x00DA2F7C;
        private const uint MapOriginAddress = 0x00DA2F80;

        internal static bool IsCandidateId(string id)
        {
            return id == CityFavorMaximumId || id == MapDesirabilityMaximumId;
        }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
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
            else throw new ArgumentOutOfRangeException("family");

            ExecutablePatchVariant city = CreateCityFavorVariant(containerRva, containerRaw);
            ExecutablePatchVariant map = CreateMapDesirabilityVariant(containerRva, containerRaw);
            return new[]
            {
                ExecutablePatchDefinition.CreateVariantComposite(CityFavorMaximumId,
                    "其他城邦好感度最大", false, "enabled", Original(city), city),
                ExecutablePatchDefinition.CreateVariantComposite(MapDesirabilityMaximumId,
                    "最大吸引力", false, "enabled", Original(map), map)
            };
        }

        private static ExecutablePatchVariant CreateCityFavorVariant(uint containerRva, uint containerRaw)
        {
            var ranges = new List<ExecutablePatchRange>();
            AddCityFavorHook(ranges, 0x2D850, new byte[] { 0x8B, 0x81, 0x64, 0x01, 0x00, 0x00 },
                CityFavorSlot, BuildCityFavorNaturalCode(containerRva + CityFavorSlot), 0x20,
                containerRva, containerRaw);

            // This shared additive setter is called by diplomacy and request
            // outcomes. It owns the DWORD clamp; active records are pinned here
            // immediately rather than waiting for the periodic scheduler.
            AddCityFavorHook(ranges, 0x2CED0,
                new byte[] { 0x8B, 0x44, 0x24, 0x04, 0x8B, 0x91, 0x64, 0x01, 0x00, 0x00 },
                CityFavorSetterSlot, BuildCityFavorSetterCode(containerRva + CityFavorSetterSlot), 0x80,
                containerRva, containerRaw);

            // The map-property getter and its favor-consumption branch both
            // retain the original lookup/classification after enforcing the
            // stored field for initialized records.
            AddCityFavorHook(ranges, 0x2D8A0,
                new byte[] { 0x8B, 0x81, 0x68, 0x01, 0x00, 0x00 },
                CityFavorGetterSlot, BuildCityFavorGetterCode(containerRva + CityFavorGetterSlot), 0x40,
                containerRva, containerRaw);
            AddCityFavorHook(ranges, 0x2D8FD,
                new byte[] { 0x8B, 0x81, 0x64, 0x01, 0x00, 0x00 },
                CityFavorConsumerSlot, BuildCityFavorConsumerCode(containerRva + CityFavorConsumerSlot), 0x40,
                containerRva, containerRaw);
            return ExecutablePatchVariant.Create("enabled", "已启用", ranges.ToArray());
        }

        private static byte[] BuildCityFavorNaturalCode(uint codeRva)
        {
            var code = new CodeBuilder();
            code.Add(0xC7, 0x81, 0x64, 0x01, 0x00, 0x00, 0x64, 0x00, 0x00, 0x00);
            code.Add(0xB8, 0x64, 0x00, 0x00, 0x00, 0xC3);
            return code.Finish(codeRva);
        }

        private static byte[] BuildCityFavorSetterCode(uint codeRva)
        {
            var code = new CodeBuilder();
            code.Add(0x80, 0x39, 0x00); // cmp byte ptr [ecx],0; empty/non-city slots retain original behavior.
            code.Jcc(0x4, "original");
            code.Add(0xC7, 0x81, 0x64, 0x01, 0x00, 0x00, 0x64, 0x00, 0x00, 0x00);
            code.Add(0xBA, 0x64, 0x00, 0x00, 0x00, 0xB8, 0x64, 0x00, 0x00, 0x00);
            code.Add(0x83, 0xF8, 0x64); // Match the original successful upper-clamp flags.
            code.Add(0xC2, 0x04, 0x00);
            code.Mark("original");
            code.Add(0x8B, 0x44, 0x24, 0x04, 0x8B, 0x91, 0x64, 0x01, 0x00, 0x00,
                0x03, 0xD0, 0x89, 0x91, 0x64, 0x01, 0x00, 0x00, 0x8B, 0xC2);
            code.Jcc(0x9, "positive");
            code.Add(0xC7, 0x81, 0x64, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0xC2, 0x04, 0x00);
            code.Mark("positive");
            code.Add(0x83, 0xF8, 0x64);
            code.Jcc(0xE, "return");
            code.Add(0xC7, 0x81, 0x64, 0x01, 0x00, 0x00, 0x64, 0x00, 0x00, 0x00);
            code.Mark("return");
            code.Add(0xC2, 0x04, 0x00);
            return code.Finish(codeRva);
        }

        private static byte[] BuildCityFavorGetterCode(uint codeRva)
        {
            var code = new CodeBuilder();
            code.Add(0x80, 0x39, 0x00); code.Jcc(0x4, "lookup");
            code.Add(0xC7, 0x81, 0x64, 0x01, 0x00, 0x00, 0x64, 0x00, 0x00, 0x00);
            code.Mark("lookup");
            code.Add(0x8B, 0x81, 0x68, 0x01, 0x00, 0x00);
            code.JmpRva(0x2D8A6);
            return code.Finish(codeRva);
        }

        private static byte[] BuildCityFavorConsumerCode(uint codeRva)
        {
            var code = new CodeBuilder();
            code.Add(0x80, 0x39, 0x00); code.Jcc(0x4, "lookup");
            code.Add(0xC7, 0x81, 0x64, 0x01, 0x00, 0x00, 0x64, 0x00, 0x00, 0x00);
            code.Add(0xB8, 0x64, 0x00, 0x00, 0x00);
            code.JmpRva(0x2D903);
            code.Mark("lookup");
            code.Add(0x8B, 0x81, 0x64, 0x01, 0x00, 0x00);
            code.JmpRva(0x2D903);
            return code.Finish(codeRva);
        }

        private static void AddCityFavorHook(List<ExecutablePatchRange> ranges, int offset,
            byte[] original, int slot, byte[] code, int slotLength, uint containerRva, uint containerRaw)
        {
            if (code.Length > slotLength) throw new InvalidOperationException("城邦好感 cave 超出登记区域。");
            ranges.Add(ExecutablePatchRange.Create(offset, original,
                PeSectionService.NearJump((uint)offset, containerRva + (uint)slot)
                    .Concat(Enumerable.Repeat((byte)0x90, original.Length - 5)).ToArray()));
            ranges.Add(Cave(containerRaw, slot, slotLength, code));
        }

        private static ExecutablePatchVariant CreateMapDesirabilityVariant(uint containerRva, uint containerRaw)
        {
            var ranges = new List<ExecutablePatchRange>();

            byte[] initializeOriginal = { 0x8B, 0x0D, 0xF8, 0xEB, 0x91, 0x00 };
            var initialize = BuildMapInitializeCode(containerRva + MapInitializeSlot);
            ranges.Add(ExecutablePatchRange.Create(0x93842, initializeOriginal,
                PeSectionService.NearJump(0x93842, containerRva + MapInitializeSlot)
                    .Concat(Enumerable.Repeat((byte)0x90, initializeOriginal.Length - 5)).ToArray()));
            ranges.Add(Cave(containerRaw, MapInitializeSlot, MapSlotLength, initialize));

            byte[] contributionOriginal = new byte[0x2F];
            contributionOriginal[0] = 0x0F;
            contributionOriginal[1] = 0xBE;
            contributionOriginal[2] = 0x84;
            contributionOriginal[3] = 0x0E;
            Buffer.BlockCopy(new byte[] { 0xE8, 0xB4, 0xC9, 0x00 }, 0, contributionOriginal, 4, 4);
            Buffer.BlockCopy(new byte[] { 0x03, 0xC3, 0x83, 0xF8, 0x64, 0x7E, 0x0A,
                0xC6, 0x84, 0x0E, 0xE8, 0xB4, 0xC9, 0x00, 0x64, 0xEB, 0x16,
                0x83, 0xF8, 0x9C, 0x7D, 0x0A, 0xC6, 0x84, 0x0E, 0xE8, 0xB4, 0xC9,
                0x00, 0x9C, 0xEB, 0x07, 0x88, 0x84, 0x0E, 0xE8, 0xB4, 0xC9, 0x00 },
                0, contributionOriginal, 8, 39);
            if (contributionOriginal.Length != 0x2F)
                throw new InvalidOperationException("地图贡献 writer 原字节长度登记错误。");
            var contribution = BuildMapContributionCode(containerRva + MapContributionSlot);
            ranges.Add(ExecutablePatchRange.Create(0x93760, contributionOriginal,
                PeSectionService.NearCall(0x93760, containerRva + MapContributionSlot)
                    .Concat(Enumerable.Repeat((byte)0x90, contributionOriginal.Length - 5)).ToArray()));
            ranges.Add(Cave(containerRaw, MapContributionSlot, MapSlotLength, contribution));

            // The fast local-update path currently admits the one-cell influence
            // margin (-1 through width/height). Force edge-touching updates through
            // its per-cell slow path and make that path use the real half-open map.
            ranges.Add(Byte(0xA4C87, 0xFF, 0x00));
            ranges.Add(Byte(0xA4C95, 0xFF, 0x00));
            ranges.Add(Bytes(0xA4CA3, new byte[] { 0x7E, 0x05 }, new byte[] { 0x7C, 0x05 }));
            ranges.Add(Bytes(0xA4CB0, new byte[] { 0x7E, 0x05 }, new byte[] { 0x7C, 0x05 }));
            ranges.Add(Byte(0xA52AA, 0xFF, 0x00));
            ranges.Add(Byte(0xA52BB, 0xFF, 0x00));
            ranges.Add(Bytes(0xA52CA, new byte[] { 0x7E, 0x06 }, new byte[] { 0x7C, 0x06 }));
            ranges.Add(Byte(0xA52DD, 0x9F, 0x9D));

            // Local writer A: both clamp branches and the in-range update store 100.
            ranges.Add(Byte(0xA4DC4, 0x9C, 0x64));
            ranges.Add(Bytes(0xA4DC7, new byte[] { 0x02, 0xCB }, new byte[] { 0xB1, 0x64 }));
            // Local writer B has the same three outcomes, with its additive case
            // occupying four bytes before the common store.
            ranges.Add(Byte(0xA4E33, 0x9C, 0x64));
            ranges.Add(Bytes(0xA4E36, new byte[] { 0x02, 0x44, 0x24, 0x24 },
                new byte[] { 0xB0, 0x64, 0x90, 0x90 }));

            return ExecutablePatchVariant.Create("enabled", "已启用", ranges.ToArray());
        }

        private static byte[] BuildMapInitializeCode(uint codeRva)
        {
            var code = new CodeBuilder();
            code.Add(0x9C, 0x60); // pushfd / pushad; resume the original frame unchanged.
            code.Add(0x8B, 0x2D); code.Add(BitConverter.GetBytes(MapWidthAddress)); // ebp = width
            code.Add(0x85, 0xED); code.Jcc(0xE, "done");
            code.Add(0x81, 0xFD, 0xE4, 0x00, 0x00, 0x00); code.Jcc(0xF, "done");
            code.Add(0x8B, 0x1D); code.Add(BitConverter.GetBytes(MapHeightAddress)); // ebx = height
            code.Add(0x85, 0xDB); code.Jcc(0xE, "done");
            code.Add(0x81, 0xFB, 0xE4, 0x00, 0x00, 0x00); code.Jcc(0xF, "done");
            code.Add(0x8B, 0x3D); code.Add(BitConverter.GetBytes(MapOriginAddress)); // edi = origin index
            code.Add(0x33, 0xF6); // esi = y = 0
            code.Mark("row");
            code.Add(0x3B, 0xF3); code.Jcc(0xD, "done");
            code.Add(0x69, 0xC6, 0xE4, 0x00, 0x00, 0x00); // eax = y * 228
            code.Add(0x03, 0xC7); // eax += origin
            code.Add(0x33, 0xD2); // edx = x = 0
            code.Mark("column");
            code.Add(0x3B, 0xD5); code.Jcc(0xD, "next-row");
            code.Add(0x8D, 0x0C, 0x10); // ecx = origin + y*228 + x
            code.Add(0x85, 0xC9); code.Jcc(0x8, "next-column");
            code.Add(0x81, 0xF9); code.Add(BitConverter.GetBytes(MapCellCount)); code.Jcc(0x3, "next-column");
            code.Add(0xC6, 0x81); code.Add(BitConverter.GetBytes(MapArrayAddress)); code.Add(0x64);
            code.Mark("next-column");
            code.Add(0x42); code.Jmp("column");
            code.Mark("next-row");
            code.Add(0x46); code.Jmp("row");
            code.Mark("done");
            code.Add(0x61, 0x9D); // popad / popfd
            code.Add(0x8B, 0x0D); code.Add(BitConverter.GetBytes(0x0091EBF8)); // replay displaced MOV ECX,[91EBF8]
            code.JmpRva(0x93848);
            return code.Finish(codeRva);
        }

        private static byte[] BuildMapContributionCode(uint codeRva)
        {
            var code = new CodeBuilder();
            code.Add(0x9C, 0x60); // Preserve the loop's live registers and flags.
            code.Add(0x8D, 0x04, 0x0E); // eax = row offset + column
            code.Add(0x85, 0xC0); code.Jcc(0x8, "done");
            code.Add(0x3D); code.Add(BitConverter.GetBytes(MapCellCount)); code.Jcc(0x3, "done");
            code.Add(0x85, 0xC9); code.Jcc(0x8, "original");
            code.Add(0x3B, 0x0D); code.Add(BitConverter.GetBytes(MapWidthAddress)); code.Jcc(0xD, "original");
            code.Add(0x85, 0xD2); code.Jcc(0x8, "original");
            code.Add(0x3B, 0x15); code.Add(BitConverter.GetBytes(MapHeightAddress)); code.Jcc(0xD, "original");
            code.Add(0xC6, 0x80); code.Add(BitConverter.GetBytes(MapArrayAddress)); code.Add(0x64);
            code.Jmp("done");
            code.Mark("original");
            code.Add(0x0F, 0xBE, 0x84, 0x0E); code.Add(BitConverter.GetBytes(MapArrayAddress));
            code.Add(0x03, 0xC3);
            code.Add(0x83, 0xF8, 0x64); code.Jcc(0xE, "lower");
            code.Add(0xC6, 0x84, 0x0E); code.Add(BitConverter.GetBytes(MapArrayAddress)); code.Add(0x64);
            code.Jmp("done");
            code.Mark("lower");
            code.Add(0x83, 0xF8, 0x9C); code.Jcc(0xD, "store");
            code.Add(0xC6, 0x84, 0x0E); code.Add(BitConverter.GetBytes(MapArrayAddress)); code.Add(0x9C);
            code.Jmp("done");
            code.Mark("store");
            code.Add(0x88, 0x84, 0x0E); code.Add(BitConverter.GetBytes(MapArrayAddress));
            code.Mark("done");
            code.Add(0x61, 0x9D, 0xC3); // popad / popfd / ret
            return code.Finish(codeRva);
        }

        private static ExecutablePatchRange Cave(uint rawBase, int slot, int length, IList<byte> code)
        {
            if (code.Count > length) throw new InvalidOperationException("World rule 代码超出登记 cave。");
            return ExecutablePatchRange.Create(checked((int)rawBase + slot), new byte[length],
                code.Concat(Enumerable.Repeat((byte)0x90, length - code.Count)).ToArray());
        }

        private static ExecutablePatchRange Byte(int offset, byte original, byte patched)
        { return Bytes(offset, new[] { original }, new[] { patched }); }

        private static ExecutablePatchRange Bytes(int offset, byte[] original, byte[] patched)
        { return ExecutablePatchRange.Create(offset, original, patched); }

        private static ExecutablePatchVariant Original(ExecutablePatchVariant variant)
        {
            return ExecutablePatchVariant.Create("original", "原版", variant.Ranges.Select(range =>
                ExecutablePatchRange.Create(range.FileOffset, range.OriginalBytes, range.OriginalBytes)).ToArray());
        }

        private sealed class CodeBuilder
        {
            private sealed class Fixup
            {
                internal int Offset;
                internal string Label;
                internal uint TargetRva;
            }

            private readonly List<byte> bytes = new List<byte>();
            private readonly Dictionary<string, int> labels = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly List<Fixup> fixups = new List<Fixup>();

            internal void Add(params byte[] values) { bytes.AddRange(values); }
            internal void Mark(string label) { labels.Add(label, bytes.Count); }

            internal void Jcc(byte condition, string label)
            {
                Add(0x0F, (byte)(0x80 + condition));
                Relative(label);
            }

            internal void Jmp(string label)
            {
                Add(0xE9);
                Relative(label);
            }

            internal void JmpRva(uint targetRva)
            {
                Add(0xE9);
                fixups.Add(new Fixup { Offset = bytes.Count, TargetRva = targetRva });
                Add(0, 0, 0, 0);
            }

            private void Relative(string label)
            {
                fixups.Add(new Fixup { Offset = bytes.Count, Label = label });
                Add(0, 0, 0, 0);
            }

            internal byte[] Finish(uint codeRva)
            {
                foreach (Fixup fixup in fixups)
                {
                    int targetOffset;
                    if (fixup.Label != null)
                    {
                        if (!labels.TryGetValue(fixup.Label, out targetOffset))
                            throw new InvalidOperationException("World rule cave 缺少标签 " + fixup.Label + "。");
                        targetOffset = checked((int)(codeRva + (uint)targetOffset));
                    }
                    else targetOffset = checked((int)fixup.TargetRva);
                    int next = checked((int)(codeRva + (uint)fixup.Offset + 4));
                    int displacement = checked(targetOffset - next);
                    byte[] encoded = BitConverter.GetBytes(displacement);
                    for (int i = 0; i < 4; i++) bytes[fixup.Offset + i] = encoded[i];
                }
                return bytes.ToArray();
            }
        }
    }
}
