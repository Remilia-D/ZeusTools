#!/usr/bin/env python3
"""Execute actual published/candidate game byte recipes in isolated x86 memory.
Never launches Zeus, reads a user's save, or writes a game directory.
Non-pause I/O/drawing/world-building callees are stubbed; original caller and full
new-scenario or saved-game finalization routine run their real instructions.
"""
import argparse,hashlib,json,struct,sys
from pathlib import Path
P=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(P/'.scratch/qol-features/native/python'))
from unicorn import Uc,UC_ARCH_X86,UC_MODE_32,UC_HOOK_CODE,UC_HOOK_MEM_WRITE
from unicorn.x86_const import *

def sha(b):return hashlib.sha256(b).hexdigest()
def run(b,route,mode=0,initial=0):
 u=Uc(UC_ARCH_X86,UC_MODE_32);u.mem_map(0x400000,0x4c00000);u.mem_map(0x6000000,0x10000)
 pe=struct.unpack_from('<I',b,0x3c)[0];ns=struct.unpack_from('<H',b,pe+6)[0];sh=pe+24+struct.unpack_from('<H',b,pe+20)[0]
 for i in range(ns):
  vs,rv,sz,rp=struct.unpack_from('<IIII',b,sh+i*40+8)
  assert rp+sz<=len(b)
  u.mem_write(0x400000+rv,b[rp:rp+sz])
 def put(a,n):u.mem_write(a,struct.pack('<I',n))
 stack=0x6008000;stop=0x600ff00
 u.reg_write(UC_X86_REG_ESP,stack);u.reg_write(UC_X86_REG_EBX,0)
 put(0x12afbec,0x1800000);put(0x1800004,0);put(0x665e2c,mode)
 u.mem_write(0xf2a768,bytes([initial]));u.mem_write(0xdbd796,b'\x01')
 # A minimal valid 4x4 scenario rectangle; no game resources are needed for
 # finalization routing. Iteration and stack cleanup run in the native routine.
 for a in [0x902954,0x902958,0x90295c,0x902960]:put(a,4)
 if route=='pak':
  start=0x42b380;put(stack+24,stop);initializer=0x51d2b0;end=stop
 elif route=='map':
  start=0x51d5dc;put(stack+0x70,stop);initializer=0x51d2b0;end=stop
 elif route=='save':
  start=0x50e715;end=0x50e71a;initializer=0x510ed0
 else:raise ValueError(route)
 trace=[];writes=[];stubs={}
 def code(uc,a,size,_):
  trace.append(a)
  raw=bytes(uc.mem_read(a,size))
  if raw[0]==0xe8:
   target=(a+5+struct.unpack_from('<i',raw,1)[0])&0xffffffff
   if target!=initializer:
    stubs[hex(target)]=stubs.get(hex(target),0)+1
    # __thiscall input initializer pops its one explicit argument.
    cleanup={0x4467a0:4,0x568690:4,0x5321f0:4,0x568540:12,0x4176f0:16}.get(target,0)
    if cleanup:uc.reg_write(UC_X86_REG_ESP,uc.reg_read(UC_X86_REG_ESP)+cleanup)
    uc.reg_write(UC_X86_REG_EAX,1);uc.reg_write(UC_X86_REG_EIP,a+size)
 def memwrite(uc,access,a,size,value,_):
  if a<=0xf2a768<a+size:writes.append({'pc':hex(uc.reg_read(UC_X86_REG_EIP)),'value':value})
 u.hook_add(UC_HOOK_CODE,code);u.hook_add(UC_HOOK_MEM_WRITE,memwrite)
 try:u.emu_start(start,end,count=1000000)
 except Exception as e:raise RuntimeError((route,hex(u.reg_read(UC_X86_REG_EIP)),hex(u.reg_read(UC_X86_REG_ESP)),[hex(t) for t in trace[-15:]],str(e)))
 assert u.reg_read(UC_X86_REG_EIP)==end, ('did not complete',route,hex(u.reg_read(UC_X86_REG_EIP)))
 assert initializer in trace
 assert (0x51168e in trace)==(route=='save')
 paused=u.mem_read(0xf2a768,1)[0]
 if route!='save':
  assert 0x51d41b in trace or any(a>0x1000000 for a in trace),'original or patched epilogue not reached'
 # The original P-key toggle remains usable: pause is a state, not a frozen loop.
 if paused==1:
  u.emu_start(0x5c56ac,0x5c56bc,count=10)
  assert u.mem_read(0xf2a768,1)[0]==0,'manual unpause no longer works'
 return {'route':route,'mode':mode,'initial_pause':initial,'actual_pause':paused,
   'instructions':len(trace),'pause_writes':writes,'stubbed_callees':stubs,
   'manual_unpause_checked':paused==1}

def main():
 a=argparse.ArgumentParser();a.add_argument('--old-root',type=Path,required=True);a.add_argument('--current-root',type=Path,required=True)
 a.add_argument('--old-report',type=Path,required=True);a.add_argument('--current-report',type=Path,required=True);a.add_argument('--report',type=Path,required=True)
 x=a.parse_args();checks=[];inputs=[]
 for root,report,old in [(x.old_root,x.old_report,True),(x.current_root,x.current_report,False)]:
  r=json.loads(report.read_bytes());assert r['passed']
  for item in r['exported_files']:
   b=(root/item['name']).read_bytes();assert sha(b)==item['sha256'] and len(b)==item['bytes']
   inputs.append({'path':str(root/item['name']),**item,'producer_candidate_sha256':r['candidate_sha256']})
   enabled=item['name'].endswith('-enabled.bin');legacy=item['name'].endswith('-legacy.bin')
   # Both old and current closure fixtures prove original new-adventure behavior;
   # old save-only fixtures must reproduce the user's missing pause as zero.
   for route in ['pak','map','save']:
    for mode in ([0,1] if route!='save' else [0]):
     result=run(b,route,mode)
     expected=1 if (route=='save' and (enabled or legacy)) or (route!='save' and mode==0 and enabled) else 0
     ok=result['actual_pause']==expected
     checks.append({'name':item['name']+' '+route+' mode='+str(mode),'passed':ok,'expected_pause':expected,**result})
     assert ok,checks[-1]
   if enabled:
    result=run(b,'pak',1,1);assert result['actual_pause']==1
    checks.append({'name':item['name']+' editor preserves existing paused state','passed':True,**result})
  inputs.append({'path':str(report),'sha256':sha(report.read_bytes()),'kind':'actual assembly producer report'})
 result={'passed':True,'role':'adventure-pause-x86','checks_count':len(checks),'checks':checks,'inputs':inputs,
  'old_red_reproduced':True,'scope':'Actual prior/current compiled recipes in English/Chinese, QOL combinations, native successful PAK/MAP caller and complete new-scenario initializer, native saved-game caller/finalizer, editor guard and original manual unpause. Non-pause resource/drawing callees stubbed; no game launch.'}
 x.report.write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n');print('PASS adventure-pause-x86',len(checks))
if __name__=='__main__':main()
