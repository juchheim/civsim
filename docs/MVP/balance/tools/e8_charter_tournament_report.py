#!/usr/bin/env python3
"""Report Charter appearance and win shares from streamed A5_FFA_MATCH rows.

Usage: python3 e8_charter_tournament_report.py [--manifest FILE] [--final-harness-commit SHA --final-simulation-commit SHA] OUTPUT...

The report deduplicates completed matches by seed/rotation and checks the
existing M-T8 1.30x upper band. It only emits PASS/FAIL when manifests verify
the complete 24-seed, five-rotation, 240-minute Modern tournament and their
harness/simulation revisions match the explicitly supplied final commits.
Older or incomplete artifacts are diagnostic baselines, never acceptance.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import shlex
from dataclasses import dataclass
from pathlib import Path
from typing import Any


FIELD = re.compile(r"(?:^|\s)([A-Za-z][A-Za-z0-9]*)=(\[[^\]]*\]|[^\s]+)")
WINNER = re.compile(r"(?P<name>[^/]+)/c(?P<civ>\d+)")
CHARTER_SEAT = re.compile(r"(?P<name>[^/;]+)/c(?P<civ>\d+):(?P<charter>[^;]+)")
CHARTERS = ("Concord", "Ascendancy", "Renown")
ROTATIONS_PER_SEED = 5
EXPECTED_SEEDS = 24
EXPECTED_MINUTES = 240
MAX_LIFT = 1.30


@dataclass(frozen=True)
class Match:
    seed: int
    rotation: int
    winner_name: str | None
    winner_civ: int | None
    charters: dict[int, tuple[str, str]] | None
    source: str

    @property
    def key(self) -> tuple[int, int]:
        return self.seed, self.rotation

    @property
    def signature(self) -> tuple[object, ...]:
        return (self.winner_name, self.winner_civ,
                tuple(sorted(self.charters.items())) if self.charters is not None else None)


@dataclass(frozen=True)
class RunMetadata:
    path: Path
    output_path: Path | None
    harness_commit: str | None
    simulation_commit: str | None
    head_at_launch: str | None
    pack_sha256: str | None
    command: str | None
    command_fields: dict[str, str]
    expected_keys: set[tuple[int, int]] | None
    valid_m8_config: bool


def parse_fields(line: str) -> dict[str, str]:
    return {key: value[1:-1] if value.startswith("[") and value.endswith("]") else value
            for key, value in FIELD.findall(line)}


def parse_command(command: str | None) -> dict[str, str]:
    if not command:
        return {}
    try:
        tokens = shlex.split(command)
    except ValueError:
        return {}
    fields: dict[str, str] = {}
    for index, token in enumerate(tokens):
        if not token.startswith("--"):
            continue
        if "=" in token:
            key, value = token[2:].split("=", 1)
            fields[key] = value
        elif index + 1 < len(tokens) and not tokens[index + 1].startswith("--"):
            fields[token[2:]] = tokens[index + 1]
        else:
            fields[token[2:]] = "true"
    return fields


def read_manifest(path: Path) -> RunMetadata:
    data = json.loads(path.read_text(encoding="utf-8"))
    command = data.get("command")
    if not isinstance(command, str):
        command = None
    command_fields = parse_command(command)
    expected_keys: set[tuple[int, int]] | None = None
    try:
        seed_count = int(command_fields["seeds"])
        first_seed = int(command_fields["first-seed"])
        if seed_count > 0:
            expected_keys = {
                (seed, rotation)
                for seed in range(first_seed, first_seed + seed_count)
                for rotation in range(ROTATIONS_PER_SEED)
            }
    except (KeyError, TypeError, ValueError):
        pass
    valid_m8_config = (
        command_fields.get("mode", "").lower() == "modern"
        and command_fields.get("ffa", "").lower() == "warlord"
        and command_fields.get("minutes") == str(EXPECTED_MINUTES)
        and expected_keys is not None
    )
    output_value = _optional_string(data.get("output"))
    output_path = Path(output_value).expanduser() if output_value else None
    if output_path is not None and not output_path.is_absolute():
        output_path = path.parent / output_path
    if output_path is not None:
        output_path = output_path.resolve()
    return RunMetadata(
        path=path,
        output_path=output_path,
        harness_commit=_canonical_commit(data.get("harness_source_commit")),
        simulation_commit=_canonical_commit(data.get("simulation_source_commit")),
        head_at_launch=_canonical_commit(data.get("head_at_launch")),
        pack_sha256=_optional_string(data.get("pack_sha256")),
        command=command,
        command_fields=command_fields,
        expected_keys=expected_keys,
        valid_m8_config=valid_m8_config,
    )


def _optional_string(value: Any) -> str | None:
    return value if isinstance(value, str) and value else None


def _canonical_commit(value: Any) -> str | None:
    """Return a commit identifier in the lowercase form used for comparisons and reports."""
    commit = _optional_string(value)
    return commit.lower() if commit else None


def discover_manifests(output_paths: list[Path], explicit: list[Path]) -> tuple[list[RunMetadata], list[str]]:
    paths = {path.expanduser().resolve() for path in explicit}
    for output in output_paths:
        candidate = output.with_suffix(".manifest.json")
        if candidate.is_file():
            paths.add(candidate.resolve())
    metadata: list[RunMetadata] = []
    issues: list[str] = []
    for path in sorted(paths):
        try:
            metadata.append(read_manifest(path))
        except (OSError, json.JSONDecodeError, TypeError, ValueError) as error:
            issues.append(f"could not read manifest {path}: {error}")
    return metadata, issues


def parse_charters(value: str, path: Path, line_number: int) -> dict[int, tuple[str, str]]:
    seats: dict[int, tuple[str, str]] = {}
    for entry in value.split(";"):
        match = CHARTER_SEAT.fullmatch(entry)
        if match is None:
            raise ValueError(f"{path}:{line_number}: malformed Charter seat entry {entry!r}")
        civ = int(match.group("civ"))
        name = match.group("name")
        charter = match.group("charter")
        if civ in seats:
            raise ValueError(f"{path}:{line_number}: duplicate Charter entry for civ{civ}")
        if charter not in (*CHARTERS, "None"):
            raise ValueError(f"{path}:{line_number}: unknown Charter {charter!r}")
        seats[civ] = (name, charter)
    if set(seats) != {0, 1, 2, 3}:
        raise ValueError(f"{path}:{line_number}: expected Charter entries for civ0 through civ3")
    return seats


def read_matches(paths: list[Path]) -> tuple[dict[tuple[int, int], Match], int, list[str], int]:
    matches: dict[tuple[int, int], Match] = {}
    conflict_keys: set[tuple[int, int]] = set()
    duplicate_count = 0
    missing_charter_rows = 0
    issues: list[str] = []
    for path in paths:
        try:
            source = path.open(encoding="utf-8")
        except OSError as error:
            issues.append(f"could not read {path}: {error}")
            continue
        with source:
            for line_number, line in enumerate(source, start=1):
                if not line.startswith("A5_FFA_MATCH "):
                    continue
                fields = parse_fields(line)
                required = {"seed", "rotation", "winner"}
                missing = required.difference(fields)
                if missing:
                    issues.append(f"{path}:{line_number}: match row missing {', '.join(sorted(missing))}")
                    continue
                try:
                    seed = int(fields["seed"])
                    rotation = int(fields["rotation"])
                    winner = WINNER.fullmatch(fields["winner"])
                    if winner is None:
                        raise ValueError("malformed winner")
                    winner_civ = int(winner.group("civ"))
                    winner_name = winner.group("name")
                except ValueError as error:
                    issues.append(f"{path}:{line_number}: invalid seed, rotation, or winner ({error})")
                    continue
                if seed < 0 or rotation < 0 or not 0 <= winner_civ < 4:
                    issues.append(f"{path}:{line_number}: seed/rotation/winner civ out of range")
                    continue
                charter_seats: dict[int, tuple[str, str]] | None = None
                if "charters" in fields:
                    try:
                        charter_seats = parse_charters(fields["charters"], path, line_number)
                    except ValueError as error:
                        issues.append(str(error))
                        continue
                    winner_seat = charter_seats.get(winner_civ)
                    if winner_seat is None or winner_seat[0] != winner_name:
                        issues.append(f"{path}:{line_number}: winner {winner_name}/c{winner_civ} does not match its Charter-list seat")
                        continue
                else:
                    missing_charter_rows += 1
                match = Match(seed, rotation, winner_name, winner_civ, charter_seats,
                              f"{path}:{line_number}")
                if match.key in conflict_keys:
                    continue
                previous = matches.get(match.key)
                if previous is None:
                    matches[match.key] = match
                elif previous.signature == match.signature:
                    duplicate_count += 1
                else:
                    issues.append(f"conflicting completed rows for seed={seed} rotation={rotation}: "
                                  f"{previous.source} vs {match.source}")
                    matches.pop(match.key, None)
                    conflict_keys.add(match.key)
    return matches, duplicate_count, issues, missing_charter_rows


def print_report(matches: dict[tuple[int, int], Match], duplicate_count: int,
                 issues: list[str], missing_charter_rows: int, metadata: list[RunMetadata],
                 final_harness_commit: str | None, final_simulation_commit: str | None,
                 manifest_output_coverage: tuple[int, int]) -> int:
    expected_keys: set[tuple[int, int]] | None = None
    batch_issues: list[str] = []
    overlap_detected = False
    if metadata and all(item.expected_keys is not None for item in metadata):
        expected_keys = set()
        for item in metadata:
            assert item.expected_keys is not None
            overlap = expected_keys & item.expected_keys
            if overlap:
                overlap_detected = True
                example = sorted(overlap)[0]
                batch_issues.append(
                    f"manifest expected-key overlap at seed={example[0]} rotation={example[1]} ({item.path.name})"
                )
            expected_keys.update(item.expected_keys)
    normalized_configs = {
        tuple(sorted((key, value) for key, value in item.command_fields.items()
                     if key not in {"seeds", "first-seed", "ffa-output", "pack"}))
        for item in metadata
    }
    config_fields_consistent = bool(metadata) and len(normalized_configs) == 1
    pack_hashes = {item.pack_sha256 for item in metadata}
    pack_consistent = bool(metadata) and None not in pack_hashes and "" not in pack_hashes and len(pack_hashes) == 1
    if not config_fields_consistent:
        batch_issues.append("manifest run configuration differs between batches")
    if not pack_consistent:
        batch_issues.append("manifest pack SHA-256 is missing or differs between batches")
    issues = issues + batch_issues
    observed = set(matches)
    missing = sorted(expected_keys - observed) if expected_keys is not None else []
    unexpected = sorted(observed - expected_keys) if expected_keys is not None else []
    charter_matches = [match for match in matches.values() if match.charters is not None]
    total_matches = len(matches)
    print(f"M-T8 Charter tournament: {total_matches} unique completed matches")
    if expected_keys is None:
        print(f"  coverage={total_matches} observed; expected match set unknown")
    else:
        print(f"  coverage={len(observed & expected_keys)}/{len(expected_keys)} expected matches; "
              f"missing={len(missing)} unexpected={len(unexpected)}")
    print(f"  deduplicatedIdenticalRows={duplicate_count}; conflictingRows={sum('conflicting completed rows' in issue for issue in issues)}")
    print(f"  CharterDataCoverage={len(charter_matches)}/{total_matches} matches; "
          f"rows missing charters={missing_charter_rows}")
    print(f"  manifestOutputCoverage={manifest_output_coverage[0]}/{manifest_output_coverage[1]} input files")
    print(f"  manifestBatchCheck=configConsistent={config_fields_consistent} packSHAConsistent={pack_consistent} "
          f"expectedPairsDisjoint={not overlap_detected}")

    if metadata:
        for item in metadata:
            command = item.command or "unknown"
            print(f"  source {item.path.name}: harness={item.harness_commit or 'unknown'} "
                  f"simulation={item.simulation_commit or 'unknown'} head={item.head_at_launch or 'unknown'} "
                  f"pack={item.pack_sha256 or 'unknown'}")
            print(f"    command={command}")
    else:
        print("  source/configuration metadata=unavailable")

    appearances = {charter: 0 for charter in CHARTERS}
    charter_wins = {charter: 0 for charter in CHARTERS}
    unchartered_appearances = 0
    unchartered_wins = 0
    invalid_winners = 0
    for match in charter_matches:
        assert match.charters is not None
        for _, charter in match.charters.values():
            if charter == "None":
                unchartered_appearances += 1
            else:
                appearances[charter] += 1
        winner_seat = match.charters.get(match.winner_civ)
        if winner_seat is None or winner_seat[0] != match.winner_name:
            invalid_winners += 1
        elif winner_seat[1] == "None":
            unchartered_wins += 1
        else:
            charter_wins[winner_seat[1]] += 1

    denominator_matches = len(charter_matches)
    denominator_seats = denominator_matches * 4
    print(f"  unchartered seats={unchartered_appearances}/{denominator_seats}; "
          f"unchartered wins={unchartered_wins}/{denominator_matches}; winner lookup errors={invalid_winners}")
    print("  Charter appearance share = appearances / all four seats; win share = Charter-holder wins / matches")
    for charter in CHARTERS:
        appearance_share = appearances[charter] / denominator_seats if denominator_seats else 0.0
        win_share = charter_wins[charter] / denominator_matches if denominator_matches else 0.0
        lift = win_share / appearance_share if appearance_share > 0 else None
        lift_text = "undefined" if lift is None else f"{lift:.3f}x"
        print(f"  {charter}: appearances={appearances[charter]} ({appearance_share:.3%}); "
              f"wins={charter_wins[charter]} ({win_share:.3%}); win/appearance lift={lift_text}")

    config_ok = (
        bool(metadata)
        and all(item.valid_m8_config for item in metadata)
        and config_fields_consistent
        and pack_consistent
        and not overlap_detected
    )
    source_ok = (
        bool(metadata)
        and bool(final_harness_commit)
        and bool(final_simulation_commit)
        and manifest_output_coverage[0] == manifest_output_coverage[1]
        and all(item.harness_commit == final_harness_commit and
                item.simulation_commit == final_simulation_commit for item in metadata)
    )
    complete = (
        expected_keys is not None
        and len(expected_keys) == EXPECTED_SEEDS * ROTATIONS_PER_SEED
        and len({seed for seed, _ in expected_keys}) == EXPECTED_SEEDS
        and all({rotation for seed, rotation in expected_keys if seed == expected_seed} == set(range(ROTATIONS_PER_SEED))
                for expected_seed in {seed for seed, _ in expected_keys})
        and not missing
        and not unexpected
        and len(charter_matches) == len(expected_keys)
        and not issues
    )
    if not (config_ok and source_ok):
        print("  acceptance=NOT_ASSESSED (run is not identified as the final 24-seed/120-match Modern source build; "
              "supply matching --final-harness-commit and --final-simulation-commit)")
    elif not complete:
        print(f"  acceptance=NEEDS_MORE_DATA expected=120 completeCharterMatches={len(charter_matches)} "
              f"targetMatchesMissing={max(0, EXPECTED_SEEDS * ROTATIONS_PER_SEED - len(charter_matches))} "
              f"manifestExpectedPairs={len(expected_keys) if expected_keys is not None else 'unknown'} "
              f"missingManifestRows={len(missing)} issues={len(issues)}")
    else:
        failures = [charter for charter in CHARTERS
                    if appearances[charter] == 0 or
                    (charter_wins[charter] / denominator_matches) /
                    (appearances[charter] / denominator_seats) > MAX_LIFT]
        if failures:
            print(f"  acceptance=FAIL liftLimit={MAX_LIFT:.2f}x charters={','.join(failures)}")
        else:
            print(f"  acceptance=PASS completed=120 liftLimit={MAX_LIFT:.2f}x")

    if missing:
        print("  missing seed/rotation pairs=" + ", ".join(f"{seed}/{rotation}" for seed, rotation in missing[:20]))
        if len(missing) > 20:
            print(f"  … {len(missing) - 20} more missing pairs")
    if unexpected:
        print("  unexpected seed/rotation pairs=" + ", ".join(f"{seed}/{rotation}" for seed, rotation in unexpected[:20]))
    if issues:
        print(f"  input anomalies={len(issues)}")
        for issue in issues[:20]:
            print(f"    {issue}")
        if len(issues) > 20:
            print(f"    … {len(issues) - 20} additional anomalies")
    return 0 if matches else 2


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", action="append", type=Path, default=[], help="run manifest; inferred beside each output when present")
    parser.add_argument("--final-harness-commit", help="commit SHA declared as the final Harness source")
    parser.add_argument("--final-simulation-commit", help="commit SHA declared as the final Simulation source")
    parser.add_argument("outputs", nargs="+", type=Path, help="streamed FFA output files")
    args = parser.parse_args()
    final_harness_commit = _canonical_commit(args.final_harness_commit)
    final_simulation_commit = _canonical_commit(args.final_simulation_commit)
    output_paths = [path.expanduser().resolve() for path in args.outputs]
    metadata, manifest_issues = discover_manifests(output_paths, args.manifest)
    matches, duplicate_count, issues, missing_charters = read_matches(output_paths)
    declared_outputs = {item.output_path for item in metadata if item.output_path is not None}
    manifest_output_coverage = (sum(path in declared_outputs for path in output_paths), len(output_paths))
    return print_report(matches, duplicate_count, manifest_issues + issues, missing_charters,
                        metadata, final_harness_commit, final_simulation_commit,
                        manifest_output_coverage)


if __name__ == "__main__":
    raise SystemExit(main())
