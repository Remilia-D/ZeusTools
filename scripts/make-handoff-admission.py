"""Admit the handoff fixes from actual scoped reports and unchanged baseline inputs."""
from pathlib import Path
import hashlib,json
ROOT=Path(__file__).resolve().parents[2]
BASE=Path('dist/ZeusTools/0.1-beta/handoff-audit')
TASK=Path('ZeusTools/.scratch/handoff-audit')
def read(path):
 raw=(ROOT/path).read_bytes();return raw,dict(path=str(path),bytes=len(raw),sha256=hashlib.sha256(raw).hexdigest())
def load(path):
 raw,row=read(path);return json.loads(raw.decode('utf-8-sig')),row
def checked_report(path,candidate):
 d,r=load(path)
 if d.get('passed') is not True or d.get('failed',0):raise ValueError(('failed evidence',path))
 actual=d.get('actual_candidate_sha256',d.get('candidate_sha256',d.get('assembly_sha256')))
 if actual!=candidate:raise ValueError(('candidate mismatch',path,actual,candidate))
 return d,r

def main():
 baseline,_=load(TASK/'baseline.json'); prior,prior_row=load(Path('ZeusTools/.scratch/name-full/build-admission.json'))
 latest,latest_row=load(BASE/'dev/build-manifest.json'); candidate=latest['executable_sha256']
 before={x['path']:x for x in baseline['inputs']};inputs=latest['inputs'];current={x['path']:x for x in inputs}
 if set(before)!=set(current) or prior['inputs']!=baseline['inputs']:raise ValueError('baseline input set mismatch')
 changed={p for p in before if current[p]!=before[p]}
 allowed={'ZeusTools/src/ZeusTools/'+n for n in ['UnifiedInstallerService.cs','UnifiedInstallationModels.cs','UnifiedLocalizationPage.cs','UnifiedInstallationTransaction.cs']}
 if not changed or not changed<=allowed:raise ValueError(('unreviewed product change',changed))
 for row in inputs:
  _,actual=read(Path(row['path']))
  if actual!=row:raise ValueError(('product changed after tests',row['path']))
 reports=[];reuse=[]
 for source in prior['reports']:
  role=source['role']
  if role not in ('core','catalog','payload'):continue
  d,r=load(Path(source['path']))
  if any(r[k]!=source[k] for k in r) or d.get('passed') is not True or d.get('failed',0):raise ValueError(('baseline report differs',role))
  reports.append(source);reuse.append(dict(role=role,source=source,reason='Only installer metadata/default UI and durable file commits changed. Executable recipes, strict identity, binary composer and all embedded resource inputs are SHA identical to the admitted baseline.'))
 supplement=[]
 for role,names in [('installer',['installer-check.json','handoff-service-check.json','handoff-cas-check.json']),('modifier',['modifier-check.json']),('ui',['handoff-ui-check.json','handoff-ui-restore-check.json'])]:
  members=[];checks=0
  for name in names:
   d,r=checked_report(BASE/'dev'/name,candidate);members.append(r);supplement.append(r)
   value=d.get('checks',d.get('assertions',[]));checks+=len(value) if isinstance(value,list) else int(value or 0)
  if role=='ui':
   raw,r=read(BASE/'dev/ui-check.txt')
   if raw.decode('utf-8-sig').strip()!='PASS 34 hidden UI checks':raise ValueError('existing hidden UI checks failed')
   members.append(r);checks+=34
  composite=dict(passed=True,failed=0,candidate_sha256=candidate,members=members,checks=checks,scope='Actual affected services and hidden controls; game and visible UI remain manual')
  dest=BASE/(role+'-evidence.json');(ROOT/dest).write_text(json.dumps(composite,ensure_ascii=False,indent=2)+'\n')
  _,record=read(dest);record.update(role=role,kind='json');reports.append(record)
 result=dict(passed=True,product_version='0.1-beta',inputs=inputs,reports=reports,latest_development_sha256=candidate,latest_build_manifest=latest_row,prior_admission=prior_row,changed_inputs=sorted(changed),unchanged_inputs=len(inputs)-len(changed),evidence_reuse=reuse,supplementary_reports=supplement,scope='Handoff audit fixes; unchanged core/catalog/resources reused by exact input SHA; affected defaults, file commits and recovery verified')
 (ROOT/TASK/'build-admission.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n')
 print(json.dumps(dict(passed=True,changed_inputs=len(changed),unchanged_inputs=len(inputs)-len(changed),actual_reports=len(reports),candidate=candidate)))
if __name__=='__main__':main()
