#!/usr/bin/env python3
"""E8 first-pass grid ledger oracle (docs/MVP/42 §5.1; WP-E8-1).

The ledger has one shared capacity pool. A Modern power station's provisional
30 units on 10 L coal reuse the measured-shape Industry Watt input (30 units on
the same 10 L as an atmospheric engine), not an E8 fit. A grid line is one
settlement-to-capital link. Line loss is 10%, reduced to 7% by CER-13. Local
work demand is 0.05 power units per resident; any shortfall is shared
proportionally among connected settlements. NRG-17 retains the same fuel burn
and reduces output by 10%.

This report sizes the provisional rule and exposes its sensitivity. It does
not claim measured E8 throughput, oil conversion, or reactor output. The 45-unit
dam rate is a first implementation input swept at 30/45/60 below.
"""
from __future__ import annotations

import argparse

STATION_UNITS = 30.0
STATION_COAL_L = 10.0
POWER_PER_RESIDENT = 0.05
LINE_LOSS = 0.10
INSULATED_LINE_LOSS = LINE_LOSS * 0.70
CONTROLLED_OUTPUT = 0.90

SCENARIOS = {
    # Late-Modern live traces have roughly 5,000–15,000 people per civilization.
    # The first entry is the capital; these are representative small/typical/large realms.
    "small realm": (1920, 960, 800),
    "typical realm": (3360, 2080, 1440, 1120, 880),
    "large realm": (5600, 4160, 3040, 2400, 1920, 1440, 960),
}


def grid(populations: tuple[int, ...], stations: int, *, insulated: bool = False,
         emission_controls: bool = False, hydro_dams: int = 0,
         hydro_units: float = 45.0) -> dict[str, float]:
    """Return one station-to-star network's fuel, source, loss and town coverage.

    The capital is connected locally. Each later settlement needs one grid line.
    Station capacity is at the capital, so remote demand is converted to source
    units by dividing by one link's efficiency before proportional rationing.
    """
    if stations < 0 or hydro_dams < 0 or hydro_units < 0 or any(population < 0 for population in populations):
        raise ValueError("station count and populations must be nonnegative")
    efficiency = 1.0 - (INSULATED_LINE_LOSS if insulated else LINE_LOSS)
    output_factor = CONTROLLED_OUTPUT if emission_controls else 1.0
    coal_capacity = stations * STATION_UNITS * output_factor
    hydro_capacity = hydro_dams * hydro_units
    gross = coal_capacity + hydro_capacity
    fuel = stations * STATION_COAL_L
    demand = sum(populations[0:1]) * POWER_PER_RESIDENT
    demand += sum(populations[1:]) * POWER_PER_RESIDENT / efficiency
    coverage = 1.0 if demand <= 0 else min(1.0, gross / demand)
    delivered = coverage * sum(populations) * POWER_PER_RESIDENT
    source_used = coverage * demand
    line_loss_units = max(0.0, source_used - delivered)
    hydro_used = min(hydro_capacity, source_used)
    coal_used = max(0.0, min(coal_capacity, source_used - hydro_used))
    fuel_used = 0.0 if coal_capacity <= 0 else fuel * coal_used / coal_capacity
    return {
        "coverage": coverage,
        "gross": gross,
        "fuel": fuel_used,
        "delivered": delivered,
        "line_loss": line_loss_units,
        "line_efficiency": efficiency,
        "hydro_used": hydro_used,
        "coal_used": coal_used,
    }


def report() -> None:
    print("== E8 shared grid ledger (provisional capacity and work-demand inputs)")
    print(f"  station: {STATION_UNITS:g} units / {STATION_COAL_L:g} L coal; demand: {POWER_PER_RESIDENT:g} units/resident")
    print(f"  link efficiency: {1-LINE_LOSS:.0%}; with CER-13: {1-INSULATED_LINE_LOSS:.0%}; NRG-17 output factor: {CONTROLLED_OUTPUT:.0%}")
    print("  connected work bonus: +20% at full coverage, Insight bonus: +10% at full coverage")
    print("  fuel consumption is proportional to served load; a partial load serves every connected town proportionally")
    for name, populations in SCENARIOS.items():
        towns = len(populations)
        links = towns - 1
        print(f"\n{name}: populations={','.join(map(str, populations))}; {links} grid line(s)")
        print("  stations | case                         | fuel L/season | delivered units | loss units | coverage | mean work bonus")
        for stations in range(1, 5):
            cases = (
                ("base", False, False),
                ("CER-13", True, False),
                ("CER-13 + NRG-17", True, True),
            )
            for label, insulated, controls in cases:
                result = grid(populations, stations, insulated=insulated, emission_controls=controls)
                mean_bonus = 0.20 * result["coverage"]
                print(f"  {stations:8d} | {label:28s} | {result['fuel']:13.2f} | {result['delivered']:15.2f} | {result['line_loss']:10.2f} | {result['coverage']:8.1%} | {mean_bonus:15.1%}")
    print("\n== Hydro source sensitivity (P: 30 / 45 / 60 units per staffed dam; hydro dispatches before coal)")
    populations = SCENARIOS["typical realm"]
    print("  typical realm; " + ",".join(map(str, populations)) + " residents; one electrical link per remote town")
    print(f"  {'dams':>5s} {'coal stations':>14s} | " + " | ".join(f"dam {u:>2.0f}" for u in (30, 45, 60)) + " | " + " | ".join(f"fuel L @ {u:>2.0f}" for u in (30, 45, 60)))
    for dams in (1, 2, 3):
        for stations in (0, 1):
            coverage = [grid(populations, stations, hydro_dams=dams, hydro_units=u) for u in (30, 45, 60)]
            print(f"  {dams:5d} {stations:14d} | " + " | ".join(f"{v['coverage']:>7.1%}" for v in coverage) + " | " + " | ".join(f"{v['fuel']:>8.1f}" for v in coverage))
    print("\nE8 live fitting must replace the station output, load, and line-loss assumptions after the first Modern match data is available.")
    print("Hydro output and dispatch priority are also provisional; this sensitivity does not model reservoir flooding or displaced fields.")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.parse_args()
    report()


if __name__ == "__main__":
    main()
