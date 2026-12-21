"""Build the bounded read-only save preflight; no original writes or game execution."""
from pathlib import Path
import subprocess,struct,hashlib,json,base64
R=Path(__file__).resolve().parents[2];S=R/'ZeusTools/src/ZeusTools.Native/DataLimitGuard.c';T=R/'ZeusTools/.scratch/data-limits-v1/native';T.mkdir(parents=True,exist_ok=True)
subprocess.run(['clang','-target','i686-pc-windows-msvc','-Oz','-ffreestanding','-fno-builtin','-fno-stack-protector','-fno-unwind-tables','-fno-jump-tables','-c',str(S),'-o',str(T/'guard.obj')],check=True)
b=(T/'guard.obj').read_bytes();machine,nsec,_,syms,nsyms,opt,_=struct.unpack_from('<HHIIIHH',b);assert machine==0x14c and opt==0
strings=b[syms+nsyms*18:];secs={};blob=bytearray()
for i in range(nsec):
 name,_,_,size,raw,rel,_,nr,_,flags=struct.unpack_from('<8sIIIIIIHHI',b,20+i*40);name=name.rstrip(b'\0').decode()
 if name in ['.text','.rdata']:
  blob+=b'\0'*(-len(blob)%16);secs[i+1]=dict(start=len(blob),size=size,raw=raw,rel=rel,nr=nr);blob+=b[raw:raw+size]
 elif name in ['.data','.bss']:assert size==0
symbols={};i=0
while i<nsyms:
 name,value,sec,typ,cls,aux=struct.unpack_from('<8sIhHBB',b,syms+i*18)
 if name[:4]==b'\0'*4:k=struct.unpack_from('<I',name,4)[0];name=strings[k:strings.index(b'\0',k)]
 else:name=name.rstrip(b'\0')
 symbols[i]=(name.decode(),value,sec,cls);i+=1+aux
fix=[]
for sec in secs.values():
 for i in range(sec['nr']):
  off,sym,kind=struct.unpack_from('<IIH',b,sec['rel']+10*i);at=sec['start']+off;name,value,n,_=symbols[sym];add=struct.unpack_from('<i',blob,at)[0]
  if n>0:mode='code';target=secs[n]['start']+value+add
  else:assert name=='_dl_header';mode='header';target=add
  assert kind in [6,20];fix.append(dict(offset=at,mode=mode,target=target,relative=kind==20))
exports={name[1:]:secs[sec]['start']+val for name,val,sec,cls in symbols.values() if sec in secs and cls==2 and name.startswith('_')}
assert len(blob)<0x2000
out=dict(source_sha256=hashlib.sha256(S.read_bytes()).hexdigest(),template=base64.b64encode(blob).decode(),fixups=fix,exports=exports,size=len(blob))
(T/'guard.json').write_text(json.dumps(out,indent=2)+'\n');(T/'guard.bin').write_bytes(blob);print(json.dumps(dict(size=len(blob),exports=exports,fixups=len(fix))))
