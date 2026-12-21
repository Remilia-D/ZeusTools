using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    internal sealed class ExecutableCompatibilityLayerStack
    {
        internal byte[] BaseBytes { get; private set; }
        internal bool Animation { get; private set; }
        internal bool Fps60 { get; private set; }
        internal bool UncappedFrameRate { get; private set; }
        internal bool TextBounds { get; private set; }
        internal bool EntityCapacity { get; private set; }
        internal int CapacityRevision { get; private set; }
        internal bool CustomAdventure { get; private set; }
        internal int AdventureRevision { get; private set; }
        internal bool AnimationFreeze { get; private set; }
        internal bool Full4k { get; private set; }
        internal bool KeyboardRemapping { get; private set; }
        internal bool CityExport { get; private set; }
        internal bool QolChinese { get; private set; }
        internal int QolRevision { get; private set; }
        internal string RuntimeResolution { get; private set; }
        internal bool HasLayers { get { return Animation || Fps60 || UncappedFrameRate || TextBounds || EntityCapacity || CustomAdventure || AnimationFreeze || Full4k || KeyboardRemapping || CityExport || RuntimeResolution != null; } }

        internal ExecutableCompatibilityLayerStack(byte[] baseBytes, bool animation, bool fps60, bool textBounds,
            bool uncappedFrameRate = false, bool entityCapacity = false, bool customAdventure = false,
            int adventureRevision = 0, bool animationFreeze = false, bool full4k = false,
            bool keyboardRemapping = false, bool cityExport = false, bool qolChinese = false, int qolRevision = 0, string runtimeResolution = null, int capacityRevision = 0)
        {
            BaseBytes = baseBytes;
            Animation = animation;
            Fps60 = fps60;
            UncappedFrameRate = uncappedFrameRate;
            TextBounds = textBounds;
            EntityCapacity = entityCapacity; CapacityRevision = entityCapacity ? (capacityRevision == 0 ? 1 : capacityRevision) : 0;
            CustomAdventure = customAdventure;
            AdventureRevision = customAdventure ? (adventureRevision == 0 ? 1 : adventureRevision) : 0;
            AnimationFreeze = animationFreeze; Full4k = full4k;
            KeyboardRemapping = keyboardRemapping; CityExport = cityExport; QolChinese = qolChinese; QolRevision = qolRevision; RuntimeResolution = runtimeResolution;
        }
    }

    /// <summary>
    /// Strictly strips and rebuilds the installer-owned outer PE layers around the
    /// modifier container. Outside to inside: QOL -> adventure -> entity -> text bounds
    /// -> legacy FPS -> uncapped submit gate -> animation -> .ztw01. Flags and layers
    /// are normalized before the caller's strict baseline/feature validation.
    /// </summary>
    internal static partial class ExecutableCompatibilityLayers
    {
        private const int PageSize = 0x1000;
        private const string TextBoundsName = ".ztxb01";
        private const string FpsCodeName = ".zfps01";
        private const string FpsStateName = ".zfpt01";
        private const uint ImageBase = 0x400000;
        private const string FpsOriginalSha256 = "93da4bfbbca36999ba1200e534197ce127843ed64ddafc9e928ce2be6c77c7f8";

        private sealed class FpsHook
        {
            internal uint Va;
            internal byte[] Before;
        }

        private static Dictionary<string, object> textBoundsContract;
        private static Dictionary<string, object> fpsContract;
        private static Dictionary<string, object> uncappedContract;

        internal static bool HasTextBounds(byte[] data)
        {
            return HasSection(data, TextBoundsName);
        }

        internal static bool HasFps60(byte[] data)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (String.Equals(ModelEditService.Sha256(data), FpsOriginalSha256, StringComparison.OrdinalIgnoreCase))
                return true;
            return HasSection(data, FpsCodeName) || HasSection(data, FpsStateName);
        }

        internal static bool HasAnyAttachedLayer(byte[] data)
        {
            if (data == null) throw new ArgumentNullException("data");
            return QolCompatibility.Has(data) || HasCustomAdventure(data) || HasDataLimits(data) || HasEntityCapacity(data) || HasTextBounds(data) || HasFps60(data) || HasUncappedFrameRate(data) || AnimationTimingSection.Has(data) || HasAnimationFreeze(data) || HasFull4k(data);
        }

        private static bool HasUncappedFrameRate(byte[] data)
        {
            try
            {
                PeImageInfo pe = ParseContractPe(data, "解除帧率上限");
                int offset = OffsetForVa(pe.Sections, 0x50C1F6, 1, "解除帧率上限");
                return data[offset] == 0xEB;
            }
            catch (InvalidDataException) { return false; }
            catch (ArgumentException) { return false; }
            catch (OverflowException) { return false; }
        }

        // Only successful strict layer parses are reusable. The key describes the exact
        // immutable input, never a path/mtime; callers receive independent base bytes.
        private static readonly object parsedLayersSync = new object();
        private static readonly Dictionary<string, ExecutableCompatibilityLayerStack> parsedLayers =
            new Dictionary<string, ExecutableCompatibilityLayerStack>(StringComparer.Ordinal);
        private static readonly Queue<string> parsedLayerOrder = new Queue<string>();
        private static long parsedLayerBytes;
        private const long ParsedLayerByteLimit = 32L * 1024 * 1024;

        private static ExecutableCompatibilityLayerStack CopyLayers(ExecutableCompatibilityLayerStack value)
        {
            return new ExecutableCompatibilityLayerStack((byte[])value.BaseBytes.Clone(),
                value.Animation, value.Fps60, value.TextBounds, value.UncappedFrameRate, value.EntityCapacity, value.CustomAdventure, value.AdventureRevision, value.AnimationFreeze, value.Full4k, value.KeyboardRemapping, value.CityExport, value.QolChinese, value.QolRevision, value.RuntimeResolution, value.CapacityRevision);
        }

        internal static ExecutableCompatibilityLayerStack StripAll(byte[] data)
        {
            if (data == null) throw new ArgumentNullException("data");
            byte[] current = (byte[])data.Clone();
            string key = ModelEditService.Sha256(current);
            ExecutableCompatibilityLayerStack result;
            lock (parsedLayersSync)
                if (parsedLayers.TryGetValue(key, out result)) return CopyLayers(result);
            result = StripAllCore(current);
            if (result.HasLayers && result.BaseBytes.LongLength <= ParsedLayerByteLimit)
            {
                lock (parsedLayersSync)
                {
                    if (!parsedLayers.ContainsKey(key))
                    {
                        while (parsedLayers.Count >= 4 || parsedLayerBytes + result.BaseBytes.LongLength > ParsedLayerByteLimit)
                        {
                            string oldest = parsedLayerOrder.Dequeue();
                            parsedLayerBytes -= parsedLayers[oldest].BaseBytes.LongLength;
                            parsedLayers.Remove(oldest);
                        }
                        parsedLayers.Add(key, CopyLayers(result));
                        parsedLayerOrder.Enqueue(key);
                        parsedLayerBytes += result.BaseBytes.LongLength;
                    }
                }
            }
            return result;
        }

        private static ExecutableCompatibilityLayerStack StripAllCore(byte[] current)
        {
            QolLayerState qol = QolCompatibility.Strip(current);
            current = qol.BaseBytes;
            int adventureRevision = CustomAdventureRevision(current);
            bool adventure = adventureRevision != 0;
            if (adventure) current = StripCustomAdventure(current);
            int capacityRevision = HasDataLimits(current) ? 2 : HasEntityCapacity(current) ? 1 : 0;
            bool entity = capacityRevision != 0;
            if (capacityRevision == 2) current = StripDataLimits(current);
            else if (entity) current = StripEntityCapacity(current);
            bool bounds = HasTextBounds(current);
            if (bounds) current = StripTextBounds(current);
            bool fps = HasFps60(current);
            if (fps) current = StripFps(current);
            bool uncapped;
            current = StripUncappedFrameRate(current, out uncapped);
            if (fps && uncapped) throw new InvalidDataException("旧60FPS与解除帧率上限不能叠加。");
            bool animation = AnimationTimingSection.Has(current);
            if (animation) current = AnimationTimingSection.Strip(current);
            bool freeze, full4k;
            current = StripAnimationFreeze(current, out freeze);
            current = StripFull4k(current, out full4k);
            return new ExecutableCompatibilityLayerStack(current, animation, fps, bounds, uncapped, entity, adventure, adventureRevision, freeze, full4k, qol.KeyboardRemapping, qol.CityExport, qol.Chinese, qol.Revision, qol.Resolution, capacityRevision);
        }

        internal static byte[] TransformBasePreservingAttachedLayers(byte[] input, Func<byte[], byte[]> transform)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (transform == null) throw new ArgumentNullException("transform");
            ExecutableCompatibilityLayerStack layers = StripAll(input);
            byte[] output = transform(layers.BaseBytes);
            if (output == null) throw new InvalidOperationException("EXE 基础映像变换没有生成输出。");
            if (layers.Full4k) output = AttachFull4k(output);
            if (layers.AnimationFreeze) output = AttachAnimationFreeze(output);
            if (layers.Animation) output = AnimationTimingSection.Attach(output);
            if (layers.Fps60) output = AttachFps(output);
            if (layers.UncappedFrameRate) output = AttachUncappedFrameRate(output);
            if (layers.TextBounds) output = AttachTextBounds(output);
            if (layers.CapacityRevision == 2) output = AttachDataLimits(output);
            else if (layers.EntityCapacity) output = AttachEntityCapacity(output);
            if (layers.CustomAdventure) output = AttachCustomAdventure(output, layers.AdventureRevision);
            if (layers.KeyboardRemapping || layers.CityExport || layers.RuntimeResolution != null)
                output = QolCompatibility.AttachPreservingRevision(output, layers.KeyboardRemapping, layers.CityExport, layers.QolChinese, layers.QolRevision, layers.RuntimeResolution);
            return output;
        }

        private static byte[] StripUncappedFrameRate(byte[] input, out bool enabled)
        {
            Dictionary<string, object> contract = GetUncappedContract();
            PeImageInfo pe = ParseContractPe(input, "解除帧率上限");
            int offset = OffsetForVa(pe.Sections, ReadUInt(contract, "va"), 1, "解除帧率上限");
            enabled = input[offset] == 0xEB;
            if (!enabled && input[offset] != 0x75)
                throw new InvalidDataException("提交等待分支含未知修改。");
            byte[] output = (byte[])input.Clone();
            output[offset] = 0x75;
            byte[] context = Hex(ReadString(contract, "context_hex"));
            int contextOffset = OffsetForVa(pe.Sections, ReadUInt(contract, "context_va"), context.Length,
                "解除帧率上限上下文");
            if (!Matches(output, contextOffset, context))
                throw new InvalidDataException("解除帧率上限分支上下文不符。");
            return output;
        }

        private static byte[] AttachUncappedFrameRate(byte[] input)
        {
            if (HasFps60(input)) throw new InvalidDataException("请先精确撤销旧60FPS。");
            bool enabled;
            byte[] output = StripUncappedFrameRate(input, out enabled);
            if (enabled) throw new InvalidDataException("请先剥离解除帧率上限。");
            int offset = OffsetForVa(ParseContractPe(output, "解除帧率上限").Sections,
                ReadUInt(GetUncappedContract(), "va"), 1, "解除帧率上限");
            output[offset] = 0xEB;
            return output;
        }

        private static bool HasSection(byte[] data, string name)
        {
            if (data == null) return false;
            try { return PeSectionService.Parse(data).FindSection(name) != null; }
            catch { return false; }
        }

        private static byte[] StripTextBounds(byte[] data)
        {
            Dictionary<string, object> contract = GetTextBoundsContract();
            PeImageInfo pe = ParseContractPe(data, "文字边界");
            List<string> names = pe.Sections.Select(item => item.Name).ToList();
            if (!names.Contains(TextBoundsName)) return (byte[])data.Clone();
            if (names[names.Count - 1] != TextBoundsName || names.Count(name => name == TextBoundsName) != 1)
                throw new InvalidDataException("文字边界代码节必须唯一且位于末尾。");

            PeSectionHeader section = pe.Sections[pe.Sections.Count - 1];
            int raw = CheckedInt(section.PointerToRawData, "文字边界 Raw 地址");
            int header = checked(pe.SectionTableOffset + (pe.NumberOfSections - 1) * 40);
            int metadataOffset = ReadInt(contract, "metadata_offset");
            byte[] metadataMagic = Encoding.ASCII.GetBytes(ReadString(contract, "metadata_magic"));
            int metadata = checked(raw + metadataOffset);
            if (raw < header + 40 || raw % PageSize != 0 || data.Length != checked(raw + PageSize) ||
                !Matches(data, metadata, metadataMagic))
                throw new InvalidDataException("文字边界尾部长度或恢复描述不符。");

            uint oldImage = ReadU32(data, metadata + metadataMagic.Length);
            uint oldCode = ReadU32(data, metadata + metadataMagic.Length + 4);
            uint oldLength = ReadU32(data, metadata + metadataMagic.Length + 8);
            if (oldLength != (uint)raw) throw new InvalidDataException("文字边界恢复长度不符。");

            byte[] output = new byte[raw];
            Buffer.BlockCopy(data, 0, output, 0, raw);
            Array.Clear(output, header, 40);
            WriteU16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections - 1)));
            WriteU32(output, pe.PeOffset + 24 + 56, oldImage);
            WriteU32(output, pe.PeOffset + 24 + 4, oldCode);
            object[] hooks = ReadArray(contract, "hooks");
            foreach (object value in hooks)
            {
                Dictionary<string, object> hook = AsObject(value, "文字边界钩子");
                byte[] before = Hex(ReadString(hook, "before"));
                int offset = OffsetForVa(pe.Sections.Take(pe.Sections.Count - 1),
                    ReadUInt(hook, "va"), before.Length, "文字边界");
                Buffer.BlockCopy(before, 0, output, offset, before.Length);
            }

            if (!Equal(AttachTextBounds(output), data))
                throw new InvalidDataException("文字边界代码、钩子、节表、描述或填充存在未知修改。");
            return output;
        }

        private static byte[] AttachTextBounds(byte[] input)
        {
            Dictionary<string, object> contract = GetTextBoundsContract();
            PeImageInfo pe = ParseContractPe(input, "文字边界");
            if (pe.FindSection(TextBoundsName) != null) throw new InvalidDataException("文字边界区域已存在；须先核验并剥离。");
            ValidateAppendLayout(input, pe, 40, "文字边界");

            uint raw = checked((uint)input.Length);
            uint image = pe.SizeOfImage;
            uint oldCode = ReadU32(input, pe.PeOffset + 24 + 4);
            byte[] code = Hex(ReadString(contract, "code_template_hex"));
            uint codeVa = checked(ImageBase + image);
            object[] fixups = ReadArray(contract, "fixups");
            foreach (object value in fixups)
            {
                Dictionary<string, object> fixup = AsObject(value, "文字边界重定位");
                int offset = ReadInt(fixup, "offset");
                string kind = ReadString(fixup, "kind");
                if (kind == "abs32")
                {
                    WriteU32(code, offset, checked(codeVa + ReadUInt(fixup, "target_offset")));
                }
                else if (kind == "rel32")
                {
                    long displacement = (long)ReadUInt(fixup, "target_va") -
                        ((long)codeVa + offset + 4L);
                    if (displacement < Int32.MinValue || displacement > Int32.MaxValue)
                        throw new InvalidDataException("文字边界相对重定位超出范围。");
                    WriteU32(code, offset, unchecked((uint)(int)displacement));
                }
                else throw new InvalidDataException("未登记的文字边界代码重定位。");
            }

            byte[] output = (byte[])input.Clone();
            object[] hooks = ReadArray(contract, "hooks");
            foreach (object value in hooks)
            {
                Dictionary<string, object> hook = AsObject(value, "文字边界钩子");
                uint va = ReadUInt(hook, "va");
                byte[] before = Hex(ReadString(hook, "before"));
                int fileOffset = OffsetForVa(pe.Sections, va, before.Length, "文字边界");
                if (!Matches(input, fileOffset, before))
                    throw new InvalidDataException("文字边界钩子存在未知修改：" + ReadString(hook, "name"));
                byte[] jump = NearJump(va, checked(codeVa + ReadUInt(hook, "entry_offset")));
                Buffer.BlockCopy(jump, 0, output, fileOffset, jump.Length);
                for (int index = jump.Length; index < before.Length; index++) output[fileOffset + index] = 0x90;
            }

            int metadataOffset = ReadInt(contract, "metadata_offset");
            byte[] metadataMagic = Encoding.ASCII.GetBytes(ReadString(contract, "metadata_magic"));
            if (metadataOffset < 0 || metadataOffset + metadataMagic.Length + 12 > code.Length)
                throw new InvalidDataException("文字边界恢复描述超出代码模板。");
            Buffer.BlockCopy(metadataMagic, 0, code, metadataOffset, metadataMagic.Length);
            WriteU32(code, metadataOffset + metadataMagic.Length, image);
            WriteU32(code, metadataOffset + metadataMagic.Length + 4, oldCode);
            WriteU32(code, metadataOffset + metadataMagic.Length + 8, raw);

            byte[] page = new byte[PageSize];
            if (code.Length > page.Length) throw new InvalidDataException("文字边界代码模板大于登记页面。");
            Buffer.BlockCopy(code, 0, page, 0, code.Length);
            int sectionHeader = checked(pe.SectionTableOffset + pe.NumberOfSections * 40);
            WriteSectionHeader(output, sectionHeader, TextBoundsName, checked((uint)code.Length), image,
                PageSize, raw, 0x60000020);
            WriteU16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections + 1)));
            WriteU32(output, pe.PeOffset + 24 + 56, checked(image + PageSize));
            WriteU32(output, pe.PeOffset + 24 + 4, checked(oldCode + PageSize));
            byte[] result = new byte[checked(input.Length + PageSize)];
            Buffer.BlockCopy(output, 0, result, 0, output.Length);
            Buffer.BlockCopy(page, 0, result, input.Length, page.Length);
            return result;
        }

        private static byte[] StripFps(byte[] data)
        {
            Dictionary<string, object> contract = GetFpsContract();
            if (String.Equals(ModelEditService.Sha256(data), FpsOriginalSha256, StringComparison.OrdinalIgnoreCase))
                return StripLegacyFpsCandidate(data, contract);

            PeImageInfo pe = ParseContractPe(data, "60FPS");
            List<string> names = pe.Sections.Select(section => section.Name).ToList();
            if (!names.Any(name => name == FpsCodeName || name == FpsStateName)) return (byte[])data.Clone();
            if (names.Count < 2 || names[names.Count - 2] != FpsCodeName || names[names.Count - 1] != FpsStateName ||
                names.Count(name => name == FpsCodeName) != 1 || names.Count(name => name == FpsStateName) != 1)
                throw new InvalidDataException("60FPS代码／状态节必须完整且唯一地位于末尾。");

            PeSectionHeader codeSection = pe.Sections[pe.Sections.Count - 2];
            int raw = CheckedInt(codeSection.PointerToRawData, "60FPS Raw 地址");
            int header = checked(pe.SectionTableOffset + (pe.NumberOfSections - 2) * 40);
            byte[] recoveryMagic = Magic8(ReadString(contract, "recovery_magic"));
            int recoveryOffset = ReadInt(contract, "recovery_offset");
            if (raw < header + 80 || raw % PageSize != 0 || data.Length != checked(raw + PageSize) ||
                !Matches(data, checked(raw + recoveryOffset), recoveryMagic))
                throw new InvalidDataException("60FPS尾部长度或恢复描述不符。");

            int metadata = checked(raw + recoveryOffset + recoveryMagic.Length);
            uint oldImage = ReadU32(data, metadata);
            uint oldCode = ReadU32(data, metadata + 4);
            uint oldBss = ReadU32(data, metadata + 8);
            uint oldLength = ReadU32(data, metadata + 12);
            if (oldLength != (uint)raw) throw new InvalidDataException("60FPS恢复长度不符。");

            byte[] output = new byte[raw];
            Buffer.BlockCopy(data, 0, output, 0, raw);
            Array.Clear(output, header, 80);
            WriteU16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections - 2)));
            WriteU32(output, pe.PeOffset + 24 + 56, oldImage);
            WriteU32(output, pe.PeOffset + 24 + 4, oldCode);
            WriteU32(output, pe.PeOffset + 24 + 12, oldBss);
            foreach (FpsHook hook in ReadFpsHooks(contract))
            {
                int offset = OffsetForVa(pe.Sections.Take(pe.Sections.Count - 2), hook.Va,
                    hook.Before.Length, "60FPS");
                Buffer.BlockCopy(hook.Before, 0, output, offset, hook.Before.Length);
            }
            if (!Equal(AttachFps(output), data))
                throw new InvalidDataException("60FPS代码、钩子、节表或恢复描述包含未知修改。");
            return output;
        }

        private static byte[] StripLegacyFpsCandidate(byte[] data, Dictionary<string, object> contract)
        {
            int length = ReadInt(contract, "original_bytes");
            if (data.Length != length) throw new InvalidDataException("已登记60FPS旧候选长度不符。");
            byte[] output = new byte[length];
            Buffer.BlockCopy(data, 0, output, 0, length);
            foreach (object value in ReadArray(contract, "original_edits"))
            {
                Dictionary<string, object> edit = AsObject(value, "60FPS旧版恢复记录");
                int offset = ReadInt(edit, "offset");
                byte[] expected = Hex(ReadString(edit, "after"));
                byte[] restore = Hex(ReadString(edit, "before"));
                if (!Matches(data, offset, expected)) throw new InvalidDataException("已登记60FPS旧候选字节不符。");
                Buffer.BlockCopy(restore, 0, output, offset, restore.Length);
            }
            if (!String.Equals(ModelEditService.Sha256(output), ReadString(contract, "original_sha256"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("已登记60FPS旧候选撤销后基准指纹不符。");
            return output;
        }

        private static byte[] AttachFps(byte[] input)
        {
            Dictionary<string, object> contract = GetFpsContract();
            PeImageInfo pe = ParseContractPe(input, "60FPS");
            if (pe.FindSection(FpsCodeName) != null || pe.FindSection(FpsStateName) != null)
                throw new InvalidDataException("请先核验并剥离已有60FPS区域。");
            ValidateAppendLayout(input, pe, 80, "60FPS");

            uint raw = checked((uint)input.Length);
            uint image = pe.SizeOfImage;
            int optional = pe.PeOffset + 24;
            uint oldCodeSize = ReadU32(input, optional + 4);
            uint oldBssSize = ReadU32(input, optional + 12);
            uint codeVa = checked(ImageBase + image);
            uint stateVa = checked(codeVa + PageSize);
            byte[] code = BuildFpsCode(codeVa, stateVa, ReadFpsHooks(contract));
            byte[] page = new byte[PageSize];
            Buffer.BlockCopy(code, 0, page, 0, code.Length);
            byte[] recoveryMagic = Magic8(ReadString(contract, "recovery_magic"));
            int recoveryOffset = ReadInt(contract, "recovery_offset");
            if (recoveryOffset < 0 || recoveryOffset + recoveryMagic.Length + 16 > page.Length)
                throw new InvalidDataException("60FPS恢复描述超出登记页面。");
            Buffer.BlockCopy(recoveryMagic, 0, page, recoveryOffset, recoveryMagic.Length);
            int recovery = recoveryOffset + recoveryMagic.Length;
            WriteU32(page, recovery, image);
            WriteU32(page, recovery + 4, oldCodeSize);
            WriteU32(page, recovery + 8, oldBssSize);
            WriteU32(page, recovery + 12, raw);

            byte[] output = (byte[])input.Clone();
            FpsHook[] hooks = ReadFpsHooks(contract);
            for (int index = 0; index < hooks.Length; index++)
            {
                FpsHook hook = hooks[index];
                int offset = OffsetForVa(pe.Sections, hook.Va, hook.Before.Length, "60FPS");
                if (!Matches(input, offset, hook.Before)) throw new InvalidDataException("60FPS原钩子包含未登记修改。");
                byte[] jump = NearJump(hook.Va, checked(codeVa + (index == 0 ? 0u : 32u)));
                Buffer.BlockCopy(jump, 0, output, offset, jump.Length);
                for (int pad = jump.Length; pad < hook.Before.Length; pad++) output[offset + pad] = 0x90;
            }

            int sectionHeader = checked(pe.SectionTableOffset + pe.NumberOfSections * 40);
            WriteSectionHeader(output, sectionHeader, FpsCodeName, 152, image, PageSize, raw, 0x60000020);
            WriteSectionHeader(output, sectionHeader + 40, FpsStateName, PageSize,
                checked(image + PageSize), 0, 0, 0xC0000080);
            WriteU16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections + 2)));
            WriteU32(output, optional + 56, checked(image + 2 * PageSize));
            WriteU32(output, optional + 4, checked(oldCodeSize + PageSize));
            WriteU32(output, optional + 12, checked(oldBssSize + PageSize));
            byte[] result = new byte[checked(input.Length + PageSize)];
            Buffer.BlockCopy(output, 0, result, 0, output.Length);
            Buffer.BlockCopy(page, 0, result, input.Length, PageSize);
            return result;
        }

        private static byte[] BuildFpsCode(uint codeVa, uint stateVa, FpsHook[] hooks)
        {
            if (hooks == null || hooks.Length != 2) throw new InvalidDataException("60FPS钩子数量不符。");
            uint period17 = ReadFpsPeriod(GetFpsContract(), 0);
            uint period16 = ReadFpsPeriod(GetFpsContract(), 2);
            List<byte> select = new List<byte> { 0x9c, 0xb8 };
            AppendU32(select, period17);
            select.AddRange(new byte[] { 0x83, 0x3d });
            AppendU32(select, stateVa);
            select.AddRange(new byte[] { 0x02, 0x75, 0x05, 0xb8 });
            AppendU32(select, period16);
            select.Add(0x9d);
            select.AddRange(NearJump(checked(codeVa + (uint)select.Count), checked(hooks[0].Va + 5)));

            List<byte> advance = new List<byte> { 0x9c, 0xff, 0x05 };
            AppendU32(advance, stateVa);
            advance.AddRange(new byte[] { 0x83, 0x3d });
            AppendU32(advance, stateVa);
            advance.AddRange(new byte[] { 0x03, 0x72, 0x0a, 0xc7, 0x05 });
            AppendU32(advance, stateVa);
            AppendU32(advance, 0);
            advance.Add(0x9d);
            advance.AddRange(hooks[1].Before);
            advance.AddRange(NearJump(checked(codeVa + 32u + (uint)advance.Count), checked(hooks[1].Va + (uint)hooks[1].Before.Length)));
            if (select.Count > 32 || advance.Count > 48)
                throw new InvalidDataException("60FPS代码长度超过契约区间。");

            byte[] output = new byte[80];
            Buffer.BlockCopy(select.ToArray(), 0, output, 0, select.Count);
            for (int offset = select.Count; offset < 32; offset++) output[offset] = 0x90;
            Buffer.BlockCopy(advance.ToArray(), 0, output, 32, advance.Count);
            for (int offset = 32 + advance.Count; offset < output.Length; offset++) output[offset] = 0x90;
            return BuildFpsPayloadPrefix(output);
        }

        private static byte[] BuildFpsPayloadPrefix(byte[] code)
        {
            // FPS contract reports the schedule after the marker; code section virtual size is 152.
            byte[] output = new byte[152];
            Buffer.BlockCopy(code, 0, output, 0, Math.Min(80, code.Length));
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("ZFPSC1\0\0"), 0, output, 80, 8);
            WriteU32(output, 88, 60);
            WriteU32(output, 92, 17);
            WriteU32(output, 96, 17);
            WriteU32(output, 100, 16);
            return output;
        }

        private static uint ReadFpsPeriod(Dictionary<string, object> contract, int index)
        {
            object[] periods = ReadArray(contract, "period_ms");
            if (index < 0 || index >= periods.Length)
                throw new InvalidDataException("60FPS时间间隔档位不符。");
            return Convert.ToUInt32(periods[index], System.Globalization.CultureInfo.InvariantCulture);
        }

        private static FpsHook[] ReadFpsHooks(Dictionary<string, object> contract)
        {
            object[] values = ReadArray(contract, "hooks");
            if (values.Length != 2) throw new InvalidDataException("60FPS钩子数量不符。");
            FpsHook[] result = new FpsHook[2];
            uint[] expectedVa = { 0x50C1E0, 0x50C210 };
            string[] expectedBefore = { "b832000000", "891df0c0f900" };
            for (int index = 0; index < values.Length; index++)
            {
                Dictionary<string, object> item = AsObject(values[index], "60FPS钩子");
                uint va = ReadUInt(item, "va");
                byte[] before = Hex(ReadString(item, "before"));
                if (va != expectedVa[index] || !Equal(before, Hex(expectedBefore[index])))
                    throw new InvalidDataException("60FPS契约中的登记钩子字节不符。");
                result[index] = new FpsHook { Va = va, Before = before };
            }
            return result;
        }

        private static PeImageInfo ParseContractPe(byte[] data, string label)
        {
            PeImageInfo pe = PeSectionService.Parse(data);
            int optional = checked(pe.PeOffset + 24);
            ushort coffCharacteristics = BitConverter.ToUInt16(data, pe.PeOffset + 22);
            ushort dllCharacteristics = BitConverter.ToUInt16(data, optional + 70);
            if (pe.NumberOfSections < 1 || pe.NumberOfSections > 32 || pe.ImageBase != ImageBase ||
                (coffCharacteristics & 0x0001) == 0 || (dllCharacteristics & 0x0040) != 0)
                throw new InvalidDataException(label + "仅支持登记的固定基址 PE32 布局。");
            return pe;
        }

        private static void ValidateAppendLayout(byte[] data, PeImageInfo pe, int requiredHeaderBytes, string label)
        {
            if (data.Length % PageSize != 0 || pe.SizeOfImage % PageSize != 0 ||
                pe.NumberOfSections > 32 - (requiredHeaderBytes / 40))
                throw new InvalidDataException(label + "新增节的对齐或数量无效。");
            int header = checked(pe.SectionTableOffset + pe.NumberOfSections * 40);
            uint firstRaw = pe.Sections.Where(section => section.SizeOfRawData != 0)
                .Min(section => section.PointerToRawData);
            if (header + requiredHeaderBytes > Math.Min((long)firstRaw, pe.SizeOfHeaders) ||
                header + requiredHeaderBytes > data.Length ||
                data.Skip(header).Take(requiredHeaderBytes).Any(value => value != 0))
                throw new InvalidDataException(label + "缺少登记的 PE 头部空间。");

            uint maxRawEnd = pe.Sections.Where(section => section.SizeOfRawData != 0)
                .Max(section => checked(section.PointerToRawData + section.SizeOfRawData));
            uint maxRvaEnd = pe.Sections.Max(section => checked(section.VirtualAddress +
                Math.Max(section.VirtualSize, section.SizeOfRawData)));
            uint expectedImage = PeSectionService.AlignUp(maxRvaEnd, PageSize);
            if (maxRawEnd != data.Length || expectedImage != pe.SizeOfImage)
                throw new InvalidDataException(label + "现有节末端、SizeOfImage 或 overlay 不符。");
        }

        private static int OffsetForVa(IEnumerable<PeSectionHeader> sections, uint va, int size, string label)
        {
            if (va < ImageBase) throw new InvalidDataException(label + "钩子 VA 无效。");
            uint rva = va - ImageBase;
            List<uint> matches = new List<uint>();
            foreach (PeSectionHeader section in sections)
            {
                uint end = checked(section.VirtualAddress + section.SizeOfRawData);
                if (section.SizeOfRawData != 0 && rva >= section.VirtualAddress &&
                    rva <= end && checked((ulong)rva + (uint)size) <= end)
                    matches.Add(checked(section.PointerToRawData + rva - section.VirtualAddress));
            }
            if (matches.Count != 1) throw new InvalidDataException(label + "钩子的地址映射不唯一。");
            return CheckedInt(matches[0], label + "钩子偏移");
        }

        private static void WriteSectionHeader(byte[] output, int offset, string name, uint virtualSize,
            uint virtualAddress, uint rawSize, uint rawPointer, uint characteristics)
        {
            byte[] sectionName = Encoding.ASCII.GetBytes(name);
            Buffer.BlockCopy(sectionName, 0, output, offset, sectionName.Length);
            WriteU32(output, offset + 8, virtualSize);
            WriteU32(output, offset + 12, virtualAddress);
            WriteU32(output, offset + 16, rawSize);
            WriteU32(output, offset + 20, rawPointer);
            WriteU32(output, offset + 36, characteristics);
        }

        private static byte[] NearJump(uint sourceVa, uint targetVa)
        {
            long displacement = (long)targetVa - sourceVa - 5L;
            if (displacement < Int32.MinValue || displacement > Int32.MaxValue)
                throw new InvalidDataException("PE相对跳转超出登记的32位范围。");
            byte[] result = new byte[5];
            result[0] = 0xE9;
            WriteU32(result, 1, unchecked((uint)(int)displacement));
            return result;
        }

        private static Dictionary<string, object> GetTextBoundsContract()
        {
            if (textBoundsContract == null)
            {
                textBoundsContract = LoadContract(ExecutableCompatibilityLayerContractData.TextBoundsBase64,
                    ExecutableCompatibilityLayerContractData.TextBoundsSha256, "文字边界");
                if (ReadInt(textBoundsContract, "schema") != 1 ||
                    ReadString(textBoundsContract, "revision") != "popup-inner-width-1" ||
                    ReadArray(textBoundsContract, "hooks").Length != 3)
                    throw new InvalidDataException("文字边界契约结构不符。");
            }
            return textBoundsContract;
        }

        private static Dictionary<string, object> GetFpsContract()
        {
            if (fpsContract == null)
            {
                fpsContract = LoadContract(ExecutableCompatibilityLayerContractData.FpsBase64,
                    ExecutableCompatibilityLayerContractData.FpsSha256, "60FPS");
                object[] periods = ReadArray(fpsContract, "period_ms");
                if (ReadInt(fpsContract, "schema") != 1 || ReadInt(fpsContract, "fps") != 60 ||
                    periods.Length != 3 || Convert.ToInt32(periods[0]) != 17 ||
                    Convert.ToInt32(periods[1]) != 17 || Convert.ToInt32(periods[2]) != 16 ||
                    ReadFpsHooks(fpsContract).Length != 2)
                    throw new InvalidDataException("60FPS契约结构不符。");
            }
            return fpsContract;
        }

        private static Dictionary<string, object> GetUncappedContract()
        {
            if (uncappedContract == null)
            {
                uncappedContract = LoadContract(ExecutableCompatibilityLayerContractData.UncappedBase64,
                    ExecutableCompatibilityLayerContractData.UncappedSha256, "解除帧率上限");
                if (ReadInt(uncappedContract, "schema") != 1 ||
                    ReadString(uncappedContract, "revision") != "uncapped-submit-1" ||
                    ReadUInt(uncappedContract, "va") != 0x50C1F6 ||
                    ReadString(uncappedContract, "before") != "75" || ReadString(uncappedContract, "after") != "eb" ||
                    !Convert.ToBoolean(uncappedContract["exclusive_with_legacy_fps"]))
                    throw new InvalidDataException("解除帧率上限契约结构不符。");
            }
            return uncappedContract;
        }

        private static Dictionary<string, object> LoadContract(string base64, string expectedSha256, string label)
        {
            byte[] raw = Convert.FromBase64String(base64);
            if (!String.Equals(ModelEditService.Sha256(raw), expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(label + "契约指纹不符。");
            JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
            Dictionary<string, object> root = serializer.DeserializeObject(Encoding.UTF8.GetString(raw)) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException(label + "契约格式无效。");
            return root;
        }

        private static Dictionary<string, object> AsObject(object value, string field)
        {
            Dictionary<string, object> result = value as Dictionary<string, object>;
            if (result == null) throw new InvalidDataException(field + "必须是对象。");
            return result;
        }

        private static object[] ReadArray(Dictionary<string, object> item, string key)
        {
            object value;
            object[] result = item.TryGetValue(key, out value) ? value as object[] : null;
            if (result == null) throw new InvalidDataException("兼容契约缺少数组字段：" + key);
            return result;
        }

        private static string ReadString(Dictionary<string, object> item, string key)
        {
            object value;
            if (!item.TryGetValue(key, out value) || value == null)
                throw new InvalidDataException("兼容契约缺少文本字段：" + key);
            return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static int ReadInt(Dictionary<string, object> item, string key)
        {
            object value;
            if (!item.TryGetValue(key, out value)) throw new InvalidDataException("兼容契约缺少整数：" + key);
            return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static uint ReadUInt(Dictionary<string, object> item, string key)
        {
            object value;
            if (!item.TryGetValue(key, out value)) throw new InvalidDataException("兼容契约缺少无符号整数：" + key);
            return Convert.ToUInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static byte[] Hex(string value)
        {
            if (value == null) throw new InvalidDataException("兼容契约中的十六进制字节为空。");
            string[] tokens = value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            bool separated = value.Any(Char.IsWhiteSpace);
            List<string> bytes = new List<string>();
            if (separated)
            {
                foreach (string token in tokens)
                {
                    if (token.Length != 2) throw new InvalidDataException("兼容契约的空白分隔十六进制必须逐字节书写。");
                    bytes.Add(token);
                }
            }
            else
            {
                if ((value.Length & 1) != 0) throw new InvalidDataException("兼容契约含有奇数位十六进制字节。");
                for (int offset = 0; offset < value.Length; offset += 2)
                    bytes.Add(value.Substring(offset, 2));
            }

            byte[] result = new byte[bytes.Count];
            try
            {
                for (int index = 0; index < bytes.Count; index++)
                    result[index] = Byte.Parse(bytes[index], System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture);
            }
            catch (FormatException error)
            {
                throw new InvalidDataException("兼容契约包含无效十六进制字节。", error);
            }
            catch (OverflowException error)
            {
                throw new InvalidDataException("兼容契约十六进制字节超出范围。", error);
            }
            return result;
        }

        private static byte[] Magic8(string value)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(value);
            if (bytes.Length > 8) throw new InvalidDataException("PE标识长度超出8字节。");
            byte[] result = new byte[8];
            Buffer.BlockCopy(bytes, 0, result, 0, bytes.Length);
            return result;
        }

        private static bool Matches(byte[] data, int offset, byte[] expected)
        {
            if (data == null || expected == null || offset < 0 || offset > data.Length - expected.Length) return false;
            for (int index = 0; index < expected.Length; index++)
                if (data[offset + index] != expected[index]) return false;
            return true;
        }

        private static bool Equal(byte[] left, byte[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            for (int index = 0; index < left.Length; index++) if (left[index] != right[index]) return false;
            return true;
        }

        private static int CheckedInt(uint value, string label)
        {
            if (value > Int32.MaxValue) throw new InvalidDataException(label + "超出支持范围。");
            return (int)value;
        }

        private static uint ReadU32(byte[] data, int offset) { return BitConverter.ToUInt32(data, offset); }
        private static void WriteU32(byte[] data, int offset, uint value)
        { Buffer.BlockCopy(BitConverter.GetBytes(value), 0, data, offset, 4); }
        private static void WriteU16(byte[] data, int offset, ushort value)
        { Buffer.BlockCopy(BitConverter.GetBytes(value), 0, data, offset, 2); }

        private static void AppendU32(List<byte> output, uint value)
        { output.AddRange(BitConverter.GetBytes(value)); }
    }
}
