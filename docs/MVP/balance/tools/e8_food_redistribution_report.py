#!/usr/bin/env python3
"""Summarize opt-in Modern food redistribution diagnostics from match CSVs.

Pair requests and pair counts accumulate across repeated phases, passes, and
seasons. They are not unique unmet demand or transferable volume. At-trim
room-eligible counts only require positive receiver headroom; they do not sum
that headroom or prove that the transfer method could move the donor's excess.
"""
from __future__ import annotations

import argparse
import csv
from collections import Counter
from dataclasses import dataclass
from pathlib import Path


@dataclass
class TrimSnapshot:
    stock: float
    need: float
    reserve: float
    capacity: float
    excess: float
    surplus: float
    hungry_pairs: int
    reachable_pairs: int
    eligible_pairs: int
    eligible_deficit: float
    rail_eligible_pairs: int
    truck_eligible_pairs: int
    fuel_available: float
    truck_food_capacity_sum: float
    fuel_rejected_pairs: int
    food_lost_to_cap: float
    room_eligible_pairs: int | None
    feasible_movable: float | None
    feasible_cap_loss_overlap: float | None
    feasibility_gate_mask: int | None
    transfer_mode_mask: int | None
    receiver_not_member_pairs: int | None
    receiver_no_civic_pairs: int | None
    receiver_no_headroom_pairs: int | None
    gov04_distance_rejected_pairs: int | None
    fresh_food_route_rejected_pairs: int | None
    rail_route_pairs: int | None
    truck_route_pairs: int | None
    truck_no_fuel_pairs: int | None
    truck_fuel_available_pairs: int | None
    feasible_movable_raw: int | None
    feasible_cap_loss_overlap_raw: int | None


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
    trim_snapshots: list[TrimSnapshot]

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

    trim_snapshots: list[TrimSnapshot] = []
    if "at" in fields:
        for snapshot_text in fields["at"].split(";"):
            snapshot_parts = snapshot_text.split("/")
            if len(snapshot_parts) not in (16, 17, 19, 30, 32):
                raise ValueError(f"at-trim snapshot has an unexpected field width: {text!r}")
            # The latest format appends exact signed Q32.32 raw values. Parse
            # them as integers before converting the older display fields to
            # float, which cannot preserve all 64-bit raw values.
            display_parts = snapshot_parts[:30] if len(snapshot_parts) == 32 else snapshot_parts
            snapshot = [float(value) for value in display_parts]
            feasible_movable_raw = int(snapshot_parts[30]) if len(snapshot_parts) == 32 else None
            feasible_cap_loss_overlap_raw = int(snapshot_parts[31]) if len(snapshot_parts) == 32 else None
            feasible_movable = snapshot[17] if len(snapshot) >= 19 else None
            feasible_cap_loss_overlap = snapshot[18] if len(snapshot) >= 19 else None
            if feasible_movable_raw is not None:
                feasible_movable = feasible_movable_raw / (1 << 32)
            if feasible_cap_loss_overlap_raw is not None:
                feasible_cap_loss_overlap = feasible_cap_loss_overlap_raw / (1 << 32)
            trim_snapshots.append(TrimSnapshot(
                stock=snapshot[0],
                need=snapshot[1],
                reserve=snapshot[2],
                capacity=snapshot[3],
                excess=snapshot[4],
                surplus=snapshot[5],
                hungry_pairs=int(snapshot[6]),
                reachable_pairs=int(snapshot[7]),
                eligible_pairs=int(snapshot[8]),
                eligible_deficit=snapshot[9],
                rail_eligible_pairs=int(snapshot[10]),
                truck_eligible_pairs=int(snapshot[11]),
                fuel_available=snapshot[12],
                truck_food_capacity_sum=snapshot[13],
                fuel_rejected_pairs=int(snapshot[14]),
                food_lost_to_cap=snapshot[15],
                room_eligible_pairs=int(snapshot[16]) if len(snapshot) >= 17 else None,
                feasible_movable=feasible_movable,
                feasible_cap_loss_overlap=feasible_cap_loss_overlap,
                feasibility_gate_mask=int(snapshot[19]) if len(snapshot) in (30, 32) else None,
                transfer_mode_mask=int(snapshot[20]) if len(snapshot) in (30, 32) else None,
                receiver_not_member_pairs=int(snapshot[21]) if len(snapshot) in (30, 32) else None,
                receiver_no_civic_pairs=int(snapshot[22]) if len(snapshot) in (30, 32) else None,
                receiver_no_headroom_pairs=int(snapshot[23]) if len(snapshot) in (30, 32) else None,
                gov04_distance_rejected_pairs=int(snapshot[24]) if len(snapshot) in (30, 32) else None,
                fresh_food_route_rejected_pairs=int(snapshot[25]) if len(snapshot) in (30, 32) else None,
                rail_route_pairs=int(snapshot[26]) if len(snapshot) in (30, 32) else None,
                truck_route_pairs=int(snapshot[27]) if len(snapshot) in (30, 32) else None,
                truck_no_fuel_pairs=int(snapshot[28]) if len(snapshot) in (30, 32) else None,
                truck_fuel_available_pairs=int(snapshot[29]) if len(snapshot) in (30, 32) else None,
                feasible_movable_raw=feasible_movable_raw,
                feasible_cap_loss_overlap_raw=feasible_cap_loss_overlap_raw,
            ))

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
        trim_snapshots=trim_snapshots,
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
    trim_snapshots = [(sample, snapshot) for sample in samples for snapshot in sample.trim_snapshots]
    exact_trim_opportunities = [
        (sample, snapshot) for sample, snapshot in trim_snapshots
        if snapshot.food_lost_to_cap > 0 and snapshot.excess > 0 and snapshot.surplus > 0
        and snapshot.eligible_pairs > 0 and snapshot.eligible_deficit > 0
        and snapshot.room_eligible_pairs is not None and snapshot.room_eligible_pairs > 0
    ]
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
    if trim_snapshots:
        legacy_room_snapshots = sum(snapshot.room_eligible_pairs is None for _, snapshot in trim_snapshots)
        known_room_eligible_pairs = sum(
            snapshot.room_eligible_pairs or 0 for _, snapshot in trim_snapshots
        )
        print(
            "At-trim observations: "
            f"{len(trim_snapshots):,}; with cap loss, positive pre-trim excess and surplus, and a route-eligible hungry receiver "
            "with positive storage headroom: "
            f"{len(exact_trim_opportunities):,}; legacy snapshots without headroom data: {legacy_room_snapshots:,}."
        )
        print(
            "At-trim hungry / reachable / route-eligible / known room-eligible receiver pairs: "
            f"{sum(snapshot.hungry_pairs for _, snapshot in trim_snapshots):,} / "
            f"{sum(snapshot.reachable_pairs for _, snapshot in trim_snapshots):,} / "
            f"{sum(snapshot.eligible_pairs for _, snapshot in trim_snapshots):,} / "
            f"{known_room_eligible_pairs:,}; one-season need at route-eligible pairs (not headroom-bounded) "
            f"{sum(snapshot.eligible_deficit for _, snapshot in trim_snapshots):,.1f}; rail / truck routes "
            f"{sum(snapshot.rail_eligible_pairs for _, snapshot in trim_snapshots):,} / "
            f"{sum(snapshot.truck_eligible_pairs for _, snapshot in trim_snapshots):,}; truck food-capacity sum "
            f"{sum(snapshot.truck_food_capacity_sum for _, snapshot in trim_snapshots):,.1f}; fuel-rejected pairs "
            f"{sum(snapshot.fuel_rejected_pairs for _, snapshot in trim_snapshots):,}; food lost at trim "
            f"{sum(snapshot.food_lost_to_cap for _, snapshot in trim_snapshots):,.1f}."
        )
        feasible_snapshots = [
            snapshot for _, snapshot in trim_snapshots if snapshot.feasible_movable is not None
        ]
        if feasible_snapshots:
            print(
                "At-trim shared-budget feasible movable capacity / overlap with observed cap loss: "
                f"{sum(snapshot.feasible_movable or 0.0 for snapshot in feasible_snapshots):,.1f} / "
                f"{sum(snapshot.feasible_cap_loss_overlap or 0.0 for snapshot in feasible_snapshots):,.1f} "
                f"rations across {len(feasible_snapshots):,} snapshots; positive overlap in "
                f"{sum((snapshot.feasible_cap_loss_overlap or 0.0) > 0 for snapshot in feasible_snapshots):,}."
            )
        else:
            print("At-trim shared-budget feasible capacity / cap-loss overlap: unavailable (legacy 16/17-value snapshots).")
        reason_snapshots = [snapshot for _, snapshot in trim_snapshots if snapshot.feasibility_gate_mask is not None]
        if reason_snapshots:
            gate_names = (
                "noSurplus", "nonModern", "missingKEY8", "outsideBronze", "noDonorCivic", "donorNotMember",
                "noGOV04OrSupermarkets",
            )
            gate_counts = [
                sum(bool(snapshot.feasibility_gate_mask & (1 << bit)) for snapshot in reason_snapshots)
                for bit in range(len(gate_names))
            ]
            gov04_mode = sum(bool(snapshot.transfer_mode_mask & 1) for snapshot in reason_snapshots)
            supermarket_mode = sum(bool(snapshot.transfer_mode_mask & 2) for snapshot in reason_snapshots)
            def reason_total(attribute: str) -> int:
                return sum(getattr(snapshot, attribute) or 0 for snapshot in reason_snapshots)

            print(
                "At-trim estimator gate snapshots (bits may overlap): "
                + ", ".join(f"{name}={count:,}" for name, count in zip(gate_names, gate_counts))
                + f"; transfer modes GOV04={gov04_mode:,}, supermarkets={supermarket_mode:,}."
            )
            print(
                "At-trim receiver rejection / route pair-observations (repeated across snapshots): "
                f"notMember={reason_total('receiver_not_member_pairs'):,}, "
                f"noCivic={reason_total('receiver_no_civic_pairs'):,}, "
                f"noHeadroom={reason_total('receiver_no_headroom_pairs'):,}, "
                f"GOV04Distance={reason_total('gov04_distance_rejected_pairs'):,}, "
                f"freshFoodRoute={reason_total('fresh_food_route_rejected_pairs'):,}, "
                f"railNoFuel={reason_total('rail_route_pairs'):,}, "
                f"truckRoute={reason_total('truck_route_pairs'):,}, "
                f"truckNoFuel={reason_total('truck_no_fuel_pairs'):,}, "
                f"truckWithFuel={reason_total('truck_fuel_available_pairs'):,}."
            )
    else:
        print("Exact-at-trim observations: none (older traces do not include the optional at= field).")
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
        "Cumulative pair-check requested / eligible-requested / moved food (not unique unmet demand): "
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
