"""Execute the real i386 read-only preflight in isolated memory, with bounded file I/O."""
from pathlib import Path
import sys,struct,json,base64,hashlib
R=Path(__file__).resolve().parents[2];T=R/'ZeusTools/.scratch/data-limits-v1';B=R/'dist/ZeusTools/0.2-beta/data-limits-v1'
sys.path.insert(0,str(R/'ZeusTools/.scratch/qol-features/native/python'))
from unicorn import Uc,UC_ARCH_X86,UC_MODE_32,UC_HOOK_CODE
from unicorn.x86_const import *
L=json.loads((T/'native/guard.json').read_bytes());checks=[]
def check(ok,name):
 checks.append(dict(name=name,passed=bool(ok)))
 if not ok:raise AssertionError(name)
def run(blob):
 u=Uc(UC_ARCH_X86,UC_MODE_32);u.mem_map(0x400000,0x200000);u.mem_map(0x4000000,0x200000);code=bytearray(base64.b64decode(L['template']));base=0x4000000;header=0x4100000;pos=0;closed=False
 for f in L['fixups']:
  value=(header if f['mode']=='header' else base)+f['target']
  if f['relative']:value-=base+f['offset']+4
  struct.pack_into('<I',code,f['offset'],value&0xffffffff)
 u.mem_write(base,bytes(code))
 def get(a):return struct.unpack('<I',u.mem_read(a,4))[0]
 def put(a,n):u.mem_write(a,struct.pack('<I',n&0xffffffff))
 def hook(u,a,size,data):
  nonlocal pos,closed
  if a not in [0x5d444f,0x5cfbed,0x5cff90,0x5ce0e1]:return
  sp=u.reg_read(UC_X86_REG_ESP);args=[get(sp+4+i*4) for i in range(3)];value=0
  if a==0x5d444f:value=7
  elif a==0x5ce0e1:closed=True
  elif a==0x5cff90:
   offset=args[1] if args[1]<0x80000000 else args[1]-0x100000000;pos=offset+(len(blob) if args[2]==2 else pos if args[2]==1 else 0);value=pos
  else:
   assert 0<=pos<=len(blob);piece=blob[pos:pos+args[2]];u.mem_write(args[1],piece);pos+=len(piece);value=len(piece)
  u.reg_write(UC_X86_REG_EAX,value&0xffffffff);u.reg_write(UC_X86_REG_ESP,sp+4);u.reg_write(UC_X86_REG_EIP,get(sp))
 u.hook_add(UC_HOOK_CODE,hook);sp=0x41f0000;put(sp,0x41ff000);put(sp+4,0x41e0000);put(sp+8,0);u.reg_write(UC_X86_REG_ESP,sp)
 u.emu_start(base+L['exports']['dl_open'],0x41ff000,count=20000000);assert u.reg_read(UC_X86_REG_EIP)==0x41ff000 and u.reg_read(UC_X86_REG_ESP)==sp+4
 return u.reg_read(UC_X86_REG_EAX),pos,closed
error=None
try:
 for p in [T/'legacy-real.sav']+list((B/'fixtures').glob('*.sav')):
  if p.name not in ['legacy-real.sav','layout1.sav','layout2.sav','layout3.sav','layout4.sav','multi.sav']:continue
  result=run(p.read_bytes());check(result==(7,0,False),'accept + rewind '+p.name)
 good=(B/'fixtures/layout4.sav').read_bytes();bad=bytearray(good);struct.pack_into('<I',bad,8+3*20+8,0);check(run(bytes(bad))[0]==0xffffffff,'reject early terminator before capacity blocks')
 bad=bytearray(good);struct.pack_into('<II',bad,8+3*20+8,0xffffffff,0xffffffff);check(run(bytes(bad))[0]==0xffffffff,'reject overflowing non-capacity dimensions')
 check(run(good[:6050])[0]==0xffffffff,'reject truncated payload')
 check(run(good+struct.pack('<II',321,139))[0]==0xffffffff,'reject truncated subsequent chapter')
 bad=bytearray(good);struct.pack_into('<I',bad,8+31*20+12,201);check(run(bytes(bad))[0]==0xffffffff,'reject unknown company capacity')
 check(run(good*65)[0]==0xffffffff,'reject more than 64 chapter parts')
except Exception as e:error=repr(e)
report=dict(passed=error is None,checks=checks,error=error,guard_sha256=hashlib.sha256(base64.b64decode(L['template'])).hexdigest(),scope='actual compiled i386 preflight; real old3000 file + synthetic structural fixtures; no game execution')
(B/'native-save-check.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report));assert error is None
