"""Accepted Faith & Fief (E5) anchor values used by the E6 planning oracles.

The source is the final 2026-11-29 80-world holdout documented in
`m12-e5-nonhuman-closeout-status-2026-11-29.md` and
`m12-e5-12-whole-match-closeout-2026-11-29/README.md`. These are E5 observations,
not a live E6 fit.
"""

# 80 accepted natural-start matches, 320 seats; 298 completed KEY-5 to KEY-6.
# The p10/p90 values use linear interpolation over the 298 completed-seat times.
LIVE_E5 = {
    "label": "F-T1 accepted holdout (2026-11-29), 80 worlds, 298 of 320 seats completed KEY-5 to KEY-6",
    "e5_era_base": 7900,
    "key5_to_key6_median_minutes": 23.9,
    "key5_to_key6_p10_p90": (20.37, 27.33),
    "completion_share": 298 / 320,
    "e5_target_minutes": 25.0,
    "growth_per_minute": 0.06,  # carried from the Iron anchor; an E6 planning assumption
}

# E6 fitted baseline in the registry; the forward oracle remains a planning tool.
E6_TARGET_MINUTES = 25.0
E6_ERA_BASE = 18000
