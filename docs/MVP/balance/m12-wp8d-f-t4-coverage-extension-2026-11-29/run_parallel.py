#!/usr/bin/env python3
"""Run the preregistered F-T4 horizon-coverage extension in parallel by seed."""
from __future__ import annotations

import concurrent.futures
import hashlib
import json
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path


ROOT = Path(__file__).resolve().parent
REPO = Path("/private/tmp/e5-a4a5-tuning-20261128")
PACK = Path("/private/tmp/e5-technical-diagnostics-20261128-r1/numeric-e5.pack")
HARNESS = REPO / "src/CivSim.Harness/bin/Release/net10.0/CivSim.Harness.dll"
SIM = HARNESS.with_name("CivSim.Sim.dll")
RUNNER = REPO / "docs/MVP/balance/tools/run_fief_land_long_horizon.py"
MANIFEST = ROOT / "manifest.json"
REGISTRATION = ROOT / "registration.json"
OUTPUT = Path("/private/tmp/e5-ft4-coverage-extension-20261129")


def sha(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main() -> int:
    reg = json.loads(REGISTRATION.read_text())
    manifest = json.loads(MANIFEST.read_text())
    expected_manifest = reg["run"]["manifestSha256"]
    if sha(MANIFEST) != expected_manifest:
        raise SystemExit("registered extension manifest SHA-256 mismatch")
    if sha(Path(__file__)) != reg["run"]["launcherSha256"]:
        raise SystemExit("registered extension launcher SHA-256 mismatch")
    if OUTPUT.exists():
        raise SystemExit(f"refusing existing output directory: {OUTPUT}")
    OUTPUT.mkdir(parents=True)
    (OUTPUT / "seeds").mkdir()
    started = datetime.now(timezone.utc).isoformat()
    row_groups: dict[int, list[dict]] = {}
    for row in manifest["runs"]:
        row_groups.setdefault(row["seed"], []).append(row)
    if len(row_groups) != 8 or any(len(rows) != 2 for rows in row_groups.values()):
        raise SystemExit("extension manifest must contain exactly eight two-arm seed pairs")
    (OUTPUT / "seed-manifests").mkdir()
    records = {str(seed): {"seed": seed, "status": "not_started"} for seed in sorted(row_groups)}
    summary_path = OUTPUT / "run-summary.json"

    def save(status: str) -> None:
        summary_path.write_text(json.dumps({
            "schema": "civsim.wp-e5-5-ft4-coverage-extension-run/v1",
            "status": status,
            "startedUtc": started,
            "updatedUtc": datetime.now(timezone.utc).isoformat(),
            "candidatePins": manifest["pins"],
            "manifestSha256": expected_manifest,
            "launcherSha256": sha(Path(__file__)),
            "workers": 4,
            "matches": list(records.values()),
        }, indent=2, sort_keys=True) + "\n")

    def run_seed(seed: int) -> dict:
        child_manifest = {key: value for key, value in manifest.items() if key != "runs"}
        child_manifest["runs"] = row_groups[seed]
        child_path = OUTPUT / "seed-manifests" / f"{seed}.json"
        child_path.write_text(json.dumps(child_manifest, indent=2, sort_keys=True) + "\n")
        child_output = OUTPUT / "seeds" / str(seed)
        child_output.parent.mkdir(parents=True, exist_ok=True)
        log_path = OUTPUT / f"{seed}.launcher.log"
        command = [sys.executable, str(RUNNER), "--repo", str(REPO), "--pack", str(PACK),
                   "--harness", str(HARNESS), "--sim", str(SIM), "--manifest", str(child_path),
                   "--manifest-sha256", sha(child_path), "--output", str(child_output)]
        with log_path.open("wb") as log:
            result = subprocess.run(command, cwd=REPO, stdout=log, stderr=subprocess.STDOUT, check=False)
        child_meta_path = child_output / "runner.json"
        child_meta = json.loads(child_meta_path.read_text()) if child_meta_path.is_file() else {}
        return {
            "seed": seed,
            "status": "complete" if result.returncode == 0 and child_meta.get("status") == "complete" else "failed",
            "exitCode": result.returncode,
            "childManifestSha256": sha(child_path),
            "runnerMetadataSha256": sha(child_meta_path) if child_meta_path.is_file() else None,
            "runnerMetadata": str(child_meta_path),
            "launcherLog": str(log_path),
            "runs": child_meta.get("runs", []),
        }

    save("running")
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        futures = {pool.submit(run_seed, seed): seed for seed in sorted(row_groups)}
        for future in concurrent.futures.as_completed(futures):
            seed = futures[future]
            records[str(seed)] = future.result()
            save("running")
    status = "complete" if all(row["status"] == "complete" for row in records.values()) else "failed"
    save(status)
    print(json.dumps({"status": status, "seeds": len(records), "output": str(OUTPUT)}, indent=2))
    return 0 if status == "complete" else 1


if __name__ == "__main__":
    raise SystemExit(main())
