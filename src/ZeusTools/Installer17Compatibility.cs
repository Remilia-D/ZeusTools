using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ZeusTweaker
{
    internal static partial class ExecutableCompatibilityLayers
    {
        private static Dictionary<string, object> freeze17, full4k17, read17, readTemplate17;
        private const string ReadCodeName = ".zadr02", ReadStateName = ".zadrst";

        internal static IEnumerable<ExecutableRegion> Installer17Regions()
        {
            foreach (var family in new[] { GameVersionFamily.EngGog, GameVersionFamily.ChineseCompact })
            {
                var entries = ReadArray(Full4k17(), "regions").Concat(ReadArray(Read17(), "hooks"))
                    .Select(x => AsObject(x, "汉化1.7区域")).Concat(new[] { Freeze17() });
                foreach (var r in entries)
                {
                    uint rva = ReadUInt(r, "va") - ImageBase; byte[] b = Hex(ReadString(r, "before"));
                    yield return new ExecutableRegion(family + "-installer17-" + rva.ToString("X"),
                        "installer17-preserved", ExecutableRegionOwner.ChineseLocalization, ExecutableRegionType.Hook,
                        family, rva, rva, b.Length, b, "汉化1.7自有区域，严格剥离/重建并保留");
                }
            }
        }

        private static Dictionary<string, object> Freeze17()
        {
            if (freeze17 == null) freeze17 = LoadContract(Installer17ContractData.FreezeBase64,
                Installer17ContractData.FreezeSha256, "动画静止修复");
            return freeze17;
        }
        private static Dictionary<string, object> Full4k17()
        {
            if (full4k17 == null) full4k17 = LoadContract(Installer17ContractData.Full4kBase64,
                Installer17ContractData.Full4kSha256, "完整4K");
            return full4k17;
        }
        private static Dictionary<string, object> Read17()
        {
            if (read17 == null)
            {
                var c = LoadContract(Installer17ContractData.AdventureReadBase64,
                    Installer17ContractData.AdventureReadSha256, "冒险读取v2");
                if (ReadInt(c, "schema") != 2 || ReadString(c, "feature") != "custom-adventure-read-fix-v2" ||
                    ReadInt(c, "limit") != 1000 || ReadArray(c, "hooks").Length != 19 || ReadInt(c, "state_bytes") != 4420)
                    throw new InvalidDataException("冒险读取v2契约结构不符。");
                read17 = c;
            }
            return read17;
        }

        private static byte[] StripAnimationFreeze(byte[] input, out bool enabled)
        {
            var c = Freeze17(); var pe = ParseContractPe(input, "动画静止修复");
            byte[] before = Hex(ReadString(c, "before")), after = Hex(ReadString(c, "after"));
            int pos = OffsetForVa(pe.Sections, ReadUInt(c, "va"), before.Length, "动画静止修复");
            enabled = Matches(input, pos, after);
            if (!enabled && !Matches(input, pos, before)) throw new InvalidDataException("动画静止修复含未知或部分修改。");
            byte[] output = (byte[])input.Clone(); Buffer.BlockCopy(before, 0, output, pos, before.Length);
            byte[] context = Hex(ReadString(c, "context_hex"));
            int at = OffsetForVa(pe.Sections, ReadUInt(c, "context_va"), context.Length, "动画计时上下文");
            if (!Matches(output, at, context)) throw new InvalidDataException("动画计时上下文含未知修改。");
            return output;
        }
        private static bool HasAnimationFreeze(byte[] input)
        { bool enabled; StripAnimationFreeze(input, out enabled); return enabled; }
        private static byte[] AttachAnimationFreeze(byte[] input)
        {
            bool enabled; byte[] output = StripAnimationFreeze(input, out enabled); var c = Freeze17();
            byte[] after = Hex(ReadString(c, "after"));
            int at = OffsetForVa(ParseContractPe(output, "动画静止修复").Sections, ReadUInt(c, "va"), after.Length, "动画静止修复");
            Buffer.BlockCopy(after, 0, output, at, after.Length); return output;
        }

        private static byte[] StripFull4k(byte[] input, out bool enabled)
        {
            var c = Full4k17(); var pe = ParseContractPe(input, "完整4K");
            var rows = ReadArray(c, "regions").Select(x => AsObject(x, "完整4K区域")).ToArray();
            bool[] matches = rows.Select(r => { byte[] b = Hex(ReadString(r, "after")); return Matches(input,
                OffsetForVa(pe.Sections, ReadUInt(r, "va"), b.Length, "完整4K区域"), b); }).ToArray();
            enabled = matches.Any(x => x); if (!enabled) return (byte[])input.Clone();
            if (!matches.All(x => x)) throw new InvalidDataException("完整4K区域不完整或已损坏。");
            CheckFull4kGuards(input, pe, c);
            byte[] output = (byte[])input.Clone();
            foreach (var r in rows)
            {
                byte[] b = Hex(ReadString(r, "before")); int at = OffsetForVa(pe.Sections, ReadUInt(r, "va"), b.Length, "完整4K区域");
                Buffer.BlockCopy(b, 0, output, at, b.Length);
            }
            return output;
        }
        private static bool HasFull4k(byte[] input)
        { bool enabled; StripFull4k(input, out enabled); return enabled; }
        private static void CheckFull4kGuards(byte[] input, PeImageInfo pe, Dictionary<string, object> c)
        {
            foreach (object item in ReadArray(c, "guards"))
            {
                var r = AsObject(item, "完整4K分辨率"); byte[] b = Hex(ReadString(r, "bytes"));
                if (!Matches(input, OffsetForVa(pe.Sections, ReadUInt(r, "va"), b.Length, "完整4K分辨率"), b))
                    throw new InvalidDataException("完整4K与屏幕分辨率参数不一致。");
            }
        }
        private static byte[] AttachFull4k(byte[] input)
        {
            bool enabled; byte[] output = StripFull4k(input, out enabled); var c = Full4k17(); var pe = ParseContractPe(output, "完整4K");
            CheckFull4kGuards(output, pe, c);
            foreach (object item in ReadArray(c, "regions"))
            {
                var r = AsObject(item, "完整4K区域"); byte[] b = Hex(ReadString(r, "before")), after = Hex(ReadString(r, "after"));
                int at = OffsetForVa(pe.Sections, ReadUInt(r, "va"), b.Length, "完整4K区域");
                if (!Matches(output, at, b)) throw new InvalidDataException("完整4K原区域含未知修改。");
                Buffer.BlockCopy(after, 0, output, at, after.Length);
            }
            return output;
        }

        internal static int CustomAdventureRevision(byte[] input)
        {
            if (HasSection(input, ReadCodeName) || HasSection(input, ReadStateName)) return 2;
            return HasSection(input, AdventureCodeName) || HasSection(input, AdventureStateName) ? 1 : 0;
        }
        internal static byte[] AttachCustomAdventure(byte[] input, int revision)
        {
            if (revision == 1) return AttachCustomAdventure(input);
            if (revision == 2) return AttachAdventureRead(input);
            throw new InvalidDataException("未知冒险修复版本。");
        }
        private static byte[] ReadPayload(uint codeVa, uint stateVa)
        {
            if (readTemplate17 == null) readTemplate17 = LoadContract(Installer17ContractData.AdventureReadTemplateBase64,
                Installer17ContractData.AdventureReadTemplateSha256, "冒险读取v2模板");
            var t = readTemplate17; byte[] code = Hex(ReadString(t, "template_hex"));
            if (code.Length != ReadInt(Read17(), "code_bytes") || ModelEditService.Sha256(code) != ReadString(t, "template_sha256"))
                throw new InvalidDataException("冒险读取v2模板指纹不符。");
            foreach (object item in ReadArray(t, "relocations"))
            {
                var r = AsObject(item, "冒险读取重定位"); int at = ReadInt(r, "offset");
                if (at < 0 || at > code.Length - 4) throw new InvalidDataException("冒险读取重定位越界。");
                string kind = ReadString(r, "kind"); uint value;
                if (kind == "code") value = checked(codeVa + ReadUInt(r, "addend"));
                else if (kind == "state") value = checked(stateVa + ReadUInt(r, "addend"));
                else if (kind == "relative_external") value = unchecked((uint)((long)ReadUInt(r, "target") - codeVa - at - 4));
                else throw new InvalidDataException("未知冒险读取重定位类型。");
                WriteU32(code, at, value);
            }
            return code;
        }
        private static byte[] AttachAdventureRead(byte[] input)
        {
            var c = Read17(); var pe = ParseContractPe(input, "冒险读取v2");
            if (HasCustomAdventure(input)) throw new InvalidDataException("须先剥离已有冒险修复。");
            ValidateAppendLayout(input, pe, 80, "冒险读取v2");
            int metaOffset = checked((ReadInt(c, "code_bytes") + 15) & ~15);
            int codeSize = checked((metaOffset + 72 + PageSize - 1) & ~(PageSize - 1));
            uint stateSize = 8192, image = pe.SizeOfImage;
            uint stateVa = checked(ImageBase + image + (uint)codeSize), codeVa = checked(ImageBase + image);
            byte[] code = ReadPayload(codeVa, stateVa), output = new byte[checked(input.Length + codeSize)];
            Buffer.BlockCopy(input, 0, output, 0, input.Length); Buffer.BlockCopy(code, 0, output, input.Length, code.Length);
            int meta = checked(input.Length + metaOffset); Buffer.BlockCopy(Magic8("ZADVR18"), 0, output, meta, 8);
            uint oldCode = ReadU32(input, pe.PeOffset + 28), oldBss = ReadU32(input, pe.PeOffset + 36);
            uint[] fields = { 2, 1000, 4420, image, oldCode, oldBss, checked((uint)input.Length), checked((uint)codeSize) };
            for (int i = 0; i < fields.Length; i++) WriteU32(output, meta + 8 + 4 * i, fields[i]);
            Buffer.BlockCopy(Hex(ModelEditService.Sha256(input)), 0, output, meta + 40, 32);
            var symbols = AsObject(readTemplate17["symbols"], "冒险读取入口");
            foreach (object item in ReadArray(c, "hooks"))
            {
                var h = AsObject(item, "冒险读取钩子"); byte[] before = Hex(ReadString(h, "before"));
                uint va = ReadUInt(h, "va"); int at = OffsetForVa(pe.Sections, va, before.Length, "冒险读取钩子");
                if (!Matches(input, at, before)) throw new InvalidDataException("冒险读取钩子含未知修改。");
                string kind = ReadString(h, "kind"); byte[] after;
                if (kind == "literal") after = Hex(ReadString(h, "after"));
                else
                {
                    after = Enumerable.Repeat((byte)0x90, before.Length).ToArray();
                    byte[] branch = NearJump(va, checked(codeVa + ReadUInt(symbols, ReadString(h, "entry"))));
                    if (kind == "call") branch[0] = 0xE8; else if (kind != "jump") throw new InvalidDataException("未知冒险读取钩子类型。");
                    Buffer.BlockCopy(branch, 0, after, 0, branch.Length);
                }
                if (after.Length != before.Length) throw new InvalidDataException("冒险读取钩子长度不符。");
                Buffer.BlockCopy(after, 0, output, at, after.Length);
            }
            int header = checked(pe.SectionTableOffset + pe.NumberOfSections * 40);
            WriteSectionHeader(output, header, ReadCodeName, checked((uint)(metaOffset + 72)), image, checked((uint)codeSize), checked((uint)input.Length), 0x60000020);
            WriteSectionHeader(output, header + 40, ReadStateName, stateSize, checked(image + (uint)codeSize), 0, 0, 0xC0000080);
            WriteU16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections + 2)));
            WriteU32(output, pe.PeOffset + 24 + 56, checked(image + (uint)codeSize + stateSize));
            WriteU32(output, pe.PeOffset + 28, checked(oldCode + (uint)codeSize)); WriteU32(output, pe.PeOffset + 36, checked(oldBss + stateSize));
            return output;
        }
        private static byte[] StripAdventureRead(byte[] input)
        {
            var c = Read17(); var pe = ParseContractPe(input, "冒险读取v2"); var names = pe.Sections.Select(s => s.Name).ToArray();
            if (names.Length < 2 || names[names.Length - 2] != ReadCodeName || names[names.Length - 1] != ReadStateName ||
                names.Count(n => n == ReadCodeName) != 1 || names.Count(n => n == ReadStateName) != 1 || names.Contains(AdventureCodeName) || names.Contains(AdventureStateName))
                throw new InvalidDataException("冒险读取v2两节须完整、唯一且位于末尾。");
            int raw = CheckedInt(pe.Sections[pe.Sections.Count - 2].PointerToRawData, "冒险读取Raw");
            int header = checked(pe.SectionTableOffset + (pe.NumberOfSections - 2) * 40);
            int metaOffset = checked((ReadInt(c, "code_bytes") + 15) & ~15), codeSize = checked((metaOffset + 72 + PageSize - 1) & ~(PageSize - 1));
            if (raw < header + 80 || raw % PageSize != 0 || input.Length != checked(raw + codeSize)) throw new InvalidDataException("冒险读取尾部长度不符。");
            int meta = checked(raw + metaOffset);
            if (!Matches(input, meta, Magic8("ZADVR18")) || ReadU32(input, meta + 8) != 2 || ReadU32(input, meta + 12) != 1000 ||
                ReadU32(input, meta + 16) != 4420 || ReadU32(input, meta + 32) != raw || ReadU32(input, meta + 36) != codeSize)
                throw new InvalidDataException("冒险读取恢复记录不符。");
            byte[] output = input.Take(raw).ToArray(); Array.Clear(output, header, 80);
            WriteU16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections - 2)));
            WriteU32(output, pe.PeOffset + 24 + 56, ReadU32(input, meta + 20)); WriteU32(output, pe.PeOffset + 28, ReadU32(input, meta + 24)); WriteU32(output, pe.PeOffset + 36, ReadU32(input, meta + 28));
            foreach (object item in ReadArray(c, "hooks"))
            {
                var h = AsObject(item, "冒险读取钩子"); byte[] b = Hex(ReadString(h, "before"));
                Buffer.BlockCopy(b, 0, output, OffsetForVa(pe.Sections.Take(pe.Sections.Count - 2), ReadUInt(h, "va"), b.Length, "冒险读取钩子"), b.Length);
            }
            if (!Matches(input, meta + 40, Hex(ModelEditService.Sha256(output))) || !Equal(AttachAdventureRead(output), input))
                throw new InvalidDataException("冒险读取代码、钩子、恢复SHA、节表或填充含未知修改。");
            return output;
        }
    }
}
