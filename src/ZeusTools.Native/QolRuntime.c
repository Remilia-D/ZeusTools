/* SPDX-License-Identifier: GPL-3.0-only
 * Game menu/drawing conventions adapted from Andre Hamon, Zeus QOL
 * d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22/build/stubs.s.tmpl.
 * Shared runtime resolution uses separate bounded adapters; no player zoom. */
#include "QolKeyboard.h"
#include "CityPanorama.h"
#include "ResolutionRuntime.h"
#define W32 __attribute__((stdcall))
typedef unsigned char u8;typedef unsigned short u16;typedef unsigned int u32;
#define D(a) (*(volatile u32 *)(a))
#define B(a) (*(volatile u8 *)(a))
#define FN(a,t) ((t)(a))
#define IMP(a,t) ((t)D(a))
u32 QolKeyboardEnabled,QolExportEnabled,QolChineseEnabled;
u8 QolKeyMap[256];
static int initialized,page,wanted,capture=-1,save_failed,export_pending,export_busy;
struct SuppressedChar {u32 scan,time;};
static struct SuppressedChar suppressed_chars[64];
static u32 suppressed_count;
static u16 keys_path[260],export_path[260],export_directory[260],export_name[260];
static CPResult export_result;
struct Widget {short x1,y1,x2,y2;void(*click)(void);void(*other)(void);u32 type,param,unused;};
struct MenuItem {u16 y,text;void(*click)(void);u32 a,b;};
extern struct Widget QolOriginalWidgets[4];
struct Widget QolWidgets[19];
extern struct MenuItem QolOptions0[8],QolOptions1[4],QolOptions2[3],QolOptions3[3],QolFileMenu[7];
extern void QolOpenHook(void);
void QolKeyClick(void);void QolScrollClick(void);void QolResetClick(void);void QolCloseClick(void);
void QolKeysOpen(void);void QolExportOpen(void);void QolResolutionClick(void);
#include "QolStrings.generated.h"

static void cp(void*d,const void*s,u32 n){u8*a=d;const u8*b=s;while(n--)*a++=*b++;}
static void zero(void*d,u32 n){u8*a=d;while(n--)*a++=0;}
static const char *lang(const char *en,const char *zh){return QolChineseEnabled?zh:en;}
static void redraw(void){B(0xf2a6ce)=1;}
static int city(void){u32 s=B(0xf2a6dd);return s==1||s==0x20||s==0x48;}
static int gameplay(void){u32 s=B(0xf2a6dd);/* 0xf13c88 is the active text field index; original 0x508380 ignores input when <=0. */return (s==1||s==0x15||s==0x20||s==0x48||s==0x58)&&D(0xf13c88)==0;}
static int modifiers(void){return (IMP(0x5d81d4,short(W32*)(int))(0x10)&0x8000)||(IMP(0x5d81d4,short(W32*)(int))(0x11)&0x8000)||(IMP(0x5d81d4,short(W32*)(int))(0x12)&0x8000);}
static void *proc(void*module,const char*name){return IMP(0x5d808c,void*(W32*)(void*,const char*))(module,name);}
static void *library(const char*name){return IMP(0x5d8128,void*(W32*)(const char*))(name);}
static void *kernel;
static void *(W32 *create_file)(const u16*,u32,u32,void*,u32,u32,void*);
static u32(W32 *module_name)(void*,u16*,u32);
static u32(W32 *message_time)(void);
static int(W32 *flush_file)(void*);
static int(W32 *file_info)(void*,int,void*,u32);
static u32(W32 *last_error)(void);
static u32(W32 *map_virtual)(u32,u32);
static int(W32 *wide_message)(void*,const u16*,const u16*,u32);
static int(W32 *wide_to_ansi)(u32,u32,const u16*,int,char*,int,const char*,int*);
static int api(void){if(kernel)return create_file&&module_name&&message_time&&flush_file&&file_info&&last_error&&map_virtual;kernel=library("kernel32.dll");if(!kernel)return 0;
create_file=proc(kernel,"CreateFileW");module_name=proc(kernel,"GetModuleFileNameW");message_time=proc(library("user32.dll"),"GetMessageTime");flush_file=proc(kernel,"FlushFileBuffers");file_info=proc(kernel,"SetFileInformationByHandle");last_error=proc(kernel,"GetLastError");map_virtual=proc(library("user32.dll"),"MapVirtualKeyW");wide_message=proc(library("user32.dll"),"MessageBoxW");wide_to_ansi=proc(kernel,"WideCharToMultiByte");return create_file&&module_name&&message_time&&flush_file&&file_info&&last_error&&map_virtual;}
static int close_file(void*h){return IMP(0x5d80bc,int(W32*)(void*))(h);}
int QolWriteFile(void*h,const void*b,u32 n){u32 got=0;return IMP(0x5d8084,int(W32*)(void*,const void*,u32,u32*,void*))(h,b,n,&got,0)&&got==n;}
static void notification(const char*text){char*d=(char*)0x916af8;unsigned i;for(i=0;i<190&&text[i];i++)d[i]=text[i];d[i]=0;FN(0x5231e0,void(*)(int,int,int))(1000,0,0);}
static int make_key_path(void){u32 n,i;if(keys_path[0])return 1;if(!api())return 0;n=module_name(0,keys_path,260);if(!n||n>=260){keys_path[0]=0;return 0;}for(i=n;i&&keys_path[i-1]!='\\'&&keys_path[i-1]!='/';i--){}if(!i||i+16>=260){keys_path[0]=0;return 0;}const char*s="Zeus.keys";n=i;while(*s)keys_path[n++]=(u16)*s++;keys_path[n]=0;return 1;}
/* Public native seams exercise exactly the production I/O from a Windows
 * x86 offline host without executing any game code. Paths remain caller owned. */
int QolLoadKeysFromPath(const u16*path,u8*map){u8 b[261];u32 n=0,high=0;void*h;int ok=0;if(!api())return 0;h=create_file(path,0x80000000,1,0,3,0x80,0);if(h==(void*)-1)return 0;u32 len=IMP(0x5d80f4,u32(W32*)(void*,u32*))(h,&high);if(len==260&&!high&&IMP(0x5d8088,int(W32*)(void*,void*,u32,u32*,void*))(h,b,261,&n,0)&&n==260)ok=QKDecode(map,b,n);if(!close_file(h))ok=0;return ok;}
int QolSaveKeysToPath(const u16*path,const u8*map){u8 b[260];u16 temporary[260];struct Rename {u32 replace,root,length;u16 path[264];} rename;void*h=0;int ok,deleted;u32 n=0,i,k;if(!api()||QKEncode(map,b,260)!=260)return 0;while(n<250&&path[n])n++;if(!n||n>=250)return 0;for(i=0;i<n;i++){temporary[i]=path[i];rename.path[i]=path[i];}/* Win32 FileRenameInfo requires a terminated UTF-16 name even though
 * FileNameLength excludes its terminator. Keep the original absolute DOS/UNC path. */rename.path[n]=0;rename.replace=1;rename.root=0;rename.length=n*2;/* Unique CREATE_NEW slots avoid blocking all future saves after a crash. */for(k=1;k<100;k++){i=n;temporary[i++]='.';temporary[i++]='t';temporary[i++]='m';temporary[i++]='p';if(k>=10)temporary[i++]=(u16)('0'+k/10);temporary[i++]=(u16)('0'+k%10);temporary[i]=0;h=create_file(temporary,0x40010000,0,0,1,0x80,0);if(h!=(void*)-1)break;u32 e=last_error();if(e!=80&&e!=183)return 0;}if(h==(void*)-1)return 0;ok=QolWriteFile(h,b,260)&&flush_file(h);/* Rename through THIS OPEN HANDLE: atomic replacement, no close/rename race. */if(ok)ok=file_info(h,3,&rename,12+rename.length+2);if(!ok){deleted=1;file_info(h,4,&deleted,4);}if(!close_file(h))ok=0;return ok;}
static void load_keys(void){if(make_key_path())QolLoadKeysFromPath(keys_path,QolKeyMap);}
static int save_keys(void){return make_key_path()&&QolSaveKeysToPath(keys_path,QolKeyMap);}
static void changed(void){save_failed=!save_keys();redraw();}
void QolInitialize(void){unsigned i;if(initialized)return;initialized=1;QKReset(QolKeyMap);if(QolKeyboardEnabled)load_keys();static const u32 desc[4]={0x5eff10,0x5eff40,0x5eff80,0x5f0010};static const u32 cnt[4]={7,3,2,2};for(i=0;i<4;i++)D(desc[i]+12)=cnt[i]+!!QolKeyboardEnabled;D(0x5eff00+12)=6+!!QolExportEnabled;}
static void set_widget(unsigned i,int x,int y,int width,void(*fn)(void),int param){struct Widget*w=&QolWidgets[i];w->x1=(short)(x+12);w->y1=(short)y;w->x2=(short)(x+width-12);w->y2=(short)(y+20);w->click=fn;w->other=(void(*)(void))0x401000;w->type=0x01000000;w->param=(u32)param;w->unused=0;}
void QolSetPage(void){unsigned i;page=wanted;wanted=0;if(!page&&QolResolutionEnabled)page=2;capture=-1;save_failed=0;for(i=0;i<19;i++){zero(&QolWidgets[i],28);QolWidgets[i].x1=1;QolWidgets[i].x2=0;QolWidgets[i].y1=1;QolWidgets[i].y2=0;}if(!page){cp(QolWidgets,QolOriginalWidgets,4*28);return;}if(page==2){for(i=0;i<11;i++)set_widget(i,72+(i%2)*256,136+(i/2)*38,240,QolResolutionClick,i?(int)i-1:10);set_widget(18,224,380,192,QolCloseClick,0);return;}/* 576px panel fits the original 640px display. */for(i=0;i<17;i++){int col=i/9,row=i%9;set_widget(i,48+col*280+136,0x88+row*25,128,i?QolKeyClick:QolScrollClick,(int)i);}set_widget(17,134,0x88+9*25,224,QolResetClick,0);set_widget(18,374,0x88+9*25,192,QolCloseClick,0);}
void QolKeysOpen(void){if(!QolKeyboardEnabled)return;wanted=1;QolOpenHook();}
void QolKeyClick(void){int a=(int)D(0xf135f8);if(a>0&&a<17)capture=a;redraw();}
void QolScrollClick(void){int wasd=QolKeyMap[0x57]==0x26&&QolKeyMap[0x53]==0x28&&QolKeyMap[0x41]==0x25&&QolKeyMap[0x44]==0x27;QKScroll(QolKeyMap,!wasd);capture=-1;changed();}
void QolResetClick(void){QKReset(QolKeyMap);capture=-1;changed();}
void QolCloseClick(void){capture=-1;FN(0x401f70,void(*)(void))();}
void QolResolutionClick(void){u32 n=D(0xf135f8);if(n>=11)return;RRSelect(n);QolCloseClick();IMP(0x5d8218,int(W32*)(void*,u32,u32,u32))((void*)D(0xf2ab18),0x100,0x76,0);}
/* Inputs from the assembly hook retain the original WndProc frame and its
 * lParam. Every handled physical press selects exactly ONE original dispatcher. */
u32 QolKeyDown(u32 physical,u32 lparam){u32 route;if(!initialized)QolInitialize();if(B(0xf2a6dd)==0x0a&&page==2){if(physical==0x1b)QolCloseClick();return 0;}if(B(0xf2a6dd)==0x0a&&page==1){if(capture>=0){if(physical==0x1b)capture=-1;else if(physical==8){QKBind(QolKeyMap,QKActions[capture],0);capture=-1;changed();}else if(QKAllowed(physical)){QKBind(QolKeyMap,QKActions[capture],physical);capture=-1;changed();}redraw();}else if(physical==0x1b)QolCloseClick();return 0;}capture=-1;if(!QolKeyboardEnabled||!gameplay()||modifiers()||!QKAllowed(physical)||!api()){return physical;}
/* TranslateMessage queues characters after already-pending input. Keep each
 * handled character-producing press until its matching WM_CHAR is consumed. */if(physical==0x20||physical==0xbd||(physical>=0x30&&physical<=0x39)||(physical>=0x41&&physical<=0x5a)){if(suppressed_count==64)return physical;suppressed_chars[suppressed_count].scan=(lparam>>16)&0x1ff;suppressed_chars[suppressed_count].time=message_time();suppressed_count++;}route=QKRoute(QolKeyMap,physical,!!(lparam&0x40000000));return route;}
u32 QolCharacter(u32 character,u32 lparam){u32 i,j,scan=(lparam>>16)&0x1ff,time=api()?message_time():0;(void)character;/* Exact queued-event matches remain valid across UI changes and interleaved
 * keydown messages. Text input without a matching handled event passes through. */for(i=0;i<suppressed_count;i++)if(suppressed_chars[i].scan==scan&&suppressed_chars[i].time==time){for(j=i+1;j<suppressed_count;j++)suppressed_chars[j-1]=suppressed_chars[j];suppressed_count--;return 0;}if(B(0xf2a6dd)==0x0a&&page==1)return 0;return 1;}
u32 QolPoll(u32 physical){if(QolKeyboardEnabled&&gameplay()&&!modifiers()&&physical<256){physical=QKInverse(QolKeyMap,physical);if(!physical)return 0;}return (u32)(unsigned short)IMP(0x5d81d4,short(W32*)(int))((int)physical);}
const char*QolText(u32 group,u32 index){if(index==100&&group==2&&QolKeyboardEnabled)return lang("Custom key bindings",S_KEYS);if(index==100&&group==1&&QolExportEnabled)return lang("Export city panorama",S_EXPORT);return 0;}
static int font(void){u32 p=D(0x12afbec);if(D(0x12bc820)>=1)p+=8;return (int)D(p+4);}
static int text_width(const char*s,int f){return FN(0x507da0,int(*)(const char*,int))(s,f);}
u32 QolWidth(u32 group){u32 width=D(0xf9d950+group*4);const char*s=QolText(group,100);if(s){u32 w=(u32)text_width(s,font())/16+2;if(w>width)width=w;}return width;}
static void text(const char*s,int x,int y,int color){FN(0x508800,void(*)(const char*,int,int,int,int,int))(s,x,y,font(),color,0);}
static const char*key_name(unsigned p,char*out){if(!p)return lang("None",S_NONE);if(p==0x20)return "Space";if(p==0xbd)return "-";if((p>='A'&&p<='Z')||(p>='0'&&p<='9')){out[0]=(char)p;out[1]=0;return out;}static const char*const names[]={"PgUp","PgDn","End","Home","Left","Up","Right","Down"};if(p>=0x21&&p<=0x28)return names[p-0x21];if(p==0x2d)return "Insert";if(p==0x2e)return "Delete";return "?";}
static void button(unsigned i,int x,int y,int blocks,const char*s){int bx=(int)D(0xf2a6ac),by=(int)D(0xf2a6a8),active=D(0x781844)==i+1;FN(0x512d80,void(*)(int,int,int,int,int,int,int,int))(2,x+bx,y+by,blocks,0,active?1:2,bx,by);int w=text_width(s,font());text(s,x+bx+(blocks*16-w)/2,y+by+4,active?0xfac1:0x2bf);}
int QolDrawPage(void){unsigned i;if(page==2){int bx=(int)D(0xf2a6ac),by=(int)D(0xf2a6a8);FN(0x512ff0,void(*)(int,int,int,int,int,int))(32+bx,0x50+by,36,24,bx,by);text(lang("Display resolution",S_RESOLUTION),bx+224,by+100,0x2bf);for(i=0;i<11;i++)button(i,72+(i%2)*256,136+(i/2)*38,15,i?RRNames[i-1]:"800 x 600");button(18,224,380,12,lang("Close",S_CLOSE));text(lang("F7: next / Shift+F7: previous",S_RES_HINT),bx+96,by+414,0x2bf);if(RRModeRejected)text(lang("Cannot switch. Previous resolution retained.",S_RES_REJECTED),bx+56,by+444,0x2bf);else if(RRSaveFailed)text(lang("Save failed. Selection lasts until exit.",S_SAVE_FAILED),bx+56,by+444,0x2bf);FN(0x59fcf0,void(*)(void))();D(0x10dfee8)=0x32;return 1;}if(page!=1)return 0;int bx=(int)D(0xf2a6ac),by=(int)D(0xf2a6a8);FN(0x512ff0,void(*)(int,int,int,int,int,int))(32+bx,0x50+by,36,24,bx,by);const char*title=lang("Custom key bindings",S_KEYS);text(title,bx+320-text_width(title,font())/2,by+0x64,0x2bf);for(i=0;i<17;i++){int x=48+(int)(i/9)*280,y=0x88+(int)(i%9)*25;char key[2];const char*s;if(!i)s=(QolKeyMap[0x57]==0x26)?"WASD":lang("Arrow keys",S_ARROWS);else s=(capture==(int)i)?lang("Press key",S_PRESS):key_name(QKInverse(QolKeyMap,QKActions[i]),key);const char*label=QolChineseEnabled?QolActionChinese[i]:QolActionEnglish[i];text(label,bx+x,by+y+4,0x2bf);button(i,x+136,y,8,s);}button(17,134,0x88+9*25,14,lang("Reset defaults",S_RESET));button(18,374,0x88+9*25,12,lang("Close",S_CLOSE));text(lang("Click a key to change it. Backspace: clear. Esc: cancel.",S_HINT),bx+56,by+0x88+10*25,0x2bf);if(save_failed)text(lang("Save failed. Changes only apply until the game closes.",S_SAVE_FAILED),bx+56,by+0x88+11*25,0x2bf);FN(0x59fcf0,void(*)(void))();D(0x10dfee8)=0x32;return 1;}

/* UTF-16 file picker separates Windows path support from the original game's
 * ANSI text input. It only queues a request; no file is created in the menu. */
struct OpenFileNameW{u32 size;void*owner,*instance;const u16*filter;u16*custom;u32 custom_max,index;u16*file;u32 file_max;u16*title;u32 title_max;const u16*initial,*caption;u32 flags;u16 offset,extension;const u16*default_ext;u32 data;void*hook;const u16*template_name;void*reserved;u32 reserved2,flags_ex;};
static void error_dialog(const u16*msg){if(wide_message)wide_message((void*)D(0xf2ab18),msg,QolChineseEnabled?W_EXPORT:W_EXPORT_EN,0x10);}
void QolExportOpen(void){struct OpenFileNameW o;void*comdlg;int(W32 *pick)(struct OpenFileNameW*);u32(W32*extended)(void);int(W32*folder)(void*,int,void*,u32,u16*);unsigned i,n,last=0;if(!QolExportEnabled)return;if(!city()||D(0xf13c88)){api();error_dialog(QolChineseEnabled?W_NEED_CITY:W_NEED_CITY_EN);return;}if(export_pending||export_busy)return;if(!api()){error_dialog(QolChineseEnabled?W_API_ERROR:W_API_ERROR_EN);return;}comdlg=library("comdlg32.dll");pick=proc(comdlg,"GetSaveFileNameW");extended=proc(comdlg,"CommDlgExtendedError");folder=proc(library("shell32.dll"),"SHGetFolderPathW");if(!pick||!extended||!folder){error_dialog(QolChineseEnabled?W_API_ERROR:W_API_ERROR_EN);return;}export_directory[0]=0;if(folder(0,0x10,0,0,export_directory)!=0){error_dialog(QolChineseEnabled?W_PATH_ERROR:W_PATH_ERROR_EN);return;}const u16*initial=QolChineseEnabled?W_DEFAULT_NAME:W_DEFAULT_NAME_EN;for(i=0;initial[i];i++)export_path[i]=initial[i];export_path[i]=0;zero(&o,sizeof o);o.size=sizeof o;o.owner=(void*)D(0xf2ab18);o.filter=W_PNG_FILTER;o.index=1;o.file=export_path;o.file_max=260;o.initial=export_directory;o.caption=QolChineseEnabled?W_PICK_TITLE:W_PICK_TITLE_EN;o.default_ext=W_PNG_EXT;o.flags=0x00080000|0x00010000|0x00000800|0x00000008|0x02000000;/* Explorer, NOTESTFILECREATE, path must exist, NOCHANGEDIR, DONTADDTORECENT; deliberately NO overwrite prompt. */if(!pick(&o)){if(extended())error_dialog(QolChineseEnabled?W_PICK_ERROR:W_PICK_ERROR_EN);return;}for(n=0;n<260&&export_path[n];n++)if(export_path[n]=='\\'||export_path[n]=='/')last=n;if(n>=260||!last||last+1==n){error_dialog(QolChineseEnabled?W_PATH_ERROR:W_PATH_ERROR_EN);return;}for(i=0;i<last;i++)export_directory[i]=export_path[i];export_directory[last]=0;unsigned len=n-last-1;for(i=0;i<len;i++)export_name[i]=export_path[last+1+i];if(len>4&&export_name[len-4]=='.'&&(export_name[len-3]|32)=='p'&&(export_name[len-2]|32)=='n'&&(export_name[len-1]|32)=='g')len-=4;export_name[len]=0;export_pending=1;redraw();}
static void*panorama_allocate(u32 n){return IMP(0x5d804c,void*(W32*)(void*,u32,u32,u32))(0,n,0x3000,4);}
static void panorama_release(void*p){if(p)IMP(0x5d8050,int(W32*)(void*,u32,u32))(p,0,0x8000);}
static int panorama_draw(int x,int y,int map){FN(0x44a830,void(*)(int,int,int))(x,y,map);return 1;}
void*QolPanoramaCreate(const u16*path,int*exists){*exists=0;if(!api())return 0;void*h=create_file(path,0x40010000,0,0,1,0x80,0);*exists=0;if(h!=(void*)-1)return h;u32 e=last_error();*exists=e==80||e==183;return 0;}
int QolPanoramaFinish(void*h,int commit,int*cleanup_failed){int ok=commit&&flush_file(h);*cleanup_failed=0;if(!ok){int remove=1;if(!file_info(h,4,&remove,4))*cleanup_failed=1;}if(!close_file(h)){*cleanup_failed=1;ok=0;}return ok;}
static void export_notification(void){char msg[192];unsigned i=0,j=0;const char*prefix;const u16*file=export_result.path;int count,used=0;if(export_result.code){prefix=export_result.cleanup_failed?lang("Export failed; the incomplete file could not be removed.",S_EXPORT_CLEANUP):export_result.code==CP_NAME_EXHAUSTED?lang("Export failed: all 99 numbered names already exist.",S_EXPORT_EXHAUSTED):export_result.code==CP_NAME?lang("Export failed: invalid file name or path.",S_EXPORT_NAME):lang("City panorama export failed. Check the path, permissions and free space.",S_EXPORT_FAILED);notification(prefix);return;}for(j=0;export_result.path[j];j++)if(export_result.path[j]=='\\'||export_result.path[j]=='/')file=export_result.path+j+1;prefix=lang("Saved in the selected folder: ",S_EXPORT_SAVED);while(prefix[i]&&i<90){msg[i]=prefix[i];i++;}msg[i]=0;if(wide_to_ansi){count=wide_to_ansi(QolChineseEnabled?936:0,0,file,-1,msg+i,(int)(191-i),"?",&used);if(!count){const char*ok=lang("City panorama saved.",S_EXPORT_OK);notification(ok);return;}}notification(msg);}
void QolDrawCity(int x,int y,int map){if(export_pending){export_pending=0;if(QolExportEnabled&&city()&&!export_busy){CPInput in;zero(&in,sizeof in);export_busy=1;if(api()){in.platform.allocate=panorama_allocate;in.platform.release=panorama_release;in.platform.draw=panorama_draw;in.platform.create_new=QolPanoramaCreate;in.platform.write=QolWriteFile;in.platform.finish=QolPanoramaFinish;in.directory=export_directory;in.name=export_name;in.framebuffer=(u8*)D(0xf9c100);in.pitch=D(0xf2a698);in.screen_width=D(0xf2a6b4);in.screen_height=D(0xf2a6b0);in.layout=D(0xf9c0e4);in.left=(int)D(0x7d3b94);in.right=(int)D(0x7d3b90);in.top=(int)D(0x7d3b8c);in.bottom=(int)D(0x7d3b88);u32 facing=D(0xda2f88),index=facing==0?0:facing==2?1:facing==4?2:3;int end=(int)D(0xfa05a8)-(int)B(0x8f9820+index)-4;in.world_x=60*(int)D(0xfa05b4)+in.left;in.world_y=15*(int)D(0xfa05ac)+15;in.width=60*((int)D(0xfa05b0)-(int)D(0xfa05b4))-2;in.height=15*(end-(int)D(0xfa05ac)-1);in.columns=(int)D(0x7d3bbc);in.rows=(int)D(0x7d3bb8);in.map_base=(int)D(0xda2f80);in.hot[0]=(u32*)0xfa05f0;in.hot[1]=(u32*)0xfa05f4;in.hot[2]=(u32*)0xda2f6c;in.hot[3]=(u32*)0xda2fa8;CityPanoramaExport(&in,&export_result);}else export_result.code=CP_API;export_busy=0;redraw();export_notification();}else notification(lang("Export canceled: the city screen is no longer active.",S_EXPORT_CANCELLED));}FN(0x44a830,void(*)(int,int,int))(x,y,map);}
