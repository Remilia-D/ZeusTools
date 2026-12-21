"""Check actual capacity candidate code, relocated references and ring allocator in x86 memory."""
from pathlib import Path
import sys,struct,json,gzip,base64,hashlib,collections
R=Path(__file__).resolve().parents[2];B=R/'dist/ZeusTools/0.2-beta/data-limits-v1'
sys.path[:0]=[str(R/'ZeusTools/.scratch/qol-features/native/python'),str(R/'ZeusTools/.scratch/adventure-pause-copy/pause/python')]
from capstone import Cs,CS_ARCH_X86,CS_MODE_32
from unicorn import Uc,UC_ARCH_X86,UC_MODE_32
from unicorn.x86_const import *
c=json.loads(gzip.decompress((B/'data-limits-recipe.json.gz').read_bytes()));checks=[]
def check(ok,label):
 checks.append(dict(passed=bool(ok),name=label))
 if not ok:raise AssertionError(label)
def sections(f):
 pe=struct.unpack_from('<I',f,60)[0];at=pe+24+struct.unpack_from('<H',f,pe+20)[0];out={}
 for i in range(struct.unpack_from('<H',f,pe+6)[0]):
  h=at+40*i;name=f[h:h+8].rstrip(b'\0').decode();vs,va,size,raw=struct.unpack_from('<IIII',f,h+8);out[name]=(vs,va+0x400000,size,raw)
 return out
error=None
try:
 for name in ['expanded-gog.exe','expanded-managed.exe','expanded-chinese-qol.exe']:
  f=(B/'offline-candidates'/name).read_bytes();sec=sections(f);_,codeVa,_,raw=sec['.zdlc01'];z=codeVa+0x7f000;references=0
  for e in c['extra']:
   if e['section'] not in sec:continue
   _,_,size,ptr=sec[e['section']];context=bytearray.fromhex(e['context']);relative=e['offset']-e['start'];struct.pack_into('<I',context,relative,z+e['target']);at=ptr+e['start']
   if f[at:at+len(context)]==context:references+=1
  # Independently scan appended executable code for any unreplaced old-pool reference.
  md=Cs(CS_ARCH_X86,CS_MODE_32);md.detail=True;md.skipdata=True;residual=[]
  for sn in ['.ztw01','.zanm01']:
   if sn not in sec:continue
   _,va,size,ptr=sec[sn]
   if sn=='.zanm01':size=965
   for n in md.disasm(f[ptr:ptr+size],va):
    if not n.id:continue
    for o,k in [(n.imm_offset,n.imm_size),(n.disp_offset,n.disp_size)]:
     if k!=4:continue
     v=struct.unpack_from('<I',n.bytes,o)[0]
     if any(a['Base']<=v<a['Base']+a['Rows']*a['Size']*a['Old'] for a in c['arrays']):residual.append(hex(n.address))
  check(not residual,name+' no old table addresses in added code '+str(residual[:5]))
  if name!='expanded-gog.exe':check(references>0,name+' actual added-code relocations '+str(references))
  native=c['guard'];code=bytearray(base64.b64decode(native['template']));header=codeVa+0x80000+((c['virtual_size']-4096+4095)&~4095)
  for fix in native['fixups']:
   value=(header if fix['mode']=='header' else codeVa+0x400)+fix['target']
   if fix['relative']:value-=codeVa+0x400+fix['offset']+4
   struct.pack_into('<I',code,fix['offset'],value&0xffffffff)
  check(f[raw+0x400:raw+0x400+len(code)]==code,name+' actual save guard and signed relocations')
  if name!='expanded-gog.exe':continue
  u=Uc(UC_ARCH_X86,UC_MODE_32);u.mem_map(0x400000,0x3000000);u.mem_map(0x4000000,0x100000)
  for _,va,size,ptr in sec.values():
   if size:u.mem_write(va,f[ptr:ptr+size])
  def put(a,v):u.mem_write(a,struct.pack('<I',v&0xffffffff))
  def get(a):return struct.unpack('<I',u.mem_read(a,4))[0]
  q=z+c['arrays'][0]['offset'];cap=3999
  for head,values in [(0,[3999]),(0,[3999,1500,2,2501]),(3998,[1999,5,3999,0]),(17,list(range(3999,0,-1)))]:
   for i,v in enumerate(values):put(q+4*((head+i)%cap),v)
   put(0xdbb840,head);put(0xdbb848,len(values));put(q+cap*4,0xabcdef01);u.reg_write(UC_X86_REG_ESP,0x40f0000);u.reg_write(UC_X86_REG_ESI,0x12345678)
   u.emu_start(0x4d9fd0,0x4da000,count=200000);check(u.reg_read(UC_X86_REG_EIP)==0x4da000,'allocator reached original continuation')
   check(u.reg_read(UC_X86_REG_EBP)==min(v for v in values if v>0) and get(0xdbb840)==(head+1)%cap,'lowest id and ring head '+str((head,len(values))))
   after=[get(q+4*((head+i)%cap)) for i in range(len(values))]
   check(collections.Counter(after)==collections.Counter(values) and get(q+cap*4)==0xabcdef01 and u.reg_read(UC_X86_REG_ESI)==0x12345678,'queue membership bounds and preserved register')
  put(0xdbb848,0);u.reg_write(UC_X86_REG_ESP,0x40f0000);u.emu_start(0x4d9fd0,0x4da248,count=20);check(u.reg_read(UC_X86_REG_EIP)==0x4da248,'empty queue bypasses allocator')
  for entity in [0,3999,4000,0xffffffff]:
   sp=0x40f0000;put(sp,0x40ff000);put(sp+4,entity);u.reg_write(UC_X86_REG_ESP,sp);dest=0x4e32c6 if entity<4000 else 0x40ff000;u.emu_start(0x4e32c0,dest,count=50);check(u.reg_read(UC_X86_REG_EIP)==dest,'reference guard boundary '+str(entity))
except Exception as e:error=repr(e)
report=dict(passed=error is None,checks=checks,error=error,candidate_files=[dict(path=p.relative_to(R).as_posix(),sha256=hashlib.sha256(p.read_bytes()).hexdigest()) for p in sorted((B/'offline-candidates').glob('expanded-*.exe'))],scope='actual candidate x86 allocator and reference sentinel; all added-code pointers plus actual guard fixups; no game execution')
(B/'runtime-check.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report));assert error is None
