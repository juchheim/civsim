#!/usr/bin/env python3
"""Report exact conservation and topology coverage in Modern power-ledger CSVs.

Usage: python3 e8_power_trace_report.py TRACE.csv [TRACE.csv ...]

Raw columns are signed Q32.32 Fix64 values. This report checks the recorded
conservation residual, source-output identity, and fixed-point coverage product
without converting values to floating point until display time. It describes
observed traces; one or more passing traces do not establish power balance.
"""
from __future__ import annotations

import argparse
import csv
import statistics
from collections import defaultdict
from pathlib import Path


SCALE = 1 << 32
REQUIRED = {
    "seed", "civ", "season", "loadDemandRaw", "sourceDemandRaw", "availableCapacityRaw",
    "hydroOutputRaw", "reactorOutputRaw", "fossilOutputRaw",
    "deliveredPowerRaw", "lineLossRaw", "conservationErrorRaw",
    "coverageRaw", "connectedSettlements", "connectedLines", "cutLines",
}
SOURCES = ("hydroOutputRaw", "reactorOutputRaw", "fossilOutputRaw")


def raw(row: dict[str, str], field: str) -> int:
    return int(row[field])


def units(value: int | float) -> str:
    return f"{value / SCALE:.4f}"


def summarize(path: Path) -> tuple[int, int]:
    with path.open(newline="", encoding="utf-8") as source:
        reader = csv.DictReader(source)
        missing = REQUIRED.difference(reader.fieldnames or [])
        if missing:
            raise ValueError(f"{path}: missing columns: {', '.join(sorted(missing))}")
        rows = list(reader)

    groups: dict[tuple[str, str], list[dict[str, str]]] = defaultdict(list)
    for row in rows:
        groups[(row["seed"], row["civ"])].append(row)

    residual_errors = 0
    source_identity_errors = 0
    coverage_identity_errors = 0
    source_coverage_errors = 0
    energized_rows = 0
    positive_capacity_rows = 0
    delivered_rows = 0
    connected_rows = 0
    cut_rows = 0
    source_counts = {field: 0 for field in SOURCES}

    for row in rows:
        outputs = sum(raw(row, field) for field in SOURCES)
        delivered = raw(row, "deliveredPowerRaw")
        loss = raw(row, "lineLossRaw")
        demand = raw(row, "loadDemandRaw")
        source_demand = raw(row, "sourceDemandRaw")
        coverage = raw(row, "coverageRaw")
        residual_errors += raw(row, "conservationErrorRaw") != 0
        source_identity_errors += outputs != delivered + loss
        coverage_identity_errors += ((coverage * demand) >> 32) != delivered
        source_coverage_errors += ((coverage * source_demand) >> 32) != outputs
        energized_rows += outputs > 0
        positive_capacity_rows += raw(row, "availableCapacityRaw") > 0
        delivered_rows += delivered > 0
        connected_rows += raw(row, "connectedLines") > 0
        cut_rows += raw(row, "cutLines") > 0
        for field in SOURCES:
            source_counts[field] += raw(row, field) > 0

    seeds = sorted({seed for seed, _ in groups})
    print(f"{path}: {len(rows)} rows, {len(seeds)} seed(s), {len(groups)} seed/civilization groups")
    print(
        "  rows: demand>0={} capacity>0={} source-output>0={} delivered>0={} "
        "connected-lines>0={} cut-lines>0={}".format(
            sum(raw(row, "loadDemandRaw") > 0 for row in rows),
            positive_capacity_rows, energized_rows, delivered_rows, connected_rows, cut_rows,
        )
    )
    print(
        "  exact failures: residual={} output=delivered+loss={} "
        "delivered=coverage*load={} output=coverage*source-demand={}".format(
            residual_errors, source_identity_errors, coverage_identity_errors, source_coverage_errors,
        )
    )
    print("  source rows: " + ", ".join(f"{field.removesuffix('OutputRaw').lower()}={count}" for field, count in source_counts.items()))

    for (seed, civ), group in sorted(groups.items()):
        energized = [row for row in group if sum(raw(row, field) for field in SOURCES) > 0]
        coverages = [raw(row, "coverageRaw") / SCALE for row in energized]
        generated = sum(sum(raw(row, field) for field in SOURCES) for row in group)
        delivered = sum(raw(row, "deliveredPowerRaw") for row in group)
        loss = sum(raw(row, "lineLossRaw") for row in group)
        sources = "/".join(name for field, name in zip(SOURCES, ("H", "R", "F"))
                            if any(raw(row, field) > 0 for row in group)) or "—"
        coverage_summary = (
            f"coverage min/median/max={min(coverages):.4f}/{statistics.median(coverages):.4f}/{max(coverages):.4f}"
            if coverages else "coverage —"
        )
        print(
            f"  seed {seed} civ {civ}: {len(group)} rows; sources {sources}; "
            f"generated/delivered/loss={units(generated)}/{units(delivered)}/{units(loss)}; "
            f"energized={len(energized)}; {coverage_summary}"
        )

    exact_failures = residual_errors + source_identity_errors + coverage_identity_errors + source_coverage_errors
    return len(rows), exact_failures


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("traces", nargs="+", type=Path)
    args = parser.parse_args()
    total_rows = 0
    total_failures = 0
    for path in args.traces:
        rows, failures = summarize(path)
        total_rows += rows
        total_failures += failures
    print(f"Total: {total_rows} rows; {total_failures} exact ledger identity failure(s).")
    return 1 if total_failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
