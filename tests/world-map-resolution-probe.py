"""Execute the shipped i386 mode-update routine offline against fixed game memory."""
import hashlib,json,struct,sys
from pathlib import Path
R=Path(__file__).resolve().parents[2];sys.path.insert(0,str(R/'ZeusTools/.scratch/qol-features/native/python'))
from unicorn import Uc,UC_ARCH_X86,UC_MODE_32,UC_HOOK_CODE
from unicorn.x86_const import *
N=R/'ZeusTools/.scratch/world-map-optimization/native';layout=json.loads((N/'qol-runtime-layout.json').read_text());assets=json.loads((R/'dist/ZeusTools/0.2-beta/runtime-resolution/assets/shared-assets.json').read_text());symbols=layout['symbols'];checks=[]
def check(ok,name):
 checks.append({'name':name,'passed':bool(ok)})
 if not ok:raise AssertionError(name)
def execute(family,mode,game_mode=3,failed_protect=None,startup=False,saved=None):
 u=Uc(UC_ARCH_X86,UC_MODE_32);u.mem_map(0x400000,0x5000000);u.mem_map(0x6000000,0x20000);u.mem_map(0x7000000,0x10000)
 original=(R/'Zeus and Poseidon GOG/Zeus.exe').read_bytes()
 pe=struct.unpack_from('<I',original,60)[0];count=struct.unpack_from('<H',original,pe+6)[0];table=pe+24+struct.unpack_from('<H',original,pe+20)[0]
 for i in range(count):
  vs,rva,size,raw=struct.unpack_from('<IIII',original,table+i*40+8);u.mem_write(0x400000+rva,original[raw:raw+size])
 for h in layout['hooks']:u.mem_write(h['address'],bytes.fromhex(h['patched']))
 for k,a in [('code',0x4000000),('data',0x4100000)]:u.mem_write(a,(N/(k+'.bin')).read_bytes())
 def put(a,n):u.mem_write(a,struct.pack('<I',n&0xffffffff))
 def get(a):return struct.unpack('<I',u.mem_read(a,4))[0]
 put(symbols['QolResolutionEnabled'],1);put(symbols['QolChineseEnabled'],family=='compact');put(symbols['RRInitialMode'],mode);put(0xf13470,9)
 # Known cache entries plus an unrelated image. All should stay allocated;
 # only the matching names are invalidated, preserving original reload ownership.
 cache=0x12aebe8+0x1008
 for i,s in enumerate([b'Zeus_MapOfGreece01',b'Poseidon_map01',b'BuildingSprites']):u.mem_write(cache+i*0xcc44,s+b'\0')
 startup_handle=None
 names={};nextapi=0x7000100;calls=[];protection={};protect_count=0
 def stub(name,argc,result):
  nonlocal nextapi
  address=nextapi;nextapi+=16;names[address]=(name,argc,result);u.mem_write(address,b'\xc3');return address
 load=stub('LoadLibraryA',1,1);getproc=stub('GetProcAddress',2,0);put(0x5d8128,load);put(0x5d808c,getproc);put(0x5d81d4,stub('GetAsyncKeyState',1,0))
 shift=False
 apis={k:stub(k,n,v) for k,n,v in [('GetModuleFileNameW',3,0),('CreateFileW',7,-1),('VirtualProtect',4,1),('FlushInstructionCache',3,1)]}
 for address,name,argc,result in [(0x5d80f4,'GetFileSize',2,16),(0x5d8088,'ReadFile',5,1),(0x5d80bc,'CloseHandle',1,1),(0x5d804c,'VirtualAlloc',4,0x700d000),(0x5d8050,'VirtualFree',3,1)]:put(address,stub(name,argc,result))
 def text(a):
  out=bytearray()
  while len(out)<120:
   b=bytes(u.mem_read(a+len(out),1))
   if b==b'\0':return out.decode()
   out+=b
  raise ValueError('unterminated')
 def hook(uc,a,size,_):
  nonlocal protect_count,startup_handle
  if startup and a==0x50b980:
   startup_handle=get(uc.reg_read(UC_X86_REG_ESP)+4);uc.emu_stop();return
  if a not in names:return
  name,n,value=names[a];sp=uc.reg_read(UC_X86_REG_ESP);args=[get(sp+4+i*4) for i in range(n)];calls.append(name)
  if name=='GetAsyncKeyState':value=0x8000 if shift else 0
  if name=='GetModuleFileNameW' and saved is not None:
   path='C:\\Games\\Zeus.exe';u.mem_write(args[1],(path+'\0').encode('utf-16le'));value=len(path)
  if name=='CreateFileW' and saved is not None:value=7
  if name=='ReadFile':
   u.mem_write(args[1],struct.pack('<IIII',0x3252535a,mode,saved,0));put(args[3],16)
  if name=='GetProcAddress':value=apis.get(text(args[1]),0)
  if name=='VirtualProtect':
   protect_count+=1;p=args[0]&~4095
   if failed_protect==protect_count:value=0
   else:put(args[3],protection.get(p,0x20));protection[p]=args[2]
  uc.reg_write(UC_X86_REG_EAX,value&0xffffffff);uc.reg_write(UC_X86_REG_ESP,sp+4+n*4);uc.reg_write(UC_X86_REG_EIP,get(sp))
 u.hook_add(UC_HOOK_CODE,hook)
 sp=0x601f000;put(sp,0x700f000);put(sp+4,game_mode);u.reg_write(UC_X86_REG_ESP,sp)
 if startup:
  expected=bytes.fromhex(assets['mode_bytes'][family][mode]);at=0
  for a,n in assets['ranges']:u.mem_write(a,expected[at:at+n]);at+=n
  put(0xf2a770,game_mode);put(sp+4,0x400000)
 before={a:bytes(u.mem_read(a,n)) for a,n in assets['ranges']}
 u.emu_start(symbols['QolInitHook'] if startup else symbols['RRApply'],0x700f000,count=150000)
 if failed_protect:
  check(all(bytes(u.mem_read(a,n))==before[a] for a,n in assets['ranges']),'failed protection changes no parameter bytes')
  check(all(v==0x20 for v in protection.values()),'failed protection restores all opened pages')
  if startup:check(startup_handle==0x400000 and get(symbols['RRCurrentMode'])==mode and get(symbols['RRModeRejected'])==1,'production startup failure keeps installed parameter identity and forwards exact HINSTANCE')
  return
 if startup:
  selected=saved if saved is not None and saved<11 else (10 if game_mode==2 else mode)
  physical=2 if selected==10 else 3
  check(startup_handle==0x400000 and get(0xf2a770)==physical and get(symbols['RRCurrentMode'])==selected,'startup chooses saved native/wide mode and forwards HINSTANCE '+str(saved))
  expected=bytes.fromhex(assets['mode_bytes'][family][0 if selected==10 else selected]);check(b''.join(bytes(u.mem_read(a,n)) for a,n in assets['ranges'])==expected,'startup applies matching parameters '+str(saved));return
 expected=bytes.fromhex(assets['mode_bytes'][family][mode if game_mode==3 else 0]);actual=b''.join(bytes(u.mem_read(a,n)) for a,n in assets['ranges'])
 check(actual==expected,f'{family} mode {mode} / game-mode {game_mode}: exact canonical parameters including 4K bottom')
 check(all(v==0x20 for v in protection.values()),f'{family}/{mode}: all code-page protections restored')
 check(get(0xf13470)==0 and bytes(u.mem_read(cache,1))==b'\0' and bytes(u.mem_read(cache+0xcc44,1))==b'\0' and text(cache+2*0xcc44)=='BuildingSprites',f'{family}/{mode}: only image caches invalidated')
 check(u.reg_read(UC_X86_REG_EAX)==1 and u.reg_read(UC_X86_REG_ESP)==sp+4,'cdecl return and stack intact')
 if family=='source' and mode==5 and game_mode==3:
  def call(name,args=()):
   put(sp,0x700f000)
   for i,a in enumerate(args):put(sp+4+i*4,a)
   u.reg_write(UC_X86_REG_ESP,sp);u.emu_start(symbols[name],0x700f000,count=150000)
  for state in [0x0f,0x0e,0x21,0x05]:
   put(0xf2a770,3);u.mem_write(0xf2a6dd,bytes([state]));put(0xf13470,7);call('RRSelect',[9]);call('RRCycle')
   check(get(symbols['RRCurrentMode'])==5 and get(0xf13470)==7,'blocked UI state preserves actual mode and cache '+hex(state))
  u.mem_write(0xf2a6dd,b'\x01');put(0xf2a770,2);call('RRApply',[2]);call('RRSelect',[9]);call('RRCycle')
  check(get(symbols['RRCurrentMode'])==9,'explicit menu selection queued through cycle entry')
  failed_protect=protect_count+4;put(sp,0x700f000);put(sp+4,3);u.reg_write(UC_X86_REG_ESP,sp)
  # Actual original caller, production hook and original size setter; stop before window APIs.
  u.emu_start(0x50bd20,0x50bd43,count=150000)
  check(get(0xf2a770)==2 and get(0xf2a6b4)==800 and get(0xf2a6b0)==600 and get(symbols['RRCurrentMode'])==10,'production switch failure rebuilds previous native game mode with matching parameters')
  check(get(symbols['RRModeRejected'])==1,'failed production switch is marked rejected')
  last=get(symbols['RRLastMode']);calls.clear();u.reg_write(UC_X86_REG_ECX,3);u.emu_start(0x50c0d3,0x50c0d9,count=150000)
  check(get(symbols['RRLastMode'])==last and not calls,'confirmation never saves an unapplied mode')
  # Revert caller has already overwritten G_MODE; the adapter must use its independent record.
  put(0xf2a770,3);failed_protect=protect_count+4;call('RRRevertHook',[3])
  check(get(0xf2a770)==2 and get(0xf2a6b4)==800 and get(symbols['RRCurrentMode'])==10,'revert failure retains recorded actual game mode rather than overwritten global')
  failed_protect=None;call('RRSelect',[9]);call('RRCycle');put(sp,0x700f000);put(sp+4,3);u.reg_write(UC_X86_REG_ESP,sp);u.emu_start(0x50bd20,0x50bd43,count=150000)
  check(get(0xf2a770)==3 and get(0xf2a6b4)==3840 and get(0xf2a6b0)==2160 and get(symbols['RRCurrentMode'])==9 and not get(symbols['RRModeRejected']),'production caller switches successfully after a rejected attempt')
  # Eleven menu entries, stable old preference IDs, native 800x600 is displayed first.
  call('QolSetPage');widgets=symbols['QolWidgets']
  check([get(widgets+i*28+20) for i in range(11)]==[10]+list(range(10)), 'all eleven menu entries have unique stable callback IDs, 800 first')
  call('RRGood',[3]);check(get(symbols['RRLastMode'])==9,'4K confirmed before 800 selection')
  call('RRSelect',[10]);call('RRCycle');check(u.reg_read(UC_X86_REG_EAX)==2,'800 selection requests original game mode 2')
  put(sp,0x700f000);put(sp+4,2);u.reg_write(UC_X86_REG_ESP,sp);u.emu_start(0x50bd20,0x50bd43,count=150000)
  check(get(0xf2a770)==2 and get(0xf2a6b4)==800 and get(0xf2a6b0)==600 and get(symbols['RRCurrentMode'])==10,'original production caller enters exact native 800x600')
  call('RRRevertHook',[3]);check(get(0xf2a770)==3 and get(0xf2a6b4)==3840 and get(symbols['RRCurrentMode'])==9,'800 timeout returns to confirmed 4K')
  call('RRSelect',[10]);call('RRCycle');call('RRSetModeHook',[2]);put(0xf2a770,2);call('RRGood',[2])
  check(get(symbols['RRLastMode'])==10 and get(symbols['RRSaveFailed'])==1,'native 800 confirmation retains its logical choice even if persistence unavailable')
  call('RRCycle');check(u.reg_read(UC_X86_REG_EAX)==3 and get(symbols['RRCurrentMode'])==0,'F7 from 800 selects 1024')
  put(0xf2a770,3);shift=True;call('RRCycle');check(u.reg_read(UC_X86_REG_EAX)==2 and get(symbols['RRCurrentMode'])==10,'Shift F7 from 1024 selects 800')
  put(0xf2a770,2);call('RRCycle');check(u.reg_read(UC_X86_REG_EAX)==3 and get(symbols['RRCurrentMode'])==9,'Shift F7 from 800 selects 4K');shift=False
  call('RRSetModeHook',[3]);put(0xf2a770,3);call('RRRevertHook',[2]);check(get(0xf2a770)==2 and get(0xf2a6b4)==800 and get(symbols['RRCurrentMode'])==10,'timeout from wide mode returns to confirmed 800')
  put(sp,0x700f000);u.reg_write(UC_X86_REG_ESP,sp);u.reg_write(UC_X86_REG_EAX,1);u.emu_start(0x434029,0x434046,count=150000)
  check(get(u.reg_read(UC_X86_REG_ESP))==3 and get(symbols['RRCurrentMode'])==0,'failed native 800 display requests original 1024 fallback')
  put(sp,0x700f000);put(sp+4,3);u.reg_write(UC_X86_REG_ESP,sp);u.emu_start(0x50bd20,0x50bd43,count=150000)
  check(get(0xf2a770)==3 and get(0xf2a6b4)==1024 and get(0xf2a6b0)==768,'display failure fallback reaches original 1024 size setter')
  call('RRSelect',[10]);put(sp,0x700f000);u.reg_write(UC_X86_REG_ESP,sp);u.emu_start(symbols['RRF7Hook'],0x5c4a30,count=150000)
  check(get(u.reg_read(UC_X86_REG_ESP)+4)==2 and get(symbols['RRCurrentMode'])==10,'actual F7 hook forwards native 800 to original game dispatcher')



error=None
try:
 for family in ['source','compact']:
  for mode in range(10):execute(family,mode)
 execute('source',5,startup=True,saved=10);execute('source',5,2,startup=True,saved=9);execute('source',5,startup=True,saved=11)
 execute('source',9,2);execute('compact',9,1);execute('source',9,failed_protect=4);execute('source',5,failed_protect=4,startup=True)
 check(not any(a<h['address']+len(h['original'])//2 and h['address']<a+n for a,n in assets['ranges'] for h in layout['hooks']),'runtime parameters never overwrite shared hooks')
except Exception as e:error=repr(e)
report={'passed':error is None,'checks':checks,'error':error,'code_sha256':layout['code_sha256'],'source_inputs':layout['inputs'],'scope':'Actual compiled x86 routine and fixed parameter bytes; Win32 calls emulated; no game execution.'};p=R/'dist/ZeusTools/0.2-beta/world-map-optimization/runtime-native.json';p.write_text(json.dumps(report,indent=2)+'\n');print(json.dumps({'passed':report['passed'],'checks':len(checks),'error':error}));sys.exit(0 if report['passed'] else 1)
