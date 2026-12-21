using System;using System.IO;using System.IO.Compression;using System.Linq;using System.Text;using System.Collections.Generic;using System.Web.Script.Serialization;
namespace ZeusTweaker {
 internal static partial class ExecutableCompatibilityLayers {
  private const int LimitRaw=0x80000, LimitMeta=0x4000;
  internal static bool HasDataLimits(byte[] bytes){return HasSection(bytes,".zdlc01")||HasSection(bytes,".zdls01");}
  private static readonly Lazy<Dictionary<string,object>> dataLimitRecipe=new Lazy<Dictionary<string,object>>(()=>{
   byte[] raw;using(var input=new MemoryStream(Convert.FromBase64String(DataLimitRecipe.Compressed)))using(var gzip=new GZipStream(input,CompressionMode.Decompress))using(var output=new MemoryStream()){gzip.CopyTo(output);raw=output.ToArray();}
   if(ModelEditService.Sha256(raw)!=DataLimitRecipe.Sha256)throw new InvalidDataException("数据上限契约指纹不符。");
   var result=(Dictionary<string,object>)new JavaScriptSerializer{MaxJsonLength=16*1024*1024}.DeserializeObject(Encoding.UTF8.GetString(raw));
   if(ReadInt(result,"schema")!=1||ReadString(result,"revision")!="data-limits-double-1")throw new InvalidDataException("数据上限契约版本未知。");return result;
  });
  private sealed class LimitEdit { internal int Offset; internal byte[] Before,After; }
  private sealed class LimitEdits:List<LimitEdit>{internal readonly HashSet<int> Bytes=new HashSet<int>();}
  private static void LimitApply(byte[] output,LimitEdits edits,int offset,byte[] before,byte[] after){
   if(before.Length!=after.Length||!Matches(output,offset,before))throw new InvalidDataException("数据上限引用字节未登记：0x"+offset.ToString("X"));
   if(Enumerable.Range(offset,before.Length).Any(edits.Bytes.Contains))throw new InvalidDataException("数据上限引用重叠。");
   foreach(int p in Enumerable.Range(offset,before.Length))edits.Bytes.Add(p);
   edits.Add(new LimitEdit{Offset=offset,Before=before,After=after});Buffer.BlockCopy(after,0,output,offset,after.Length);
  }
  // The input's modifier regions have already been strictly classified by the
  // unified core. Skip only a complete registered active detour over this operand.
  private static List<ExecutablePatchRange> LimitDetours(byte[] input,PeImageInfo pe){
   var result=new List<ExecutablePatchRange>();
   if(pe.Sections.Any(section=>section.Name==AnimationTimingSection.CodeName))foreach(var hook in AnimationTimingData.Hooks)
    if(Matches(input,hook.Offset,hook.After))result.Add(ExecutablePatchRange.Create(hook.Offset,hook.Before,hook.After));
   if(pe.ContainerSection==null)return result;
   var family=pe.ContainerSection.VirtualAddress==PeSectionService.EngGogContainerRva?GameVersionFamily.EngGog:GameVersionFamily.ChineseCompact;
   var catalog=family==GameVersionFamily.EngGog?ExecutablePatchCatalog.ForEngGog():ExecutablePatchCatalog.ForChineseCompact();
   foreach(var d in catalog.Definitions)foreach(var v in d.Variants.Concat(d.LegacyRecognitionVariants))foreach(var r in v.Ranges)
    if(r.Length>=5&&(r.PatchedBytes[0]==0xE9||r.PatchedBytes[0]==0xE8)&&!Equal(r.PatchedBytes,r.OriginalBytes)&&Matches(input,r.FileOffset,r.PatchedBytes))result.Add(r);
   return result;
  }
  internal static byte[] AttachDataLimits(byte[] input){return BuildDataLimits(input);}
  private static byte[] BuildDataLimits(byte[] input){
   if(HasDataLimits(input)||HasEntityCapacity(input))throw new InvalidDataException("请先严格剥离现有容量附层。");
   var c=dataLimitRecipe.Value;var pe=ParseContractPe(input,"数据上限翻倍");ValidateAppendLayout(input,pe,80,"数据上限翻倍");
   int raw=input.Length,optional=pe.PeOffset+24,head=pe.SectionTableOffset+pe.NumberOfSections*40;
   uint image=pe.SizeOfImage,codeVa=checked(ImageBase+image),z=checked(codeVa+LimitRaw-PageSize);
   uint state=checked((ReadUInt(c,"virtual_size")-PageSize+4095U)&~4095U),header=checked(codeVa+LimitRaw+state);state+=8192;
   byte[] output=new byte[checked(raw+LimitRaw)];Buffer.BlockCopy(input,0,output,0,raw);var edits=new LimitEdits();var detours=LimitDetours(input,pe);
   foreach(object value in ReadArray(c,"edits")){
    var e=AsObject(value,"容量操作数");uint va=ReadUInt(e,"va");byte[] before=Hex(ReadString(e,"before")),after=Hex(ReadString(e,"after"));int at=OffsetForVa(pe.Sections,va,before.Length,"容量操作数");
    if(!Matches(input,at,before)&&detours.Any(r=>at>=r.FileOffset&&at+before.Length<=r.FileOffset+r.Length))continue;
    if(ReadString(e,"kind")=="address")after=BitConverter.GetBytes(checked(z+ReadUInt(e,"target")));
    LimitApply(output,edits,at,before,after);
   }
   foreach(object value in ReadArray(c,"extra")){
    var e=AsObject(value,"组件引用");var section=pe.Sections.SingleOrDefault(item=>item.Name==ReadString(e,"section"));if(section==null)continue;
    int container=CheckedInt(section.PointerToRawData,"组件代码"),start=ReadInt(e,"start"),at=ReadInt(e,"offset");byte[] context=Hex(ReadString(e,"context"));
    if((uint)(start+context.Length)>section.SizeOfRawData||!Matches(input,container+start,context))continue;
    if(edits.Bytes.Contains(container+at))continue;
    LimitApply(output,edits,container+at,BitConverter.GetBytes(ReadUInt(e,"old")),BitConverter.GetBytes(checked(z+ReadUInt(e,"target"))));
   }
   if(pe.ContainerSection!=null){int container=CheckedInt(pe.ContainerSection.PointerToRawData,"数据上限组件");
    // This guard is an ID limit, rather than a relocated pointer.
    int bound=container+9735;if(pe.ContainerSection.SizeOfRawData>9740&&ReadU32(input,bound)==1998)LimitApply(output,edits,bound,BitConverter.GetBytes(1998U),BitConverter.GetBytes(3998U));
   }
   byte[] allocator=Hex(ReadString(c,"allocator"));foreach(object value in ReadArray(c,"allocator_fixups")){
    var f=AsObject(value,"分配器引用");int at=ReadInt(f,"offset");uint target=ReadUInt(f,"target");WriteU32(allocator,at,ReadString(f,"kind")=="address"?checked(z+target):unchecked(target-codeVa-(uint)at-4));
   }Buffer.BlockCopy(allocator,0,output,raw,allocator.Length);
   uint alloc=0x4D9FE1;byte[] allocBefore=Hex(ReadString(c,"allocator_before")),allocAfter=Enumerable.Repeat((byte)0x90,allocBefore.Length).ToArray();Buffer.BlockCopy(NearJump(alloc,codeVa),0,allocAfter,0,5);LimitApply(output,edits,OffsetForVa(pe.Sections,alloc,allocBefore.Length,"分配器"),allocBefore,allocAfter);
   // Out-of-range entity sentinel guard, preserving the original TEST flags.
   byte[] guard=Hex("8b54240481faa00f00007307 85d2 e900000000 c3".Replace(" ",""));WriteU32(guard,15,unchecked(0x4E32C6U-(codeVa+0x200+19)));Buffer.BlockCopy(guard,0,output,raw+0x200,guard.Length);
   byte[] refBefore=Hex("8b54240485d2"),refAfter=NearJump(0x4E32C0,codeVa+0x200).Concat(new byte[]{0x90}).ToArray();LimitApply(output,edits,OffsetForVa(pe.Sections,0x4E32C0,6,"实体索引保护"),refBefore,refAfter);
   var native=AsObject(c["guard"],"存档预检");byte[] nativeCode=Convert.FromBase64String(ReadString(native,"template"));
   foreach(object value in ReadArray(native,"fixups")){
    var f=AsObject(value,"存档保护引用");int at=ReadInt(f,"offset");uint target=checked((uint)((long)(ReadString(f,"mode")=="header"?header:codeVa+0x400)+ReadInt(f,"target")));if((bool)f["relative"])target=unchecked(target-(codeVa+0x400+(uint)at+4));WriteU32(nativeCode,at,target);
   }Buffer.BlockCopy(nativeCode,0,output,raw+0x400,nativeCode.Length);
   uint openVa=0x50E643,openTarget=checked(codeVa+0x400+ReadUInt(AsObject(native["exports"],"存档入口"),"dl_open"));byte[] open=NearJump(openVa,openTarget);open[0]=0xE8;
   LimitApply(output,edits,OffsetForVa(pe.Sections,openVa,5,"存档打开保护"),Hex("e8075e0c00"),open);
   using(var ms=new MemoryStream(output,raw+LimitMeta,LimitRaw-LimitMeta,true))using(var w=new BinaryWriter(ms)){
    w.Write(Encoding.ASCII.GetBytes("ZDLIM01\0"));w.Write(1);w.Write(raw);w.Write(image);w.Write(ReadU32(input,optional+4));w.Write(ReadU32(input,optional+12));w.Write(pe.NumberOfSections);w.Write(edits.Count);w.Write(Hex(ModelEditService.Sha256(input)));
    foreach(var e in edits){w.Write(e.Offset);w.Write((ushort)e.Before.Length);w.Write(e.Before);}
   }
   WriteSectionHeader(output,head,".zdlc01",LimitRaw,image,LimitRaw,(uint)raw,0x60000020);WriteSectionHeader(output,head+40,".zdls01",state,checked(image+LimitRaw),0,0,0xC0000080);
   WriteU16(output,pe.PeOffset+6,checked((ushort)(pe.NumberOfSections+2)));WriteU32(output,optional+56,checked(image+LimitRaw+state));WriteU32(output,optional+4,checked(ReadU32(input,optional+4)+LimitRaw));WriteU32(output,optional+12,checked(ReadU32(input,optional+12)+state));return output;
  }
  internal static byte[] StripDataLimits(byte[] input){
   var pe=ParseContractPe(input,"数据上限翻倍");if(pe.Sections.Count<2||pe.Sections[pe.Sections.Count-2].Name!=".zdlc01"||pe.Sections.Last().Name!=".zdls01")throw new InvalidDataException("数据扩容附层顺序不符。");
   var section=pe.Sections[pe.Sections.Count-2];int raw=CheckedInt(section.PointerToRawData,"容量代码");if(raw<0||input.Length!=checked(raw+LimitRaw))throw new InvalidDataException("容量附层长度不符。");
   byte[] result=input.Take(raw).ToArray();uint image,code,bss;byte[] hash;int count;
   using(var ms=new MemoryStream(input,raw+LimitMeta,LimitRaw-LimitMeta,false))using(var read=new BinaryReader(ms)){
    if(!Equal(read.ReadBytes(8),Encoding.ASCII.GetBytes("ZDLIM01\0"))||read.ReadInt32()!=1||read.ReadInt32()!=raw)throw new InvalidDataException("容量版本未知。");
    image=read.ReadUInt32();code=read.ReadUInt32();bss=read.ReadUInt32();if(read.ReadInt32()!=pe.NumberOfSections-2)throw new InvalidDataException("容量节记录不符。");
    count=read.ReadInt32();if(count<18000||count>24000)throw new InvalidDataException("容量恢复条目数不符。");hash=read.ReadBytes(32);var ranges=new HashSet<int>();
    for(int i=0;i<count;i++){int at=read.ReadInt32(),len=read.ReadUInt16();if(at<pe.SizeOfHeaders||len<1||len>128||at>result.Length-len||Enumerable.Range(at,len).Any(ranges.Contains))throw new InvalidDataException("容量恢复范围不符。");var bytes=read.ReadBytes(len);if(bytes.Length!=len)throw new InvalidDataException("容量恢复记录截断。");Buffer.BlockCopy(bytes,0,result,at,len);foreach(int pos in Enumerable.Range(at,len))ranges.Add(pos);}
   }
   int head=pe.SectionTableOffset+(pe.NumberOfSections-2)*40;Array.Clear(result,head,80);WriteU16(result,pe.PeOffset+6,checked((ushort)(pe.NumberOfSections-2)));WriteU32(result,pe.PeOffset+24+56,image);WriteU32(result,pe.PeOffset+24+4,code);WriteU32(result,pe.PeOffset+24+12,bss);
   if(!Equal(hash,Hex(ModelEditService.Sha256(result)))||!Equal(BuildDataLimits(result),input))throw new InvalidDataException("数据扩容恢复SHA或完整配方不符。");return result;
  }
 }
}
