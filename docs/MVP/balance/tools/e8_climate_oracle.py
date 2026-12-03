#!/usr/bin/env python3
"""E8 bounded shared-climate sizing report (docs/MVP/42 §5.8, §7.4; WP-E8-1).

All values beyond the adult E8 mortality anchor and the documented 1% annual
stress decay / +50% full-stress event ceiling are exposed hypotheses (P). The
emission unit is one pollution unit emitted by all civilizations in one
year. This is a sensitivity report, not a fit to a Modern match or a claim that
the game already models these events.

The 10% check treats climate deaths as an additive hazard against the E8 adult
annual death-rate anchor. Event mortality is deliberately swept: the live model
must derive it from its food-shortfall response before this bound can be accepted.
"""
from __future__ import annotations

DECAY_PER_YEAR = 0.01                 # docs/MVP/43 §13.2 / §13.3: slow shared carry-over (P)
FULL_STRESS_EVENT_BONUS = 0.50         # docs/MVP/42 §5.8: E8 bounded ceiling
E8_ADULT_ANNUAL_HAZARD = 0.003         # docs/MVP/09 §4.1: 0.3% adult anchor
BASE_EVENTS_PER_YEAR = 0.20            # combined drought/flood/storm frequency (P)
THRESHOLDS = (10_000.0, 25_000.0, 50_000.0)
EMISSION_CASES = {
    "one small industrial civilization": 32.0,
    "four active civilizations": 128.0,
    "four high-output civilizations": 512.0,
}
EVENT_HAZARDS = (0.0005, 0.0010, 0.0020, 0.0050)  # excess annual death hazard per event, P


def stress_step(stress: float, annual_emissions: float, threshold: float) -> float:
    """Bounded shared stress with slow decay and proportional emissions input."""
    if not 0.0 <= stress <= 1.0 or annual_emissions < 0.0 or threshold <= 0.0:
        raise ValueError("stress must be bounded and emissions/threshold nonnegative")
    return min(1.0, max(0.0, stress * (1.0 - DECAY_PER_YEAR) + annual_emissions / threshold))


def years_to(stress_goal: float, annual_emissions: float, threshold: float) -> int | None:
    stress = 0.0
    for year in range(1, 100_001):
        stress = stress_step(stress, annual_emissions, threshold)
        if stress >= stress_goal:
            return year
        if stress == 0.0 and annual_emissions == 0.0:
            return None
    return None


def attributable_share(event_hazard: float, stress: float) -> float:
    event_rate = BASE_EVENTS_PER_YEAR * (1.0 + FULL_STRESS_EVENT_BONUS * stress)
    extra = event_rate * event_hazard
    return extra / (E8_ADULT_ANNUAL_HAZARD + extra)


def report() -> None:
    print("== E8 shared climate stress (bounded, provisional inputs)")
    print(f"  recurrence: stress' = min(1, stress x (1 - {DECAY_PER_YEAR:.0%}) + annual emissions / threshold)")
    print(f"  event rate: {BASE_EVENTS_PER_YEAR:.2f}/year x (1 + {FULL_STRESS_EVENT_BONUS:.0%} x stress); stress and events are world-shared")
    print("  annual emissions are scenario inputs in pollution units; threshold is not yet fitted")
    print(f"  {'scenario':38s} | {'emissions/yr':>12s} | " + " | ".join(f"{t:>10,.0f}" for t in THRESHOLDS))
    print("  " + " " * 38 + " | " + " " * 12 + " | " + " | ".join("years to 1.0" for _ in THRESHOLDS))
    for label, emissions in EMISSION_CASES.items():
        vals = [years_to(1.0, emissions, threshold) for threshold in THRESHOLDS]
        print(f"  {label:38s} | {emissions:12.1f} | " + " | ".join(f"{v if v is not None else 'never':>11}" for v in vals))

    print("\n== E8 climate-death budget (adult hazard equivalent; P event severity)")
    print(f"  E8 adult baseline hazard: {E8_ADULT_ANNUAL_HAZARD:.2%}/year; the 10% attributable-share ceiling allows extra hazard <= {E8_ADULT_ANNUAL_HAZARD / 9:.4%}/year")
    full_event_rate = BASE_EVENTS_PER_YEAR * (1.0 + FULL_STRESS_EVENT_BONUS)
    max_event_hazard = (E8_ADULT_ANNUAL_HAZARD / 9) / full_event_rate
    print(f"  at full stress, combined events occur {full_event_rate:.2f}/year; per-event excess hazard must be <= {max_event_hazard:.3%} to meet the ceiling")
    print(f"  {'per-event excess hazard':>25s} | {'share at zero stress':>20s} | {'share at full stress':>20s}")
    for h in EVENT_HAZARDS:
        print(f"  {h:25.3%} | {attributable_share(h, 0.0):20.1%} | {attributable_share(h, 1.0):20.1%}")
    print("\nReading: the 50% event-frequency ceiling is not itself a mortality guarantee. Food shortfall and exposed-population data must set event severity; keep the E8 effect bounded while E9 owns the full climate system.")


if __name__ == "__main__":
    report()
