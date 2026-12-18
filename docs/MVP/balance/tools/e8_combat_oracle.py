#!/usr/bin/env python3
"""E8 combat and deterrence sizing report (docs/MVP/42 §5.8a, M-T9; WP-E8-1).

Field engagements reuse the fixed-point E7/E5/E3 fight oracle. The trench/tank
middle row mirrors the implemented Modern assault inputs and its measured live
400-stream capture thresholds; the remaining E8 trench, tank, civilian raid
loss and nuclear exchange values are explicit hypotheses (P). The report sizes
the decision boundaries for DEF-12/13 and WAR-15/16.
"""
from __future__ import annotations

import importlib.util
from pathlib import Path

HERE = Path(__file__).resolve().parent
SPEC = importlib.util.spec_from_file_location("e7_combat_oracle", HERE / "e7_combat_oracle.py")
e7 = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(e7)
e3 = e7.e3
e5 = e7.e5c

ROUNDS = 400
SEED = 20261105
RIFLE = e3.fmul(e3.fx(35, 10), e3.fx(3, 2)) # WAR-14 rifle 3.5 x WAR-13/GOV-12 levy drill 1.5 = 5.25
HOME_GROUND = e3.fx(11, 10)            # Defenses.Multiplier includes 1.1 home ground
TANK_STRENGTHS = (7.0, 9.0, 12.0)    # WAR-15 tank figures, P
TRENCH_MULTIPLIERS = (2.0, 2.5, 3.0) # DEF-12 fixed-ratio defense, P
AIR_RAID_BASE_LOSS = 0.10             # share of target-town population, P
RADAR_AIR_RAID_REDUCTION = 0.60        # DEF-13 catalog effect
BOMBER_INTERCEPT = 0.50               # 42 §5.8a
NUCLEAR_TOWN_LOSS = 0.60              # 42 §5.8a
FIRST_USE_LEGACY_COST = 0.15          # 42 §5.8a


def smallest_host(strength: float, defenders: int, *, defender_multiplier: float = 1.0) -> int | None:
    target = e5.fighters(defenders, RIFLE, 5000)  # 20 drilled Modern rifle levies; no additional shield factor
    strength_fx = e3.fx(round(strength * 100), 100)
    for count in range(1, 121):
        attackers = e5.fighters(count, strength_fx)
        d_mult = e3.fx(round(defender_multiplier * 100), 100)
        captures = 0
        for stream in range(ROUNDS):
            result = e3.fight(attackers, target, e3.ONE, d_mult, False, e3.fx(4, 10), e3.fx(6, 10),
                              e3.MAX_ROUNDS, False, SEED, stream)
            if result["winner"] == "attacker" and result["a_surv"] >= 4:
                captures += 1
        if captures >= ROUNDS // 2:
            return count
    return None


def part_front() -> None:
    print("== Part 1: Modern rifle and tank force thresholds (C# Combat.Fight port; 400 seeded streams)")
    print(f"  defender: 20 Modern drilled WAR-14 rifle levies (strength {e3.fd(RIFLE):.2f}), no extra shield factor; seed {SEED}")
    print(f"  {'defense reading':>17s} | {'rifle attackers':>15s} | " + " | ".join(f"tank {v:g}" for v in TANK_STRENGTHS))
    for multiplier in TRENCH_MULTIPLIERS:
        trench_defense = e3.fmul(HOME_GROUND, e3.fx(round(multiplier * 100), 100))
        rifle_n = smallest_host(e3.fd(RIFLE), 20, defender_multiplier=e3.fd(trench_defense))
        tank_counts = [smallest_host(v, 20, defender_multiplier=e3.fd(HOME_GROUND)) for v in TANK_STRENGTHS]
        print(f"  trench x{multiplier:<12.1f} | {str(rifle_n):>15s} | " + " | ".join(f"{str(n):>7s}" for n in tank_counts))
    live_trench = e3.fmul(HOME_GROUND, e3.fx(5, 2))
    print(f"  Live middle row: base home defense x{e3.fd(HOME_GROUND):.2f}; DEF-12 adds x2.5 (total x{e3.fd(live_trench):.2f}); tank counter removes only the trench factor.")


def part_air() -> None:
    radar_loss = AIR_RAID_BASE_LOSS * (1.0 - RADAR_AIR_RAID_REDUCTION)
    expected_bomber_loss = BOMBER_INTERCEPT
    print("\n== Part 2: air defense (catalog rule: radar cuts air-raid loss by 60%; bomber interception P=50%)")
    print(f"  illustrative raid loss without radar: {AIR_RAID_BASE_LOSS:.0%} of town population")
    print(f"  with radar: {radar_loss:.0%}; avoided loss: {AIR_RAID_BASE_LOSS - radar_loss:.0%} per raid")
    print(f"  bomber strike interception per radar station: {expected_bomber_loss:.0%}; expected delivered strikes per 10 attempts: {10 * (1 - expected_bomber_loss):.1f}")
    print("  The 60% reduction applies to air raids; the 50% interception is the separate bomber rule in 42 §5.8a.")


def part_nuclear() -> None:
    print("\n== Part 3: single-strike deterrence and treaty arithmetic (doc 42 §5.8a; E8 values are P until implemented)")
    print(f"  one strike against a town of 100: {NUCLEAR_TOWN_LOSS * 100:.0f} deaths; surviving town population {100 * (1 - NUCLEAR_TOWN_LOSS):.0f}")
    print(f"  first-use Legacy cost: {FIRST_USE_LEGACY_COST:.0%}; a live second-strike arsenal leaves the attacker exposed to the same {NUCLEAR_TOWN_LOSS:.0%} town loss")
    for warheads in (1, 3, 5, 10):
        accident = 0.01 * warheads / 5       # 43 §6.5.3 reading, P
        controlled = accident * 0.1          # DIP-13 -90%
        print(f"  {warheads:2d} warheads: annual accident chance {accident:.1%}; with arms control {controlled:.2%}")
    print("  Reading: radar makes conventional raids less effective, while second strike makes nuclear first use costly even through a successful delivery. WAR-16 AI use must include retaliation and Legacy in its forecast.")


def report() -> None:
    part_front()
    part_air()
    part_nuclear()
    print("\nThe trench/tank force row uses the implemented WAR-14/WAR-13/GOV-12 and DEF-12/WAR-15 combat inputs and capture criterion. Air loss and nuclear exchange values remain separate hypotheses.")


if __name__ == "__main__":
    report()
