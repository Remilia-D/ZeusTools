using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
// Executes only the new freestanding native I/O seams in a standalone x86 host.
// No original game code, game files, windows, or processes are used.
internal static class QolWindowsNativeProbe {
 [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr VirtualAlloc(IntPtr address,UIntPtr size,uint type,uint protection);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool VirtualProtect(IntPtr p,UIntPtr n,uint mode,out uint old);
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi)] static extern IntPtr LoadLibrary(string name);
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module,string name);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Unicode,SetLastError=true)] delegate int Keys([MarshalAs(UnmanagedType.LPWStr)]string path,IntPtr map);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Unicode)] delegate IntPtr Create([MarshalAs(UnmanagedType.LPWStr)]string path,out int exists);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Write(IntPtr handle,IntPtr bytes,uint count);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Finish(IntPtr handle,int commit,out int cleanup);
 [DllImport("kernel32.dll",EntryPoint="CreateFileW",SetLastError=true)] static extern IntPtr NativeCreate(IntPtr path,uint access,uint share,IntPtr security,uint mode,uint attrs,IntPtr template);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetFileInformationByHandle(IntPtr h,int kind,IntPtr info,uint size);
 [DllImport("kernel32.dll",EntryPoint="SetLastError")] static extern void SetError(uint code);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr Proc(IntPtr module,IntPtr name);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr NativeCreateFn(IntPtr path,uint access,uint share,IntPtr security,uint mode,uint attrs,IntPtr template);
 [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int NativeInfoFn(IntPtr h,int kind,IntPtr info,uint size);
 static List<object> ioTrace=new List<object>();
 static NativeCreateFn createTrace=delegate(IntPtr p,uint access,uint share,IntPtr sec,uint mode,uint attrs,IntPtr template){IntPtr result=NativeCreate(p,access,share,sec,mode,attrs,template);uint error=(uint)Marshal.GetLastWin32Error();ioTrace.Add(new{api="CreateFileW",path=Marshal.PtrToStringUni(p),result=result.ToInt32(),error});SetError(error);return result;};
 static NativeInfoFn infoTrace=delegate(IntPtr h,int kind,IntPtr info,uint size){bool ok=SetFileInformationByHandle(h,kind,info,size);uint error=(uint)Marshal.GetLastWin32Error();ioTrace.Add(new{api="SetFileInformationByHandle",kind,path=kind==3?Marshal.PtrToStringUni(new IntPtr(info.ToInt32()+12),Marshal.ReadInt32(info,8)/2):null,ok,error});SetError(error);return ok?1:0;};
 static Proc procTrace=delegate(IntPtr module,IntPtr name){string s=Marshal.PtrToStringAnsi(name);if(s=="CreateFileW")return Marshal.GetFunctionPointerForDelegate(createTrace);if(s=="SetFileInformationByHandle")return Marshal.GetFunctionPointerForDelegate(infoTrace);return GetProcAddress(module,s);};
 static List<object> checks=new List<object>(); static Dictionary<string,object> symbols; static int codeDelta;
 static T Function<T>(string name) { return (T)(object)Marshal.GetDelegateForFunctionPointer(new IntPtr(unchecked(Convert.ToInt32(symbols[name])+codeDelta)),typeof(T)); }
 static void Check(bool ok,string name){checks.Add(new{name,passed=ok});if(!ok)throw new InvalidDataException(name);}
 static string Hash(byte[] b){using(var s=SHA256.Create())return BitConverter.ToString(s.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
 static byte[] Copy(IntPtr p,int n){var b=new byte[n];Marshal.Copy(p,b,0,n);return b;}
 static int Main(string[] args){Exception error=null;string candidate=null;try{
  Check(IntPtr.Size==4,"standalone x86 host");
  IntPtr cp=VirtualAlloc(IntPtr.Zero,(UIntPtr)0x100000,0x3000,4),dp=VirtualAlloc(IntPtr.Zero,(UIntPtr)0x100000,0x3000,4),ip=VirtualAlloc(IntPtr.Zero,(UIntPtr)0x10000,0x3000,4);
  Check(cp!=IntPtr.Zero&&dp!=IntPtr.Zero&&ip!=IntPtr.Zero,"isolated native allocations: "+cp+"/"+dp+"/"+ip+" error="+Marshal.GetLastWin32Error());
  candidate=Hash(File.ReadAllBytes(args[0]));Check(candidate==args[4],"candidate identity");
  var serializer=new JavaScriptSerializer();var layout=serializer.Deserialize<Dictionary<string,object>>(File.ReadAllText(args[1]));symbols=(Dictionary<string,object>)layout["symbols"];
  var assembly=Assembly.LoadFrom(args[0]);var t=assembly.GetType("ZeusTweaker.QolRuntimePayload",true);var flags=BindingFlags.Static|BindingFlags.NonPublic;
  byte[] code=(byte[])t.GetField("CodeBytes",flags).GetValue(null), data=(byte[])t.GetField("DataBytes",flags).GetValue(null);
  Check(Hash(code)==(string)layout["code_sha256"]&&Hash(data)==(string)layout["data_sha256"],"actual payload matches symbol layout");
  codeDelta=unchecked(cp.ToInt32()-0x04000000);int dataDelta=unchecked(dp.ToInt32()-0x04100000);
  // CLR owns the fixed product addresses, so relocate only declared ELF fixups
  // in this offline host. The shipped PE uses its original fixed section RVAs.
  foreach(object item in (System.Collections.IEnumerable)layout["relocations"]){var row=(Dictionary<string,object>)item;int bank=Convert.ToInt32(row["bank"]),at=Convert.ToInt32(row["offset"]),kind=Convert.ToInt32(row["type"]),target=Convert.ToInt32(row["target"]);byte[] buffer=bank==0?code:data;int delta=target>=0x04000000&&target<0x04100000?codeDelta:target>=0x04100000&&target<0x04200000?dataDelta:0;if(kind!=1)delta=unchecked(delta-(bank==0?codeDelta:dataDelta));byte[] patch=BitConverter.GetBytes(unchecked(BitConverter.ToInt32(buffer,at)+delta));Array.Copy(patch,0,buffer,at,4);}
  int[] slots={0x5d808c,0x5d8128,0x5d80bc,0x5d8084,0x5d80f4,0x5d8088};
  foreach(int slot in slots){int count=0;for(int at=2;at+4<=code.Length;at++){if(BitConverter.ToInt32(code,at)!=slot)continue;bool operand=code[at-1]==0xA1||(code[at-2]==0xFF&&code[at-1]==0x15)||(code[at-2]==0x8B&&(code[at-1]&0xC7)==5);Check(operand,"registered IAT absolute operand "+slot.ToString("X"));Array.Copy(BitConverter.GetBytes(unchecked(ip.ToInt32()+slot-0x5d0000)),0,code,at,4);count++;}Check(count>0,"relocated registered IAT slot "+slot.ToString("X"));}
  Marshal.Copy(code,0,cp,code.Length);Marshal.Copy(data,0,dp,data.Length);uint old;Check(VirtualProtect(cp,(UIntPtr)(uint)code.Length,0x20,out old),"native code RX data RW");
  var kernel=LoadLibrary("kernel32.dll");string[] names={"GetProcAddress","LoadLibraryA","CloseHandle","WriteFile","GetFileSize","ReadFile"};
  for(int i=0;i<slots.Length;i++){IntPtr p=GetProcAddress(kernel,names[i]);Check(p!=IntPtr.Zero,"resolve "+names[i]);Marshal.WriteIntPtr(new IntPtr(unchecked(ip.ToInt32()+slots[i]-0x5d0000)),p);}
  string root=Path.GetFullPath(args[2]);Check(!Directory.Exists(root),"new isolated fixture");Directory.CreateDirectory(root);root=Path.Combine(root,"中文城市与键位");Directory.CreateDirectory(root);
  var load=Function<Keys>("QolLoadKeysFromPath");var save=Function<Keys>("QolSaveKeysToPath");IntPtr map=Marshal.AllocHGlobal(264);
  try{
   byte[] identity=Enumerable.Range(0,256).Select(x=>(byte)x).ToArray();byte[] guards=Enumerable.Repeat((byte)0xAB,264).ToArray();Marshal.Copy(guards,0,map,264);Marshal.Copy(identity,0,map,256);
   string path=Path.Combine(root,"Zeus.keys");int saved=save(path,map);Check(saved==1,"Unicode configuration save with actual Win32 adapter error="+Marshal.GetLastWin32Error()+" files="+String.Join(",",Directory.GetFiles(root)));byte[] valid=File.ReadAllBytes(path);Check(valid.Length==260&&Encoding.ASCII.GetString(valid,0,4)=="KZS2","exact config layout");Check(!Directory.GetFiles(root,"*.tmp*").Any(),"successful atomic rename leaves no temporary");
   Marshal.Copy(guards,0,map,264);Check(load(path,map)==1&&Copy(map,256).SequenceEqual(identity)&&Copy(new IntPtr(map.ToInt32()+256),8).All(x=>x==0xAB),"Unicode load bounded to 256 map bytes");
   byte[] mapped=(byte[])identity.Clone();mapped[0x21]=0x50;mapped[0x50]=0;Marshal.Copy(mapped,0,map,256);Check(save(path,map)==1&&File.ReadAllBytes(path).Skip(4).SequenceEqual(mapped),"replace existing config atomically");valid=File.ReadAllBytes(path);
   foreach(int size in new[]{0,259,261,1024*1024}){string bad=Path.Combine(root,"bad-"+size+".keys");File.WriteAllBytes(bad,new byte[size]);Marshal.Copy(guards,0,map,264);Check(load(bad,map)==0&&Copy(map,264).SequenceEqual(guards),"reject invalid length without touching map "+size);}
   byte[] duplicate=(byte[])valid.Clone();duplicate[5]=duplicate[6];string corrupt=Path.Combine(root,"duplicate.keys");File.WriteAllBytes(corrupt,duplicate);Marshal.Copy(guards,0,map,264);Check(load(corrupt,map)==0&&Copy(map,264).SequenceEqual(guards),"reject duplicate mapping without mutation");
   Marshal.Copy(identity,0,map,256);File.SetAttributes(path,FileAttributes.ReadOnly);try{Check(save(path,map)==0&&File.ReadAllBytes(path).SequenceEqual(valid),"read-only failure preserves previous file");Check(!Directory.GetFiles(root,"*.tmp*").Any(),"rename failure deletes own temporary by handle");}finally{File.SetAttributes(path,FileAttributes.Normal);}
   string reserved=path+".tmp1";File.WriteAllText(reserved,"other owner");saved=save(path,map);Check(saved==1&&File.ReadAllText(reserved)=="other owner"&&!File.Exists(path+".tmp2"),"occupied temporary slot preserved and next slot used result="+saved+" error="+Marshal.GetLastWin32Error()+" files="+String.Join(",",Directory.GetFiles(root)));
   var create=Function<Create>("QolPanoramaCreate");var write=Function<Write>("QolWriteFile");var finish=Function<Finish>("QolPanoramaFinish");int exists,cleanup;string png=Path.Combine(root,"城市全景.png");
   IntPtr handle=create(png,out exists);Check(handle!=IntPtr.Zero&&exists==0,"Unicode export exclusive create");byte[] bytes={137,80,78,71,13,10,26,10};Marshal.Copy(bytes,0,map,bytes.Length);Check(write(handle,map,(uint)bytes.Length)==1&&finish(handle,1,out cleanup)==1&&cleanup==0&&File.ReadAllBytes(png).SequenceEqual(bytes),"export actual write flush close");
   Check(create(png,out exists)==IntPtr.Zero&&exists==1&&File.ReadAllBytes(png).SequenceEqual(bytes),"export existing file never overwritten");
   string failed=Path.Combine(root,"失败输出.png");handle=create(failed,out exists);Check(handle!=IntPtr.Zero,"create failing output fixture");Check(write(handle,map,8)==1,"write partial output");Check(finish(handle,0,out cleanup)==0&&cleanup==0&&!File.Exists(failed),"abort marks own handle for deletion and closes");
   Check(create(Path.Combine(root,"不存在","x.png"),out exists)==IntPtr.Zero&&exists==0,"missing directory distinguished from filename collision");
  }finally{Marshal.FreeHGlobal(map);}
 }catch(Exception e){error=e;}
 var report=new{passed=error==null,candidate_sha256=candidate,checks_count=checks.Count,checks,io_trace=ioTrace,error=error==null?null:error.ToString(),scope="Actual generated i386 payload relocated by its declared ELF fixups and verified original IAT operands, using real Windows file APIs in an isolated x86 process; no game code, game directory, UI or gameplay execution."};File.WriteAllText(args[3],new JavaScriptSerializer().Serialize(report),new UTF8Encoding(false));Console.WriteLine(error==null?"PASS native Windows IO "+checks.Count:error.ToString());return error==null?0:1;
 }
}
