#!/usr/bin/env python3
"""Plan disjoint M-T8 Charter tournament shards and write report manifests.

The helper does not launch the tournament. It prints one runnable command per
shard and writes manifests beside the expected streamed FFA output files.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import shlex
import subprocess
import sys
from pathlib import Path


EXPECTED_SEEDS = 24
EXPECTED_MINUTES = 240


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def current_head() -> str:
    repo_root = Path(__file__).resolve().parents[4]
    try:
        result = subprocess.run(
            ["git", "-C", str(repo_root), "rev-parse", "HEAD"],
            check=True,
            capture_output=True,
            text=True,
        )
    except (OSError, subprocess.CalledProcessError) as error:
        raise ValueError("could not determine git HEAD; supply --head-at-launch") from error
    return result.stdout.strip()


def validate_commit(value: str, label: str) -> str:
    if not value or not re.fullmatch(r"[0-9a-fA-F]{7,64}", value):
        raise ValueError(f"{label} must be a hexadecimal git commit id")
    return value.lower()


def make_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pack", required=True, type=Path, help="identical Modern content pack for every shard")
    parser.add_argument("--output-dir", required=True, type=Path, help="directory for shard logs and manifests")
    parser.add_argument("--harness-dll", required=True, type=Path, help="built CivSim.Harness.dll to invoke with dotnet")
    parser.add_argument("--first-seed", required=True, type=int, help="first seed in the 24-seed tournament")
    parser.add_argument("--final-harness-commit", required=True, help="final Harness source commit")
    parser.add_argument("--final-simulation-commit", required=True, help="final Simulation source commit")
    parser.add_argument("--minutes", type=int, default=EXPECTED_MINUTES, help="tournament horizon (must be 240)")
    parser.add_argument("--shards", type=int, default=4, help="number of contiguous shards (default: 4)")
    parser.add_argument("--head-at-launch", help="git HEAD to record; defaults to this helper checkout's HEAD")
    return parser


def plan_shards(first_seed: int, shard_count: int) -> list[tuple[int, int]]:
    if first_seed < 0:
        raise ValueError("--first-seed must be non-negative")
    if not 1 <= shard_count <= EXPECTED_SEEDS:
        raise ValueError(f"--shards must be between 1 and {EXPECTED_SEEDS}")
    base, remainder = divmod(EXPECTED_SEEDS, shard_count)
    ranges: list[tuple[int, int]] = []
    next_seed = first_seed
    for index in range(shard_count):
        count = base + (1 if index < remainder else 0)
        ranges.append((next_seed, count))
        next_seed += count
    return ranges


def main() -> int:
    parser = make_parser()
    args = parser.parse_args()
    try:
        pack = args.pack.expanduser().resolve(strict=True)
        harness_dll = args.harness_dll.expanduser().resolve(strict=True)
        if not pack.is_file():
            raise ValueError(f"pack is not a file: {pack}")
        if not harness_dll.is_file():
            raise ValueError(f"Harness DLL is not a file: {harness_dll}")
        if args.minutes != EXPECTED_MINUTES:
            raise ValueError(f"M-T8 acceptance requires --minutes {EXPECTED_MINUTES}")
        harness_commit = validate_commit(args.final_harness_commit, "--final-harness-commit")
        simulation_commit = validate_commit(args.final_simulation_commit, "--final-simulation-commit")
        head_at_launch = validate_commit(
            args.head_at_launch.strip() if args.head_at_launch else current_head(),
            "--head-at-launch",
        )
        output_dir = args.output_dir.expanduser().resolve()
        output_dir.mkdir(parents=True, exist_ok=True)
        pack_hash = sha256_file(pack)

        print(f"pack_sha256={pack_hash}")
        for index, (first, count) in enumerate(plan_shards(args.first_seed, args.shards), start=1):
            last = first + count - 1
            output = output_dir / f"charter-seeds-{first}-{last}.log"
            command_parts = [
                "dotnet", str(harness_dll), "ai",
                "--pack", str(pack),
                "--mode", "modern",
                "--ffa", "warlord",
                "--seeds", str(count),
                "--first-seed", str(first),
                "--minutes", str(args.minutes),
                "--ffa-output", str(output),
            ]
            command = shlex.join(command_parts)
            manifest = {
                "command": command,
                # Resolve beside the manifest so copied shard bundles retain coverage.
                "output": output.name,
                "harness_source_commit": harness_commit,
                "simulation_source_commit": simulation_commit,
                "head_at_launch": head_at_launch,
                "pack_sha256": pack_hash,
            }
            manifest_path = output.with_suffix(".manifest.json")
            manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
            print(f"shard {index}/{args.shards} seeds={first}..{last} count={count}")
            print(f"  manifest: {manifest_path}")
            print(f"  command:  {command}")
    except (OSError, ValueError) as error:
        print(f"error: {error}", file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
