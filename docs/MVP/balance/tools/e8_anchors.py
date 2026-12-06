"""E8 research-oracle inputs (docs/MVP/42 §7).

The owner-selected duration and first era-base input are stable decisions. The KEY-8 Insight rate uses one preliminary four-seat observation from a
Modern-mode infrastructure trace; it is not a held-out E7 pacing fit. Replace it with a multi-seed KEY-8 rate distribution before promoting E8.
"""

E8_ERA_BASE = 400_000
E8_TARGET_MINUTES = 32.0
E8_TARGET_RANGE = (30.0, 35.0)

# One seed-20261208 Modern trace, sampled at each seat's KEY-8 completion before the following --grant-e8 step.
# Seats were Council/Builder and Warlord Grower, Warlord, and Sage. This is preliminary telemetry, not an accepted anchor.
KEY8_LIVE_SAMPLE_INSIGHT_PER_MINUTE = (52_745.14, 60_127.11, 45_033.91, 98_851.77)
KEY8_INSIGHT_PER_MINUTE = 56_436.125  # median of the four observations above
KEY8_SOURCE = "one seed-20261208 Modern trace; median of four pre-grant KEY-8 observations, preliminary only"

# docs/MVP/42 §7.2 scenario range for insight growth during Modern.
E8_GROWTH_CASES = (0.035, 0.045, 0.0585)

# Existing-age anchors used only to price prerequisite backfill (docs/MVP/38, 41).
ERA_BASES = {0: 22, 1: 50, 2: 150, 3: 400, 4: 1200, 5: 7900, 6: 18000, 7: 110000, 8: E8_ERA_BASE}
ERA_LAG_MULTIPLIER = 0.7
