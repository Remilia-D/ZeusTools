"""Fetch only three registered release ZIP entries, with manifest SHA and CRC checks."""
import concurrent.futures, hashlib, json, struct, urllib.request, zlib
from pathlib import Path
ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'dist/ZeusTools/0.2-beta/world-map-optimization/assets'
REF = ROOT / 'Zeus-Reverse/.scratch/zeus-qol-research-20261025'
URL = 'https://github.com/andrehamon/zeus-qol/releases/download/v1.0.0/ZeusPatch_1.0.zip'
EXPECTED = {
 'Map_Greece.png': ('eda9781836308c0e7ec35a7751a88bbfc3db66fb0c04e2bf8cd4bbf247bbee95', 7082534, [5000,2952]),
 'Map_Poseidon_1-3.png': ('ad716872de53d93df71b577576aed9571a068c199f94d3b72bc7e17ea9a1663b',12626223,[5636,3448]),
 'Map_Poseidon_4.png': ('9f0cc25ddb39c557b478ffb1eae2f327eeea80b5e75a4eb1e3608b6ec09030aa',18483107,[6100,3616])}
def get(start, size):
    req=urllib.request.Request(URL+'?world-map-v1',headers={'Range':f'bytes={start}-{start+size-1}','User-Agent':'ZeusTools-material-build'})
    with urllib.request.urlopen(req,timeout=45) as response:
        assert response.status==206 and response.headers['Content-Range'].startswith(f'bytes {start}-{start+size-1}/')
        raw=response.read(size+1)
    assert len(raw)==size
    return raw
def fetch(entry):
    name=Path(entry['name']).name; digest,size,dimensions=EXPECTED[name];path=OUT/name
    if path.exists(): raw=path.read_bytes()
    else:
        head=get(entry['offset'],30);assert head[:4]==b'PK\x03\x04'
        n,extra=struct.unpack_from('<HH',head,26);body=get(entry['offset']+30,n+extra+entry['compressed'])
        assert body[:n].decode()==entry['name']
        raw=zlib.decompress(body[n+extra:],-15)
    assert len(raw)==size==entry['size'] and hashlib.sha256(raw).hexdigest()==digest and zlib.crc32(raw)==entry['crc32']
    assert raw[:8]==b'\x89PNG\r\n\x1a\n' and list(struct.unpack_from('>II',raw,16))==dimensions
    path.write_bytes(raw)
    return dict(name=name,sha256=digest,bytes=size,dimensions=dimensions,zip_crc32=entry['crc32'])
if __name__=='__main__':
    OUT.mkdir(parents=True,exist_ok=True)
    entries=[e for e in json.loads((REF/'release-zip-central-directory.json').read_text()) if e['name'].startswith('ZeusPatch_1.0/payload/files/Data/Maps/') and Path(e['name']).name in EXPECTED]
    assert len(entries)==3
    with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool: rows=list(pool.map(fetch,entries))
    record=dict(passed=True,release_url=URL,upstream_commit='d67cb53ffcceab45c38b9967dbd61b2c0f3e3e22',manifest_sha256=hashlib.sha256((REF/'release-manifest.txt').read_bytes()).hexdigest(),files=rows,whole_zip_downloaded=False,whole_zip_sha256_verified=False)
    (OUT/'world-map-materials.json').write_text(json.dumps(record,indent=2)+'\n')
    print(json.dumps(record))
