#!/usr/bin/env python3
"""Compare E8 climate-enabled and baseline-climate ModernMatch traces.

Usage:
  python3 e8_climate_trace_report.py --baseline BASELINE.csv ENABLED.csv [...]

The event counters are world-level and repeat on each civilization row. This
report counts them once per seed and completed year. Death counters are
season-level and are summed across seats over the common climate-active window.
The paired death difference is diagnostic evidence, not a substitute for the
expected-hazard bound or a multi-seed causal fit.
"""
from __future__ import annotations

import argparse
import csv
import hashlib
import statistics
from collections import defaultdict
from pathlib import Path


DEATH_FIELDS = (
    "deathsEndemic", "deathsEpidemic", "deathsStarvation", "deathsExposure",
    "deathsInjury", "deathsPredators", "deathsViolence", "deathsSenescence",
    "deathsNuclearStrike", "deathsNuclearFallout",
)
EVENT_FIELDS = (
    ("droughtRegionsThisYear", "eligibleDroughtRegionsThisYear", "expectedDroughtRegionsThisYear"),
    ("floodedRiverSystemsThisYear", "eligibleRiverSystemsThisYear", "expectedFloodedRiverSystemsThisYear"),
)


def num(row: dict[str, str], name: str) -> float:
    try:
        return float(row.get(name, ""))
    except (TypeError, ValueError):
        return 0.0


def read_traces(paths: list[Path], label: str) -> tuple[dict[str, dict[tuple[str, int], dict[str, str]]], dict[str, str]]:
    traces: dict[str, dict[tuple[str, int], dict[str, str]]] = defaultdict(dict)
    digests: dict[str, str] = {}
    seen_paths: set[Path] = set()
    required = {"seed", "civ", "season", "climateActive", "climateStress", *DEATH_FIELDS}
    for path in paths:
        resolved = path.resolve()
        if resolved in seen_paths:
            raise ValueError(f"duplicate {label} trace file: {path}")
        seen_paths.add(resolved)
        digest = hashlib.sha256(path.read_bytes()).hexdigest()
        with path.open(newline="", encoding="utf-8") as source:
            reader = csv.DictReader(source)
            missing = required.difference(reader.fieldnames or [])
            if missing:
                raise ValueError(f"{path}: missing columns: {', '.join(sorted(missing))}")
            for row in reader:
                seed = row["seed"]
                key = (row["civ"], int(num(row, "season")))
                if key in traces[seed]:
                    raise ValueError(f"duplicate {label} row for seed {seed}, civ {key[0]}, season {key[1]}")
                traces[seed][key] = row
                prior_digest = digests.get(seed)
                if prior_digest is not None and prior_digest != digest:
                    raise ValueError(f"seed {seed} appears in multiple {label} trace files")
                digests[seed] = digest
    return dict(traces), digests


def event_totals(rows: dict[tuple[str, int], dict[str, str]], active_from: int) -> tuple[int, int, float, int, int, float]:
    annual: dict[int, tuple[int, dict[str, str]]] = {}
    for (_, season), row in rows.items():
        if season >= active_from and row.get("climateActive", "").lower() == "true":
            year = season // 4
            if year not in annual or season < annual[year][0]:
                annual[year] = (season, row)
    sums = [0.0] * 6
    for _, row in annual.values():
        for offset, (observed, eligible, expected) in enumerate(EVENT_FIELDS):
            sums[offset * 3] += num(row, observed)
            sums[offset * 3 + 1] += num(row, eligible)
            sums[offset * 3 + 2] += num(row, expected)
    return (int(sums[0]), int(sums[1]), sums[2], int(sums[3]), int(sums[4]), sums[5])


def mortality(rows: dict[tuple[str, int], dict[str, str]], start: int, end: int) -> dict[str, int]:
    result = {name: 0 for name in DEATH_FIELDS}
    for (_, season), row in rows.items():
        if start <= season <= end:
            for name in DEATH_FIELDS:
                result[name] += int(num(row, name))
    return result


def ratio(observed: int, expected: float) -> str:
    return f"{observed / expected:.3f}x" if expected > 0 else "—"


def report(enabled_paths: list[Path], baseline_paths: list[Path]) -> None:
    enabled, enabled_hashes = read_traces(enabled_paths, "enabled")
    baseline, baseline_hashes = read_traces(baseline_paths, "baseline")
    if set(enabled) != set(baseline):
        raise ValueError(f"seed sets differ: enabled={sorted(enabled)}, baseline={sorted(baseline)}")

    deltas: list[int] = []
    enabled_total = baseline_total = 0
    enabled_starvation = baseline_starvation = 0
    event_sum = [0.0] * 6
    print("E8 climate trace comparison — paired diagnostics, not acceptance by themselves")
    print("seed\tactive_season\tcommon_end\tdrought obs/exp\tflood obs/exp\tenabled deaths\tbaseline deaths\tdelta\tstarvation enabled/base")
    for seed in sorted(enabled, key=int):
        e_rows, b_rows = enabled[seed], baseline[seed]
        e_active = [season for (_, season), row in e_rows.items() if row.get("climateActive", "").lower() == "true"]
        b_active = [season for (_, season), row in b_rows.items() if row.get("climateActive", "").lower() == "true"]
        if not e_active or not b_active:
            print(f"{seed}\t—\t—\tno active window\t—\t—\t—\t—\t—")
            continue
        start = max(min(e_active), min(b_active))
        end = min(max(season for _, season in e_rows), max(season for _, season in b_rows))
        if start > end:
            print(f"{seed}\t{start}\t{end}\tno common active window\t—\t—\t—\t—\t—")
            continue
        e_event = event_totals(e_rows, start)
        b_event = event_totals(b_rows, start)
        e_deaths, b_deaths = mortality(e_rows, start, end), mortality(b_rows, start, end)
        e_all, b_all = sum(e_deaths.values()), sum(b_deaths.values())
        delta = e_all - b_all
        enabled_total += e_all
        baseline_total += b_all
        enabled_starvation += e_deaths["deathsStarvation"]
        baseline_starvation += b_deaths["deathsStarvation"]
        deltas.append(delta)
        for index, value in enumerate(e_event):
            event_sum[index] += value
        print(
            f"{seed}\t{start}\t{end}\t{e_event[0]}/{e_event[2]:.2f} ({ratio(e_event[0], e_event[2])})"
            f"\t{e_event[3]}/{e_event[5]:.2f} ({ratio(e_event[3], e_event[5])})"
            f"\t{e_all}\t{b_all}\t{delta:+d}\t{e_deaths['deathsStarvation']}/{b_deaths['deathsStarvation']}"
        )

    if not deltas:
        raise ValueError("no paired active-climate windows were available")
    print("\nPooled results")
    print(f"  seeds paired: {len(deltas)}; enabled files SHA-256: {', '.join(sorted(set(enabled_hashes.values())))}")
    print(f"  baseline files SHA-256: {', '.join(sorted(set(baseline_hashes.values())))}")
    print(f"  drought regions: {int(event_sum[0])}/{int(event_sum[1])} eligible; expected {event_sum[2]:.2f}; observed/expected {ratio(int(event_sum[0]), event_sum[2])}")
    print(f"  flooded river systems: {int(event_sum[3])}/{int(event_sum[4])} eligible; expected {event_sum[5]:.2f}; observed/expected {ratio(int(event_sum[3]), event_sum[5])}")
    print(f"  all-cause deaths enabled/baseline: {enabled_total}/{baseline_total}; paired delta {enabled_total - baseline_total:+d}; per-seed delta median {statistics.median(deltas):+.1f}")
    print(f"  starvation deaths enabled/baseline: {enabled_starvation}/{baseline_starvation}; paired delta {enabled_starvation - baseline_starvation:+d}")
    print("  Interpret mortality differences cautiously: event changes alter the simulation path; use broad paired seeds and the documented hazard bound before acceptance.")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", action="append", required=True, type=Path, help="baseline-climate ModernMatch CSV (repeat per seed/shard)")
    parser.add_argument("enabled", nargs="+", type=Path, help="climate-enabled ModernMatch CSV(s)")
    args = parser.parse_args()
    report(args.enabled, args.baseline)


if __name__ == "__main__":
    main()
