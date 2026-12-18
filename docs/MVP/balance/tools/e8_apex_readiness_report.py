#!/usr/bin/env python3
"""Summarize stock AI Apex-preparation completion at KEY-9 in E8 sweep output.

Usage: python3 docs/MVP/balance/tools/e8_apex_readiness_report.py PATH [PATH ...]

PATH may be a sweep root, shard, manifest, or per-seed output file accepted by
e8_pacing_fit_report.py. Matches are grouped and deduplicated by that report's
run fingerprint and seed. The owner-set M-T10 gate is that each archetype's
mean readiness at KEY-9 is at least 8 of the 14 preparation projects.
"""
from __future__ import annotations

import argparse
import importlib.util
import statistics
import sys
from collections import Counter
from pathlib import Path
from typing import Any


MINIMUM_ARCHETYPE_MEAN = 8.0


def load_pacing_report() -> Any:
    path = Path(__file__).with_name("e8_pacing_fit_report.py")
    spec = importlib.util.spec_from_file_location("_e8_pacing_fit_report", path)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"cannot load shared sweep reader: {path}")
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


def read_apex_readiness(paths: list[Path]) -> tuple[list[dict[str, Any]], list[str]]:
    sweep = load_pacing_report()
    groups, issues = sweep.discover(paths)
    rows: list[dict[str, Any]] = []
    for group in groups.values():
        issues.extend(group.conflicts)
        parsed_matches = sum(match.successful and not match.parse_errors for match in group.matches.values())
        unparsed_matches = len(group.matches) - parsed_matches
        for match in group.matches.values():
            if not match.successful:
                continue
            if match.parse_errors:
                issues.extend(f"{match.path}: {error}" for error in match.parse_errors)
                continue
            raw_rows: dict[int, tuple[str, int, int | None, int | None]] = {}
            for line_number, line in enumerate(match.path.read_text(encoding="utf-8", errors="replace").splitlines(), start=1):
                if not line.lstrip().startswith("civ"):
                    continue
                parts = line.strip().split()
                if len(parts) < 3 or not parts[0].startswith("civ") or ":" not in parts[1]:
                    continue
                try:
                    civ = int(parts[0][3:])
                except ValueError:
                    continue
                seat = match.seats.get(civ)
                if seat is None:
                    continue
                key9 = seat.key9
                done: int | None = None
                total: int | None = None
                for token in parts:
                    if token.startswith("ApexReady="):
                        value = token.partition("=")[2]
                        if "/" in value:
                            left, _, right = value.partition("/")
                            try:
                                done, total = int(left), int(right)
                            except ValueError:
                                issues.append(f"{match.path}:{line_number}: malformed ApexReady value {value!r}")
                        break
                raw_rows[civ] = (seat.archetype, key9, done, total)

            for civ, seat in match.seats.items():
                parsed = raw_rows.get(civ)
                if parsed is None:
                    issues.append(f"{match.path}: seed {match.seed} civ{civ} seat line is missing")
                    rows.append({"seed": match.seed, "archetype": seat.archetype, "key9": seat.key9,
                                 "done": None, "total": None, "group": group.label,
                                 "expectedMatches": len(group.expected),
                                 "missingMatches": len(group.expected - set(group.matches)),
                                 "observedMatches": parsed_matches,
                                 "unparsedMatches": unparsed_matches})
                    continue
                archetype, key9, done, total = parsed
                if done is not None and total is not None:
                    if done < 0 or done > total:
                        issues.append(f"{match.path}: seed {match.seed} civ{civ} reports ApexReady={done}/{total}")
                    if total != 14:
                        issues.append(
                            f"{match.path}: seed {match.seed} civ{civ} reports {total} Apex-preparation rows; expected 14"
                        )
                rows.append({"seed": match.seed, "archetype": archetype, "key9": key9,
                             "done": done, "total": total, "group": group.label,
                             "expectedMatches": len(group.expected),
                             "missingMatches": len(group.expected - set(group.matches)),
                             "observedMatches": parsed_matches,
                             "unparsedMatches": unparsed_matches})
    return rows, issues


def print_report(rows: list[dict[str, Any]], issues: list[str]) -> int:
    if not rows:
        print("M-T10 Apex readiness: NO DATA (no completed sweep seat rows)")
        for issue in issues:
            print(f"  input issue: {issue}")
        return 2

    groups = sorted({row["group"] for row in rows})
    for group in groups:
        group_rows = [row for row in rows if row["group"] == group]
        completed_matches = group_rows[0]["observedMatches"]
        expected_matches = group_rows[0]["expectedMatches"]
        missing_matches = group_rows[0]["missingMatches"]
        unparsed_matches = group_rows[0]["unparsedMatches"]
        expected_seats = completed_matches * 4
        unfinished = sum(row["key9"] < 0 for row in group_rows)
        measured = [row for row in group_rows
                    if row["done"] is not None and row["total"] == 14 and 0 <= row["done"] <= 14 and row["key9"] >= 0]
        reached_key9 = sum(row["key9"] >= 0 for row in group_rows)
        unmeasured = sum(
            row["key9"] >= 0 and (
                row["done"] is None or row["total"] != 14 or row["done"] < 0 or row["done"] > 14
            )
            for row in group_rows
        )
        print(f"\nM-T10 Apex readiness at KEY-9 — {group}")
        match_coverage = f"{completed_matches}/{expected_matches}" if expected_matches else str(completed_matches)
        print(f"  completedMatches={match_coverage} unparsedMatches={unparsed_matches} "
              f"missingMatches={missing_matches} "
              f"seatRows={len(group_rows)}/{expected_seats} "
              f"reachedKEY9={reached_key9}/{expected_seats} unfinishedKEY9={unfinished} "
              f"unmeasuredAfterKEY9={unmeasured}")

        archetypes = sorted({row["archetype"] for row in group_rows})
        archetype_passes: list[bool] = []
        for archetype in archetypes:
            seats = [row for row in group_rows if row["archetype"] == archetype]
            values = [int(row["done"]) for row in seats
                      if row["done"] is not None and row["total"] == 14 and 0 <= row["done"] <= 14 and row["key9"] >= 0]
            totals = Counter(int(row["total"]) for row in seats if row["total"] is not None)
            reached = sum(row["key9"] >= 0 for row in seats)
            pending = sum(row["key9"] < 0 for row in seats)
            missing_measure = sum(
                row["key9"] >= 0 and (
                    row["done"] is None or row["total"] != 14 or row["done"] < 0 or row["done"] > 14
                )
                for row in seats
            )
            total_text = ",".join(f"{total}:{count}" for total, count in sorted(totals.items())) or "none"
            if values:
                histogram = Counter(values)
                distribution = ", ".join(f"{value}:{count}" for value, count in sorted(histogram.items()))
                mean = statistics.mean(values)
                passes = mean >= MINIMUM_ARCHETYPE_MEAN
                archetype_passes.append(passes)
                print(f"  {archetype}: reachedKEY9={reached}/{len(seats)} pendingKEY9={pending} "
                      f"unmeasured={missing_measure} Apex-prep mean={mean:.2f} "
                      f"median={statistics.median(values):.2f} range={min(values)}–{max(values)} "
                      f"totals={total_text} histogram(count by projects)=[{distribution}] "
                      f"M-T10={'PASS' if passes else 'FAIL'}")
            else:
                archetype_passes.append(False)
                print(f"  {archetype}: reachedKEY9={reached}/{len(seats)} pendingKEY9={pending} "
                      f"unmeasured={missing_measure} Apex-prep distribution unavailable")
        incomplete = (issues or missing_matches or unparsed_matches or len(group_rows) != expected_seats or
                      unmeasured > 0 or len(archetype_passes) != 4)
        acceptance = "INCOMPLETE" if incomplete else "PASS" if all(archetype_passes) else "FAIL"
        print(f"  acceptance={acceptance} (each archetype mean >= {MINIMUM_ARCHETYPE_MEAN:.0f}/14 among KEY-9 finishers; no individual-seat floor)")

    if issues:
        print(f"\nInput anomalies: {len(issues)}")
        for issue in issues[:20]:
            print(f"  {issue}")
        if len(issues) > 20:
            print(f"  … {len(issues) - 20} additional anomalies")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", nargs="+", type=Path, help="sweep roots, shards, manifests, or per-seed outputs")
    args = parser.parse_args()
    try:
        rows, issues = read_apex_readiness(args.paths)
    except (OSError, RuntimeError, ValueError) as error:
        parser.error(str(error))
    return print_report(rows, issues)


if __name__ == "__main__":
    raise SystemExit(main())
