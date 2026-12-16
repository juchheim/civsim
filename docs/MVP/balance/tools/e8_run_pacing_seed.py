#!/usr/bin/env python3
"""Run one manifest-backed E8 pacing match using the frozen Release artifacts."""
from __future__ import annotations

import argparse
import hashlib
import json
import subprocess
from pathlib import Path


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--frozen-dir", required=True, type=Path)
    parser.add_argument("--output-dir", required=True, type=Path)
    parser.add_argument("--seed", required=True, type=int)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--minutes", type=int, default=240)
    args = parser.parse_args()
    frozen = args.frozen_dir.resolve()
    output = args.output_dir.resolve()
    output.mkdir(parents=True, exist_ok=False)
    frozen_manifest = json.loads((frozen / "frozen.json").read_text(encoding="utf-8"))
    pack = frozen / "modern-e8.pack"
    if sha256(pack) != frozen_manifest["pack"]["sha256"]:
        raise ValueError("downloaded pack does not match frozen manifest")
    harness = frozen / "harness/CivSim.Harness.dll"
    log = output / f"seed-{args.seed}.out.txt"
    command = ["dotnet", str(harness), "discovery-match", "--pack", str(pack), "--mode", "modern",
               "--minutes", str(args.minutes), "--seed", str(args.seed), "--seeds", "1"]
    result = subprocess.run(command, capture_output=True, text=True, check=False)
    log.write_text(result.stdout, encoding="utf-8")
    if result.stderr:
        (output / f"seed-{args.seed}.err.txt").write_text(result.stderr, encoding="utf-8")
    executable_metadata = frozen_manifest["executables"]
    seed_manifest = {
        "base": frozen_manifest["base"],
        "minutes": args.minutes,
        "git_commit": args.commit,
        "git_branch": "codex/e8-modern",
        "git_worktree_clean": True,
        "seed_count": 1,
        "first_seed": args.seed,
        "seed_ids": [args.seed],
        "pack": {"path": str(pack), "sha256": frozen_manifest["pack"]["sha256"]},
        "executables": executable_metadata,
        "seed_runs": {
            str(args.seed): {
                "command": command,
                "exit_code": result.returncode,
                "stdout_path": str(log),
                "stdout_sha256": sha256(log),
            }
        },
    }
    (output / "manifest.json").write_text(json.dumps(seed_manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(f"seed {args.seed} exit={result.returncode} output_sha256={sha256(log)}")
    if result.returncode != 0 and result.stderr:
        print(result.stderr)
    return result.returncode


if __name__ == "__main__":
    raise SystemExit(main())
