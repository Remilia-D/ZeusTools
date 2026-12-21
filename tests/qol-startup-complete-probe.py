#!/usr/bin/env python3
"""Actual image startup caller -> original initializer -> QOL initialization.
No game/windows/file launch. Only external APIs and unrelated engine resource
functions are modeled; real x86 runs with PE page protections, stack and IAT.
"""
import argparse,hashlib,json,struct,sys
from pathlib import Path
P=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(P/'.scratch/qol-features/native/python'),str(P.parent/'Zeus-Reverse/tools/python-deps')]
import pefile
from unicorn import *
from unicorn.x86_const import *

def run(path,layout,force_result=None,forward_copy=False,api_failure=None,allow_invalid_module=False,image_bytes=None):
 b=path.read_bytes() if image_bytes is None else image_bytes;pe=pefile.PE(data=b);u=Uc(UC_ARCH_X86,UC_MODE_32)
 u.mem_map(0,0x1000,UC_PROT_READ|UC_PROT_WRITE);u.mem_map(0x400000,0x1000,UC_PROT_READ)
 u.mem_write(0x400000,b[:0x1000]);protect=[]
 for s in pe.sections:
  start=0x400000+s.VirtualAddress;size=(max(s.Misc_VirtualSize,s.SizeOfRawData)+4095)&~4095
  if not size:continue
  u.mem_map(start,size);u.mem_write(start,b[s.PointerToRawData:s.PointerToRawData+s.SizeOfRawData])
  flags=(UC_PROT_READ if s.Characteristics&0x40000000 else 0)|(UC_PROT_WRITE if s.Characteristics&0x80000000 else 0)|(UC_PROT_EXEC if s.Characteristics&0x20000000 else 0)
  protect.append((start,size,flags))
 u.mem_map(0x6000000,0x10000,UC_PROT_READ|UC_PROT_WRITE);u.mem_map(0x7000000,0x10000,UC_PROT_READ|UC_PROT_EXEC)
 def put(a,v):u.mem_write(a,struct.pack('<I',v&0xffffffff))
 def get(a):return struct.unpack('<I',u.mem_read(a,4))[0]
 def cstr(a):
  out=bytearray()
  while True:
   v=u.mem_read(a,1)[0];a+=1
   if not v:return out.decode('ascii')
   out.append(v)
 def wstr(a):
  out=bytearray()
  while True:
   v=bytes(u.mem_read(a,2));a+=2
   if v==b'\0\0':return out.decode('utf-16le')
   out+=v
 bindings={};byname={};calls=[];native_calls=[];api_errors=[]
 cleanup={'GetSystemMetrics':1,'CoInitialize':1,'FindWindowA':2,'LoadIconA':2,'GetStockObject':1,
  'RegisterClassA':1,'LoadCursorA':2,'CreateWindowExA':12,'UpdateWindow':1,'SetFocus':1,
  'LoadLibraryA':1,'GetProcAddress':2,'GetModuleFileNameW':3,'CreateFileW':7,'GetMessageTime':0,
  'FlushFileBuffers':1,'SetFileInformationByHandle':4,'GetLastError':0,'MapVirtualKeyW':2,
  'MessageBoxW':4,'WideCharToMultiByte':8,'CloseHandle':1,'ReadFile':5,'GetFileSize':2}
 def bind(name):
  if name not in byname:
   address=0x7000000+len(byname)*16;byname[name]=address;bindings[address]=name;u.mem_write(address,b'\xc3')
  return byname[name]
 for entry in pe.DIRECTORY_ENTRY_IMPORT:
  for imp in entry.imports:
   name=imp.name.decode() if imp.name else str(imp.ordinal)
   put(imp.address,bind(name))
 if forward_copy:
  cave=0x4008000;body=b'\xff\x74\x24\x04\xe8'+struct.pack('<i',0x50b980-(cave+9))+b'\x83\xc4\x04\x60\xe8'+struct.pack('<i',layout['symbols']['QolInitialize']-(cave+18))+b'\x61\xc3'
  u.mem_write(cave,body);u.mem_write(0x5c3932,b'\xe8'+struct.pack('<i',cave-0x5c3937))
 for entry in protect:u.mem_protect(*entry)
 frame=0x6009000;stack=0x6008000;put(frame+8,0x400000);put(0,0x12345678)
 u.reg_write(UC_X86_REG_EBP,frame);u.reg_write(UC_X86_REG_ESP,stack)
 preserved={UC_X86_REG_EBX:0x1111,UC_X86_REG_ESI:0x2222,UC_X86_REG_EDI:0x3333}
 for reg,value in preserved.items():u.reg_write(reg,value)
 steps=0;seen_init=False;api_at=0;argument_writes=[];trace=[];following_caller=False
 def code(uc,address,size,_):
  nonlocal steps,seen_init,api_at
  steps+=1;trace.append(hex(address));trace[:]=trace[-12:]
  if following_caller and address in (0x5c393e,0x5c3968):uc.emu_stop();return
  if address==layout['symbols']['QolInitialize']:seen_init=True
  if address in bindings:
   name=bindings[address];esp=uc.reg_read(UC_X86_REG_ESP)
   if name not in cleanup:raise AssertionError('Unexpected API '+name)
   args=[get(esp+4+i*4) for i in range(cleanup[name])];result=1;record={'name':name,'args':args}
   if name=='FindWindowA':result=0
   elif name=='GetSystemMetrics':result=640 if args[0]==0 else 480
   elif name=='LoadLibraryA':record['library']=cstr(args[0]);result=0x78000000
   elif name=='GetProcAddress':record['function']=cstr(args[1]);result=bind(record['function'])
   elif name=='GetModuleFileNameW':
    data='C:\\Games\\宙斯\\Zeus.exe'.encode('utf-16le');assert len(data)//2<args[2];u.mem_write(args[1],data+b'\0\0');result=len(data)//2
   elif name=='CreateFileW':record['path']=wstr(args[0]);result=0xffffffff
   elif name=='LoadIconA':
    if args[0]!=0x400000:api_errors.append('LoadIconA receives invalid HINSTANCE '+hex(args[0]));result=1 if allow_invalid_module else 0
   elif name=='RegisterClassA':
    record['hinstance']=get(args[0]+16)
    if api_failure=='register-class':result=0
    if record['hinstance']!=0x400000:api_errors.append('RegisterClassA receives invalid HINSTANCE '+hex(record['hinstance']));result=1 if allow_invalid_module else 0
   elif name=='CreateWindowExA':
    record['hinstance']=args[10]
    if args[10]!=0x400000:api_errors.append('CreateWindowExA receives invalid HINSTANCE '+hex(args[10]));result=0x1234 if allow_invalid_module else 0
    else:result=0 if api_failure=='create-window' else 0x1234
   elif name=='GetMessageTime':result=100
   calls.append(record);uc.reg_write(UC_X86_REG_EAX,result);uc.reg_write(UC_X86_REG_ESP,esp+4+cleanup[name]*4);uc.reg_write(UC_X86_REG_EIP,get(esp));return
  if address==0x50b980 and force_result is not None:
   esp=uc.reg_read(UC_X86_REG_ESP);uc.reg_write(UC_X86_REG_EAX,force_result);uc.reg_write(UC_X86_REG_EIP,get(esp));uc.reg_write(UC_X86_REG_ESP,esp+4);return
  raw=bytes(uc.mem_read(address,size))
  if raw[0]==0xe8:
   target=(address+5+struct.unpack_from('<i',raw,1)[0])&0xffffffff
   if target in (0x5cc8db,0x401000,0x508060,0x5cbcb5,0x417940,0x50c150):
    native_calls.append({'pc':hex(address),'target':hex(target)})
    if target==0x417940:uc.reg_write(UC_X86_REG_ESP,uc.reg_read(UC_X86_REG_ESP)+4)
    uc.reg_write(UC_X86_REG_EAX,0x600a000 if target==0x5cbcb5 else 1);uc.reg_write(UC_X86_REG_EIP,address+size)
 def write(uc,access,address,size,value,_):
  if address in (stack-4,stack-8,stack-12):argument_writes.append({'pc':hex(uc.reg_read(UC_X86_REG_EIP)),'address':hex(address),'value':hex(value),'size':size})
 u.hook_add(UC_HOOK_CODE,code);u.hook_add(UC_HOOK_MEM_WRITE,write);error=None
 try:u.emu_start(0x5c392e,0x5c3937,count=100000)
 except Exception as e:error={'type':type(e).__name__,'message':str(e),'errno':getattr(e,'errno',None),'pc':hex(u.reg_read(UC_X86_REG_EIP))}
 result=u.reg_read(UC_X86_REG_EAX);actual_sp=u.reg_read(UC_X86_REG_ESP)
 flags=[get(layout['data_address']+layout['symbols'][name]-layout['data_address']) for name in ['QolKeyboardEnabled','QolExportEnabled']]
 counts=[get(a+12) for a in (0x5eff10,0x5eff40,0x5eff80,0x5f0010,0x5eff00)]
 expected_counts=[7+flags[0],3+flags[0],2+flags[0],2+flags[0],6+flags[1]]
 expected_result=(0 if api_failure else 1) if force_result is None else force_result
 window=get(0xf2ab18);expected_window=0 if api_failure or force_result is not None else 0x1234
 reached_caller=u.reg_read(UC_X86_REG_EIP)==0x5c3937
 caller_branch=None;caller_sp=None
 if error is None and reached_caller:
  following_caller=True;u.emu_start(0x5c3937,0,count=10);caller_branch=u.reg_read(UC_X86_REG_EIP);caller_sp=u.reg_read(UC_X86_REG_ESP)
 checks={'caller_reached':reached_caller,'caller_cleanup':caller_sp==stack+16,'caller_branch':caller_branch==(0x5c3968 if expected_result else 0x5c393e),'window_handle':window==expected_window,'frame_register':u.reg_read(UC_X86_REG_EBP)==frame,'native_return':result==expected_result,'caller_stack':actual_sp==stack-4,'original_argument_retained':get(stack-4)==0x400000,
  'callee_saved_registers':all(u.reg_read(reg)==value for reg,value in preserved.items()),'seh_chain':get(0)==0x12345678,
  'module_arguments':not api_errors,'qol_initializer_reached':seen_init,'menu_counts':counts==expected_counts}
 return {'passed':error is None and all(checks.values()),'path':str(path),'sha256':hashlib.sha256(b).hexdigest(),
  'forward_copy_experiment':forward_copy,'api_failure':api_failure,'allow_invalid_module':allow_invalid_module,'last_instructions':trace,'argument_writes':argument_writes,'window_handle':hex(window),'forced_original_result':force_result,'error':error,'checks':checks,'instructions':steps,
  'caller_branch':hex(caller_branch) if caller_branch is not None else None,'caller_stack_after_cleanup':hex(caller_sp) if caller_sp is not None else None,'return_value':hex(result),'expected_return':hex(expected_result),'stack':hex(actual_sp),'api_errors':api_errors,'api_calls':calls,
  'native_resource_stubs':native_calls,'flags':flags,'menu_counts':counts,'expected_menu_counts':expected_counts,
  'scope':'Actual PE-protected startup caller, original window initializer and QolInitialize. Win32 APIs, unrelated original resource/drawing routines modeled; no game/windows/file creation.'}

def main():
 p=argparse.ArgumentParser();p.add_argument('--image',type=Path,required=True);p.add_argument('--layout',type=Path,required=True);p.add_argument('--report',type=Path,required=True)
 p.add_argument('--forward-copy-experiment',action='store_true');p.add_argument('--api-failure',choices=['register-class','create-window']);p.add_argument('--allow-invalid-module',action='store_true');p.add_argument('--force-result',type=lambda s:int(s,0));a=p.parse_args()
 r=run(a.image,json.loads(a.layout.read_bytes()),a.force_result,a.forward_copy_experiment,a.api_failure,a.allow_invalid_module);a.report.write_text(json.dumps(r,ensure_ascii=False,indent=2)+'\n')
 print(json.dumps({k:r[k] for k in ['passed','checks','error','api_errors','return_value','stack','flags','menu_counts','instructions']},ensure_ascii=False));sys.exit(0 if r['passed'] else 1)
if __name__=='__main__':main()
