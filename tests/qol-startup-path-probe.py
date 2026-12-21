#!/usr/bin/env python3
"""Run actual original/QOL startup call through the original window initializer.
Offline only: intercept unrelated file/text calls and the first Win32 APIs;
verify the module handle supplied by the real original x86 caller survives.
"""
import argparse,json,struct,sys,hashlib
from pathlib import Path
P=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(P/'.scratch/qol-features/native/python'))
from unicorn import Uc,UC_ARCH_X86,UC_MODE_32,UC_HOOK_CODE
from unicorn.x86_const import *
def run(path, forward_copy=False):
 b=path.read_bytes();u=Uc(UC_ARCH_X86,UC_MODE_32)
 u.mem_map(0,0x1000);u.mem_map(0x400000,0x4c00000);u.mem_map(0x6000000,0x10000)
 pe=struct.unpack_from('<I',b,0x3c)[0];n=struct.unpack_from('<H',b,pe+6)[0];sh=pe+24+struct.unpack_from('<H',b,pe+20)[0]
 for i in range(n):
  vs,rva,sz,raw=struct.unpack_from('<IIII',b,sh+i*40+8);u.mem_write(0x400000+rva,b[raw:raw+sz])
 if forward_copy:
  # Controlled, in-memory single-variable experiment; shipping bytes remain untouched.
  cave=0x4008000
  stub=b"\xff\x74\x24\x04\xe8"+struct.pack("<i",0x50b980-(cave+9))+b"\x83\xc4\x04\xc3"
  u.mem_write(cave,stub)
  u.mem_write(0x5c3932,b"\xe8"+struct.pack("<i",cave-0x5c3937))
 def put(a,v):u.mem_write(a,struct.pack('<I',v))
 def get(a):return struct.unpack('<I',u.mem_read(a,4))[0]
 # The original caller gets its HINSTANCE argument at [EBP+8], pushes it,
 # then calls the exact location replaced by QolInitHook in delivered bytes.
 frame=0x6009000;stack=0x6008000;put(frame+8,0x400000)
 u.reg_write(UC_X86_REG_EBP,frame);u.reg_write(UC_X86_REG_ESP,stack)
 calls=[];trace=[];hinstance=None
 # Real startup API calling conventions; no window is created in this probe.
 api={0x50bab1:(4,640),0x50baba:(4,480),0x50bad1:(4,1),0x50baed:(8,0)}
 def code(uc,a,size,_):
  nonlocal hinstance
  trace.append(a)
  if a==0x50bb65:
   hinstance=get(uc.reg_read(UC_X86_REG_ESP));uc.emu_stop();return
  if a in api:
   cleanup,result=api[a];uc.reg_write(UC_X86_REG_ESP,uc.reg_read(UC_X86_REG_ESP)+cleanup);uc.reg_write(UC_X86_REG_EAX,result);uc.reg_write(UC_X86_REG_EIP,a+size);return
  raw=bytes(uc.mem_read(a,size))
  if raw[0]==0xe8:
   target=(a+5+struct.unpack_from('<i',raw,1)[0])&0xffffffff;calls.append({'pc':hex(a),'target':hex(target)})
   if target in (0x5cc8db,0x401000,0x508060):
    uc.reg_write(UC_X86_REG_EAX,1);uc.reg_write(UC_X86_REG_EIP,a+size)
 u.hook_add(UC_HOOK_CODE,code);error=None
 try:u.emu_start(0x5c392e,0x5c3937,count=10000)
 except Exception as e:error=str(e)
 return {'path':str(path),'forward_copy_experiment':forward_copy,'sha256':hashlib.sha256(b).hexdigest(),'passed':error is None and hinstance==0x400000,
  'expected_module_handle':'0x400000','actual_module_handle':None if hinstance is None else hex(hinstance),
  'api_boundary':'original LoadIconA at 0x50BB65','error':error,'instructions':len(trace),'calls':calls,
  'scope':'Actual caller 0x5C392E, delivered hook and original startup 0x50B980 through first module-resource call; no game or window launch.'}
def main():
 p=argparse.ArgumentParser();p.add_argument('--image',type=Path,required=True);p.add_argument('--report',type=Path,required=True);p.add_argument('--forward-copy-experiment',action='store_true');a=p.parse_args();r=run(a.image,a.forward_copy_experiment)
 a.report.write_text(json.dumps(r,ensure_ascii=False,indent=2)+'\n');print(json.dumps(r,ensure_ascii=False));sys.exit(0 if r['passed'] else 1)
if __name__=='__main__':main()
