using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;

namespace ZeusTweaker
{
    // Exact T202 published bytes and operand maps, for recognition/restoration
    // only. No instruction emitter or market activation recipe remains here.
    internal static class FrozenMarketRecovery
    {
        internal const string ResourceName = "ZeusTweaker.retired-market-recovery.json.gz";
        private static readonly Root data = Load();

        public sealed class Root
        {
            public Dictionary<string, FamilyData> families { get; set; }
            public Dictionary<string, MapData> logistics_maps { get; set; }
        }
        public sealed class FamilyData
        {
            public FeatureData[] features { get; set; }
            public VariantData[] walker_history { get; set; }
            public VariantData[] stock_without_cargo { get; set; }
            public RangeData[] walker_frame_original { get; set; }
            public SelectionData[] walker_selection { get; set; }
            public SelectionData[] supply_shapes { get; set; }
            public ShapeData[] walker_core { get; set; }
            public ShapeData[] walker_assistant { get; set; }
            public ShapeData[] walker_frame { get; set; }
            internal ExecutablePatchDefinition[] Definitions;
            internal ExecutablePatchVariant[] WalkerHistory, StockWithoutCargo, Selection;
            internal ExecutablePatchRange[] FrameOriginal;
        }
        public sealed class FeatureData
        {
            public string id { get; set; }
            public string name { get; set; }
            public VariantData original { get; set; }
            public VariantData[] history { get; set; }
        }
        public sealed class VariantData
        {
            public string id { get; set; }
            public string name { get; set; }
            public RangeData[] ranges { get; set; }
            internal ExecutablePatchVariant Variant()
            { return ExecutablePatchVariant.Create(id, name, ranges.Select(x => x.Range()).ToArray()); }
        }
        public sealed class RangeData
        {
            public int offset { get; set; }
            public string original { get; set; }
            public string patched { get; set; }
            internal byte[] Bytes;
            internal ExecutablePatchRange Range()
            { return ExecutablePatchRange.Create(offset, Hex(original), Hex(patched)); }
        }
        public sealed class SelectionData
        {
            public string name { get; set; }
            public RangeData[] ranges { get; set; }
        }
        public sealed class ShapeData
        {
            public string name { get; set; }
            public string code { get; set; }
            public int start { get; set; }
            public RefData[] refs { get; set; }
            internal byte[] Bytes;
        }
        public sealed class RefData { public int offset { get; set; } public uint target { get; set; } }
        public sealed class MapData { public int[] offsets { get; set; } public uint[] targets { get; set; } }

        private static Root Load()
        {
            byte[] compressed;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
            {
                if (stream == null) throw new InvalidDataException("缺少旧市场补丁恢复数据。");
                using (var memory = new MemoryStream()) { stream.CopyTo(memory); compressed = memory.ToArray(); }
            }
            ValidateSourceArchive(compressed);
            return Materialize(RetiredMarketDataReader.LoadEmbedded());
        }

        private static Root Materialize(Root root)
        {
            foreach (FamilyData family in root.families.Values)
            {
                family.Definitions = family.features.Select(f => ExecutablePatchDefinition.CreateRecoveryOnly(
                    f.id, f.name, f.original.ranges.Select(x => x.Range()).ToArray(),
                    f.history.Select(x => x.Variant()).ToArray())).ToArray();
                family.WalkerHistory = family.walker_history.Select(x => x.Variant()).ToArray();
                family.StockWithoutCargo = family.stock_without_cargo.Select(x => x.Variant()).ToArray();
                family.Selection = family.walker_selection.Select(x => ExecutablePatchVariant.Create(
                    "enabled", x.name, x.ranges.Select(r => r.Range()).ToArray())).ToArray();
                family.FrameOriginal = family.walker_frame_original.Select(x => x.Range()).ToArray();
                foreach (ShapeData shape in family.walker_core.Concat(family.walker_assistant).Concat(family.walker_frame))
                    shape.Bytes = Hex(shape.code);
                foreach (RangeData range in family.supply_shapes.SelectMany(x => x.ranges)) range.Bytes = Hex(range.patched);
            }
            return root;
        }

        private static void ValidateSourceArchive(byte[] compressed)
        {
            if (compressed == null || compressed.Length != 448385 || ModelEditService.Sha256(compressed) !=
                "b4eaa31742220d30aeb4c07d1d6c867a8ac0b082d78f39d5cc5189bf41460cf4")
                throw new InvalidDataException("旧市场补丁恢复数据长度或SHA-256不符。");
        }

        private static FamilyData Family(GameVersionFamily family)
        {
            FamilyData value;
            if (!data.families.TryGetValue(family.ToString(), out value)) throw new ArgumentOutOfRangeException("family");
            return value;
        }
        internal static GameVersionFamily FamilyForRva(uint rva)
        {
            if (rva == PeSectionService.EngGogContainerRva) return GameVersionFamily.EngGog;
            if (rva == PeSectionService.ChineseCompactContainerRva) return GameVersionFamily.ChineseCompact;
            throw new InvalidDataException("旧市场恢复数据不接受未登记容器地址。");
        }
        internal static IEnumerable<ExecutablePatchDefinition> Definitions(GameVersionFamily family) { return Family(family).Definitions; }
        internal static ExecutablePatchVariant[] WalkerHistory(GameVersionFamily family) { return Family(family).WalkerHistory; }
        internal static ExecutablePatchRange[] FrameOriginal(GameVersionFamily family) { return Family(family).FrameOriginal; }
        internal static bool PreservesSelection(byte[] bytes, GameVersionFamily family)
        { return Family(family).Selection.Any(v => Matches(bytes, v.Ranges)); }
        internal static bool IsEarlyStockLayout(byte[] bytes, GameVersionFamily family)
        { return Family(family).StockWithoutCargo.Any(v => Matches(bytes, v.Ranges)); }
        internal static bool IsSupplyLayout(byte[] bytes, uint rva)
        { return Family(FamilyForRva(rva)).supply_shapes.Any(s => s.ranges.All(r => Matches(bytes, r.offset, r.Bytes))); }
        internal static MapData LogisticsMap(string version) { return data.logistics_maps[version]; }
        internal static byte[] WalkerShape(uint rva, string part, string name, out List<KeyValuePair<int, uint>> refs)
        {
            FamilyData family = Family(FamilyForRva(rva));
            ShapeData shape = (part == "core" ? family.walker_core : part == "assistant" ? family.walker_assistant : family.walker_frame).Single(x => x.name == name);
            refs = shape.refs.Select(x => new KeyValuePair<int, uint>(x.offset, x.target)).ToList();
            return (byte[])shape.Bytes.Clone();
        }
        private static bool Matches(byte[] bytes, IEnumerable<ExecutablePatchRange> ranges)
        { return ranges.All(r => Matches(bytes, r.FileOffset, r.PatchedBytes)); }
        private static bool Matches(byte[] bytes, int offset, byte[] expected)
        { return offset <= bytes.Length - expected.Length && Enumerable.Range(0, expected.Length).All(i => bytes[offset + i] == expected[i]); }
        private static byte[] Hex(string value)
        {
            if (value == null || (value.Length & 1) != 0)
                throw new FormatException("旧市场恢复字节必须为完整的十六进制字节对。");
            byte[] bytes = new byte[value.Length / 2];
            // Decode the hash-locked archive without allocating a substring per byte.
            // Every character is still checked; malformed input is never normalized.
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = (byte)((HexDigit(value[i * 2]) << 4) | HexDigit(value[i * 2 + 1]));
            return bytes;
        }

        private static int HexDigit(char value)
        {
            uint digit = (uint)(value - '0');
            if (digit <= 9) return (int)digit;
            digit = (uint)((value | 0x20) - 'a');
            if (digit <= 5) return (int)digit + 10;
            throw new FormatException("旧市场恢复数据含无效十六进制字符。");
        }
    }
}
