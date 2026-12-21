#!/usr/bin/env python3
"""Execute the ACTUAL linked x86 payload at its registered addresses offline.
Requires unicorn only for offline development; never executes or launches Zeus.
Uses the fixed original/Chinese binaries solely for bytes and font measurement.
"""
from pathlib import Path
import sys,json,struct,hashlib,argparse
P=Path(__file__).resolve().parents[1];BASE=P/'.scratch/qol-features/native'
parser=argparse.ArgumentParser();parser.add_argument('--native-dir',type=Path,default=BASE);parser.add_argument('--report',type=Path);cli=parser.parse_args();O=cli.native_dir
sys.path.insert(0,str(BASE/'python'))
from unicorn import Uc,UC_ARCH_X86,UC_MODE_32,UC_HOOK_CODE
from unicorn.x86_const import *
r=json.loads((O/'qol-runtime-layout.json').read_bytes());sy=r['symbols'];checks=[]
def ck(v,n):
 if not v:raise AssertionError(n)
 checks.append(n)
u=Uc(UC_ARCH_X86,UC_MODE_32);u.mem_map(0x400000,0x1b00000);u.mem_map(0x2000000,0x100000);u.mem_map(0x3000000,0x10000);u.mem_map(r['code_address'],0x100000);u.mem_map(r['data_address'],0x100000)
u.mem_write(r['code_address'],(O/'code.bin').read_bytes());u.mem_write(r['data_address'],(O/'data.bin').read_bytes())
# Actual shipped compact Chinese font bytes, read-only source image.
chinese=(BASE/'chinese-font-source.exe').read_bytes();ck(hashlib.sha256(chinese).hexdigest()=='6083c69fe81155b5e24809e71dbc7e1897e0c987d49cef67fc7eeb5b9502538e','registered Chinese font source')
pe=struct.unpack_from('<I',chinese,0x3c)[0];ns=struct.unpack_from('<H',chinese,pe+6)[0];ss=pe+24+struct.unpack_from('<H',chinese,pe+20)[0]
for i in range(ns):
 vs,rv,sz,rp=struct.unpack_from('<IIII',chinese,ss+i*40+8);u.mem_write(0x400000+rv,chinese[rp:rp+sz])
def put(a,v):u.mem_write(a,struct.pack('<I',v&0xffffffff))
def get(a):return struct.unpack('<I',u.mem_read(a,4))[0]
def cstring(a):
 b=bytearray()
 while u.mem_read(a+len(b),1)!=b'\0':b+=u.mem_read(a+len(b),1)
 return bytes(b)
APIBASE=0x3001000;api_addresses={};api_names={};msgtime=1234;modifiers=False
for i,name in enumerate(['LoadLibraryA','GetProcAddress','CreateFileW','GetModuleFileNameW','FlushFileBuffers','SetFileInformationByHandle','GetLastError','MapVirtualKeyW','GetMessageTime','MessageBoxW','WideCharToMultiByte','GetAsyncKeyState']):api_addresses[name]=APIBASE+16*i;api_names[APIBASE+16*i]=name
for va,name in [(0x5d8128,'LoadLibraryA'),(0x5d808c,'GetProcAddress'),(0x5d81d4,'GetAsyncKeyState')]:put(va,api_addresses[name])
stops=set();last_stop=0
regs=[UC_X86_REG_EAX,UC_X86_REG_EBX,UC_X86_REG_ECX,UC_X86_REG_EDX,UC_X86_REG_ESI,UC_X86_REG_EDI,UC_X86_REG_EBP]
callback_log=[]
def hook(uc,address,size,data):
 global last_stop
 if address in stops:last_stop=address;uc.emu_stop();return
 if address in api_names:
  sp=uc.reg_read(UC_X86_REG_ESP);name=api_names[address];pop=4;ret=1
  if name=='GetProcAddress':ret=api_addresses[cstring(get(sp+8)).decode()];pop=8
  elif name=='GetModuleFileNameW':ret=0;pop=12
  elif name=='GetAsyncKeyState':ret=0x8000 if modifiers else 0;pop=4
  elif name=='GetMessageTime':ret=msgtime;pop=0
  elif name!='LoadLibraryA':raise AssertionError('Unexpected API '+name)
  uc.reg_write(UC_X86_REG_EAX,ret);uc.reg_write(UC_X86_REG_ESP,sp+4+pop);uc.reg_write(UC_X86_REG_EIP,get(sp));return
 # The font's ASCII glyph metric depends on game-loaded SG3 tables; this stub
 # is only used for ASCII characters. Chinese widths execute the actual font.
 if address in (0x512ff0,0x512d80,0x508800,0x59fcf0):
  sp=uc.reg_read(UC_X86_REG_ESP);n={0x512ff0:6,0x512d80:8,0x508800:6,0x59fcf0:0}[address]
  callback_log.append((address,[get(sp+4+4*i) for i in range(n)]));uc.reg_write(UC_X86_REG_EAX,0);uc.reg_write(UC_X86_REG_ESP,sp+4);uc.reg_write(UC_X86_REG_EIP,get(sp));return
 if address==0x507da0 and all(b<128 for b in cstring(get(uc.reg_read(UC_X86_REG_ESP)+4))):
  sp=uc.reg_read(UC_X86_REG_ESP);uc.reg_write(UC_X86_REG_EAX,len(cstring(get(sp+4)))*7);uc.reg_write(UC_X86_REG_ESP,sp+4);uc.reg_write(UC_X86_REG_EIP,get(sp));return
 if address==0x507f20:
  sp=uc.reg_read(UC_X86_REG_ESP);uc.reg_write(UC_X86_REG_EAX,7);uc.reg_write(UC_X86_REG_ESP,sp+4);uc.reg_write(UC_X86_REG_EIP,get(sp))
u.hook_add(UC_HOOK_CODE,hook)
STACK=0x20f0000;RET=0x300f000;MAP=0x2020000;BUF=0x2021000

def call(name,*args):
 global stops,last_stop
 stops={RET};last_stop=0;u.reg_write(UC_X86_REG_ESP,STACK);put(STACK,RET)
 for i,v in enumerate(args):put(STACK+4+4*i,v)
 u.emu_start(sy[name] if isinstance(name,str) else name,0,count=1000000)
 ck(last_stop==RET,'return '+str(name))
 return u.reg_read(UC_X86_REG_EAX)
call('QKReset',MAP);ck(bytes(u.mem_read(MAP,256))==bytes(range(256)),'default identity map')
ck(call('QKValidate',MAP)==1,'default validates')
# Key/action dispatcher classes come from the fixed original WndProc tables.
for key in [0x41,0x47,0x48,0x4a,0x52,0x21,0x22,0x25,0x26,0x27,0x28]:ck(call('QKRoute',MAP,key,0)==key,'keydown class '+str(key))
for key in [0x50,0x4d,0x20,0x30,0x31,0x39]:ck(call('QKRoute',MAP,key,0)==256+key,'char class '+str(key))
ck(call('QKRoute',MAP,0xbd,0)==256+45,'minus character')
for physical in [0x21,0x26,0x41,0x31,0x20,0xbd,0x2d,0x2e]:
 call('QKReset',MAP);ck(call('QKBind',MAP,0x50,physical)==1,'bind pause '+str(physical));ck(call('QKRoute',MAP,physical,0)==336,'cross-category pause '+str(physical));ck(call('QKRoute',MAP,physical,1)==336,'original autorepeat preserved '+str(physical))
call('QKReset',MAP);call('QKBind',MAP,0x50,0x57);ck(call('QKScroll',MAP,1)==1,'Pause W then WASD remains valid');pausekey=call('QKInverse',MAP,0x50);ck(pausekey==0x26,'displaced pause moves to arrow without deletion');ck(call('QKScroll',MAP,0)==1,'WASD off remains valid');ck(call('QKInverse',MAP,0x50)==0x57,'pause returns to W')
ck(call('QKEncode',MAP,BUF,260)==260,'encode bounded config');cfg=bytes(u.mem_read(BUF,260));call('QKReset',MAP);ck(call('QKDecode',MAP,BUF,260)==1,'valid config round trip');ck(call('QKInverse',MAP,0x50)==0x57,'roundtrip preserved pause')
for n in [0,3,4,259,261,1024,0xffffffff]:ck(call('QKDecode',MAP,BUF,n)==0,'reject config length '+str(n))
for kind in ['duplicate','invalid','magic']:
 b=bytearray(cfg)
 if kind=='duplicate':b[4+0x41]=b[4+0x42]
 if kind=='invalid':b[4+0x70]=0
 if kind=='magic':b[0]=0
 u.mem_write(BUF,bytes(b));before=bytes(u.mem_read(MAP,256));ck(call('QKDecode',MAP,BUF,260)==0,'reject config '+kind);ck(bytes(u.mem_read(MAP,256))==before,'invalid config keeps current '+kind)
# Exact assembly wrappers plus actual runtime C, at registered fixed VAs.
put(sy['QolKeyboardEnabled'],1);put(0xf13c88,0);u.mem_write(0xf2a6dd,b'\x01');call('QolInitialize')
def dispatch(symbol,key,lparam=0x00210001):
 global stops,last_stop
 stops={0x5c4e32,0x5c5614,0x5c591f};last_stop=0
 for reg,val in zip(regs,[0xabcdef01,key,0x33333333,0x44444444,0x100,1,0]):u.reg_write(reg,val)
 u.reg_write(UC_X86_REG_ESP,STACK);put(STACK+0x6c,key);put(STACK+0x70,lparam)
 u.emu_start(sy[symbol],0,count=1000000)
 ck(last_stop in stops,'hook reached original continuation '+symbol)
 ck(u.reg_read(UC_X86_REG_ESP)==STACK,'hook unchanged stack '+symbol)
 ck(u.reg_read(UC_X86_REG_ESI)==0x100 and u.reg_read(UC_X86_REG_EDI)==1 and u.reg_read(UC_X86_REG_EBP)==0,'hook preserved callee-saved frame '+symbol)
 return last_stop,u.reg_read(UC_X86_REG_EBX)
call('QKBind',sy['QolKeyMap'],0x50,0x21)
ck(dispatch('QolKeyDownHook',0x21)==(0x5c5614,0x50),'PgUp pause directly enters WM_CHAR once');ck(get(STACK+0x6c)==0x50,'canonical character frame wParam updated');ck(u.reg_read(UC_X86_REG_EAX)&255==1,'canonical character restores UI state AL')
call('QKBind',sy['QolKeyMap'],0x50,0x57)
ck(dispatch('QolKeyDownHook',0x57,0x00110001)==(0x5c5614,0x50),'W remaps to pause')
ck(dispatch('QolCharHook',0x77,0x00110001)==(0x5c591f,0x77),'paired character swallowed')
msgtime+=1;dispatch('QolKeyDownHook',0x57,0x00110001)
u.mem_write(0xf2a6dd,b'\x0e');ck(dispatch('QolCharHook',0x77,0x00110001)[0]==0x5c591f,'paired char swallowed even after panel transition')
u.mem_write(0xf2a6dd,b'\x01')
msgtime+=1;t1=msgtime;dispatch('QolKeyDownHook',0x57,0x00110001)
msgtime+=1;t2=msgtime;dispatch('QolKeyDownHook',0x52,0x00130001)
msgtime=t1;ck(dispatch('QolCharHook',0x77,0x00110001)[0]==0x5c591f,'interleaved first key char consumed exactly once')
msgtime=t2;ck(dispatch('QolCharHook',0x72,0x00130001)[0]==0x5c591f,'interleaved second key char consumed exactly once')
ck(dispatch('QolCharHook',0x72,0x00130001)[0]==0x5c5614,'consumed token cannot swallow a second unrelated char')
# A new text input press invalidates old suppression token.
put(0xf13c88,1);u.mem_write(0xf2a6dd,b'\x01');ck(dispatch('QolKeyDownHook',0x21)[0]==0x5c4e32,'text field bypasses remapping');ck(dispatch('QolCharHook',0x70)[0]==0x5c5614,'text field keeps typed character');put(0xf13c88,0)
modifiers=True;ck(dispatch('QolKeyDownHook',0x21)[0]==0x5c4e32,'modifier chord bypasses mapping');modifiers=False
call('QKReset',sy['QolKeyMap'])
for k in [0x41,0x47,0x48,0x4a,0x52]:ck(dispatch('QolKeyDownHook',k)==(0x5c4e32,k),'original letter keydown preserved '+str(k))
call('QKBind',sy['QolKeyMap'],0x52,0x58);ck(dispatch('QolKeyDownHook',0x58)==(0x5c4e32,0x52),'custom rotation remains VK action')
call('QKBind',sy['QolKeyMap'],0x31,0x26);ck(dispatch('QolKeyDownHook',0x26)==(0x5c5614,0x31),'arrow opens numeric panel via char')
# Registered original font code measures EVERY visible Chinese label, not UTF8.
put(0x12afbec,0x2030000);put(0x12bc820,17)
for i in range(17):put(0x2030000+i*8+4,100+i)
texts=['地图滚动','建筑旋转','地图逆时针旋转','地图顺时针旋转','暂停','覆盖层','概览','人口','农业','工业','分配','健康与安全','行政','文化','神话','军事','美化','自定义键位绑定','城市全景图导出','点击按键后重新绑定；退格键清除，Esc取消。','保存失败：本次修改仅在当前游戏进程内生效。']
widths=[]
for text in texts:
 u.mem_write(BUF,text.encode('gbk')+b'\0');w=call(0x507da0,BUF,101);widths.append(dict(text=text,width=w));ck(w>0 and w<=(136 if text in texts[:17] else 560),'Chinese font width fits '+text)
# Exercise the actual page constructor/draw at original 640x480 origins.
put(sy['QolChineseEnabled'],1);put(0xf2a6ac,0);put(0xf2a6a8,0)
stops={0x401db5};last_stop=0;u.reg_write(UC_X86_REG_ESP,STACK);put(STACK,RET)
u.emu_start(sy['QolKeysOpen'],0,count=1000000);ck(last_stop==0x401db5,'custom page uses original open continuation')
callback_log.clear();ck(call('QolDrawPage')==1,'custom page drawn through original primitives')
frames=[args for addr,args in callback_log if addr==0x512ff0]
ck(len(frames)==1 and frames[0][:4]==[32,80,36,24],'frame fits 640x480 with x32..608 y80..464')
buttons=[args for addr,args in callback_log if addr==0x512d80]
ck(len(buttons)==19,'all seventeen settings and two footer buttons drawn')
for i,args in enumerate(buttons):
 ck(0<=args[1] and args[1]+args[3]*16<=640 and 0<=args[2]<=460,'button inside original viewport '+str(i))
 w=sy['QolWidgets']+i*28;x1,y1,x2,y2=struct.unpack('<hhhh',u.mem_read(w,8))
 ck(args[1]+12==x1 and args[1]+args[3]*16-12==x2 and args[2]==y1 and args[2]+20==y2,'draw and click bounds agree '+str(i))
for addr,args in callback_log:
 if addr!=0x508800:continue
 raw=cstring(args[0]);w=call(0x507da0,args[0],args[3])
 ck(args[1]+w<=640 and args[2]<480,'label inside original viewport '+raw.decode('gbk'))
report=dict(passed=True,checks=checks,assertions=len(checks),code_sha256=r['code_sha256'],data_sha256=r['data_sha256'],inputs=r['inputs'],font_measurements=widths,method='Unicorn executes actual linked x86 at fixed VAs; API mocks only for routing, Chinese measurement runs registered font code; Win32 IO tested separately; no game launched')
(cli.report or O/'keyboard-abi-check.json').write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n');print(json.dumps({'passed':True,'assertions':len(checks),'code_sha256':r['code_sha256'],'max_chinese_label_width':max(x['width'] for x in widths[:17])}))
