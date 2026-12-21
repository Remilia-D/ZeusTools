using System;using System.IO;using System.Text;using System.Linq;using System.Collections.Generic;
namespace ZeusTweaker {
 // Read-only PKWare DCL manifest inspection, adapted from zeus-limit-patcher
 // 9a842fc SavLimits (MIT). It exposes no save conversion or write operation.
 internal static class DataSaveInspection {
  internal sealed class Part { internal int Offset,End,Kind;internal int Walkers,Paths,Buildings,Companies;internal int UsedWalkers,UsedPaths,UsedBuildings,UsedCompanies; }
  internal sealed class Result { internal readonly List<Part> Parts=new List<Part>();internal string Sha256;internal bool Mixed { get {return Parts.Select(p=>p.Kind).Distinct().Count()!=1;} } }
  internal static Result Read(string path){using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){if(file.Length<6008||file.Length>268435456)throw new InvalidDataException("存档大小超出支持范围。");var b=new byte[(int)file.Length];int at=0,n;while(at<b.Length&&(n=file.Read(b,at,b.Length-at))>0)at+=n;if(at!=b.Length)throw new IOException("存档读取不完整。");return Inspect(b);}}
  internal static string Name(int kind){return kind==1?"原版":kind==2?"旧3000实体档":kind==3?"上游V1.0（编组未翻倍）":kind==4?"四项翻倍档":"未知/混合布局";}
  private static uint U(byte[] b,int at){return BitConverter.ToUInt32(b,at);}
  internal static Result Inspect(byte[] b){
   if(b==null||b.Length<6008||b.Length>268435456)throw new InvalidDataException("存档长度不符。");var result=new Result{Sha256=ModelEditService.Sha256(b)};int pos=0;long decoded=0;
   while(pos<=b.Length-6008){
    int start=pos;if(U(b,start)!=321||U(b,start+4)!=139)throw new InvalidDataException("不是受支持的Zeus 2.1.4存档。");
    var part=new Part{Offset=start};pos+=6008;bool ended=false;var selected=new Dictionary<int,byte[]>();var counts=new Dictionary<int,int>();
    for(int i=3;i<300;i++){
     int e=start+8+i*20;uint compressed=U(b,e),size=U(b,e+8),count=U(b,e+12);if(size==0){ended=true;break;}
     long raw=(long)size*count;if(compressed>1||size>2400000||count>2400000||raw<0||raw>2400000)throw new InvalidDataException("数据块"+i+"大小或压缩标志异常。");decoded+=raw;if(decoded>268435456)throw new InvalidDataException("存档解码总量过大。");
     int stored=(int)raw;bool packed=false;if(compressed==1){if(pos>b.Length-4)throw new InvalidDataException("压缩块头截断。");int n=BitConverter.ToInt32(b,pos);pos+=4;if(n>=0){stored=n;packed=true;}}
     if(stored<0||stored>2400000||stored>b.Length-pos)throw new InvalidDataException("存档数据块截断或超限。");byte[] data=new byte[stored];Buffer.BlockCopy(b,pos,data,0,stored);pos+=stored;if(packed)data=SaveDclDecoder.Explode(data,(int)raw);
     if(new[]{28,29,30,31,35,73}.Contains(i)){
      int expected=i==28?388:i==29||i==73?2:i==30?1:i==31?156:280;if(compressed!=1||size!=expected)throw new InvalidDataException("容量数据块"+i+"结构未知。");selected[i]=data;counts[i]=(int)count;
     }
    }
    if(!ended||counts.Count!=6)throw new InvalidDataException("存档目录不完整。");
    part.Walkers=counts[28];part.Paths=counts[29];part.Buildings=counts[35];part.Companies=counts[31];
    if(counts[30]!=(long)part.Paths*500||counts[73]!=part.Buildings)part.Kind=0;
    else if(part.Paths==1000&&part.Buildings==4000&&part.Companies==100)part.Kind=part.Walkers==2000?1:part.Walkers==3000?2:0;
    else if(part.Walkers==4000&&part.Paths==2000&&part.Buildings==8000)part.Kind=part.Companies==100?3:part.Companies==200?4:0;
    for(int i=0;i<part.Walkers;i++)if(selected[28][i*388+14]!=0)part.UsedWalkers++;
    for(int i=0;i<part.Paths;i++)if(BitConverter.ToUInt16(selected[29],i*2)!=0)part.UsedPaths++;
    for(int i=0;i<part.Buildings;i++)if(selected[35][i*280]!=0)part.UsedBuildings++;
    for(int i=0;i<part.Companies;i++)if(Enumerable.Range(i*156,156).Any(n=>selected[31][n]!=0))part.UsedCompanies++;
    part.End=pos;result.Parts.Add(part);if(result.Parts.Count>64)throw new InvalidDataException("存档章节段数超出支持范围。");
    while(pos<=b.Length-8&&(U(b,pos)!=321||U(b,pos+4)!=139))pos++;
    if(pos>b.Length-8){pos=b.Length;break;}
   }
   if(pos!=b.Length||result.Parts.Count==0)throw new InvalidDataException("存档后续章节目录截断。");return result;
  }
  internal static string Describe(Result result){var s=new StringBuilder();s.AppendLine(result.Mixed?"文件包含不同容量布局的章节段。":"存档布局："+Name(result.Parts[0].Kind));int i=0;foreach(var p in result.Parts){s.AppendLine("第"+(++i)+"段："+Name(p.Kind));s.AppendLine("占用/槽位：实体 "+p.UsedWalkers+"/"+p.Walkers+"；寻路 "+p.UsedPaths+"/"+p.Paths+"；建筑 "+p.UsedBuildings+"/"+p.Buildings+"；编组 "+p.UsedCompanies+"/"+p.Companies);}
   s.AppendLine(result.Parts.Any(p=>p.Kind==0)?"存在未知或混合块布局，不能据此确认可加载。":"四项翻倍版支持这些容量布局；实际保存重载仍需在游戏中确认。");s.AppendLine("检查只读，不修改存档。关闭或恢复EXE不会降级存档；原版不能读取扩容存档。");return s.ToString();}
 }
}
