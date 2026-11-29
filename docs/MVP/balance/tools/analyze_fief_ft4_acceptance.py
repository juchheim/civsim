#!/usr/bin/env python3
"""Evaluate the frozen F-T4 population/capacity gate from paired trace output."""

from __future__ import annotations

import argparse
import csv
import hashlib
import json
import random
import shlex
from pathlib import Path
from typing import Any


OFFSETS = (12, 240, 320)
TICKS_PER_SEASON = 150
EXPECTED_PACK_SHA256 = "1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b"


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def parse_fields(line: str) -> dict[str, str]:
    result: dict[str, str] = {}
    for part in shlex.split(line)[1:]:
        key, separator, value = part.partition("=")
        if separator:
            result[key] = value
    return result


def read_seats(path: Path) -> dict[int, int]:
    with path.open(newline="") as handle:
        rows = csv.DictReader((line for line in handle if not line.lstrip().startswith("#")), delimiter="\t")
        if rows.fieldnames != ["seed", "focusCiv"]:
            raise ValueError(f"{path}: expected TSV columns seed and focusCiv")
        seats: dict[int, int] = {}
        for row in rows:
            seed, focus = int(row["seed"]), int(row["focusCiv"])
            if seed in seats or not 0 <= focus < 4:
                raise ValueError(f"{path}: duplicate seed or invalid focusCiv for {seed}")
            seats[seed] = focus
    return seats


def weighted_mean(values: list[float], weights: list[float]) -> float:
    return sum(v * w for v, w in zip(values, weights, strict=True)) / sum(weights)


def weighted_quantile(values: list[float], weights: list[float], q: float) -> float:
    pairs = sorted(zip(values, weights, strict=True))
    threshold, cumulative = q * sum(weights), 0.0
    for value, weight in pairs:
        cumulative += weight
        if cumulative >= threshold:
            return value
    return pairs[-1][0]


def bootstrap_ci(values: list[float], weights: list[float], draws: int, seed: int) -> tuple[float, float]:
    rng = random.Random(seed)
    estimates: list[float] = []
    for _ in range(draws):
        indexes = [rng.randrange(len(values)) for _ in values]
        denominator = sum(weights[i] for i in indexes)
        estimates.append(sum(values[i] * weights[i] for i in indexes) / denominator)
    estimates.sort()
    return estimates[int(0.025 * (draws - 1))], estimates[int(0.975 * (draws - 1))]


def read_trace(path: Path, seats: dict[int, int]) -> tuple[dict, dict, dict, set, set]:
    manifests: dict[tuple[int, str], dict[str, str]] = {}
    samples: dict[tuple[int, str, int, int], dict[str, str]] = {}
    starts: dict[tuple[int, int], dict[str, str]] = {}
    censored: set[tuple[int, str, int, int]] = set()
    no_anchor: set[tuple[int, str, int]] = set()
    for line in path.read_text().splitlines():
        if line.startswith("FIEF_LAND_MANIFEST "):
            row = parse_fields(line)
            key = (int(row["seed"]), row["arm"])
            if key in manifests:
                raise ValueError(f"duplicate manifest {key}")
            manifests[key] = row
        elif line.startswith("FIEF_LAND_SAMPLE "):
            row = parse_fields(line)
            key = (int(row["seed"]), row["arm"], int(row["civ"]), int(row["offsetSeasons"]))
            if key in samples:
                raise ValueError(f"duplicate sample {key}")
            samples[key] = row
        elif line.startswith("FIEF_LAND_START "):
            row = parse_fields(line)
            starts[(int(row["seed"]), int(row["civ"]))] = row
        elif line.startswith("FIEF_LAND_CENSORED "):
            row = parse_fields(line)
            if row["civ"] == row["focusCiv"]:
                seed, arm, civ = int(row["seed"]), row["arm"], int(row["civ"])
                if row.get("reason") == "no_key5_by_horizon":
                    no_anchor.add((seed, arm, civ))
                for offset in row.get("missingOffsets", "").split(","):
                    if offset:
                        censored.add((seed, arm, civ, int(offset)))

    expected_keys = {(seed, arm) for seed in seats for arm in ("agr11", "control_no_agr11")}
    if set(manifests) != expected_keys:
        missing, extra = expected_keys - set(manifests), set(manifests) - expected_keys
        raise ValueError(f"manifest roster mismatch; missing={sorted(missing)[:5]}, extra={sorted(extra)[:5]}")
    for seed, focus in seats.items():
        treatment, control = manifests[(seed, "agr11")], manifests[(seed, "control_no_agr11")]
        for row in (treatment, control):
            if int(row["focusCiv"]) != focus or int(row["minutes"]) != 180:
                raise ValueError(f"manifest focus or duration mismatch for seed={seed}")
            if row.get("packHash") != EXPECTED_PACK_SHA256:
                raise ValueError(f"unexpected numeric pack for seed={seed}: {row.get('packHash')}")
            offsets = {int(v) for v in row.get("offsetSeasons", "").split(",") if v}
            if not {0, *OFFSETS}.issubset(offsets):
                raise ValueError(f"missing required offsets for seed={seed}")
        for field in ("focusCiv", "packHash", "worldFingerprint", "matchStartChecksum", "minutes", "offsetSeasons"):
            if treatment[field] != control[field]:
                raise ValueError(f"paired manifest {field} differs for seed={seed}")
    return manifests, samples, starts, censored, no_anchor


def evaluate(path: Path, seats: dict[int, int], core_seeds: set[int], draws: int, seed: int) -> dict[str, Any]:
    manifests, samples, starts, censored, no_anchor = read_trace(path, seats)

    records_by_offset: dict[int, list[dict[str, Any]]] = {offset: [] for offset in OFFSETS}
    incomplete: dict[int, list[dict[str, Any]]] = {offset: [] for offset in OFFSETS}
    for pair_seed, focus in seats.items():
        m_t, m_c = manifests[(pair_seed, "agr11")], manifests[(pair_seed, "control_no_agr11")]
        t0 = samples.get((pair_seed, "agr11", focus, 0))
        c0 = samples.get((pair_seed, "control_no_agr11", focus, 0))
        if t0 is None or c0 is None:
            missing_arms = []
            if t0 is None:
                missing_arms.append("agr11")
            if c0 is None:
                missing_arms.append("control_no_agr11")
            if any((pair_seed, arm, focus) not in no_anchor for arm in missing_arms):
                raise ValueError(f"missing offset-zero anchor without a no-anchor record: seed={pair_seed}")
            for offset in OFFSETS:
                incomplete[offset].append({"seed": pair_seed, "reason": "no_key5_by_horizon"})
            continue
        if t0["stateChecksum"] != c0["stateChecksum"] or t0["tick"] != c0["tick"]:
            raise ValueError(f"offset-zero state differs for seed={pair_seed}")
        start = starts.get((pair_seed, focus))
        if start is None:
            raise ValueError(f"missing start metadata for seed={pair_seed}")
        for field in ("archetype", "tile", "tags"):
            if t0[field] != start[field] or c0[field] != start[field]:
                raise ValueError(f"anchor {field} differs from natural start for seed={pair_seed}")
        base_population = float(c0["civPopulation"])
        if base_population <= 0:
            raise ValueError(f"nonpositive baseline weight for seed={pair_seed}")
        for offset in OFFSETS:
            t = samples.get((pair_seed, "agr11", focus, offset))
            c = samples.get((pair_seed, "control_no_agr11", focus, offset))
            if t is None or c is None:
                missing = [
                    (arm, offset) for arm, row in (("agr11", t), ("control_no_agr11", c))
                    if row is None and (pair_seed, arm, focus, offset) not in censored
                ]
                if missing:
                    raise ValueError(f"missing horizon sample without censor record: seed={pair_seed}, {missing}")
                incomplete[offset].append({"seed": pair_seed, "reason": "censored_horizon"})
                continue
            for row, expected_offset in ((t0, 0), (c0, 0), (t, offset), (c, offset)):
                if int(row["civ"]) != focus or int(row["focusCiv"]) != focus:
                    raise ValueError(f"sample focus identity differs for seed={pair_seed}, offset={expected_offset}")
                if int(row["offsetSeasons"]) != expected_offset:
                    raise ValueError(f"sample offset differs for seed={pair_seed}, expected={expected_offset}")
            expected_tick_t = int(t0["tick"]) + offset * TICKS_PER_SEASON
            expected_tick_c = int(c0["tick"]) + offset * TICKS_PER_SEASON
            if int(t["tick"]) != expected_tick_t or int(c["tick"]) != expected_tick_c or t["tick"] != c["tick"]:
                raise ValueError(f"wrong tick for seed={pair_seed}, offset={offset}")
            for field in ("anchorSeason", "archetype", "tile", "tags"):
                if len({t0[field], c0[field], t[field], c[field]}) != 1:
                    raise ValueError(f"matched {field} differs for seed={pair_seed}, offset={offset}")
            t_capacity, c_capacity = float(t["civSustainableCapacity"]), float(c["civSustainableCapacity"])
            t_food, c_food = float(t["civFoodCap"]), float(c["civFoodCap"])
            t_population, c_population = float(t["civPopulation"]), float(c["civPopulation"])
            if min(t_capacity, c_capacity, t_food, c_food, t_population, c_population) <= 0:
                incomplete[offset].append({"seed": pair_seed, "reason": "nonpositive_metric"})
                continue
            vals = {
                "capacity": t_capacity / c_capacity,
                "foodCap": t_food / c_food,
                "population": t_population / c_population,
            }
            records_by_offset[offset].append({"seed": pair_seed, "weight": base_population, **vals})

    def summarize(offset: int, metric: str) -> dict[str, Any]:
        rows = records_by_offset[offset]
        values = [row[metric] for row in rows]
        weights = [row["weight"] for row in rows]
        low, high = bootstrap_ci(values, weights, draws, seed)
        result: dict[str, Any] = {"n": len(rows), "mean": weighted_mean(values, weights), "bootstrap95": [low, high]}
        if offset == 12 and metric in ("capacity", "foodCap"):
            result["weightedP05P95"] = [weighted_quantile(values, weights, .05), weighted_quantile(values, weights, .95)]
        return result

    summaries = {str(offset): {metric: summarize(offset, metric) for metric in ("capacity", "foodCap", "population")}
                 for offset in OFFSETS}
    checks: dict[str, bool] = {}
    checks["core_80_plus12_completeness"] = sum(
        any(row["seed"] == s for row in records_by_offset[12]) for s in core_seeds
    ) >= 72
    checks["combined_plus12_completeness"] = len(records_by_offset[12]) >= 72
    for metric in ("capacity", "foodCap"):
        stat = summaries["12"][metric]
        band = stat["weightedP05P95"]
        checks[f"plus12_{metric}_mean"] = 1.05 <= stat["mean"] <= 1.15
        checks[f"plus12_{metric}_ci_lower"] = stat["bootstrap95"][0] >= 1.05
        checks[f"plus12_{metric}_p05p95"] = 1.02 <= band[0] and band[1] <= 1.20
    checks["plus12_population_mean"] = .95 <= summaries["12"]["population"]["mean"] <= 1.10
    for offset in (240, 320):
        checks[f"plus{offset}_completeness"] = len(records_by_offset[offset]) >= 72
        for metric in ("capacity", "population"):
            stat = summaries[str(offset)][metric]
            checks[f"plus{offset}_{metric}_mean"] = .95 <= stat["mean"] <= 1.05
            checks[f"plus{offset}_{metric}_ci"] = stat["bootstrap95"][0] >= .95 and stat["bootstrap95"][1] <= 1.05
    return {
        "schema": "civsim.f-t4.acceptance-analysis/v1",
        "rawSha256": sha256(path),
        "packSha256": EXPECTED_PACK_SHA256,
        "minutes": 180,
        "seats": len(seats),
        "coreSeats": len(core_seeds),
        "completeByOffset": {str(k): len(v) for k, v in records_by_offset.items()},
        "incompleteByOffset": {str(k): v for k, v in incomplete.items()},
        "summaries": summaries,
        "checks": checks,
        "overall": all(checks.values()),
        "bootstrap": {"draws": draws, "seed": seed},
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("raw", type=Path)
    parser.add_argument("--seats", type=Path, required=True, help="all core plus preregistered extension seats")
    parser.add_argument("--core-seats", type=Path, required=True, help="the original 80-seat acceptance roster")
    parser.add_argument("--bootstrap-draws", type=int, default=10000)
    parser.add_argument("--bootstrap-seed", type=int, default=20261114)
    parser.add_argument("--json-out", type=Path, required=True)
    args = parser.parse_args()
    seats = read_seats(args.seats)
    core = read_seats(args.core_seats)
    if len(core) != 80 or not set(core.items()).issubset(set(seats.items())):
        raise ValueError("core roster must contain 80 seat assignments included in the combined roster")
    result = evaluate(args.raw, seats, set(core), args.bootstrap_draws, args.bootstrap_seed)
    args.json_out.write_text(json.dumps(result, indent=2, sort_keys=True) + "\n")
    print(json.dumps({k: result[k] for k in ("completeByOffset", "summaries", "checks", "overall")}, indent=2))
    return 0 if result["overall"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
