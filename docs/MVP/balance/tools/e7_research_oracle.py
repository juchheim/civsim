#!/usr/bin/env python3
"""Deterministic E7 (Industry) research closure, cost and pacing oracle (docs/MVP/41 §3.2, §7; M14 WP-E7-1).

Companion to e6_research_oracle.py. Reads requirements and explicit cost overrides from the catalog YAML. Costs use the registry EraBase
(E7 = the draft 110,000 of WP-E7-2, variable here), the 02 §4 type multipliers and the late-project doubling (41 D5). Time appears only as
arithmetic against a growth rate and the live E6 anchor (e7_anchors.LIVE_E6, measured by `e7-probe`); none of it is a live E7 result (none
exists), and nothing here fits or approves a pacing band. The fit is WP-E7-13.

Sections: (1) E7 inventory and the KEY-8 closure (breadth 20, 10 free picks), (2) candidate sets (cheapest, factory-town and health answers,
Craft-only) and the backfill debt KEY-8 needs from E3 to E6, (3) forward pacing: the era base that lands E7 at 30, 32 and 35 minutes under
two anchors (the measured live E6 and the older 25-minute fit) and a range of Insight growth rates.
"""
from __future__ import annotations

import argparse
import importlib.util
import math
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import e7_anchors as A  # noqa: E402
_spec = importlib.util.spec_from_file_location("e4_research_oracle", HERE / "e4_research_oracle.py")
e4 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(e4)

ROOT = HERE.parents[3]
MULT = e4.MULT
LAG = 0.7                     # 02 §8.3 EraLagMult = 0.7 ^ (current era - project era)
KEY7_REQUIRES = {"NRG-06", "MEC-10", "TRD-10", "INQ-08"}
KEY8_REQUIRES = {"NRG-08", "COM-12", "TRN-12", "MED-11"}
BREADTH = 20
EARLY_BASE = [22, 50, 150, 400, 1200]   # E0 to E4 (registry)
CRAFT = {"STN", "FIR", "WOD", "FIB", "CER", "BLD", "MIN", "MET", "MEC", "NRG", "CHM"}
KIN = {"FOR", "HNT", "AGR", "HUS", "FOD", "MED", "SOC", "GOV", "BEL", "ART", "LRN"}
# The optional answers to the age's prices (41 §2): smoke, strikes, disease, housing, mine safety, water. Free picks preferred in the second candidate.
ANSWERS = ["FIR-16", "SOC-13", "GOV-16", "MED-12", "MED-16", "BLD-18", "MIN-17", "NUM-12", "LRN-10", "FIB-13", "GOV-13", "AGR-13",
           "FIR-13", "TRD-12", "LRN-15", "MIN-11", "MEC-11", "CHM-09"]


def theme(pid):
    lin = pid[:3]
    return "craft" if lin in CRAFT else "kin" if lin in KIN else "reach"


def catalog_costs():
    """Explicit `cost:` overrides in the catalog YAML (id -> cost)."""
    out = {}
    for path in sorted((ROOT / "content" / "catalog").glob("*.yaml")):
        for block in re.split(r"\n  - id: ", path.read_text())[1:]:
            m = re.search(r"^    cost: ([0-9.]+)", block, re.M)
            if m:
                out[block.split("\n")[0].strip()] = float(m.group(1))
    return out


_COSTS = catalog_costs()


def era_depth(projects, pid):
    """Longest same-era prerequisite chain (edges); a requires_any group counts its deepest alternative (28 §7)."""
    era = projects[pid]["era"]
    memo = {}

    def d(i):
        if i in memo:
            return memo[i]
        p, best = projects[i], 0
        for r in p.get("requires", []):
            if r in projects and projects[r].get("era") == era:
                best = max(best, d(r) + 1)
        groups = p.get("requires_any", [])
        if groups and isinstance(groups[0], str):
            groups = [groups]
        for alts in groups:
            ins = [d(a) for a in alts if a in projects and projects[a].get("era") == era]
            if ins:
                best = max(best, max(ins) + 1)
        memo[i] = best
        return best

    return d(pid)


def late(projects, pid):
    """A non-keystone project with at least three projects in its own era's chain (28 §7: 'prerequisite depth 3 or more')."""
    return not pid.startswith("KEY-") and era_depth(projects, pid) >= 2


def cost(projects, pid, e7_base=A.E7_ERA_BASE):
    """List cost. E0-E4 follow the catalog (explicit overrides carry the doublings); E5 to E7 are computed from their era base so the base
    can be varied; E5, E6 and E7 late projects cost twice (docs/MVP/27 D9, 38 D9, 41 D5). Keystones are 2.5 x the base."""
    p = projects[pid]
    era = p["era"]
    if era <= 4:
        return _COSTS.get(pid, EARLY_BASE[era] * MULT[p["type"]])
    base = {5: A.E5_ERA_BASE, 6: A.E6_ERA_BASE, 7: e7_base}[era]
    c = base * MULT[p["type"]]
    return c * 2 if late(projects, pid) else c


def closure(projects, roots, **kw):
    """Full ancestor closure (all eras); requires_any takes the cheaper complete alternative."""
    out, stack = set(), set()

    def add(node):
        if node in out:
            return
        if node in stack:
            raise ValueError(f"prerequisite cycle at {node}")
        stack.add(node)
        p = projects[node]
        for req in p.get("requires", []):
            add(req)
        groups = p.get("requires_any", [])
        if groups and isinstance(groups[0], str):
            groups = [groups]
        for alts in groups:
            choices = [(sum(cost(projects, x, **kw) for x in closure(projects, {a}, **kw)), a) for a in sorted(alts)]
            add(min(choices)[1])
        stack.discard(node)
        out.add(node)

    for r in sorted(roots):
        add(r)
    return out


def regulars(projects, era):
    return {i for i, p in projects.items() if p.get("era") == era and not i.startswith("KEY-")}


def of_era(projects, ids, era):
    return {i for i in ids if projects[i].get("era") == era and not i.startswith("KEY-")}


def critical(projects):
    return of_era(projects, closure(projects, KEY8_REQUIRES), 7)


def candidate(projects, prefer=None, restrict_theme=None):
    """KEY-8 closure plus the cheapest extra E7 projects (by marginal cost per newly counted E7 project) up to the breadth of 20.
    `prefer` lists ids tried first (cheapest of those until none is left), so a set of 'answers' can be priced."""
    selected = closure(projects, KEY8_REQUIRES)
    pool = [list(prefer)] if prefer else []
    pool.append(None)
    for group in pool:
        while len(of_era(projects, selected, 7)) < BREADTH:
            options = []
            for pid in sorted(regulars(projects, 7)):
                if pid in selected or (group is not None and pid not in group) or (restrict_theme and theme(pid) != restrict_theme):
                    continue
                add = closure(projects, {pid}) - selected
                new = len(of_era(projects, add, 7))
                if new and len(of_era(projects, selected | add, 7)) <= BREADTH:
                    options.append((sum(cost(projects, x) for x in add if projects[x]["era"] == 7) / new, pid, add))
            if not options:
                break
            selected |= min(options)[2]
    if len(of_era(projects, selected, 7)) != BREADTH:
        raise RuntimeError(f"could not reach the E7 breadth exactly ({len(of_era(projects, selected, 7))})")
    selected.add("KEY-8")
    return selected


def era_cost(projects, ids, era, **kw):
    return sum(cost(projects, i, **kw) for i in ids if projects[i]["era"] == era)


def era_units(projects, ids, era):
    """Cost of the selected E7 projects in units of the era base (type multiplier, doubling, keystone 2.5), so base solves linearly."""
    return era_cost(projects, ids, era, e7_base=1.0)


def backfill(projects, ids, done, era=7):
    """Cost of the pre-E7 prerequisites in `ids` not already `done`, at EraLag 0.7^(7 - project era), at the live E5 and E6 bases."""
    rows = []
    for i in sorted(ids - done):
        e = projects[i]["era"]
        if e < era:
            rows.append((i, e, cost(projects, i) * LAG ** (era - e)))
    return rows


def spend_to_start_rate(spend, minutes, r):
    """Insight rate at the START of an interval (per minute) that accumulates `spend` in `minutes` with exponential growth r per minute."""
    return spend * r / (math.exp(r * minutes) - 1)


def minutes_for(cost_total, i_start, r):
    """Minutes to accumulate cost_total starting at rate i_start/min and growing at r per minute."""
    return math.log(1 + cost_total * r / i_start) / r


def bill_for(minutes, i_start, r):
    """Total Insight accumulated in `minutes` from rate i_start/min growing at r per minute (inverse of minutes_for)."""
    return i_start * (math.exp(r * minutes) - 1) / r


def growth_for_target(bill, i_start, minutes):
    """The growth rate r at which `bill` is paid in exactly `minutes` from rate i_start (bisection; minutes_for falls as r rises)."""
    lo, hi = 1e-6, 0.5
    for _ in range(80):
        mid = (lo + hi) / 2
        if minutes_for(bill, i_start, mid) > minutes:
            lo = mid
        else:
            hi = mid
    return (lo + hi) / 2


def e6_bill(projects):
    """What a seat spends from KEY-6 to KEY-7 at the live bases, as a lower bound (cheapest 14 + KEY-7 plus the backfill) and an upper bound (every E6 project)."""
    sel = e6_candidate(projects)
    done = closure(projects, {"COM-10", "TRD-09", "WAY-08", "LRN-08"})
    bf = sum(r[2] for r in backfill(projects, closure(projects, KEY7_REQUIRES), done, era=6))
    low = era_cost(projects, sel, 6) + bf
    high = sum(cost(projects, i) for i in regulars(projects, 6)) + 2.5 * A.E6_ERA_BASE + bf
    return low, high, bf


def e6_candidate(projects):
    selected = closure(projects, KEY7_REQUIRES)
    while len(of_era(projects, selected, 6)) < 14:
        options = []
        for pid in sorted(regulars(projects, 6)):
            if pid in selected or pid in ("FOD-10", "FOR-10"):
                continue
            add = closure(projects, {pid}) - selected
            new = len(of_era(projects, add, 6))
            if new:
                options.append((sum(cost(projects, x) for x in add if projects[x]["era"] == 6) / new, pid, add))
        selected |= min(options)[2]
    selected.add("KEY-7")
    return selected


def report(projects):
    reg = sorted(regulars(projects, 7))
    print("== E7 inventory (catalog YAML, draft rows)")
    by_theme = {t: [i for i in reg if theme(i) == t] for t in ("craft", "kin", "reach")}
    types = {t: sum(1 for i in reg if projects[i]["type"] == t) for t in "MSIDW"}
    print(f"  {len(reg)} regular + KEY-8; craft {len(by_theme['craft'])}, kin {len(by_theme['kin'])}, reach {len(by_theme['reach'])}; "
          f"types M {types['M']}, S {types['S']}, I {types['I']}, D {types['D']}, W {types['W']}")
    for t, ids in by_theme.items():
        print(f"  {t:5s} list cost {sum(cost(projects, i) for i in ids):>13,.0f} at base {A.E7_ERA_BASE:,}")
    late_ids = sorted(i for i in reg if late(projects, i))
    total = sum(cost(projects, i) for i in reg)
    print(f"  all regular list cost {total:,.0f}; KEY-8 {cost(projects, 'KEY-8'):,.0f}; late-project doubling touches {len(late_ids)} of {len(reg)}: {', '.join(late_ids)}")
    print(f"  costs match the catalog YAML overrides for the doubled rows: {all(cost(projects, i) == _COSTS[i] for i in late_ids)}")

    crit = sorted(critical(projects))
    print(f"\n== KEY-8 closure: {len(crit)} critical E7 projects, {BREADTH - len(crit)} free picks (breadth {BREADTH})")
    print("  critical: " + ", ".join(crit))
    print("  themes on the critical path: " + ", ".join(f"{t} {sum(1 for i in crit if theme(i) == t)}" for t in ("craft", "kin", "reach")))
    print(f"  critical list cost {sum(cost(projects, i) for i in crit):,.0f}; the {len(set(crit) & set(late_ids))} late ones on it: {', '.join(sorted(set(crit) & set(late_ids)))}")

    done = closure(projects, KEY7_REQUIRES)
    bf_rows = backfill(projects, closure(projects, KEY8_REQUIRES), done)
    bf = sum(r[2] for r in bf_rows)
    print(f"\n== Backfill debt: pre-E7 prerequisites of KEY-8 beyond KEY-7's own closure (upper bound; E5 base {A.E5_ERA_BASE:,}, E6 base {A.E6_ERA_BASE:,})")
    print(f"  {len(bf_rows)} projects, {bf:,.0f} Insight at EraLag 0.7^n")
    print("    " + ", ".join(f"{i}(E{e})" for i, e, _ in bf_rows))

    cands = []
    for label, kw in (("cheapest free picks", {}),
                      ("the answers to the age's prices first (smoke, strikes, disease, housing, mine safety, water, schooling)", {"prefer": ANSWERS}),
                      ("Craft-only free picks (exercises the coal, mill and rail systems)", {"restrict_theme": "craft"})):
        sel = candidate(projects, **kw)
        extra = sorted(of_era(projects, sel, 7) - set(crit))
        units = era_units(projects, sel, 7)
        cands.append((label, sel, units))
        print(f"\n== Candidate: {label}")
        print(f"  free picks: {', '.join(extra)}")
        print(f"  E7 list cost (20 regular + KEY-8) at base {A.E7_ERA_BASE:,}: {era_cost(projects, sel, 7):,.0f} = {units:.1f} base units; "
              f"themes {', '.join(f'{t} {sum(1 for i in of_era(projects, sel, 7) if theme(i) == t)}' for t in ('craft', 'kin', 'reach'))}")

    forward(projects, cands, bf)


def forward(projects, cands, bf):
    low6, high6, bf6 = e6_bill(projects)
    live = A.LIVE_E6
    print("\n== Forward pacing (not a fit: no live E7 exists)")
    print(f"  E6 bill a seat pays from KEY-6 to KEY-7 at base {A.E6_ERA_BASE:,}: lower bound (cheapest 14 + KEY-7 + backfill) {low6:,.0f}, upper bound (every E6 project) {high6:,.0f}; backfill {bf6:,.0f}")
    print(f"  E7 backfill (KEY-8 beyond KEY-7's closure): {bf:,.0f}")
    anchors = []
    old = A.OLD_E6
    anchors.append((f"OLD ({old['minutes_key6_to_key7']} min at base {A.E6_ERA_BASE:,}, --grant-e5)", old["minutes_key6_to_key7"], old["growth_per_minute"], None))
    if live.get("minutes_key6_to_key7_mean"):
        anchors.append((f"LIVE ({live['minutes_key6_to_key7_mean']} min, natural play)", live["minutes_key6_to_key7_mean"], None, live.get("insight_per_minute_at_key7_median")))
    for name, t6, r_fixed, measured in anchors:
        print(f"\n  -- anchor {name}")
        rs = [r_fixed] if r_fixed else [0.04, 0.0585, 0.07, 0.08]
        for reading, spent in (("lower bound", low6), ("upper bound", high6)):
            for r in rs:
                i_start = spend_to_start_rate(spent, t6, r)
                i_end = i_start * math.exp(r * t6)
                row = [f"E6 spend {reading:11s} r={r:.4f}: Insight/min at KEY-7 {i_end:>9,.0f}"]
                for label, sel, units in cands[:1]:
                    for T in (30.0, A.E7_TARGET_MINUTES, 35.0):
                        need = bill_for(T, i_end, r)
                        base = (need - bf) / units
                        row.append(f"{T:.0f} min: base {base:>9,.0f}")
                    row.append(f"minutes at base {A.E7_ERA_BASE:,}: {minutes_for(units * A.E7_ERA_BASE + bf, i_end, r):.1f}")
                print("     " + " | ".join(row))
        if measured:
            print(f"     measured Insight/min at KEY-7 (median of seats): {measured:,.0f}; measured growth KEY-6 to KEY-7 r={live.get('growth_per_minute_key6_to_key7')}")
            r_meas = live.get("growth_per_minute_key6_to_key7")
            print(f"     {'candidate':40s} {'r':>7s} | " + " | ".join(f"{int(T)} min: base" for T in (30.0, A.E7_TARGET_MINUTES, 35.0)) + " | minutes at the typed base")
            for label, sel, units in cands:
                for r in ([r_meas] if r_meas else []) + [0.02, 0.03, 0.045, 0.0585]:
                    cells = []
                    for T in (30.0, A.E7_TARGET_MINUTES, 35.0):
                        need = bill_for(T, measured, r)
                        cells.append(f"{(need - bf) / units:>12,.0f}")
                    mins = minutes_for(units * A.E7_ERA_BASE + bf, measured, r)
                    print(f"     {label[:40]:40s} {r:7.4f} | " + " | ".join(cells) + f" | {mins:.1f}")
            for label, sel, units in cands:
                r_hit = growth_for_target(units * A.E7_ERA_BASE + bf, measured, A.E7_TARGET_MINUTES)
                print(f"     growth r at which the typed base {A.E7_ERA_BASE:,} lands E7 at {A.E7_TARGET_MINUTES:g} minutes, {label[:48]}: {r_hit:.4f}")
    print("\n  Reading: the older 25-minute anchor reproduces doc 41's sizing (about 116,000 for 32 minutes, 100,000 for 30, 145,000 for 35, cheapest picks). The live anchor says")
    print("  the build now runs E6 in 14.5 minutes, not 25, and that a seat earns about 45,000 Insight a minute at KEY-7 (older anchor 35,000). The measured rate matches the model's")
    print("  LOWER-bound reading of what an E6 seat spends (41,600 to 46,800 at r 0.04 to 0.0585), not the every-project upper bound (103,000 and up), so seats pay roughly the cheapest path.")
    print("  What then decides the base is the growth r of Insight through E7: it fell from 0.072 (KEY-5 to KEY-6) to 0.036 (KEY-6 to KEY-7) as the map filled. At the measured 0.036 the typed")
    print("  110,000 runs E7 about 35 minutes for the cheapest set; it lands exactly at 32 minutes at r = 0.043 to 0.047 (the answers-first and Craft sets need r a little higher because they cost more);")
    print("  at r = 0.0585 it would run about 28 minutes, at r = 0.02 about 44. 110,000 is inside the 30 to 35 window for r from about 0.036 to 0.05 and is kept as the draft input; the")
    print("  fit (WP-E7-13) is a live sweep, and the number to watch is the E7 growth rate. Each 10,000 of base is worth about 1.1 minutes near the typed base.")


def check(projects):
    reg = regulars(projects, 7)
    assert len(reg) == 55, len(reg)
    assert "KEY-8" in projects and set(projects["KEY-8"]["requires"]) == KEY8_REQUIRES
    assert {t: sum(1 for i in reg if theme(i) == t) for t in ("craft", "kin", "reach")} == {"craft": 19, "kin": 17, "reach": 19}
    assert {t: sum(1 for i in reg if projects[i]["type"] == t) for t in "MSIDW"} == {"M": 29, "S": 10, "I": 10, "D": 5, "W": 1}
    crit = critical(projects)
    expected = {"NRG-07", "MET-14", "TRN-12", "INQ-10", "INQ-11", "NRG-08", "COM-12", "CER-12", "MED-10", "MED-11"}
    assert crit == expected, sorted(crit ^ expected)
    assert BREADTH - len(crit) == 10
    late_ids = {i for i in reg if late(projects, i)}
    assert len(late_ids) == 22, sorted(late_ids)
    assert {"COM-12", "NRG-08", "TRN-12"} <= late_ids, "three late rows sit on the KEY-8 critical path"
    assert all(cost(projects, i) == _COSTS[i] for i in late_ids), "typed cost overrides must equal 2 x EraBase x type multiplier"
    assert not any(i in _COSTS for i in reg - late_ids), "no other E7 row carries an override"
    assert cost(projects, "KEY-8") == 2.5 * A.E7_ERA_BASE and cost(projects, "MED-10") == A.E7_ERA_BASE
    eras = (ROOT / "content" / "registries" / "eras.yaml").read_text()
    assert re.search(rf"id: 7, name: Industry, base_cost: {A.E7_ERA_BASE}, breadth: {BREADTH},", eras), "eras.yaml E7 row must carry the typed base and breadth"
    assert re.search(rf"id: 6, name: Discovery, base_cost: {A.E6_ERA_BASE},", eras) and re.search(rf"id: 5, name: \"Faith & Fief\", base_cost: {A.E5_ERA_BASE},", eras), "anchor bases must match the registry"
    assert re.search(r"breadth: \{era: 7, min: 20\}", (ROOT / "content" / "catalog" / "keystones.yaml").read_text()), "KEY-8 needs breadth 20"
    for kw in ({}, {"prefer": ANSWERS}, {"restrict_theme": "craft"}):
        sel = candidate(projects, **kw)
        assert len(of_era(projects, sel, 7)) == BREADTH and KEY8_REQUIRES <= sel and "KEY-8" in sel
    pref = candidate(projects, prefer=ANSWERS)
    answers = [a for a in ANSWERS if a in pref]
    assert {"FIR-16", "MED-16", "BLD-18"} <= set(answers) and len(answers) >= 8, "the answers-first set should price the smoke, water and housing answers"
    # Pacing arithmetic: the closed forms invert each other.
    i0 = spend_to_start_rate(1000.0, 10.0, 0.06)
    assert math.isclose(minutes_for(1000.0, i0, 0.06), 10.0)
    assert math.isclose(bill_for(10.0, i0, 0.06), 1000.0)
    assert math.isclose(minutes_for(5000.0, 400.0, growth_for_target(5000.0, 400.0, 9.0)), 9.0, rel_tol=1e-6), "the growth solver inverts minutes_for"
    units = era_units(projects, candidate(projects), 7)
    base = 120000.0
    assert math.isclose(era_cost(projects, candidate(projects), 7, e7_base=base), units * base)
    print("--check PASS: 55 regular + KEY-8 (19/17/19; 29 M, 10 S, 10 I, 5 D, 1 W); KEY-8 closure is the 10 projects, 10 free picks at breadth 20; "
          "22 late projects cost 2x and match the typed YAML; era base and breadth match the registry; three candidate sets reach 20; pacing closed forms invert")


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--check", action="store_true")
    args = ap.parse_args()
    projects = e4.load_catalog()
    if args.check:
        check(projects)
        return
    report(projects)


if __name__ == "__main__":
    main()
