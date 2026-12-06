#!/usr/bin/env python3
"""E8 catalog closure and research-pacing oracle (docs/MVP/42 §3.2, §7; WP-E8-1).

Reads the current catalog, registry type multipliers and explicit cost overrides. It reports the KEY-9 closure, cheapest breadth-22 path,
late-project doubling and diplomacy/backfill cost. Pacing is arithmetic from e8_anchors.KEY8_INSIGHT_PER_MINUTE; that input is a preliminary
single-seed KEY-8 observation, while E8 growth remains a scenario range. It is not a held-out pacing fit.
"""
from __future__ import annotations

import argparse
import math
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[3]
sys.path.insert(0, str(HERE))
import e4_research_oracle as e4  # noqa: E402
import e8_anchors as A  # noqa: E402

MULT = e4.MULT
KEY8_REQUIRES = {"NRG-08", "COM-12", "TRN-12", "MED-11"}
KEY9_REQUIRES = {"INQ-18", "MEC-13", "LRN-11", "TRD-14", "GOV-17"}
BREADTH = 22


def catalog_costs():
    out = {}
    for path in sorted((ROOT / "content" / "catalog").glob("*.yaml")):
        for block in re.split(r"\n  - id: ", path.read_text())[1:]:
            match = re.search(r"^    cost: ([0-9.]+)", block, re.M)
            if match:
                out[block.split("\n")[0].strip()] = float(match.group(1))
    return out


COST_OVERRIDES = catalog_costs()


def era_depth(projects, pid):
    era = projects[pid]["era"]
    memo = {}

    def depth(node):
        if node in memo:
            return memo[node]
        project = projects[node]
        best = max((depth(req) + 1 for req in project.get("requires", [])
                    if req in projects and projects[req].get("era") == era), default=0)
        groups = project.get("requires_any", [])
        if groups and isinstance(groups[0], str):
            groups = [groups]
        for alternatives in groups:
            depths = [depth(req) for req in alternatives if req in projects and projects[req].get("era") == era]
            if depths:
                best = max(best, max(depths) + 1)
        memo[node] = best
        return best

    return depth(pid)


def late(projects, pid):
    return not pid.startswith("KEY-") and era_depth(projects, pid) >= 2


def cost(projects, pid, e8_base=A.E8_ERA_BASE):
    if pid in COST_OVERRIDES:
        return COST_OVERRIDES[pid]
    project = projects[pid]
    era = project.get("era", 0)
    base = dict(A.ERA_BASES)
    base[8] = e8_base
    amount = base[era] * MULT[project["type"]]
    return amount * (2 if late(projects, pid) else 1)


def closure(projects, roots, e8_base=A.E8_ERA_BASE):
    result, visiting = set(), set()

    def add(node):
        if node in result:
            return
        if node in visiting:
            raise ValueError(f"prerequisite cycle at {node}")
        if node not in projects:
            raise KeyError(f"catalog requirement {node} is missing")
        visiting.add(node)
        project = projects[node]
        for req in project.get("requires", []):
            add(req)
        groups = project.get("requires_any", [])
        if groups and isinstance(groups[0], str):
            groups = [groups]
        for alternatives in groups:
            choices = []
            for alt in sorted(alternatives):
                trial = closure(projects, {alt}, e8_base)
                choices.append((sum(cost(projects, item, e8_base) for item in trial), alt))
            if not choices:
                raise ValueError(f"empty requires_any group on {node}")
            add(min(choices)[1])
        visiting.remove(node)
        result.add(node)

    for root in sorted(roots):
        add(root)
    return result


def of_era(projects, ids, era):
    return {pid for pid in ids if pid in projects and projects[pid].get("era") == era and not pid.startswith("KEY-")}


def candidate(projects, e8_base=A.E8_ERA_BASE):
    selected = closure(projects, KEY9_REQUIRES, e8_base)
    while len(of_era(projects, selected, 8)) < BREADTH:
        options = []
        for pid, project in sorted(projects.items()):
            if project.get("era") != 8 or pid.startswith("KEY-") or pid in selected:
                continue
            additions = closure(projects, {pid}, e8_base) - selected
            newly_counted = len(of_era(projects, additions, 8))
            if newly_counted and len(of_era(projects, selected | additions, 8)) <= BREADTH:
                marginal = sum(cost(projects, item, e8_base) for item in additions if projects[item].get("era") == 8)
                options.append((marginal / newly_counted, pid, additions))
        if not options:
            raise RuntimeError("could not reach the approved E8 breadth exactly")
        selected |= min(options, key=lambda item: (item[0], item[1]))[2]
    selected.add("KEY-9")
    return selected


def backfill(projects, selected, already_done):
    rows = []
    for pid in sorted(selected - already_done):
        era = projects.get(pid, {}).get("era", 0)
        if era < 8:
            raw = cost(projects, pid)
            lagged = raw * A.ERA_LAG_MULTIPLIER ** (8 - era)
            rows.append((pid, era, lagged))
    return rows


def base_units(projects, ids):
    return sum(cost(projects, pid, e8_base=1.0) for pid in ids if projects.get(pid, {}).get("era") == 8)


def bill(minutes, start_rate, growth):
    return start_rate * (math.exp(growth * minutes) - 1.0) / growth


def minutes_for(amount, start_rate, growth):
    return math.log1p(amount * growth / start_rate) / growth


def report(projects):
    regular = {pid for pid, p in projects.items() if p.get("era") == 8 and not pid.startswith("KEY-")}
    selected = candidate(projects)
    critical = of_era(projects, closure(projects, KEY9_REQUIRES), 8)
    extras = sorted(of_era(projects, selected, 8) - critical)
    already_done = closure(projects, KEY8_REQUIRES)
    backfill_rows = backfill(projects, closure(projects, KEY9_REQUIRES), already_done)
    backfill_cost = sum(row[2] for row in backfill_rows)
    units = base_units(projects, selected)
    regular_types = {t: sum(1 for pid in regular if projects[pid]["type"] == t) for t in "MDISW"}
    doubled = sorted(pid for pid in regular if late(projects, pid))

    print(f"== E8 inventory: {len(regular)} regular + KEY-9; types " + ", ".join(f"{t} {regular_types[t]}" for t in "MDISW"))
    print(f"  late-project doubling: {len(doubled)} of {len(regular)} regular rows")
    print("  doubled: " + ", ".join(doubled))
    print(f"\n== KEY-9 closure: {len(critical)} critical E8 projects, {BREADTH - len(critical)} free picks (breadth {BREADTH})")
    print("  critical: " + ", ".join(sorted(critical)))
    print("  cheapest additional picks: " + ", ".join(extras))
    print(f"  E8 path units including KEY-9: {units:.2f} x era base")
    print(f"\n== Backfill beyond KEY-8 closure: {len(backfill_rows)} pre-E8 projects, {backfill_cost:,.0f} Insight after EraLag 0.7^n")
    print("  " + ", ".join(f"{pid}(E{era})" for pid, era, _ in backfill_rows))
    print(f"\n== Pacing arithmetic; start rate {A.KEY8_INSIGHT_PER_MINUTE:,.0f} Insight/min ({A.KEY8_SOURCE})")
    print(f"  E8 growth is a scenario input, not a live E7 measurement; EraLag-adjusted backfill ({backfill_cost:,.0f}) is included in each duration bill.")
    for growth in A.E8_GROWTH_CASES:
        required = []
        for duration in (30.0, A.E8_TARGET_MINUTES, 35.0):
            target_bill = bill(duration, A.KEY8_INSIGHT_PER_MINUTE, growth)
            required.append((target_bill - backfill_cost) / units)
        observed = minutes_for(units * A.E8_ERA_BASE + backfill_cost, A.KEY8_INSIGHT_PER_MINUTE, growth)
        print(f"  r={growth:.4f}: base for 30 / 32 / 35 min = " + " / ".join(f"{max(0, x):,.0f}" for x in required) +
              f"; minutes at {A.E8_ERA_BASE:,} = {observed:.1f}")


def check(projects):
    regular = {pid for pid, p in projects.items() if p.get("era") == 8 and not pid.startswith("KEY-")}
    assert len(regular) == 65
    assert "KEY-9" in projects and set(projects["KEY-9"].get("requires", [])) == KEY9_REQUIRES
    critical = of_era(projects, closure(projects, KEY9_REQUIRES), 8)
    assert len(critical) == 16, sorted(critical)
    selected = candidate(projects)
    assert len(of_era(projects, selected, 8)) == BREADTH and KEY9_REQUIRES <= selected
    assert "GOV-17" in critical
    units = base_units(projects, selected)
    assert units > BREADTH and units < 60
    assert math.isclose(minutes_for(bill(32.0, 227000.0, 0.045), 227000.0, 0.045), 32.0, rel_tol=1e-10)
    print("--check PASS: 65 E8 regulars; KEY-9 closure has 16 projects including GOV-17; candidate reaches breadth 22; pacing equations invert")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    projects = e4.load_catalog()
    if args.check:
        check(projects)
    else:
        report(projects)


if __name__ == "__main__":
    main()
