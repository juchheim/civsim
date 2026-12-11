#!/usr/bin/env python3
"""Summarize live bauxite access and aluminium/alloy fallback in ModernMatch CSVs.

Usage: python3 e8_bauxite_access_report.py TRACE.csv [TRACE.csv ...]

Access counts are interpretable only after the trace records MET-16's survey as
unlocked. This report keeps that distinction explicit and does not apply an
owner-set acceptance threshold.
"""
from __future__ import annotations

import argparse
import csv
from collections import Counter
from pathlib import Path


def integer(row: dict[str, str] | None, field: str) -> int | None:
    if row is None or not row.get(field, "").strip():
        return None
    try:
        return int(float(row[field]))
    except ValueError:
        return None


def boolean(row: dict[str, str] | None, field: str) -> bool | None:
    if row is None or not row.get(field, "").strip():
        return None
    value = row[field].strip().lower()
    return True if value == "true" else False if value == "false" else None


def compact_deliveries(row: dict[str, str]) -> set[str]:
    """Return compacted goods with a positive cumulative delivered amount."""
    delivered: set[str] = set()
    for item in row.get("modernMaterialImports", "").split("|"):
        if not item:
            continue
        fields = item.split(":")
        if len(fields) != 6:
            continue
        try:
            amount = float(fields[4])
        except ValueError:
            continue
        if amount > 0:
            delivered.add(fields[1])
    return delivered


def numeric_field_measured(window: list[dict[str, str]], field: str) -> bool:
    return bool(window) and all(field in row and integer(row, field) is not None for row in window)


def read_traces(paths: list[Path]) -> dict[tuple[str, str], list[dict[str, str]]]:
    seats: dict[tuple[str, str], list[dict[str, str]]] = {}
    sources: dict[tuple[str, str], Path] = {}
    seen: set[Path] = set()
    for path in paths:
        resolved = path.resolve()
        if resolved in seen:
            raise ValueError(f"duplicate trace file: {path}")
        seen.add(resolved)
        with path.open(newline="", encoding="utf-8") as source:
            reader = csv.DictReader(source)
            required = {"seed", "civ", "season", "key8"}
            missing = required.difference(reader.fieldnames or [])
            if missing:
                raise ValueError(f"{path}: missing required columns: {', '.join(sorted(missing))}")
            for row in reader:
                key = row["seed"], row["civ"]
                old = sources.get(key)
                if old is not None and old != resolved:
                    raise ValueError(f"duplicate seed/civ {key[0]}/{key[1]} in {old.name} and {path.name}")
                sources.setdefault(key, resolved)
                seats.setdefault(key, []).append(row)
    for rows in seats.values():
        rows.sort(key=lambda row: int(float(row.get("season", "-1"))))
    return seats


def summarize(seats: dict[tuple[str, str], list[dict[str, str]]]) -> int:
    rows: list[dict[str, object]] = []
    for (seed, civ), samples in sorted(seats.items(), key=lambda item: (int(item[0][0]), int(item[0][1]))):
        key8_row = next((row for row in samples if boolean(row, "key8") is True), None)
        if key8_row is None:
            continue
        key8 = integer(key8_row, "season")
        if key8 is None:
            continue
        plus24 = next((row for row in samples if integer(row, "season") == key8 + 24), None)
        window = [row for row in samples if key8 <= (integer(row, "season") or -1) < key8 + 24]
        seasons = [integer(row, "season") for row in window]
        window_complete = len(window) == 24 and seasons == list(range(key8, key8 + 24))
        survey_key8 = boolean(key8_row, "bauxiteSurveyDone")
        survey_plus24 = boolean(plus24, "bauxiteSurveyDone")
        access_key8 = integer(key8_row, "bauxiteAccessibleDeposits")
        access_plus24 = integer(plus24, "bauxiteAccessibleDeposits")
        access_measured_key8 = survey_key8 is True and access_key8 is not None
        access_measured_plus24 = survey_plus24 is True and access_plus24 is not None
        imports_measured = window_complete and all("modernMaterialImports" in row for row in window)
        compact_goods = set().union(*(compact_deliveries(row) for row in window)) if imports_measured else None
        production_fields = (
            ("mined", "bauxiteMinedThisSeason"),
            ("aluminium", "aluminiumSmeltedThisSeason"),
            ("alloy", "alloyMadeThisSeason"),
        )
        rows.append({
            "seed": seed,
            "civ": civ,
            "key8": key8,
            "survey_key8": survey_key8,
            "access_key8": access_key8 if access_measured_key8 else None,
            "rival_key8": integer(key8_row, "bauxiteRivalHeldDeposits") if access_measured_key8 else None,
            "factory_key8": integer(key8_row, "bauxitePoweredFactorySites") if access_measured_key8 else None,
            "survey_plus24": survey_plus24,
            "access_plus24": access_plus24 if access_measured_plus24 else None,
            "factory_plus24": integer(plus24, "bauxitePoweredFactorySites") if access_measured_plus24 else None,
            "window_complete": window_complete,
            **{
                name: sum(max(0, integer(row, field) or 0) for row in window)
                if window_complete and numeric_field_measured(window, field) else None
                for name, field in production_fields
            },
            "compact_aluminium": "G-ALUMINIUM" in compact_goods if compact_goods is not None else None,
            "compact_alloy": "G-ALLOY" in compact_goods if compact_goods is not None else None,
        })

    if not rows:
        print("M-T2 bauxite access: NO DATA (no KEY-8 seats)")
        return 2

    print("M-T2 bauxite access at KEY-8 and +24 (accessible deposit counts are reported only after MET-16 survey unlock)")
    print("seed civ KEY8 MET16@KEY8 accessible@KEY8 rival-held powered-factory-sites MET16@+24 accessible@+24 powered-factory-sites@+24 mined/aluminium/alloy-in-0..23 compact-deliveries-in-0..23")
    for row in rows:
        survey_key8 = "unknown" if row["survey_key8"] is None else "yes" if row["survey_key8"] else "no"
        survey_plus24 = "unknown" if row["survey_plus24"] is None else "yes" if row["survey_plus24"] else "no"
        outputs = "/".join(str(row[field]) if row[field] is not None else "unavailable"
                            for field in ("mined", "aluminium", "alloy"))
        compact_values = (row["compact_aluminium"], row["compact_alloy"])
        compacts = "unavailable" if all(value is None for value in compact_values) else ",".join(
            good for good, present in (("Aluminium", row["compact_aluminium"]), ("Alloy", row["compact_alloy"])) if present is True
        ) or "none"
        print(f"{row['seed']} c{row['civ']} s{row['key8']} {survey_key8} {row['access_key8'] if row['access_key8'] is not None else '—'} "
              f"{row['rival_key8'] if row['rival_key8'] is not None else '—'} {row['factory_key8'] if row['factory_key8'] is not None else '—'} "
              f"{survey_plus24} {row['access_plus24'] if row['access_plus24'] is not None else '—'} "
              f"{row['factory_plus24'] if row['factory_plus24'] is not None else '—'} {outputs} {compacts}")

    measured_key8 = [row for row in rows if row["access_key8"] is not None]
    measured_plus24 = [row for row in rows if row["access_plus24"] is not None]
    complete = [row for row in rows if row["window_complete"]]
    print(f"  KEY-8 survey unlocked: {sum(row['survey_key8'] is True for row in rows)}/{len(rows)}; access measured {len(measured_key8)}/{len(rows)} seats, nonzero {sum(int(row['access_key8']) > 0 for row in measured_key8)}/{len(measured_key8)}")
    print(f"  +24 survey unlocked: {sum(row['survey_plus24'] is True for row in rows)}/{len(rows)}; access measured {len(measured_plus24)}/{len(rows)} seats, nonzero {sum(int(row['access_plus24']) > 0 for row in measured_plus24)}/{len(measured_plus24)}, powered factory sites present {sum((row['factory_plus24'] or 0) > 0 for row in measured_plus24)}/{len(measured_plus24)}")
    for name, label in (("mined", "bauxite mined"), ("aluminium", "aluminium smelted"), ("alloy", "alloy made")):
        measured = [row for row in complete if row[name] is not None]
        print(f"  {label} in complete 0..23 windows: {sum(int(row[name]) > 0 for row in measured)}/{len(measured)} measured; unavailable {len(complete) - len(measured)}")
    for name, label in (("compact_aluminium", "aluminium"), ("compact_alloy", "alloy")):
        measured = [row for row in complete if row[name] is not None]
        print(f"  {label} compact delivery in complete 0..23 windows: {sum(row[name] is True for row in measured)}/{len(measured)} measured; unavailable {len(complete) - len(measured)}")
    print("  acceptance=NOT_ASSESSED (no owner-set M-T2 bauxite access threshold; survey-unlocked access is distinct from geography reach)")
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
