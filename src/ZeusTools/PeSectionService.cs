using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;

namespace ZeusTweaker
{
    public sealed class PeSectionHeader
    {
        public string Name { get; private set; }
        public uint VirtualSize { get; private set; }
        public uint VirtualAddress { get; private set; }
        public uint SizeOfRawData { get; private set; }
        public uint PointerToRawData { get; private set; }
        public uint Characteristics { get; private set; }
        public bool HasUnexpectedAuxiliaryFields { get; private set; }

        public PeSectionHeader(string name, uint virtualSize, uint virtualAddress,
            uint sizeOfRawData, uint pointerToRawData, uint characteristics, bool hasUnexpectedAuxiliaryFields = false)
        {
            Name = name ?? String.Empty;
            VirtualSize = virtualSize;
            VirtualAddress = virtualAddress;
            SizeOfRawData = sizeOfRawData;
            PointerToRawData = pointerToRawData;
            Characteristics = characteristics;
            HasUnexpectedAuxiliaryFields = hasUnexpectedAuxiliaryFields;
        }

        public bool ContainsRva(uint rva)
        {
            uint end = checked(VirtualAddress + VirtualSize);
            return rva >= VirtualAddress && rva < end;
        }

        public bool ContainsRvaInRawData(uint rva)
        {
            uint end = checked(VirtualAddress + SizeOfRawData);
            return rva >= VirtualAddress && rva < end;
        }

        public bool ContainsFileOffset(uint fileOffset)
        {
            uint end = checked(PointerToRawData + SizeOfRawData);
            return fileOffset >= PointerToRawData && fileOffset < end;
        }

        public uint RvaToFileOffset(uint rva)
        {
            if (!ContainsRvaInRawData(rva))
                throw new ArgumentOutOfRangeException("rva", "RVA 0x" + rva.ToString("X8") + " 未落入节 " + Name + " 的 Raw 数据区（可能是 virtual-only 空间）。");
            return checked(PointerToRawData + checked(rva - VirtualAddress));
        }

        public uint FileOffsetToRva(uint fileOffset)
        {
            if (!ContainsFileOffset(fileOffset))
                throw new ArgumentOutOfRangeException("fileOffset", "文件偏移 0x" + fileOffset.ToString("X8") + " 不在节 " + Name + " 范围内。");
            return checked(VirtualAddress + checked(fileOffset - PointerToRawData));
        }
    }

    public sealed class PeImageInfo
    {
        public int PeOffset { get; private set; }
        public int NumberOfSections { get; private set; }
        public int SizeOfOptionalHeader { get; private set; }
        public uint ImageBase { get; private set; }
        public uint SectionAlignment { get; private set; }
        public uint FileAlignment { get; private set; }
        public uint SizeOfImage { get; private set; }
        public uint SizeOfHeaders { get; private set; }
        public int SectionTableOffset { get; private set; }
        public int AvailableHeaderSlackBytes { get; private set; }
        public ReadOnlyCollection<PeSectionHeader> Sections { get; private set; }

        public bool HasContainerSection
        {
            get { return FindSection(PeSectionService.ContainerSectionName) != null; }
        }

        public PeSectionHeader ContainerSection
        {
            get { return FindSection(PeSectionService.ContainerSectionName); }
        }

        public PeImageInfo(int peOffset, int numberOfSections, int sizeOfOptionalHeader,
            uint imageBase, uint sectionAlignment, uint fileAlignment, uint sizeOfImage,
            uint sizeOfHeaders, int sectionTableOffset, int availableHeaderSlackBytes,
            IList<PeSectionHeader> sections)
        {
            PeOffset = peOffset;
            NumberOfSections = numberOfSections;
            SizeOfOptionalHeader = sizeOfOptionalHeader;
            ImageBase = imageBase;
            SectionAlignment = sectionAlignment;
            FileAlignment = fileAlignment;
            SizeOfImage = sizeOfImage;
            SizeOfHeaders = sizeOfHeaders;
            SectionTableOffset = sectionTableOffset;
            AvailableHeaderSlackBytes = availableHeaderSlackBytes;
            Sections = new ReadOnlyCollection<PeSectionHeader>(new List<PeSectionHeader>(sections));
        }

        public PeSectionHeader FindSection(string name)
        {
            foreach (PeSectionHeader sec in Sections)
            {
                if (String.Equals(sec.Name, name, StringComparison.OrdinalIgnoreCase))
                    return sec;
            }
            return null;
        }

        public uint RvaToFileOffset(uint rva)
        {
            foreach (PeSectionHeader sec in Sections)
            {
                if (sec.ContainsRvaInRawData(rva))
                    return sec.RvaToFileOffset(rva);
            }
            throw new ArgumentOutOfRangeException("rva", "无法将 RVA 0x" + rva.ToString("X8") + " 映射到任何已登记 PE 节的有效文件偏移（可能在虚拟未分配区）。");
        }

        public uint FileOffsetToRva(uint fileOffset)
        {
            foreach (PeSectionHeader sec in Sections)
            {
                if (sec.ContainsFileOffset(fileOffset))
                    return sec.FileOffsetToRva(fileOffset);
            }
            throw new ArgumentOutOfRangeException("fileOffset", "无法将文件偏移 0x" + fileOffset.ToString("X8") + " 映射到任何已登记 PE 节的 RVA。");
        }
    }

    public static class PeSectionService
    {
        public const string ContainerSectionName = ".ztw01";
        public const uint LegacyContainerVirtualSize = 0x1000;
        public const uint LegacyContainerRawSize = 0x1000;
        public const uint PreviousContainerSize = 0x3000;
        public const uint Previous24ContainerSize = 0x6000;
        public const uint Previous32ContainerSize = 0x8000;
        public const uint ContainerVirtualSize = 0xC000;
        public const uint ContainerRawSize = 0xC000;
        public const int ResidentialRegionStart = 0x1000;
        public const int ResidentialRegionEnd = 0x1800;
        public const int IndustryRegionStart = 0x1800;
        public const int IndustryRegionEnd = 0x2800;
        public const int ContainerPaddingStart = 0x2800;
        // Competition participation owns 0xA8..0xBE; the remaining byte stays unallocated.
        public const int UnallocatedGapStart = 0xBF;
        public const int UnallocatedGapEnd = 0xC0;
        public const uint ContainerCharacteristics = 0x60000020; // CNT_CODE | MEM_EXECUTE | MEM_READ

        public const uint EngGogContainerRva = 0x01211000;
        public const uint EngGogContainerFileOffset = 0x00269000;

        public const uint ChineseCompactContainerRva = 0x019F4000;
        public const uint ChineseCompactContainerFileOffset = 0x00526000;

        public static PeImageInfo Parse(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException("bytes");
            if (bytes.Length < 0x200) throw new InvalidDataException("文件长度不足以构成有效 PE 映像。");

            // DOS Header
            if (bytes[0] != 0x4D || bytes[1] != 0x5A) // 'MZ'
                throw new InvalidDataException("文件缺少有效 MZ DOS 头。");

            int peOffset = BitConverter.ToInt32(bytes, 0x3C);
            if (peOffset < 0x40 || peOffset > bytes.Length - 0x100)
                throw new InvalidDataException("无效的 PE 头偏移量 (e_lfanew)。");

            // PE Signature
            if (bytes[peOffset] != 0x50 || bytes[peOffset + 1] != 0x45 ||
                bytes[peOffset + 2] != 0x00 || bytes[peOffset + 3] != 0x00) // 'PE\0\0'
                throw new InvalidDataException("文件缺少有效 PE 签名。");

            int coffOffset = checked(peOffset + 4);
            ushort machine = BitConverter.ToUInt16(bytes, coffOffset);
            if (machine != 0x014C) // IMAGE_FILE_MACHINE_I386
                throw new InvalidDataException("仅支持 x86 32 位 PE 映像 (Machine=0x14C)。");

            ushort numSections = BitConverter.ToUInt16(bytes, checked(coffOffset + 2));
            ushort optHeaderSize = BitConverter.ToUInt16(bytes, checked(coffOffset + 16));

            int optOffset = checked(coffOffset + 20);
            ushort magic = BitConverter.ToUInt16(bytes, optOffset);
            if (magic != 0x010B) // PE32
                throw new InvalidDataException("仅支持 PE32 格式 (Magic=0x10B)。");

            uint imageBase = BitConverter.ToUInt32(bytes, checked(optOffset + 28));
            uint sectionAlignment = BitConverter.ToUInt32(bytes, checked(optOffset + 32));
            uint fileAlignment = BitConverter.ToUInt32(bytes, checked(optOffset + 36));
            uint sizeOfImage = BitConverter.ToUInt32(bytes, checked(optOffset + 56));
            uint sizeOfHeaders = BitConverter.ToUInt32(bytes, checked(optOffset + 60));

            if (sectionAlignment != 0x1000 || fileAlignment != 0x1000)
                throw new InvalidDataException("仅支持节对齐与文件对齐均为 0x1000 的目标游戏映像。");

            int secTableOffset = checked(optOffset + optHeaderSize);
            int secTableEnd = checked(secTableOffset + checked(numSections * 40));

            uint firstSecRaw = (uint)bytes.Length;
            List<PeSectionHeader> sections = new List<PeSectionHeader>();
            HashSet<string> sectionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            uint lastVirtualEnd = sectionAlignment;
            uint lastRawEnd = fileAlignment;

            for (int i = 0; i < numSections; i++)
            {
                int entryOffset = checked(secTableOffset + checked(i * 40));
                if (checked(entryOffset + 40) > bytes.Length)
                    throw new InvalidDataException("节表项超出文件边界。");

                string name = System.Text.Encoding.ASCII.GetString(bytes, entryOffset, 8).TrimEnd('\0');
                if (!sectionNames.Add(name))
                    throw new InvalidDataException("检测到重复节名：" + name);

                uint vSize = BitConverter.ToUInt32(bytes, checked(entryOffset + 8));
                uint vAddr = BitConverter.ToUInt32(bytes, checked(entryOffset + 12));
                uint rawSize = BitConverter.ToUInt32(bytes, checked(entryOffset + 16));
                uint rawPtr = BitConverter.ToUInt32(bytes, checked(entryOffset + 20));
                uint chars = BitConverter.ToUInt32(bytes, checked(entryOffset + 36));

                if (rawPtr > 0 && rawPtr < firstSecRaw)
                    firstSecRaw = rawPtr;

                // Checked integer range and monotonically increasing address safety checks
                if (vAddr < lastVirtualEnd && i > 0)
                    throw new InvalidDataException("节表虚拟地址未按序递增或存在重叠：" + name);

                if (rawPtr > 0 && rawPtr < lastRawEnd && i > 0)
                    throw new InvalidDataException("节表文件偏移未按序递增或存在重叠：" + name);

                if (rawPtr > 0 && checked(rawPtr + rawSize) > (uint)bytes.Length)
                    throw new InvalidDataException("节表原始数据范围超出文件大小：" + name);

                bool auxiliaryFields = false;
                for (int extra = 24; extra < 36; extra++) auxiliaryFields |= bytes[entryOffset + extra] != 0;
                sections.Add(new PeSectionHeader(name, vSize, vAddr, rawSize, rawPtr, chars, auxiliaryFields));

                uint alignedVSize = AlignUp(vSize, sectionAlignment);
                lastVirtualEnd = checked(vAddr + alignedVSize);
                lastRawEnd = checked(rawPtr + rawSize);
            }

            if (secTableEnd > sizeOfHeaders || secTableEnd > firstSecRaw)
                throw new InvalidDataException("节表边界超出头部大小或第一节数据起点。");

            int headerSlack = checked((int)(Math.Min(sizeOfHeaders, firstSecRaw) - secTableEnd));

            return new PeImageInfo(peOffset, numSections, optHeaderSize, imageBase,
                sectionAlignment, fileAlignment, sizeOfImage, sizeOfHeaders,
                secTableOffset, headerSlack, sections);
        }

        public static bool HasContainerSection(byte[] bytes)
        {
            PeImageInfo info = Parse(bytes);
            return info.HasContainerSection;
        }

        public static byte[] EnsureContainerSection(byte[] input, GameVersionFamily family)
        {
            PeSectionHeader unused;
            return EnsureContainerSection(input, family, out unused);
        }

        public static byte[] EnsureContainerSection(byte[] input, GameVersionFamily family, out PeSectionHeader containerHeader)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (ExecutableCompatibilityLayers.HasAnyAttachedLayer(input))
            {
                byte[] migrated = ExecutableCompatibilityLayers.TransformBasePreservingAttachedLayers(input,
                    delegate(byte[] layerFree)
                    {
                        return EnsureContainerSection(layerFree, family);
                    });
                containerHeader = Parse(migrated).ContainerSection;
                return migrated;
            }
            PeImageInfo info = Parse(input);

            // Repeated application idempotency: if container is already present, reuse it
            if (info.HasContainerSection)
            {
                containerHeader = info.ContainerSection;
                ValidateContainerSection(info, containerHeader, family);
                if (containerHeader.SizeOfRawData != ContainerRawSize)
                {
                    if (HasUnknownContainerBytes(input, containerHeader))
                        throw new InvalidDataException("旧版修改器容器存在未登记的非零字节；禁止扩展。");
                    return ExpandLegacyContainer(input, info, containerHeader, out containerHeader);
                }
                return (byte[])input.Clone();
            }

            // Verify header slack space for one 40-byte section header
            if (info.AvailableHeaderSlackBytes < 40)
            {
                throw new InvalidDataException("PE 头中没有足够的空闲空间容纳新增节表项（剩余 " +
                    info.AvailableHeaderSlackBytes + " 字节，需要 40 字节）。");
            }

            uint expectedRva;
            uint expectedRaw;
            if (family == GameVersionFamily.EngGog)
            {
                expectedRva = EngGogContainerRva;
                expectedRaw = EngGogContainerFileOffset;
            }
            else if (family == GameVersionFamily.ChineseCompact)
            {
                expectedRva = ChineseCompactContainerRva;
                expectedRaw = ChineseCompactContainerFileOffset;
            }
            else
            {
                throw new InvalidOperationException("仅支持在 ENG GOG 或当前 compact 汉化版上添加修改器专用容器节。");
            }

            if (info.Sections.Count == 0)
                throw new InvalidDataException("目标映像缺少现有节表。");

            PeSectionHeader lastSec = info.Sections[info.Sections.Count - 1];
            uint nextRva = AlignUp(checked(lastSec.VirtualAddress + AlignUp(lastSec.VirtualSize, info.SectionAlignment)), info.SectionAlignment);
            uint nextRaw = AlignUp(checked(lastSec.PointerToRawData + lastSec.SizeOfRawData), info.FileAlignment);

            if (nextRva != expectedRva || nextRaw != expectedRaw)
            {
                throw new InvalidDataException("计算得到的容器地址 (RVA=0x" + nextRva.ToString("X8") +
                    ", Raw=0x" + nextRaw.ToString("X8") + ") 与登记的预期容器地址 (RVA=0x" +
                    expectedRva.ToString("X8") + ", Raw=0x" + expectedRaw.ToString("X8") + ") 不符。");
            }

            byte[] output = new byte[checked(input.Length + (int)ContainerRawSize)];
            Buffer.BlockCopy(input, 0, output, 0, input.Length);

            int coffOffset = checked(info.PeOffset + 4);
            int optOffset = checked(coffOffset + 20);

            // Increment NumberOfSections
            ushort newNumSections = checked((ushort)(info.NumberOfSections + 1));
            byte[] numSecBytes = BitConverter.GetBytes(newNumSections);
            output[coffOffset + 2] = numSecBytes[0];
            output[coffOffset + 3] = numSecBytes[1];

            // Update SizeOfImage
            uint newSizeOfImage = checked(expectedRva + AlignUp(ContainerVirtualSize, info.SectionAlignment));
            byte[] sizeOfImageBytes = BitConverter.GetBytes(newSizeOfImage);
            Buffer.BlockCopy(sizeOfImageBytes, 0, output, checked(optOffset + 56), 4);

            // Write 40-byte section header
            int newHeaderOffset = checked(info.SectionTableOffset + checked(info.NumberOfSections * 40));
            byte[] secNameBytes = System.Text.Encoding.ASCII.GetBytes(ContainerSectionName);
            Buffer.BlockCopy(secNameBytes, 0, output, newHeaderOffset, secNameBytes.Length);
            for (int i = secNameBytes.Length; i < 8; i++) output[newHeaderOffset + i] = 0;

            Buffer.BlockCopy(BitConverter.GetBytes(ContainerVirtualSize), 0, output, checked(newHeaderOffset + 8), 4);
            Buffer.BlockCopy(BitConverter.GetBytes(expectedRva), 0, output, checked(newHeaderOffset + 12), 4);
            Buffer.BlockCopy(BitConverter.GetBytes(ContainerRawSize), 0, output, checked(newHeaderOffset + 16), 4);
            Buffer.BlockCopy(BitConverter.GetBytes(expectedRaw), 0, output, checked(newHeaderOffset + 20), 4);
            // Relocations and linenumbers = 0 (offset 24..35 already zero)
            Buffer.BlockCopy(BitConverter.GetBytes(ContainerCharacteristics), 0, output, checked(newHeaderOffset + 36), 4);

            // Raw data appended at end is already 0x00 from array initialization
            containerHeader = new PeSectionHeader(ContainerSectionName, ContainerVirtualSize,
                expectedRva, ContainerRawSize, expectedRaw, ContainerCharacteristics);

            return output;
        }

        public static byte[] StripContainerSection(byte[] input)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (ExecutableCompatibilityLayers.HasAnyAttachedLayer(input))
                return ExecutableCompatibilityLayers.TransformBasePreservingAttachedLayers(input,
                    delegate(byte[] layerFree) { return StripContainerSection(layerFree); });
            PeImageInfo info = Parse(input);
            if (!info.HasContainerSection)
                return (byte[])input.Clone();

            if (info.FindSection(ManagedFrameState.SectionName) != null)
                return StripContainerSection(ManagedFrameState.Remove(input));

            PeSectionHeader container = info.ContainerSection;
            GameVersionFamily family = FamilyForContainer(container);
            ValidateContainerSection(info, container, family);
            if (info.Sections[info.Sections.Count - 1] != container)
                throw new InvalidDataException("修改器专用节不是映像的最后一个节；无法安全剥除。");

            // 检查容器节后是否有未登记的 overlay 数据
            uint containerRawEnd = checked(container.PointerToRawData + container.SizeOfRawData);
            if (input.Length != (int)containerRawEnd)
            {
                throw new InvalidDataException("修改器容器之后检测到未知附加数据 (overlay，长度 " +
                    input.Length + " > " + containerRawEnd + ")；禁止盲截断。");
            }
            if (HasUnknownContainerBytes(input, container))
                throw new InvalidDataException("修改器容器存在未登记的非零字节；禁止剥除或恢复。");

            PeSectionHeader prevSec = info.Sections[info.Sections.Count - 2];
            uint originalSizeOfImage = checked(prevSec.VirtualAddress + AlignUp(prevSec.VirtualSize, info.SectionAlignment));

            byte[] output = new byte[container.PointerToRawData];
            Buffer.BlockCopy(input, 0, output, 0, (int)container.PointerToRawData);

            int coffOffset = checked(info.PeOffset + 4);
            int optOffset = checked(coffOffset + 20);

            // Decrement NumberOfSections
            ushort originalNumSections = checked((ushort)(info.NumberOfSections - 1));
            byte[] numSecBytes = BitConverter.GetBytes(originalNumSections);
            output[coffOffset + 2] = numSecBytes[0];
            output[coffOffset + 3] = numSecBytes[1];

            // Restore SizeOfImage
            byte[] sizeOfImageBytes = BitConverter.GetBytes(originalSizeOfImage);
            Buffer.BlockCopy(sizeOfImageBytes, 0, output, checked(optOffset + 56), 4);

            // 仅置零新增节表的 40 字节，精确还原基准头部，绝不盲抹其余 header padding
            int headerOffset = checked(info.SectionTableOffset + checked((info.NumberOfSections - 1) * 40));
            for (int i = 0; i < 40; i++) output[headerOffset + i] = 0;

            return output;
        }

        public static void ValidateContainerSection(PeImageInfo info, PeSectionHeader container, GameVersionFamily family)
        {
            if (info == null) throw new ArgumentNullException("info");
            if (container == null) throw new ArgumentNullException("container");
            if (family != GameVersionFamily.EngGog && family != GameVersionFamily.ChineseCompact)
                throw new InvalidDataException("当前家族未登记修改器容器。");
            if (container.HasUnexpectedAuxiliaryFields)
                throw new InvalidDataException("修改器节包含未登记的重定位或行号字段。");
            bool frameState = ManagedFrameState.ValidateLayout(info, container);
            if (!frameState && info.Sections[info.Sections.Count - 1] != container)
                throw new InvalidDataException("修改器容器节不是最后一个节。");

            uint expectedRva = (family == GameVersionFamily.EngGog) ? EngGogContainerRva : ChineseCompactContainerRva;
            uint expectedRaw = (family == GameVersionFamily.EngGog) ? EngGogContainerFileOffset : ChineseCompactContainerFileOffset;
            bool currentLayout = container.SizeOfRawData == ContainerRawSize && container.VirtualSize == ContainerVirtualSize;
            bool legacyLayout = container.SizeOfRawData == LegacyContainerRawSize && container.VirtualSize == LegacyContainerVirtualSize;
            bool previousLayout = container.SizeOfRawData == PreviousContainerSize && container.VirtualSize == PreviousContainerSize;
            bool previous24Layout = container.SizeOfRawData == Previous24ContainerSize && container.VirtualSize == Previous24ContainerSize;
            bool previous32Layout = container.SizeOfRawData == Previous32ContainerSize && container.VirtualSize == Previous32ContainerSize;

            if (container.VirtualAddress != expectedRva || container.PointerToRawData != expectedRaw ||
                (!currentLayout && !legacyLayout && !previousLayout && !previous24Layout && !previous32Layout))
            {
                throw new InvalidDataException("存在的修改器容器节地址或大小与当前/历史登记规范不符。");
            }

            if (container.Characteristics != ContainerCharacteristics)
            {
                throw new InvalidDataException("修改器容器节权限标志非法 (0x" + container.Characteristics.ToString("X8") + "，预期 0x60000020)。");
            }

            uint expectedSizeOfImage = checked(expectedRva + AlignUp(container.VirtualSize, info.SectionAlignment) +
                (frameState ? ManagedFrameState.Size : 0));
            if (info.SizeOfImage != expectedSizeOfImage)
            {
                throw new InvalidDataException("SizeOfImage (0x" + info.SizeOfImage.ToString("X8") + ") 与容器节对齐后边界 (0x" + expectedSizeOfImage.ToString("X8") + ") 不符。");
            }
        }

        public static bool HasUnknownContainerBytes(byte[] bytes, PeSectionHeader container, int allocatedLength = TradeStoragePatchCatalog.CodeEnd)
        {
            if (bytes == null || container == null) return true;
            GameVersionFamily family = FamilyForContainer(container);
            if (family == GameVersionFamily.Unknown || !HasSupportedContainerSize(container)) return true;

            int rawStart = checked((int)container.PointerToRawData);
            int rawEnd = checked(rawStart + (int)container.SizeOfRawData);
            if (rawEnd > bytes.Length) return true;

            // Bounds/family/layout remain checked above; the map is immutable recipe metadata.
            return ContainerOwnership.HasUnknownBytes(bytes, container, family);
        }

        private static byte[] ExpandLegacyContainer(byte[] input, PeImageInfo info,
            PeSectionHeader legacyHeader, out PeSectionHeader currentHeader)
        {
            uint legacyEnd = checked(legacyHeader.PointerToRawData + legacyHeader.SizeOfRawData);
            if (info.Sections[info.Sections.Count - 1] != legacyHeader || input.Length != (int)legacyEnd)
                throw new InvalidDataException("旧版修改器容器之后存在未知附加数据；禁止扩展旧节。");

            int extraBytes = checked((int)(ContainerRawSize - legacyHeader.SizeOfRawData));
            byte[] output = new byte[checked(input.Length + extraBytes)];
            Buffer.BlockCopy(input, 0, output, 0, input.Length);

            int headerOffset = checked(info.SectionTableOffset + (info.NumberOfSections - 1) * 40);
            Buffer.BlockCopy(BitConverter.GetBytes(ContainerVirtualSize), 0, output, headerOffset + 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(ContainerRawSize), 0, output, headerOffset + 16, 4);
            uint newSizeOfImage = checked(legacyHeader.VirtualAddress + AlignUp(ContainerVirtualSize, info.SectionAlignment));
            Buffer.BlockCopy(BitConverter.GetBytes(newSizeOfImage), 0, output, info.PeOffset + 24 + 56, 4);

            currentHeader = new PeSectionHeader(ContainerSectionName, ContainerVirtualSize,
                legacyHeader.VirtualAddress, ContainerRawSize, legacyHeader.PointerToRawData,
                legacyHeader.Characteristics);
            return output;
        }

        private static GameVersionFamily FamilyForContainer(PeSectionHeader container)
        {
            if (container == null) return GameVersionFamily.Unknown;
            if (container.VirtualAddress == EngGogContainerRva && container.PointerToRawData == EngGogContainerFileOffset)
                return GameVersionFamily.EngGog;
            if (container.VirtualAddress == ChineseCompactContainerRva && container.PointerToRawData == ChineseCompactContainerFileOffset)
                return GameVersionFamily.ChineseCompact;
            return GameVersionFamily.Unknown;
        }

        private static bool HasSupportedContainerSize(PeSectionHeader container)
        {
            return (container.SizeOfRawData == ContainerRawSize && container.VirtualSize == ContainerVirtualSize) ||
                (container.SizeOfRawData == Previous32ContainerSize && container.VirtualSize == Previous32ContainerSize) ||
                (container.SizeOfRawData == Previous24ContainerSize && container.VirtualSize == Previous24ContainerSize) ||
                (container.SizeOfRawData == PreviousContainerSize && container.VirtualSize == PreviousContainerSize) ||
                (container.SizeOfRawData == LegacyContainerRawSize && container.VirtualSize == LegacyContainerVirtualSize);
        }

        public static uint AlignUp(uint value, uint alignment)
        {
            if (alignment == 0) return value;
            uint remainder = value % alignment;
            return remainder == 0 ? value : checked(value + checked(alignment - remainder));
        }

        public static byte[] NearJump(uint srcRva, uint dstRva)
        {
            long displacement = (long)dstRva - (long)srcRva - 5L;
            if (displacement < int.MinValue || displacement > int.MaxValue)
                throw new OverflowException("x86 相对跳转位移超出 32 位带符号整数范围：" + displacement);
            int disp32 = (int)displacement;
            byte[] result = new byte[5];
            result[0] = 0xE9;
            Buffer.BlockCopy(BitConverter.GetBytes(disp32), 0, result, 1, 4);
            return result;
        }

        public static byte[] NearCall(uint srcRva, uint dstRva)
        {
            long displacement = (long)dstRva - (long)srcRva - 5L;
            if (displacement < int.MinValue || displacement > int.MaxValue)
                throw new OverflowException("x86 相对调用位移超出 32 位带符号整数范围：" + displacement);
            int disp32 = (int)displacement;
            byte[] result = new byte[5];
            result[0] = 0xE8;
            Buffer.BlockCopy(BitConverter.GetBytes(disp32), 0, result, 1, 4);
            return result;
        }

        public static byte[] JumpWithPadding(uint srcRva, uint dstRva, int totalLength)
        {
            if (totalLength < 5) throw new ArgumentOutOfRangeException("totalLength");
            byte[] jump = NearJump(srcRva, dstRva);
            byte[] result = new byte[totalLength];
            Buffer.BlockCopy(jump, 0, result, 0, jump.Length);
            for (int i = 5; i < totalLength; i++) result[i] = 0x90;
            return result;
        }

        public static byte[] Hex(string value)
        {
            string[] parts = value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            byte[] bytes = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++) bytes[i] = Byte.Parse(parts[i], System.Globalization.NumberStyles.HexNumber);
            return bytes;
        }
    }
}
