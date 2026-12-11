#!/usr/bin/env python3
"""Measure grid appearance and +24 coverage in existing ModernMatch CSVs.

Usage: python3 e8_grid_coverage_report.py MODERN_MATCH.csv [MODERN_MATCH.csv ...]

The observation window is the 24 seasons immediately after the first KEY-8
season (+1 through +24). Incomplete windows are reported as incomplete and
are excluded from complete-window counts and coverage summaries. No acceptance
threshold is applied; 12/16 is shown only as the pending owner-choice reference.
"""
from __future__ import annotations

import argparse
import csv
from dataclasses import dataclass, field
from decimal import Decimal, InvalidOperation
from pathlib import Path


REQUIRED_FIELDS = {
    "seed", "civ", "season", "key8", "powerStations", "hydroDams", "reactors",
    "gridCoverage", "gridAvailableCapacity", "gridHydroOutput", "gridReactorOutput",
    "gridFossilOutput",
}
STRUCTURE_FIELDS = ("powerStations", "hydroDams", "reactors")
OUTPUT_FIELDS = ("gridHydroOutput", "gridReactorOutput", "gridFossilOutput")
WINDOW_LENGTH = 24


def integer(row: dict[str, str], name: str, path: Path, line: int) -> int:
    try:
        value = int(row[name])
    except (KeyError, TypeError, ValueError) as error:
        raise ValueError(f"{path}:{line}: {name} is not an integer") from error
    if value < 0:
        raise ValueError(f"{path}:{line}: {name} is negative")
    return value


def decimal(row: dict[str, str], name: str, path: Path, line: int) -> Decimal:
    try:
        value = Decimal(row[name])
    except (KeyError, TypeError, InvalidOperation) as error:
        raise ValueError(f"{path}:{line}: {name} is not numeric") from error
    if not value.is_finite() or value < 0:
        raise ValueError(f"{path}:{line}: {name} must be finite and nonnegative")
    return value


def key8_flag(row: dict[str, str], path: Path, line: int) -> bool:
    value = (row.get("key8") or "").strip().lower()
    if value not in {"true", "false"}:
        raise ValueError(f"{path}:{line}: key8 must be true or false")
    return value == "true"


@dataclass(frozen=True)
class Sample:
    season: int
    key8: bool
    structures: int
    capacity: Decimal
    output: Decimal
    coverage: Decimal

    @property
    def has_source(self) -> bool:
        return self.structures > 0 or self.capacity > 0

    @property
    def has_output(self) -> bool:
        return self.output > 0


@dataclass
class Seat:
    samples: dict[int, Sample] = field(default_factory=dict)


def read_traces(paths: list[Path]) -> dict[tuple[int, int], Seat]:
    seats: dict[tuple[int, int], Seat] = {}
    seen_paths: set[Path] = set()
    for path in paths:
        resolved = path.expanduser().resolve()
        if resolved in seen_paths:
            raise ValueError(f"duplicate trace path: {path}")
        seen_paths.add(resolved)
        with resolved.open(newline="", encoding="utf-8") as source:
            reader = csv.DictReader(source)
            if reader.fieldnames is None:
                raise ValueError(f"{resolved}: missing CSV header")
            if len(reader.fieldnames) != len(set(reader.fieldnames)):
                raise ValueError(f"{resolved}: duplicate CSV column names")
            missing = REQUIRED_FIELDS.difference(reader.fieldnames)
            if missing:
                raise ValueError(f"{resolved}: missing required columns: {', '.join(sorted(missing))}")
            for line, row in enumerate(reader, start=2):
                if None in row and row[None]:
                    raise ValueError(f"{resolved}:{line}: row has more values than the CSV header")
                seed = integer(row, "seed", resolved, line)
                civ = integer(row, "civ", resolved, line)
                season = integer(row, "season", resolved, line)
                seat = seats.setdefault((seed, civ), Seat())
                if season in seat.samples:
                    raise ValueError(f"{resolved}:{line}: duplicate sample seed={seed} civ={civ} season={season}")
                structures = sum(integer(row, field, resolved, line) for field in STRUCTURE_FIELDS)
                capacity = decimal(row, "gridAvailableCapacity", resolved, line)
                outputs = sum((decimal(row, field, resolved, line) for field in OUTPUT_FIELDS), Decimal(0))
                coverage = decimal(row, "gridCoverage", resolved, line)
                if coverage > 1:
                    raise ValueError(f"{resolved}:{line}: gridCoverage is outside [0, 1]")
                seat.samples[season] = Sample(
                    season, key8_flag(row, resolved, line), structures, capacity, outputs, coverage
                )
    return seats


def percentile(values: list[Decimal], fraction: Decimal) -> Decimal:
    ordered = sorted(values)
    position = (len(ordered) - 1) * fraction
    lower = int(position)
    upper = min(lower + 1, len(ordered) - 1)
    weight = position - lower
    return ordered[lower] * (1 - weight) + ordered[upper] * weight


def coverage_summary(label: str, values: list[Decimal]) -> None:
    if not values:
        print(f"  {label}: no measured values")
        return
    print(
        f"  {label}: n={len(values)} min/p25/median/p75/max="
        f"{min(values):.4f}/{percentile(values, Decimal('0.25')):.4f}/"
        f"{percentile(values, Decimal('0.50')):.4f}/"
        f"{percentile(values, Decimal('0.75')):.4f}/{max(values):.4f}"
    )
    bins = (
        ("0", lambda value: value == 0),
        ("(0,.25]", lambda value: 0 < value <= Decimal("0.25")),
        ("(.25,.50]", lambda value: Decimal("0.25") < value <= Decimal("0.50")),
        ("(.50,.75]", lambda value: Decimal("0.50") < value <= Decimal("0.75")),
        ("(.75,1]", lambda value: Decimal("0.75") < value <= 1),
    )
    print("    coverage bins: " + ", ".join(
        f"{name}={sum(matches(value) for value in values)}" for name, matches in bins
    ))


def yes_no_unknown(seen: bool, complete: bool) -> str:
    if seen:
        return "yes"
    return "no" if complete else "?"


def summarize(seats: dict[tuple[int, int], Seat]) -> int:
    if not seats:
        print("M-T3 grid coverage: NO DATA (no ModernMatch seat rows)")
        return 2

    complete_count = no_key8_count = 0
    complete_any_source = complete_any_output = complete_any_either = 0
    partial_source_seen = partial_output_seen = 0
    complete_coverages: list[Decimal] = []
    all_endpoint_coverages: list[Decimal] = []
    incomplete_missing_seasons = 0
    print("M-T3 grid source and coverage measurement (no pass threshold applied)")
    print("window=seasons KEY-8+1..KEY-8+24 inclusive; 12/16 is a pending owner-choice reference only")
    print("seed civ KEY8 window observed/missing source@window output@window firstSourceLag firstOutputLag coverage@+24")

    for (seed, civ), seat in sorted(seats.items()):
        samples = seat.samples
        key8_seasons = [season for season, sample in samples.items() if sample.key8]
        key8_season = min(key8_seasons) if key8_seasons else None
        if key8_season is None:
            no_key8_count += 1
            print(f"{seed} {civ} NA no-KEY8 NA NA NA NA NA NA")
            continue

        expected = list(range(key8_season + 1, key8_season + WINDOW_LENGTH + 1))
        window = [samples[season] for season in expected if season in samples]
        missing = [season for season in expected if season not in samples]
        complete = not missing
        complete_count += complete
        incomplete_missing_seasons += len(missing)
        seen_source = any(sample.has_source for sample in window)
        seen_output = any(sample.has_output for sample in window)
        first_source = next((sample.season for sample in window if sample.has_source), None)
        first_output = next((sample.season for sample in window if sample.has_output), None)
        endpoint = samples.get(key8_season + WINDOW_LENGTH)
        if endpoint is not None:
            all_endpoint_coverages.append(endpoint.coverage)
        if complete:
            complete_any_source += seen_source
            complete_any_output += seen_output
            complete_any_either += seen_source or seen_output
            if endpoint is not None:
                complete_coverages.append(endpoint.coverage)
        else:
            partial_source_seen += seen_source
            partial_output_seen += seen_output

        window_label = "complete" if complete else f"incomplete({len(missing)} missing; first={missing[0]})"
        endpoint_label = f"{endpoint.coverage:.4f}" if endpoint is not None else "missing"
        first_source_lag = str(first_source - key8_season) if first_source is not None else "none"
        first_output_lag = str(first_output - key8_season) if first_output is not None else "none"
        print(
            f"{seed} {civ} s{key8_season} {window_label} {len(window)}/24 "
            f"{yes_no_unknown(seen_source, complete)} {yes_no_unknown(seen_output, complete)} "
            f"{first_source_lag} {first_output_lag} {endpoint_label}"
        )

    count = len(seats)
    print(f"  KEY-8 found: {count - no_key8_count}/{count} seats; no KEY-8 in trace: {no_key8_count}")
    print(f"  complete 24-season windows: {complete_count}/{count - no_key8_count}; missing window seasons total={incomplete_missing_seasons}")
    print(
        f"  complete windows with any source structure/capacity: {complete_any_source}/{complete_count}; "
        f"with any generation output: {complete_any_output}/{complete_count}; "
        f"with either: {complete_any_either}/{complete_count} (12/16 reference only)"
    )
    incomplete_count = count - no_key8_count - complete_count
    print(
        f"  incomplete windows with observed source/output: {partial_source_seen}/{incomplete_count} source, "
        f"{partial_output_seen}/{incomplete_count} output; a missing observation is unknown, not zero"
    )
    coverage_summary("coverage at +24 among complete windows", complete_coverages)
    coverage_summary("coverage at +24 where endpoint row exists (including incomplete windows)", all_endpoint_coverages)
    print("  acceptance=NOT_ASSESSED (measurement only)")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("traces", nargs="+", type=Path)
    args = parser.parse_args()
    try:
        seats = read_traces(args.traces)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    return summarize(seats)


if __name__ == "__main__":
    raise SystemExit(main())
