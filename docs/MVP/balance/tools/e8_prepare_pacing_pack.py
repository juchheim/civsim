#!/usr/bin/env python3
"""Build the frozen, base-70,000 all-numeric E8 pack for the pacing workflow."""
from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import os
import shutil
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
    parser.add_argument("--repo-root", required=True, type=Path)
    parser.add_argument("--output-dir", required=True, type=Path)
    parser.add_argument("--base", type=int, default=70_000)
    args = parser.parse_args()
    root = args.repo_root.resolve()
    output = args.output_dir.resolve()
    output.mkdir(parents=True, exist_ok=False)
    content = output / "content"
    shutil.copytree(root / "content", content)

    sweep_path = root / "docs/MVP/balance/tools/e8_sweep.py"
    spec = importlib.util.spec_from_file_location("e8_sweep", sweep_path)
    if spec is None or spec.loader is None:
        raise RuntimeError("could not load e8_sweep.py")
    sweep = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(sweep)
    _, original_base = sweep.prepare_scratch_content(content, args.base)

    pack = output / "modern-e8.pack"
    subprocess.run(
        ["dotnet", "run", "--project", str(root / "src/CivSim.Cli"), "-c", "Release", "--no-build", "--",
         "build-pack-e8-scratch", "--content", str(content), "--out", str(pack)],
        check=True, cwd=root,
    )
    harness_dir = root / "src/CivSim.Harness/bin/Release/net10.0"
    harness_copy = output / "harness"
    shutil.copytree(harness_dir, harness_copy)
    simulation = harness_copy / "CivSim.Sim.dll"
    harness = harness_copy / "CivSim.Harness.dll"
    cli = root / "src/CivSim.Cli/bin/Release/net10.0/civsim.dll"
    manifest = {
        "base": args.base,
        "live_base_before_scratch_scaling": original_base,
        "pack": {"path": "modern-e8.pack", "sha256": sha256(pack)},
        "executables": {
            "harness": {"path": "harness/CivSim.Harness.dll", "sha256": sha256(harness)},
            "simulation": {"path": "harness/CivSim.Sim.dll", "sha256": sha256(simulation)},
            "cli": {"path": "civsim.dll", "sha256": sha256(cli)},
        },
    }
    (output / "frozen.json").write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    if output_file := os.environ.get("GITHUB_OUTPUT"):
        with Path(output_file).open("a", encoding="utf-8") as stream:
            stream.write(f"pack_sha256={manifest['pack']['sha256']}\n")
    print(f"base={args.base} original_base={original_base} pack_sha256={manifest['pack']['sha256']}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
