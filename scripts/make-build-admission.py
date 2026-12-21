"""Read actual test reports and bind their verified scopes to the final inputs."""
from __future__ import annotations
import argparse
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
BASE = Path("dist/ZeusTools/0.1-beta")
TASK = ROOT / "ZeusTools/.scratch/unified-v1"

def load(relative):
    raw = (ROOT / relative).read_bytes()
    return json.loads(raw.decode("utf-8-sig")), {"path": str(relative), "bytes": len(raw), "sha256": hashlib.sha256(raw).hexdigest()}

def current_input(row):
    raw = (ROOT / row["path"]).read_bytes()
    return dict(path=row["path"], bytes=len(raw), sha256=hashlib.sha256(raw).hexdigest())

def name_only(task_name):
    if not task_name or any(c not in "abcdefghijklmnopqrstuvwxyz0123456789-" for c in task_name):
        raise ValueError("Invalid naming task")
    relative_task = Path("ZeusTools/.scratch") / task_name
    task = ROOT / relative_task
    baseline, baseline_record = load(relative_task / "name-baseline.json")
    prior, prior_record = load(relative_task / "prior-build-admission.json")
    if prior_record["sha256"] != baseline["prior_admission_sha256"] or prior.get("passed") is not True:
        raise ValueError("Prior admitted product identity differs")
    candidate = BASE / baseline.get("candidate_subdirectory", "name-wanneng")
    latest, latest_record = load(candidate / "dev/build-manifest.json")
    if latest["product"] != baseline["new_product"]:
        raise ValueError("Development product name differs")
    inputs = [current_input(row) for row in latest["inputs"]]
    if inputs != latest["inputs"]:
        raise ValueError("Product inputs changed after the name/UI check")
    previous = {row["path"]: row for row in prior["inputs"]}
    current = {row["path"]: row for row in inputs}
    approved = {row["path"]: row for row in baseline["changes"]}
    required = {"ZeusTools/src/ZeusTools/" + name for name in ("AssemblyInfo.cs", "MainForm.cs", "Program.cs")}
    if set(current) != set(previous) or set(approved) != required:
        raise ValueError("Name-only input set differs")
    changed = {path for path in current if current[path] != previous[path]}
    if changed != required:
        raise ValueError(("Unapproved product changes", changed))
    for path, row in approved.items():
        raw = (ROOT / row["before_path"]).read_bytes()
        digest = hashlib.sha256(raw).hexdigest()
        if digest != row["before_sha256"] or digest != previous[path]["sha256"]:
            raise ValueError((path, "original source does not bind prior admission"))
        expected = raw.decode("utf-8")
        for old, new in baseline.get("literal_replacements", [["宙斯与波塞冬整合工具0.1-beta", "万能工具0.1-beta"], ["整合工具", "万能工具"]]):
            expected = expected.replace(old, new)
        expected = expected.encode("utf-8")
        if (ROOT / path).read_bytes() != expected or hashlib.sha256(expected).hexdigest() != row["after_sha256"]:
            raise ValueError((path, "change exceeds literal product naming"))
    reports = []
    for source in prior["reports"]:
        if source["role"] == "ui":
            relative = candidate / "dev/ui-check.txt"
            raw = (ROOT / relative).read_bytes()
            if raw.decode("utf-8-sig").strip() != "PASS 34 hidden UI checks":
                raise ValueError("Named candidate UI did not pass")
            reports.append(dict(path=str(relative), bytes=len(raw), sha256=hashlib.sha256(raw).hexdigest(), role="ui", kind="ui-text"))
            continue
        report, record = load(Path(source["path"]))
        if record["bytes"] != source["bytes"] or record["sha256"] != source["sha256"] or report.get("passed") is not True or report.get("failed", 0):
            raise ValueError((source["role"], "actual prior evidence differs or failed"))
        reports.append(source)
    if sorted(row["role"] for row in reports) != sorted(("core", "catalog", "installer", "modifier", "payload", "ui")):
        raise ValueError("Name-only evidence roles are incomplete")
    result = dict(passed=True, product_version="0.1-beta", inputs=inputs, reports=reports,
                  latest_development_sha256=latest["executable_sha256"], latest_build_manifest=latest_record,
                  prior_admission=prior_record, name_only_baseline=baseline_record,
                  changed_inputs=sorted(changed), unchanged_inputs=len(inputs)-len(changed),
                  scope="Only approved product-name literals changed; prior functional/recovery evidence reused; named hidden UI checked; game remains manual")
    destination = task / "build-admission.json"
    destination.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(dict(passed=True, product_inputs=len(inputs), unchanged_inputs=result["unchanged_inputs"], name_only_inputs=len(changed), actual_reports=len(reports))))

def main():
    latest, latest_record = load(BASE / "dev-layers-r4/build-manifest.json")
    inputs = [current_input(row) for row in latest["inputs"]]
    if inputs != latest["inputs"]:
        raise ValueError("Product inputs changed after the final affected-scope checks")
    current = {row["path"]: row for row in inputs}
    descriptions = [
        ("core", "dev-layers-r4", "core-check.json"),
        ("catalog", "dev-layers-r4", "catalog-full.json"),
        ("payload", "dev-integration", "payload-check.json"),
        ("installer", "dev-layers-r4", "installer-check.json"),
        ("modifier", "dev-layers-r4", "modifier-check.json"),
        ("ui", "dev-layers-r4", "ui-check.txt"),
    ]
    changes_outside_resource_codec = {
        "ZeusTools/src/ZeusTools/EntityCapacityCompatibility.cs",
        "ZeusTools/src/ZeusTools/ExecutablePatchService.cs",
        "ZeusTools/src/ZeusTools/UnifiedInstallerService.cs",
        "ZeusTools/src/ZeusTools/UnifiedInstallationTransaction.cs",
        "ZeusTools/src/ZeusTools/GameVersionIdentity.cs",
        "ZeusTools/src/ZeusTools.Native/MarketStockRuntime.c",
    }
    reports = []
    reuse = []
    for role, folder, filename in descriptions:
        build, build_record = load(BASE / folder / "build-manifest.json")
        previous = {row["path"]: row for row in build["inputs"]}
        newly_tracked = set(current) - set(previous)
        if set(previous) - set(current) or (newly_tracked and
                (role != "payload" or newly_tracked != {"ZeusTools/src/ZeusTools.Native/MarketStockRuntime.c"})):
            raise ValueError((role, "build input sets differ"))
        changed = {key for key in current if current[key] != previous.get(key)}
        if changed and (role != "payload" or not changed <= changes_outside_resource_codec):
            raise ValueError((role, "unverified dependency changes", changed))
        relative = BASE / folder / filename
        raw = (ROOT / relative).read_bytes()
        record = dict(path=str(relative), bytes=len(raw), sha256=hashlib.sha256(raw).hexdigest(),
                      role=role, kind="ui-text" if role == "ui" else "json")
        if role == "ui":
            if raw.decode("utf-8-sig").strip() != "PASS 34 hidden UI checks":
                raise ValueError("UI did not pass")
        else:
            report = json.loads(raw.decode("utf-8-sig"))
            if report.get("passed") is not True or report.get("failed", 0) != 0:
                raise ValueError((role, "actual report failed"))
            actual = report.get("actual_candidate_sha256", report.get("candidate_sha256", report.get("assembly_sha256")))
            if actual != build["executable_sha256"]:
                raise ValueError((role, "test did not bind the build candidate"))
        reports.append(record)
        reuse.append(dict(role=role, source_build=build_record, source_candidate_sha256=build["executable_sha256"],
            unchanged_scope=not changed, changed_outside_tested_scope=sorted(changed),
            newly_tracked_build_inputs=sorted(newly_tracked),
            reason="Resource codec, embedded data, identity constants and their dependencies are unchanged; only executable planning, inbound identity and file transactions changed and were checked on the latest candidate" if changed else "All product inputs match the tested candidate"))
    result = dict(passed=True, product_version="0.1-beta", inputs=inputs, reports=reports,
                  latest_development_sha256=latest["executable_sha256"], latest_build_manifest=latest_record,
                  evidence_reuse=reuse, scope="Offline integration and Windows compilation; visible UI, game and save/reload remain manual")
    destination = TASK / "build-admission.json"
    destination.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(dict(passed=True, product_inputs=len(inputs), actual_reports=len(reports), latest_candidate_sha256=latest["executable_sha256"])))

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--name-only", action="store_true")
    parser.add_argument("--name-task", default="name-wanneng")
    args = parser.parse_args()
    name_only(args.name_task) if args.name_only else main()
