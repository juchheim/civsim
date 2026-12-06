"""E8 research-oracle inputs (docs/MVP/42 §7).

The owner-selected duration and first era-base input are stable decisions. The KEY-8 Insight rate uses one preliminary four-seat observation from a
Modern-mode infrastructure trace; it is not a held-out E7 pacing fit. Replace it with a multi-seed KEY-8 rate distribution before promoting E8.
"""

import re
from pathlib import Path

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

# Existing-age bases used to price prerequisite backfill come from the live registry so E6/E7 refits cannot leave stale oracle inputs.
_ROOT = Path(__file__).resolve().parents[4]
_ERAS = (_ROOT / "content" / "registries" / "eras.yaml").read_text(encoding="utf-8")
ERA_BASES = {
    int(era): int(base)
    for era, base in re.findall(r"^\s*- \{id:\s*(\d+),\s*name:.*?base_cost:\s*(\d+)", _ERAS, re.MULTILINE)
}
if any(era not in ERA_BASES for era in range(8)):
    raise ValueError("content/registries/eras.yaml must define era bases 0 through 7")
ERA_BASES[8] = E8_ERA_BASE
ERA_LAG_MULTIPLIER = 0.7
