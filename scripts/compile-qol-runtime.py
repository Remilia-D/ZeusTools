#!/usr/bin/env python3
"""Build fixed GOG QOL RX/RW payload from freestanding i386 sources.
Tiny strict ELF linker adapted from Zeus QOL clink.py (GPL-3.0-only), split
initialized writable data and BSS from code. All undefined symbols and unknown
relocations fail; no game execution, original writes, or runtime Python.
"""
import argparse,base64,hashlib,json,struct,subprocess
from pathlib import Path
P=Path(__file__).resolve().parents[1];R=P.parent;N=P/'src/ZeusTools.Native'
CODE=0x04000000;DATA=0x04100000
parser=argparse.ArgumentParser();parser.add_argument('--output',type=Path,default=P/'.scratch/qol-features/native');a=parser.parse_args();a.output.mkdir(parents=True,exist_ok=True)
pe=(R/'Zeus and Poseidon GOG/Zeus.exe').read_bytes();assert hashlib.sha256(pe).hexdigest()=='382bcd286192a06eb8fdc45f5c37390a19999f5db9c940c3ce2dfcd775e90a57'
def off(va):
 e=struct.unpack_from('<I',pe,0x3c)[0];ns=struct.unpack_from('<H',pe,e+6)[0];s=e+24+struct.unpack_from('<H',pe,e+20)[0]
 for i in range(ns):
  vs,rv,sz,rp=struct.unpack_from('<IIII',pe,s+i*40+8)
  if rv<=va-0x400000<rv+min(vs,sz):return rp+va-0x400000-rv
 raise ValueError(hex(va))
def raw(va,n):return pe[off(va):off(va)+n]
# The game localization font is GBK, not UTF-8. UTF-16 strings are only passed
# to Windows W APIs. Keep the text source visible for editorial review.
strings={
'RES_REJECTED':'无法切换，已保留原分辨率。','RESOLUTION':'显示分辨率','RES_HINT':'F7：下一档；Shift+F7：上一档。','KEYS':'自定义键位绑定','EXPORT':'城市全景图导出','NONE':'未绑定','ARROWS':'方向键','PRESS':'按下按键','RESET':'恢复默认','CLOSE':'关闭',
'HINT':'点击按键后重新绑定；退格键清除，Esc取消。','SAVE_FAILED':'保存失败：本次修改仅在当前游戏进程内生效。',
'EXPORT_CLEANUP':'导出失败，未能清理本次创建的不完整文件。','EXPORT_EXHAUSTED':'导出失败：同名文件的99个编号均已使用。','EXPORT_NAME':'导出失败：文件名或路径无效。','EXPORT_SAVED':'已保存到选择的目录：','EXPORT_FAILED':'城市全景图导出失败，请检查路径、权限和可用空间。','EXPORT_OK':'城市全景图已导出，同名文件已自动编号。','EXPORT_CANCELLED':'已取消导出：当前不在城市画面。'}
wide={'EXPORT':'城市全景图导出','EXPORT_EN':'Export city panorama','NEED_CITY':'请先载入城市并返回城市画面。','NEED_CITY_EN':'Load a city and return to the city view first.','API_ERROR':'无法使用文件保存接口。','API_ERROR_EN':'The required file APIs are unavailable.','PATH_ERROR':'保存路径无效或无法读取桌面目录。','PATH_ERROR_EN':'The output path or Desktop folder is unavailable.','PICK_ERROR':'无法打开保存对话框，未创建文件。','PICK_ERROR_EN':'The file dialog failed; no file was created.','DEFAULT_NAME':'城市全景图.png','DEFAULT_NAME_EN':'City panorama.png','PICK_TITLE':'导出城市全景图（同名自动编号，不覆盖）','PICK_TITLE_EN':'Export panorama (existing names are numbered, never overwritten)','PNG_FILTER':'PNG 图片 (*.png)\0*.png\0\0','PNG_EXT':'png'}
actions_zh=['地图滚动','建筑旋转','地图逆时针旋转','地图顺时针旋转','暂停','覆盖层','概览','人口','农业','工业','分配','健康与安全','行政','文化','神话','军事','美化']
actions_en=['Map scrolling','Rotate building','Map rotate left','Map rotate right','Pause','Overlay','Overview','Population','Husbandry','Industry','Distribution','Health / safety','Administration','Culture','Mythology','Military','Aesthetics']
def cbytes(s):return '"'+''.join('\\x%02x'%b for b in s.encode('gbk'))+'"'
h='/* Generated from compile-qol-runtime.py; GBK engine text, UTF-16 Windows text. */\n'
for k,s in strings.items():h+=f'static const char S_{k}[]={cbytes(s)};\n'
for k,s in wide.items():
 b=s.encode('utf-16le')+b'\0\0';v=struct.unpack('<'+'H'*(len(b)//2),b);h+=f'static const u16 W_{k}[]={{'+','.join(str(x) for x in v)+'};\n'
h+='static const char*const QolActionChinese[]={'+','.join(cbytes(s) for s in actions_zh)+'};\n'
h+='static const char*const QolActionEnglish[]={'+','.join(json.dumps(s) for s in actions_en)+'};\n'
(N/'QolStrings.generated.h').write_text(h)
# Tables are raw original records and an appended extra item. Original dynamic
# menu text writers keep exactly the same indices in the primary copy.
t='/* Generated from pinned GOG original; GPL-3.0-only adapter. */\ntypedef unsigned int u32;\nextern void QolKeysOpen(void),QolExportOpen(void);\n'
for name,va,count,cb in [('QolOptions0',0x5efd20,7,'QolKeysOpen'),('QolOptions1',0x5efd20,3,'QolKeysOpen'),('QolOptions2',0x5efd20,2,'QolKeysOpen'),('QolOptions3',0x5efd20,2,'QolKeysOpen'),('QolFileMenu',0x5efcc0,6,'QolExportOpen')]:
 vals=struct.unpack('<'+'I'*(count*4),raw(va,count*16));t+=f'u32 {name}[]={{'+','.join(hex(v) for v in vals)+f',({100}u<<16)|{count*20}u,(u32){cb},0,0'+'};\n'
t+='const unsigned char QolOriginalWidgets[]={'+','.join(str(x) for x in raw(0x5ed528,112))+'};\n'
(a.output/'QolTables.c').write_text(t)
flags=['-target','i386-pc-linux-gnu','-Oz','-ffreestanding','-fno-builtin','-fno-pic','-fno-pie','-fno-stack-protector','-fno-asynchronous-unwind-tables','-fno-unwind-tables','-mno-sse','-mno-mmx','-fno-jump-tables','-Wall','-Werror','-c']
sources=[N/'QolKeyboard.c',N/'QolRuntime.c',N/'QolHooks.s',N/'CityPanorama.c',N/'ResolutionRuntime.c',N/'ResolutionImages.c',N/'WorldMapRuntime.c',N/'WorldMapHooks.s',N/'MapUiRuntime.c',a.output/'QolTables.c'];objects=[]
for source in sources:
 obj=a.output/(source.stem+'.o');subprocess.run(['clang',*(['-target','i386-pc-linux-gnu','-c'] if source.suffix=='.s' else flags),str(source),'-o',str(obj)],check=True);objects.append(obj.read_bytes())
# Parse every object before resolving cross-object symbols. SHF_WRITE selects RW.
blobs=[bytearray(),bytearray()];units=[];global_symbols={};relocs=[];bss=[]
for data in objects:
 so=struct.unpack_from('<I',data,32)[0];esz,ns,ssi=struct.unpack_from('<HHH',data,46);ss=[struct.unpack_from('<IIIIIIIIII',data,so+i*esz) for i in range(ns)]
 def cstr(at):return data[at:data.index(b'\0',at)].decode()
 names=[cstr(ss[ssi][4]+s[0]) for s in ss];placements={}
 for i,s in enumerate(ss):
  if not(s[2]&2) or not s[5]:continue
  assert s[1] in (1,8),('unsupported alloc section',names[i],s[1]);bank=1 if s[2]&1 else 0
  if s[1]==8: bss.append((len(units),i,s));continue
  blob=blobs[bank];blob+=b'\0'*(-len(blob)%max(s[8],1));placements[i]=(bank,len(blob));blob+=data[s[4]:s[4]+s[5]]
 st=next(s for s in ss if s[1]==2);strings_at=ss[st[6]][4];symbols=[]
 for k in range(st[5]//16):
  nm,val,size,info,other,section=struct.unpack_from('<IIIBBH',data,st[4]+k*16);symbols.append((cstr(strings_at+nm) if nm else '',val,info,section))
 units.append(dict(data=data,sections=ss,placements=placements,symbols=symbols,names=names))
# BSS follows initialized RW bytes, without forcing zeros into the on-disk payload.
data_size=len(blobs[1]);virtual_data=data_size
for ui,i,s in bss:
 assert s[2]&1,'Executable or readonly BSS is forbidden';virtual_data+=-virtual_data%max(s[8],1);units[ui]['placements'][i]=(1,virtual_data);virtual_data+=s[5]
for ui,u in enumerate(units):
 for name,val,info,section in u['symbols']:
  if name and info>>4==1 and section in u['placements']:
   bank,pos=u['placements'][section];assert name not in global_symbols,('duplicate symbol',name);global_symbols[name]=(CODE if bank==0 else DATA)+pos+val
for ui,u in enumerate(units):
 data=u['data']
 def sym(k):
  if not k:return 0
  name,val,info,section=u['symbols'][k]
  if section==0:
   assert name in global_symbols,('undefined',name);return global_symbols[name]
  if section==0xfff1:return val
  assert section in u['placements'],('symbol outside allocated section',name,section)
  bank,pos=u['placements'][section];return (CODE if bank==0 else DATA)+pos+val
 for s in u['sections']:
  if s[1]!=9 or s[7] not in u['placements']:continue
  bank,pos=u['placements'][s[7]];blob=blobs[bank];base=CODE if bank==0 else DATA
  for i in range(s[5]//8):
   at,info=struct.unpack_from('<II',data,s[4]+i*8);typ,k=info&255,info>>8;at+=pos;assert at+4<=len(blob),'relocation into BSS';add=struct.unpack_from('<i',blob,at)[0];target=sym(k);assert typ in (1,2,4),typ;value=target+add-(base+at if typ in (2,4) else 0);struct.pack_into('<I',blob,at,value&0xffffffff);relocs.append(dict(bank=bank,offset=at,type=typ,target=target))
assert len(blobs[0])<0x100000 and virtual_data<0x100000
hooks=[]
def add(name,va,original,patched):
 assert raw(va,len(original))==original,('original mismatch',name,hex(va));assert len(original)==len(patched);hooks.append(dict(name=name,address=va,original=original.hex(),patched=patched.hex()))
def jump(name,va,orig,symbol,call=False):
 target=global_symbols[symbol];b=(b'\xe8' if call else b'\xe9')+struct.pack('<i',target-va-5)+b'\x90'*(len(orig)-5);add(name,va,orig,b)
jump('qol-init',0x5c3932,bytes.fromhex('e84980f4ff'),'QolInitHook',True)
jump('qol-keydown',0x5c4e2c,bytes.fromhex('8d4bf883f96f'),'QolKeyDownHook')
jump('qol-char',0x5c560f,bytes.fromhex('a0dda6f200'),'QolCharHook')
jump('qol-open',0x401db0,bytes.fromhex('a194187800'),'QolOpenHook')
jump('qol-draw',0x59af60,bytes.fromhex('a120c82b01'),'QolDrawHook')
jump('qol-text',0x507bf0,bytes.fromhex('8b4424048b15649ff200'),'QolTextHook')
jump('qol-width',0x512870,bytes.fromhex('8b4424048b048550d9f900'),'QolWidthHook')
jump('qol-city-draw',0x51cac4,b'\xe8'+struct.pack('<i',0x44a830-0x51cac9),'QolDrawCity',True)
for n,va in enumerate([0x41bcb2,0x451c89,0x4532ba,0x456e7c,0x4e51ab,0x53dea3,0x56e682,0x5afd85]):jump('qol-poll-'+str(n),va,bytes.fromhex('ff15d4815d00'),'QolPollHook',True)
for va in [0x5154d3,0x5154f1,0x51550f]:add('qol-widget-table',va,b'\x6a\x04\x68'+struct.pack('<I',0x5ed528),b'\x6a\x13\x68'+struct.pack('<I',global_symbols['QolWidgets']))
for va,name in [(0x5eff10,'QolOptions0'),(0x5eff40,'QolOptions1'),(0x5eff80,'QolOptions2'),(0x5f0010,'QolOptions3'),(0x5eff00,'QolFileMenu')]:
 add('qol-menu-'+name,va+8,struct.pack('<I',0x5efcc0 if name=='QolFileMenu' else 0x5efd20),struct.pack('<I',global_symbols[name]))
# Exact original dynamic Options label write operands; no instruction rewriting.
for va in [0x402673,0x40268c,0x51174e,0x569307,0x5c468a,0x5c469b]:
 b=raw(va,15);matches=[(b.find(struct.pack('<I',v)),v) for v in [0x5efd62,0x5efd72] if b.find(struct.pack('<I',v))>=0];assert len(matches)==1,(hex(va),matches);at,old=matches[0];add('qol-menu-writer',va+at,struct.pack('<I',old),struct.pack('<I',global_symbols['QolOptions0']+old-0x5efd20))
jump('resolution-set',0x50bd29,bytes.fromhex('e892ffffff'),'RRSetModeHook',True)
jump('resolution-revert',0x50c05d,bytes.fromhex('e85efcffff'),'RRRevertHook',True)
jump('resolution-confirm',0x50c0d3,bytes.fromhex('890d40c1f900'),'RRGoodHook')
jump('resolution-f7',0x5c542d,bytes.fromhex('6a03e8fcf5ffff'),'RRF7Hook')
jump('resolution-display-failure',0x434029,bytes.fromhex('85c00f8497000000'),'RRDisplayFailureHook')
jump('resolution-image',0x505127,bytes.fromhex('8b0d24abf200'),'RRImageHook')
jump('resolution-map-image',0x5acd06,b'\xe8'+struct.pack('<i',0x504de0-0x5acd0b),'RRMapHook',True)
# World-map entry wrappers restore logical coordinates before serialization.
for name,va,original,symbol in [
 ('world-map-draw',0x599da0,'83ec54e858fcf6ff','WMDrawHook'),
 ('world-map-click',0x5c1d90,'83ec2c5355','WMClickHook'),
 ('world-map-hit1',0x407360,'83ec10a138a7f200','WMHit1Hook'),
 ('world-map-hit2',0x407140,'a008a7f200','WMHit2Hook'),
 ('world-map-hit3',0x406ca0,'a008a7f200','WMHit3Hook'),
 ('world-map-hit4',0x421af0,'a008a7f200','WMHit4Hook'),
 ('world-map-hit5',0x421c70,'0fbe05b0a7f200','WMHit5Hook'),
 ('world-map-save',0x50e2c0,'b860a10700','WMSaveHook')]:
 jump(name,va,bytes.fromhex(original),symbol)
# Map UI hooks do not overlap the per-mode parameter ranges.
jump('map-ui-origin',0x597e20,bytes.fromhex('a134ff0d01'),'MUOrigin')
for name,va,target,symbol in [('map-ui-colony-panel',0x421ceb,0x5acf50,'MUPanelDraw'),('map-ui-world-panel',0x597eca,0x5acf50,'MUPanelDraw'),('map-ui-header',0x58ed98,0x59ebe0,'MUHeader')]:
 jump(name,va,b'\xe8'+struct.pack('<i',target-va-5),symbol,True)
inputs=[P/'scripts/prepare-qol-ui-materials.py',N/'MapUiRuntime.c',N/'MapUiRuntime.h',P/'scripts/prepare-world-map-materials.py',N/'WorldMapRuntime.c',N/'WorldMapRuntime.h',N/'WorldMapHooks.s',N/'ResolutionRuntime.c',N/'ResolutionRuntime.h',N/'ResolutionImages.c',N/'ResolutionTables.generated.h',N/'ResolutionMaterials.generated.h',P/'scripts/prepare-runtime-resolution.py',N/'QolKeyboard.c',N/'QolKeyboard.h',N/'QolRuntime.c',N/'QolHooks.s',N/'CityPanorama.c',N/'CityPanorama.h',N/'QolStrings.generated.h',Path(__file__).resolve()]
manifest=[dict(path=str(p.relative_to(R)),sha256=hashlib.sha256(p.read_bytes()).hexdigest()) for p in inputs]
record=dict(code_address=CODE,data_address=DATA,code_size=len(blobs[0]),data_size=len(blobs[1]),data_virtual_size=virtual_data,symbols=global_symbols,hooks=hooks,relocations=relocs,inputs=manifest,compiler=subprocess.check_output(['clang','--version'],text=True).splitlines()[0],original_sha256=hashlib.sha256(pe).hexdigest())
for bank,name in enumerate(['code','data']):(a.output/(name+'.bin')).write_bytes(blobs[bank]);record[name+'_sha256']=hashlib.sha256(blobs[bank]).hexdigest()
(a.output/'qol-runtime-layout.json').write_text(json.dumps(record,indent=2)+'\n')
cs='// Generated by compile-qol-runtime.py; GPL-3.0-only native adaptation.\nusing System;\nnamespace ZeusTweaker { internal static class QolRuntimePayload {\n'
cs+=f'internal const uint CodeAddress=0x{CODE:X}U,DataAddress=0x{DATA:X}U;\ninternal const int CodeVirtualSize={len(blobs[0])},DataVirtualSize={virtual_data};\n'
for name in ['Keyboard','Export','Chinese','Resolution']:cs+=f'internal const int {name}FlagOffset={global_symbols["Qol"+name+"Enabled"]-DATA};\n'
cs+='internal const int InitialModeOffset='+str(global_symbols['RRInitialMode']-DATA)+';\n'
cs+='internal const string BuildInputsJsonBase64="'+base64.b64encode(json.dumps(manifest,separators=(',',':')).encode()).decode()+'";\n'
for bank,name in enumerate(['Code','Data']):cs+='internal static readonly byte[] '+name+'Bytes=Convert.FromBase64String("'+base64.b64encode(blobs[bank]).decode()+'");\n'
cs+='internal static readonly QolRuntimeHook[] Hooks=new QolRuntimeHook[]{\n'
for h in hooks:cs+='new QolRuntimeHook('+str(h['address'])+'U,Convert.FromBase64String("'+base64.b64encode(bytes.fromhex(h['original'])).decode()+'"),Convert.FromBase64String("'+base64.b64encode(bytes.fromhex(h['patched'])).decode()+'"),"'+h['name']+'"),\n'
cs+='}; }}\n';(P/'src/ZeusTools/QolRuntimePayload.Generated.cs').write_text(cs)
print(json.dumps({k:record[k] for k in ['code_size','data_size','data_virtual_size','code_sha256','data_sha256']}))
