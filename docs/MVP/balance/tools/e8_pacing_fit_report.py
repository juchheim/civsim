#!/usr/bin/env python3
"""Summarize completed E8 KEY-8 to KEY-9 pacing sweep matches.

Usage: python3 docs/MVP/balance/tools/e8_pacing_fit_report.py PATH [PATH ...]

PATH may be a sweep root, a shard directory, a manifest, or a per-seed output
file. Manifests supply the expected seed list and identify the run configuration;
missing outputs are reported as pending or missing and never counted as matches.
Repeated seed outputs with the same run fingerprint are deduplicated.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import statistics
import sys
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any


HEADER = re.compile(r"^seed=(\d+)\s+.*?\bticks=(\d+)\b.*?\bover=(true|false)\b", re.IGNORECASE)
SEAT = re.compile(
    r"^\s*civ(?P<civ>\d+)\s+(?P<archetype>[^:]+):.*?\bKEY-8\s+s(?P<key8>-?\d+)"
    r"\s+KEY-9\s+s(?P<key9>-?\d+)(?:\s+ApexReady=(?P<ready>\d+)/(?P<ready_total>\d+))?"
)
SEASONS_PER_MINUTE = 4.0
EXPECTED_CIVILIZATIONS = 4
EXPECTED_CIV_IDS = frozenset(range(EXPECTED_CIVILIZATIONS))


@dataclass(frozen=True)
class Seat:
    civ: int
    archetype: str
    key8: int
    key9: int

    @property
    def duration(self) -> float | None:
        if self.key8 < 0 or self.key9 < 0:
            return None
        return (self.key9 - self.key8) / SEASONS_PER_MINUTE


@dataclass
class Match:
    seed: int
    path: Path
    digest: str
    header_found: bool
    seats: dict[int, Seat]
    exit_code: int | None
    parse_errors: list[str] = field(default_factory=list)

    @property
    def successful(self) -> bool:
        return self.header_found and (self.exit_code is None or self.exit_code == 0)


@dataclass
class RunGroup:
    fingerprint: str
    label: str
    expected: set[int] = field(default_factory=set)
    manifests: list[Path] = field(default_factory=list)
    matches: dict[int, Match] = field(default_factory=dict)
    duplicate_count: int = 0
    conflicts: list[str] = field(default_factory=list)
    metadata: dict[str, Any] = field(default_factory=dict)


def file_sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def run_fingerprint(manifest: dict[str, Any], manifest_path: Path) -> tuple[str, str, dict[str, Any]]:
    executables = manifest.get("executables", {})
    pack = manifest.get("pack", {})
    metadata = {
        "base": manifest.get("base"),
        "minutes": manifest.get("minutes"),
        "git_commit": manifest.get("git_commit"),
        "pack_sha256": pack.get("sha256"),
        "simulation_sha256": executables.get("simulation", {}).get("sha256"),
        "harness_sha256": executables.get("harness", {}).get("sha256"),
        "cli_sha256": executables.get("cli", {}).get("sha256"),
    }
    if not any(metadata.values()):
        # A legacy or partial manifest still groups the shards in its containing
        # sweep root without conflating it with an unrelated run.
        metadata["manifest_root"] = str(manifest_path.parent.parent.resolve())
    encoded = json.dumps(metadata, sort_keys=True, separators=(",", ":")).encode("utf-8")
    fingerprint = hashlib.sha256(encoded).hexdigest()[:12]
    base = metadata.get("base")
    minutes = metadata.get("minutes")
    pack_short = str(metadata.get("pack_sha256") or "unknown")[:12]
    commit_short = str(metadata.get("git_commit") or "unknown")[:8]
    label = f"base={base if base is not None else '?'} minutes={minutes if minutes is not None else '?'} pack={pack_short} commit={commit_short} [{fingerprint}]"
    return fingerprint, label, metadata


def parse_match(path: Path, filename_seed: int, exit_code: int | None) -> Match:
    text = path.read_text(encoding="utf-8", errors="replace")
    digest = hashlib.sha256(text.encode("utf-8")).hexdigest()
    header_found = False
    header_seed: int | None = None
    seats: dict[int, Seat] = {}
    parse_errors: list[str] = []
    for line_number, line in enumerate(text.splitlines(), start=1):
        if not header_found:
            header_match = HEADER.match(line)
            if header_match:
                header_found = True
                header_seed = int(header_match.group(1))
        seat_match = SEAT.match(line)
        if seat_match is None:
            continue
        groups = seat_match.groupdict()
        civ = int(groups["civ"])
        if civ in seats:
            parse_errors.append(f"line {line_number}: duplicate civ{civ} seat row")
            continue
        seats[civ] = Seat(
            civ=civ,
            archetype=groups["archetype"].strip(),
            key8=int(groups["key8"]),
            key9=int(groups["key9"]),
        )
    if header_found and header_seed != filename_seed:
        parse_errors.append(f"header seed {header_seed} does not match filename seed {filename_seed}")
    elif not header_found and text.strip():
        parse_errors.append("no match header found")
    missing_civs = sorted(EXPECTED_CIV_IDS - seats.keys())
    unexpected_civs = sorted(seats.keys() - EXPECTED_CIV_IDS)
    if missing_civs:
        parse_errors.append(f"missing civ seat rows: {', '.join(f'civ{civ}' for civ in missing_civs)}")
    if unexpected_civs:
        parse_errors.append(
            f"unexpected civ seat IDs: {', '.join(f'civ{civ}' for civ in unexpected_civs)}; "
            f"expected civ0 through civ{EXPECTED_CIVILIZATIONS - 1}"
        )
    if not text.strip():
        parse_errors.append("empty output file")
    return Match(filename_seed, path, digest, header_found, seats, exit_code, parse_errors)


def discover(paths: list[Path]) -> tuple[dict[str, RunGroup], list[str]]:
    groups: dict[str, RunGroup] = {}
    issues: list[str] = []
    manifest_paths: set[Path] = set()
    output_paths: set[Path] = set()

    for original in paths:
        path = original.expanduser().resolve()
        if path.is_file():
            if path.name == "manifest.json":
                manifest_paths.add(path)
            elif path.name.startswith("seed-") and path.name.endswith(".out.txt"):
                output_paths.add(path)
            else:
                issues.append(f"ignored unsupported file: {path}")
        elif path.is_dir():
            manifest_paths.update(path.rglob("manifest.json"))
            output_paths.update(path.rglob("seed-*.out.txt"))
        else:
            issues.append(f"path does not exist: {path}")

    manifest_by_dir: dict[Path, tuple[str, str, dict[str, Any], dict[str, Any]]] = {}
    for manifest_path in sorted(manifest_paths):
        try:
            manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
            fingerprint, label, metadata = run_fingerprint(manifest, manifest_path)
        except (OSError, json.JSONDecodeError, AttributeError, TypeError) as error:
            issues.append(f"could not read manifest {manifest_path}: {error}")
            continue
        group = groups.setdefault(fingerprint, RunGroup(fingerprint, label, metadata=metadata))
        group.manifests.append(manifest_path)
        manifest_by_dir[manifest_path.parent.resolve()] = (fingerprint, label, metadata, manifest)
        for seed_value in manifest.get("seed_ids", []):
            try:
                group.expected.add(int(seed_value))
            except (TypeError, ValueError):
                issues.append(f"invalid seed ID in {manifest_path}: {seed_value!r}")

    for output_path in sorted(output_paths):
        filename_match = re.fullmatch(r"seed-(\d+)\.out\.txt", output_path.name)
        if filename_match is None:
            continue
        seed = int(filename_match.group(1))
        manifest_data = None
        for ancestor in output_path.parents:
            candidate = manifest_by_dir.get(ancestor.resolve())
            if candidate is not None:
                manifest_data = candidate
                break
        if manifest_data is None:
            fingerprint, label, metadata = run_fingerprint({}, output_path)
            # Without a manifest, keep outputs from the same parent shard
            # together, but avoid merging unrelated runs by matching seed alone.
            fallback = hashlib.sha256(str(output_path.parent.resolve()).encode("utf-8")).hexdigest()[:12]
            fingerprint = f"untracked-{fallback}"
            label = f"unmanifested directory={output_path.parent} [{fallback}]"
            group = groups.setdefault(fingerprint, RunGroup(fingerprint, label, metadata=metadata))
            exit_code = None
        else:
            fingerprint, label, metadata, manifest = manifest_data
            group = groups.setdefault(fingerprint, RunGroup(fingerprint, label, metadata=metadata))
            run_record = manifest.get("seed_runs", {}).get(str(seed), {})
            try:
                exit_code = int(run_record["exit_code"]) if "exit_code" in run_record else None
            except (TypeError, ValueError):
                exit_code = None
        match = parse_match(output_path, seed, exit_code)
        existing = group.matches.get(seed)
        if existing is None:
            group.matches[seed] = match
            continue
        if existing.digest == match.digest and existing.successful == match.successful:
            group.duplicate_count += 1
            continue
        if existing.successful != match.successful:
            # Retain a successful copy when a failed attempt for the same seed
            # is also present; both attempts still represent one sampled match.
            if match.successful:
                group.matches[seed] = match
            group.duplicate_count += 1
            continue
        if not existing.successful:
            group.duplicate_count += 1
            continue
        group.conflicts.append(f"seed {seed} has conflicting successful outputs: {existing.path} vs {match.path}")
        group.matches.pop(seed, None)

    return groups, issues


def print_group(group: RunGroup, target_minutes: float) -> None:
    expected = group.expected
    observed = set(group.matches)
    successful = [match for match in group.matches.values() if match.successful]
    failed = [match for match in group.matches.values() if not match.successful]
    missing = sorted(expected - observed)
    unexpected = sorted(observed - expected) if expected else []
    failed_seeds = sorted(match.seed for match in failed)
    all_seats = sorted(
        ((match.seed, seat) for match in successful for seat in match.seats.values()),
        key=lambda row: (row[0], row[1].civ),
    )
    finished = [(seed, seat) for seed, seat in all_seats if seat.duration is not None]
    unfinished = [(seed, seat) for seed, seat in all_seats if seat.duration is None]
    missing_seat_rows = sum(max(0, EXPECTED_CIVILIZATIONS - len(match.seats)) for match in successful)
    parse_errors = [(match.seed, error) for match in group.matches.values() for error in match.parse_errors]

    print(f"\nRun {group.label}")
    if expected:
        denominator = len(expected)
        ratio = 100.0 * len(successful) / denominator
        print(
            f"  match coverage: {len(successful)}/{denominator} successful unique matches ({ratio:.1f}%); "
            f"{len(failed)} failed/unparsed; {len(missing)} expected seed outputs not recorded"
        )
    else:
        print(
            f"  match coverage: {len(successful)} successful unique matches from {len(observed)} output files; "
            "no manifest seed list found"
        )
    print(
        f"  seat coverage: {len(finished)} KEY-9 finishers / {len(all_seats)} parsed seats; "
        f"{len(unfinished)} unfinished seats; {missing_seat_rows} missing civ rows"
    )
    print(f"  repeated seed outputs deduplicated: {group.duplicate_count}")
    if failed_seeds:
        print(f"  failed/unparsed seeds: {', '.join(map(str, failed_seeds))}")
    if unexpected:
        print(f"  output seeds outside manifest coverage: {', '.join(map(str, unexpected))}")
    if missing:
        print(f"  pending/missing seeds: {', '.join(map(str, missing))}")
    for seed, seat in all_seats:
        if seat.duration is None:
            print(
                f"    seed {seed} civ{seat.civ} {seat.archetype}: KEY-8 s{seat.key8} KEY-9 s{seat.key9} -> unfinished"
            )
        else:
            print(
                f"    seed {seed} civ{seat.civ} {seat.archetype}: KEY-8 s{seat.key8} KEY-9 s{seat.key9} "
                f"-> {seat.duration:.2f} min"
            )
    if finished:
        durations = [seat.duration for _, seat in finished]
        assert all(duration is not None for duration in durations)
        numeric = [float(duration) for duration in durations]
        median = statistics.median(numeric)
        mean = statistics.mean(numeric)
        print(
            f"  fit summary (32-minute reference {target_minutes:.2f}): n={len(numeric)}, "
            f"mean={mean:.2f}, median={median:.2f}, range={min(numeric):.2f}–{max(numeric):.2f} min, "
            f"median offset={median - target_minutes:+.2f} min, <= target={sum(value <= target_minutes for value in numeric)}"
        )
    else:
        print(f"  fit summary: no completed KEY-8 to KEY-9 seats; target reference {target_minutes:.2f} min")
    if parse_errors:
        for seed, error in parse_errors:
            print(f"  parse warning seed {seed}: {error}")
    for conflict in group.conflicts:
        print(f"  CONFLICT: {conflict}")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", nargs="+", type=Path, help="sweep roots, shard folders, manifests, or seed outputs")
    parser.add_argument(
        "--target-minutes", type=float, default=32.0,
        help="documented KEY-8 to KEY-9 reference duration (default: 32)",
    )
    args = parser.parse_args()
    if args.target_minutes <= 0:
        parser.error("--target-minutes must be positive")

    groups, issues = discover(args.paths)
    for issue in issues:
        print(f"warning: {issue}", file=sys.stderr)
    if not groups:
        print("no sweep manifests or per-seed output files found", file=sys.stderr)
        return 2
    for group in sorted(groups.values(), key=lambda item: (item.label, item.fingerprint)):
        print_group(group, args.target_minutes)
    conflict_count = sum(len(group.conflicts) for group in groups.values())
    malformed_count = sum(
        len(match.parse_errors)
        for group in groups.values()
        for match in group.matches.values()
    )
    return 2 if conflict_count or malformed_count or any("could not read manifest" in issue for issue in issues) else 0


if __name__ == "__main__":
    raise SystemExit(main())
