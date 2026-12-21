using System;using System.IO;using System.Linq;using System.Text;using System.Reflection;using System.Collections.Generic;using System.Security.Cryptography;using System.Web.Script.Serialization;
class ExtractLimits {
 static byte[] Slice(byte[] b,int at,int n){var r=new byte[n];Buffer.BlockCopy(b,at,r,0,n);return r;}
 static bool Same(byte[] a,byte[] b,int at,int n){for(int i=0;i<n;i++)if(a[at+i]!=b[at+i])return false;return true;}
 static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-","").ToLowerInvariant();}
 static string Sha(byte[] b){using(var h=SHA256.Create())return Hex(h.ComputeHash(b));}
 static void Main(string[] args){try{Run(args);}catch(Exception e){Console.WriteLine(e.GetType().FullName+": "+e.Message);Environment.Exit(1);}}
 static void Run(string[] args){var f=File.ReadAllBytes(args[0]);if(Sha(f)!="382bcd286192a06eb8fdc45f5c37390a19999f5db9c940c3ce2dfcd775e90a57")throw new Exception("Original identity");
 Directory.CreateDirectory(args[1]);var log=new StringBuilder();var p=Limits.Patch(f,true,true,true,log);GC.Collect();GC.WaitForPendingFinalizers();if(!Limits.Unpatch(p,new StringBuilder()).SequenceEqual(f))throw new Exception("Upstream roundtrip differs");GC.Collect();GC.WaitForPendingFinalizers();
 Console.WriteLine("Stage decode recipe");var c=Code.Load(f);
 var arrays=(List<Moved>)typeof(Limits).GetMethod("Arrays",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{true,true,true});uint z=c.ImageBase+BitConverter.ToUInt32(f,c.Pe+24+56);
 typeof(Limits).GetMethod("Layout",BindingFlags.Static|BindingFlags.NonPublic,null,new[]{typeof(List<Moved>),typeof(uint),typeof(bool)},null).Invoke(null,new object[]{arrays,z,true});
 var covered=new HashSet<int>();var edits=new List<object>();Action<int,int,string,uint> add=(off,len,kind,target)=>{if(Enumerable.Range(off,len).Any(covered.Contains))throw new Exception("overlapping edit");foreach(int k in Enumerable.Range(off,len))covered.Add(k);uint va=0;foreach(var s in c.Secs)if(off>=s.Raw&&off+len<=s.Raw+Math.Min(s.VSize,s.RSize))va=s.Va+(uint)off-s.Raw;if(va==0)throw new Exception("non mapped");edits.Add(new{va=va,before=Hex(Slice(f,off,len)),after=Hex(Slice(p,off,len)),kind=kind,target=target});};
 int alloc=c.ToOff(0x4D9FE1);for(int k=alloc;k<alloc+31;k++)covered.Add(k);
 foreach(var n in c.Insns.Values)foreach(var fl in n.Fields){int off=c.ToOff(n.Va)+fl.Off;if(covered.Contains(off)||fl.Size==0||Same(f,p,off,fl.Size))continue;uint after=fl.Size==4?BitConverter.ToUInt32(p,off):0;add(off,fl.Size,after>=z&&after<z+0x700000?"address":"literal",after>=z&&after<z+0x700000?after-z:0);}
 foreach(int index in new[]{28,29,30,31,35,73}){int off=c.ToOff((uint)typeof(Limits).GetField("SaveTable",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null)+(uint)index*20);
 add(off+4,4,"address",BitConverter.ToUInt32(p,off+4)-z);add(off+12,4,"literal",0);}
 for(int off=(int)c.Text.Raw;off<c.Text.Raw+c.Text.VSize;off++)if(!covered.Contains(off)&&f[off]!=p[off])add(off,1,"literal",0);
 // Exact replay must reproduce the entire original mapped code/data, excluding the separately managed allocator detour.
 
 var js=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
 var code=Limits.LowestFree(0x4000000,0xDBB840,0xDBB848,0x4000000+(arrays[0].NewBase-z),3999,0x4DA000);var fixes=new List<object>();
 for(int at=0;at<code.Length;){var n=X86.Decode(code,at,0x4000000+(uint)at);if(n==null)throw new Exception("allocator decode");foreach(var fl in n.Fields)if(fl.Size==4&&fl.Value>=0x4000000&&fl.Value<0x4700000)fixes.Add(new{offset=at+fl.Off,kind="address",target=fl.Value-0x4000000});if(n.Jump&&!n.Cond&&n.Op==0xE9)fixes.Add(new{offset=at+n.Len-4,kind="relative",target=n.Target});at+=n.Len;}
 var result=new{schema=1,revision="data-limits-double-1",base_sha256=Sha(f),upstream="9a842fc4ab35b41b38d55b9ae95db5382883b683",edits=edits,arrays=arrays.Select(a=>new{a.Name,a.Base,a.Size,a.Old,a.New,a.Rows,a.Group,a.OneBased,offset=a.NewBase-z}).ToArray(),allocator=Hex(code),allocator_fixups=fixes,allocator_before=Hex(Slice(f,alloc,31)),virtual_size=BitConverter.ToUInt32(p,c.Pe+24+c.OptSize+c.NumSec*40+8)};
 Directory.CreateDirectory(args[1]);File.WriteAllText(Path.Combine(args[1],"upstream-contract.json"),js.Serialize(result),new UTF8Encoding(false));File.WriteAllBytes(Path.Combine(args[1],"upstream-reference.exe"),p);File.WriteAllText(Path.Combine(args[1],"upstream-extraction.log"),log.ToString(),new UTF8Encoding(false));Console.WriteLine("Extracted "+edits.Count+" edits; original roundtrip passed; "+code.Length+" allocator bytes");
 }

}
