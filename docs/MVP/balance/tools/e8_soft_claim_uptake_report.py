#!/usr/bin/env python3
"""Summarize per-seat broadcast-studio uptake and soft-claim outcomes.

Usage: python3 e8_soft_claim_uptake_report.py MODERN_MATCH.csv [MODERN_MATCH.csv ...]

This is a measurement report only. It does not impose an acceptance threshold.
"""
from __future__ import annotations

import argparse
import csv
from dataclasses import dataclass, field
from pathlib import Path


REQUIRED_FIELDS = {
    "seed", "civ", "season", "key8", "settlements",
    "broadcastStudios", "staffedBroadcastStudios",
    "softClaimedSettlements", "maxSoftClaimPressure",
}


def integer(row: dict[str, str], name: str, path: Path, line: int) -> int:
    try:
        value = int(row[name])
    except (KeyError, ValueError) as error:
        raise ValueError(f"{path}:{line}: {name} is not an integer") from error
    if value < 0:
        raise ValueError(f"{path}:{line}: {name} is negative")
    return value


def is_key8(row: dict[str, str], path: Path, line: int) -> bool:
    value = row.get("key8", "").strip().lower()
    if value not in {"true", "false"}:
        raise ValueError(f"{path}:{line}: key8 must be true or false")
    return value == "true"


@dataclass(frozen=True)
class Sample:
    season: int
    key8: bool
    settlements: int
    built: int
    staffed: int
    claimed: int
    pressure: int


@dataclass
class Seat:
    samples: list[Sample] = field(default_factory=list)


def read_traces(paths: list[Path]) -> dict[tuple[int, int], Seat]:
    seats: dict[tuple[int, int], Seat] = {}
    seen_samples: set[tuple[int, int, int]] = set()
    seen_paths: set[Path] = set()
    for path in paths:
        resolved = path.expanduser().resolve()
        if resolved in seen_paths:
            raise ValueError(f"duplicate trace path: {path}")
        seen_paths.add(resolved)
        with resolved.open(newline="", encoding="utf-8") as source:
            reader = csv.DictReader(source)
            missing = REQUIRED_FIELDS.difference(reader.fieldnames or [])
            if missing:
                raise ValueError(f"{resolved}: missing required columns: {', '.join(sorted(missing))}")
            for line, row in enumerate(reader, start=2):
                seed = integer(row, "seed", resolved, line)
                civ = integer(row, "civ", resolved, line)
                season = integer(row, "season", resolved, line)
                key = seed, civ, season
                if key in seen_samples:
                    raise ValueError(f"{resolved}:{line}: duplicate sample seed={seed} civ={civ} season={season}")
                seen_samples.add(key)
                settlements = integer(row, "settlements", resolved, line)
                built = integer(row, "broadcastStudios", resolved, line)
                staffed = integer(row, "staffedBroadcastStudios", resolved, line)
                claimed = integer(row, "softClaimedSettlements", resolved, line)
                pressure = integer(row, "maxSoftClaimPressure", resolved, line)
                if staffed > built:
                    raise ValueError(f"{resolved}:{line}: staffedBroadcastStudios exceeds broadcastStudios")
                if claimed > settlements:
                    raise ValueError(f"{resolved}:{line}: softClaimedSettlements exceeds settlements")
                if pressure > 15:
                    raise ValueError(f"{resolved}:{line}: maxSoftClaimPressure exceeds the 15-point cap")
                seats.setdefault((seed, civ), Seat()).samples.append(
                    Sample(season, is_key8(row, resolved, line), settlements, built, staffed, claimed, pressure)
                )
    for seat in seats.values():
        seat.samples.sort(key=lambda sample: sample.season)
    return seats


def summarize(seats: dict[tuple[int, int], Seat]) -> int:
    if not seats:
        print("M-T6 studio uptake: NO DATA (no modern-match seat rows)")
        return 2

    built_seats = staffed_seats = pressured_seats = claimed_seats = 0
    peak_pressure = 0
    print("M-T6 broadcast studios and soft-claim outcomes by seat (no threshold applied)")
    print("seed civ rows KEY8 firstStudioSeason studioLag firstStaffedSeason staffedLag firstPressureSeason pressureLag firstClaimedSeason claimedLag built@KEY8 staffed@KEY8 builtFinal staffedFinal claimedFinal claimedPeak pressureFinal pressurePeak")
    for (seed, civ), seat in sorted(seats.items()):
        samples = seat.samples
        key8_row = next((sample for sample in samples if sample.key8), None)
        key8_season = key8_row.season if key8_row is not None else None
        first_studio = next((sample.season for sample in samples if sample.built > 0), None)
        first_staffed = next((sample.season for sample in samples if sample.staffed > 0), None)
        first_pressure = next((sample.season for sample in samples if sample.pressure > 0), None)
        first_claimed = next((sample.season for sample in samples if sample.claimed > 0), None)
        final = samples[-1]
        claimed_peak = max(sample.claimed for sample in samples)
        pressure_peak = max(sample.pressure for sample in samples)
        built_seats += int(max(sample.built for sample in samples) > 0)
        staffed_seats += int(max(sample.staffed for sample in samples) > 0)
        pressured_seats += int(pressure_peak > 0)
        claimed_seats += int(claimed_peak > 0)
        peak_pressure = max(peak_pressure, pressure_peak)

        def season_label(value: int | None) -> str:
            return "none" if value is None else str(value)

        def lag_label(value: int | None) -> str:
            if value is None or key8_season is None:
                return "NA" if value is not None else "none"
            return f"{value - key8_season:+d}"

        built_at_key8 = key8_row.built if key8_row is not None else "NA"
        staffed_at_key8 = key8_row.staffed if key8_row is not None else "NA"
        print(f"{seed} {civ} {len(samples)} {key8_season if key8_season is not None else 'NA'} "
              f"{season_label(first_studio)} {lag_label(first_studio)} "
              f"{season_label(first_staffed)} {lag_label(first_staffed)} "
              f"{season_label(first_pressure)} {lag_label(first_pressure)} "
              f"{season_label(first_claimed)} {lag_label(first_claimed)} "
              f"{built_at_key8} {staffed_at_key8} {final.built} {final.staffed} "
              f"{final.claimed} {claimed_peak} {final.pressure} {pressure_peak}")

    count = len(seats)
    print(f"  seats with any studio: {built_seats}/{count}; with any staffed studio: {staffed_seats}/{count}")
    print(f"  seats with any soft-claim pressure: {pressured_seats}/{count}; with any claimed settlement: {claimed_seats}/{count}; peak pressure={peak_pressure}")
    print("  interpretation: pressure can be zero when a studio is absent/unstaffed or no rival settlement is in range; studio counts disambiguate those states.")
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
