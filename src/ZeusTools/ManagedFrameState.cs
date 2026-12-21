using System;
using System.IO;
using System.Linq;
using System.Text;

namespace ZeusTweaker
{
    // Transient frame context belongs to a separate zero-initialized RW page.
    // It has no file payload and is never saved in a game record.
    internal static class ManagedFrameState
    {
        internal const string SectionName = ".ztws01";
        internal const uint Size = 0x1000, Characteristics = 0xC0000080;
        internal static uint PointerVa(uint containerRva) { return checked(0x400000U + containerRva + PeSectionService.ContainerVirtualSize); }
        internal static uint PassVa(uint containerRva) { return checked(PointerVa(containerRva) + 4); }
        internal static uint RoundVa(uint containerRva) { return checked(PointerVa(containerRva) + 8); }

        internal static bool ValidateLayout(PeImageInfo pe, PeSectionHeader container)
        {
            PeSectionHeader state = pe.FindSection(SectionName);
            if (state == null) return false;
            if (container == null || pe.Sections.Count < 2 || pe.Sections[pe.Sections.Count - 1] != state ||
                pe.Sections[pe.Sections.Count - 2] != container ||
                container.VirtualSize != PeSectionService.ContainerVirtualSize ||
                state.VirtualAddress != container.VirtualAddress + PeSectionService.ContainerVirtualSize ||
                state.VirtualSize != Size || state.SizeOfRawData != 0 || state.PointerToRawData != 0 ||
                state.Characteristics != Characteristics || state.HasUnexpectedAuxiliaryFields)
                throw new InvalidDataException("修改器帧状态节的位置、大小、RW权限或辅助字段不符。");
            return true;
        }

        private static bool UsesCurrentState(byte[] bytes, PeSectionHeader container)
        {
            // Historical V1/V2: the first unconditional state store is stable in this registered
            // layout. Full instruction/feature matching remains the catalog's job.
            int at = checked((int)container.PointerToRawData + 0x7800 + 0x1C);
            return container.SizeOfRawData >= 0x8000 && at <= bytes.Length - 6 &&
                bytes[at] == 0x89 && bytes[at + 1] == 0x25 &&
                BitConverter.ToUInt32(bytes, at + 2) == PointerVa(container.VirtualAddress);
        }

        internal static void ValidateExecutableState(byte[] bytes, PeImageInfo pe)
        {
            if (pe.ContainerSection == null) return;
            bool present = ValidateLayout(pe, pe.ContainerSection);
            if (present != UsesCurrentState(bytes, pe.ContainerSection))
                throw new InvalidDataException("当前帧代码缺少可写状态节，或状态节没有对应的当前帧代码。");
        }

        internal static byte[] FinishPlan(byte[] input)
        {
            return ExecutableCompatibilityLayers.TransformBasePreservingAttachedLayers(input, delegate(byte[] basis)
            {
                PeImageInfo pe = PeSectionService.Parse(basis);
                if (pe.ContainerSection == null) return basis;
                PeSectionHeader container = pe.ContainerSection;
                GameVersionFamily family = container.VirtualAddress == PeSectionService.EngGogContainerRva
                    ? GameVersionFamily.EngGog : GameVersionFamily.ChineseCompact;
                PeSectionService.ValidateContainerSection(pe, container, family);
                if (Enumerable.Range((int)container.PointerToRawData, (int)container.SizeOfRawData).All(i => basis[i] == 0))
                    return PeSectionService.StripContainerSection(basis);
                if (!UsesCurrentState(basis, container)) return Remove(basis);
                if (pe.FindSection(SectionName) != null) return basis;
                if (pe.AvailableHeaderSlackBytes < 40) throw new InvalidDataException("PE头没有足够的帧状态节空间。");
                int head = checked(pe.SectionTableOffset + pe.NumberOfSections * 40);
                if (Enumerable.Range(head, 40).Any(i => basis[i] != 0))
                    throw new InvalidDataException("新增帧状态节将覆盖未登记头部字节。");
                byte[] output = (byte[])basis.Clone();
                Buffer.BlockCopy(Encoding.ASCII.GetBytes(SectionName), 0, output, head, SectionName.Length);
                Write32(output, head + 8, Size);
                Write32(output, head + 12, checked(container.VirtualAddress + PeSectionService.ContainerVirtualSize));
                Write32(output, head + 36, Characteristics);
                Write16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections + 1)));
                Write32(output, pe.PeOffset + 24 + 56, checked(pe.SizeOfImage + Size));
                Write32(output, pe.PeOffset + 24 + 12, checked(BitConverter.ToUInt32(basis, pe.PeOffset + 24 + 12) + Size));
                return output;
            });
        }

        internal static byte[] Remove(byte[] input)
        {
            PeImageInfo pe = PeSectionService.Parse(input);
            if (pe.FindSection(SectionName) == null) return input;
            ValidateLayout(pe, pe.ContainerSection);
            GameVersionFamily family = pe.ContainerSection.VirtualAddress == PeSectionService.EngGogContainerRva
                ? GameVersionFamily.EngGog : GameVersionFamily.ChineseCompact;
            PeSectionService.ValidateContainerSection(pe, pe.ContainerSection, family);
            uint oldBss = BitConverter.ToUInt32(input, pe.PeOffset + 24 + 12);
            if (oldBss < Size) throw new InvalidDataException("帧状态节的PE未初始化数据大小不符。");
            byte[] output = (byte[])input.Clone();
            int head = checked(pe.SectionTableOffset + (pe.NumberOfSections - 1) * 40);
            Array.Clear(output, head, 40);
            Write16(output, pe.PeOffset + 6, checked((ushort)(pe.NumberOfSections - 1)));
            Write32(output, pe.PeOffset + 24 + 56, checked(pe.ContainerSection.VirtualAddress + PeSectionService.ContainerVirtualSize));
            Write32(output, pe.PeOffset + 24 + 12, oldBss - Size);
            return output;
        }

        private static void Write32(byte[] b, int at, uint value) { Buffer.BlockCopy(BitConverter.GetBytes(value), 0, b, at, 4); }
        private static void Write16(byte[] b, int at, ushort value) { Buffer.BlockCopy(BitConverter.GetBytes(value), 0, b, at, 2); }
    }
}
