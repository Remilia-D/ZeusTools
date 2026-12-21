using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using ZeusTweaker;
// Standalone x86 host: executes only newly compiled image code. Engine calls are
// replaced by allocator delegates. Actual Windows GDI+ and read-only I/O remain.
internal static class ResolutionImagesProbe {
 [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr VirtualAlloc(IntPtr a,UIntPtr s,uint t,uint p);
 [DllImport("kernel32.dll")] static extern bool VirtualProtect(IntPtr a,UIntPtr n,uint p,out uint old);
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi)] static extern IntPtr LoadLibrary(string name);
 [DllImport("kernel32.dll",CharSet=CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr m,string n);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Allocate(uint size);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Release(IntPtr p);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Ansi)] delegate IntPtr Render(string n,uint w,uint h,int map);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl,CharSet=CharSet.Unicode)] delegate int Save(string path,uint initial,uint current);
 static Allocate alloc=delegate(uint n){return Marshal.AllocHGlobal((int)n);};static Release free=delegate(IntPtr p){Marshal.FreeHGlobal(p);};
 static List<object> checks=new List<object>();static Dictionary<string,object> symbols;static int codeDelta;
 static string Hash(byte[] b){using(var s=SHA256.Create())return BitConverter.ToString(s.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
 static void Check(bool ok,string text){checks.Add(new{name=text,passed=ok});if(!ok)throw new Exception(text);}
 static void Replace(byte[] b,int old,int value){int count=0;for(int i=0;i<=b.Length-4;i++)if(BitConverter.ToInt32(b,i)==old){Array.Copy(BitConverter.GetBytes(value),0,b,i,4);count++;i+=3;}Check(count>0,"bound host address "+old.ToString("x"));}
 static string root;static Render render;
 static byte[] Native(string name,int w,int h,bool map){IntPtr p=render(name,(uint)w,(uint)h,map?1:0);Check(p!=IntPtr.Zero,"production renderer returns "+name+" "+w+"x"+h);try{byte[] b=new byte[w*h*3];Marshal.Copy(p,b,0,b.Length);return b;}finally{free(p);}}
 static byte[] Reference(string name,int w,int h,bool map){string file=Path.Combine(root,"Data",name),layer=Path.Combine(root,"templates",name+".png");bool cover=false;int lx=0,ly=0;
 if(map)file=Path.Combine(root,"templates/maps",name);
 else if(name=="zeus_fe_mainmenu.jpg"){file=Path.Combine(root,"templates/main-background.png");lx=-147;ly=-227;}
 else if(name=="poseidon_fe_mainmenu.jpg"){file=Path.Combine(root,"templates/main-background.png");lx=-332;ly=-237;cover=true;}
 else if(name=="zeus_fe_choosegame.jpg"){file=Path.Combine(root,"templates/main-background.png");lx=-192;ly=-287;cover=true;}
 else if(name=="zeus_fe_campaignselection.jpg"){file=Path.Combine(root,"Data/Zeus_Victory.jpg");lx=-36;ly=-285;}
 else if(name=="zeus_fe_tutorials.jpg"){file=Path.Combine(root,"Data/Zeus_FE_Registry.jpg");lx=-352;ly=-276;}
 using(var image=Image.FromFile(file))using(var canvas=new Bitmap(w,h,PixelFormat.Format24bppRgb))using(var g=Graphics.FromImage(canvas)){
 g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
 typeof(ResolutionAssetBuilder).GetMethod(map?"DrawMap":"DrawScaled",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,map?new object[]{g,image,w,h}:new object[]{g,image,w,h,cover});
 if(File.Exists(layer))using(var l=Image.FromFile(layer))g.DrawImageUnscaled(l,w/2+lx,h/2+ly);
 g.Flush();var bits=canvas.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);try{byte[] b=new byte[w*h*3];for(int y=0;y<h;y++)Marshal.Copy(new IntPtr(bits.Scan0.ToInt32()+y*bits.Stride),b,y*w*3,w*3);return b;}finally{canvas.UnlockBits(bits);}}
 }
 static void Compare(string name,int w,int h,bool map){var a=Native(name,w,h,map);var b=Reference(name,w,h,map);long sum=0;int max=0,large=0;for(int i=0;i<a.Length;i++){int d=Math.Abs(a[i]-b[i]);sum+=d;max=Math.Max(d,max);if(d>8)large++;}double mean=(double)sum/a.Length;Check(mean<0.6&&(double)large/a.Length<0.0005,"native vs existing GDI+ recipe "+name+" "+w+"x"+h+" MAE="+mean+" max="+max+" over8="+large);}
 static int Main(string[] args){string error=null,hash=null;try{
 Check(IntPtr.Size==4,"x86 offline host");root=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);hash=Hash(File.ReadAllBytes(typeof(UnifiedPayload).Assembly.Location));
 var layout=new JavaScriptSerializer{MaxJsonLength=16*1024*1024}.Deserialize<Dictionary<string,object>>(File.ReadAllText(args[0]));symbols=(Dictionary<string,object>)layout["symbols"];
 var t=typeof(UnifiedPayload).Assembly.GetType("ZeusTweaker.QolRuntimePayload",true);var f=BindingFlags.NonPublic|BindingFlags.Static;byte[] code=(byte[])t.GetField("CodeBytes",f).GetValue(null),data=(byte[])t.GetField("DataBytes",f).GetValue(null);Check(Hash(code)==(string)layout["code_sha256"],"actual embedded code identity");
 IntPtr cp=VirtualAlloc(IntPtr.Zero,(UIntPtr)0x100000,0x3000,4),dp=VirtualAlloc(IntPtr.Zero,(UIntPtr)0x100000,0x3000,4),ip=VirtualAlloc(IntPtr.Zero,(UIntPtr)0x10000,0x3000,4);Check(cp!=IntPtr.Zero&&dp!=IntPtr.Zero&&ip!=IntPtr.Zero,"private code/data/IAT allocations");codeDelta=unchecked(cp.ToInt32()-0x4000000);int dd=unchecked(dp.ToInt32()-0x4100000);
 foreach(object item in (System.Collections.IEnumerable)layout["relocations"]){var row=(Dictionary<string,object>)item;int bank=Convert.ToInt32(row["bank"]),at=Convert.ToInt32(row["offset"]),kind=Convert.ToInt32(row["type"]),target=Convert.ToInt32(row["target"]);byte[] buffer=bank==0?code:data;int delta=target==0x5cc7c0?unchecked(Marshal.GetFunctionPointerForDelegate(alloc).ToInt32()-target):target==0x5cc872?unchecked(Marshal.GetFunctionPointerForDelegate(free).ToInt32()-target):target>=0x4000000&&target<0x4100000?codeDelta:target>=0x4100000&&target<0x4200000?dd:0;if(kind!=1){delta=unchecked(delta-(bank==0?codeDelta:dd));if(target==0){int destination=unchecked((bank==0?0x4000000:0x4100000)+at+4+BitConverter.ToInt32(buffer,at));if(destination==0x5cc7c0)delta=unchecked(delta+Marshal.GetFunctionPointerForDelegate(alloc).ToInt32()-destination);if(destination==0x5cc872)delta=unchecked(delta+Marshal.GetFunctionPointerForDelegate(free).ToInt32()-destination);}}Array.Copy(BitConverter.GetBytes(unchecked(BitConverter.ToInt32(buffer,at)+delta)),0,buffer,at,4);}
 int[] slots={0x5d808c,0x5d8128,0x5d80bc,0x5d80f4,0x5d8088,0x5d8084,0x5d804c,0x5d8050};string[] api={"GetProcAddress","LoadLibraryA","CloseHandle","GetFileSize","ReadFile","WriteFile","VirtualAlloc","VirtualFree"};for(int i=0;i<slots.Length;i++){int a=unchecked(ip.ToInt32()+slots[i]-0x5d0000);Replace(code,slots[i],a);Marshal.WriteIntPtr(new IntPtr(a),GetProcAddress(LoadLibrary("kernel32.dll"),api[i]));}
 Marshal.Copy(code,0,cp,code.Length);Marshal.Copy(data,0,dp,data.Length);uint old;Check(VirtualProtect(cp,(UIntPtr)code.Length,0x20,out old),"code RX");render=(Render)Marshal.GetDelegateForFunctionPointer(new IntPtr(unchecked(Convert.ToInt32(symbols["RRRenderScene"])+codeDelta)),typeof(Render));
 var identity=typeof(UnifiedPayload).Assembly.GetType("ZeusTweaker.ResolutionResourceIdentity",true);string shared=(string)identity.GetField("Hash",f).GetValue(null);byte[] container=UnifiedPayload.Shared.ReadObject(shared);Directory.CreateDirectory(Path.Combine(root,"Data"));foreach(var row in UnifiedPayload.Shared.Resources(false,null).Where(x=>x.Key.StartsWith("DATA/",StringComparison.OrdinalIgnoreCase)&&x.Key.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase)))File.WriteAllBytes(Path.Combine(root,row.Key),row.Value);File.WriteAllBytes(Path.Combine(root,"Data/Zeus_FE_MainMenu.jpg"),container);
 int start=BitConverter.ToInt32(container,container.Length-16),count=BitConverter.ToInt32(container,start+8),payload=start+16+count*72;for(int i=0;i<count;i++){int at=start+16+i*72;string name=System.Text.Encoding.ASCII.GetString(container,at,64).TrimEnd('\0');int off=BitConverter.ToInt32(container,at+64),len=BitConverter.ToInt32(container,at+68);string path=Path.Combine(root,"templates",name);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,container.Skip(payload+off).Take(len).ToArray());}
 // Confirm the container remains the original native-mode JPEG.
 using(var actual=Image.FromFile(Path.Combine(root,"Data/Zeus_FE_MainMenu.jpg")))Check(actual.Width==1024&&actual.Height==768,"JPEG trailer is ignored by native-sized decoder");
 if(args.Contains("--quick")){Compare("zeus_fe_choosegame.jpg",1280,720,false);Compare("zeus_mapofgreece01.jpg",3658,2130,true);}else {
 foreach(string name in new[]{"zeus_fe_mainmenu.jpg","poseidon_fe_mainmenu.jpg","zeus_fe_choosegame.jpg","zeus_fe_campaignselection.jpg","zeus_fe_tutorials.jpg"})foreach(var size in new[]{new[]{1280,720},new[]{1920,1080},new[]{3840,2160}})Compare(name,size[0],size[1],false);
 foreach(string name in new[]{"zeus_fe_missionintroduction.jpg","zeus_fe_registry.jpg","poseidon_fe_registry.jpg","zeus_victory.jpg","zeus_defeat.jpg","scoreb.jpg"})Compare(name,1600,900,false);
 foreach(string path in Directory.GetFiles(Path.Combine(root,"templates/maps")))Compare(Path.GetFileName(path),1738,1050,true);
 Compare("zeus_mapofgreece01.jpg",3658,2130,true);
 }
 var save=(Save)Marshal.GetDelegateForFunctionPointer(new IntPtr(unchecked(Convert.ToInt32(symbols["RRSaveModeToPath"])+codeDelta)),typeof(Save));
 string config=Path.Combine(root,"分辨率-"+Guid.NewGuid().ToString("N")+".res");
 Check(save(config,5,9)==1,"actual Unicode preference create and handle rename");byte[] valid=File.ReadAllBytes(config);
 Check(valid.Length==16&&BitConverter.ToUInt32(valid,0)==0x3252535a&&BitConverter.ToInt32(valid,4)==5&&BitConverter.ToInt32(valid,8)==9,"exact preference identity");
 Check(save(config,5,2)==1&&BitConverter.ToInt32(File.ReadAllBytes(config),8)==2,"replace registered preference");
 Check(save(config,5,10)==1&&BitConverter.ToInt32(File.ReadAllBytes(config),8)==10,"persist native 800 without renumbering old IDs");
 Check(save(config,5,0)==1&&BitConverter.ToInt32(File.ReadAllBytes(config),8)==0,"replace prior native 800 preference with 1024");
 byte[] beforeInvalid=File.ReadAllBytes(config);Check(save(config,5,11)==0&&File.ReadAllBytes(config).SequenceEqual(beforeInvalid),"reject out of range new selection");
 foreach(int length in new[]{0,1,15,17,65,1024}){byte[] unknown=Enumerable.Repeat((byte)0xab,length).ToArray();File.WriteAllBytes(config,unknown);Check(save(config,5,9)==0&&File.ReadAllBytes(config).SequenceEqual(unknown),"preserve unknown preference length "+length);}
 byte[] corrupt=(byte[])valid.Clone();corrupt[12]=1;File.WriteAllBytes(config,corrupt);Check(save(config,5,9)==0&&File.ReadAllBytes(config).SequenceEqual(corrupt),"preserve unknown reserved field");
 File.WriteAllBytes(config,valid);using(var locked=new FileStream(config,FileMode.Open,FileAccess.ReadWrite,FileShare.None))Check(save(config,5,9)==0,"sharing violation cannot authorize overwrite");
 Check(File.ReadAllBytes(config).SequenceEqual(valid),"unreadable preference preserved");
 File.SetAttributes(config,FileAttributes.ReadOnly);try{Check(save(config,5,2)==0&&File.ReadAllBytes(config).SequenceEqual(valid),"readonly preference and own failed temporary preserved/removed");}finally{File.SetAttributes(config,FileAttributes.Normal);}
 Check(!Directory.GetFiles(root,Path.GetFileName(config)+".tmp*").Any(),"failed rename leaves no owned temporary");
 File.WriteAllText(config+".tmp1","unrelated");Check(save(config,5,3)==1&&File.ReadAllText(config+".tmp1")=="unrelated"&&!File.Exists(config+".tmp2"),"occupied temporary skipped without overwrite");
 Check(Hash(File.ReadAllBytes(Path.Combine(root,"Data/Zeus_FE_MainMenu.jpg")))==shared,"rendering never modifies shared Data");
 }catch(Exception e){while(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;error=e.ToString();}
 File.WriteAllText(args[1],new JavaScriptSerializer{MaxJsonLength=16*1024*1024}.Serialize(new{passed=error==null,candidate_sha256=hash,checks=checks,error=error,scope="Actual compiled x86 renderer, Windows GDI+ and fixed real images; no game or visible UI execution."}));Console.WriteLine((error==null?"PASS":"FAIL")+" image checks "+checks.Count);if(error!=null)Console.Error.WriteLine(error);return error==null?0:1;
 }
}
