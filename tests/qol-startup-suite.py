#!/usr/bin/env python3
"""Consume actual producer fixture identities, then execute their startup paths."""
from pathlib import Path
import argparse,hashlib,importlib.util,json,sys
p=argparse.ArgumentParser()
for name in ['images','producer-report','candidate','layout','report']:p.add_argument('--'+name,type=Path,required=True)
a=p.parse_args()
def sha(b):return hashlib.sha256(b).hexdigest()
producer_bytes=a.producer_report.read_bytes();producer=json.loads(producer_bytes.decode('utf-8-sig'))
candidate_bytes=a.candidate.read_bytes();candidate_sha=sha(candidate_bytes)
if candidate_sha!=producer['candidate_sha256']:raise ValueError('Actual producer assembly SHA mismatch')
layout_bytes=a.layout.read_bytes();layout=json.loads(layout_bytes)
spec=importlib.util.spec_from_file_location('startup_complete',Path(__file__).with_name('qol-startup-complete-probe.py'))
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)
expected={f'current-{language}-{flags}.bin' for language in ['english','chinese'] for flags in [1,2,3]}
rows=producer['exported_files']
if len(rows)!=6 or {r['name'] for r in rows}!=expected:raise ValueError('Expected exactly six independent enabled outputs')
fixtures={};results=[]
for row in rows:
 name=row['name'];raw=(a.images/name).read_bytes()
 if len(raw)!=row['bytes'] or sha(raw)!=row['sha256']:raise ValueError('Fixture identity mismatch '+name)
 fixtures[name]=raw
 r=m.run(a.images/name,layout,image_bytes=raw);r['scenario']='normal';results.append(r)
base='current-english-3.bin'
for failure in ['register-class','create-window']:
 r=m.run(a.images/base,layout,api_failure=failure,image_bytes=fixtures[base]);r['scenario']='actual-original-'+failure+'-failure';results.append(r)
for value in [0,0x7e57]:
 r=m.run(a.images/base,layout,force_result=value,image_bytes=fixtures[base]);r['scenario']='original-result-'+hex(value);results.append(r)
report={'passed':all(r['passed'] for r in results),'role':'qol-startup-paths','candidate_sha256':candidate_sha,
 'producer_report':str(a.producer_report),'producer_report_sha256':sha(producer_bytes),'producer_report_passed':producer['passed'],
 'producer_binding_scope':'Only exported byte length/SHA and actual producing assembly identity consumed; producer UI verdict remains separate.',
 'layout_sha256':sha(layout_bytes),'code_sha256':layout['code_sha256'],'data_sha256':layout['data_sha256'],
 'checks_count':sum(len(r['checks']) for r in results),'scenarios_count':len(results),'results':results,
 'scope':'Actual six independently enabled English/Chinese images through original window initializer, QOL initialization, and original caller cleanup/branch, with representative original failure/result boundaries. PE protections are enforced. Win32 APIs and unrelated resource routines are modeled; no game launched or deployed.'}
a.report.write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n')
print(json.dumps({k:report[k] for k in ['passed','checks_count','scenarios_count','candidate_sha256']},ensure_ascii=False))
for r in results:
 if not r['passed']:print(json.dumps({k:r[k] for k in ['path','scenario','checks','error','api_errors']},ensure_ascii=False))
sys.exit(0 if report['passed'] else 1)
