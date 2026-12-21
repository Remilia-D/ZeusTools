using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ZeusTweaker
{
    // Generated native payloads supply exact hook bytes. Addresses are image VAs,
    // never guessed raw offsets, and executable code never has writable permission.
    internal sealed class QolRuntimeHook
    {
        internal readonly uint Address;
        internal readonly byte[] OriginalBytes, PatchedBytes;
        internal readonly string Name;
        internal QolRuntimeHook(uint address, byte[] originalBytes, byte[] patchedBytes, string name)
        {
            Address = address; OriginalBytes = originalBytes; PatchedBytes = patchedBytes; Name = name;
        }
    }

    internal sealed class QolLayerState
    {
        internal byte[] BaseBytes;
        internal bool KeyboardRemapping, CityExport, Chinese;
        internal int Revision;
        internal string Resolution;
    }

    internal static class QolCompatibility
    {
        internal const string CodeName = ".zqolc", DataName = ".zqold", PaddingName = ".zqolp";
        private sealed class Payload
        {
            internal readonly int Revision, CodeVirtualSize, DataVirtualSize, KeyboardFlagOffset, ExportFlagOffset, ChineseFlagOffset;
            internal readonly int ResolutionFlagOffset, InitialModeOffset;
            internal readonly uint CodeAddress, DataAddress;
            internal readonly byte[] CodeBytes, DataBytes;
            internal readonly QolRuntimeHook[] Hooks;
            internal Payload(int revision, uint codeAddress, uint dataAddress, int codeVirtualSize, int dataVirtualSize,
                int keyboard, int export, int chinese, byte[] code, byte[] data, QolRuntimeHook[] hooks, int resolution = -1, int initialMode = -1)
            {
                Revision = revision; CodeAddress = codeAddress; DataAddress = dataAddress;
                CodeVirtualSize = codeVirtualSize; DataVirtualSize = dataVirtualSize;
                KeyboardFlagOffset = keyboard; ExportFlagOffset = export; ChineseFlagOffset = chinese;
                CodeBytes = code; DataBytes = data; Hooks = hooks; ResolutionFlagOffset = resolution; InitialModeOffset = initialMode;
            }
        }
        private static readonly Layout Current = new Layout(new Payload(7,
            QolRuntimePayload.CodeAddress, QolRuntimePayload.DataAddress, QolRuntimePayload.CodeVirtualSize, QolRuntimePayload.DataVirtualSize,
            QolRuntimePayload.KeyboardFlagOffset, QolRuntimePayload.ExportFlagOffset, QolRuntimePayload.ChineseFlagOffset,
            QolRuntimePayload.CodeBytes, QolRuntimePayload.DataBytes, QolRuntimePayload.Hooks,
            QolRuntimePayload.ResolutionFlagOffset, QolRuntimePayload.InitialModeOffset));
        private static readonly Layout RuntimeV6 = new Layout(new Payload(6,
            QolRuntimePayloadV6.CodeAddress, QolRuntimePayloadV6.DataAddress, QolRuntimePayloadV6.CodeVirtualSize, QolRuntimePayloadV6.DataVirtualSize,
            QolRuntimePayloadV6.KeyboardFlagOffset, QolRuntimePayloadV6.ExportFlagOffset, QolRuntimePayloadV6.ChineseFlagOffset,
            QolRuntimePayloadV6.CodeBytes, QolRuntimePayloadV6.DataBytes, QolRuntimePayloadV6.Hooks,
            QolRuntimePayloadV6.ResolutionFlagOffset, QolRuntimePayloadV6.InitialModeOffset));
        private static readonly Layout RuntimeV5 = new Layout(new Payload(5,
            QolRuntimePayloadV5.CodeAddress, QolRuntimePayloadV5.DataAddress, QolRuntimePayloadV5.CodeVirtualSize, QolRuntimePayloadV5.DataVirtualSize,
            QolRuntimePayloadV5.KeyboardFlagOffset, QolRuntimePayloadV5.ExportFlagOffset, QolRuntimePayloadV5.ChineseFlagOffset,
            QolRuntimePayloadV5.CodeBytes, QolRuntimePayloadV5.DataBytes, QolRuntimePayloadV5.Hooks,
            QolRuntimePayloadV5.ResolutionFlagOffset, QolRuntimePayloadV5.InitialModeOffset));
        private static readonly Layout RuntimeV4 = new Layout(new Payload(4,
            QolRuntimePayloadV4.CodeAddress, QolRuntimePayloadV4.DataAddress, QolRuntimePayloadV4.CodeVirtualSize, QolRuntimePayloadV4.DataVirtualSize,
            QolRuntimePayloadV4.KeyboardFlagOffset, QolRuntimePayloadV4.ExportFlagOffset, QolRuntimePayloadV4.ChineseFlagOffset,
            QolRuntimePayloadV4.CodeBytes, QolRuntimePayloadV4.DataBytes, QolRuntimePayloadV4.Hooks,
            QolRuntimePayloadV4.ResolutionFlagOffset, QolRuntimePayloadV4.InitialModeOffset));
        private static readonly Layout RuntimeV3 = new Layout(new Payload(3,
            QolRuntimePayloadV3.CodeAddress, QolRuntimePayloadV3.DataAddress, QolRuntimePayloadV3.CodeVirtualSize, QolRuntimePayloadV3.DataVirtualSize,
            QolRuntimePayloadV3.KeyboardFlagOffset, QolRuntimePayloadV3.ExportFlagOffset, QolRuntimePayloadV3.ChineseFlagOffset,
            QolRuntimePayloadV3.CodeBytes, QolRuntimePayloadV3.DataBytes, QolRuntimePayloadV3.Hooks,
            QolRuntimePayloadV3.ResolutionFlagOffset, QolRuntimePayloadV3.InitialModeOffset));
        private static readonly Layout Previous = new Layout(new Payload(2,
            QolRuntimePayloadV2.CodeAddress, QolRuntimePayloadV2.DataAddress, QolRuntimePayloadV2.CodeVirtualSize, QolRuntimePayloadV2.DataVirtualSize,
            QolRuntimePayloadV2.KeyboardFlagOffset, QolRuntimePayloadV2.ExportFlagOffset, QolRuntimePayloadV2.ChineseFlagOffset,
            QolRuntimePayloadV2.CodeBytes, QolRuntimePayloadV2.DataBytes, QolRuntimePayloadV2.Hooks));
        private static readonly Layout Legacy = new Layout(new Payload(1,
            QolRuntimePayloadV1.CodeAddress, QolRuntimePayloadV1.DataAddress, QolRuntimePayloadV1.CodeVirtualSize, QolRuntimePayloadV1.DataVirtualSize,
            QolRuntimePayloadV1.KeyboardFlagOffset, QolRuntimePayloadV1.ExportFlagOffset, QolRuntimePayloadV1.ChineseFlagOffset,
            QolRuntimePayloadV1.CodeBytes, QolRuntimePayloadV1.DataBytes, QolRuntimePayloadV1.Hooks));
        internal static bool Has(byte[] input)
        {
            return PeSectionService.Parse(input).Sections.Any(s =>
                s.Name == CodeName || s.Name == DataName || s.Name == PaddingName);
        }

        internal static byte[] Attach(byte[] input, bool keyboard, bool export, bool chinese, string resolution = null)
        { return Current.Attach(input, keyboard, export, chinese, resolution); }
        internal static byte[] AttachPreservingRevision(byte[] input, bool keyboard, bool export, bool chinese, int revision, string resolution = null)
        { return (revision == 1 ? Legacy : revision == 2 ? Previous : revision == 3 ? RuntimeV3 : revision == 4 ? RuntimeV4 : revision == 5 ? RuntimeV5 : revision == 6 ? RuntimeV6 : Current).Attach(input, keyboard, export, chinese, resolution); }
        internal static QolLayerState Strip(byte[] input)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (!Has(input)) return new QolLayerState { BaseBytes = input };
            // Both versions must pass exact hooks, PE headers, padding and full
            // reconstructed bytes. A failed parse never authorizes partial repair.
            try { return Current.Strip(input); }
            catch (InvalidDataException) { try { return RuntimeV6.Strip(input); } catch (InvalidDataException) { try { return RuntimeV5.Strip(input); } catch (InvalidDataException) { try { return RuntimeV4.Strip(input); } catch (InvalidDataException) { try { return RuntimeV3.Strip(input); } catch (InvalidDataException) { try { return Previous.Strip(input); } catch (InvalidDataException) { return Legacy.Strip(input); } } } } } }
        }
        internal static IEnumerable<ExecutableRegion> Regions() { return Current.Regions(); }

        private sealed class Layout
        {
            private readonly Payload payload;
            internal Layout(Payload payload) { this.payload = payload; }
            private const uint ImageBase = 0x400000;
            private const int Page = 0x1000;
            private const int MetadataSize = 72;
            private static readonly byte[] Magic = Encoding.ASCII.GetBytes("ZQOL0001");
            private uint CodeRva { get { return checked(payload.CodeAddress - ImageBase); } }
            private uint DataRva { get { return checked(payload.DataAddress - ImageBase); } }
            private int MetadataOffset { get { return Align(payload.CodeBytes.Length, 16); } }
            private int CodeRawSize { get { return Align(checked(MetadataOffset + MetadataSize), Page); } }
            private int DataRawSize { get { return Align(Math.Max(payload.DataBytes.Length, checked(
                Math.Max(Math.Max(payload.ResolutionFlagOffset, payload.InitialModeOffset), Math.Max(payload.KeyboardFlagOffset, Math.Max(payload.ExportFlagOffset, payload.ChineseFlagOffset))) + 4)), Page); } }
            private uint DataMappedSize { get { return checked((uint)Align(payload.DataVirtualSize, Page)); } }
    
            internal byte[] Attach(byte[] input, bool keyboard, bool export, bool chinese, string resolution = null)
            {
                if (input == null) throw new ArgumentNullException("input");
                if (!keyboard && !export && resolution == null) return (byte[])input.Clone();
                ValidatePayload();
                int initialMode = resolution == null ? 0 : Array.IndexOf(ResolutionResourceIdentity.Modes, resolution);
                if (initialMode < 0 || (resolution != null && payload.Revision < 3)) throw new InvalidDataException("游戏内分辨率档位未登记。");
                PeImageInfo pe = PeSectionService.Parse(input);
                ValidateImage(input, pe);
                if ((pe.FindSection(".krfnt") != null) != chinese)
                    throw new InvalidDataException("快捷键与城市导出菜单语言与已登记字库布局不符。");
                if (Has(input)) throw new InvalidDataException("快捷键与城市导出区域已存在；须先完整核验并剥离。");
                uint end = pe.Sections.Max(s => checked(s.VirtualAddress + Math.Max(s.VirtualSize, s.SizeOfRawData)));
                uint expectedImageSize = checked((end + Page - 1) / Page * Page);
                if (pe.SizeOfImage != expectedImageSize || pe.SizeOfImage > CodeRva ||
                    pe.Sections.Max(s => checked(s.PointerToRawData + s.SizeOfRawData)) != input.Length ||
                    input.Length % Page != 0)
                    throw new InvalidDataException("快捷键与城市导出地址与现有区域重叠，或 EXE 含未知尾部数据。");
                bool padded = pe.SizeOfImage < CodeRva;
                int added = padded ? 3 : 2;
                int header = checked(pe.SectionTableOffset + pe.NumberOfSections * 40);
                if (pe.NumberOfSections + added > 32 || header + added * 40 > pe.SizeOfHeaders ||
                    header + added * 40 > input.Length || input.Skip(header).Take(added * 40).Any(b => b != 0))
                    throw new InvalidDataException("快捷键与城市导出缺少空闲 PE 节表空间。");
                int optional = pe.PeOffset + 24;
                uint oldCode = U32(input, optional + 4), oldData = U32(input, optional + 8), oldBss = U32(input, optional + 12);
                int rawData = checked(input.Length + CodeRawSize);
                byte[] output = new byte[checked(rawData + DataRawSize)];
                Buffer.BlockCopy(input, 0, output, 0, input.Length);
                foreach (QolRuntimeHook hook in payload.Hooks)
                {
                    int at = Offset(pe.Sections, hook.Address, hook.OriginalBytes.Length);
                    if (!Matches(input, at, hook.OriginalBytes))
                        throw new InvalidDataException("快捷键与城市导出钩子包含未知修改：" + hook.Name);
                    Buffer.BlockCopy(hook.PatchedBytes, 0, output, at, hook.PatchedBytes.Length);
                }
                Buffer.BlockCopy(payload.CodeBytes, 0, output, input.Length, payload.CodeBytes.Length);
                Buffer.BlockCopy(payload.DataBytes, 0, output, rawData, payload.DataBytes.Length);
                Write32(output, rawData + payload.KeyboardFlagOffset, keyboard ? 1u : 0u);
                Write32(output, rawData + payload.ExportFlagOffset, export ? 1u : 0u);
                Write32(output, rawData + payload.ChineseFlagOffset, chinese ? 1u : 0u);
                if (payload.Revision >= 3) {
                    Write32(output, rawData + payload.ResolutionFlagOffset, resolution == null ? 0u : 1u);
                    Write32(output, rawData + payload.InitialModeOffset, (uint)initialMode);
                }
                int metadata = checked(input.Length + MetadataOffset);
                Buffer.BlockCopy(Magic, 0, output, metadata, Magic.Length);
                Write32(output, metadata + 8, checked((uint)payload.Revision));
                Write32(output, metadata + 12, checked((uint)input.Length));
                Write32(output, metadata + 16, pe.SizeOfImage);
                Write32(output, metadata + 20, oldCode);
                Write32(output, metadata + 24, oldData);
                Write32(output, metadata + 28, oldBss);
                Write32(output, metadata + 32, (keyboard ? 1u : 0u) | (export ? 2u : 0u) | (chinese ? 4u : 0u) | (resolution == null ? 0u : 8u));
                Write32(output, metadata + 36, (uint)initialMode);
                // Four reserved bytes are zero. The full source hash protects the
                // complete inner stack, including existing patches and PE headers.
                Buffer.BlockCopy(HashBytes(input), 0, output, metadata + 40, 32);
                byte[] headers = Headers(checked((uint)input.Length), pe.SizeOfImage);
                Buffer.BlockCopy(headers, 0, output, header, headers.Length);
                Write16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections + added)));
                Write32(output, optional + 56, checked(DataRva + DataMappedSize));
                Write32(output, optional + 4, checked(oldCode + (uint)CodeRawSize));
                Write32(output, optional + 8, checked(oldData + (uint)DataRawSize));
                Write32(output, optional + 12, checked(oldBss + CodeRva - pe.SizeOfImage + DataMappedSize - (uint)DataRawSize));
                return output;
            }
    
            internal QolLayerState Strip(byte[] input)
            {
                if (input == null) throw new ArgumentNullException("input");
                // StripAll owns an input copy already. No-layer inspection needs no
                // second full-image allocation; this internal path never mutates it.
                if (!Has(input)) return new QolLayerState { BaseBytes = input };
                ValidatePayload();
                PeImageInfo pe = PeSectionService.Parse(input);
                ValidateImage(input, pe);
                if (pe.Sections.Count < 3 || pe.Sections[pe.Sections.Count - 2].Name != CodeName ||
                    pe.Sections[pe.Sections.Count - 1].Name != DataName ||
                    pe.Sections.Count(s => s.Name == CodeName) != 1 || pe.Sections.Count(s => s.Name == DataName) != 1)
                    throw new InvalidDataException("快捷键与城市导出代码和数据节必须完整、唯一且位于尾部。");
                bool padded = pe.Sections.Any(s => s.Name == PaddingName);
                if (padded && (pe.Sections.Count(s => s.Name == PaddingName) != 1 || pe.Sections[pe.Sections.Count - 3].Name != PaddingName))
                    throw new InvalidDataException("快捷键与城市导出填充节不完整。");
                int added = padded ? 3 : 2;
                int raw = checked((int)pe.Sections[pe.Sections.Count - 2].PointerToRawData);
                int header = checked(pe.SectionTableOffset + (pe.NumberOfSections - added) * 40);
                if (raw < header + added * 40 || raw % Page != 0 ||
                    input.Length != checked(raw + CodeRawSize + DataRawSize))
                    throw new InvalidDataException("快捷键与城市导出长度或节表不符。");
                int metadata = checked(raw + MetadataOffset);
                if (!Matches(input, metadata, Magic) || U32(input, metadata + 8) != payload.Revision || U32(input, metadata + 12) != raw)
                    throw new InvalidDataException("快捷键与城市导出恢复描述不符。");
                uint flags = U32(input, metadata + 32);
                if ((flags & ~(payload.Revision >= 3 ? 15u : 7u)) != 0 || (flags & (payload.Revision >= 3 ? 11u : 3u)) == 0)
                    throw new InvalidDataException("快捷键与城市导出开关记录无效。");
                uint initialMode = U32(input, metadata + 36);
                if (initialMode >= 10 || ((flags & 8) == 0 && initialMode != 0)) throw new InvalidDataException("游戏内分辨率恢复记录无效。");
                string resolution = (flags & 8) == 0 ? null : ResolutionResourceIdentity.Modes[initialMode];
                uint oldImage = U32(input, metadata + 16);
                if (oldImage > CodeRva || padded != (oldImage < CodeRva) ||
                    !Matches(input, header, Headers(checked((uint)raw), oldImage)))
                    throw new InvalidDataException("快捷键与城市导出权限、地址或映像填充不符。");
                byte[] output = input.Take(raw).ToArray();
                Array.Clear(output, header, added * 40);
                Write16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections - added)));
                int optional = pe.PeOffset + 24;
                Write32(output, optional + 56, oldImage);
                Write32(output, optional + 4, U32(input, metadata + 20));
                Write32(output, optional + 8, U32(input, metadata + 24));
                Write32(output, optional + 12, U32(input, metadata + 28));
                foreach (QolRuntimeHook hook in payload.Hooks)
                {
                    int at = Offset(pe.Sections.Take(pe.Sections.Count - added), hook.Address, hook.OriginalBytes.Length);
                    if (!Matches(input, at, hook.PatchedBytes))
                        throw new InvalidDataException("快捷键与城市导出钩子存在未知或部分修改：" + hook.Name);
                    Buffer.BlockCopy(hook.OriginalBytes, 0, output, at, hook.OriginalBytes.Length);
                }
                bool keyboard = (flags & 1) != 0, export = (flags & 2) != 0, chinese = (flags & 4) != 0;
                if (!Matches(input, metadata + 40, HashBytes(output)) ||
                    !Attach(output, keyboard, export, chinese, resolution).SequenceEqual(input))
                    throw new InvalidDataException("快捷键与城市导出代码、初始状态、钩子、填充或恢复身份含未知修改。");
                return new QolLayerState { BaseBytes = output, KeyboardRemapping = keyboard, CityExport = export, Chinese = chinese, Revision = payload.Revision, Resolution = resolution };
            }
    
            internal IEnumerable<ExecutableRegion> Regions()
            {
                foreach (GameVersionFamily family in new[] { GameVersionFamily.EngGog, GameVersionFamily.ChineseCompact })
                {
                    foreach (QolRuntimeHook hook in payload.Hooks)
                        yield return new ExecutableRegion(family + "-qol-" + hook.Name, "qol-runtime",
                            ExecutableRegionOwner.QolRuntime, ExecutableRegionType.Hook, family,
                            checked(hook.Address - ImageBase), checked(hook.Address - ImageBase), hook.OriginalBytes.Length,
                            hook.OriginalBytes, "快捷键和城市导出共享钩子；完整匹配后可逆恢复");
                    yield return new ExecutableRegion(family + "-qol-code", "qol-runtime", ExecutableRegionOwner.QolRuntime,
                        ExecutableRegionType.Section, family, CodeRva, 0, checked((int)(DataRva - CodeRva)), null,
                        "共享 RX 代码及只读数据；Raw 随组合定位", false);
                    yield return new ExecutableRegion(family + "-qol-state", "qol-runtime", ExecutableRegionOwner.QolRuntime,
                        ExecutableRegionType.Data, family, DataRva, 0, checked((int)DataMappedSize), null,
                        "共享 RW 配置和运行状态；不修改原 .text 权限", false);
                }
            }
    
            private void ValidatePayload()
            {
                if (payload.CodeAddress < ImageBase || payload.DataAddress <= payload.CodeAddress ||
                    CodeRva % Page != 0 || DataRva % Page != 0 || payload.CodeBytes.Length == 0 ||
                    payload.CodeVirtualSize < payload.CodeBytes.Length ||
                    payload.CodeVirtualSize > DataRva - CodeRva || CodeRawSize > DataRva - CodeRva ||
                    payload.DataBytes.Length == 0 || payload.DataVirtualSize < payload.DataBytes.Length ||
                    payload.DataVirtualSize > 16 * 1024 * 1024 || payload.Hooks.Length == 0)
                    throw new InvalidDataException("快捷键与城市导出原生载荷布局无效。");
                int[] flags = payload.Revision >= 3 ? new[] { payload.KeyboardFlagOffset, payload.ExportFlagOffset, payload.ChineseFlagOffset, payload.ResolutionFlagOffset, payload.InitialModeOffset } : new[] { payload.KeyboardFlagOffset, payload.ExportFlagOffset, payload.ChineseFlagOffset };
                if (flags.Distinct().Count() != flags.Length || flags.Any(at => at < 0 || at % 4 != 0 || at > payload.DataVirtualSize - 4))
                    throw new InvalidDataException("快捷键与城市导出状态字段未登记。");
                QolRuntimeHook[] hooks = payload.Hooks.OrderBy(h => h.Address).ToArray();
                for (int i = 0; i < hooks.Length; i++)
                {
                    QolRuntimeHook h = hooks[i];
                    if (h.Address < ImageBase || h.OriginalBytes == null || h.PatchedBytes == null ||
                        h.OriginalBytes.Length == 0 || h.OriginalBytes.Length != h.PatchedBytes.Length ||
                        h.Address + (long)h.OriginalBytes.Length > payload.CodeAddress ||
                        (i > 0 && hooks[i - 1].Address + (long)hooks[i - 1].OriginalBytes.Length > h.Address))
                        throw new InvalidDataException("快捷键与城市导出钩子范围无效或重叠。");
                }
            }
    
            private static void ValidateImage(byte[] input, PeImageInfo pe)
            {
                int optional = pe.PeOffset + 24;
                if (pe.ImageBase != ImageBase || pe.FileAlignment != Page || pe.SectionAlignment != Page ||
                    BitConverter.ToUInt16(input, pe.PeOffset + 4) != 0x14C || BitConverter.ToUInt16(input, optional) != 0x10B ||
                    (BitConverter.ToUInt16(input, pe.PeOffset + 22) & 1) == 0 ||
                    (BitConverter.ToUInt16(input, optional + 70) & 0x40) != 0)
                    throw new InvalidDataException("快捷键与城市导出仅支持登记的固定基址 PE32。");
            }
    
            private byte[] Headers(uint raw, uint oldImage)
            {
                bool padded = oldImage < CodeRva;
                byte[] result = new byte[padded ? 120 : 80];
                int at = 0;
                if (padded)
                {
                    Section(result, 0, PaddingName, CodeRva - oldImage, oldImage, 0, 0, 0x40000080);
                    at = 40;
                }
                Section(result, at, CodeName, DataRva - CodeRva, CodeRva, checked((uint)CodeRawSize), raw, 0x60000020);
                Section(result, at + 40, DataName, DataMappedSize, DataRva, checked((uint)DataRawSize),
                    checked(raw + (uint)CodeRawSize), 0xC0000040);
                return result;
            }
    
            private static int Offset(IEnumerable<PeSectionHeader> sections, uint address, int length)
            {
                if (address < ImageBase || length < 1) throw new InvalidDataException("快捷键与城市导出钩子地址无效。");
                uint rva = address - ImageBase;
                var matches = sections.Where(s => rva >= s.VirtualAddress &&
                    (ulong)rva + (uint)length <= (ulong)s.VirtualAddress + s.SizeOfRawData).ToArray();
                if (matches.Length != 1) throw new InvalidDataException("快捷键与城市导出钩子无法唯一映射到文件。");
                return checked((int)(matches[0].PointerToRawData + rva - matches[0].VirtualAddress));
            }
            private static int Align(int value, int alignment) { return checked((value + alignment - 1) / alignment * alignment); }
            private static byte[] HashBytes(byte[] input)
            {
                string hash = ModelEditService.Sha256(input);
                return Enumerable.Range(0, 32).Select(i => Convert.ToByte(hash.Substring(i * 2, 2), 16)).ToArray();
            }
            private static void Section(byte[] bytes, int at, string name, uint size, uint rva, uint rawSize, uint raw, uint flags)
            {
                byte[] text = Encoding.ASCII.GetBytes(name); Buffer.BlockCopy(text, 0, bytes, at, text.Length);
                Write32(bytes, at + 8, size); Write32(bytes, at + 12, rva); Write32(bytes, at + 16, rawSize);
                Write32(bytes, at + 20, raw); Write32(bytes, at + 36, flags);
            }
            private static bool Matches(byte[] input, int at, byte[] expected)
            {
                if (at < 0 || at > input.Length - expected.Length) return false;
                for (int i = 0; i < expected.Length; i++) if (input[at + i] != expected[i]) return false;
                return true;
            }
            private static uint U32(byte[] input, int at) { return BitConverter.ToUInt32(input, at); }
            private static void Write32(byte[] input, int at, uint value) { Buffer.BlockCopy(BitConverter.GetBytes(value), 0, input, at, 4); }
            private static void Write16(byte[] input, int at, ushort value) { Buffer.BlockCopy(BitConverter.GetBytes(value), 0, input, at, 2); }
        }
    }
}
