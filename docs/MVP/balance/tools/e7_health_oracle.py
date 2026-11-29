#!/usr/bin/env python3
"""Provisional E7 disease and pollution ledgers (docs/MVP/41 §5.3, §5.4, N-T5 and N-T7; docs/MVP/09 §10.5, §10.6; M14 WP-E7-1). Every number marked P is
a hypothesis for the oracle to vary, not a fit and not an acceptance claim.

Part A: how the E7 health rows (vaccination, germ theory, sewers, waterworks) combine against the epidemic share of deaths doc 09 §10.6 targets
(17% in E6, 3% in E7), under one stacking cap so no town reaches zero disease. Part B: the pollution a works leaves on its tile at steady state, the
hazard it adds (x(1 + 0.3 x pollution / 100)), and the share of a civilization's deaths that can be pollution's, against the 10% ceiling of doc 09 §10.5.
"""
from __future__ import annotations

import argparse
import math

# --- doc 09 §10.6 ------------------------------------------------------------------------------------
E6_EPIDEMIC_PER_MILLE = 3.8          # expected epidemic deaths, per mille a year, E6 (share 17%)
E7_EPIDEMIC_PER_MILLE = 0.5          # E7 target (share 3%)
E6_SHARE, E7_SHARE = 0.17, 0.03
E6_TOTAL_PER_MILLE = E6_EPIDEMIC_PER_MILLE / E6_SHARE      # about 22.4 a year per thousand

# --- Part A inputs (P) -------------------------------------------------------------------------------
# Composition of epidemic losses by kind (shares sum to 1). Pox-class: smallpox, measles; waterborne: cholera, typhoid; crowding: typhus, tuberculosis, flu.
COMPOSITION = {"pox": 0.40, "waterborne": 0.25, "crowding": 0.35}
MED10 = {"pox": 0.20, "waterborne": 1.0, "crowding": 1.0}       # vaccination: pox-class -80%
MED11 = {"pox": 0.70, "waterborne": 0.70, "crowding": 0.70}     # germ theory: all disease -30%
MED12 = {"pox": 1.0, "waterborne": 0.70, "crowding": 0.40}      # sewers: density disease -60% (crowding), part of waterborne spread
MED16 = {"pox": 1.0, "waterborne": 0.60, "crowding": 0.60}      # waterworks: waterborne and crowding -40%
STACK_FLOOR = 0.12                                              # the one stacking cap: the combined multiplier never goes below this (no town reaches zero)


def stack(rows):
    """Combined epidemic multiplier of the listed rows: each kind multiplies, kinds are weighted by composition, the floor applies."""
    total = 0.0
    for kind, share in COMPOSITION.items():
        m = 1.0
        for r in rows:
            m *= r[kind]
        total += share * m
    return max(STACK_FLOOR, total)


def part_a():
    print("== Part A: epidemic deaths (per mille a year) by the health rows a town holds (P)")
    print(f"  E6 baseline {E6_EPIDEMIC_PER_MILLE:g} per mille a year = {E6_SHARE:.0%} of all deaths (total about {E6_TOTAL_PER_MILLE:.1f}); the E7 target is {E7_EPIDEMIC_PER_MILLE:g} = {E7_SHARE:.0%}, "
          f"so the rows must cut epidemic loss to x{E7_EPIDEMIC_PER_MILLE / E6_EPIDEMIC_PER_MILLE:.2f} of E6's")
    print(f"  composition of epidemic loss (P): {', '.join(f'{k} {v:.0%}' for k, v in COMPOSITION.items())}; stacking floor x{STACK_FLOOR:g}")
    sets = [("none (E6)", []), ("MED-10 vaccination", [MED10]), ("MED-11 germ theory", [MED11]), ("MED-10 + MED-11 (the KEY-8 path)", [MED10, MED11]),
            ("+ MED-12 sewers", [MED10, MED11, MED12]), ("+ MED-16 waterworks", [MED10, MED11, MED16]), ("all four", [MED10, MED11, MED12, MED16])]
    print(f"  {'rows':36s} | multiplier | epidemic per mille | share of all deaths (other deaths unchanged)")
    for label, rows in sets:
        m = stack(rows)
        epi = E6_EPIDEMIC_PER_MILLE * m
        other = E6_TOTAL_PER_MILLE - E6_EPIDEMIC_PER_MILLE
        print(f"  {label:36s} | x{m:8.3f}  | {epi:18.2f} | {epi / (epi + other):.1%}")
    path = stack([MED10, MED11])
    full = stack([MED10, MED11, MED12, MED16])
    print(f"  Reading: the two rows on the KEY-8 path alone take epidemics to x{path:.2f}, {E6_EPIDEMIC_PER_MILLE * path:.2f} per mille, a {E6_EPIDEMIC_PER_MILLE * path / (E6_EPIDEMIC_PER_MILLE * path + E6_TOTAL_PER_MILLE - E6_EPIDEMIC_PER_MILLE):.1%} share against the 3% target ({E7_EPIDEMIC_PER_MILLE:g}).")
    print(f"  Only with the optional sewers and waterworks does a town reach x{full:.2f}, {E6_EPIDEMIC_PER_MILLE * full:.2f} per mille, near the target (the floor of x{STACK_FLOOR:g} is not reached). So under these hypotheses doc 09's 3% is a")
    print("  property of a civilization that also builds sanitation, not of one that only follows the KEY-8 path; the headline needs MED-12 and MED-16 to be researched and built, which is the")
    print("  price-and-answer shape 41 §2 wants. If the target should hold for every civilization, vaccination and germ theory must cut more (open input for the sim fit).")


# --- Part B inputs (P) -------------------------------------------------------------------------------
POLLUTION_CAP = 100.0
FADE = 0.10                          # a tenth of a tile's pollution fades each season (41 §5.3)
NEIGHBOUR = 0.5                      # a works adds half its emission to each neighbouring tile
HAZARD_PER_100 = 0.30                # adult and elder hazards x(1 + 0.3 x pollution / 100) (09 §10.5, 05 §14)
EMISSION = {"factory": 2.0, "watt_engine": 1.5, "puddling_mill": 3.0, "bessemer_converter": 4.0, "gasworks": 2.5, "textile_mill": 2.0, "steam_sawmill": 1.5, "coke_oven": 1.5}
ADULT_ELDER_DEATH_SHARE = 0.78       # P: adults and elders are about this share of a settled population's deaths at E7 (child deaths fall fastest)


def steady(emission_per_season, abated=1.0):
    """Steady-state pollution on a tile from a constant emission per season with a 10% fade, capped at 100."""
    return min(POLLUTION_CAP, emission_per_season * abated / FADE)


def hazard_mult(p):
    return 1 + HAZARD_PER_100 * p / 100.0


def attributable_share(p, exposed_death_share):
    """Share of ALL a civilization's deaths that pollution adds, when `exposed_death_share` of its deaths fall on tiles at pollution p (adult and elder deaths only)."""
    extra = (hazard_mult(p) - 1) / hazard_mult(p)        # of an exposed adult death, the share that pollution caused
    return exposed_death_share * ADULT_ELDER_DEATH_SHARE * extra


def part_b():
    print("\n== Part B: pollution on a works tile (steady state), the hazard, and the 10% ceiling (P)")
    print(f"  a tile fades {FADE:.0%} a season, so steady pollution = ten seasons of emission, capped at {POLLUTION_CAP:g}; hazard multiplier x(1 + {HAZARD_PER_100} x p / 100)")
    print(f"  {'works on the tile':58s} | emission/season | steady p | hazard x | with FIR-16 (x0.6) p | hazard x")
    layouts = [("one factory", ["factory"]), ("factory + Watt engine", ["factory", "watt_engine"]), ("puddling mill + Watt engine", ["puddling_mill", "watt_engine"]),
               ("Bessemer converter + puddling mill", ["bessemer_converter", "puddling_mill"]),
               ("mill quarter: converter + puddling + factory + engine", ["bessemer_converter", "puddling_mill", "factory", "watt_engine"])]
    for label, works in layouts:
        e = sum(EMISSION[w] for w in works)
        p, pa = steady(e), steady(e, 0.6)
        print(f"  {label:58s} | {e:15.1f} | {p:8.1f} | {hazard_mult(p):8.3f} | {pa:20.1f} | {hazard_mult(pa):.3f}")
    print(f"\n  Pollution deaths as a share of all deaths (adult and elder deaths are {ADULT_ELDER_DEATH_SHARE:.0%} of all; exposed = share of the civilization's deaths on the tile):")
    print(f"  {'tile pollution':>14s} | " + " | ".join(f"exposed {x:>4.0%}" for x in (0.1, 0.25, 0.5, 0.75, 1.0)))
    for p in (20, 40, 60, 100):
        print(f"  {p:14d} | " + " | ".join(f"{attributable_share(p, x):12.1%}" for x in (0.1, 0.25, 0.5, 0.75, 1.0)))
    worst = attributable_share(100, 1.0)
    print(f"  Reading: even a whole civilization living at the cap of 100 adds about {worst:.0%} to its deaths; a civilization with a quarter of its deaths in mill quarters at 60 adds")
    print(f"  {attributable_share(60, 0.25):.1%}. The 10% ceiling holds with room unless most of a civilization lives inside the mill quarters at the cap, which the 'tile and neighbours' rule makes")
    print("  geographically impossible for more than a few towns. FIR-16 cuts the worst tile from the cap to about 60. Field yield falls 20% at 100 (not modelled here).")


def check():
    assert math.isclose(sum(COMPOSITION.values()), 1.0)
    assert math.isclose(E6_TOTAL_PER_MILLE, 3.8 / 0.17)
    assert math.isclose(stack([]), 1.0)
    # By hand: vaccination alone = 0.4 x 0.2 + 0.25 + 0.35 = 0.68; germ theory alone = 0.7; both = 0.7 x (0.4 x 0.2 + 0.25 + 0.35) = 0.476.
    assert math.isclose(stack([MED10]), 0.68) and math.isclose(stack([MED11]), 0.70)
    assert math.isclose(stack([MED10, MED11]), 0.7 * 0.68)
    assert stack([MED10, MED11, MED12, MED16]) >= STACK_FLOOR, "no town reaches zero disease"
    assert stack([MED10, MED11, MED12]) < stack([MED10, MED11]) < stack([MED11]) < 1.0, "each row cuts further"
    full = stack([MED10, MED11, MED12, MED16])
    assert E6_EPIDEMIC_PER_MILLE * full < E6_EPIDEMIC_PER_MILLE * stack([MED10, MED11])
    # Part B by hand: one factory emits 2.0, steady pollution 20, hazard x1.06; the mill quarter hits the cap.
    assert math.isclose(steady(2.0), 20.0) and math.isclose(hazard_mult(20.0), 1.06)
    assert steady(sum(EMISSION[w] for w in ("bessemer_converter", "puddling_mill", "factory", "watt_engine"))) == POLLUTION_CAP
    assert steady(10.0, 0.6) < steady(10.0)
    assert math.isclose(attributable_share(100, 1.0), 0.78 * (0.3 / 1.3))
    assert attributable_share(100, 1.0) < 0.20 and attributable_share(60, 0.25) < 0.10, "the 10% ceiling holds for a quarter of deaths in the mill quarters"
    print("--check PASS: epidemic composition sums to 1; vaccination x0.68, germ theory x0.70, both x0.476 by hand; the four-row stack stays at or above the floor (no town at zero); "
          "one factory steadies at 20 (hazard x1.06); the mill quarter hits the cap; a whole civilization at the cap adds under 20% to its deaths and a quarter of it at 60 adds under 10%")


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--check", action="store_true")
    args = ap.parse_args()
    if args.check:
        check()
    else:
        part_a(); part_b()
