#!/usr/bin/env python3
"""Scratch-only Modern KEY-8 to KEY-9 pacing sweep.

Usage: python3 docs/MVP/balance/tools/e8_sweep.py BASE FIRST_SEED SEEDS MINUTES SCRATCH_ROOT

Copies content into a new scratch directory, promotes the 65 E8 projects and KEY-9 only in that copy, scales explicit late E8 costs with BASE,
builds a scratch pack, and runs stock-AI Modern matches. The live content and pack are untouched. Unfinished KEY-9 seats are reported, never imputed.
Each seed is isolated: a failed match is recorded and later seeds still run, while the command exits nonzero after reporting the sweep. Build the CLI and harness in Release first (dotnet build CivSim.slnx -c Release).
The scratch directory includes manifest.json with source, executable, pack, environment, seed, command, and per-seed output hashes.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import re
import shutil
import statistics
import subprocess
from datetime import datetime, timezone
from pathlib import Path


ROOT = Path(__file__).resolve().parents[4]
ERAS_RELATIVE = Path("registries") / "eras.yaml"
CATALOG_RELATIVE = Path("catalog")
PROJECT_BLOCKS = re.compile(r"(\n(?=  - id: ))")
ERA_BASE = re.compile(r"\{id:\s*8,\s*name:\s*Modern,\s*base_cost:\s*(\d+)")
ERA_LINE = re.compile(r"(\{id:\s*8,\s*name:\s*Modern,\s*base_cost:\s*)\d+")
PROJECT_ID = re.compile(r"^  - id:\s*([^\n]+)", re.MULTILINE)
PROJECT_ERA = re.compile(r"\n    era:\s*8\s*(?:\n|$)")
PROJECT_COST = re.compile(r"(\n    cost:\s*)(\d+)")
PROJECT_STATUS = re.compile(r"(\n    status:\s*)draft\b")


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def write_manifest(path: Path, manifest: dict) -> None:
    path.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def prepare_scratch_content(content_root: Path, base: int) -> tuple[Path, int]:
    eras_path = content_root / ERAS_RELATIVE
    eras_text = eras_path.read_text(encoding="utf-8")
    current_match = ERA_BASE.search(eras_text)
    if current_match is None:
        raise ValueError("could not read Modern base_cost from eras.yaml")
    current_base = int(current_match.group(1))
    eras_text, replacements = ERA_LINE.subn(rf"\g<1>{base}", eras_text, count=1)
    if replacements != 1:
        raise ValueError("could not replace Modern base_cost")
    eras_path.write_text(eras_text, encoding="utf-8")

    scale = base / current_base
    promoted_ids: set[str] = set()
    for catalog_path in sorted((content_root / CATALOG_RELATIVE).glob("*.yaml")):
        text = catalog_path.read_text(encoding="utf-8")
        parts = PROJECT_BLOCKS.split(text)
        output: list[str] = []
        for block in parts:
            if not PROJECT_ERA.search(block):
                output.append(block)
                continue
            project_match = PROJECT_ID.search(block)
            if project_match is None:
                raise ValueError(f"E8 project without an ID in {catalog_path}")
            project_id = project_match.group(1).strip()
            promoted_ids.add(project_id)
            if "cost_reason:" in block:
                block, cost_changes = PROJECT_COST.subn(
                    lambda match: match.group(1) + str(int(math.floor(int(match.group(2)) * scale + 0.5))),
                    block,
                    count=1,
                )
                if cost_changes != 1:
                    raise ValueError(f"late E8 project {project_id} has no explicit cost")
            block, status_changes = PROJECT_STATUS.subn(r"\g<1>numeric", block, count=1)
            if status_changes != 1:
                raise ValueError(f"E8 project {project_id} is not draft in the scratch source")
            output.append(block)
        catalog_path.write_text("".join(output), encoding="utf-8")

    if len(promoted_ids) != 66 or "KEY-9" not in promoted_ids:
        raise ValueError(f"expected 65 E8 projects and KEY-9, found {len(promoted_ids)}: {sorted(promoted_ids)}")
    return content_root, current_base


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base", type=int)
    parser.add_argument("first_seed", type=int)
    parser.add_argument("seeds", type=int)
    parser.add_argument("minutes", type=int)
    parser.add_argument("scratch_root", type=Path)
    args = parser.parse_args()
    if min(args.base, args.first_seed, args.seeds, args.minutes) <= 0:
        parser.error("base, first_seed, seeds, and minutes must be positive")

    scratch_root = args.scratch_root.resolve()
    scratch_root.mkdir(parents=True, exist_ok=True)
    scratch = scratch_root / f"e8-base-{args.base}-seed-{args.first_seed}-n{args.seeds}"
    scratch.mkdir(exist_ok=False)
    content_root = scratch / "content"
    shutil.copytree(ROOT / "content", content_root)
    _, old_base = prepare_scratch_content(content_root, args.base)

    env = os.environ.copy()
    env.setdefault("DOTNET_ROOT", "/opt/homebrew/opt/dotnet/libexec")
    pack = scratch / "modern-e8.pack"
    subprocess.run(
        ["dotnet", "run", "--project", str(ROOT / "src/CivSim.Cli"), "-c", "Release", "--no-build", "--",
         "build-pack-e8-scratch", "--content", str(content_root), "--out", str(pack)],
        check=True, env=env, cwd=ROOT, stdout=subprocess.DEVNULL,
    )
    harness_dir = ROOT / "src/CivSim.Harness" / "bin" / "Release" / "net10.0"
    cli_dir = ROOT / "src/CivSim.Cli" / "bin" / "Release" / "net10.0"
    git_commit = subprocess.run(
        ["git", "rev-parse", "HEAD"], check=True, cwd=ROOT, capture_output=True, text=True,
    ).stdout.strip()
    git_branch = subprocess.run(
        ["git", "branch", "--show-current"], check=True, cwd=ROOT, capture_output=True, text=True,
    ).stdout.strip()
    git_status = subprocess.run(
        ["git", "status", "--porcelain"], check=True, cwd=ROOT, capture_output=True, text=True,
    ).stdout
    manifest = {
        "started_utc": datetime.now(timezone.utc).isoformat(),
        "git_commit": git_commit,
        "git_branch": git_branch,
        "git_worktree_clean": not git_status.strip(),
        "git_status_porcelain": git_status,
        "sweep_script": {"path": str(Path(__file__).resolve()), "sha256": sha256_file(Path(__file__).resolve())},
        "base": args.base,
        "live_base_before_scratch_scaling": old_base,
        "first_seed": args.first_seed,
        "seed_count": args.seeds,
        "seed_ids": list(range(args.first_seed, args.first_seed + args.seeds)),
        "minutes": args.minutes,
        "pack": {"path": str(pack), "sha256": sha256_file(pack)},
        "executables": {
            "harness": {
                "path": str(harness_dir / "CivSim.Harness.dll"),
                "sha256": sha256_file(harness_dir / "CivSim.Harness.dll"),
            },
            "simulation": {
                "path": str(harness_dir / "CivSim.Sim.dll"),
                "sha256": sha256_file(harness_dir / "CivSim.Sim.dll"),
            },
            "cli": {
                "path": str(cli_dir / "civsim.dll"),
                "sha256": sha256_file(cli_dir / "civsim.dll"),
            },
            "content": {
                "path": str(cli_dir / "CivSim.Content.dll"),
                "sha256": sha256_file(cli_dir / "CivSim.Content.dll"),
            },
        },
        "dotnet_version": subprocess.run(
            ["dotnet", "--version"], check=True, cwd=ROOT, capture_output=True, text=True,
        ).stdout.strip(),
        "seed_runs": {},
    }
    manifest_path = scratch / "manifest.json"
    write_manifest(manifest_path, manifest)
    all_output: list[str] = []
    rows: list[tuple[int, int, str, int, int, float | None, int | None, int | None]] = []
    failed_seeds: list[int] = []
    for seed in range(args.first_seed, args.first_seed + args.seeds):
        result = subprocess.run(
            ["dotnet", "run", "--project", str(ROOT / "src/CivSim.Harness"), "-c", "Release", "--no-build", "--",
             "discovery-match", "--pack", str(pack), "--mode", "modern", "--minutes", str(args.minutes),
             "--seed", str(seed), "--seeds", "1"],
            check=False, env=env, cwd=ROOT, capture_output=True, text=True,
        )
        seed_output = scratch / f"seed-{seed}.out.txt"
        seed_output.write_text(result.stdout, encoding="utf-8")
        run_record = {
            "command": ["discovery-match", "--pack", str(pack), "--mode", "modern", "--minutes", str(args.minutes),
                        "--seed", str(seed), "--seeds", "1"],
            "exit_code": result.returncode,
            "stdout_path": str(seed_output),
            "stdout_sha256": sha256_file(seed_output),
        }
        if result.stderr:
            stderr_output = scratch / f"seed-{seed}.err.txt"
            stderr_output.write_text(result.stderr, encoding="utf-8")
            run_record["stderr_path"] = str(stderr_output)
            run_record["stderr_sha256"] = sha256_file(stderr_output)
        manifest["seed_runs"][str(seed)] = run_record
        write_manifest(manifest_path, manifest)
        if result.returncode != 0:
            print(f"seed {seed} failed with exit code {result.returncode}; stdout and stderr saved beside the scratch pack", flush=True)
            if result.stderr:
                print(result.stderr, flush=True)
            failed_seeds.append(seed)
            continue
        all_output.append(result.stdout)
        (scratch / "out.txt").write_text("".join(all_output), encoding="utf-8")

        current_seed = seed
        for line in result.stdout.splitlines():
            seed_match = re.match(r"^seed=(\d+)\s", line)
            if seed_match:
                current_seed = int(seed_match.group(1))
                continue
            row_match = re.match(
                r"\s+civ(\d+) (\w+): .*?KEY-8 s(-?\d+) KEY-9 s(-?\d+)(?: ApexReady=(\d+)/(\d+))?",
                line,
            )
            if row_match:
                civ, archetype, key8, key9, ready, ready_total = row_match.groups()
                key8_season, key9_season = int(key8), int(key9)
                elapsed = (key9_season - key8_season) / 4.0 if key8_season >= 0 and key9_season >= 0 else None
                rows.append((current_seed, int(civ), archetype, key8_season, key9_season, elapsed,
                             int(ready) if ready is not None else None,
                             int(ready_total) if ready_total is not None else None))
        print(f"completed seed {seed} ({seed - args.first_seed + 1}/{args.seeds}); {len(rows)} seat rows recorded", flush=True)

    combined_output = scratch / "out.txt"
    if combined_output.exists():
        manifest["combined_output"] = {
            "path": str(combined_output),
            "sha256": sha256_file(combined_output),
        }
        write_manifest(manifest_path, manifest)

    print(f"E8 scratch sweep: base {args.base:,} (live input {old_base:,}), seeds {args.first_seed}–{args.first_seed + args.seeds - 1}, horizon {args.minutes} min")
    print(f"scratch pack: {pack}")
    for seed, civ, archetype, key8, key9, elapsed, ready, ready_total in rows:
        duration = f"{elapsed:.1f} min" if elapsed is not None else "unfinished"
        readiness = f"; Apex readiness {ready}/{ready_total} at KEY-9" if ready is not None and ready_total is not None else ""
        print(f"  seed {seed} civ{civ} {archetype}: KEY-8 s{key8} KEY-9 s{key9} -> {duration}{readiness}")
    finished = [row[5] for row in rows if row[5] is not None]
    if finished:
        print(f"finished {len(finished)}/{len(rows)} seats; mean {statistics.mean(finished):.1f} min, median {statistics.median(finished):.1f} min, range {min(finished):.1f}–{max(finished):.1f}; unfinished seats were not imputed")
    else:
        print(f"finished 0/{len(rows)} seats; unfinished seats were not imputed")
    readiness_missing = [row for row in rows if row[4] >= 0 and (row[6] is None or row[7] != 14)]
    if readiness_missing:
        print(
            f"M-T10 readiness incomplete: {len(readiness_missing)} completed KEY-9 seats lack the 14-row ApexReady diagnostic; "
            "rebuild the current Release harness before using this sweep for readiness acceptance"
        )
    for archetype in sorted({row[2] for row in rows}):
        readiness = [row[6] for row in rows if row[2] == archetype and row[6] is not None]
        totals = {row[7] for row in rows if row[2] == archetype and row[6] is not None and row[7] is not None}
        if readiness and len(totals) == 1:
            total = next(iter(totals))
            print(f"  {archetype} KEY-9 Apex readiness: {len(readiness)} seats; mean {statistics.mean(readiness):.2f}/{total}, median {statistics.median(readiness):.1f}/{total}, range {min(readiness)}–{max(readiness)}/{total}")
    if failed_seeds:
        print(f"failed matches ({len(failed_seeds)}): {', '.join(str(seed) for seed in failed_seeds)}")
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
