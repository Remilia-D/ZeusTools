/* SPDX-License-Identifier: GPL-3.0-only
 * Reproduces ResolutionAssetBuilder's pixel layout using Windows GDI+.
 * Sources are shared; only the currently requested output image is generated.
 * Original image loader owns output allocations. No Data writes are performed. */
#include "ResolutionRuntime.h"
#include "ResolutionMaterials.generated.h"
#include "WorldMapRuntime.h"
#define D(a) (*(volatile RU32*)(a))
#define GAME_ALLOC(n) ((void*(*)(RU32))0x5cc7c0)(n)
#define GAME_FREE(p) ((void(*)(void*))0x5cc872)(p)
typedef int (RW32 *G0)(void*);
static int(RW32 *startup)(RU32*,void*,void*);
static int(RW32 *load_file)(const RU16*,void**), (RW32 *load_stream)(void*,void**);
static int(RW32 *dimensions_w)(void*,RU32*),(RW32 *dimensions_h)(void*,RU32*);
static int(RW32 *bitmap)(int,int,int,int,void*,void**);
static int(RW32 *graphics)(void*,void**), (RW32 *interpolation)(void*,int),(RW32 *pixel_offset)(void*,int);
static int(RW32 *draw)(void*,void*,int,int,int,int,int,int,int,int,int,void*,void*,void*);
static int(RW32 *attributes)(void**),(RW32 *wrap)(void*,int,RU32,int);
static G0 dispose_image,dispose_graphics,dispose_attributes;
static void*(RW32*mem_stream)(const RU8*,RU32);
static RU32 token;static RU8*materials;static RU32 material_count,material_data_at,material_data_size;static int attempted;
static int eq(const char*a,const char*b){while(*a&&*a==*b){a++;b++;}return *a==*b;}
static int name_of(const char*path,char*out){const char*b=path;RU32 i=0;for(const char*s=path;*s;s++)if(*s=='/'||*s=='\\')b=s+1;while(b[i]&&i<63){char c=b[i];out[i]=(c>='A'&&c<='Z')?c+32:c;i++;}out[i]=0;return !b[i];}
static int setup(void){if(token)return 1;if(attempted)return 0;attempted=1;
#define GET(f,n) f=RRProc("gdiplus.dll",n);if(!f)return 0
GET(startup,"GdiplusStartup");GET(load_file,"GdipLoadImageFromFile");GET(load_stream,"GdipLoadImageFromStream");GET(dimensions_w,"GdipGetImageWidth");GET(dimensions_h,"GdipGetImageHeight");GET(bitmap,"GdipCreateBitmapFromScan0");GET(graphics,"GdipGetImageGraphicsContext");GET(interpolation,"GdipSetInterpolationMode");GET(pixel_offset,"GdipSetPixelOffsetMode");GET(draw,"GdipDrawImageRectRectI");GET(attributes,"GdipCreateImageAttributes");GET(wrap,"GdipSetImageAttributesWrapMode");GET(dispose_image,"GdipDisposeImage");GET(dispose_graphics,"GdipDeleteGraphics");GET(dispose_attributes,"GdipDisposeImageAttributes");
#undef GET
mem_stream=RRProc("shlwapi.dll","SHCreateMemStream");if(!mem_stream)return 0;RU32 in[4]={1,0,0,0};return startup(&token,in,0)==0&&token;}
static RU32 crc(const RU8*b,RU32 n){RU32 c=~0u;while(n--){c^=*b++;for(int i=0;i<8;i++)c=(c>>1)^((0u-(c&1))&0xedb88320u);}return ~c;}
static int material_setup(void){if(materials)return 1;RU32 n;RU8*b=RRRead("Data\\Zeus_FE_MainMenu.jpg",RR_MATERIAL_LENGTH,&n);if(!b)return 0;if(n!=RR_MATERIAL_LENGTH||n<32)goto bad;RU32*end=(RU32*)(b+n-16);if(end[2]!=0x5452545a||end[3]!=0x314c4941||end[0]>n-16||end[1]!=n-16-end[0])goto bad;RU8*p=b+end[0];if(end[1]<16||((RU32*)p)[0]!=0x4d52545a||((RU32*)p)[1]!=0x31305441||crc(p,end[1])!=RR_MATERIAL_CRC)goto bad;RU32 count=((RU32*)p)[2],size=((RU32*)p)[3],index=16+count*72;if(count>64||index>end[1]||size!=end[1]-index)goto bad;for(RU32 i=0;i<count;i++){RU8*r=p+16+i*72;RU32 at=((RU32*)r)[16],len=((RU32*)r)[17];if(r[63]||!len||at>size||len>size-at)goto bad;}material_count=count;material_data_at=end[0]+index;material_data_size=size;materials=b;return 1;
bad:RRRelease(b);return 0;}
const RU8 *RRMaterialBytes(const char *name,RU32 *size){
 *size=0;if(!name||!material_setup())return 0;RU32 start=material_data_at-16-material_count*72;
 for(RU32 i=0;i<material_count;i++){RU8*r=materials+start+16+i*72;if(eq((char*)r,name)){*size=((RU32*)r)[17];return materials+material_data_at+((RU32*)r)[16];}}return 0;
}
static void release_stream(void*s){if(s){void**v=*(void***)s;((RU32(RW32*)(void*))v[2])(s);}}
static void*material(const char*name,void**stream){*stream=0;if(!material_setup())return 0;RU32 start=material_data_at-16-material_count*72;for(RU32 i=0;i<material_count;i++){RU8*r=materials+start+16+i*72;if(eq((char*)r,name)){RU32 at=((RU32*)r)[16],n=((RU32*)r)[17];if(at>material_data_size||n>material_data_size-at)return 0;void*s=mem_stream(materials+material_data_at+at,n),*image=0;if(!s)return 0;if(load_stream(s,&image)){release_stream(s);return 0;}*stream=s;return image;}}return 0;}
static void*source(const char*name){char path[80]="Data\\";RU16 wide[260];RU32 i=5;while(*name&&i<79)path[i++]=*name++;path[i]=0;if(*name||!RRPath(path,wide))return 0;void*image=0;return load_file(wide,&image)?0:image;}
static RU8*surface(void*image,RU32 sw,RU32 sh,RU32 w,RU32 h,int cover,void*layer,int lx,int ly){RU8*b=RRAllocate(w*h*4);void*canvas=0,*g=0,*attr=0;int ok=0;if(!b)return 0;if(bitmap(w,h,w*4,0x26200a,b,&canvas)||graphics(canvas,&g)||interpolation(g,7)||pixel_offset(g,2)||attributes(&attr)||wrap(attr,3,0,0))goto done;RU32 dw=w,dh=h;if(cover){if(w*sh>=h*sw)dh=(sh*w+sw-1)/sw;else dw=(sw*h+sh-1)/sh;}if(draw(g,image,((int)w-(int)dw)/2,0,dw,dh,0,0,sw,sh,2,attr,0,0))goto done;if(layer){RU32 lw,lh;if(dimensions_w(layer,&lw)||dimensions_h(layer,&lh)||lw>4096||lh>4096||draw(g,layer,(int)w/2+lx,(int)h/2+ly,lw,lh,0,0,lw,lh,2,0,0,0))goto done;}ok=1;
done:if(attr)dispose_attributes(attr);if(g)dispose_graphics(g);if(canvas)dispose_image(canvas);if(!ok){RRRelease(b);return 0;}return b;}
static RU32 reflected(RU32 value,RU32 size,RU32 sea){if(value<size)return value;RU32 q=(value-(size-sea))%(sea*2);return size-sea+(q<sea?q:sea*2-1-q);}
/* Same function is called by the production hooks and standalone x86 probe. */
static int loading(const char *name){
 const char *p="zeus_load";int i=0,max=4;
 if(name[0]=='p'){p="poseidon_load";max=8;}
 while(p[i]&&p[i]==name[i])i++;
 return !p[i]&&name[i]>='1'&&name[i]<='0'+max&&eq(name+i+1,".jpg");
}
RU8*RRRenderScene(const char*name,RU32 w,RU32 h,int map){if(!name||!w||!h||w>3840||h>2160||!setup())return 0;void*image=0,*layer=0,*stream=0,*layer_stream=0;int cover=0,lx=0,ly=0;RU8*rgba=0,*out=0;RU32 sw=0,sh=0;char key[80];
if(map){RU32 i=0;const char*pre="maps/";while(*pre)key[i++]=*pre++;for(RU32 j=0;name[j]&&i<79;j++)key[i++]=name[j];key[i]=0;image=material(key,&stream);}
else {const char*bg=name;int layered=1;if(eq(name,"zeus_fe_mainmenu.jpg")){lx=-147;ly=-227;bg=0;}else if(eq(name,"poseidon_fe_mainmenu.jpg")){lx=-332;ly=-237;cover=1;bg=0;}else if(eq(name,"zeus_fe_choosegame.jpg")){lx=-192;ly=-287;cover=1;bg=0;}else if(eq(name,"zeus_fe_campaignselection.jpg")){lx=-36;ly=-285;bg="Zeus_Victory.jpg";}else if(eq(name,"zeus_fe_tutorials.jpg")){lx=-352;ly=-276;bg="Zeus_FE_Registry.jpg";}else {layered=0;cover=loading(name);}image=bg?source(bg):material("main-background.png",&stream);if(layered){RU32 i=0;while(name[i]&&i<74){key[i]=name[i];i++;}key[i++]='.';key[i++]='p';key[i++]='n';key[i++]='g';key[i]=0;layer=material(key,&layer_stream);if(!layer)goto done;}}
if(!image||dimensions_w(image,&sw)||dimensions_h(image,&sh)||!sw||!sh||sw>8192||sh>8192)goto done;
if(map){if(sw<376||sh<384)goto done;rgba=surface(image,sw,sh,sw,sh,0,0,0,0);}else rgba=surface(image,sw,sh,w,h,cover,layer,lx,ly);if(!rgba)goto done;out=GAME_ALLOC(w*h*3);if(!out)goto done;for(RU32 y=0;y<h;y++)for(RU32 x=0;x<w;x++){RU32 a=map?(reflected(y,sh,384)*sw+reflected(x,sw,376))*4:(y*w+x)*4,b=(y*w+x)*3;out[b]=rgba[a];out[b+1]=rgba[a+1];out[b+2]=rgba[a+2];}
done:RRRelease(rgba);if(layer)dispose_image(layer);release_stream(layer_stream);if(image)dispose_image(image);release_stream(stream);return out;}
/* One high-resolution source is decoded for this request and disposed before
 * returning. The game retains only the rendered image, never per-mode files. */
RU8 *WMRenderMap(int kind,const WMFit *fit) {
 static const char *const names[]={"world/map_greece.png","world/map_poseidon_1-3.png","world/map_poseidon_4.png"};
 static const RU32 dimensions[3][2]={{5000,2952},{5636,3448},{6100,3616}};
 if(kind<0||kind>4||!fit||fit->width<599||fit->width>3659||fit->height<1||fit->height>2130||!setup())return 0;
 int source_index=kind==0?0:kind==4?2:1;void *stream=0,*im=material(names[source_index],&stream),*canvas=0,*g=0,*attr=0;
 RU8 *rgba=0,*out=0;RU32 sw,sh,w=fit->width,h=fit->height;int x,y,pw,ph;
 if(!im||dimensions_w(im,&sw)||dimensions_h(im,&sh)||sw!=dimensions[source_index][0]||sh!=dimensions[source_index][1])goto done;
 rgba=RRAllocate(w*h*4);if(!rgba)goto done;
 for(RU32 i=0;i<w*h;i++){rgba[i*4]=126;rgba[i*4+1]=90;rgba[i*4+2]=30;rgba[i*4+3]=255;}
 if(bitmap(w,h,w*4,0x26200a,rgba,&canvas)||graphics(canvas,&g)||interpolation(g,7)||pixel_offset(g,2)||attributes(&attr)||wrap(attr,4,0,0))goto done;
 WMPlace(kind,fit,&x,&y,&pw,&ph);
 if(draw(g,im,x,y,pw,ph,0,0,sw,sh,2,attr,0,0))goto done;
 /* Match the upstream extra edge column: it is padding, not a new coordinate. */
 for(RU32 yy=0;yy<h;yy++)for(int c=0;c<4;c++)rgba[(yy*w+w-1)*4+c]=rgba[(yy*w+w-2)*4+c];
 out=GAME_ALLOC(w*h*3);if(!out)goto done;
 for(RU32 i=0;i<w*h;i++)for(int c=0;c<3;c++)out[i*3+c]=rgba[i*4+c];
done:
 if(attr)dispose_attributes(attr);if(g)dispose_graphics(g);if(canvas)dispose_image(canvas);
 RRRelease(rgba);if(im)dispose_image(im);release_stream(stream);return out;
}
static int active(void){return QolResolutionEnabled&&D(0xf2a770)==3&&RRCurrentMode>0&&RRCurrentMode<10;}
RU8*RRImage(const char*path,RU32 w,RU32 h){char name[64];if(!active()||!name_of(path,name))return 0;static const char*const names[]={"zeus_fe_mainmenu.jpg","poseidon_fe_mainmenu.jpg","zeus_fe_choosegame.jpg","zeus_fe_campaignselection.jpg","zeus_fe_tutorials.jpg","zeus_fe_missionintroduction.jpg","zeus_fe_registry.jpg","poseidon_fe_registry.jpg","zeus_victory.jpg","zeus_defeat.jpg","scoreb.jpg","zeus_load1.jpg","zeus_load2.jpg","zeus_load3.jpg","zeus_load4.jpg","poseidon_load1.jpg","poseidon_load2.jpg","poseidon_load3.jpg","poseidon_load4.jpg","poseidon_load5.jpg","poseidon_load6.jpg","poseidon_load7.jpg","poseidon_load8.jpg"};for(RU32 i=0;i<sizeof names/sizeof names[0];i++)if(eq(name,names[i]))return RRRenderScene(name,w,h,0);return 0;}
RU32 RRMap(const char*path,void**pixels,RU32*w,RU32*h){
 char name[64];if(!active()||!name_of(path,name))return 0;int index=WMMapIndex(name);if(index<0)return 0;
 RU32 sw=D(0xf2a6b4),sh=D(0xf2a6b0),viewport=D(0x58e2ca);
 if(sw<1024||sh<720||sw>3840||sh>2160||viewport<598||viewport>3658)return 0;
 RU32 width=viewport+1,height=sh-30,size=width*height*2;int kind=index<10?0:index-9,optimized=0;WMFit fit;
 /* Publish HD only after an exact-size unscaled reserve exists. Failure never
  * requires allocation to put the image and logical coordinates back together. */
 RU8*bgr=RRRenderScene(name,width,height,1);if(!bgr){WMForgetMap(index);return 0;}
 void*out=GAME_ALLOC(size);if(!out){GAME_FREE(bgr);WMForgetMap(index);return 0;}
 ((void(*)(const void*,void*,RU32,RU32,RU32))0x504be0)(bgr,out,width,height,width);GAME_FREE(bgr);
 RU8*reserve=0;
 if(WMAllowed(index)&&WMComputeFit(kind,viewport,sh,&fit)) {
  reserve=RRAllocate(size);
  if(reserve) {
   for(RU32 i=0;i<size;i++)reserve[i]=((RU8*)out)[i];
   bgr=WMRenderMap(kind,&fit);
   if(bgr){((void(*)(const void*,void*,RU32,RU32,RU32))0x504be0)(bgr,out,width,height,width);GAME_FREE(bgr);optimized=1;}
  }
  if(!optimized){RRRelease(reserve);reserve=0;WMBlockMap(index);}
 }
 if(optimized)WMInstallBackup(index,reserve,size);
 if(*pixels)GAME_FREE(*pixels);*pixels=out;*w=width;*h=height;WMPublishMap(index,pixels,width,height,optimized?&fit:0);return size;
}
