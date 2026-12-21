/* SPDX-License-Identifier: GPL-3.0-only
 * Geographic registration and scoped coordinates adapted from zeus-qol
 * d67cb53 mapfit.py / stubs.s.tmpl. Images and positions share WMFit.
 * No file writes. Saving suspends transforms before any game serialization.
 */
#include "WorldMapRuntime.h"
#define D(a) (*(volatile RU32 *)(a))
#define ROUTES 232
#define CITIES 200
#define POINT_CAP 0x80000u
#define FRAME_CAP 128
static const int pictures[5][6] = {
 {5000,2952,1648,0,3352,2952}, {5636,3448,887,255,3352,2952},
 {5636,3448,1751,0,3885,3425}, {5636,3448,0,495,3352,2952},
 {6100,3616,613,291,3352,2952}
};
typedef struct { short x,y; } Point;
typedef struct { Point *points; RU32 count, offset; } RouteShadow;
typedef struct { void **slot, *pixels; RU32 mode, generation; int width,height,optimized; WMFit fit; } Scene;
typedef struct { RU32 caller,saving; } Frame;
static Scene scenes[14];
static RU32 blocked[14], generation=1, depth, saving_depth, scaled;
static Frame frames[FRAME_CAP];
static Point cities[CITIES], *shadow;
static RouteShadow routes[ROUTES];
static RU32 shadow_capacity;
static WMFit current;
static RU8 *backup;
static RU32 backup_bytes, suspended_scope;
static int backup_index=-1;
static int half_floor(int value) { return value>=0?value/2:(value-1)/2; }

int WMMapIndex(const char *name) {
 const char *prefix="zeus_mapofgreece"; int n=0;
 while(prefix[n] && prefix[n]==name[n]) n++;
 if(!prefix[n] && name[n]>='0' && name[n]<='1' && name[n+1]>='0' && name[n+1]<='9') {
  int i=(name[n]-'0')*10+name[n+1]-'0';
  if(i>=1 && i<=10 && name[n+2]=='.' && name[n+3]=='j' && name[n+4]=='p' && name[n+5]=='g' && !name[n+6]) return i-1;
 }
 prefix="poseidon_map0"; n=0;
 while(prefix[n] && prefix[n]==name[n]) n++;
 if(!prefix[n] && name[n]>='1' && name[n]<='4' && name[n+1]=='.' && name[n+2]=='j' && name[n+3]=='p' && name[n+4]=='g' && !name[n+5]) return 10+name[n]-'1';
 return -1;
}
void WMPlace(int kind,const WMFit *f,int *x,int *y,int *w,int *h) {
 const int *p=pictures[kind]; int dw=838*f->scale>>16,dh=738*f->scale>>16;
 *x=f->x-(p[2]*dw+p[4]/2)/p[4]; *y=f->y-(p[3]*dh+p[5]/2)/p[5];
 *w=(p[0]*dw+p[4]/2)/p[4]; *h=(p[1]*dh+p[5]/2)/p[5];
}
int WMComputeFit(int kind,int viewport,int screen_height,WMFit *f) {
 if(kind<0 || kind>4 || viewport<598 || viewport>3658 || screen_height<600 || screen_height>2160) return 0;
 int vh=screen_height-30; f->scale=(vh*65536+737)/738; f->x=viewport-(838*f->scale>>16); f->y=0;
 f->width=viewport+1; f->height=vh; f->off=kind==2?63:0;
 if(kind==4) {
  int land_h=(vh*pictures[4][5]+pictures[4][1]-1)/pictures[4][1];
  f->scale=(land_h*65536+737)/738; f->x=f->y=0;
  int x,y,w,h; WMPlace(kind,f,&x,&y,&w,&h); f->x=half_floor(viewport-w)-x; f->y=half_floor(vh-h)-y;
 } else if(kind>0) {
  int base=vh*65536/738, limit=base/50; WMFit trial=*f;
  for(int z=0;z<=limit;z+=16) {
   trial.scale=base+z; int dw=838*trial.scale>>16;
   trial.x=kind==3?0:kind==2?viewport-dw:(viewport-dw)/2;
   int x,y,w,h; WMPlace(kind,&trial,&x,&y,&w,&h);
   if(x<=0 && y<=0 && x+w>=viewport && y+h>=vh) { *f=trial; return 1; }
  }
  f->scale=base; int dw=838*base>>16; f->x=kind==3?0:kind==2?viewport-dw:(viewport-dw)/2;
 }
 return 1; /* Any uncovered area is explicitly initialized as ocean. */
}
static int editor(void) {
 RU8 screen=*(volatile RU8 *)0xf2a6dd;
 return screen==0x15 || (screen==3 && D(0x781894)==0x15);
}
static int active(void) { return QolResolutionEnabled && D(0xf2a770)==3 && RRCurrentMode>0 && RRCurrentMode<10; }
int WMAllowed(int index) { return index>=0 && index<14 && !blocked[index] && !editor() && !depth; }
void WMBlockMap(int index) { if(index>=0 && index<14) blocked[index]=1; }
void WMForgetMap(int index) { if(index>=0 && index<14) scenes[index].slot=0; }
void WMPublishMap(int index,void **slot,int width,int height,const WMFit *fit) {
 if(index<0 || index>=14) return;
 Scene *s=&scenes[index]; s->slot=slot; s->pixels=*slot; s->width=width; s->height=height;
 s->mode=RRCurrentMode; s->generation=generation; s->optimized=fit!=0; if(fit) s->fit=*fit;
}
static int transform(int value,int horizontal) {
 long long v=value+(horizontal?current.off:0);
 return (int)((v*current.scale)>>16)+(horizontal?current.x-current.off:current.y);
}
static int fits(Point *p) {
 int x=transform(p->x,1),y=transform(p->y,0);
 return x>=-32768 && x<=32767 && y>=-32768 && y<=32767;
}
static Point *city(int i) { return (Point *)(0x8febec+i*0x48); }
static RU32 *route(int i) { return (RU32 *)(0x9034f8+i*0x144); }
static void restore_point(Point *p,const Point *saved) {
 if(p->x==transform(saved->x,1)) p->x=saved->x;
 if(p->y==transform(saved->y,0)) p->y=saved->y;
}
static void restore(void) {
 if(!scaled) return; scaled=0;
 for(int i=0;i<CITIES;i++) restore_point(city(i),&cities[i]);
 for(int i=0;i<ROUTES;i++) {
  RouteShadow *s=&routes[i]; RU32 *r=route(i);
  if(!s->points || r[1]!=(RU32)s->points || r[0x134/4]!=s->count) continue;
  for(RU32 j=0;j<s->count;j++) restore_point((Point *)((RU8 *)s->points+j*6),shadow+s->offset+j);
 }
}
/* A paired unscaled image is prepared before publishing an optimized image.
 * Only one such reserve exists. Before evicting it, demote the corresponding
 * game cache in place; no allocation or file I/O is needed on failure/save. */
static void demote(void) {
 restore();
 if(backup && backup_index>=0) {
  Scene *s=&scenes[backup_index];
  if(s->slot && *s->slot==s->pixels && s->optimized) {
   RU8 *p=s->pixels;for(RU32 i=0;i<backup_bytes;i++)p[i]=backup[i];s->optimized=0;
  }
 }
}
void WMInstallBackup(int index,RU8 *pixels,RU32 bytes) {
 demote(); RRRelease(backup); backup=pixels;backup_bytes=bytes;backup_index=index;
}
void WMReset(void) {
 demote();RRRelease(backup);backup=0;backup_index=-1;generation++; if(!generation) generation=1;
 for(int i=0;i<14;i++) { scenes[i].slot=0; blocked[i]=0; }
 /* The game owns image buffers. Only our coordinate scratch is released here. */
 RRRelease(shadow); shadow=0; shadow_capacity=0;
}
static int prepare_coordinates(void) {
 RU32 count=0;
 for(int i=0;i<ROUTES;i++) {
  RU32 *r=route(i),n=r[0x134/4];
  if(!r[1] || (int)n<=0) continue;
  if(n>POINT_CAP-count || r[1]>0xffffffffu-n*6) return 0;
  count+=n;
 }
 if(count>shadow_capacity) {
  Point *next=RRAllocate(count*sizeof(Point)); if(!next) return 0;
  RRRelease(shadow); shadow=next; shadow_capacity=count;
 }
 for(int i=0;i<CITIES;i++) if(!fits(city(i))) return 0;
 for(int i=0;i<ROUTES;i++) {
  RU32 *r=route(i),n=r[0x134/4]; if(!r[1] || (int)n<=0) continue;
  for(RU32 j=0;j<n;j++) if(!fits((Point *)(r[1]+j*6))) return 0;
 }
 return 1;
}
static void scale_point(Point *p,Point *saved) { *saved=*p; p->x=(short)transform(p->x,1); p->y=(short)transform(p->y,0); }
static void scale(void) {
 RU32 at=0;
 for(int i=0;i<CITIES;i++) scale_point(city(i),&cities[i]);
 for(int i=0;i<ROUTES;i++) {
  RU32 *r=route(i),n=r[0x134/4]; RouteShadow *s=&routes[i]; s->points=0;
  if(!r[1] || (int)n<=0) continue;
  s->points=(Point *)r[1]; s->count=n; s->offset=at;
  for(RU32 j=0;j<n;j++) scale_point((Point *)(r[1]+j*6),shadow+at++);
 }
 scaled=1;
}
static void **loaded_slot(void) {
 RU32 object=D(0x136f3e8); if(!object) return 0;
 RU32 id=D(object+4)+0x3c000, group=id>>14;
 if(group>=68) return 0;
 return (void **)(0x12afbe8+group*0xcc44+0xcc2c);
}
/* 1 = paired custom image; 0 = original image; -1 = unknown/mismatched image. */
static int scene(int index,Scene **out) {
 Scene *s=&scenes[index]; void **slot=loaded_slot();
 if(slot && s->slot==slot && s->pixels==*slot && s->mode==RRCurrentMode && s->generation==generation &&
    D(0x5fb7ac)==(RU32)s->width && D(0x5fb7b0)==(RU32)s->height) { *out=s; return 1; }
 return D(0x5fb7ac)<=838 && D(0x5fb7b0)<=738?0:-1;
}
static int begin(void) {
 if(saving_depth) return 0;
 if(!active()) return 1;
 if(editor()) { demote();suspended_scope=depth!=0;return 1; }
 if(suspended_scope || scaled) return 1;
 RU32 idx=D(0x90311c); if(idx<1 || idx>14) return 1; int index=(int)idx-1;
 Scene *s=0; int state=scene(index,&s);
 if(state==1 && !s->optimized && (blocked[index] || depth)) return 1;
 if(state==1 && s->optimized) {
  current=s->fit;
  if(backup && backup_index==index && !blocked[index] && prepare_coordinates()) { scale(); return 1; }
  blocked[index]=1;demote();return !s->optimized;
 }
 if(state==0) return 1;
 /* Drop the actual group cache name, then ask the original loader to rebuild.
  * A fallback image is published only after successful conversion/allocation.
  * If reload fails, reject this draw/hit instead of mixing image and coordinates. */
 void **slot=loaded_slot(); if(slot) *(RU8 *)((RU8 *)slot-0xcc2c+8)=0;
 ((void(*)(void))0x460580)();
 state=scene(index,&s);
 if(state==0) return 1;
 if(state!=1) return 0;
 if(!s->optimized) return 1;
 current=s->fit;
 if(backup && backup_index==index && !blocked[index] && prepare_coordinates()) { scale(); return 1; }
 blocked[index]=1;demote();if(!s->optimized)return 1;
 return 0;
}
/* Return 0: unchanged entry; 1: record return address; 2: reject draw/hit. */
RU32 WMEnter(RU32 caller,RU32 saving) {
 if(!QolResolutionEnabled && !depth) return 0;
 if(depth==FRAME_CAP) { demote();suspended_scope=1;for(int i=0;i<14;i++) blocked[i]=1;return saving?0:2; }
 if(saving) { demote();suspended_scope=1;saving_depth++; }
 else if(!begin()) return 2;
 frames[depth].caller=caller; frames[depth].saving=saving; depth++; return 1;
}
RU32 WMLeave(void) {
 if(!depth) return 0;
 Frame f=frames[--depth];
 if(f.saving) saving_depth--;
 /* Saving can rebuild route arrays. Finish the interrupted scope with paired
  * original coordinates/image; the next outer frame may optimize afresh. */
 if(!depth) { restore();suspended_scope=0; }
 return f.caller;
}
