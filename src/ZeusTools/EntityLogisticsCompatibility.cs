using System;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    internal static partial class ExecutableCompatibilityLayers
    {
        // Decoded from the compiled 0.8-beta recipes by T157/derive-entity.py.
        // Explicit sites are shared by both families and all supported tiers.
        private static readonly int[] LogisticsEntityOffsets = { 13153,13160,13205,13212,13281,13288,13333,13340,13607,13857,13975,14103,14611,15076,15083,16389,16467,16501,16582,16613,16694,16725,16806,16837,16896,16904,16949,17011,17019,17061,17123,17131,17173,17235,17243,17285,17372,17397,17487,17509,17599,17621,17711,17733,17823,17845,17935,17957,18047,18069,18159,18332,18341,18351,19277,19284,19295,19303,20024,20031,20041,21045,21280,21819,21830,21841,22131,22142,22153,22164,22170,22200,22211,22222,22233,22239,22308,22329,22544,22683,22700,23312,23324,23387,23440,23452,23515,23557,23567,23607,23624,23696,23824,23834,24351 };
        private static readonly uint[] LogisticsEntityTargets = { 196U,196U,196U,196U,196U,196U,196U,196U,116U,116U,116U,116U,116U,116U,116U,104U,14U,104U,14U,104U,14U,104U,14U,104U,116U,14U,104U,116U,14U,104U,116U,14U,104U,116U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,14U,10U,90U,116U,94U,116U,14U,116U,94U,14U,196U,116U,20U,22U,90U,104U,94U,116U,90U,122U,104U,94U,116U,90U,122U,14U,14U,116U,116U,90U,116U,90U,116U,116U,90U,116U,116U,90U,116U,14U,116U,116U,94U,0U };
        // T182: reachable compiled operands, including the persistent runtime.
        private static readonly int[] LegacyRuntimeEntityOffsets = { 13153,13160,13205,13212,13281,13288,13333,13340,13607,13857,13975,14103,14611,15076,15083,16389,16467,16501,16582,16613,16694,16725,16806,16837,16896,16904,16949,17011,17019,17061,17123,17131,17173,17235,17243,17285,17372,17397,17487,17509,17599,17621,17711,17733,17823,17845,17935,17957,18047,18069,18159,18332,18341,18351,21045,21819,21830,21841,22131,22142,22153,22164,22170,22200,22211,22222,22233,22239,22353,22374,22683,22700,23312,23324,23387,23440,23452,23515,23557,23567,23607,23624,23696,23824,23834,24351,32774,33919,34890,34993,35364,35467,35930,36033,37152,37255,37496,37599,37898,38010,38984,39027,39946,39958,40226,40281,41000,41743,42019,42647,42654,42678,42686,43039,43045,43099,43113,44559,45062,45127,45218,45576,45674,46096,46103 };
        private static readonly uint[] LegacyRuntimeEntityTargets = { 196U,196U,196U,196U,196U,196U,196U,196U,116U,116U,116U,116U,116U,116U,116U,104U,14U,104U,14U,104U,14U,104U,14U,104U,116U,14U,104U,116U,14U,104U,116U,14U,104U,116U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,14U,10U,90U,196U,20U,22U,90U,104U,94U,116U,90U,122U,104U,94U,116U,90U,122U,14U,14U,116U,90U,116U,90U,116U,116U,90U,116U,116U,90U,116U,14U,116U,116U,94U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,116U,94U,116U,14U,94U,122U,116U,14U,0U,0U,0U,132U,0U,0U,90U,90U };
        // T184: decoded from the reachable current emitted instructions.
        private static readonly int[] V3LogisticsEntityOffsets = { 13153,13160,13205,13212,13281,13288,13333,13340,13607,13857,13975,14103,14611,15076,15083,16389,16467,16501,16582,16613,16694,16725,16806,16837,16896,16904,16949,17011,17019,17061,17123,17131,17173,17235,17243,17285,17372,17397,17487,17509,17599,17621,17711,17733,17823,17845,17935,17957,18047,18069,18159,18332,18341,18351,21045,21853,21864,21875,22165,22176,22187,22198,22204,22234,22245,22256,22267,22273,22387,22408,22683,22700,23312,23324,23387,23440,23452,23515,23557,23567,23607,23624,23696,23824,23834,24351,32774,33935,34890,34993,35364,35467,35930,36033,37152,37255,37496,37599,37898,38010,38984,39027,39946,39958,40226,40281,41000,41743,42019,42647,42654,42678,42686,43039,43045,43099,43113,44559,45062,45127,45218,45576,45674,46096,46103,46406 };
        private static readonly uint[] V3LogisticsEntityTargets = { 196U,196U,196U,196U,196U,196U,196U,196U,116U,116U,116U,116U,116U,116U,116U,104U,14U,104U,14U,104U,14U,104U,14U,104U,116U,14U,104U,116U,14U,104U,116U,14U,104U,116U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,104U,14U,14U,10U,90U,196U,20U,22U,90U,104U,94U,116U,90U,122U,104U,94U,116U,90U,122U,14U,14U,116U,90U,116U,90U,116U,116U,90U,116U,116U,90U,116U,14U,116U,116U,94U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,0U,116U,94U,116U,14U,94U,122U,116U,14U,0U,0U,0U,132U,0U,0U,90U,90U,0U };
        private static readonly uint[][] LogisticsEntityHooks = {
            new uint[] { 740824U,14608U,9U,233U },
            new uint[] { 742535U,15072U,17U,233U },
            new uint[] { 769658U,23552U,7U,233U },
            new uint[] { 848118U,16384U,7U,233U },
            new uint[] { 848203U,16496U,7U,233U },
            new uint[] { 848288U,16608U,7U,233U },
            new uint[] { 848369U,16720U,7U,233U },
            new uint[] { 848828U,16832U,7U,233U },
            new uint[] { 848935U,16944U,7U,233U },
            new uint[] { 849032U,17056U,7U,233U },
            new uint[] { 849126U,17168U,7U,233U },
            new uint[] { 849523U,17280U,7U,233U },
            new uint[] { 849612U,17392U,7U,233U },
            new uint[] { 849701U,17504U,7U,233U },
            new uint[] { 849790U,17616U,7U,233U },
            new uint[] { 849879U,17728U,7U,233U },
            new uint[] { 849968U,17840U,7U,233U },
            new uint[] { 850053U,17952U,7U,233U },
            new uint[] { 850131U,18064U,7U,233U },
            new uint[] { 850827U,13120U,40U,233U },
            new uint[] { 851179U,13248U,40U,233U }
        };

        // Frozen exact historical operands; market generators have been removed.
        private static readonly int[] V4LogisticsEntityOffsets = FrozenMarketRecovery.LogisticsMap("V4").offsets;
        private static readonly uint[] V4LogisticsEntityTargets = FrozenMarketRecovery.LogisticsMap("V4").targets;
        private static readonly int[] V5LogisticsEntityOffsets = FrozenMarketRecovery.LogisticsMap("V5").offsets;
        private static readonly uint[] V5LogisticsEntityTargets = FrozenMarketRecovery.LogisticsMap("V5").targets;
        private static readonly int[] V6LogisticsEntityOffsets = FrozenMarketRecovery.LogisticsMap("V6").offsets;
        private static readonly uint[] V6LogisticsEntityTargets = FrozenMarketRecovery.LogisticsMap("V6").targets;
        private static readonly int[] CurrentLogisticsEntityOffsets = FrozenMarketRecovery.LogisticsMap("Current").offsets;
        private static readonly uint[] CurrentLogisticsEntityTargets = FrozenMarketRecovery.LogisticsMap("Current").targets;
        private static readonly uint[][] CurrentLogisticsEntityHooks = {
            new uint[] { 837868U,45056U,7U,233U },
        };

        private static bool IsLogisticsEntityOperandReplaced(uint va, byte[] data, PeImageInfo pe)
        {
            if (pe.ContainerSection == null) return false;
            MarketStockGeneration3.Recipe current;
            if (CurrentMarketRecipe(data,pe,out current)) {
                foreach(int[] hook in current.HookSpans) {
                    uint start=ImageBase+(uint)hook[0];
                    if(va>=start && va+4<=start+(uint)hook[1] && Matches(data,hook[0],PeSectionService.JumpWithPadding((uint)hook[0],pe.ContainerSection.VirtualAddress+(uint)hook[2],hook[1])))return true;
                }
            }
            foreach (uint[] hook in LogisticsEntityHooks.Concat(CurrentLogisticsEntityHooks))
            {
                uint start = ImageBase + hook[0];
                if (va < start || va + 4 > start + hook[2]) continue;
                byte[] expected = PeSectionService.JumpWithPadding(hook[0],
                    pe.ContainerSection.VirtualAddress + hook[1], checked((int)hook[2]));
                expected[0] = checked((byte)hook[3]);
                int pos = OffsetForVa(pe.Sections,start,expected.Length,"物流实体钩子");
                if (Matches(data,pos,expected)) return true;
            }
            return false;
        }

        private static readonly int[] TradeEntityOffsets = { 0x3913, 0x3AE4, 0x3AEB };

        // Generation3 owns the market slots, not the independent trade component.
        // An old emitter left all three trade operands canonical. Accept that
        // exact whole slot on restore only; StripEntityCapacity verifies its SHA
        // and recreates the complete historical image before returning any bytes.
        private static bool RelocateCurrentTradeEntities(byte[] data, PeImageInfo pe, uint records, bool restore)
        {
            int raw = CheckedInt(pe.ContainerSection.PointerToRawData, "贸易实体代码");
            byte[] slot = data.Skip(raw + 0x3800).Take(0x400).ToArray();
            if (slot.All(b => b == 0)) return false;
            bool canonical = TradeEntityOffsets.All(at => ReadU32(data, raw + at) == 0xDBD7FCU);
            bool expanded = TradeEntityOffsets.All(at => ReadU32(data, raw + at) == checked(records + 0x74U));
            if ((!restore && !canonical) || (restore && !canonical && !expanded))
                throw new InvalidDataException("贸易实体引用含未知或混合地址。");
            foreach (int at in TradeEntityOffsets) WriteU32(slot, at - 0x3800, 0xDBD7FCU);
            var family = pe.ContainerSection.VirtualAddress == PeSectionService.EngGogContainerRva
                ? GameVersionFamily.EngGog : GameVersionFamily.ChineseCompact;
            var definition = TradeLogisticsPatchCatalog.CreateDefinitions(family).Single();
            int matches = definition.Variants.Concat(definition.LegacyRecognitionVariants).Count(v =>
                v.Ranges.Any(r => r.FileOffset == raw + 0x3800 && r.Length == slot.Length && Equal(r.PatchedBytes, slot)));
            if (matches != 1) throw new InvalidDataException("贸易实体完整代码未登记。");
            foreach (int at in TradeEntityOffsets) WriteU32(data, raw + at, restore ? 0xDBD7FCU : checked(records + 0x74U));
            return restore && canonical;
        }

        private static bool RelocateLogisticsEntities(byte[] data, PeImageInfo pe, uint records, bool restore)
        {
            if (pe.ContainerSection == null) return false;
            int raw = CheckedInt(pe.ContainerSection.PointerToRawData,"物流实体代码");
            MarketStockGeneration3.Recipe current;
            if(CurrentMarketRecipe(data,pe,out current)) {
                foreach(var site in current.Entities) {
                    int pos=raw+site.Key;uint expected=(restore?records:0xDBD788U)+site.Value;
                    if(ReadU32(data,pos)!=expected)throw new InvalidDataException("新市场实体引用含未知修改。");
                    WriteU32(data,pos,(restore?0xDBD788U:records)+site.Value);
                }
                return RelocateCurrentTradeEntities(data, pe, records, restore);
            }
            bool runtime = pe.ContainerSection.SizeOfRawData >= 0xC000 &&
                ReadU32(data,raw+0xBFF0) == 0x3252534DU &&
                (ReadU32(data,raw+0xBFF0+4) == 2 ||
                 ReadU32(data,raw+0xBFF0+4) == 3 ||
                 ReadU32(data,raw+0xBFF0+4) == 4 ||
                 ReadU32(data,raw+0xBFF0+4) == 5 ||
                 ReadU32(data,raw+0xBFF0+4) == 6 ||
                 ReadU32(data,raw+0xBFF0+4) == 7) &&
                Matches(data,0xBBD60,PeSectionService.JumpWithPadding(0xBBD60,
                    pe.ContainerSection.VirtualAddress+0xA400,7));
            // This only selects relocation sites. Complete catalog inspection
            // still rejects unregistered bytes in a marked runtime image.
            uint version = runtime ? ReadU32(data,raw+0xBFF0+4) : 0;
            int[] offsets = runtime ? (version == 2 ? LegacyRuntimeEntityOffsets : version == 3 ? V3LogisticsEntityOffsets : version == 4 ? V4LogisticsEntityOffsets : version == 5 ? V5LogisticsEntityOffsets : version == 6 ? V6LogisticsEntityOffsets : CurrentLogisticsEntityOffsets) : LogisticsEntityOffsets;
            uint[] targets = runtime ? (version == 2 ? LegacyRuntimeEntityTargets : version == 3 ? V3LogisticsEntityTargets : version == 4 ? V4LogisticsEntityTargets : version == 5 ? V5LogisticsEntityTargets : version == 6 ? V6LogisticsEntityTargets : CurrentLogisticsEntityTargets) : LogisticsEntityTargets;
            bool currentSupply = !runtime && IsCurrentMarketSupplyLayout(data, pe, raw);
            for (int i=0;i<offsets.Length;i++)
            {
                int offset = offsets[i];
                // T179 removed the old code-19 Figure cargo read. This operand
                // position now holds a building-only guard, never a Figure VA.
                // Skip it only after the entire replacement slot and hooks match.
                if (offset == 0x5320 && currentSupply) continue;
                if ((uint)(offset+4) > pe.ContainerSection.SizeOfRawData) continue;
                int pos = checked(raw+offset);
                uint actual = ReadU32(data,pos);
                if (actual == 0) continue; // precisely absent component in a registered layout
                uint expected = checked((restore ? records : 0xDBD788U) + targets[i]);
                if (actual != expected) throw new InvalidDataException("物流实体引用含未知修改。");
                WriteU32(data,pos,checked((restore ? 0xDBD788U : records) + targets[i]));
            }
            return false;
        }

        private static bool CurrentMarketRecipe(byte[] data,PeImageInfo pe,out MarketStockGeneration3.Recipe recipe) {
            recipe=null;if(pe.ContainerSection==null || pe.ContainerSection.SizeOfRawData<0xC000)return false;
            int raw=CheckedInt(pe.ContainerSection.PointerToRawData,"新市场组件");
            if(ReadU32(data,raw+0xBFF0)!=0x3352534DU || ReadU32(data,raw+0xBFF4)!=1)return false;
            uint factor=ReadU32(data,raw+0xBFE0);if(factor!=1 && factor!=2 && factor!=4)throw new InvalidDataException("新市场倍率标记未知。");
            recipe=MarketStockGeneration3.GetRecipe(pe.ContainerSection.VirtualAddress,pe.ContainerSection.PointerToRawData,(int)factor);return true;
        }

        private static bool IsCurrentMarketSupplyLayout(byte[] data, PeImageInfo pe, int raw)
        {
            return pe.ContainerSection.SizeOfRawData >= 0x5500 &&
                FrozenMarketRecovery.IsSupplyLayout(data, pe.ContainerSection.VirtualAddress);
        }
    }
}
