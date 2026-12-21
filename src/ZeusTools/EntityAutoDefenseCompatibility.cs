using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    internal static partial class ExecutableCompatibilityLayers
    {
        private static void RelocateAutoDefenseEntities(byte[] data, PeImageInfo pe, uint records, bool restore)
        {
            if (pe.ContainerSection == null) return;
            int raw = CheckedInt(pe.ContainerSection.PointerToRawData, "自动防御代码");
            int slot = AutomaticDefensePatchCatalog.CombatSlot;
            int length = AutomaticDefensePatchCatalog.SlotLength;
            if (!WalkerSlotPresent(pe, data, raw, slot, length)) return;
            if (Enumerable.Range(0, length).All(i => data[raw + slot + i] == 0)) return;
            List<KeyValuePair<int, uint>> refs;
            byte[] code = AutomaticDefensePatchCatalog.BuildCombatCode(pe.ContainerSection.VirtualAddress, out refs);
            for (int i = 0; i < length; i++)
                if (!refs.Any(r => slot + i >= r.Key && slot + i < r.Key + 4) && data[raw + slot + i] != code[i])
                    throw new InvalidDataException("自动防御代码含未知布局。");
            foreach (var r in refs)
            {
                uint expected = checked((restore ? records : 0xDBD788U) + r.Value);
                if (ReadU32(data, raw + r.Key) != expected)
                    throw new InvalidDataException("自动防御实体引用含未知修改。");
                WriteU32(data, raw + r.Key, checked((restore ? 0xDBD788U : records) + r.Value));
            }
        }
    }
}
