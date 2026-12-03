#!/usr/bin/env python3
"""E8 first-pass grid ledger oracle (docs/MVP/42 §5.1; WP-E8-1).

The ledger has one shared capacity pool. A Modern power station's provisional
30 units on 10 L coal reuse the measured-shape Industry Watt input (30 units on
the same 10 L as an atmospheric engine), not an E8 fit. A grid line is one
settlement-to-capital link. Line loss is 10%, reduced to 7% by CER-13. Local
work demand is 0.2 power units per resident; any shortfall is shared
proportionally among connected settlements. NRG-17 retains the same fuel burn
and reduces output by 10%.

This report sizes the provisional rule and exposes its sensitivity. It does
not claim measured E8 throughput, oil conversion, dam output, or reactor output.
"""
from __future__ import annotations

import argparse

STATION_UNITS = 30.0
STATION_COAL_L = 10.0
POWER_PER_RESIDENT = 0.2
LINE_LOSS = 0.10
INSULATED_LINE_LOSS = LINE_LOSS * 0.70
CONTROLLED_OUTPUT = 0.90

SCENARIOS = {
    # settlement populations, where the first entry is the capital
    "small realm": (240, 120, 100),
    "typical realm": (420, 260, 180, 140, 110),
    "large realm": (700, 520, 380, 300, 240, 180, 120),
}


def grid(populations: tuple[int, ...], stations: int, *, insulated: bool = False,
         emission_controls: bool = False) -> dict[str, float]:
    """Return one station-to-star network's fuel, source, loss and town coverage.

    The capital is connected locally. Each later settlement needs one grid line.
    Station capacity is at the capital, so remote demand is converted to source
    units by dividing by one link's efficiency before proportional rationing.
    """
    if stations < 0 or any(population < 0 for population in populations):
        raise ValueError("station count and populations must be nonnegative")
    efficiency = 1.0 - (INSULATED_LINE_LOSS if insulated else LINE_LOSS)
    output_factor = CONTROLLED_OUTPUT if emission_controls else 1.0
    gross = stations * STATION_UNITS * output_factor
    fuel = stations * STATION_COAL_L
    demand = sum(populations[0:1]) * POWER_PER_RESIDENT
    demand += sum(populations[1:]) * POWER_PER_RESIDENT / efficiency
    coverage = 1.0 if demand <= 0 else min(1.0, gross / demand)
    delivered = coverage * sum(populations) * POWER_PER_RESIDENT
    source_used = coverage * demand
    line_loss_units = max(0.0, source_used - delivered)
    fuel_used = fuel * coverage
    return {
        "coverage": coverage,
        "gross": gross,
        "fuel": fuel_used,
        "delivered": delivered,
        "line_loss": line_loss_units,
        "line_efficiency": efficiency,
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
    print("\nE8 live fitting must replace the station output, load, and line-loss assumptions after the first Modern match data is available.")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.parse_args()
    report()


if __name__ == "__main__":
    main()
