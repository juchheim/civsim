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
import math
import statistics
from collections import defaultdict
from pathlib import Path


DEATH_FIELDS = (
    "deathsEndemic", "deathsEpidemic", "deathsStarvation", "deathsExposure",
    "deathsInjury", "deathsPredators", "deathsViolence", "deathsSenescence",
    "deathsNuclearStrike", "deathsNuclearFallout",
)
EXPECTED_HAZARD_FIELDS = (
    "expectedHazardEndemic", "expectedHazardEpidemic", "expectedHazardStarvation",
    "expectedHazardExposure", "expectedHazardInjury", "expectedHazardPredators",
    "expectedHazardViolence", "expectedHazardSenescence", "expectedHazardNuclearFallout",
    "expectedHazardAllCause",
)
EVENT_FIELDS = (
    ("droughtRegionsThisYear", "eligibleDroughtRegionsThisYear", "expectedDroughtRegionsThisYear"),
    ("floodedRiverSystemsThisYear", "eligibleRiverSystemsThisYear", "expectedFloodedRiverSystemsThisYear"),
)
CLIMATE_LEDGER_FIELDS = (
    "climateLedgerStress", "climateAnnualEmissions",
    "climateEmissionsAppliedAtBoundary", "climateNuclearPulseThisSeason",
)
PUBLIC_CLIMATE_FIELDS = (
    "climateActive", "climateStress", "climateAnnualEmissions",
    "droughtChancePermille", "floodChancePermille",
    "droughtRegionsThisYear", "eligibleDroughtRegionsThisYear", "expectedDroughtRegionsThisYear",
    "floodedRiverSystemsThisYear", "eligibleRiverSystemsThisYear", "expectedFloodedRiverSystemsThisYear",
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


def expected_hazard_totals(rows: dict[tuple[str, int], dict[str, str]], start: int, end: int) -> dict[str, float] | None:
    """Sum whole-world expected hazard over seasons, deduplicating its repeated seat rows."""
    by_season: dict[int, dict[str, str]] = {}
    for (_, season), row in rows.items():
        if not start <= season <= end:
            continue
        if any(name not in row or row[name] == "" for name in EXPECTED_HAZARD_FIELDS):
            return None
        prior = by_season.get(season)
        if prior is None:
            by_season[season] = row
        elif any(prior[name] != row[name] for name in EXPECTED_HAZARD_FIELDS):
            raise ValueError(f"whole-world expected hazards differ between seat rows in season {season}")
    if not by_season:
        return None
    if set(by_season) != set(range(start, end + 1)):
        return None
    return {name: sum(num(row, name) for row in by_season.values()) for name in EXPECTED_HAZARD_FIELDS}


def climate_ledger_diagnostics(rows: dict[tuple[str, int], dict[str, str]]) -> tuple[int, int, int, int] | None:
    """Check shared telemetry and the per-season emissions/pulse stress recurrence."""
    if not rows or any(name not in next(iter(rows.values())) for name in CLIMATE_LEDGER_FIELDS):
        return None
    by_season: dict[int, list[dict[str, str]]] = defaultdict(list)
    for (_, season), row in rows.items():
        by_season[season].append(row)

    shared_checks = shared_mismatches = 0
    recurrence_checks = recurrence_mismatches = 0
    ordered = sorted(by_season)
    for season in ordered:
        seats = by_season[season]
        reference = seats[0]
        for row in seats:
            shared_checks += 1
            if any(row[name] != reference[name] for name in CLIMATE_LEDGER_FIELDS):
                shared_mismatches += 1
            stress = num(row, "climateLedgerStress")
            pulse = num(row, "climateNuclearPulseThisSeason")
            applied = num(row, "climateEmissionsAppliedAtBoundary")
            if stress < -1e-7 or stress > 1.0000001 or pulse < -1e-7 or applied < -1e-7:
                recurrence_mismatches += 1

        if season - 1 not in by_season or season + 1 not in by_season:
            continue
        prior = by_season[season - 1][0]
        row = seats[0]
        previous_stress = num(prior, "climateLedgerStress")
        emissions = num(row, "climateEmissionsAppliedAtBoundary")
        expected = previous_stress
        # ModernMatch writes Economy.SeasonsCompleted after the season-end
        # update, so the internal 0-based season 3 boundary appears as row 4.
        if season % 4 == 0:
            expected = min(1.0, max(0.0, expected * 0.99 + emissions / 10_000.0))
        # A strike adds stress in Politics after the economy update; its pulse
        # is exposed by climateNuclearPulseThisSeason on the following row.
        pulse = num(by_season[season + 1][0], "climateNuclearPulseThisSeason")
        expected = min(1.0, max(0.0, expected + pulse))
        recurrence_checks += 1
        if abs(expected - num(row, "climateLedgerStress")) > 2e-7:
            recurrence_mismatches += 1
    return shared_checks, shared_mismatches, recurrence_checks, recurrence_mismatches


def public_climate_diagnostics(
    rows: dict[tuple[str, int], dict[str, str]], *, events_at_baseline: bool,
) -> tuple[int, int, int, int] | None:
    """Check shared public climate columns, displayed stress bounds, odds, and event accounting."""
    if not rows:
        return None
    available = set(next(iter(rows.values())))
    if not set(PUBLIC_CLIMATE_FIELDS).issubset(available):
        return None

    by_season: dict[int, list[dict[str, str]]] = defaultdict(list)
    for (_, season), row in rows.items():
        by_season[season].append(row)

    shared_checks = shared_mismatches = value_checks = value_mismatches = 0
    annual_event_values: dict[int, tuple[str, ...]] = {}
    annual_first_rows: dict[int, dict[str, str]] = {}
    for season in sorted(by_season):
        seats = by_season[season]
        reference = seats[0]
        for row in seats:
            shared_checks += 1
            if any(row[name] != reference[name] for name in PUBLIC_CLIMATE_FIELDS):
                shared_mismatches += 1

        row = reference
        stress = num(row, "climateStress")
        annual_emissions = num(row, "climateAnnualEmissions")
        drought_chance = int(num(row, "droughtChancePermille"))
        flood_chance = int(num(row, "floodChancePermille"))
        value_checks += 1
        if stress < -1e-7 or stress > 1.0000001 or annual_emissions < -1e-7:
            value_mismatches += 1
        if not 0 <= drought_chance <= 1000 or not 0 <= flood_chance <= 1000:
            value_mismatches += 1

        if events_at_baseline or row["climateActive"].lower() != "true":
            expected_drought = (80, 80)
            expected_flood = (50, 50)
        else:
            # climateStress is printed to two decimals; allow all underlying values
            # that round to that display before deriving the integer permille odds.
            stress_low = max(0.0, stress - 0.0050001)
            stress_high = min(1.0, stress + 0.0050001)
            expected_drought = (
                math.floor(80 * (1 + 0.5 * stress_low)),
                math.floor(80 * (1 + 0.5 * stress_high)),
            )
            expected_flood = (
                math.floor(50 * (1 + 0.5 * stress_low)),
                math.floor(50 * (1 + 0.5 * stress_high)),
            )
        if not expected_drought[0] <= drought_chance <= expected_drought[1]:
            value_mismatches += 1
        if not expected_flood[0] <= flood_chance <= expected_flood[1]:
            value_mismatches += 1

        year = season // 4
        annual = (
            row["droughtRegionsThisYear"], row["eligibleDroughtRegionsThisYear"], row["expectedDroughtRegionsThisYear"],
            row["floodedRiverSystemsThisYear"], row["eligibleRiverSystemsThisYear"], row["expectedFloodedRiverSystemsThisYear"],
        )
        prior = annual_event_values.get(year)
        if prior is None:
            annual_event_values[year] = annual
            annual_first_rows[year] = row
        elif prior != annual:
            value_mismatches += 1
            value_checks += 1

    # Event summaries are cached once per simulation year. Compare their expected
    # counts to the odds at the first recorded season of that year, since a
    # nuclear pulse can change world stress (and current odds) later in the year.
    for row in annual_first_rows.values():
        drought_chance = int(num(row, "droughtChancePermille"))
        flood_chance = int(num(row, "floodChancePermille"))
        drought_observed = int(num(row, "droughtRegionsThisYear"))
        drought_eligible = int(num(row, "eligibleDroughtRegionsThisYear"))
        drought_expected = num(row, "expectedDroughtRegionsThisYear")
        flood_observed = int(num(row, "floodedRiverSystemsThisYear"))
        flood_eligible = int(num(row, "eligibleRiverSystemsThisYear"))
        flood_expected = num(row, "expectedFloodedRiverSystemsThisYear")
        value_checks += 1
        if (drought_eligible < 0 or not 0 <= drought_observed <= drought_eligible
                or abs(drought_expected - drought_eligible * drought_chance / 1000) > 0.011
                or flood_eligible < 0 or not 0 <= flood_observed <= flood_eligible
                or flood_expected < -0.011
                or flood_expected > flood_eligible * flood_chance / 1000 + 0.011):
            value_mismatches += 1

    return shared_checks, shared_mismatches, value_checks, value_mismatches


def ratio(observed: int, expected: float) -> str:
    return f"{observed / expected:.3f}x" if expected > 0 else "—"


def report(enabled_paths: list[Path], baseline_paths: list[Path]) -> None:
    enabled, enabled_hashes = read_traces(enabled_paths, "enabled")
    baseline, baseline_hashes = read_traces(baseline_paths, "baseline")
    if set(enabled) != set(baseline):
        raise ValueError(f"seed sets differ: enabled={sorted(enabled)}, baseline={sorted(baseline)}")

    climate_failures = 0
    for label, traces in (("enabled", enabled), ("baseline", baseline)):
        public = [
            result for rows in traces.values()
            if (result := public_climate_diagnostics(rows, events_at_baseline=label == "baseline")) is not None
        ]
        if not public:
            print(f"  {label} public climate consistency: required columns unavailable in these traces")
        else:
            public_shared_checks = sum(result[0] for result in public)
            public_shared_mismatches = sum(result[1] for result in public)
            public_value_checks = sum(result[2] for result in public)
            public_value_mismatches = sum(result[3] for result in public)
            climate_failures += public_shared_mismatches + public_value_mismatches
            print(f"  {label} public climate consistency: shared-world checks {public_shared_checks}, mismatches {public_shared_mismatches}; "
                  f"stress/odds/event checks {public_value_checks}, mismatches {public_value_mismatches}")

        ledger = [result for rows in traces.values() if (result := climate_ledger_diagnostics(rows)) is not None]
        if not ledger:
            print(f"  {label} climate ledger recurrence: telemetry unavailable in these traces")
            continue
        shared_checks = sum(result[0] for result in ledger)
        shared_mismatches = sum(result[1] for result in ledger)
        recurrence_checks = sum(result[2] for result in ledger)
        recurrence_mismatches = sum(result[3] for result in ledger)
        climate_failures += shared_mismatches + recurrence_mismatches
        print(f"  {label} climate ledger: shared-world checks {shared_checks}, mismatches {shared_mismatches}; "
              f"stress recurrence checks {recurrence_checks}, mismatches {recurrence_mismatches}")

    deltas: list[int] = []
    enabled_total = baseline_total = 0
    enabled_starvation = baseline_starvation = 0
    enabled_cause_deaths = {name: 0 for name in DEATH_FIELDS}
    baseline_cause_deaths = {name: 0 for name in DEATH_FIELDS}
    enabled_hazards = {name: 0.0 for name in EXPECTED_HAZARD_FIELDS}
    baseline_hazards = {name: 0.0 for name in EXPECTED_HAZARD_FIELDS}
    hazard_seed_count = 0
    event_sum = [0.0] * 6
    print("E8 climate trace comparison — paired diagnostics, not acceptance by themselves")
    print("seed\tactive_season\tcommon_end\tdrought obs/exp\tflood obs/exp\tenabled deaths\tbaseline deaths\tdeath delta\tobserved starvation enabled/base")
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
        e_hazards = expected_hazard_totals(e_rows, start, end)
        b_hazards = expected_hazard_totals(b_rows, start, end)
        e_all, b_all = sum(e_deaths.values()), sum(b_deaths.values())
        delta = e_all - b_all
        enabled_total += e_all
        baseline_total += b_all
        enabled_starvation += e_deaths["deathsStarvation"]
        baseline_starvation += b_deaths["deathsStarvation"]
        for name in DEATH_FIELDS:
            enabled_cause_deaths[name] += e_deaths[name]
            baseline_cause_deaths[name] += b_deaths[name]
        deltas.append(delta)
        for index, value in enumerate(e_event):
            event_sum[index] += value
        print(
            f"{seed}\t{start}\t{end}\t{e_event[0]}/{e_event[2]:.2f} ({ratio(e_event[0], e_event[2])})"
            f"\t{e_event[3]}/{e_event[5]:.2f} ({ratio(e_event[3], e_event[5])})"
            f"\t{e_all}\t{b_all}\t{delta:+d}\t{e_deaths['deathsStarvation']}/{b_deaths['deathsStarvation']}"
        )
        cause_summary = ", ".join(
            f"{name.removeprefix('deaths')}={e_deaths[name]}/{b_deaths[name]}({e_deaths[name] - b_deaths[name]:+d})"
            for name in DEATH_FIELDS
        )
        print(f"  observed deaths by cause (enabled/baseline/delta): {cause_summary}")
        if e_hazards is not None and b_hazards is not None:
            hazard_seed_count += 1
            for name in EXPECTED_HAZARD_FIELDS:
                enabled_hazards[name] += e_hazards[name]
                baseline_hazards[name] += b_hazards[name]
            # This paired hazard delta is the climate-attribution estimate. It is
            # expressed in expected deaths, separate from realized starvation
            # deaths, and never reclassifies a baseline starvation death.
            climate_starvation_hazard_increment = (
                e_hazards["expectedHazardStarvation"] - b_hazards["expectedHazardStarvation"]
            )
            baseline_all_hazard = b_hazards["expectedHazardAllCause"]
            share = 100.0 * climate_starvation_hazard_increment / baseline_all_hazard if baseline_all_hazard > 0 else 0.0
            print(
                f"  expected hazards: all cause {e_hazards['expectedHazardAllCause']:.2f}/"
                f"{b_hazards['expectedHazardAllCause']:.2f}; starvation {e_hazards['expectedHazardStarvation']:.2f}/"
                f"{b_hazards['expectedHazardStarvation']:.2f}; modeled climate-attributable expected starvation-hazard "
                f"increment {climate_starvation_hazard_increment:+.2f} ({share:+.3f}% of baseline all-cause expected hazard)"
            )
            hazard_cause_delta = ", ".join(
                f"{name.removeprefix('expectedHazard')}={e_hazards[name] - b_hazards[name]:+.2f}"
                for name in EXPECTED_HAZARD_FIELDS if name != "expectedHazardAllCause"
            )
            print(f"  paired expected-hazard increments by cause (enabled minus baseline): {hazard_cause_delta}")

    if not deltas:
        raise ValueError("no paired active-climate windows were available")
    print("\nPooled results")
    print(f"  seeds paired: {len(deltas)}; enabled files SHA-256: {', '.join(sorted(set(enabled_hashes.values())))}")
    print(f"  baseline files SHA-256: {', '.join(sorted(set(baseline_hashes.values())))}")
    print(f"  drought regions: {int(event_sum[0])}/{int(event_sum[1])} eligible; expected {event_sum[2]:.2f}; observed/expected {ratio(int(event_sum[0]), event_sum[2])}")
    print(f"  flooded river systems: {int(event_sum[3])}/{int(event_sum[4])} eligible; expected {event_sum[5]:.2f}; observed/expected {ratio(int(event_sum[3]), event_sum[5])}")
    print(f"  all-cause deaths enabled/baseline: {enabled_total}/{baseline_total}; paired delta {enabled_total - baseline_total:+d}; per-seed delta median {statistics.median(deltas):+.1f}")
    print(f"  starvation deaths enabled/baseline: {enabled_starvation}/{baseline_starvation}; paired delta {enabled_starvation - baseline_starvation:+d}")
    print("  observed deaths by cause (enabled / baseline / delta):")
    for name in DEATH_FIELDS:
        enabled_count = enabled_cause_deaths[name]
        baseline_count = baseline_cause_deaths[name]
        print(f"    {name.removeprefix('deaths')}: {enabled_count} / {baseline_count} / {enabled_count - baseline_count:+d}")
    if hazard_seed_count:
        climate_starvation_hazard_increment = (
            enabled_hazards["expectedHazardStarvation"] - baseline_hazards["expectedHazardStarvation"]
        )
        baseline_all = baseline_hazards["expectedHazardAllCause"]
        share = 100.0 * climate_starvation_hazard_increment / baseline_all if baseline_all > 0 else 0.0
        print(
            f"  paired expected hazards ({hazard_seed_count} seeds): starvation enabled/baseline "
            f"{enabled_hazards['expectedHazardStarvation']:.2f}/{baseline_hazards['expectedHazardStarvation']:.2f}; "
            f"modeled climate-attributable expected starvation-hazard increment {climate_starvation_hazard_increment:+.2f}; all-cause "
            f"{enabled_hazards['expectedHazardAllCause']:.2f}/{baseline_all:.2f}; "
            f"increment is {share:+.3f}% of baseline all-cause expected hazard"
        )
        print("  paired expected-hazard increments by cause (enabled minus baseline):")
        for name in EXPECTED_HAZARD_FIELDS:
            if name == "expectedHazardAllCause":
                continue
            print(f"    {name.removeprefix('expectedHazard')}: "
                  f"{enabled_hazards[name] - baseline_hazards[name]:+.2f}")
        print("  This increment is a paired expected-hazard estimate, not a count of observed deaths or an individual death-cause label. "
              "Observed deathsStarvation remains unchanged; baseline starvation is not attributed to climate stress.")
    else:
        print("  Expected-hazard columns are unavailable in these traces; rerun with a harness that emits them for the 09 §10.5 review.")
    print("  Interpret mortality differences cautiously: event changes alter the simulation path; use broad paired seeds and the documented hazard bound before acceptance.")
    if climate_failures:
        raise ValueError(f"climate diagnostics failed: {climate_failures} invariant mismatches")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", action="append", required=True, type=Path, help="baseline-climate ModernMatch CSV (repeat per seed/shard)")
    parser.add_argument("enabled", nargs="+", type=Path, help="climate-enabled ModernMatch CSV(s)")
    args = parser.parse_args()
    report(args.enabled, args.baseline)


if __name__ == "__main__":
    main()
