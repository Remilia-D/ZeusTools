"""Append registered HD masters without regenerating unchanged mode recipes."""
import gzip, hashlib, json, struct, zlib
from pathlib import Path
R=Path(__file__).resolve().parents[2]; P=R/'ZeusTools'
OLD=R/'dist/ZeusTools/0.2-beta/runtime-resolution/assets'
OUT=R/'dist/ZeusTools/0.2-beta/world-map-optimization/assets'
def sha(raw): return hashlib.sha256(raw).hexdigest()
old=(OLD/'shared-mainmenu.jpg').read_bytes()
assert sha(old)=='d4d4fe0343077a50b77f11a3d1bae6f93dca07047b3532d5829519f32b7d54f4'
start,length,magic=struct.unpack_from('<II8s',old,len(old)-16);assert magic==b'ZTRTAIL1'
count,size=struct.unpack_from('<II',old,start+8);assert count==20
rows=bytearray(old[start+16:start+16+count*72]);data=bytearray(old[start+16+count*72:-16])
assert len(data)==size
manifest=json.loads((OUT/'world-map-materials.json').read_bytes());assert manifest['passed']
for entry in sorted(manifest['files'],key=lambda x:x['name']):
    raw=(OUT/entry['name']).read_bytes();assert sha(raw)==entry['sha256'] and len(raw)==entry['bytes']
    name=('world/'+entry['name'].lower()).encode();rows+=name+b'\0'*(64-len(name))+struct.pack('<II',len(data),len(raw));data+=raw
index=b'ZTRMAT01'+struct.pack('<II',count+3,len(data))+rows
blob=old[:start]+index+data+struct.pack('<II8s',start,len(index)+len(data),b'ZTRTAIL1')
assert len(blob)<64*1024*1024
packed=gzip.compress(blob,mtime=0)
(OUT/'shared-mainmenu.jpg').write_bytes(blob);(OUT/'shared-mainmenu.jpg.gz').write_bytes(packed)
(P/'src/ZeusTools.Native/ResolutionMaterials.generated.h').write_text('/* Generated shared HD material identity. */\n#define RR_MATERIAL_LENGTH '+str(len(blob))+'u\n#define RR_MATERIAL_CRC '+str(zlib.crc32(index+data))+'u\n')
old_cs=(P/'.scratch/world-map-optimization/baseline/ZeusTools/src/ZeusTools/ResolutionResourceIdentity.Generated.cs').read_text()
import re
cs=re.sub(r'Hash="[a-f0-9]+"; internal const int Length=\d+;',f'Hash="{sha(blob)}"; internal const int Length={len(blob)};',old_cs,count=1)
cs=re.sub(r'PackedHash="[a-f0-9]+"',f'PackedHash="{sha(packed)}"',cs);cs=re.sub(r'PackedLength=\d+',f'PackedLength={len(packed)}',cs)
cs=re.sub(r'MaterialHash="[a-f0-9]+"',f'MaterialHash="{sha(index+data)}"',cs)
(P/'src/ZeusTools/ResolutionResourceIdentity.Generated.cs').write_text(cs)
legacy='namespace ZeusTweaker { internal static class ResolutionResourceV1 {\n'
legacy+=f'internal const string Hash="{sha(old)}"; internal const int Length={len(old)}, Prefix={start}, Count={count}, DataLength={size};\n'+'} }\n'
(P/'src/ZeusTools/ResolutionResourceV1.cs').write_text(legacy)
record=dict(passed=True,shared_file_sha256=sha(blob),shared_file_bytes=len(blob),packed_sha256=sha(packed),packed_bytes=len(packed),material_sha256=sha(index+data),material_count=count+3,legacy_sha256=sha(old),legacy_count=count,legacy_data_bytes=size,masters=manifest['files'],mode_tables_unchanged=True)
(OUT/'shared-assets.json').write_text(json.dumps(record,indent=2)+'\n');print(json.dumps(record))
