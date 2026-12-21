"""Execute actual i386 map routines and original hit logic in isolated memory."""
import hashlib,json,runpy,struct,sys
from pathlib import Path
R=Path(__file__).resolve().parents[2];T=R/'ZeusTools/.scratch/world-map-optimization';N=T/'native';B=R/'dist/ZeusTools/0.2-beta/world-map-optimization'
sys.path.insert(0,str(R/'ZeusTools/.scratch/qol-features/native/python'))
from unicorn import Uc,UC_ARCH_X86,UC_MODE_32,UC_HOOK_CODE
from unicorn.x86_const import *
L=json.loads((N/'qol-runtime-layout.json').read_bytes());S=L['symbols'];checks=[]
raw=(R/'Zeus and Poseidon GOG/Zeus.exe').read_bytes();assert hashlib.sha256(raw).hexdigest()==L['original_sha256']
reference=runpy.run_path(str(R/'third-party/zeus-qol-d67cb53/build/mapfit.py'),run_name='reference')
def check(ok,name):
 checks.append(dict(name=name,passed=bool(ok)))
 if not ok:raise AssertionError(name)
class Host:
 def __init__(self):
  self.u=u=Uc(UC_ARCH_X86,UC_MODE_32);u.mem_map(0x400000,0x5000000);u.mem_map(0x6000000,0x100000);u.mem_map(0x7000000,0x800000)
  e=struct.unpack_from('<I',raw,60)[0];n=struct.unpack_from('<H',raw,e+6)[0];at=e+24+struct.unpack_from('<H',raw,e+20)[0]
  for i in range(n):
   vs,va,size,p=struct.unpack_from('<IIII',raw,at+i*40+8);u.mem_write(0x400000+va,raw[p:p+size])
  for name,addr in [('code',0x4000000),('data',0x4100000)]:u.mem_write(addr,(N/(name+'.bin')).read_bytes())
  for hook in L['hooks']:u.mem_write(hook['address'],bytes.fromhex(hook['patched']))
  self.heap=0x7200000;self.fail_alloc=False;self.reload='fallback';self.reloads=0;self.on_code=None
  self.put(0x5d804c,0x7000100);self.put(0x5d8050,0x7000120);self.put(S['QolResolutionEnabled'],1);self.put(S['RRCurrentMode'],9);self.put(0xf2a770,3)
  self.slot=0x12afbe8+15*0xcc44+0xcc2c;self.put(0x136f3e8,0x7100100);self.put(0x7100104,1);self.put(self.slot,0x7101000)
  self.fitptr=0x7100200;self.put(0x90311c,1);u.mem_write(0x8febe8,b'\0'*(200*0x48));u.mem_write(0x9034f8,b'\0'*(232*0x144))
  for i in range(200):self.point(0x8febec+i*0x48,20+i*3,50+i*2)
  self.put(0x9034fc,0x7110000);self.put(0x9034f8+0x134,3)
  for i in range(3):self.point(0x7110000+i*6,100+i*12,200+i*14);u.mem_write(0x7110004+i*6,struct.pack('<h',77))
  u.hook_add(UC_HOOK_CODE,self.hook)
 def put(self,a,n):self.u.mem_write(a,struct.pack('<I',n&0xffffffff))
 def get(self,a):return struct.unpack('<I',self.u.mem_read(a,4))[0]
 def point(self,a,x,y):self.u.mem_write(a,struct.pack('<hh',x,y))
 def xy(self,a):return struct.unpack('<hh',self.u.mem_read(a,4))
 def ret(self,value=0,cleanup=0):
  u=self.u;sp=u.reg_read(UC_X86_REG_ESP);u.reg_write(UC_X86_REG_EAX,value);u.reg_write(UC_X86_REG_ESP,sp+4+cleanup);u.reg_write(UC_X86_REG_EIP,self.get(sp))
 def hook(self,u,a,size,data):
  if a==0x7000100:
   n=self.get(u.reg_read(UC_X86_REG_ESP)+8);p=0 if self.fail_alloc else self.heap
   if p:self.heap+=(n+4095)&~4095
   self.ret(p,16)
  elif a==0x7000120:self.ret(1,12)
  elif a==0x509a00:self.ret()
  elif a==0x460580:
   self.reloads+=1
   if self.reload=='fail':self.ret();return
   idx=self.get(0x90311c)-1;w,h=self.get(0x5fb7ac),self.get(0x5fb7b0)
   # Simulate the original image loader publishing a successfully converted
   # buffer through the actual production publication routine.
   fit=self.fitptr if self.reload=='scaled' else 0
   code=b''.join(b'\x68'+struct.pack('<I',v) for v in [fit,h,w,self.slot,idx])
   here=0x7000200;code+=b'\xe8'+struct.pack('<i',S['WMPublishMap']-(here+len(code)+5))+b'\x83\xc4\x14\xc3'
   u.mem_write(here,code);u.reg_write(UC_X86_REG_EIP,here)
  elif self.on_code:self.on_code(a)
 def call(self,name,args=()):
  u=self.u;sp=0x60ef000;self.put(sp,0x700f000)
  for i,v in enumerate(args):self.put(sp+4+i*4,v)
  u.reg_write(UC_X86_REG_ESP,sp);u.emu_start(S[name] if isinstance(name,str) else name,0x700f000,count=20000000)
  assert u.reg_read(UC_X86_REG_EIP)==0x700f000,(name,hex(u.reg_read(UC_X86_REG_EIP)))
  assert u.reg_read(UC_X86_REG_ESP)==sp+4,(name,'stack')
  return u.reg_read(UC_X86_REG_EAX)
 def fit(self,k,w,h):
  assert self.call('WMComputeFit',[k,w,h,self.fitptr])==1
  return struct.unpack('<iiiiii',self.u.mem_read(self.fitptr,24))
 def scene(self,k=0,w=3658,h=2160):
  f=self.fit(k,w,h);idx=0 if k==0 else k+9;self.put(0x90311c,idx+1);self.put(0x5fb7ac,f[3]);self.put(0x5fb7b0,f[4]);self.put(self.slot,0x7101000)
  self.call('WMInstallBackup',[idx,0x7103000,16]);self.u.mem_write(0x7103000,b'fallback-pixels!');self.u.mem_write(0x7101000,b'optimized-image!');self.call('WMPublishMap',[idx,self.slot,f[3],f[4],self.fitptr]);return f
 def original(self):return bytes(self.u.mem_read(0x8febe8,200*0x48)),bytes(self.u.mem_read(0x7110000,18))

class LoaderHost(Host):
 def __init__(self,hd=True,reserve=True):
  super().__init__();self.hd=hd;self.fail_alloc=not reserve;self.allocations=0
  self.put(0xf2a6b4,1280);self.put(0xf2a6b0,720);self.put(0x58e2ca,1078);self.u.mem_write(0x7100800,b'Data\\Zeus_MapOfGreece01.jpg\0')
 def hook(self,u,a,size,data):
  if a==S['RRRenderScene']:self.ret(0x7110100)
  elif a==S['WMRenderMap']:self.ret(0x7110200 if self.hd else 0)
  elif a==0x5cc7c0:
   self.allocations+=1;n=self.get(u.reg_read(UC_X86_REG_ESP)+4);p=self.heap;self.heap+=(n+4095)&~4095;self.ret(p)
  elif a==0x5cc872:self.ret()
  elif a==0x504be0:
   sp=u.reg_read(UC_X86_REG_ESP);source=self.get(sp+4);target=self.get(sp+8);w=self.get(sp+12);h=self.get(sp+16);u.mem_write(target,(b'H' if source==0x7110200 else b'F')*(w*h*2));self.ret()
  else:super().hook(u,a,size,data)

error=None
try:
 h=Host()
 for kind in range(5):
  for w,height in [(1078,720),(1078,800),(1378,900),(1498,1050),(1738,1080),(1738,1200),(2338,1440),(2338,1600),(3658,2160)]:
   got=h.fit(kind,w,height);expected=reference['fit_kind'](kind,w,height)
   check(got[:3]==expected[:3] and got[3:5]==(w+1,height-30),f'actual fit agrees with registered source {kind}/{w}/{height}')
 for kind in [0,2,4]:
  h=Host();f=h.scene(kind);before=h.original();old=h.xy(0x8febec)
  check(h.call('WMEnter',[1234,0])==1,'enter '+str(kind));expected=(f[1]+(((old[0]+f[5])*f[0])>>16)-f[5],f[2]+((old[1]*f[0])>>16))
  check(h.xy(0x8febec)==expected,'city moves with image '+str(kind));scaled=h.original()
  check(h.call('WMEnter',[4567,0])==1 and h.original()==scaled,'nested hit does not double transform')
  check(h.call('WMLeave')==4567 and h.original()==scaled,'inner return keeps transform')
  check(h.call('WMLeave')==1234 and h.original()==before,'outer return restores exact cities routes and third word')
 # Execute the original full city hit-test body against the transformed cities.
 for kind in [0,2]:
  h=Host();f=h.scene(kind,1738,1080);h.point(0x8febec,400,300);h.u.mem_write(0x8febe9,b'\x01');h.u.mem_write(0x8febf0,struct.pack('<hh',16,16));h.put(0x8febf4,1)
  h.put(0x12afbe8,0x7105000);h.put(0x12bc81c,2);h.u.mem_write(0x7105000+72+20,struct.pack('<hh',16,16))
  h.put(0x5fb7b4,0);h.put(0x5fb7b8,30);h.put(0x8f9838,0);h.put(0x8f9834,0);h.put(0x10dffc4,0)
  x=f[1]+(((400+f[5])*f[0])>>16)-f[5]+(63 if kind==2 else 0);y=f[2]+((300*f[0])>>16)+30
  h.put(0xf2a738,x);h.put(0xf2a734,y);before=h.original();h.call(0x407360,[0x7100300,0x7100304])
  check(h.get(0x7100300)==1 and h.get(0x7100304)==0xffffffff and h.original()==before,'full original hit logic selects aligned city and restores coordinates '+str(kind))
  h.put(0xf2a738,x+40);h.call(0x407360,[0x7100300,0x7100304]);check(h.get(0x7100300)==0,'hit rectangle retains native size '+str(kind))
 # Full production RRMap orchestration (only GDI+/engine conversion are stand-ins).
 for hd,reserve in [(True,True),(False,True),(True,False)]:
  h=LoaderHost(hd,reserve);n=h.call('RRMap',[0x7100800,h.slot,0x7100900,0x7100904]);check(n==1079*690*2,'production RRMap publishes exact dimensions '+str((hd,reserve)))
  h.put(0x5fb7ac,h.get(0x7100900));h.put(0x5fb7b0,h.get(0x7100904));before=h.original();h.fail_alloc=False;h.call('WMEnter',[1,0]);pixel=h.get(h.slot)
  check((h.original()!=before)==(hd and reserve) and bytes(h.u.mem_read(pixel,1))==(b'H' if hd and reserve else b'F'),'production loader pairs actual image with coordinates '+str((hd,reserve)))
  count=h.allocations;h.call('WMEnter',[2,1]);check(h.original()==before and bytes(h.u.mem_read(pixel,n))==b'F'*n and h.allocations==count,'production save demotes full published image without allocating '+str((hd,reserve)));h.call('WMLeave');h.call('WMLeave')
 # Save entry precedes the original stack allocation, route teardown and compression.
 h=Host();h.scene();before=h.original();h.call('WMEnter',[1234,0]);observed=[]
 def saved(a):
  if a==0x50e2c5:
   observed.append(h.original()==before and h.u.reg_read(UC_X86_REG_EAX)==0x7a160)
   h.ret(42)
 h.on_code=saved
 check(h.call(0x50e2c0)==42 and observed==[True],'patched save entry sees original coordinates before any original serialization')
 check(h.original()==before and bytes(h.u.mem_read(0x7101000,16))==b'fallback-pixels!','nested save returns with paired original image and logical coordinates');h.call('WMLeave');check(h.original()==before,'save wrapper and caller preserve exact originals')
 # Actual first draw frame, after the original image load but before game drawing.
 h=Host();f=h.scene();h.call('WMForgetMap',[0]);h.reload='scaled';before=h.original();seen=[]
 def draw(a):
  if a==0x599dad:
   seen.append(h.reloads==1 and h.original()!=before);h.u.reg_write(UC_X86_REG_ESP,h.u.reg_read(UC_X86_REG_ESP)+0x54);h.ret(17)
 h.on_code=draw;check(h.call(0x599da0)==17 and seen==[True] and h.original()==before,'production draw loads first, transforms first frame and returns through restoration')
 # Capacity and allocation failures rebuild both the bitmap and coordinate state.
 for failure in ['capacity','allocation','coordinate']:
  h=Host();h.scene();before=h.original()
  if failure=='capacity':h.put(0x9034f8+0x134,0x80001)
  if failure=='allocation':h.fail_alloc=True
  if failure=='coordinate':h.point(0x8febec,32767,32767);before=h.original()
  check(h.call('WMEnter',[123,0])==1 and h.original()==before and h.reloads==0 and bytes(h.u.mem_read(0x7101000,16))==b'fallback-pixels!','allocation-free paired image/coordinate fallback '+failure)
  h.call('WMLeave')
 h=Host();h.scene();h.reload='fail';h.put(h.slot,0x7102000);before=h.original()
 check(h.call('WMEnter',[1,0])==2 and h.original()==before,'failed fallback reload rejects interaction instead of mismatching image')
 h=Host();h.scene();before=h.original();h.call('WMEnter',[1,0]);h.point(0x8febec,123,456);h.put(0x9034fc,0x7112000);h.point(0x7112000,11,22);h.call('WMLeave')
 check(h.xy(0x8febec)==(123,456) and h.xy(0x7112000)==(11,22),'legitimate mutation and replacement route allocation remain untouched')
 for mode,game in [(0,3),(10,2)]:
  h=Host();h.scene();before=h.original();h.put(S['RRCurrentMode'],mode);h.put(0xf2a770,game);h.call('WMEnter',[1,0]);check(h.original()==before,'native mode keeps original coordinates '+str(mode));h.call('WMLeave')
 h=Host();h.scene();h.call('WMEnter',[1,0]);h.call('WMReset');check(h.xy(0x8febec)==(20,50),'mode invalidation restores active coordinates');h.call('WMLeave')
 # Save rejects nested rendering, and safely handles changed/oversized routes.
 h=Host();h.scene();before=h.original();h.call('WMEnter',[1,0]);h.call('WMEnter',[2,1]);h.put(0x9034f8+0x134,0x80001);h.fail_alloc=True;h.reload='fail'
 check(h.call('WMEnter',[3,0])==2,'serialization rejects nested draw/hit')
 check(h.call('WMLeave')==2 and h.original()==before and bytes(h.u.mem_read(0x7101000,16))==b'fallback-pixels!','save return remains paired even when subsequent allocation and reload are unavailable');h.call('WMLeave')
 # Real hit entry failure must initialize its output parameters, not just EAX.
 h=Host();h.scene();h.put(h.slot,0x7102000);h.reload='fail';h.put(0x7100300,99);h.put(0x7100304,88)
 check(h.call(0x407360,[0x7100300,0x7100304])==0 and h.get(0x7100300)==0 and h.get(0x7100304)==0xffffffff,'production failed hit writes no-city/no-route outputs')
 for screen,previous in [(0x15,0),(3,0x15)]:
  h=Host();h.scene();before=h.original();h.u.mem_write(0xf2a6dd,bytes([screen]));h.put(0x781894,previous);h.call('WMEnter',[1,0]);check(h.original()==before and bytes(h.u.mem_read(0x7101000,16))==b'fallback-pixels!','world editor and editor menu keep original layout '+str(screen));h.call('WMLeave')
 h=Host();h.scene();before=h.original()
 for i in range(128):assert h.call('WMEnter',[i+1,0])==1
 check(h.call('WMEnter',[999,0])==2 and h.original()==before and bytes(h.u.mem_read(0x7101000,16))==b'fallback-pixels!','bounded nesting exhaustion demotes the image and restores coordinates')
 check(all(h.call('WMLeave')==i+1 for i in reversed(range(128))),'all recorded return addresses survive depth exhaustion')
 # Re-enter the same cached map after editor use; force exactly one new image load.
 h=Host();h.scene();h.u.mem_write(0xf2a6dd,b'\x15');h.call('WMEnter',[1,0]);h.call('WMLeave');h.u.mem_write(0xf2a6dd,b'\x14');h.reload='scaled';before=h.original()
 check(h.call('WMEnter',[1,0])==1 and h.original()!=before and h.reloads==1,'normal world view reoptimizes the same cache after editor exit');h.call('WMLeave')
 h=Host();h.scene();h.u.mem_write(0xf2a6dd,b'\x34');before=h.original();h.call('WMEnter',[1,0]);check(h.original()!=before,'city-selection screen 0x34 remains optimized');h.call('WMLeave')
 check(all(row['address']!=0x408a60 for row in L['hooks']),'city rotation entry remains untouched')
except Exception as e:
 import traceback;error=traceback.format_exc()
B.mkdir(parents=True,exist_ok=True)
report=dict(passed=error is None,checks=checks,error=error,code_sha256=L['code_sha256'],source_inputs=L['inputs'],scope='Actual compiled i386 map logic, patched draw/save entries, simulated engine allocation/cache I/O; no game execution.')
(B/'world-map-native.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(dict(passed=report['passed'],checks=len(checks),error=error)))
sys.exit(bool(error))
