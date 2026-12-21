using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    // Installer 1.5 entity relocation, hash-locked. The outermost layer is rebuilt
    // after editing; its saved SHA covers the complete underlying image.
    internal static partial class ExecutableCompatibilityLayers
    {
        internal const string EntityContractSha256 = "5c110d3727f523a71fae2d5e87a760279d6f930d1b94f91a1bdb0ed22675e29c";
        private static Dictionary<string, object> entityContract;
        internal static bool HasEntityCapacity(byte[] data)
        { return HasSection(data, ".zent01") || HasSection(data, ".zens01"); }

        internal static byte[] EntityEditableBytes(byte[] data)
        {
            // Every modifier plan writes plain managed ranges. Leaving animation
            // or text-bounds tails here lets an absent container's nominal raw
            // ranges alias those tails during a full original reset. Strip all
            // strictly verified layers before any range writes; the plan restores
            // the complete original stack after finalizing the inner PE layout.
            return StripAll(data).BaseBytes;
        }

        private static Dictionary<string, object> GetEntityContract()
        {
            if (entityContract == null)
            {
                byte[] raw = CompressedTextResources.ReadBytes(typeof(ExecutableCompatibilityLayers).Assembly,
                    "ZeusTweaker.entity-contract.json");
                if (CompressedTextIdentity.Records["ZeusTweaker.entity-contract.json"].Sha256 != EntityContractSha256)
                    throw new InvalidDataException("实体扩容契约指纹不符。");
                var c = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 }.DeserializeObject(Encoding.UTF8.GetString(raw)) as Dictionary<string, object>;
                if (c == null || ReadInt(c,"schema") != 1 || ReadString(c,"revision") != "entity-2999-localization-1" ||
                    ReadInt(c,"slots") != 3000 || ReadInt(c,"stride") != 388 || ReadInt(c,"route_slots") != 1000 || ReadArray(c,"operands").Length != 11530)
                    throw new InvalidDataException("实体扩容契约结构不符。");
                entityContract = c;
            }
            return entityContract;
        }

        private enum EntityOperandKind { Record, Queue, Literal }
        private sealed class EntityOperand
        {
            internal readonly uint Va, OldValue, Target;
            internal readonly EntityOperandKind Kind;
            internal EntityOperand(Dictionary<string, object> row)
            {
                Va=ReadUInt(row,"va"); OldValue=ReadUInt(row,"old_value"); Target=ReadUInt(row,"target");
                string kind=ReadString(row,"kind");
                if(kind=="record" || kind=="last_record" || kind=="end") Kind=EntityOperandKind.Record;
                else if(kind=="queue") Kind=EntityOperandKind.Queue;
                else if(kind=="literal") Kind=EntityOperandKind.Literal;
                else throw new InvalidDataException("未知实体操作数类型。");
            }
        }
        private sealed class EntityOperandMetadata
        {
            internal readonly EntityOperand[] Operands;
            internal readonly HashSet<uint> Addresses;
            internal EntityOperandMetadata(Dictionary<string, object> contract)
            {
                Operands=ReadArray(contract,"operands").Select(value=>
                    new EntityOperand(AsObject(value,"实体操作数"))).ToArray();
                Addresses=new HashSet<uint>(Operands.Select(row=>row.Va));
            }
        }
        private static readonly object entityOperandGate=new object();
        private static EntityOperandMetadata entityOperandMetadata;
        private static EntityOperandMetadata GetEntityOperands(Dictionary<string, object> contract)
        {
            // Only the hash-verified embedded contract supplies this immutable metadata.
            // Image layout, hook bytes and operand values are still checked per input.
            lock(entityOperandGate)
            {
                if(entityOperandMetadata==null) entityOperandMetadata=new EntityOperandMetadata(contract);
                return entityOperandMetadata;
            }
        }
        private static uint EntityValue(EntityOperand row, uint queue, uint records)
        {
            if(row.Kind==EntityOperandKind.Record) return checked(records+row.Target);
            if(row.Kind==EntityOperandKind.Queue) return checked(queue+row.Target);
            return row.Target;
        }
        private static void AddEntityHookCandidates(HashSet<uint> candidates,
            HashSet<uint> registered, uint start, uint length)
        {
            if(length<4) return;
            for(uint offset=0;offset<=length-4;offset++)
            {
                uint va=checked(start+offset);
                if(registered.Contains(va)) candidates.Add(va);
            }
        }
        private static HashSet<uint> EntityHookCandidates(EntityOperandMetadata metadata,
            byte[] data, PeImageInfo pe)
        {
            var result=new HashSet<uint>();
            if(pe.ContainerSection==null) return result;
            foreach(uint[] hook in LogisticsEntityHooks)
                AddEntityHookCandidates(result,metadata.Addresses,checked(ImageBase+hook[0]),hook[2]);
            foreach(uint[] hook in CurrentLogisticsEntityHooks)
                AddEntityHookCandidates(result,metadata.Addresses,checked(ImageBase+hook[0]),hook[2]);
            foreach(uint[] hook in WalkerSpeedPatchCatalog.Hooks)
                AddEntityHookCandidates(result,metadata.Addresses,checked(ImageBase+hook[0]),hook[2]);
            MarketStockGeneration3.Recipe current;
            if(CurrentMarketRecipe(data,pe,out current)) foreach(int[] hook in current.HookSpans)
                AddEntityHookCandidates(result,metadata.Addresses,checked(ImageBase+(uint)hook[0]),checked((uint)hook[1]));
            return result;
        }

        // These two original wait operands are replaced by registered orchard JMPs.
        // Their entity accesses live in .ztw01 and are relocated below instead.
        private static bool HasOrchardComponent(byte[] data, PeImageInfo pe)
        {
            var container = pe.ContainerSection;
            if (container == null || container.SizeOfRawData <= 9827 + 4) return false;
            var family = container.VirtualAddress == PeSectionService.EngGogContainerRva ? GameVersionFamily.EngGog :
                container.VirtualAddress == PeSectionService.ChineseCompactContainerRva ? GameVersionFamily.ChineseCompact : GameVersionFamily.Unknown;
            if (family == GameVersionFamily.Unknown) throw new InvalidDataException("实体层下修改器节地址未登记。");
            var component = IndustrySupplyPatchCatalog.CreateDefinitions(family).Single(d => d.Id == "internal-industry-orchard");
            var active = component.FindVariant("enabled");
            if (active.Ranges.All(r => Matches(data, r.FileOffset, r.PatchedBytes))) return true;
            if (active.Ranges.All(r => Matches(data, r.FileOffset, r.OriginalBytes))) return false;
            throw new InvalidDataException("实体层下园丁组件字节未登记。");
        }

        // Decoded operand locations from the unchanged 0.8-beta1 component.
        // Slot count 1..2999 uses the same unsigned (ID-1) range guard.
        private static readonly int[] OrchardEntityOffsets = { 7973,9019,9033,9051,9131,9145,9163,9754,9767,9781,9827 };
        private static readonly uint[] OrchardEntityTargets = { 56,56,54,54,56,54,54,14,15,90,94 };
        private static void RelocateOrchard(byte[] data, PeImageInfo pe, uint records, bool restore)
        {
            if (pe.ContainerSection == null) return;
            int raw = CheckedInt(pe.ContainerSection.PointerToRawData,"园丁组件");
            if (pe.ContainerSection.SizeOfRawData <= 9827 + 4) return; // old 4 KiB container has no orchard code
            for (int i=0;i<OrchardEntityOffsets.Length;i++)
            {
                int pos = raw + OrchardEntityOffsets[i];
                uint expected = (restore ? records : 0xDBD788U) + OrchardEntityTargets[i];
                uint actual = ReadU32(data,pos);
                if (actual == 0) continue;
                if (actual != expected) throw new InvalidDataException("园丁实体引用含未知修改。");
                WriteU32(data,pos,(restore ? 0xDBD788U : records) + OrchardEntityTargets[i]);
            }
            int bound = raw + 9735; uint value = ReadU32(data,bound);
            if (value != 0)
            {
                if (value != (restore ? 2998U : 1998U)) throw new InvalidDataException("园丁实体边界含未知修改。");
                WriteU32(data,bound,restore ? 1998U : 2998U);
            }
        }

        internal static byte[] AttachEntityCapacity(byte[] input)
        { return BuildEntityCapacity(input,null); }

        // A known digest is reused only for the private restored buffer in StripEntityCapacity.
        private static byte[] BuildEntityCapacity(byte[] input, byte[] baseHash)
        {
            var c = GetEntityContract(); var pe = ParseContractPe(input,"实体扩容");
            if (HasEntityCapacity(input)) throw new InvalidDataException("请先剥离已有实体扩容。");
            ValidateAppendLayout(input,pe,80,"实体扩容");
            int raw=input.Length, optional=pe.PeOffset+24, head=pe.SectionTableOffset+pe.NumberOfSections*40;
            uint image=pe.SizeOfImage, oldCode=ReadU32(input,optional+4), oldBss=ReadU32(input,optional+12);
            uint codeVa=checked(ImageBase+image), queue=checked(codeVa+PageSize), records=checked(queue+ReadUInt(c,"records_offset")), header=checked(queue+ReadUInt(c,"header_offset"));
            byte[] code=new byte[ReadInt(c,"code_size")]; byte[] template=Hex(ReadString(c,"code_template_hex"));
            Buffer.BlockCopy(template,0,code,0,template.Length);
            foreach(object value in ReadArray(c,"fixups"))
            {
                var f=AsObject(value,"实体保护重定位"); int pos=ReadInt(f,"offset"); string kind=ReadString(f,"kind");
                if(kind=="header") WriteU32(code,pos,checked(header+ReadUInt(f,"target_offset")));
                else if(kind=="rel32") WriteU32(code,pos,unchecked(ReadUInt(f,"target_va")-(codeVa+(uint)pos+4)));
                else throw new InvalidDataException("未知实体保护重定位。");
            }
            int marker=ReadInt(c,"marker_offset"), meta=ReadInt(c,"metadata_offset");
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("ZENTL15\0"),0,code,marker,8);
            uint[] markerValues={3000,388,queue,records,header};
            for(int i=0;i<markerValues.Length;i++) WriteU32(code,marker+8+i*4,markerValues[i]);
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("ZREC150\0"),0,code,meta,8);
            uint[] values={1,3000,388,image,oldCode,oldBss,(uint)raw};
            for(int i=0;i<values.Length;i++) WriteU32(code,meta+8+i*4,values[i]);
            Buffer.BlockCopy(baseHash ?? Hex(ModelEditService.Sha256(input)),0,code,meta+36,32);
            byte[] output=new byte[checked(raw+PageSize)]; Buffer.BlockCopy(input,0,output,0,raw);
            bool orchard=HasOrchardComponent(input,pe);
            EntityOperandMetadata operands=GetEntityOperands(c);
            HashSet<uint> hookCandidates=EntityHookCandidates(operands,input,pe);
            foreach(EntityOperand row in operands.Operands)
            {
                uint va=row.Va;
                if(orchard && (va==0x4AEE66 || va==0x4AEF65)) continue;
                if(hookCandidates.Contains(va) &&
                    (IsLogisticsEntityOperandReplaced(va,input,pe) || IsWalkerEntityOperandReplaced(va,input,pe))) continue;
                int pos=OffsetForVa(pe.Sections,va,4,"实体操作数");
                if(ReadU32(input,pos)!=row.OldValue) throw new InvalidDataException("实体指令存在未知修改：0x"+va.ToString("X8"));
                WriteU32(output,pos,EntityValue(row,queue,records));
            }
            int save=OffsetForVa(pe.Sections,ReadUInt(c,"save_descriptor_va"),20,"实体保存描述");
            if(!Matches(input,save,Hex("0100000088d7db0084010000d007000000000000"))) throw new InvalidDataException("实体保存描述存在未知修改。");
            WriteU32(output,save+4,records); WriteU32(output,save+12,3000);
            foreach(object value in ReadArray(c,"hooks"))
            {
                var h=AsObject(value,"实体钩子"); byte[] before=Hex(ReadString(h,"before")); uint va=ReadUInt(h,"va");
                int pos=OffsetForVa(pe.Sections,va,before.Length,"实体钩子");
                if(!Matches(input,pos,before)) throw new InvalidDataException("实体保护钩子存在未知修改。");
                byte[] jump=NearJump(va,checked(codeVa+ReadUInt(h,"entry_offset"))); jump[0]=(byte)ReadInt(h,"opcode");
                Buffer.BlockCopy(jump,0,output,pos,5); for(int i=5;i<before.Length;i++) output[pos+i]=0x90;
            }
            RelocateOrchard(output,pe,records,false);
            RelocateLogisticsEntities(output,pe,records,false);
            RelocateWalkerEntities(output,pe,records,false);
            RelocateAutoDefenseEntities(output,pe,records,false);
            uint state=ReadUInt(c,"state_bytes");
            WriteSectionHeader(output,head,".zent01",(uint)code.Length,image,PageSize,(uint)raw,0x60000020);
            WriteSectionHeader(output,head+40,".zens01",state,checked(image+PageSize),0,0,0xC0000080);
            WriteU16(output,pe.PeOffset+6,checked((ushort)(pe.NumberOfSections+2)));
            WriteU32(output,optional+56,checked(image+PageSize+state)); WriteU32(output,optional+4,checked(oldCode+PageSize)); WriteU32(output,optional+12,checked(oldBss+state));
            Buffer.BlockCopy(code,0,output,raw,code.Length); return output;
        }

        internal static byte[] StripEntityCapacity(byte[] input)
        {
            if(!HasEntityCapacity(input)) return (byte[])input.Clone();
            var c=GetEntityContract(); var legacy=AsObject(c["legacy_candidate"],"旧实体候选");
            if(input.Length==ReadInt(legacy,"bytes") && ModelEditService.Sha256(input)==ReadString(legacy,"sha256"))
            {
                byte[] original=input.Take(ReadInt(legacy,"original_bytes")).ToArray();
                foreach(object value in ReadArray(legacy,"edits"))
                {
                    var e=AsObject(value,"旧实体恢复"); int pos=ReadInt(e,"offset"); byte[] after=Hex(ReadString(e,"after"));
                    if(!Matches(original,pos,after)) throw new InvalidDataException("旧实体恢复记录不符。");
                    byte[] before=Hex(ReadString(e,"before")); Buffer.BlockCopy(before,0,original,pos,before.Length);
                }
                if(ModelEditService.Sha256(original)!=ReadString(legacy,"original_sha256")) throw new InvalidDataException("旧实体恢复身份不符。");
                return original;
            }
            var pe=ParseContractPe(input,"实体扩容"); var names=pe.Sections.Select(s=>s.Name).ToArray();
            if(names.Length<2 || names[names.Length-2]!=".zent01" || names[names.Length-1]!=".zens01" || names.Count(n=>n==".zent01")!=1 || names.Count(n=>n==".zens01")!=1)
                throw new InvalidDataException("实体扩容两节必须唯一且位于末尾。");
            var section=pe.Sections[pe.Sections.Count-2]; int raw=CheckedInt(section.PointerToRawData,"实体Raw"), head=pe.SectionTableOffset+(pe.NumberOfSections-2)*40;
            int meta=checked(raw+ReadInt(c,"metadata_offset"));
            if(raw<head+80 || raw%PageSize!=0 || input.Length!=checked(raw+PageSize) || !Matches(input,meta,Encoding.ASCII.GetBytes("ZREC150\0"))) throw new InvalidDataException("实体尾部或恢复描述不符。");
            if(ReadU32(input,meta+8)!=1 || ReadU32(input,meta+12)!=3000 || ReadU32(input,meta+16)!=388 || ReadU32(input,meta+32)!=(uint)raw) throw new InvalidDataException("实体恢复参数不符。");
            uint image=ReadU32(input,meta+20), code=ReadU32(input,meta+24), bss=ReadU32(input,meta+28), records=checked(ImageBase+image+PageSize+ReadUInt(c,"records_offset"));
            byte[] output=new byte[raw]; Buffer.BlockCopy(input,0,output,0,raw); Array.Clear(output,head,80);
            WriteU16(output,pe.PeOffset+6,checked((ushort)(pe.NumberOfSections-2)));
            int optional=pe.PeOffset+24; WriteU32(output,optional+56,image); WriteU32(output,optional+4,code); WriteU32(output,optional+12,bss);
            var basePe=ParseContractPe(output,"实体恢复"); RelocateOrchard(output,basePe,records,true);
            bool legacyTrade = RelocateLogisticsEntities(output,basePe,records,true);
            RelocateWalkerEntities(output,basePe,records,true);
            RelocateAutoDefenseEntities(output,basePe,records,true);
            bool orchard = basePe.ContainerSection != null && new uint[] { 0xAEE63, 0xAEF62 }.All(h =>
                Matches(output, OffsetForVa(basePe.Sections,ImageBase+h,9,"园丁钩子"),
                    PeSectionService.JumpWithPadding(h,basePe.ContainerSection.VirtualAddress+(h==0xAEE63 ? 0x2320U : 0x2390U),9)));
            EntityOperandMetadata operands=GetEntityOperands(c);
            HashSet<uint> hookCandidates=EntityHookCandidates(operands,output,basePe);
            foreach(EntityOperand row in operands.Operands)
            {
                uint va=row.Va;
                if(orchard && (va==0x4AEE66 || va==0x4AEF65)) continue;
                if(hookCandidates.Contains(va) &&
                    (IsLogisticsEntityOperandReplaced(va,output,basePe) || IsWalkerEntityOperandReplaced(va,output,basePe))) continue;
                WriteU32(output,OffsetForVa(basePe.Sections,va,4,"实体恢复操作数"),row.OldValue);
            }
            int save=OffsetForVa(basePe.Sections,ReadUInt(c,"save_descriptor_va"),20,"实体保存恢复"); WriteU32(output,save+4,0xDBD788); WriteU32(output,save+12,2000);
            foreach(object value in ReadArray(c,"hooks"))
            {
                var h=AsObject(value,"实体钩子恢复"); byte[] before=Hex(ReadString(h,"before")); int pos=OffsetForVa(basePe.Sections,ReadUInt(h,"va"),before.Length,"实体钩子恢复");
                Buffer.BlockCopy(before,0,output,pos,before.Length);
            }
            if(HasOrchardComponent(output,basePe)!=orchard) throw new InvalidDataException("园丁共享组件不完整。");
            byte[] baseHash=Hex(ModelEditService.Sha256(output));
            if(!Matches(input,meta+36,baseHash)) throw new InvalidDataException("实体底层恢复SHA不符。");
            byte[] rebuilt = BuildEntityCapacity(output,baseHash);
            if (legacyTrade)
            {
                int tradeRaw = CheckedInt(basePe.ContainerSection.PointerToRawData, "旧贸易实体代码");
                foreach (int at in TradeEntityOffsets) WriteU32(rebuilt, tradeRaw + at, 0xDBD7FCU);
            }
            if(!Equal(rebuilt,input)) throw new InvalidDataException("实体代码、操作数、节表、描述、填充或底层存在未知修改。");
            return output;
        }
    }
}
