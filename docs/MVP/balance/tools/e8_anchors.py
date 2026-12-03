"""E8 research-oracle inputs (docs/MVP/42 §7).

The owner-selected duration and first era-base input are stable decisions. The KEY-8 Insight rate is still a planning estimate because this
branch has no integrated E7 match fit yet. Replace that estimate only when an E7 live run records KEY-8 rate and growth.
"""

E8_ERA_BASE = 400_000
E8_TARGET_MINUTES = 32.0
E8_TARGET_RANGE = (30.0, 35.0)

# docs/MVP/42 §7.1's pre-E7 estimate, explicitly not a measured result.
KEY8_INSIGHT_PER_MINUTE = 227_000.0
KEY8_SOURCE = "planning estimate from docs/MVP/42 §7.1; awaiting integrated E7 live fit"

# docs/MVP/42 §7.2 scenario range for insight growth during Modern.
E8_GROWTH_CASES = (0.035, 0.045, 0.0585)

# Existing-age anchors used only to price prerequisite backfill (docs/MVP/38, 41).
ERA_BASES = {0: 22, 1: 50, 2: 150, 3: 400, 4: 1200, 5: 7900, 6: 18000, 7: 110000, 8: E8_ERA_BASE}
ERA_LAG_MULTIPLIER = 0.7
