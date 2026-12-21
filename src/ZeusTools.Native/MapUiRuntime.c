/* SPDX-License-Identifier: GPL-3.0-only
 * Registered QOL sprite masters: native-size crop through1600, background-only
 * extension through2160. No per-mode files or repeated decoration slices. */
#include "MapUiRuntime.h"
#define D(a) (*(volatile RU32 *)(a))
#define B(a) (*(volatile RU8 *)(a))
typedef int (__attribute__((thiscall)) *Draw)(void*,RU32,int,int,int,void*,int);
static RU16 *panel,*gap,*header;static const RU16 *mask;
static RU32 skin_key,format_key,pixel_key;
static int min(int a,int b){return a<b?a:b;}
static int max(int a,int b){return a>b?a:b;}
static int page(void){int p=B(0xf2a6dd);if(p==9)p=B(0xffa180);if(p==3)p=(int)D(0x781894);return p;}
static int active(void){int p=page();return QolResolutionEnabled&&D(0xf2a770)==3&&RRCurrentMode>0&&RRCurrentMode<10&&(p==0x14||p==0x34)&&D(0xf2a6b4)>=1024&&D(0xf2a6b4)<=3840&&D(0xf2a6b0)>=720&&D(0xf2a6b0)<=2160;}
void MUReset(void){RRRelease(panel);RRRelease(gap);RRRelease(header);panel=gap=header=0;mask=0;skin_key=format_key=pixel_key=0;}
void MUOrigin(int*x,int*y){*x=active()?(int)D(0xf2a6b4)-186:(int)D(0x10dff34)+(D(0xf2a6b4)<=800?16:0);*y=0;}
static RU16 *load(const char*name,RU32 w,RU32 h,const RU16 **raw){
 RU32 n;const RU8 *b=RRMaterialBytes(name,&n);if(!b||n!=8+w*h*2||((const RU32*)b)[0]!=w||((const RU32*)b)[1]!=h)return 0;
 const RU16 *src=(const RU16*)(b+8);RU16*out=RRAllocate(w*h*2);RU8*rgb=RRAllocate(w*h*3);
 if(!out||!rgb){RRRelease(out);RRRelease(rgb);return 0;}
 for(RU32 i=0;i<w*h;i++){RU16 v=src[i];if(v==0xf81f)v=0x09f4;rgb[3*i]=(v&31)<<3;rgb[3*i+1]=((v>>5)&31)<<3;rgb[3*i+2]=((v>>10)&31)<<3;}
 ((void(*)(const void*,void*,RU32,RU32,RU32))0x504be0)(rgb,out,w,h,w);RRRelease(rgb);if(raw)*raw=src;return out;
}
static int ensure(RU32 skin){
 RU32 f=D(0xf9c0e4),p=D(0xf2ab24);if(f>3){MUReset();return 0;}
 if(panel&&gap&&header&&skin_key==skin&&format_key==f&&pixel_key==p)return 1;
 MUReset();panel=load(skin?"ui/poseidon.555":"ui/zeus.555",186,2160,&mask);
 gap=load(skin?"ui/poseidon-gap.555":"ui/zeus-gap.555",48,2160,0);header=load("ui/header.555",3840,30,0);
 if(!panel||!gap||!header){MUReset();return 0;}skin_key=skin;format_key=f;pixel_key=p;return 1;
}
static void paint(int left,int top,int right,int bottom,int style){
 int w=(int)D(0xf2a6a0),h=(int)D(0xf2a69c),stride=(int)D(0xf2a698)/2;RU16*dst=(RU16*)D(0xf9c100);
 if(!dst||w<=0||w>3840||h<=0||h>2160||stride<w||stride>8192)return;
 int l=max(max(left,0),(int)D(0xf139bc)),t=max(max(top,0),(int)D(0xf139b4)),r=min(min(right,w),(int)D(0xf139b8)),b=min(min(bottom,h),(int)D(0xf139b0));
 int origin=(int)D(0xf2a6b4)-186;
 for(int y=t;y<b;y++)for(int x=l;x<r;x++){
  RU16 pixel=0x09f4;
  if(style==0&&header)pixel=header[y*3840+3840-origin+x];
  else if(style==1&&panel){int a=y*186+x-origin;pixel=mask[a]==0xf81f?gap[y*48+(x-origin)%48]:panel[a];}
  else if(style==2&&gap)pixel=gap[y*48+(x-left)%48];
  dst[y*stride+x]=pixel;
 }
}
int __attribute__((thiscall)) MUPanelDraw(void*self,RU32 id,int x,int y,int tint,void*clip,int mirror){
 if(!active()||tint||clip||mirror)return ((Draw)0x5acf50)(self,id,x,y,tint,clip,mirror);
 RU32 bank=id>>14;if(bank!=1&&bank!=52)return ((Draw)0x5acf50)(self,id,x,y,tint,clip,mirror);
 int ok=ensure(bank==52),left=(int)D(0xf2a6b4)-186,height=(int)D(0xf2a6b0),mapend=(int)D(0x58e2ca)+1;
 if(page()==0x34)paint(0,0,left,30,0);
 if(mapend<left)paint(mapend,30,left,height,2);
 paint(left,0,left+186,height,ok?1:2);
 if(!ok)return ((Draw)0x5acf50)(self,id,left,0,tint,clip,mirror);return 1;
}
void MUHeader(int x,int width){if(!active()){((void(*)(int,int))0x59ebe0)(x,width);return;}ensure(skin_key);paint(0,0,(int)D(0xf2a6b4)-186,30,0);}
