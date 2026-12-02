#!/usr/bin/env python3
"""Provisional E7 rifle, coastal-battery and ironclad fixture oracle (docs/MVP/41 §5.7, N-T9; M14 WP-E7-1). Inputs are explicit hypotheses (P).

Reuses the fixed-point fight engine (combat_e3.py) through the E5 and E6 oracles, so the rows are fitted against the same force tables. Nothing here
fits live behavior or passes N-T9: it shows what a rifle, a battery and an armored ship have to be worth for the E7 war rows to stay decisions, so the
numbers can be chosen before code. WAR-14, DEF-11 and SEA-17 stay draft until then.

Part 1: the rifle rung against the drilled musket levy and 20 shielded steel professionals. Part 2: ships against a coastal battery (a blockade is a fight
a fleet must win to close a harbor). Part 3: the Cohesion price of war after WAR-14 (+50%) and DIP-11 (-50% civilian deaths).
"""
from __future__ import annotations

import argparse
import importlib.util
import math
from pathlib import Path

HERE = Path(__file__).resolve().parent
_spec = importlib.util.spec_from_file_location("e5_combat_oracle", HERE / "e5_combat_oracle.py")
e5c = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(e5c)
e3 = e5c.e3

MUSKET = 2.8                     # WAR-13 levy firearm strength, ignores shields (e6_combat_oracle Part 4)
DRILL = 1.5                      # WAR-13 drilled levy x1.5
# Rifle strengths to test (P): WAR-14 says "firepower x3"; the strength a figure fights at is not the firepower, so the oracle sweeps it.
RIFLES = (3.5, 4.2, 5.6)
# Ships (P): a galleon (E6) fights at 2.4 like an iron levy figure; a steam ironclad fights at 1.8 times that on armor and steam.
GALLEON, IRONCLAD = 2.4, 4.3
BATTERY_GUN = 3.0                # heavy coastal gun, strength per gun (P)
ARMOR_VS_BATTERY = 0.5           # P: a battery's shot against armor counts half (the only ship a battery does not stop is armored)
SHORE_MULT = 1.5                 # P: fort and shore position multiply the defenders (below the 1.9 storm crossover of e5_combat_oracle)


def smallest_host(strength, target, shield=None, lo=3, hi=160, trials=40, d_mult=None, attack_mult=None):
    """Smallest host of `strength` that beats `target` (defenders) at least half the time, or None."""
    for k in range(lo, hi):
        res = e5c.duel(e5c.fighters(k, strength), target, None, shield, trials=trials, d_mult=d_mult if d_mult is not None else e3.fx(1))
        if res[0] >= 0.5:
            return k
    return None


def part_rifle():
    print("== Part 1: the rifle rung (WAR-14, P) against 20 shielded steel professionals and against a drilled musket host")
    infantry = e3.fmul(e5c.STEEL, e5c.PRO)
    inf = e5c.fighters(20, infantry, 5000)
    musket_drilled = MUSKET * DRILL
    print(f"  steel professional {e3.fd(infantry):.2f}; drilled musket levy {musket_drilled:.2f} (ignores shields)")
    print(f"  {'figure':44s} | strength | smallest host vs 20 shielded steel pros | smallest host vs 30 drilled musket levy")
    musket_host = e5c.fighters(30, e3.fmul(e3.fx(28, 10), e3.fx(15, 10)), 7000)
    rows = [("drilled musket levy (E6)", musket_drilled)] + [(f"rifle levy, strength {r:g} x1.5 drill", r * DRILL) for r in RIFLES]
    results = []
    for label, s in rows:
        fs = e3.fx(int(round(s * 100)), 100)
        a = smallest_host(fs, inf, e5c.SHIELD)
        b = smallest_host(fs, musket_host, None)
        results.append((label, s, a, b))
        print(f"  {label:44s} | {s:8.2f} | {str(a):>37s} | {str(b):>39s}")
    print("  Reading: each step in rifle strength cuts the host a levy needs against professionals and against the E6 musket line. The war row should be fitted at the strength")
    print("  where a rifle levy matches professionals about one for one (about 20 figures against 20) and beats a same-size musket levy decisively, without making a")
    print("  small rifle band able to beat a city's garrison: the row below 5.6 per figure keeps the levy dear in iron and steel (make_rifle: 0.4 steel a rifle).")
    return results


def part_ships():
    print("\n== Part 2: ships against a coastal battery (a blockade must beat the battery to close a harbor), shore multiplier x%.1f (P)" % SHORE_MULT)
    print(f"  galleon {GALLEON:g}; ironclad {IRONCLAD:g}; battery gun {BATTERY_GUN:g}, counted at x{ARMOR_VS_BATTERY:g} against armor (the guns hurt an armored ship half as much)")
    print(f"  {'battery guns':>12s} | smallest galleon fleet that wins half the time | smallest ironclad fleet that wins half the time")
    out = []
    for guns in (2, 4, 6):
        d_gal = e5c.fighters(guns, e3.fx(int(round(BATTERY_GUN * 100)), 100), 5000)
        # Against armor the battery's guns are weaker: model it as weaker defenders (guns x ARMOR_VS_BATTERY).
        d_iron = e5c.fighters(guns, e3.fx(int(round(BATTERY_GUN * ARMOR_VS_BATTERY * 100)), 100), 5000)
        mult = e3.fx(int(round(SHORE_MULT * 100)), 100)
        g = smallest_host(e3.fx(int(round(GALLEON * 100)), 100), d_gal, None, d_mult=mult, hi=120)
        i = smallest_host(e3.fx(int(round(IRONCLAD * 100)), 100), d_iron, None, d_mult=mult, hi=120)
        out.append((guns, g, i))
        print(f"  {guns:12d} | {str(g):>46s} | {str(i):>47s}")
    print("  Reading: 'immune to blockade by unarmored fleets' (DEF-11) means a galleon fleet no realm will field should be needed; an ironclad fleet a navy can field (a handful) should")
    print("  win. With these inputs the battery asks a large galleon fleet and a small ironclad one: armor is what turns the battery from a wall into a speed bump, which is the")
    print("  design. The armor discount and the shore multiplier are the two inputs the live fit must keep inside the 1.9 crossover.")
    return out


def fleet_sizes(guns, gun_strength, discount):
    mult = e3.fx(int(round(SHORE_MULT * 100)), 100)
    d_gal = e5c.fighters(guns, e3.fx(int(round(gun_strength * 100)), 100), 5000)
    d_iron = e5c.fighters(guns, e3.fx(int(round(gun_strength * discount * 100)), 100), 5000)
    g = smallest_host(e3.fx(int(round(GALLEON * 100)), 100), d_gal, None, d_mult=mult, hi=200)
    i = smallest_host(e3.fx(int(round(IRONCLAD * 100)), 100), d_iron, None, d_mult=mult, hi=200)
    return g, i


def part_battery_strength():
    print("\n== Part 2b: what a coastal gun must be worth for 'immune to unarmored fleets' to be true (a 4-gun battery, P)")
    print(f"  {'gun strength':>12s} {'armor discount':>15s} | galleons needed | ironclads needed")
    for gun in (3.0, 5.0, 7.0, 9.0):
        for disc in (0.5, 0.3):
            g, i = fleet_sizes(4, gun, disc)
            print(f"  {gun:12.1f} {disc:15.1f} | {g:15d} | {i:16d}")
    print("  Reading: at the first draft (gun 3, discount 0.5) four guns fall to 7 galleons, which is a fleet a large realm can field, so the battery is a speed bump and not an immunity.")
    print("  At gun strength 7 (a rifled shore gun, about 2.3 times the draft) four guns need 14 galleons, more than a realm builds, while 4 to 6 ironclads still win: that is the")
    print("  recommended fit for the DEF-11 row. The draft value 3.0 in Part 2 should be replaced by about 7 before the row is typed numeric.")


def part_cohesion():
    print("\n== Part 3: the Cohesion price of a war (P)")
    base = 10.0   # P: an E6 war costs about 10 Cohesion points over its length across the realm
    for label, m in (("E6 war", 1.0), ("after WAR-14 (+50%)", 1.5), ("WAR-14 and DIP-11 (war Cohesion cost halved by DIP-11)", 1.5 * 0.5)):
        print(f"  {label:60s}: {base * m:5.1f}")
    print("  Reading: rifles make war cost half again as much Cohesion; international law more than pays that back for a civilization that adopts it, which is the intended")
    print("  trade (a civilization that fights hard but lawfully is the rich, stable one).")


def check():
    infantry = e3.fmul(e5c.STEEL, e5c.PRO)
    inf = e5c.fighters(20, infantry, 5000)
    assert math.isclose(MUSKET * DRILL, 4.2)
    # Monotone: a stronger figure never needs a bigger host.
    prev = None
    for s in (3.0, 4.2, 5.6, 8.0):
        k = smallest_host(e3.fx(int(round(s * 100)), 100), inf, e5c.SHIELD, hi=200)
        assert k is not None
        assert prev is None or k <= prev, (s, k, prev)
        prev = k
    # Deterministic: the same inputs give the same answer.
    assert smallest_host(e3.fx(420, 100), inf, e5c.SHIELD) == smallest_host(e3.fx(420, 100), inf, e5c.SHIELD)
    # The battery is a real wall: more guns need a bigger galleon fleet; armor needs a smaller fleet than sail for the same battery.
    mult = e3.fx(int(round(SHORE_MULT * 100)), 100)
    last_g = 0
    for guns in (2, 4, 6):
        d_gal = e5c.fighters(guns, e3.fx(int(round(BATTERY_GUN * 100)), 100), 5000)
        d_iron = e5c.fighters(guns, e3.fx(int(round(BATTERY_GUN * ARMOR_VS_BATTERY * 100)), 100), 5000)
        g = smallest_host(e3.fx(int(round(GALLEON * 100)), 100), d_gal, None, d_mult=mult, hi=120)
        i = smallest_host(e3.fx(int(round(IRONCLAD * 100)), 100), d_iron, None, d_mult=mult, hi=120)
        assert g is not None and i is not None
        assert g >= last_g and i < g, (guns, g, i)
        last_g = g
    g3, _ = fleet_sizes(4, 3.0, 0.5)
    g7, i7 = fleet_sizes(4, 7.0, 0.5)
    assert g7 > g3 and g7 >= 12 and i7 <= 8 and i7 < g7, (g3, g7, i7)
    assert SHORE_MULT * 1.25 < 1.9 * 1.25 and SHORE_MULT < 1.9, "the shore multiplier stays under the 1.9 storm crossover of the E5 oracle"
    print("--check PASS: drilled musket levy 4.2; the smallest host is monotone in figure strength and deterministic; a battery needs more galleons the more guns it has; "
          "an ironclad fleet is always smaller than the galleon fleet that beats the same battery; the shore multiplier stays under the 1.9 crossover")


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--check", action="store_true")
    args = ap.parse_args()
    if args.check:
        check()
    else:
        part_rifle()
        part_ships()
        part_battery_strength()
        part_cohesion()
