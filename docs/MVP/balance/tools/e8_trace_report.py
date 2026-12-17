#!/usr/bin/env python3
"""Summarize research-paced ModernMatch CSVs for the E8 economy/electronics review.

Usage: python3 e8_trace_report.py TRACE.csv [TRACE.csv ...]

Reports KEY-8-relative oil, fuel, MIN-13 seen-gate, food-production research,
electronics research, laboratory, computing-center and transistor
milestones, KEY-9 Apex-preparation readiness by archetype, the complete
24-season oil access-to-capital-fuel-supply route and separate inter-settlement
transfers, plus research-post staffing, food, population-cap, grid, and paired
E7-fertility-shadow observations in the first and +48..+71 windows.
When the age-banded expected-hazard diagnostics are present, it also reports
pooled all-cause and cause-resolved expected hazards per person-year in
complete pre/post/late KEY-8 windows; older traces without those fields report
the measurement as unavailable.
Grant-E8 traces are identified in the output and should not be treated as
research-paced acceptance evidence. Each seed/civ pair must come from one
complete trace file; overlapping replays are rejected instead of merged.
"""
from __future__ import annotations

import argparse
import csv
import statistics
from pathlib import Path
from typing import Callable

csv.field_size_limit(64 * 1024 * 1024)

MT2_ROUTE_THRESHOLD = 12
MT2_COHORT_SEATS = 16
MT2_TRACE_HORIZON = 880
ELECTRONICS_PREKEY9_THRESHOLD = 12


ARCHETYPES = ("Builder", "Grower", "Warlord", "Sage")
MT4_AGE_HAZARD_FIELDS = (
    ("child", "expectedAllCauseChildByCiv", "childPersonYears", 0.0045),
    ("adult", "expectedAllCauseAdultByCiv", "adultPersonYears", 0.0030),
    ("elder", "expectedAllCauseElderByCiv", "elderPersonYears", 0.0330),
)
MT4_HAZARD_CAUSE_AGE_BANDS = ("child", "adult", "elder")
MT4_HAZARD_CAUSES = (
    "endemic", "epidemic", "starvation", "exposure", "injury", "predators",
    "violence", "senescence", "nuclearfallout",
)


def number(row: dict[str, str], field: str, default: float = 0.0) -> float:
    try:
        return float(row.get(field, ""))
    except (TypeError, ValueError):
        return default


def flag(row: dict[str, str], field: str) -> bool:
    return row.get(field, "").strip().lower() == "true"


def material_imports(row: dict[str, str]) -> list[tuple[str, str, int, float, bool]]:
    """Parse compact snapshots: id:good:seller:deliveries:delivered:active."""
    imports: list[tuple[str, str, int, float, bool]] = []
    for item in row.get("modernMaterialImports", "").split("|"):
        if not item:
            continue
        fields = item.split(":")
        if len(fields) != 6:
            continue  # Older or future trace formats may omit this optional diagnostic.
        try:
            imports.append((fields[1], fields[0], int(fields[3]), float(fields[4]), fields[5] == "1"))
        except ValueError:
            continue
    return imports


def first_lag(rows: list[dict[str, str]], key8_season: int, predicate: Callable[[dict[str, str]], bool]) -> int | None:
    for row in rows:
        if int(number(row, "season", -1)) >= key8_season and predicate(row):
            return int(number(row, "season", -1)) - key8_season
    return None


def sampled_number(row: dict[str, str] | None, field: str) -> float | None:
    if row is None or not row.get(field, "").strip():
        return None
    return number(row, field)


def sampled_integer(row: dict[str, str] | None, field: str) -> int | None:
    value = sampled_number(row, field)
    return int(value) if value is not None else None


def first_flag_lag(rows: list[dict[str, str]], key8_season: int, field: str) -> int | None:
    if not rows or field not in rows[0]:
        return None
    return first_lag(rows, key8_season, lambda row: flag(row, field))


def redistribution_value(row: dict[str, str], key: str) -> float | None:
    """Read one numeric key from the compact foodRedistributionState diagnostic."""
    for item in row.get("foodRedistributionState", "").split(";"):
        name, separator, value = item.partition("=")
        if separator and name == key:
            try:
                return float(value)
            except ValueError:
                return None
    return None


def diagnostic_number(row: dict[str, str], field: str, key: str) -> int | None:
    """Read one integer key from a semicolon-delimited diagnostic such as oilReach."""
    for item in row.get(field, "").split(";"):
        name, separator, value = item.partition("=")
        if separator and name == key:
            try:
                return int(value)
            except ValueError:
                return None
    return None


def expected_hazard_age_band_causes(row: dict[str, str]) -> dict[str, dict[str, float]] | None:
    """Parse expectedHazardAgeBandCauses; direct nuclear-strike casualties are not seasonal hazards."""
    raw = row.get("expectedHazardAgeBandCauses")
    if raw is None or not raw.strip():
        return None
    result: dict[str, dict[str, float]] = {}
    for band_entry in raw.split(";"):
        band, separator, cause_text = band_entry.partition(":")
        if not separator or band not in MT4_HAZARD_CAUSE_AGE_BANDS or band in result:
            return None
        causes: dict[str, float] = {}
        for cause_entry in cause_text.split("|"):
            cause, separator, value_text = cause_entry.partition("=")
            if not separator or cause in causes:
                return None
            try:
                value = float(value_text)
            except ValueError:
                return None
            if value < 0:
                return None
            causes[cause] = value
        if any(cause not in causes for cause in MT4_HAZARD_CAUSES):
            return None
        result[band] = causes
    return result if set(result) == set(MT4_HAZARD_CAUSE_AGE_BANDS) else None


def settlement_food_cap_observations(row: dict[str, str]) -> list[tuple[int, int, float, float, float, float, float]] | None:
    """Parse id:population:effectivePopCap:foodPopCap:storageCapacity:endingStock:lostToCap entries."""
    raw = row.get("settlementFoodCapLedger")
    if raw is None or not raw.strip():
        return None
    observations = []
    for entry in raw.split("|"):
        fields = entry.split(":")
        if len(fields) != 7:
            return None
        try:
            observations.append((int(fields[0]), int(fields[1]), *(float(value) for value in fields[2:])))
        except ValueError:
            return None
    return observations or None


def settlement_food_window_summary(window: list[dict[str, str]], expected_seasons: range) -> tuple[int, int, float, int, int] | None:
    """Return settlement rows, positive-loss rows, loss total, over-pop-cap rows, and full-store rows."""
    seasons = sorted(int(number(row, "season", -1)) for row in window)
    if seasons != list(expected_seasons) or not all(settlement_food_cap_observations(row) is not None for row in window):
        return None
    rows = positive = over_pop_cap = at_storage_capacity = 0
    lost_total = 0.0
    for row in window:
        for _sid, population, effective_cap, _food_pop_cap, storage_capacity, ending_stock, lost in settlement_food_cap_observations(row) or []:
            rows += 1
            if lost > 0:
                positive += 1
                lost_total += lost
                if population > effective_cap:
                    over_pop_cap += 1
                if ending_stock >= storage_capacity - 1e-6:
                    at_storage_capacity += 1
    return rows, positive, lost_total, over_pop_cap, at_storage_capacity


def read_traces(paths: list[Path]) -> tuple[dict[tuple[str, str], list[dict[str, str]]], set[str]]:
    seats: dict[tuple[str, str], list[dict[str, str]]] = {}
    seat_sources: dict[tuple[str, str], Path] = {}
    seen_paths: set[Path] = set()
    granted: set[str] = set()
    for path in paths:
        resolved_path = path.resolve()
        if resolved_path in seen_paths:
            raise ValueError(f"duplicate trace file: {path}")
        seen_paths.add(resolved_path)
        with path.open(newline="", encoding="utf-8") as source:
            reader = csv.DictReader(source)
            required = {"seed", "civ", "season", "key8", "key9"}
            missing = required.difference(reader.fieldnames or [])
            if missing:
                raise ValueError(f"{path}: missing required columns: {', '.join(sorted(missing))}")
            for row in reader:
                key = (row["seed"], row["civ"])
                source = seat_sources.get(key)
                if source is not None and source != resolved_path:
                    raise ValueError(
                        f"duplicate seed/civ {key[0]}/{key[1]} in "
                        f"{source.name} and {path.name}; pass only one complete trace per seat"
                    )
                seat_sources.setdefault(key, resolved_path)
                seats.setdefault(key, []).append(row)
                if flag(row, "e8Granted"):
                    granted.add(path.name)
    for rows in seats.values():
        rows.sort(key=lambda row: (number(row, "season", -1), number(row, "tick", -1)))
    return seats, granted


def modern_e7_fertility_shadow_summary(rows: list[dict[str, str]]) -> dict[str, int | str | None]:
    fields = (
        "mt4ShadowStartSeason", "mt4ShadowLastSeason", "mt4ShadowCohortWomen",
        "mt4ShadowFertileWomanSeasons", "mt4ShadowLiveConceptions", "mt4ShadowE7Conceptions",
        "mt4ShadowLiveDeliveries", "mt4ShadowE7Deliveries",
    )
    names = (
        "mt4_shadow_start_season", "mt4_shadow_last_season", "mt4_shadow_cohort_women",
        "mt4_shadow_fertile_woman_seasons", "mt4_shadow_live_conceptions_0_23",
        "mt4_shadow_e7_conceptions_0_23", "mt4_shadow_live_deliveries_0_23",
        "mt4_shadow_e7_deliveries_0_23", "mt4_shadow_late_status",
        "mt4_shadow_fertile_woman_seasons_48_71", "mt4_shadow_live_conceptions_48_71",
        "mt4_shadow_e7_conceptions_48_71", "mt4_shadow_live_deliveries_48_71",
        "mt4_shadow_e7_deliveries_48_71",
    )
    empty = {name: None for name in names}
    if not rows or any(field not in rows[0] for field in fields):
        return {"mt4_shadow_status": "unavailable", **empty}

    active = [row for row in rows if int(number(row, "mt4ShadowStartSeason", -1)) >= 0]
    if not active:
        return {"mt4_shadow_status": "unstarted", **empty}
    starts = {int(number(row, "mt4ShadowStartSeason", -1)) for row in active}
    if len(starts) != 1:
        return {"mt4_shadow_status": "invalid start", **empty}
    start = next(iter(starts))
    samples: dict[int, dict[str, str]] = {}
    for row in active:
        season = int(number(row, "mt4ShadowLastSeason", -1))
        if season in samples:
            return {"mt4_shadow_status": "duplicate sample", **empty}
        samples[season] = row
    latest = max(samples)
    summary: dict[str, int | str | None]
    if any(season not in samples for season in range(start, start + 24)):
        last = samples[latest]
        summary = {
            "mt4_shadow_status": "incomplete",
            "mt4_shadow_start_season": start,
            "mt4_shadow_last_season": latest,
            "mt4_shadow_cohort_women": int(number(last, "mt4ShadowCohortWomen")),
            "mt4_shadow_fertile_woman_seasons": None,
            "mt4_shadow_live_conceptions_0_23": None,
            "mt4_shadow_e7_conceptions_0_23": None,
            "mt4_shadow_live_deliveries_0_23": None,
            "mt4_shadow_e7_deliveries_0_23": None,
        }
    else:
        final = samples[start + 23]
        summary = {
            "mt4_shadow_status": "measured",
            "mt4_shadow_start_season": start,
            "mt4_shadow_last_season": start + 23,
            "mt4_shadow_cohort_women": int(number(final, "mt4ShadowCohortWomen")),
            "mt4_shadow_fertile_woman_seasons": int(number(final, "mt4ShadowFertileWomanSeasons")),
            "mt4_shadow_live_conceptions_0_23": int(number(final, "mt4ShadowLiveConceptions")),
            "mt4_shadow_e7_conceptions_0_23": int(number(final, "mt4ShadowE7Conceptions")),
            "mt4_shadow_live_deliveries_0_23": int(number(final, "mt4ShadowLiveDeliveries")),
            "mt4_shadow_e7_deliveries_0_23": int(number(final, "mt4ShadowE7Deliveries")),
        }

    late_start, late_end = start + 48, start + 71
    late_complete = all(season in samples for season in range(late_start, late_end + 1))
    if late_complete and late_start - 1 in samples:
        before, final = samples[late_start - 1], samples[late_end]
        summary.update({
            "mt4_shadow_late_status": "measured",
            "mt4_shadow_fertile_woman_seasons_48_71": int(number(final, "mt4ShadowFertileWomanSeasons") - number(before, "mt4ShadowFertileWomanSeasons")),
            "mt4_shadow_live_conceptions_48_71": int(number(final, "mt4ShadowLiveConceptions") - number(before, "mt4ShadowLiveConceptions")),
            "mt4_shadow_e7_conceptions_48_71": int(number(final, "mt4ShadowE7Conceptions") - number(before, "mt4ShadowE7Conceptions")),
            "mt4_shadow_live_deliveries_48_71": int(number(final, "mt4ShadowLiveDeliveries") - number(before, "mt4ShadowLiveDeliveries")),
            "mt4_shadow_e7_deliveries_48_71": int(number(final, "mt4ShadowE7Deliveries") - number(before, "mt4ShadowE7Deliveries")),
        })
    else:
        summary.update({
            "mt4_shadow_late_status": "incomplete",
            "mt4_shadow_fertile_woman_seasons_48_71": None,
            "mt4_shadow_live_conceptions_48_71": None,
            "mt4_shadow_e7_conceptions_48_71": None,
            "mt4_shadow_live_deliveries_48_71": None,
            "mt4_shadow_e7_deliveries_48_71": None,
        })
    return summary


def describe(rows: list[dict[str, str]]) -> dict[str, int | float | str | None]:
    seed, civ = rows[-1]["seed"], rows[-1]["civ"]
    archetype = ARCHETYPES[int(civ)] if civ.isdigit() and int(civ) < len(ARCHETYPES) else f"civ{civ}"
    shadow_summary = modern_e7_fertility_shadow_summary(rows)
    key8_row = next((row for row in rows if flag(row, "key8")), None)
    if key8_row is None:
        season_end = int(number(rows[-1], "season", -1))
        no_key9_by_horizon = season_end >= MT2_TRACE_HORIZON and has_contiguous_seasons(rows, 1, MT2_TRACE_HORIZON)
        return {"seed": seed, "civ": civ, "archetype": archetype, "key8": None,
                "season_end": season_end, "key9": False,
                "center_staff_before_key9": False if no_key9_by_horizon else None,
                "transistors_made_before_key9": None,
                "electronics_pre_key9": False if no_key9_by_horizon else None,
                **shadow_summary}

    key8_season = int(number(key8_row, "season", -1))
    insight_plus24_row = next((row for row in rows if int(number(row, "season", -1)) == key8_season + 24), None)
    key8_insight = number(key8_row, "insightPerYear")
    insight_plus24 = number(insight_plus24_row, "insightPerYear") if insight_plus24_row is not None else None
    after = [row for row in rows if int(number(row, "season", -1)) >= key8_season]
    key9_row = next((row for row in after if flag(row, "key9")), None)
    key9_season = int(number(key9_row, "season", -1)) if key9_row is not None else None
    apex_preparation_done = sampled_integer(key9_row, "apexPreparationDone")
    apex_preparation_total = sampled_integer(key9_row, "apexPreparationTotal")
    before_key9 = [row for row in after if key9_season is not None and int(number(row, "season", -1)) < key9_season]
    pre_key9_complete = key9_season is not None and has_contiguous_seasons(after, key8_season, key9_season - 1)
    staffed_center_pre_key9 = any(flag(row, "computingCenterStaffed") for row in before_key9)
    # New traces preserve Q32.32 production before display rounding. Older traces
    # retain their original two-decimal measurement for compatibility.
    raw_production = all(row.get("transistorsMadeRaw", "").strip() for row in before_key9) and bool(before_key9)
    transistor_raw = sum(int(row["transistorsMadeRaw"]) for row in before_key9) if raw_production else None
    transistors_made_pre_key9 = (transistor_raw / (1 << 32) if transistor_raw is not None else
                                sum(number(row, "transistorsMadeThisSeason") for row in before_key9))
    enough_transistors = transistor_raw >= 4 * (1 << 32) if transistor_raw is not None else transistors_made_pre_key9 >= 4
    electronics_pre_key9 = (
        staffed_center_pre_key9 and enough_transistors
        if pre_key9_complete else None
    )
    if key9_season is None:
        no_key9_by_horizon = (
            int(number(rows[-1], "season", -1)) >= MT2_TRACE_HORIZON
            and has_contiguous_seasons(rows, 1, MT2_TRACE_HORIZON)
        )
        electronics_pre_key9 = False if no_key9_by_horizon else None
        staffed_center_pre_key9 = False if no_key9_by_horizon else None
        transistors_made_pre_key9 = None
    pre24 = [row for row in rows if key8_season - 24 <= int(number(row, "season", -1)) < key8_season]
    post24 = [row for row in rows if key8_season <= int(number(row, "season", -1)) < key8_season + 24]
    late24 = [row for row in rows if key8_season + 48 <= int(number(row, "season", -1)) < key8_season + 72]
    food_cap_windows = {
        "pre24": settlement_food_window_summary(pre24, range(key8_season - 24, key8_season)),
        "post24": settlement_food_window_summary(post24, range(key8_season, key8_season + 24)),
        "late24": settlement_food_window_summary(late24, range(key8_season + 48, key8_season + 72)),
    }
    food_cap_window_status = {}
    for name, window, expected in (
        ("pre24", pre24, range(key8_season - 24, key8_season)),
        ("post24", post24, range(key8_season, key8_season + 24)),
        ("late24", late24, range(key8_season + 48, key8_season + 72)),
    ):
        has_column = bool(rows and "settlementFoodCapLedger" in rows[0])
        complete_seasons = sorted(int(number(row, "season", -1)) for row in window) == list(expected)
        all_rows_measured = all(settlement_food_cap_observations(row) is not None for row in window)
        food_cap_window_status[name] = (
            "measured" if food_cap_windows[name] is not None else
            "incomplete" if has_column and (not complete_seasons or not all_rows_measured) else
            "unavailable"
        )
    redistribution = [row for row in post24 if row.get("foodRedistributionState", "").startswith("reach=")]

    def event(field: str) -> int | None:
        if not rows or field not in rows[0]:
            return None
        return first_lag(rows, key8_season, lambda row: number(row, field) > 0)

    def oil_access_lag() -> int | None:
        if not rows or "oilReach" not in rows[0]:
            return None
        return first_lag(rows, key8_season,
                         lambda row: (diagnostic_number(row, "oilReach", "reachableOwned") or 0) > 0)

    def min13_state_lag(states: set[str]) -> int | None:
        if not rows or "min13State" not in rows[0]:
            return None
        return first_lag(rows, key8_season, lambda row: row.get("min13State", "") in states)

    min13_seen_open_lag = None
    if rows and "min13SeenBlocked" in rows[0]:
        min13_seen_open_lag = first_lag(rows, key8_season, lambda row: not flag(row, "min13SeenBlocked"))

    oil_access = oil_access_lag()
    oil_well = first_lag(rows, key8_season, lambda row: number(row, "oilWells") > 0)
    crude = event("crudePumpedThisSeason")
    refined = event("fuelRefinedThisSeason")
    station_fuel = event("stationFuelTransferredThisSeason")
    motor_fuel = event("motorFuelUsedThisSeason")
    key8_capital_fuel_stock = number(key8_row, "capitalFuelStock")
    refined_season = key8_season + refined if refined is not None else None
    capital_fuel = first_lag(rows, key8_season, lambda row:
        refined_season is not None and int(number(row, "season", -1)) >= refined_season and (
            number(row, "capitalFuelStock") > key8_capital_fuel_stock or
            number(row, "stationFuelTransferredThisSeason") > 0 or
            number(row, "gridRefinedFuelUsed") > 0))

    def within24(lag: int | None) -> bool:
        # The owner-set gate is "by KEY-8+24", so the endpoint is inclusive.
        return lag is not None and 0 <= lag <= 24

    oil_window_complete = has_contiguous_seasons(rows, key8_season, key8_season + 24)
    oil_fields = {
        "oil_access_lag": "oilReach",
        "oil_well": "oilWells",
        "crude": "crudePumpedThisSeason",
        "refined": "fuelRefinedThisSeason",
        "station_fuel": "stationFuelTransferredThisSeason",
        "motor_fuel": "motorFuelUsedThisSeason",
    }
    oil_measurements = {f"{name}_measured": bool(rows and field in rows[0]) for name, field in oil_fields.items()}
    capital_fuel_measured = bool(rows and ("stationFuelTransferredThisSeason" in rows[0] or "gridRefinedFuelUsed" in rows[0]))
    oil_fields_measured = all(oil_measurements[f"{name}_measured"] for name in
        ("oil_access_lag", "oil_well", "crude", "refined"))
    oil_capital_route_within24 = (oil_window_complete and all(within24(lag) for lag in
        (oil_access, oil_well, crude, refined, capital_fuel))) if oil_fields_measured and capital_fuel_measured else None
    oil_motor_fuel_within24 = oil_window_complete and within24(motor_fuel) if oil_measurements["motor_fuel_measured"] else None

    def import_lag(good: str) -> int | None:
        return first_lag(rows, key8_season, lambda row: any(item[0] == good and item[3] > 0 for item in material_imports(row)))

    def import_activation_lag(good: str) -> int | None:
        return first_lag(rows, key8_season, lambda row: any(item[0] == good and item[4] for item in material_imports(row)))

    final_imports = material_imports(last := rows[-1])
    aluminium_imports = [item for item in final_imports if item[0] == "G-ALUMINIUM"]
    alloy_imports = [item for item in final_imports if item[0] == "G-ALLOY"]
    material_imports_measured = bool(rows and "modernMaterialImports" in rows[0])
    bauxite_access_measured = bool(rows and "bauxiteAccessibleDeposits" in rows[0])
    bauxite_survey_measured = bool(rows and "bauxiteSurveyDone" in rows[0])
    aluminium_compact_delivery = import_lag("G-ALUMINIUM")
    alloy_compact_delivery = import_lag("G-ALLOY")

    center_rows = [row for row in after if number(row, "computingCenters") > 0]
    research_post_rows = [row for row in after if number(row, "researcherPosts") > 0]
    research_post_count = sum(number(row, "researcherPosts") for row in research_post_rows)
    staffed_research_post_count = sum(
        min(number(row, "researcherPosts"), number(row, "staffedResearcherPosts", number(row, "researcherHeads")))
        for row in research_post_rows
    )
    security = [number(row, "populationWeightedFoodSecurity") for row in after if row.get("populationWeightedFoodSecurity")]
    grid = [number(row, "gridCoverage") for row in after if row.get("gridCoverage")]
    cap_ratios = [
        number(row, "population") / cap
        for row in after
        if (cap := number(row, "effectivePopCapTotal")) > 0
    ]
    cap_rows = [row for row in after if number(row, "effectivePopCapTotal") > 0]

    def ratio(window: list[dict[str, str]], numerator: str, denominator: str) -> float | None:
        bottom = sum(number(row, denominator) for row in window)
        return sum(number(row, numerator) for row in window) / bottom if bottom > 0 else None

    def mean(window: list[dict[str, str]], field: str) -> float | None:
        values = [number(row, field) for row in window if row.get(field)]
        return statistics.mean(values) if values else None

    def total(window: list[dict[str, str]], field: str) -> float:
        return sum(number(row, field) for row in window)

    def expected_age_hazard_totals(window: list[dict[str, str]], hazard_field: str, person_year_field: str) -> tuple[float | None, float | None, float | None]:
        if len(window) != 24 or not all(
            hazard_field in row and row[hazard_field].strip() and
            person_year_field in row and row[person_year_field].strip() and
            number(row, "populationWindowSeasons", -1) == 1
            for row in window
        ):
            return None, None, None
        seasons = [int(number(row, "season", -1)) for row in window]
        if any(season != seasons[0] + index for index, season in enumerate(seasons)):
            return None, None, None
        expected_events = total(window, hazard_field)
        person_years = total(window, person_year_field)
        return expected_events, person_years, expected_events / person_years if person_years > 0 else None

    def expected_age_hazard_cause_totals(
        window: list[dict[str, str]], age: str, cause: str, person_year_field: str
    ) -> tuple[float | None, float | None, float | None]:
        parsed = [expected_hazard_age_band_causes(row) for row in window]
        if len(window) != 24 or any(
            row.get(person_year_field, "").strip() == ""
            or number(row, "populationWindowSeasons", -1) != 1
            or values is None
            for row, values in zip(window, parsed)
        ):
            return None, None, None
        seasons = [int(number(row, "season", -1)) for row in window]
        if any(season != seasons[0] + index for index, season in enumerate(seasons)):
            return None, None, None
        events = sum(values[age][cause] for values in parsed if values is not None)
        person_years = total(window, person_year_field)
        return events, person_years, events / person_years if person_years > 0 else None

    mt4_hazard_summary: dict[str, float | None] = {}
    for age, hazard_field, person_year_field, _target in MT4_AGE_HAZARD_FIELDS:
        for window_name, window_rows in (("pre24", pre24), ("post24", post24), ("late24", late24)):
            events, person_years, rate = expected_age_hazard_totals(window_rows, hazard_field, person_year_field)
            mt4_hazard_summary[f"mt4_hazard_{window_name}_{age}_events"] = events
            mt4_hazard_summary[f"mt4_hazard_{window_name}_{age}_person_years"] = person_years
            mt4_hazard_summary[f"mt4_hazard_{window_name}_{age}_rate"] = rate
            for cause in MT4_HAZARD_CAUSES:
                cause_events, cause_person_years, cause_rate = expected_age_hazard_cause_totals(
                    window_rows, age, cause, person_year_field
                )
                mt4_hazard_summary[f"mt4_cause_{window_name}_{age}_{cause}_events"] = cause_events
                mt4_hazard_summary[f"mt4_cause_{window_name}_{age}_{cause}_person_years"] = cause_person_years
                mt4_hazard_summary[f"mt4_cause_{window_name}_{age}_{cause}_rate"] = cause_rate

    return {
        "seed": seed,
        "civ": civ,
        "archetype": archetype,
        "key8": key8_season,
        "season_end": int(number(last, "season", -1)),
        "key8_insight_per_year": key8_insight,
        "insight_24_seasons_later": insight_plus24,
        "insight_24_season_growth": insight_plus24 / key8_insight if insight_plus24 is not None and key8_insight > 0 else None,
        "researcher_heads_at_key8": number(key8_row, "researcherHeads"),
        "researcher_heads_at_plus24": number(insight_plus24_row, "researcherHeads") if insight_plus24_row is not None else None,
        "researcher_posts_at_key8": number(key8_row, "researcherPosts"),
        "researcher_posts_at_plus24": number(insight_plus24_row, "researcherPosts") if insight_plus24_row is not None else None,
        "key9": flag(last, "key9"),
        "key9_lag": key9_season - key8_season if key9_season is not None else None,
        "apex_preparation_done_at_key9": apex_preparation_done,
        "apex_preparation_total_at_key9": apex_preparation_total,
        "apex_preparation_share_at_key9": apex_preparation_done / apex_preparation_total
            if apex_preparation_done is not None and apex_preparation_total is not None and apex_preparation_total > 0 else None,
        "lab": first_lag(rows, key8_season, lambda row: number(row, "labs") > 0),
        "agr14_lag": first_flag_lag(rows, key8_season, "researchAgr14"),
        "agr15_lag": first_flag_lag(rows, key8_season, "researchAgr15"),
        "lrn12_lag": first_flag_lag(rows, key8_season, "researchLrn12"),
        "mec13_lag": first_flag_lag(rows, key8_season, "researchMec13"),
        "inq18_lag": first_flag_lag(rows, key8_season, "researchInq18"),
        "lab_before_key9": any(number(row, "labs") > 0 for row in before_key9) if key9_season is not None else None,
        "center_before_key9": any(number(row, "computingCenters") > 0 for row in before_key9) if key9_season is not None else None,
        "center_staff_before_key9": staffed_center_pre_key9,
        "transistor_before_key9": any(number(row, "transistorsMadeThisSeason") > 0 for row in before_key9) if key9_season is not None else None,
        "transistors_made_before_key9": transistors_made_pre_key9,
        "electronics_pre_key9": electronics_pre_key9,
        "oil_reach_at_key8": key8_row.get("oilReach", ""),
        "oil_access_lag": oil_access,
        "oil_tech": first_lag(rows, key8_season, lambda row: "tech=True" in row.get("oilReach", "")),
        "min13_state_at_key8": key8_row.get("min13State") or None,
        "min13_state_at_key9": key9_row.get("min13State") if key9_row is not None else None,
        "min13_seen_blocked_at_key8": flag(key8_row, "min13SeenBlocked") if "min13SeenBlocked" in key8_row else None,
        "min13_seen_open_lag": min13_seen_open_lag,
        "min13_available_lag": min13_state_lag({"Available", "Slotted"}),
        "min13_done_lag": min13_state_lag({"Completed", "Dormant"}),
        "oil_well": oil_well,
        "crude": crude,
        "refined": refined,
        "station_fuel": station_fuel,
        "motor_fuel": motor_fuel,
        "capital_fuel_lag": capital_fuel,
        "oil_24_window_complete": oil_window_complete,
        "oil_capital_route_within24": oil_capital_route_within24,
        "oil_motor_fuel_within24": oil_motor_fuel_within24,
        "capital_fuel_measured": capital_fuel_measured,
        **oil_measurements,
        "coal_burn": event("gridCoalFuelUsed"),
        "refined_fuel_burn": event("gridRefinedFuelUsed"),
        "power_source": first_lag(rows, key8_season, lambda row:
            number(row, "powerStations") + number(row, "hydroDams") + number(row, "reactors") > 0),
        "power_station": first_lag(rows, key8_season, lambda row: number(row, "powerStations") > 0),
        "grid_line": first_lag(rows, key8_season, lambda row: number(row, "gridLines") > 0),
        "powered_factory": first_lag(rows, key8_season, lambda row: number(row, "poweredFactories") > 0),
        "grid_capacity": first_lag(rows, key8_season, lambda row: number(row, "gridAvailableCapacity") > 0),
        "grid_output": first_lag(rows, key8_season, lambda row: sum(number(row, field) for field in ("gridHydroOutput", "gridReactorOutput", "gridFossilOutput")) > 0),
        "grid_energized": first_lag(rows, key8_season, lambda row: number(row, "gridCoverage") > 0),
        "capital_coal_key8": sampled_number(key8_row, "capitalCoalStock"),
        "other_coal_key8": sampled_number(key8_row, "otherCoalStock"),
        "capital_fuel_key8": sampled_number(key8_row, "capitalFuelStock"),
        "other_fuel_key8": sampled_number(key8_row, "otherFuelStock"),
        "capital_coal_key9": sampled_number(key9_row, "capitalCoalStock"),
        "other_coal_key9": sampled_number(key9_row, "otherCoalStock"),
        "capital_fuel_key9": sampled_number(key9_row, "capitalFuelStock"),
        "other_fuel_key9": sampled_number(key9_row, "otherFuelStock"),
        "bauxite": event("bauxiteMinedThisSeason"),
        "aluminium": event("aluminiumSmeltedThisSeason"),
        "alloy": event("alloyMadeThisSeason"),
        "bauxite_access_measured": bauxite_access_measured,
        "bauxite_survey_done_measured": bauxite_survey_measured,
        "bauxite_survey_done_key8": flag(key8_row, "bauxiteSurveyDone") if bauxite_survey_measured else None,
        "bauxite_survey_done_plus24": flag(insight_plus24_row, "bauxiteSurveyDone") if bauxite_survey_measured and insight_plus24_row is not None else None,
        "bauxite_accessible_key8": sampled_integer(key8_row, "bauxiteAccessibleDeposits"),
        "bauxite_accessible_plus24": sampled_integer(insight_plus24_row, "bauxiteAccessibleDeposits"),
        "bauxite_rival_held_key8": sampled_integer(key8_row, "bauxiteRivalHeldDeposits"),
        "bauxite_powered_factory_sites_key8": sampled_integer(key8_row, "bauxitePoweredFactorySites"),
        "bauxite_powered_factory_sites_plus24": sampled_integer(insight_plus24_row, "bauxitePoweredFactorySites"),
        "aluminium_compact_active": import_activation_lag("G-ALUMINIUM"),
        "aluminium_compact_delivery": aluminium_compact_delivery,
        "aluminium_compact_delivery_within24": (oil_window_complete and within24(aluminium_compact_delivery)) if material_imports_measured else None,
        "aluminium_compact_delivered": sum(item[3] for item in aluminium_imports),
        "aluminium_compact_deliveries": sum(item[2] for item in aluminium_imports),
        "alloy_compact_active": import_activation_lag("G-ALLOY"),
        "alloy_compact_delivery": alloy_compact_delivery,
        "alloy_compact_delivery_within24": (oil_window_complete and within24(alloy_compact_delivery)) if material_imports_measured else None,
        "alloy_compact_delivered": sum(item[3] for item in alloy_imports),
        "alloy_compact_deliveries": sum(item[2] for item in alloy_imports),
        "center": first_lag(rows, key8_season, lambda row: number(row, "computingCenters") > 0),
        "center_staff": first_lag(rows, key8_season, lambda row: flag(row, "computingCenterStaffed")),
        "transistor": event("transistorsMadeThisSeason"),
        "center_staff_share": sum(flag(row, "computingCenterStaffed") for row in center_rows) / len(center_rows) if center_rows else None,
        "research_post_staff_share": staffed_research_post_count / research_post_count if research_post_count > 0 else None,
        "research_post_seasons": len(research_post_rows),
        "transistors_end_stock": number(last, "transistorStock"),
        "transistors_end_total": sum(number(row, "transistorsMadeThisSeason") for row in after),
        "population_start": number(key8_row, "population"),
        "population_end": number(last, "population"),
        "peak_cap_ratio": max(cap_ratios) if cap_ratios else None,
        "cap_exceed_share": sum(number(row, "population") > number(row, "effectivePopCapTotal") for row in cap_rows) / len(cap_rows) if cap_rows else None,
        "food_below_100_share": sum(value < 1 for value in security) / len(security) if security else None,
        "food_below_80_share": sum(value < 0.8 for value in security) / len(security) if security else None,
        "grid_coverage_mean": statistics.mean(grid) if grid else None,
        "pre24_seasons": len(pre24),
        "post24_seasons": len(post24),
        **shadow_summary,
        "birth_rate_pre24": ratio(pre24, "births", "fertileWomanYears"),
        "birth_rate_post24": ratio(post24, "births", "fertileWomanYears"),
        "child_death_rate_pre24": ratio(pre24, "childNaturalDeaths", "childPersonYears"),
        "child_death_rate_post24": ratio(post24, "childNaturalDeaths", "childPersonYears"),
        "adult_death_rate_pre24": ratio(pre24, "adultNaturalDeaths", "adultPersonYears"),
        "adult_death_rate_post24": ratio(post24, "adultNaturalDeaths", "adultPersonYears"),
        "elder_death_rate_pre24": ratio(pre24, "elderNaturalDeaths", "elderPersonYears"),
        "elder_death_rate_post24": ratio(post24, "elderNaturalDeaths", "elderPersonYears"),
        **mt4_hazard_summary,
        "food_security_post24": mean(post24, "populationWeightedFoodSecurity"),
        "food_transferred_post24": total(post24, "foodTransferredThisSeason"),
        "food_transfer_seasons_post24": sum(number(row, "foodTransferredThisSeason") > 0 for row in post24),
        "gov04_at_key8": flag(key8_row, "foodGov04") if "foodGov04" in key8_row else None,
        "fod12_at_key8": flag(key8_row, "foodFod12") if "foodFod12" in key8_row else None,
        "fod13_at_key8": flag(key8_row, "foodFod13") if "foodFod13" in key8_row else None,
        "trn13_at_key8": flag(key8_row, "foodTrn13") if "foodTrn13" in key8_row else None,
        "fod12": first_flag_lag(rows, key8_season, "foodFod12"),
        "fod13": first_flag_lag(rows, key8_season, "foodFod13"),
        "trn13": first_flag_lag(rows, key8_season, "foodTrn13"),
        "gov04_donor_seasons_post24": sum((redistribution_value(row, "donors") or 0) > 0 for row in redistribution),
        "gov04_headroom_max_post24": max((redistribution_value(row, "surplus") or 0 for row in redistribution), default=None),
        "gov04_hungry_towns_max_post24": max((redistribution_value(row, "hungry") or 0 for row in redistribution), default=None),
        "gov04_route_pairs_max_post24": max((redistribution_value(row, "pairs") or 0 for row in redistribution), default=None),
        "gov04_transfer_potential_max_post24": max((redistribution_value(row, "potential") or 0 for row in redistribution), default=None),
        "food_gathered_post24": total(post24, "foodGatheredThisSeason"),
        "food_eaten_post24": total(post24, "foodEatenThisSeason"),
        "food_lost_to_cap_post24": total(post24, "foodLostToCapThisSeason"),
        **{f"settlement_food_cap_{name}_status": status for name, status in food_cap_window_status.items()},
        **{
            f"settlement_food_cap_{name}_{metric}": values[index] if values is not None else None
            for name, values in food_cap_windows.items()
            for index, metric in ((0, "observations"), (1, "positive_loss_observations"),
                                  (2, "positive_loss_total"), (3, "positive_loss_over_pop_cap"),
                                  (4, "positive_loss_at_storage_capacity"))
        },
        "food_need_post24": total(post24, "foodNeedThisSeason"),
        "late_winter_post24": mean(post24, "populationWeightedLateWinterSecurity"),
        "food_below_80_post24": sum(number(row, "populationWeightedFoodSecurity") < 0.8 for row in post24) / len(post24) if post24 else None,
        "grid_coverage_post24": mean(post24, "gridCoverage"),
        "cap_exceed_post24": sum(number(row, "population") > number(row, "effectivePopCapTotal") for row in post24) / len(post24) if post24 else None,
        "starvation_deaths_post24": sum(number(row, "deathsStarvation") for row in post24),
        "starvation_deaths_last_window": number(last, "deathsStarvation"),
        "birth_rate_last_window": number(last, "birthsPerFertileWomanYear"),
        "seasons_since_key8_end": number(last, "seasonsSinceKey8", -1),
    }


def fmt(value: object) -> str:
    if value is None:
        return "—"
    if isinstance(value, float):
        return f"{value:.2f}"
    return str(value)


def has_contiguous_seasons(rows: list[dict[str, str]], first: int, last: int) -> bool:
    try:
        seasons = [int(row["season"]) for row in rows]
    except (KeyError, TypeError, ValueError):
        return False
    if len(seasons) != len(set(seasons)):
        return False
    observed = set(seasons)
    return all(season in observed for season in range(first, last + 1))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("traces", nargs="+", type=Path)
    args = parser.parse_args()
    seats, granted = read_traces(args.traces)
    results = [describe(rows) for _, rows in sorted(seats.items())]
    print(f"Seats: {len(results)} across {len(args.traces)} trace file(s).")
    if granted:
        print("Grant-E8 diagnostic files (not research-paced acceptance evidence): " + ", ".join(sorted(granted)))
    print("Lag columns are seasons after KEY-8. Fuel, Compact-import, and power-source fields may be absent in older CSV versions.")
    columns = ("seed", "archetype", "key8", "key8_insight_per_year", "insight_24_seasons_later", "insight_24_season_growth",
               "researcher_heads_at_key8", "researcher_heads_at_plus24", "researcher_posts_at_key8", "researcher_posts_at_plus24",
               "key9", "key9_lag", "apex_preparation_done_at_key9", "apex_preparation_total_at_key9", "apex_preparation_share_at_key9",
               "lab", "agr14_lag", "agr15_lag", "lrn12_lag", "mec13_lag", "inq18_lag", "lab_before_key9", "oil_reach_at_key8", "oil_access_lag", "oil_tech", "min13_state_at_key8", "min13_state_at_key9", "min13_seen_blocked_at_key8", "min13_seen_open_lag", "min13_available_lag", "min13_done_lag", "oil_well", "crude", "refined", "capital_fuel_lag", "station_fuel",
               "oil_24_window_complete", "oil_capital_route_within24", "oil_motor_fuel_within24",
               "coal_burn", "refined_fuel_burn", "power_source", "power_station", "grid_line", "powered_factory",
               "grid_capacity", "grid_output", "grid_energized",
               "capital_coal_key8", "other_coal_key8", "capital_fuel_key8", "other_fuel_key8",
               "capital_coal_key9", "other_coal_key9", "capital_fuel_key9", "other_fuel_key9", "motor_fuel",
               "bauxite", "aluminium", "alloy", "bauxite_access_measured", "bauxite_survey_done_measured", "bauxite_survey_done_key8", "bauxite_survey_done_plus24",
               "bauxite_accessible_key8", "bauxite_accessible_plus24", "bauxite_rival_held_key8",
               "bauxite_powered_factory_sites_key8", "bauxite_powered_factory_sites_plus24",
               "aluminium_compact_active", "aluminium_compact_delivery", "aluminium_compact_delivery_within24", "aluminium_compact_delivered", "aluminium_compact_deliveries",
               "alloy_compact_active", "alloy_compact_delivery", "alloy_compact_delivery_within24", "alloy_compact_delivered", "alloy_compact_deliveries", "center", "center_staff", "transistor", "center_before_key9", "center_staff_before_key9",
               "transistor_before_key9", "transistors_made_before_key9", "electronics_pre_key9", "center_staff_share", "research_post_staff_share", "research_post_seasons", "transistors_end_total",
               "transistors_end_stock", "population_start", "population_end", "peak_cap_ratio", "cap_exceed_share", "food_below_100_share",
               "food_below_80_share", "grid_coverage_mean", "pre24_seasons", "post24_seasons", "birth_rate_pre24", "birth_rate_post24",
               "mt4_shadow_status", "mt4_shadow_start_season", "mt4_shadow_last_season", "mt4_shadow_cohort_women",
               "mt4_shadow_fertile_woman_seasons", "mt4_shadow_live_conceptions_0_23", "mt4_shadow_e7_conceptions_0_23",
               "mt4_shadow_live_deliveries_0_23", "mt4_shadow_e7_deliveries_0_23", "mt4_shadow_late_status",
               "mt4_shadow_fertile_woman_seasons_48_71", "mt4_shadow_live_conceptions_48_71",
               "mt4_shadow_e7_conceptions_48_71", "mt4_shadow_live_deliveries_48_71", "mt4_shadow_e7_deliveries_48_71",
               "child_death_rate_pre24", "child_death_rate_post24", "adult_death_rate_pre24", "adult_death_rate_post24",
               "elder_death_rate_pre24", "elder_death_rate_post24", "food_security_post24", "food_gathered_post24", "food_eaten_post24",
               "food_transferred_post24", "food_transfer_seasons_post24", "gov04_at_key8", "fod12_at_key8", "fod13_at_key8", "trn13_at_key8",
               "fod12", "fod13", "trn13", "gov04_donor_seasons_post24", "gov04_headroom_max_post24", "gov04_hungry_towns_max_post24",
               "gov04_route_pairs_max_post24", "gov04_transfer_potential_max_post24",
               "food_lost_to_cap_post24",
               "settlement_food_cap_pre24_status", "settlement_food_cap_post24_status", "settlement_food_cap_late24_status",
               "settlement_food_cap_pre24_observations", "settlement_food_cap_pre24_positive_loss_observations",
               "settlement_food_cap_pre24_positive_loss_total", "settlement_food_cap_pre24_positive_loss_over_pop_cap",
               "settlement_food_cap_pre24_positive_loss_at_storage_capacity",
               "settlement_food_cap_post24_observations", "settlement_food_cap_post24_positive_loss_observations",
               "settlement_food_cap_post24_positive_loss_total", "settlement_food_cap_post24_positive_loss_over_pop_cap",
               "settlement_food_cap_post24_positive_loss_at_storage_capacity",
               "settlement_food_cap_late24_observations", "settlement_food_cap_late24_positive_loss_observations",
               "settlement_food_cap_late24_positive_loss_total", "settlement_food_cap_late24_positive_loss_over_pop_cap",
               "settlement_food_cap_late24_positive_loss_at_storage_capacity",
               "food_need_post24", "late_winter_post24", "food_below_80_post24",
               "grid_coverage_post24", "cap_exceed_post24", "starvation_deaths_post24",
               "starvation_deaths_last_window", "birth_rate_last_window")
    print("\t".join(columns))
    for row in results:
        print("\t".join(fmt(row.get(column)) for column in columns))

    print("\nM-T4 settlement food-cap observations (positive loss rows; rations lost; rows over population cap / at storage capacity):")
    for window_name, label in (("pre24", "pre-24..-1"), ("post24", "post 0..23"), ("late24", "+48..+71")):
        measured = [row for row in results if row.get(f"settlement_food_cap_{window_name}_observations") is not None]
        if not measured:
            statuses = {str(row.get(f"settlement_food_cap_{window_name}_status", "unavailable")) for row in results}
            status = "incomplete season window" if "incomplete" in statuses else "settlementFoodCapLedger unavailable"
            print(f"  {label}: {status}")
            continue
        positive = sum(int(row[f"settlement_food_cap_{window_name}_positive_loss_observations"]) for row in measured)
        lost = sum(float(row[f"settlement_food_cap_{window_name}_positive_loss_total"]) for row in measured)
        over_cap = sum(int(row[f"settlement_food_cap_{window_name}_positive_loss_over_pop_cap"]) for row in measured)
        full_store = sum(int(row[f"settlement_food_cap_{window_name}_positive_loss_at_storage_capacity"]) for row in measured)
        observations = sum(int(row[f"settlement_food_cap_{window_name}_observations"]) for row in measured)
        incomplete = sum(row.get(f"settlement_food_cap_{window_name}_status") == "incomplete" for row in results)
        print(f"  {label}: {len(measured)}/{len(results)} seats measured ({incomplete} incomplete); {positive}/{observations} settlement-seasons lost food; "
              f"{lost:.1f} rations lost; {over_cap} loss rows over population cap; {full_store} ended at storage capacity")

    print("\nM-T4 fixed-world E7-fertility shadow (same KEY-8 women; no shadow children added to the world):")
    print("  Shadow conception decisions use live E8 food, crowding, health and city modifiers plus the same keyed birth roll; only the E7 fertility multiplier replaces E8's.")
    for label, status_field, window_suffix in (
        ("first 24 population passes", "mt4_shadow_status", "0_23"),
        ("population passes +48..+71", "mt4_shadow_late_status", "48_71"),
    ):
        shadow_measured = [row for row in results if row.get(status_field) == "measured"]
        if not shadow_measured:
            status = "incomplete windows" if any(row.get(status_field) == "incomplete" for row in results) else "diagnostic fields unavailable or KEY-8 not reached"
            print(f"  {label}: no complete shadow windows ({status})")
            continue
        fertile_field = "mt4_shadow_fertile_woman_seasons" if window_suffix == "0_23" else "mt4_shadow_fertile_woman_seasons_48_71"
        live_delivery_field = f"mt4_shadow_live_deliveries_{window_suffix}"
        e7_delivery_field = f"mt4_shadow_e7_deliveries_{window_suffix}"
        live_conception_field = f"mt4_shadow_live_conceptions_{window_suffix}"
        e7_conception_field = f"mt4_shadow_e7_conceptions_{window_suffix}"
        fertile_woman_years = sum(int(row[fertile_field]) for row in shadow_measured) / 4
        live_deliveries = sum(int(row[live_delivery_field]) for row in shadow_measured)
        e7_deliveries = sum(int(row[e7_delivery_field]) for row in shadow_measured)
        live_conceptions = sum(int(row[live_conception_field]) for row in shadow_measured)
        e7_conceptions = sum(int(row[e7_conception_field]) for row in shadow_measured)
        live_rate = live_deliveries / fertile_woman_years if fertile_woman_years > 0 else 0.0
        e7_rate = e7_deliveries / fertile_woman_years if fertile_woman_years > 0 else 0.0
        higher = sum(int(row[e7_delivery_field]) > int(row[live_delivery_field]) for row in shadow_measured)
        print(f"  {label}: {len(shadow_measured)}/{len(results)} seats; matched cohort {sum(int(row['mt4_shadow_cohort_women']) for row in shadow_measured)} women; {fertile_woman_years:.1f} fertile-woman-years")
        print(f"    conceptions live E8/E7-shadow={live_conceptions}/{e7_conceptions}; deliveries={live_deliveries}/{e7_deliveries}; "
              f"rates={live_rate:.4f}/{e7_rate:.4f} per fertile-woman-year; E7 shadow higher in {higher}/{len(shadow_measured)} seats")

    print("\nMilestone lag coverage (seats reaching the milestone; median KEY-8-relative seasons):")
    for field in ("oil_tech", "min13_seen_open_lag", "min13_available_lag", "min13_done_lag", "oil_well", "crude", "refined", "station_fuel", "coal_burn", "refined_fuel_burn",
                  "agr14_lag", "agr15_lag", "lrn12_lag", "mec13_lag", "inq18_lag",
                  "power_source", "power_station", "grid_line", "powered_factory",
                  "grid_capacity", "grid_output", "grid_energized", "motor_fuel", "bauxite", "aluminium", "alloy", "lab",
                  "aluminium_compact_active", "aluminium_compact_delivery", "alloy_compact_active", "alloy_compact_delivery",
                  "center", "center_staff", "transistor"):
        values = [int(row[field]) for row in results if isinstance(row.get(field), int)]
        median = f"{statistics.median(values):.1f}" if values else "—"
        print(f"  {field}: {len(values)}/{len(results)}; median {median}")
    print("\nKEY-9 Apex readiness by archetype (M-T10; reached seats only):")
    for archetype in ARCHETYPES:
        archetype_rows = [row for row in results if row.get("archetype") == archetype]
        reached = [row for row in archetype_rows if row.get("key9_lag") is not None]
        measured = [row for row in reached if isinstance(row.get("apex_preparation_done_at_key9"), int)
                    and isinstance(row.get("apex_preparation_total_at_key9"), int)]
        if not measured:
            status = "readiness fields unavailable" if reached else "no KEY-9 completions"
            print(f"  {archetype}: {status} ({len(reached)}/{len(archetype_rows)} reached KEY-9)")
            continue
        done = [int(row["apex_preparation_done_at_key9"]) for row in measured]
        total = [int(row["apex_preparation_total_at_key9"]) for row in measured]
        print(f"  {archetype}: {len(measured)}/{len(archetype_rows)} measured; {len(reached)} reached KEY-9; "
              f"mean {statistics.mean(done):.2f}/{statistics.mean(total):.1f}, "
              f"median {statistics.median(done):.1f}, range {min(done)}–{max(done)}")
    insight = [float(row["key8_insight_per_year"]) for row in results if row.get("key8_insight_per_year") is not None]
    growth = [float(row["insight_24_season_growth"]) for row in results if row.get("insight_24_season_growth") is not None]
    if insight:
        print(f"  KEY-8 Insight/year: {len(insight)}/{len(results)}; mean {statistics.mean(insight):.1f}, median {statistics.median(insight):.1f}, range {min(insight):.1f}–{max(insight):.1f}")
    if growth:
        print(f"  KEY-8 to +24-season Insight ratio: {len(growth)}/{len(results)}; mean {statistics.mean(growth):.3f}, median {statistics.median(growth):.3f}")
    print("\nM-T4 expected all-cause hazards per person-year (pooled expected events / age-band person-years):")
    print("  This uses age-band expected hazards after live project and cause modifiers; the 09 §4.1 E8 anchors are context, not a pass/fail threshold for these whole-world totals.")
    for age, hazard_field, person_year_field, target in MT4_AGE_HAZARD_FIELDS:
        window_text = []
        measured = []
        for label, window_name in (("pre-24..-1", "pre24"), ("post 0..23", "post24"), ("+48..+71", "late24")):
            events = [float(row[f"mt4_hazard_{window_name}_{age}_events"])
                      for row in results if row.get(f"mt4_hazard_{window_name}_{age}_events") is not None]
            person_years = [float(row[f"mt4_hazard_{window_name}_{age}_person_years"])
                            for row in results if row.get(f"mt4_hazard_{window_name}_{age}_person_years") is not None]
            if events and person_years and sum(person_years) > 0:
                rate = sum(events) / sum(person_years)
                measured.append(f"{label} {len(events)}/{len(results)}")
                window_text.append(f"{label}={rate:.5f} ({(rate / target - 1) * 100:+.0f}% vs {target:.4f})")
        status = ", ".join(measured) if measured else "expected-hazard columns unavailable"
        print(f"  {age}: {status}; E8 anchor {target:.4f}; " + ("; ".join(window_text) if window_text else ""))
    print("\nM-T4 cause-resolved expected hazards per person-year by age band:")
    print("  Direct nuclear-strike deaths are excluded; fallout remains a separate seasonal hazard. Older traces without expectedHazardAgeBandCauses report unavailable.")
    for age, _hazard_field, _person_year_field, _target in MT4_AGE_HAZARD_FIELDS:
        print(f"  {age}:")
        for cause in MT4_HAZARD_CAUSES:
            window_text = []
            for label, window_name in (("pre-24..-1", "pre24"), ("post 0..23", "post24"), ("+48..+71", "late24")):
                events = [float(row[f"mt4_cause_{window_name}_{age}_{cause}_events"])
                          for row in results if row.get(f"mt4_cause_{window_name}_{age}_{cause}_events") is not None]
                person_years = [float(row[f"mt4_cause_{window_name}_{age}_{cause}_person_years"])
                                for row in results if row.get(f"mt4_cause_{window_name}_{age}_{cause}_person_years") is not None]
                if events and person_years and sum(person_years) > 0:
                    rate = sum(events) / sum(person_years)
                    window_text.append(f"{label}={rate:.5f} ({len(events)}/{len(results)} seats)")
            print(f"    {cause}: " + ("; ".join(window_text) if window_text else "unavailable"))
    complete_oil_windows = [row for row in results if row.get("oil_24_window_complete") is True]
    if complete_oil_windows:
        label = "Grant-E8 diagnostic" if granted else "research-paced sample"
        measured_routes = [row for row in complete_oil_windows if row.get("oil_capital_route_within24") is not None]
        if measured_routes:
            passed = sum(row.get("oil_capital_route_within24") is True for row in measured_routes)
            print(f"  24-season owned oil access→well→crude→refined fuel→capital fuel supply ({label}): "
                  f"{passed}/{len(measured_routes)} measured complete post-KEY-8 windows "
                  f"({len(complete_oil_windows)} complete windows total)")
        else:
            print(f"  24-season capital fuel route ({label}): required milestone columns unavailable")
        measured_motor = [row for row in complete_oil_windows if row.get("motor_fuel_measured") is True]
        if measured_motor:
            passed = sum(row.get("oil_motor_fuel_within24") is True for row in measured_motor)
            print(f"  24-season motor-fuel use ({label}): {passed}/{len(measured_motor)} measured complete post-KEY-8 windows")
        else:
            print(f"  24-season motor-fuel use ({label}): unavailable")
        milestone_names = ("oil_access_lag", "oil_well", "crude", "refined", "capital_fuel_lag", "station_fuel", "motor_fuel")
        for milestone in milestone_names:
            measurement_key = "capital_fuel_measured" if milestone == "capital_fuel_lag" else f"{milestone}_measured"
            measured = [row for row in complete_oil_windows if row.get(measurement_key) is True]
            if not measured:
                print(f"    {milestone} within 24 seasons: unavailable")
                continue
            count = sum(isinstance(row.get(milestone), int) and 0 <= row[milestone] < 24 for row in measured)
            print(f"    {milestone} within 24 seasons: {count}/{len(measured)} measured windows")

    cohort_shape_valid = (
        len(results) == MT2_COHORT_SEATS
        and len({str(row["seed"]) for row in results}) == MT2_COHORT_SEATS // 4
        and all({str(row["civ"]) for row in results if str(row["seed"]) == seed} == {"0", "1", "2", "3"}
                for seed in {str(row["seed"]) for row in results})
    )
    grant_flag_missing = any(
        any(row.get("e8Granted", "").strip().lower() not in {"true", "false"} for row in rows)
        for rows in seats.values()
    )

    print("\nElectronics before KEY-9 (staffed computing center and at least four transistors; owner gate 12/16; no KEY-9 by season 880 counts as a non-pass):")
    electronics_measured = [row for row in results if row.get("electronics_pre_key9") is not None]
    if granted:
        print("  acceptance=NOT_ASSESSED (grant-E8 traces measure infrastructure, not research-paced electronics timing)")
    elif grant_flag_missing:
        print("  acceptance=NOT_ASSESSED (trace lacks e8Granted provenance; grant status is unknown)")
    elif not cohort_shape_valid:
        print(f"  acceptance=NOT_ASSESSED (owner gate requires four complete four-seat seeds = {MT2_COHORT_SEATS} seats; trace has {len(results)})")
    else:
        passed = sum(row.get("electronics_pre_key9") is True for row in electronics_measured)
        unresolved = MT2_COHORT_SEATS - len(electronics_measured)
        possible_max = passed + unresolved
        if passed >= ELECTRONICS_PREKEY9_THRESHOLD:
            status = "PASS"
            detail = f"{passed}/{MT2_COHORT_SEATS} seats meet the pre-KEY-9 milestone"
        elif possible_max < ELECTRONICS_PREKEY9_THRESHOLD:
            status = "FAIL"
            detail = f"{passed}/{MT2_COHORT_SEATS} confirmed passes; even if all {unresolved} unresolved seats pass, the gate cannot be met"
        else:
            status = "NEEDS_MORE_DATA"
            detail = f"{passed}/{MT2_COHORT_SEATS} confirmed passes and {unresolved} unresolved seats; as many as {possible_max}/{MT2_COHORT_SEATS} could pass"
        print(f"  acceptance={status} ({detail}; requires {ELECTRONICS_PREKEY9_THRESHOLD}/{MT2_COHORT_SEATS})")

    print("\nM-T2 research-paced owned-oil→capital-fuel acceptance:")
    if granted:
        print("  acceptance=NOT_ASSESSED (grant-E8 traces measure infrastructure, not research-paced M-T2)")
    elif grant_flag_missing:
        print("  acceptance=NOT_ASSESSED (trace lacks e8Granted provenance; grant status is unknown)")
    elif not cohort_shape_valid:
        print(f"  acceptance=NOT_ASSESSED (owner gate requires four complete four-seat seeds = {MT2_COHORT_SEATS} seats; trace has {len(results)})")
    else:
        passed = sum(
            row.get("oil_capital_route_within24") is True
            and row.get("key8") is not None
            and int(row["key8"]) <= MT2_TRACE_HORIZON
            for row in results
        )
        unresolved = 0
        no_key8_by_horizon = 0
        partial_no_key8 = 0
        incomplete_windows = 0
        unmeasured_routes = 0
        for row in results:
            key8 = row.get("key8")
            seat_rows = seats[(str(row["seed"]), str(row["civ"]))]
            if key8 is None or int(key8) > MT2_TRACE_HORIZON:
                if has_contiguous_seasons(seat_rows, 1, MT2_TRACE_HORIZON):
                    no_key8_by_horizon += 1
                else:
                    unresolved += 1
                    partial_no_key8 += 1
            elif row.get("oil_24_window_complete") is not True:
                unresolved += 1
                incomplete_windows += 1
            elif row.get("oil_capital_route_within24") is None:
                unresolved += 1
                unmeasured_routes += 1

        possible_max = passed + unresolved
        if passed >= MT2_ROUTE_THRESHOLD:
            status = "PASS"
            detail = f"{passed}/{MT2_COHORT_SEATS} confirmed routes"
        elif possible_max < MT2_ROUTE_THRESHOLD:
            status = "FAIL"
            detail = f"{passed}/{MT2_COHORT_SEATS} confirmed routes; even if all {unresolved} unresolved seats pass, the gate cannot be met"
        else:
            status = "NEEDS_MORE_DATA"
            detail = f"{passed}/{MT2_COHORT_SEATS} confirmed routes and {unresolved} unresolved seats; as many as {possible_max}/{MT2_COHORT_SEATS} could pass"
        print(f"  acceptance={status} ({detail}; requires {MT2_ROUTE_THRESHOLD}/{MT2_COHORT_SEATS}; "
              f"no-KEY-8-by-season-{MT2_TRACE_HORIZON}={no_key8_by_horizon}, partial-no-KEY-8={partial_no_key8}, "
              f"incomplete-+24-windows={incomplete_windows}, unmeasured-routes={unmeasured_routes})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
