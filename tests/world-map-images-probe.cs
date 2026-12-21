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
internal static class WorldMapImagesProbe {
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
 [StructLayout(LayoutKind.Sequential)] struct Fit {public int scale,x,y,width,height,off;}
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Compute(int kind,int width,int height,out Fit fit);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr WorldRender(int kind,ref Fit fit);
 static WorldRender world;
 static void WorldCompare(int kind,int viewport,int screen,Compute compute) {
  Fit f;Check(compute(kind,viewport,screen,out f)==1,"native fit "+kind+"/"+screen);
  IntPtr output=world(kind,ref f);Check(output!=IntPtr.Zero,"native HD map "+kind+"/"+screen);
  byte[] actual=new byte[f.width*f.height*3];try{Marshal.Copy(output,actual,0,actual.Length);}finally{free(output);}
  int[][] p={new[]{5000,2952,1648,0,3352,2952},new[]{5636,3448,887,255,3352,2952},new[]{5636,3448,1751,0,3885,3425},new[]{5636,3448,0,495,3352,2952},new[]{6100,3616,613,291,3352,2952}};
  int dw=838*f.scale>>16,dh=738*f.scale>>16;var rect=p[kind];int x=f.x-(rect[2]*dw+rect[4]/2)/rect[4],y=f.y-(rect[3]*dh+rect[5]/2)/rect[5],w=(rect[0]*dw+rect[4]/2)/rect[4],h=(rect[1]*dh+rect[5]/2)/rect[5];
  string name=kind==0?"map_greece.png":kind==4?"map_poseidon_4.png":"map_poseidon_1-3.png";
  byte[] expected=new byte[actual.Length];using(var source=Image.FromFile(Path.Combine(root,"templates/world",name)))using(var canvas=new Bitmap(f.width,f.height,PixelFormat.Format32bppArgb))using(var g=Graphics.FromImage(canvas))using(var attr=new ImageAttributes()){
   g.Clear(Color.FromArgb(30,90,126));g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;attr.SetWrapMode(WrapMode.Clamp);
   g.DrawImage(source,new Rectangle(x,y,w,h),0,0,source.Width,source.Height,GraphicsUnit.Pixel,attr);g.Flush();
   var bits=canvas.LockBits(new Rectangle(0,0,f.width,f.height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);try{byte[] row=new byte[f.width*4];for(int yy=0;yy<f.height;yy++){Marshal.Copy(new IntPtr(bits.Scan0.ToInt32()+yy*bits.Stride),row,0,row.Length);for(int xx=0;xx<f.width;xx++)for(int c=0;c<3;c++)expected[(yy*f.width+xx)*3+c]=row[(xx==f.width-1?xx-1:xx)*4+c];}}finally{canvas.UnlockBits(bits);}
  }
  long sum=0;int max=0;for(int i=0;i<actual.Length;i++){int d=Math.Abs(actual[i]-expected[i]);sum+=d;max=Math.Max(max,d);}Check(max==0,"production pixels equal registered high-resolution composite "+kind+"/"+screen+" max="+max);
  if(screen==2160){int gap=kind==0?51:kind==2?150:33;Check(x==gap,"4K known sea gap "+kind);for(int yy=0;yy<f.height;yy++)for(int xx=0;xx<gap;xx++){int at=(yy*f.width+xx)*3;if(actual[at]!=126||actual[at+1]!=90||actual[at+2]!=30)throw new Exception("uninitialized ocean");}Check(true,"4K gap filled for all rows "+kind);}
 }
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
 var compute=(Compute)Marshal.GetDelegateForFunctionPointer(new IntPtr(unchecked(Convert.ToInt32(symbols["WMComputeFit"])+codeDelta)),typeof(Compute));
 world=(WorldRender)Marshal.GetDelegateForFunctionPointer(new IntPtr(unchecked(Convert.ToInt32(symbols["WMRenderMap"])+codeDelta)),typeof(WorldRender));
 foreach(int kind in new[]{0,1,2,3,4})WorldCompare(kind,1738,1080,compute);
 foreach(int kind in new[]{0,2,4})WorldCompare(kind,3658,2160,compute);
 Compare("zeus_fe_choosegame.jpg",1280,720,false);
 Compare("zeus_mapofgreece01.jpg",3658,2130,true);
 Check(Hash(File.ReadAllBytes(Path.Combine(root,"Data/Zeus_FE_MainMenu.jpg")))==shared,"rendering never modifies shared Data");
 }catch(Exception e){while(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;error=e.ToString();}
 File.WriteAllText(args[1],new JavaScriptSerializer{MaxJsonLength=16*1024*1024}.Serialize(new{passed=error==null,candidate_sha256=hash,checks=checks,error=error,scope="Actual compiled x86 HD/fallback renderer, Windows GDI+ and SHA-registered source PNGs; no game or visible UI execution."}));Console.WriteLine((error==null?"PASS":"FAIL")+" image checks "+checks.Count);if(error!=null)Console.Error.WriteLine(error);return error==null?0:1;
 }
}
