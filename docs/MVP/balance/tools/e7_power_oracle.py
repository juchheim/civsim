#!/usr/bin/env python3
"""Provisional E7 coal, power, rail and sea ledgers (docs/MVP/41 §5.1, §5.2, N-T2 and N-T3; M14 WP-E7-1). Every number marked P is a hypothesis for the
oracle to vary, not a fit and not an acceptance claim. Where a number comes from the registries, the E6 oracle or the WP-E7-3 audit it is cited.

Part A: the Watt engine against the atmospheric engine in the shared power ledger (labor break-even). Part B: the coal budget of one civilization
across the E7 sectors (engines, puddling and steel, cement, gas, rail, steamships, heat) against the reserve the audit measured (about 36,000 L reachable
by a median start, about 280 L a season over 128 seasons) and against today's live burn (about 65 L a season a civilization). Part C: what a railway costs
in iron and coal and what it earns against the canal. Part D: steamships and coaling.

Reading of the Watt engine (decision recorded with this oracle): doc 41 §5.1 says "30 units on the same coal (x3)": the engine burns the coal an atmospheric
engine burns, 10 L a season, and delivers three times the units, so one third of a litre a unit. The rows typed in WP-E7-2 were worded ambiguously and are
corrected to this reading together with this oracle.
"""
from __future__ import annotations

import argparse
import importlib.util
import math
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
_spec = importlib.util.spec_from_file_location("e6_power_oracle", HERE / "e6_power_oracle.py")
e6 = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(e6)

WS = e6.WS_PER_ADULT_SEASON
COAL_PER_WS = e6.coal_rate_per_ws()          # 4.0 L per work-season with iron kits, an unflooded seam

# --- audit anchors (docs/MVP/balance/m14-wp3-e7-geography.md) --------------------------------------
RESERVE_MEDIAN_L = 36_000          # coal reachable uncontested within 50 by the median start: 6 tiles x 6,000 L
RESERVE_P10_L = 24_000
WORLD_COAL_L = 144_000             # 24 tiles x 6,000, every world
AGE_SEASONS = 128                  # 32 minutes
LIVE_BURN_PER_CIV = 65             # L a season, E6 systems only, minutes 120 to 150, 8 live worlds (e7-probe)

# --- Part A inputs ---------------------------------------------------------------------------------
ATMO = dict(units=10.0, coal=10.0, engineers=2)       # E6: 10 units on 1 L per unit-season (content/registries/structures.yaml atmospheric_engine)
WATT = dict(units=30.0, coal=10.0, engineers=2)       # E7 (P): 30 units on the same 10 L: one third of a litre a unit
INQ12 = 1 / 1.4                                       # thermodynamics: coal per unit x 1/1.4
FACTORY_SHARE = 0.15                                  # share of adults at the factory where one stands (e6 oracle)


def per_unit(engine, inq12=False):
    return engine["coal"] / engine["units"] * (INQ12 if inq12 else 1.0)


def power_net(adults, engine, factory_mult, inq12=False):
    """Net adults freed by powering the factory with this engine, after engineers and miners are paid (the e6 oracle's arithmetic, per engine type)."""
    workers = adults * FACTORY_SHARE
    engines = math.ceil(workers / engine["units"] - 1e-12)
    freed = workers * (1 - 1 / factory_mult)
    coal = workers * per_unit(engine, inq12)
    miners = coal / COAL_PER_WS / WS
    crew = engines * engine["engineers"]
    return dict(workers=workers, engines=engines, crew=crew, coal=coal, miners=miners, freed=freed, net=freed - crew - miners)


def part_a():
    print("== Part A: the Watt engine in the shared power ledger (labor break-even, P)")
    print(f"  atmospheric {ATMO['units']:g} units on {ATMO['coal']:g} L ({per_unit(ATMO):.3f} L a unit); Watt {WATT['units']:g} units on {WATT['coal']:g} L ({per_unit(WATT):.3f} L a unit, "
          f"{per_unit(WATT, True):.3f} with INQ-12); two engineers each; factory workers {FACTORY_SHARE:.0%} of adults")
    print(f"  {'adults':>6s} | {'engine':>22s} | factory mult | engines | crew | coal L/season | miners | freed | NET adults freed")
    for adults in (300, 900, 2400):
        for label, eng, inq, mult in (("atmospheric (E6)", ATMO, False, 2.0), ("Watt", WATT, False, 2.0), ("Watt + MEC-11 x3", WATT, False, 3.0), ("Watt + INQ-12 + x3", WATT, True, 3.0)):
            s = power_net(adults, eng, mult, inq)
            print(f"  {adults:6d} | {label:>22s} | {mult:12.1f} | {s['engines']:7d} | {s['crew']:4d} | {s['coal']:13.1f} | {s['miners']:6.1f} | {s['freed']:5.1f} | {s['net']:+8.1f}")
    print("  Reading: the shipped E6 engine (10 units, 1 L a unit) is marginal; at one third of a litre a unit the Watt engine frees clearly more labor from a town of")
    print("  300 and pays more as the factory ceiling rises to x3. The cap of two engines a town (60 units) caps a town's powered crew at 60: for a city the cap, not")
    print("  the coal, is what stops growth (41 §5.1; the oracle leaves the cap to the sim fit).")


# --- Part B: the civilization's coal budget ----------------------------------------------------------
def budget(towns, engines_per_town, wrought_l, steel_l, cement_l, gasworks, rail_tiles, ship_legs, heat_l=0.0, inq12=True):
    """Litres of coal a civilization burns a season, by sector (P coefficients below)."""
    eng = towns * engines_per_town * WATT["coal"] * (INQ12 if inq12 else 1.0)
    pud = wrought_l * 0.8              # recipe puddle_iron: 0.8 coal per litre wrought iron
    stl = steel_l * 0.6                # recipe bessemer_steel: 0.6 coal per litre steel
    cem = cement_l / 3.0 * 1.0         # recipe make_cement: 1 coal per 3 litres of cement
    gas = gasworks * 3.0 * 0.5         # recipe distil_coal: 3 coal a batch, about half a batch a season a gasworks (P)
    rail = rail_tiles * 0.1            # P: 0.1 L a tile-season of line for the trains that run on it
    sea = ship_legs * 2.0              # P: 2 L a steamship leg
    return dict(engines=eng, puddling=pud, steel=stl, cement=cem, gas=gas, rail=rail, ships=sea, heat=heat_l)


SCENARIOS = {
    # towns, engines/town, wrought L/season, steel L/season, cement L/season, gasworks, rail tiles, ship legs/season, heat coal L
    "light (a few mills, one line)": (6, 1.0, 20, 5, 30, 1, 20, 4, 5),
    "typical (factory towns, a rail net)": (10, 1.5, 60, 25, 90, 3, 60, 12, 12),
    "heavy (every town an engine pair, steel for rifles and rails)": (14, 2.0, 140, 80, 180, 6, 120, 30, 25),
}


def part_b():
    print("\n== Part B: one civilization's coal budget a season, by sector (P coefficients; recipes from content/registries/recipes.yaml)")
    print(f"  reserve a median start can reach uncontested: {RESERVE_MEDIAN_L:,} L = {RESERVE_MEDIAN_L / AGE_SEASONS:.0f} L a season over {AGE_SEASONS} seasons (p10 start: {RESERVE_P10_L / AGE_SEASONS:.0f});")
    print(f"  the whole world holds {WORLD_COAL_L:,} L = {WORLD_COAL_L / AGE_SEASONS:.0f} L a season over the age for four civilizations; today's live burn is about {LIVE_BURN_PER_CIV} L a season a civilization.")
    print(f"  {'scenario':62s} | " + " | ".join(f"{k:>8s}" for k in ("engines", "puddling", "steel", "cement", "gas", "rail", "ships", "heat")) + " |    total | x median reserve | x live burn | miners")
    for name, args in SCENARIOS.items():
        b = budget(*args)
        total = sum(b.values())
        miners = total / COAL_PER_WS / WS
        print(f"  {name:62s} | " + " | ".join(f"{v:8.1f}" for v in b.values()) + f" | {total:8.1f} | {total / (RESERVE_MEDIAN_L / AGE_SEASONS):16.2f} | {total / LIVE_BURN_PER_CIV:11.1f} | {miners:6.1f}")
    print("  Reading: engines and puddling dominate; a typical Industry civilization burns about as much as the median reserve covers, a heavy one about twice,")
    print("  so the age is coal-bound at the heavy end and the median start is the design point. A start in the p10 (24,000 L) runs short at 'typical'. The levers, in")
    print("  order of weight: engines a town (cap 2), INQ-12 (x0.714 on every engine), puddling coal per litre, and a seam's yield (MIN-11 doubles deep seams).")


# --- Part C: rail ------------------------------------------------------------------------------------
WROUGHT_PER_TILE = 1.2      # recipe roll_rails: 1.2 wrought -> 1 rail; one rail a tile (structures.yaml railway)
IRON_PER_WROUGHT = 1.2      # recipe puddle_iron: 1.2 iron + 0.8 coal -> 1 wrought
COAL_PER_WROUGHT = 0.8
IRON_TILE_L = 18_000
CANAL_HAUL = 10.0
RAIL_HAUL = 20.0


def rail_cost(tiles):
    wrought = tiles * WROUGHT_PER_TILE
    return dict(rails=tiles, wrought=wrought, iron=wrought * IRON_PER_WROUGHT, coal=wrought * COAL_PER_WROUGHT, labor_ws=tiles * 3.0)


def part_c():
    print("\n== Part C: what a railway costs (audit geometry: start to coal median 8 steps, p90 15; start to its pair median 23)")
    print(f"  {'line':32s} | tiles | rails | wrought L | iron L | coal L | labor ws | iron tiles used | coal haul gain vs canal")
    for label, tiles in (("to the nearest coal (median)", 8), ("to coal (p90)", 15), ("to the pair start (median)", 23), ("to the pair start (max)", 27)):
        c = rail_cost(tiles)
        print(f"  {label:32s} | {tiles:5d} | {c['rails']:5.0f} | {c['wrought']:9.1f} | {c['iron']:6.1f} | {c['coal']:6.1f} | {c['labor_ws']:8.1f} | {c['iron'] / IRON_TILE_L:15.4f} | x{RAIL_HAUL / CANAL_HAUL:.0f} on every good, not just coal")
    print("  Reading: a line is cheap in iron (at most 0.2% of one iron tile) and in coal (under 30 L), so geography and iron do not limit rail; labor does")
    print("  (3 ws a tile is the draft). The limit is the puddling and rolling capacity: one mill, two puddlers, a few litres a season, which sets how fast a network grows.")


# --- Part D: sea -------------------------------------------------------------------------------------
LEG_TILES_SAIL, LEG_TILES_STEAM = 12.0, 24.0


def part_d():
    print("\n== Part D: steamships and coaling (P)")
    print(f"  a steamship leg burns 2 L of coal (P) and covers {LEG_TILES_STEAM:g} tiles a season against {LEG_TILES_SAIL:g} for sail (x2); weather loss halved.")
    print(f"  {'legs a season (whole civilization)':36s} | coal L a season | share of the median reserve a season")
    for legs in (4, 12, 30, 60):
        print(f"  {legs:36d} | {legs * 2.0:15.1f} | {legs * 2.0 / (RESERVE_MEDIAN_L / AGE_SEASONS):.0%}")
    print("  Reading: ships are cheap in coal next to engines and mills; the coaling station matters for range and for colonies, not for the budget.")


def check():
    assert math.isclose(per_unit(ATMO), 1.0) and math.isclose(per_unit(WATT), 1 / 3)
    assert math.isclose(per_unit(WATT, True), 1 / 3 / 1.4)
    # Part A by hand at 300 adults, x2 factory: 45 workers, 2 Watt engines (45/30 -> 2), crew 4, coal 45/3 = 15 L, miners 15/4/WS, freed 22.5.
    s = power_net(300, WATT, 2.0)
    assert math.isclose(s["workers"], 45) and s["engines"] == 2 and s["crew"] == 4 and math.isclose(s["coal"], 15.0) and math.isclose(s["freed"], 22.5)
    assert math.isclose(s["miners"], 15.0 / 4.0 / WS)
    assert s["net"] > 0, "the Watt engine is labor-positive at 300 adults"
    a = power_net(300, ATMO, 2.0)
    assert a["net"] < s["net"] and s["net"] > 0, "the Watt engine frees more labor than the atmospheric engine"
    assert power_net(900, WATT, 3.0)["net"] > power_net(900, WATT, 2.0)["net"], "a higher factory ceiling frees more labor"
    assert power_net(300, WATT, 2.0, True)["coal"] < power_net(300, WATT, 2.0)["coal"], "INQ-12 lowers the coal"
    # Part B: the coal budget is monotone in every sector and the scenarios are ordered light < typical < heavy.
    totals = [sum(budget(*args).values()) for args in SCENARIOS.values()]
    assert totals == sorted(totals) and len(set(totals)) == 3
    assert math.isclose(sum(budget(10, 1.0, 0, 0, 0, 0, 0, 0, inq12=False).values()), 100.0), "ten towns with one Watt engine each burn 100 L a season"
    assert budget(10, 1.0, 0, 0, 0, 0, 0, 0, inq12=True)["engines"] < budget(10, 1.0, 0, 0, 0, 0, 0, 0, inq12=False)["engines"]
    # Part C by hand: 8 tiles -> 8 rails -> 9.6 wrought -> 11.52 iron and 7.68 coal.
    c = rail_cost(8)
    assert math.isclose(c["wrought"], 9.6) and math.isclose(c["iron"], 11.52) and math.isclose(c["coal"], 7.68)
    assert rail_cost(23)["iron"] / IRON_TILE_L < 0.005
    # The audit anchors the budget: the reserve is 6 tiles of 6,000 L, a world has 24 tiles.
    assert RESERVE_MEDIAN_L == 6 * 6000 and WORLD_COAL_L == 24 * 6000
    print("--check PASS: Watt is one third of a litre a unit (0.238 with INQ-12); steam labor arithmetic hand-checked at 300 adults (Watt positive and above the atmospheric engine); "
          "coal budget is monotone and ordered; a median railway costs 11.5 L of iron and 7.7 L of coal; audit reserve is 6 tiles of 6,000 L")


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--check", action="store_true")
    args = ap.parse_args()
    if args.check:
        check()
    else:
        part_a(); part_b(); part_c(); part_d()
