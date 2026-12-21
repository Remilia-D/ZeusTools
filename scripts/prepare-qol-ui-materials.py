"""Extract registered QOL sprite pixels; append a single bounded 4K UI library."""
from pathlib import Path
import hashlib,struct,json,gzip,zlib,re
R=Path(__file__).resolve().parents[2];P=R/'ZeusTools';O=R/'dist/ZeusTools/0.2-beta/qol-ui-migration/assets';REF=R/'dist/ZeusTools/research/qol-installed-20261029/reference'
sha=lambda b:hashlib.sha256(b).hexdigest()
expected={'Data/Zeus_Interface.sg3':'fb73a4a20f07067305309df53fed53887b17c83aa00c948ad773ed74027c961e','Data/Zeus_Interface.555':'c6cd1ff5304a52b5603952d96818f71d28d9846456be155f9e9afe6d987a5304','Data/Poseidon_Loaded.sg3':'9ce610585366dc17f2d177bd01ce995ec39572e0c547a20bb1480d92aff18faf','Data/Poseidon_Loaded.555':'9ecc7e970afedfc6a7de1054f3c61db3a0de7d9475563f2d3e37e41395a4c617'}
inputs={}
for name,h in expected.items():
 b=(REF/name).read_bytes();assert sha(b)==h;inputs[name]=b
KEY=0xf81f
def sprite(stem,ident):
 sg=inputs['Data/'+stem+'.sg3'];bm=inputs['Data/'+stem+'.555'];assert struct.unpack_from('<I',sg,4)[0]==213
 rec=lambda i:sg[40680+i*64:40680+(i+1)*64]
 r=rec(ident);off=4+sum(struct.unpack_from('<I',rec(j),4)[0]for j in range(1,ident)if not rec(j)[52]);n=struct.unpack_from('<I',r,4)[0];w,h=struct.unpack_from('<HH',r,20);raw=bm[off:off+n];kind=struct.unpack_from('<H',r,50)[0];assert not r[52] and not struct.unpack_from('<i',r,16)[0]
 if kind==1:p=list(struct.unpack('<'+'H'*(w*h),raw))
 else:
  assert kind==256;p=[];at=0
  while at<n:
   cnt=raw[at];at+=1
   if cnt==255:p.extend([KEY]*raw[at]);at+=1
   else:p.extend(struct.unpack_from('<'+'H'*cnt,raw,at));at+=cnt*2
  assert at==n and len(p)==w*h
 return w,h,[v if v==KEY else v&32767 for v in p]
def encode(w,h,p):return struct.pack('<II',w,h)+struct.pack('<'+'H'*len(p),*p)
materials={};evidence=[]
for stem,key,ident in [('Zeus_Interface','zeus',1600),('Poseidon_Loaded','poseidon',259)]:
 w,h,p=sprite(stem,ident);assert(w,h)==(186,1600)
 # Prefix is exact QOL. Only registered low-detail background rows1040..1599
 # are reflected once to cover the additional560 rows; no figure slice repeats.
 out=p+[p[(3199-y)*w+x]for y in range(1600,2160)for x in range(w)]
 assert out[:len(p)]==p and p[768*w:800*w]!=p[800*w:832*w]
 materials['ui/'+key+'.555']=encode(w,2160,out)
 # Gap is a continuous resampling of the background-only lower region,
 # with no ornament or border source; no short-period tiling.
 gap=[p[(792+y*808//2160)*w+48+x]for y in range(2160)for x in range(48)]
 materials['ui/'+key+'-gap.555']=encode(48,2160,gap)
 evidence.append(dict(skin=key,source_record=ident,source_size=[w,h],target_size=[w,2160],prefix_1600_exact=True,source_pixels_sha256=sha(encode(w,h,p)),extension_source_rows=[1040,1599],gap_source_rect=[48,792,48,808]))
w,h,p=sprite('Zeus_Interface',1231);assert(w,h)==(2560,30)
out=[p[y*w+1279-x]if x<1280 else p[y*w+x-1280]for y in range(h)for x in range(3840)];materials['ui/header.555']=encode(3840,30,out)
old=(R/'dist/ZeusTools/0.2-beta/world-map-optimization/assets/shared-mainmenu.jpg').read_bytes();assert sha(old)=='d1b8c315548c391718b96723d615601a34783ab5fe08770573879d1c5f0861ec'
start,length,magic=struct.unpack_from('<II8s',old,len(old)-16);assert magic==b'ZTRTAIL1';count,size=struct.unpack_from('<II',old,start+8);assert count==23
rows=bytearray(old[start+16:start+16+count*72]);data=bytearray(old[start+16+count*72:-16]);assert len(data)==size
for name,b in sorted(materials.items()):
 rows+=name.encode()+b'\0'*(64-len(name))+struct.pack('<II',len(data),len(b));data+=b;(O/Path(name).name).write_bytes(b)
index=b'ZTRMAT01'+struct.pack('<II',count+len(materials),len(data))+rows;blob=old[:start]+index+data+struct.pack('<II8s',start,len(index)+len(data),b'ZTRTAIL1');assert len(blob)<64*1024*1024
packed=gzip.compress(blob,mtime=0);(O/'shared-mainmenu.jpg').write_bytes(blob);(O/'shared-mainmenu.jpg.gz').write_bytes(packed)
(P/'src/ZeusTools.Native/ResolutionMaterials.generated.h').write_text('/* Generated shared QOL UI material identity. */\n#define RR_MATERIAL_LENGTH '+str(len(blob))+'u\n#define RR_MATERIAL_CRC '+str(zlib.crc32(index+data))+'u\n')
cs=(P/'.scratch/qol-ui-migration/baseline/ZeusTools/src/ZeusTools/ResolutionResourceIdentity.Generated.cs').read_text()
for key,val in [('Hash',sha(blob)),('PackedHash',sha(packed)),('MaterialHash',sha(index+data))]:cs=re.sub(r'\b'+key+r'="[a-f0-9]+"',key+'="'+val+'"',cs)
cs=re.sub(r'\bLength=\d+','Length='+str(len(blob)),cs);cs=re.sub(r'\bPackedLength=\d+','PackedLength='+str(len(packed)),cs);(P/'src/ZeusTools/ResolutionResourceIdentity.Generated.cs').write_text(cs)
(P/'src/ZeusTools/ResolutionResourceV2.cs').write_text('namespace ZeusTweaker { internal static class ResolutionResourceV2 {\n'+f'internal const string Hash="{sha(old)}"; internal const int Length={len(old)}, Prefix={start}, Count={count}, DataLength={size};\n'+'} }\n')
report=dict(passed=True,source_files=expected,material_count=count+len(materials),bytes=len(blob),sha256=sha(blob),packed_sha256=sha(packed),skins=evidence,header_rightmost_2560_exact=all(out[y*3840+1280:(y+1)*3840]==p[y*2560:(y+1)*2560]for y in range(30)))
(O/'materials-check.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report))
