using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ZeusTweaker
{
    // Shared animation contract: deterministic file transforms only. The game
    // payload is data; this application never executes those machine bytes.
    internal static class AnimationTimingSection
    {
        internal const uint CodeRva = 0x01C00000;
        internal const uint StateRva = 0x01C01000;
        internal const uint StateSize = 0x00400000;
        internal const string CodeName = ".zanm01";
        internal const string StateName = ".zaclk01";
        internal const string PaddingName = ".zapad01";
        private const int PageSize = 0x1000;
        private const int MetadataOffset = 0x800;
        private static readonly byte[] code = Hex(AnimationTimingData.CodeHex);
        internal sealed class Hook
        {
            internal int Offset;
            internal byte[] Before, After;
            internal Hook(int offset, string before, string after)
            { Offset = offset; Before = Hex(before); After = Hex(after); }
        }

        internal static bool Has(byte[] data)
        {
            PeImageInfo pe = PeSectionService.Parse(data);
            return pe.Sections.Any(s => s.Name == CodeName || s.Name == StateName || s.Name == PaddingName);
        }

        internal static byte[] StripIfPresent(byte[] data)
        { return Has(data) ? Strip(data) : (byte[])data.Clone(); }

        internal static byte[] TransformBasePreservingAttachedLayer(byte[] data, Func<byte[], byte[]> transform)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (transform == null) throw new ArgumentNullException("transform");

            if (!Has(data)) return transform((byte[])data.Clone());

            // Container resize/migration changes SizeOfImage. Strip all animation
            // sections as one validated unit, transform the underlying image, then
            // rebuild the gap from its new end while keeping the animation RVAs fixed.
            byte[] stripped = Strip(data);
            byte[] transformed = transform(stripped);
            if (transformed == null) throw new InvalidDataException("容器迁移没有生成有效的基础映像。");
            return Attach(transformed);
        }

        internal static byte[] Attach(byte[] data)
        { return AttachLayout(data, true); }

        private static byte[] AttachLayout(byte[] data, bool fillGap)
        {
            PeImageInfo pe = PeSectionService.Parse(data);
            ValidateFixedImage(data, pe);
            if (Has(data)) throw new InvalidDataException("动画区域已存在；须先核验并剥离。");
            foreach (int site in AnimationTimingData.SlowSites)
                if (site >= data.Length || data[site] != 0)
                    throw new InvalidDataException("组合动画缺少登记的 70 位点慢动画修复。");
            int header = checked(pe.SectionTableOffset + pe.NumberOfSections * 40);
            uint gap = fillGap && pe.SizeOfImage < CodeRva ? CodeRva - pe.SizeOfImage : 0;
            int added = gap > 0 ? 3 : 2;
            int headerBytes = added * 40;
            if (data.Length % PageSize != 0 || pe.NumberOfSections + added > 32 || header + headerBytes > pe.SizeOfHeaders ||
                header + headerBytes > data.Length || data.Skip(header).Take(headerBytes).Any(b => b != 0))
                throw new InvalidDataException("动画区域缺少 PE 头部或对齐空间。");
            uint baseImageEnd = pe.Sections.Max(s => checked(s.VirtualAddress + Math.Max(s.VirtualSize, s.SizeOfRawData)));
            uint expectedImageSize = checked((baseImageEnd + PageSize - 1) / PageSize * PageSize);
            if (pe.SizeOfImage != expectedImageSize ||
                pe.Sections.Max(s => checked(s.PointerToRawData + s.SizeOfRawData)) != data.Length ||
                pe.SizeOfImage > CodeRva || pe.Sections.Any(s => checked(s.VirtualAddress + Math.Max(s.VirtualSize, s.SizeOfRawData)) > CodeRva))
                throw new InvalidDataException("动画地址与现有节重叠，或存在未知尾部数据。");
            int optional = pe.PeOffset + 24;
            uint oldCode = U32(data, optional + 4), oldBss = U32(data, optional + 12);
            byte[] output = new byte[checked(data.Length + PageSize)];
            Buffer.BlockCopy(data, 0, output, 0, data.Length);
            foreach (Hook h in AnimationTimingData.Hooks)
            {
                if (!Matches(data, h.Offset, h.Before)) throw new InvalidDataException("动画原钩子字节不符。");
                Buffer.BlockCopy(h.After, 0, output, h.Offset, h.After.Length);
            }
            byte[] headers = Headers((uint)data.Length, gap > 0 ? (uint?)pe.SizeOfImage : null);
            Buffer.BlockCopy(headers, 0, output, header, headers.Length);
            Write16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections + added)));
            Write32(output, optional + 56, StateRva + StateSize);
            Write32(output, optional + 4, checked(oldCode + PageSize));
            Write32(output, optional + 12, checked(oldBss + StateSize + gap));
            Buffer.BlockCopy(code, 0, output, data.Length, code.Length);
            int meta = checked(data.Length + MetadataOffset);
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("ZANM0001"), 0, output, meta, 8);
            Write32(output, meta + 8, pe.SizeOfImage);
            Write32(output, meta + 12, oldCode);
            Write32(output, meta + 16, oldBss);
            Write32(output, meta + 20, (uint)data.Length);
            return output;
        }

        internal static byte[] Strip(byte[] data)
        {
            PeImageInfo pe = PeSectionService.Parse(data);
            ValidateFixedImage(data, pe);
            if (pe.Sections.Count < 3 || pe.Sections[pe.Sections.Count - 2].Name != CodeName ||
                pe.Sections[pe.Sections.Count - 1].Name != StateName ||
                pe.Sections.Count(s => s.Name == CodeName) != 1 || pe.Sections.Count(s => s.Name == StateName) != 1)
                throw new InvalidDataException("动画代码和状态节必须完整且位于最后。");
            bool padded = pe.Sections.Any(s => s.Name == PaddingName);
            if (padded && (pe.Sections.Count(s => s.Name == PaddingName) != 1 || pe.Sections[pe.Sections.Count - 3].Name != PaddingName))
                throw new InvalidDataException("动画零填充节必须唯一且紧邻代码节。");
            int added = padded ? 3 : 2;
            int raw = checked((int)pe.Sections[pe.Sections.Count - 2].PointerToRawData);
            int header = checked(pe.SectionTableOffset + (pe.NumberOfSections - added) * 40);
            if (raw < header + added * 40 || raw % PageSize != 0 || data.Length != checked(raw + PageSize))
                throw new InvalidDataException("动画节表、权限、长度或 overlay 不符。");
            int meta = checked(raw + MetadataOffset);
            if (!Matches(data, meta, Encoding.ASCII.GetBytes("ZANM0001")) || U32(data, meta + 20) != raw)
                throw new InvalidDataException("动画恢复描述不符。");
            if (!Matches(data, header, Headers((uint)raw, padded ? (uint?)U32(data, meta + 8) : null)))
                throw new InvalidDataException("动画节表权限、地址或零填充范围不符。");
            byte[] output = new byte[raw];
            Buffer.BlockCopy(data, 0, output, 0, raw);
            Write16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections - added)));
            int optional = pe.PeOffset + 24;
            Write32(output, optional + 56, U32(data, meta + 8));
            Write32(output, optional + 4, U32(data, meta + 12));
            Write32(output, optional + 12, U32(data, meta + 16));
            Array.Clear(output, header, added * 40);
            foreach (Hook h in AnimationTimingData.Hooks)
            {
                if (!Matches(data, h.Offset, h.After)) throw new InvalidDataException("动画钩子存在未知或部分修改。");
                Buffer.BlockCopy(h.Before, 0, output, h.Offset, h.Before.Length);
            }
            // Legacy unpadded files are validated against their exact old layout.
            // Public rebuilds always add the missing zero-filled image range.
            if (!AttachLayout(output, padded).SequenceEqual(data))
                throw new InvalidDataException("动画代码、填充、恢复描述或 PE 汇总字段含未知修改。");
            return output;
        }

        private static void ValidateFixedImage(byte[] data, PeImageInfo pe)
        {
            int optional = pe.PeOffset + 24;
            if (pe.ImageBase != 0x400000 || pe.FileAlignment != PageSize || pe.SectionAlignment != PageSize ||
                BitConverter.ToUInt16(data, pe.PeOffset + 4) != 0x14C || BitConverter.ToUInt16(data, optional) != 0x10B ||
                (BitConverter.ToUInt16(data, pe.PeOffset + 22) & 1) == 0 ||
                (BitConverter.ToUInt16(data, optional + 70) & 0x40) != 0)
                throw new InvalidDataException("动画仅支持登记的固定基址 PE32 布局。");
        }

        private static byte[] Headers(uint raw, uint? gapStart)
        {
            int offset = gapStart.HasValue ? 40 : 0;
            byte[] result = new byte[80 + offset];
            if (gapStart.HasValue)
            {
                if (gapStart.Value >= CodeRva || gapStart.Value % PageSize != 0)
                    throw new InvalidDataException("动画零填充范围无效。");
                Section(result, 0, PaddingName, CodeRva - gapStart.Value, gapStart.Value, 0, 0, 0xC0000080);
            }
            Section(result, offset, CodeName, PageSize, CodeRva, PageSize, raw, 0x60000020);
            Section(result, offset + 40, StateName, StateSize, StateRva, 0, 0, 0xC0000080);
            return result;
        }
        private static void Section(byte[] b, int at, string name, uint size, uint rva, uint rawSize, uint raw, uint flags)
        {
            byte[] n = Encoding.ASCII.GetBytes(name);
            Buffer.BlockCopy(n, 0, b, at, n.Length);
            Write32(b, at + 8, size); Write32(b, at + 12, rva); Write32(b, at + 16, rawSize);
            Write32(b, at + 20, raw); Write32(b, at + 36, flags);
        }
        private static bool Matches(byte[] b, int at, byte[] expected)
        {
            if (at < 0 || at > b.Length - expected.Length) return false;
            for (int i = 0; i < expected.Length; i++) if (b[at + i] != expected[i]) return false;
            return true;
        }
        private static uint U32(byte[] b, int at) { return BitConverter.ToUInt32(b, at); }
        private static void Write32(byte[] b, int at, uint n) { Buffer.BlockCopy(BitConverter.GetBytes(n), 0, b, at, 4); }
        private static void Write16(byte[] b, int at, ushort n) { Buffer.BlockCopy(BitConverter.GetBytes(n), 0, b, at, 2); }
        private static byte[] Hex(string s)
        { return s.Split(' ').Select(v => Convert.ToByte(v, 16)).ToArray(); }
    }
}
