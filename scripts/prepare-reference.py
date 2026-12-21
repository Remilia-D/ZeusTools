"""Freeze existing Python implementation results for offline C# comparison."""
from __future__ import annotations
import argparse
import hashlib
import json
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "ZeusTools/reference/localization"))
from installer.payload import Payload, RESOLUTIONS

def sha(raw):
    return hashlib.sha256(raw).hexdigest()

def target(chinese=True, resolution="1920x1080", animation=True, uncapped=True,
           entity=False, adventure=True, freeze=True):
    return dict(Chinese=chinese, Resolution=resolution, Animation=animation, DDraw=False,
                Uncapped=uncapped, EntityCapacity=entity, CustomAdventure=adventure, AnimationFreeze=freeze)

def main():
    parser = argparse.ArgumentParser(); parser.add_argument("--full", action="store_true")
    args = parser.parse_args()
    out = ROOT / "dist/ZeusTools/0.1-beta/offline-inputs"; out.mkdir(parents=True, exist_ok=True)
    payload = Payload.load(ROOT / "ZeusTools/reference/localization/installer_payload")
    raw = (ROOT / "Zeus and Poseidon GOG/Zeus.exe").read_bytes()
    if sha(raw) != "382bcd286192a06eb8fdc45f5c37390a19999f5db9c940c3ce2dfcd775e90a57":
        raise ValueError("original game identity changed")
    actual = (ROOT / "dist/双向兼容修复-T226-修改1.0-汉化1.7/inputs/actual-existing.exe.bin").read_bytes()
    if sha(actual) != "7346964df1d168009ffa99b21b2ca9da1ffbce732572177db30f61c94c697a78":
        raise ValueError("T226 actual input identity changed")
    inputs = {"gog.exe.bin": raw, "actual-t226.exe.bin": actual}
    for name, data in inputs.items(): (out / name).write_bytes(data)
    definitions = [
        ("source-identity", "gog.exe.bin", target(False,None,False,False,False,False,False)),
        ("localization-only", "gog.exe.bin", target(True,"1920x1080",False,False,False,False,False)),
        ("localization-addons", "gog.exe.bin", target()),
        ("actual-migrate-v2", "actual-t226.exe.bin", target(True,"1680x1050",True,True,True,True,False)),
        ("actual-switch-english", "actual-t226.exe.bin", target(False,"1920x1080",False,False,True,False,False)),
        ("actual-full4k", "actual-t226.exe.bin", target(True,"3840x2160",True,True,True,True,True)),
    ]
    if args.full:
        for ch in (False, True):
            for res in (None, *RESOLUTIONS):
                for anim in (False, True):
                    definitions.append((f"current-{ch}-{res}-{anim}","gog.exe.bin",target(ch,res,anim,False,False,False,False)))
        for field in ("Chinese","Animation","Uncapped","EntityCapacity","CustomAdventure","AnimationFreeze"):
            for enabled in (False,True):
                value=target(True,"1680x1050",True,True,True,True,True);value[field]=enabled
                definitions.append((f"actual-{field}-{enabled}","actual-t226.exe.bin",value))
        for res in (None,*RESOLUTIONS):
            definitions.append(("actual-resolution-"+str(res),"actual-t226.exe.bin",target(True,res,True,True,True,True,True)))
    cases=[]
    for name, source, desired in definitions:
        result,conflicts=payload.render_exe(inputs[source], desired["Chinese"],desired["Resolution"],desired["Animation"],
            uncapped=desired["Uncapped"],entity_capacity=desired["EntityCapacity"],
            custom_adventure=desired["CustomAdventure"],animation_freeze=desired["AnimationFreeze"])
        if conflicts:raise ValueError((name,conflicts))
        state=payload.classify_exe(result)
        if state.kind == "unknown":raise ValueError((name,state.message))
        cases.append(dict(name=name,input=source,target=desired,expected_sha256=sha(result),
            expected_features={key:value for key,value in (state.tweaker_features or {}).items() if value != "original"}))
        print(name,sha(result),flush=True)
    report=dict(schema=1,source="current T226 Python renderer, fixed resource inputs; build-time oracle only",
                inputs={name:dict(bytes=len(data),sha256=sha(data)) for name,data in inputs.items()},cases=cases)
    (out/"expectations.json").write_text(json.dumps(report,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
    print("reference_cases",len(cases),flush=True)

if __name__=="__main__":main()
