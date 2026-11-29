#!/usr/bin/env python3
"""Parallel execution-only continuation of the registered F-T4 fallback pairs."""
from __future__ import annotations
import concurrent.futures, hashlib, json, subprocess, sys
from datetime import datetime, timezone
from pathlib import Path
ROOT=Path(__file__).resolve().parent
REPO=Path("/private/tmp/e5-a4a5-tuning-20261128")
PACK=Path("/private/tmp/e5-technical-diagnostics-20261128-r1/numeric-e5.pack")
HARNESS=REPO/"src/CivSim.Harness/bin/Release/net10.0/CivSim.Harness.dll"
SIM=HARNESS.with_name("CivSim.Sim.dll")
RUNNER=REPO/"docs/MVP/balance/tools/run_fief_land_long_horizon.py"
MANIFEST=ROOT/"manifest.json"
REGISTRATION=ROOT/"registration.json"
OUTPUT=Path("/private/tmp/e5-ft4-fallback-parallel-20261129")
def sha(path:Path)->str:
    return hashlib.sha256(path.read_bytes()).hexdigest()
def main()->int:
    reg=json.loads(REGISTRATION.read_text())
    manifest=json.loads(MANIFEST.read_text())
    if sha(MANIFEST)!=reg["manifestSha256"]: raise SystemExit("registered manifest SHA-256 mismatch")
    if sha(Path(__file__))!=reg["launcherSha256"]: raise SystemExit("registered launcher SHA-256 mismatch")
    if OUTPUT.exists(): raise SystemExit(f"refusing existing output directory: {OUTPUT}")
    groups={}
    for row in manifest["runs"]: groups.setdefault(row["seed"],[]).append(row)
    if len(groups)!=6 or any(len(rows)!=2 for rows in groups.values()): raise SystemExit("expected six paired fallback seeds")
    OUTPUT.mkdir(parents=True); (OUTPUT/"seeds").mkdir(); (OUTPUT/"seed-manifests").mkdir()
    records={str(s):{"seed":s,"status":"not_started"} for s in sorted(groups)}
    summary=OUTPUT/"run-summary.json"
    def save(status):
        summary.write_text(json.dumps({"schema":"civsim.wp-e5-5-ft4-fallback-parallel-run/v1","status":status,
          "startedUtc":started,"updatedUtc":datetime.now(timezone.utc).isoformat(),"manifestSha256":reg["manifestSha256"],
          "launcherSha256":sha(Path(__file__)),"candidatePins":manifest["pins"],"workers":4,"matches":list(records.values())},
          indent=2,sort_keys=True)+"\n")
    def run_seed(seed):
        child={k:v for k,v in manifest.items() if k!="runs"}; child["runs"]=groups[seed]
        child_path=OUTPUT/"seed-manifests"/f"{seed}.json"; child_path.write_text(json.dumps(child,indent=2,sort_keys=True)+"\n")
        out=OUTPUT/"seeds"/str(seed); log=OUTPUT/f"{seed}.launcher.log"
        cmd=[sys.executable,str(RUNNER),"--repo",str(REPO),"--pack",str(PACK),"--harness",str(HARNESS),"--sim",str(SIM),
             "--manifest",str(child_path),"--manifest-sha256",sha(child_path),"--output",str(out)]
        with log.open("wb") as handle: result=subprocess.run(cmd,cwd=REPO,stdout=handle,stderr=subprocess.STDOUT,check=False)
        meta=out/"runner.json"; data=json.loads(meta.read_text()) if meta.is_file() else {}
        return {"seed":seed,"status":"complete" if result.returncode==0 and data.get("status")=="complete" else "failed",
                "exitCode":result.returncode,"childManifestSha256":sha(child_path),"runnerMetadataSha256":sha(meta) if meta.is_file() else None,
                "runnerMetadata":str(meta),"launcherLog":str(log),"runs":data.get("runs",[])}
    started=datetime.now(timezone.utc).isoformat(); save("running")
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        futures={pool.submit(run_seed,s):s for s in sorted(groups)}
        for future in concurrent.futures.as_completed(futures):
            s=futures[future]; records[str(s)]=future.result(); save("running")
    status="complete" if all(x["status"]=="complete" for x in records.values()) else "failed"; save(status)
    print(json.dumps({"status":status,"seeds":len(records),"output":str(OUTPUT)},indent=2))
    return 0 if status=="complete" else 1
if __name__=="__main__": raise SystemExit(main())
