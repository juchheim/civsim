#!/usr/bin/env python3
"""Summarize opt-in Modern food redistribution diagnostics from match CSVs."""
from __future__ import annotations

import argparse
import csv
from collections import Counter
from dataclasses import dataclass
from pathlib import Path


@dataclass
class DonorSample:
    seed: str
    civ: str
    season: str
    donor: int
    phases: str
    donor_values: list[float]
    receiver_values: list[float]
    pair_counts: list[int]
    one_season_deficit: float
    route_counts: list[int]
    rejection_counts: list[int]
    transfers: list[float]
    fuel: list[float]
    fuel_limited_pairs: int
    cap_loss: float

    @property
    def donor_had_surplus(self) -> bool:
        # The last call can have consumed the donor's surplus. maxSurplus retains
        # whether any call in this season observed a positive surplus.
        return self.donor_values[4] > 0

    @property
    def eligible_hungry_receiver(self) -> bool:
        # n = hungry pairs / eligible pairs / eligible pairs with one-season need.
        return self.pair_counts[2] > 0 and self.one_season_deficit > 0

    @property
    def cap_loss_opportunity(self) -> bool:
        return self.donor_had_surplus and self.eligible_hungry_receiver and self.cap_loss > 0


def _numbers(value: str, *, integers: bool = False) -> list[float] | list[int]:
    convert = int if integers else float
    return [convert(item) for item in value.split("/")]


def parse_entry(seed: str, civ: str, season: str, text: str) -> DonorSample:
    donor_text, separator, body = text.partition("{")
    if not separator or not body.endswith("}"):
        raise ValueError(f"malformed foodRedistributionDiag entry: {text!r}")
    try:
        donor = int(donor_text)
    except ValueError as error:
        raise ValueError(f"invalid donor id in foodRedistributionDiag entry: {text!r}") from error

    fields: dict[str, str] = {}
    for item in body[:-1].split(","):
        key, separator, value = item.partition("=")
        if separator:
            fields[key] = value

    required = {"m", "d", "r", "n", "one", "route", "rej", "q", "fuel", "fl", "cap"}
    missing = required.difference(fields)
    if missing:
        raise ValueError(f"diagnostic entry is missing fields: {', '.join(sorted(missing))}")

    donor_values = _numbers(fields["d"])
    receiver_values = _numbers(fields["r"])
    pair_counts = _numbers(fields["n"], integers=True)
    route_counts = _numbers(fields["route"], integers=True)
    rejection_counts = _numbers(fields["rej"], integers=True)
    transfers = _numbers(fields["q"])
    fuel = _numbers(fields["fuel"])
    if (len(donor_values) != 5 or len(receiver_values) != 4 or len(pair_counts) != 3
            or len(route_counts) != 3 or len(rejection_counts) != 6 or len(transfers) != 3 or len(fuel) != 2):
        raise ValueError(f"diagnostic entry has an unexpected field width: {text!r}")

    return DonorSample(
        seed=seed,
        civ=civ,
        season=season,
        donor=donor,
        phases=fields["m"],
        donor_values=donor_values,
        receiver_values=receiver_values,
        pair_counts=pair_counts,
        one_season_deficit=float(fields["one"]),
        route_counts=route_counts,
        rejection_counts=rejection_counts,
        transfers=transfers,
        fuel=fuel,
        fuel_limited_pairs=int(fields["fl"]),
        cap_loss=float(fields["cap"]),
    )


def read_samples(paths: list[Path]) -> tuple[list[DonorSample], int, int]:
    samples: list[DonorSample] = []
    seen_paths: set[Path] = set()
    seat_sources: dict[tuple[str, str], Path] = {}
    total_rows = 0
    rows_with_diagnostics = 0
    for path in paths:
        resolved = path.resolve()
        if resolved in seen_paths:
            raise ValueError(f"duplicate trace file: {path}")
        seen_paths.add(resolved)
        with path.open(newline="", encoding="utf-8") as source:
            reader = csv.DictReader(source)
            required = {"seed", "civ", "season", "foodRedistributionDiag"}
            missing = required.difference(reader.fieldnames or [])
            if missing:
                raise ValueError(f"{path}: missing required columns: {', '.join(sorted(missing))}")
            for row in reader:
                total_rows += 1
                seat = (row["seed"], row["civ"])
                previous = seat_sources.get(seat)
                if previous is not None and previous != resolved:
                    raise ValueError(
                        f"duplicate seed/civ {seat[0]}/{seat[1]} in {previous.name} and {path.name}; "
                        "pass only one complete trace per seat"
                    )
                seat_sources.setdefault(seat, resolved)
                value = row.get("foodRedistributionDiag", "")
                if not value:
                    continue
                rows_with_diagnostics += 1
                for entry in value.split("|"):
                    samples.append(parse_entry(row["seed"], row["civ"], row["season"], entry))
    return samples, total_rows, rows_with_diagnostics


def print_report(samples: list[DonorSample], total_rows: int, rows_with_diagnostics: int) -> None:
    if not samples:
        print(f"No foodRedistributionDiag donor samples found in {total_rows:,} CSV rows.")
        print("Use a ModernMatch capture with --season-samples created after this diagnostic was added.")
        return

    cooccurring = [sample for sample in samples if sample.cap_loss_opportunity]
    surplus_samples = sum(sample.donor_had_surplus for sample in samples)
    eligible_samples = sum(sample.eligible_hungry_receiver for sample in samples)
    cap_samples = sum(sample.cap_loss > 0 for sample in samples)
    phase_counts: Counter[str] = Counter()
    phase_groups: Counter[str] = Counter()
    for sample in samples:
        phase_groups[sample.phases or "-"] += 1
        phase_counts.update(set(sample.phases))

    def total(index: int, attribute: str) -> float:
        return sum(getattr(sample, attribute)[index] for sample in samples)

    print(f"Rows: {total_rows:,}; rows with diagnostics: {rows_with_diagnostics:,}; donor-season entries: {len(samples):,}.")
    print(f"Donor-season entries with max surplus > 0: {surplus_samples:,}; with eligible one-season hungry receivers: {eligible_samples:,}; with cap loss: {cap_samples:,}.")
    print(
        "Key co-occurrence (max surplus > 0, eligible one-season receiver need > 0, and cap loss > 0): "
        f"{len(cooccurring):,} donor-season entries; cap loss there totals "
        f"{sum(sample.cap_loss for sample in cooccurring):,.1f}."
    )
    print(
        "Phase appearances: " + ", ".join(f"{phase}={count:,}" for phase, count in sorted(phase_counts.items()))
        + ". Combined phase sets: "
        + ", ".join(f"{phases or '-'}={count:,}" for phases, count in sorted(phase_groups.items()))
        + "."
    )
    print(
        "Across donor-season entries: eligible receiver pairs "
        f"{sum(sample.pair_counts[1] for sample in samples):,}; one-season-need pairs "
        f"{sum(sample.pair_counts[2] for sample in samples):,}; one-season deficit "
        f"{sum(sample.one_season_deficit for sample in samples):,.1f}."
    )
    print(
        "Requested / eligible-requested / moved food: "
        f"{total(0, 'transfers'):,.1f} / {total(1, 'transfers'):,.1f} / {total(2, 'transfers'):,.1f}."
    )
    print(
        "Land-connected / rail-eligible / truck-eligible route pairs: "
        f"{total(0, 'route_counts'):,.0f} / {total(1, 'route_counts'):,.0f} / {total(2, 'route_counts'):,.0f}."
    )
    rejection_names = ("reach", "surplus", "tech", "land", "vehicle", "fuel")
    rejection_totals = [sum(sample.rejection_counts[index] for sample in samples) for index in range(6)]
    print("Rejected pairs: " + ", ".join(f"{name}={value:,}" for name, value in zip(rejection_names, rejection_totals)) + ".")
    print(
        "Fuel available / used: "
        f"{total(0, 'fuel'):,.1f} / {total(1, 'fuel'):,.1f}; fuel-limited pairs "
        f"{sum(sample.fuel_limited_pairs for sample in samples):,}; cap loss across all donor entries "
        f"{sum(sample.cap_loss for sample in samples):,.1f}."
    )

    if cooccurring:
        print("Largest co-occurring donor-season cap losses (seed/civ/season/donor/phases/cap):")
        for sample in sorted(cooccurring, key=lambda item: item.cap_loss, reverse=True)[:20]:
            print(f"  {sample.seed}/{sample.civ}/{sample.season}/{sample.donor}/{sample.phases}/{sample.cap_loss:.1f}")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("traces", nargs="+", type=Path, help="modern-match CSV trace(s) with foodRedistributionDiag")
    args = parser.parse_args()
    try:
        samples, total_rows, rows_with_diagnostics = read_samples(args.traces)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    print_report(samples, total_rows, rows_with_diagnostics)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
