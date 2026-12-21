"""Bind phase-one changes to actual scoped results and unchanged recipe evidence."""
from pathlib import Path
import hashlib,json
ROOT=Path(__file__).resolve().parents[2]
BASE=Path('dist/ZeusTools/0.1-beta/optimization-phase1')
TASK=Path('ZeusTools/.scratch/optimization-phase1')
ALLOWED_SOURCE={
 'UnifiedInstallerService.cs','UnifiedInstallationModels.cs','UnifiedExecutableCore.cs',
 'MainForm.cs','TargetInitialization.cs','UiOperationRunner.cs','ModelBatchEditorForm.cs','PlayerProfileManagementForm.cs',
 'UnifiedPayload.cs','UnifiedPayloadIdentity.Generated.cs','EmbeddedApplicationData.cs','EntityCapacityCompatibility.cs',
 'CompressedTextResources.cs','CompressedTextIdentity.Generated.cs','UnifiedPayloadDelta.cs',
}
def read(path):
 raw=(ROOT/path).read_bytes();return raw,dict(path=str(path),bytes=len(raw),sha256=hashlib.sha256(raw).hexdigest())
def load(path):
 raw,row=read(path);return json.loads(raw.decode('utf-8-sig')),row
def report(path,candidate=None):
 d,r=load(path)
 if d.get('passed') is not True or d.get('failed',0):raise ValueError(('failed evidence',path))
 if candidate is not None:
  actual=d.get('actual_candidate_sha256',d.get('candidate_sha256',d.get('assembly_sha256')))
  if actual!=candidate:raise ValueError(('candidate mismatch',path,actual,candidate))
 return d,r

def main():
 baseline,_=load(TASK/'baseline.json');prior,prior_row=load(Path('ZeusTools/.scratch/handoff-audit/build-admission.json'))
 if prior['inputs']!=baseline['product_inputs'] or prior_row['sha256']!=baseline['admission_sha256']:raise ValueError('Frozen baseline differs')
 build,build_row=load(BASE/'dev/build-manifest.json');candidate=build['executable_sha256'];inputs=build['inputs']
 before={x['path']:x for x in baseline['product_inputs']};current={x['path']:x for x in inputs}
 if len(current)!=len(inputs):raise ValueError('Duplicate build input')
 changes=[]
 for row in inputs:
  _,actual=read(Path(row['path']))
  if actual!=row:raise ValueError(('Product changed after tests',row['path']))
  if before.get(row['path'])!=row:changes.append(row['path'])
 # The entire pre-change source set is protected except the reviewed five seams.
 for old in baseline['source_snapshot']:
  path=old['path']
  if not path.startswith('ZeusTools/src/'):continue
  _,actual=read(Path(path))
  if actual!=old and Path(path).name not in ALLOWED_SOURCE:raise ValueError(('Unreviewed source change',path))
 for path in current:
  if path.startswith('ZeusTools/src/') and path not in before and Path(path).name not in ALLOWED_SOURCE:raise ValueError(('Unreviewed new source',path))
 for old in baseline['product_inputs']:
  if old['path'].startswith('ZeusTools/assets/'):
   _,actual=read(Path(old['path']))
   if actual!=old:raise ValueError(('Raw resource baseline changed',old['path']))
 reports=[];reuse=[]
 old=next(r for r in prior['reports'] if r['role']=='catalog')
 _,actual=report(Path(old['path']))
 if any(old[k]!=actual[k] for k in actual):raise ValueError('Frozen catalog evidence changed')
 reports.append(old);reuse.append(dict(role='catalog',source=old,reason='All executable recipes and raw source assets are unchanged. New compiled payload/JSON reader is separately checked against all frozen object and text identities; six real core cases exercise composition and T226 migration.'))
 members_by_role={
  'core':['core-check.json'],
  'payload':['payload-optimization-check.json'],
  'installer':['preview-optimization-check.json','installer-check.json','handoff-service-check.json'],
  'modifier':['modifier-check.json'],
  'ui':['ui-optimization-check.json','handoff-ui-check.json','handoff-ui-restore-check.json'],
 }
 for role,names in members_by_role.items():
  members=[]
  for name in names:
   actual_report,r=report(BASE/'dev'/name,candidate)
   if role=='payload' and actual_report.get('schema1_manifest_sha256')!=before['dist/ZeusTools/0.1-beta/payload/unified-payload.json']['sha256']:raise ValueError('Payload reference is not frozen baseline')
   members.append(r)
  if role=='ui':
   raw,r=read(BASE/'dev/ui-check.txt')
   if raw.decode('utf-8-sig').strip()!='PASS 34 hidden UI checks':raise ValueError('Existing hidden UI failed')
   members.append(r)
  dest=BASE/(role+'-evidence.json')
  (ROOT/dest).write_text(json.dumps(dict(passed=True,failed=0,candidate_sha256=candidate,members=members,scope='Actual compiled phase-one candidate; hidden/offline checks only'),ensure_ascii=False,indent=2)+'\n')
  _,r=read(dest);r.update(role=role,kind='json');reports.append(r)
 review,_=load(TASK/'review-inputs.json')
 if review.get('passed') is not True or review.get('inputs')!=inputs or review.get('candidate_sha256')!=candidate:raise ValueError('Review is not bound to these inputs/candidate')
 result=dict(passed=True,product_version='0.1-beta',inputs=inputs,reports=reports,latest_development_sha256=candidate,latest_build_manifest=build_row,prior_admission=prior_row,changed_or_new_inputs=changes,removed_inputs=sorted(set(before)-set(current)),evidence_reuse=reuse,scope='Phase-one lossless storage and preview/UI optimizations; commit/recovery and recipes retained')
 (ROOT/TASK/'build-admission.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n')
 print(json.dumps(dict(passed=True,product_inputs=len(inputs),changed_or_new=len(changes),candidate=candidate)))
if __name__=='__main__':main()
