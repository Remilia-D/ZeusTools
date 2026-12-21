/* SPDX-License-Identifier: GPL-3.0-only
 * Display lifecycle adapted from Zeus QOL d67cb53; parameter values are the
 * tool's existing registered recipes. World-map lifecycle is handled by WorldMapRuntime. */
#include "ResolutionRuntime.h"
#include "WorldMapRuntime.h"
#include "MapUiRuntime.h"
#define D(a) (*(volatile RU32*)(a))
#define IMP(a,t) ((t)D(a))
#define FN(a,t) ((t)(a))
#include "ResolutionTables.generated.h"
extern RU32 QolChineseEnabled;
RU32 QolResolutionEnabled,RRInitialMode,RRCurrentMode,RRLastMode,RRSaveFailed,RRModeRejected,RRAppliedMode,RRAppliedGameMode;
static int initialized,has_saved_mode,selection=-1;
/* Keep persisted IDs 0..9 unchanged; 10 is the original 800x600 game mode. */
void *RRProc(const char*lib,const char*name){void*m=IMP(0x5d8128,void*(RW32*)(const char*))(lib);return m?IMP(0x5d808c,void*(RW32*)(void*,const char*))(m,name):0;}
void *RRAllocate(RU32 n){return IMP(0x5d804c,void*(RW32*)(void*,RU32,RU32,RU32))(0,n,0x3000,4);}
void RRRelease(void*p){if(p)IMP(0x5d8050,int(RW32*)(void*,RU32,RU32))(p,0,0x8000);}
int RRPath(const char*relative,RU16*out){RU32(RW32*get)(void*,RU16*,RU32)=RRProc("kernel32.dll","GetModuleFileNameW");if(!get)return 0;RU32 n=get(0,out,260),i;if(!n||n>=260)return 0;for(i=n;i&&out[i-1]!='\\'&&out[i-1]!='/';i--){}if(!i)return 0;while(*relative&&i<259)out[i++]=(RU16)*relative++;out[i]=0;return !*relative;}
RU8 *RRRead(const char*relative,RU32 limit,RU32*size){RU16 path[260];void*(RW32*open)(const RU16*,RU32,RU32,void*,RU32,RU32,void*)=RRProc("kernel32.dll","CreateFileW");*size=0;if(!open||!RRPath(relative,path))return 0;void*h=open(path,0x80000000,1,0,3,0x80,0);if(h==(void*)-1)return 0;RU32 high=0,n=IMP(0x5d80f4,RU32(RW32*)(void*,RU32*))(h,&high),got=0;RU8*b=(!high&&n&&n<=limit)?RRAllocate(n):0;if(b&&(!IMP(0x5d8088,int(RW32*)(void*,void*,RU32,RU32*,void*))(h,b,n,&got,0)||got!=n)){RRRelease(b);b=0;}if(!IMP(0x5d80bc,int(RW32*)(void*))(h)){RRRelease(b);b=0;}if(b)*size=n;return b;}
/* Save through an exclusively owned temporary handle. Existing unknown,
 * truncated, oversized or unreadable preferences are never replaced. */
int RRSaveModeToPath(const RU16 *path, RU32 initial, RU32 current) {
    RU16 temporary[260];
    struct Rename { RU32 replace,root,length; RU16 path[260]; } rename;
    RU32 n=0,got=0,high=0,k,i,previous[4],value[4]={0x3252535a,initial,current,0};
    int ok,deleted;
    void *h;
    void *(RW32 *open)(const RU16*,RU32,RU32,void*,RU32,RU32,void*)=RRProc("kernel32.dll","CreateFileW");
    int (RW32 *flush)(void*)=RRProc("kernel32.dll","FlushFileBuffers");
    int (RW32 *info)(void*,int,void*,RU32)=RRProc("kernel32.dll","SetFileInformationByHandle");
    RU32 (RW32 *error)(void)=RRProc("kernel32.dll","GetLastError");
    if(!open||!flush||!info||!error||initial>=10||current>=11)return 0;
    while(n<250&&path[n])n++;
    if(!n||n>=250)return 0;
    h=open(path,0x80000000,1,0,3,0x80,0);
    if(h==(void*)-1) { if(error()!=2)return 0; }
    else {
        RU32 length=IMP(0x5d80f4,RU32(RW32*)(void*,RU32*))(h,&high);
        ok=!high&&length==16&&IMP(0x5d8088,int(RW32*)(void*,void*,RU32,RU32*,void*))(h,previous,16,&got,0)&&got==16&&previous[0]==value[0]&&previous[1]<10&&previous[2]<11&&!previous[3];
        if(!IMP(0x5d80bc,int(RW32*)(void*))(h))ok=0;
        if(!ok)return 0;
    }
    for(i=0;i<n;i++){temporary[i]=path[i];rename.path[i]=path[i];}
    rename.path[n]=0;rename.replace=1;rename.root=0;rename.length=n*2;
    for(k=1;k<100;k++){
        i=n;temporary[i++]='.';temporary[i++]='t';temporary[i++]='m';temporary[i++]='p';
        if(k>=10)temporary[i++]=(RU16)('0'+k/10);
        temporary[i++]=(RU16)('0'+k%10);temporary[i]=0;
        h=open(temporary,0x40010000,0,0,1,0x80,0);
        if(h!=(void*)-1)break;
        RU32 e=error();if(e!=80&&e!=183)return 0;
    }
    if(h==(void*)-1)return 0;
    got=0;ok=IMP(0x5d8084,int(RW32*)(void*,const void*,RU32,RU32*,void*))(h,value,16,&got,0)&&got==16&&flush(h);
    if(ok)ok=info(h,3,&rename,12+rename.length+2);
    if(!ok){deleted=1;info(h,4,&deleted,4);}
    if(!IMP(0x5d80bc,int(RW32*)(void*))(h))ok=0;
    return ok;
}
static void save_mode(void){RU16 path[260];RRSaveFailed=!RRPath("Zeus.res",path)||!RRSaveModeToPath(path,RRInitialMode,RRCurrentMode);}
void RRInitialize(void){if(initialized||!QolResolutionEnabled)return;initialized=1;RRAppliedGameMode=D(0xf2a770);RRAppliedMode=RRAppliedGameMode==2?10:(RRInitialMode<10?RRInitialMode:0);RRCurrentMode=RRLastMode=RRAppliedMode;RU32 n;RU8*b=RRRead("Zeus.res",16,&n);if(b){RU32*v=(RU32*)b;if(n==16&&v[0]==0x3252535a&&v[1]==RRInitialMode&&v[2]<11&&!v[3]){RRCurrentMode=RRLastMode=v[2];has_saved_mode=1;}RRRelease(b);}}
void RRStartup(void){if(!QolResolutionEnabled)return;RRInitialize();RU32 mode=has_saved_mode?(RRCurrentMode==10?2:3):D(0xf2a770);RRApply(mode);D(0xf2a770)=RRAppliedGameMode;}
/* Resolve protections before writing any byte. Executable pages are writable
 * only for this bounded update, then restored; FlushInstructionCache follows. */
static int rejected(void){RRCurrentMode=RRAppliedMode;RRModeRejected=1;return 0;}
int RRApply(RU32 mode){if(!QolResolutionEnabled)return 1;RRInitialize();if(mode==3&&RRCurrentMode==10)mode=2;RU32 index=mode==3?RRCurrentMode:0;if(index>=10)return rejected();int(RW32*protect)(void*,RU32,RU32,RU32*)=RRProc("kernel32.dll","VirtualProtect");int(RW32*flush)(void*,const void*,RU32)=RRProc("kernel32.dll","FlushInstructionCache");if(!protect||!flush){return rejected();}RU32 old[128],i,j,ignored,at=0;if(RRRangeCount>128){return rejected();}/* The ranges are disjoint, but may share a page. Capture each prior
 * protection and restore in reverse order, so shared pages finish as RX. */for(i=0;i<RRRangeCount;i++){if(!protect((void*)RRRanges[i][0],RRRanges[i][1],0x40,&old[i])){while(i--){protect((void*)RRRanges[i][0],RRRanges[i][1],old[i],&ignored);}return rejected();}}
const RU8*src=(QolChineseEnabled?RRValuesChinese:RRValuesEnglish)+index*RRStride;for(i=0;i<RRRangeCount;i++)for(j=0;j<RRRanges[i][1];j++)((volatile RU8*)RRRanges[i][0])[j]=src[at++];int ok=1;i=RRRangeCount;while(i--)if(!protect((void*)RRRanges[i][0],RRRanges[i][1],old[i],&ignored))ok=0;flush((void*)-1,0,0);WMReset();MUReset();RRCurrentMode=RRAppliedMode=mode==2?10:index;RRAppliedGameMode=mode;RRModeRejected=!ok;D(0xf13470)=0;/* Existing world-map loader cache is keyed by game display mode. */for(i=0;i<68;i++){RU32 a=0x12aebe8+0x1008+i*0xcc44;RU32 n=D(a)|0x20202020;if((n==0x7375657a&&(D(a+4)|0x20202020)==0x70616d7f)||(n==0x65736f70&&(D(a+4)|0x20202020)==0x6e6f6469&&(D(a+8)|0x20202020)==0x70616d7f))*(volatile RU8*)a=0;}return 1;}
int RRRevert(RU32 mode){if(!QolResolutionEnabled)return 1;RRCurrentMode=RRLastMode;return RRApply(mode);}
void RRGood(RU32 mode){if(QolResolutionEnabled&&(mode==3||mode==2)&&!RRModeRejected){RRLastMode=RRCurrentMode;save_mode();}}
void RRSelect(RU32 n){if(QolResolutionEnabled&&n<11)selection=(int)n;}
RU32 RRCycle(void){if(!QolResolutionEnabled)return 3;RU8 state=*(volatile RU8*)0xf2a6dd;if(state==0x0f||state==0x0e||state==0x21||state==0x05){selection=-1;return D(0xf2a770);}RRInitialize();if(selection>=0){RRCurrentMode=(RU32)selection;selection=-1;}else {int previous=IMP(0x5d81d4,short(RW32*)(int))(0x10)&0x8000;RU32 current=D(0xf2a770)==2?10:RRCurrentMode;RRCurrentMode=(current+(previous?10:1))%11;}D(0xf13470)=0;return RRCurrentMode==10?2:3;}
