using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal static partial class ExecutableCompatibilityLayers
    {
        private static bool IsWalkerEntityOperandReplaced(uint va, byte[] data, PeImageInfo pe)
        {
            if(pe.ContainerSection==null) return false;
            foreach(uint[] hook in WalkerSpeedPatchCatalog.Hooks)
            {
                uint start=ImageBase+hook[0];
                if(va<start || va+4>start+hook[2]) continue;
                byte[] expected=PeSectionService.JumpWithPadding(hook[0],pe.ContainerSection.VirtualAddress+hook[1],(int)hook[2]);
                if(Matches(data,OffsetForVa(pe.Sections,start,expected.Length,"行人实体钩子"),expected)) return true;
            }
            return false;
        }
        private static void RelocateWalkerEntities(byte[] data,PeImageInfo pe,uint records,bool restore)
        {
            if(pe.ContainerSection==null) return;
            List<KeyValuePair<int,uint>> refs;
            byte[] current=WalkerSpeedPatchCatalog.BuildCode(pe.ContainerSection.VirtualAddress,out refs);
            int raw=CheckedInt(pe.ContainerSection.PointerToRawData,"行人实体代码");
            // Select the complete current/historical instruction skeleton with
            // only registered entity operands masked; a shared entry prefix is
            // insufficient when a later instruction changes an operand offset.
            Func<byte[],List<KeyValuePair<int,uint>>,bool> coreShape=(code,map)=>
                Enumerable.Range(0,code.Length).All(i=>map.Any(x=>i>=x.Key-WalkerSpeedPatchCatalog.CodeStart && i<x.Key-WalkerSpeedPatchCatalog.CodeStart+4) || data[raw+WalkerSpeedPatchCatalog.CodeStart+i]==code[i]);
            if(WalkerSlotPresent(pe,data,raw,WalkerSpeedPatchCatalog.CodeStart,current.Length) &&
                Enumerable.Range(0,current.Length).Any(i=>data[raw+WalkerSpeedPatchCatalog.CodeStart+i]!=0) && !coreShape(current,refs))
            {
                List<KeyValuePair<int,uint>> legacyRefs;
                byte[] legacy=FrozenMarketRecovery.WalkerShape(pe.ContainerSection.VirtualAddress,"core","WalkerT200Layout",out legacyRefs);
                if(!coreShape(legacy,legacyRefs)) legacy=FrozenMarketRecovery.WalkerShape(pe.ContainerSection.VirtualAddress,"core","WalkerRxFrameLegacyLayout",out legacyRefs);
                if(!coreShape(legacy,legacyRefs)) legacy=FrozenMarketRecovery.WalkerShape(pe.ContainerSection.VirtualAddress,"core","WalkerMarketLegacyLayout",out legacyRefs);
                if(!coreShape(legacy,legacyRefs)) legacy=WalkerSelectiveLegacyLayout.BuildCode(pe.ContainerSection.VirtualAddress,out legacyRefs);
                if(!coreShape(legacy,legacyRefs)) legacy=WalkerFullLegacyLayout.BuildCode(pe.ContainerSection.VirtualAddress,out legacyRefs);
                if(!coreShape(legacy,legacyRefs)) legacy=WalkerLegacyLayout.BuildCode(pe.ContainerSection.VirtualAddress,out legacyRefs);
                if(!coreShape(legacy,legacyRefs))
                    throw new InvalidDataException("行人跟随入口含未知布局。");
                refs=legacyRefs;
            }
            List<KeyValuePair<int,uint>> assistantRefs;
            byte[] assistant=MarketFollowSpeedCode.Build(pe.ContainerSection.VirtualAddress,out assistantRefs);
            int helper=checked(raw+WalkerSpeedPatchCatalog.AssistantStart);
            if(WalkerSlotPresent(pe,data,raw,WalkerSpeedPatchCatalog.AssistantStart,assistant.Length) &&
                !Enumerable.Range(0,assistant.Length).All(i=>data[helper+i]==0))
            {
                // Resolve the full instruction skeleton before relocating.
                // Only emitted absolute entity operands may differ; their
                // actual values are still checked by the loop below.
                Func<byte[],List<KeyValuePair<int,uint>>,bool> shape=(code,map)=>
                    Enumerable.Range(0,code.Length).All(i=>map.Any(x=>
                        i>=x.Key-WalkerSpeedPatchCatalog.AssistantStart &&
                        i<x.Key-WalkerSpeedPatchCatalog.AssistantStart+4) || data[helper+i]==code[i]);
                if(!shape(assistant,assistantRefs))
                {
                    List<KeyValuePair<int,uint>> oldRefs;
                    byte[] old=FrozenMarketRecovery.WalkerShape(pe.ContainerSection.VirtualAddress,"assistant","WalkerT200Layout",out oldRefs);
                    if(!shape(old,oldRefs)) old=FrozenMarketRecovery.WalkerShape(pe.ContainerSection.VirtualAddress,"assistant","WalkerRxFrameLegacyLayout",out oldRefs);
                    if(!shape(old,oldRefs)) old=FrozenMarketRecovery.WalkerShape(pe.ContainerSection.VirtualAddress,"assistant","WalkerMarketLegacyLayout",out oldRefs);
                    if(!shape(old,oldRefs)) old=WalkerAssistantLegacyLayout.BuildAssistantCode(pe.ContainerSection.VirtualAddress,out oldRefs);
                    if(!shape(old,oldRefs)) throw new InvalidDataException("伙计跟随代码含未知布局。");
                    assistantRefs=oldRefs;
                }
                refs.AddRange(assistantRefs);
            }
            List<KeyValuePair<int,uint>> frameRefs;
            byte[] frame=FrozenMarketRecovery.WalkerShape(pe.ContainerSection.VirtualAddress,"frame","MarketTeamFrameV2Layout",out frameRefs);
            int frameRaw=checked(raw+0x7800);
            if(WalkerSlotPresent(pe,data,raw,0x7800,frame.Length) &&
                !Enumerable.Range(0,frame.Length).All(i=>data[frameRaw+i]==0))
            {
                Func<byte[],List<KeyValuePair<int,uint>>,bool> frameShape=(code,map)=>
                    Enumerable.Range(0,code.Length).All(i=>map.Any(x=>i>=x.Key-0x7800 && i<x.Key-0x7800+4) || data[frameRaw+i]==code[i]);
                if(!frameShape(frame,frameRefs))
                    frame=FrozenMarketRecovery.WalkerShape(pe.ContainerSection.VirtualAddress,"frame","MarketTeamFrameV1Layout",out frameRefs);
                if(!frameShape(frame,frameRefs))
                    frame=FrozenMarketRecovery.WalkerShape(pe.ContainerSection.VirtualAddress,"frame","MarketTeamFrameRxLegacyCode",out frameRefs);
                if(!frameShape(frame,frameRefs))
                    throw new InvalidDataException("市场队伍帧代码含未知布局。");
                refs.AddRange(frameRefs);
            }
            foreach(var item in refs)
            {
                if((uint)(item.Key+4)>pe.ContainerSection.SizeOfRawData) continue;
                int pos=checked(raw+item.Key);uint actual=ReadU32(data,pos);
                if(actual==0) continue;
                uint expected=checked((restore ? records : 0xDBD788U)+item.Value);
                if(actual!=expected) throw new InvalidDataException("行人实体引用含未知修改。");
                WriteU32(data,pos,checked((restore ? 0xDBD788U : records)+item.Value));
            }
        }
        private static bool WalkerSlotPresent(PeImageInfo pe,byte[] data,int raw,int slot,int length)
        {
            if((uint)slot >= pe.ContainerSection.SizeOfRawData) return false;
            if((uint)(slot+length) > pe.ContainerSection.SizeOfRawData ||
                (long)raw+slot+length > data.Length)
                throw new InvalidDataException("行人实体代码槽长度不完整。");
            return true;
        }
    }
}
