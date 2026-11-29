"""Live Discovery (E6) anchors used by the E7 oracles. One place to edit when a newer natural-play run is recorded.

Each anchor names its source run so a reader can tell how stale it is. E6 and E5 are still being balanced (numbers only), so every value
here is a moving input: re-run the E7 oracles after each E6 rebase.
"""

# Registry bases read by the oracles (content/registries/eras.yaml at the time of writing).
E5_ERA_BASE = 6400
E6_ERA_BASE = 18000
E7_ERA_BASE = 110000        # draft input typed by WP-E7-2 (docs/MVP/41 D13); the fit replaces it

# docs/MVP/41 D2: 32 minutes from KEY-7 to KEY-8, inside the owner's 30 to 35.
E7_TARGET_MINUTES = 32.0
E7_TARGET_RANGE = (30.0, 35.0)

# The old E6 anchor the doc 41 sizing used (m13-wp12-pacing-slice5.md, 2026-11-25): base 18,000 gave 24.9 minutes, 12 of 12 civilizations, and a
# held-out 25.25. It was measured with E5 granted at KEY-5 (E5 was draft). It no longer describes the build.
OLD_E6 = {
    "label": "slice 5 + held-out (2026-11-25), --grant-e5, base 18,000",
    "minutes_key6_to_key7": 24.9,
    "growth_per_minute": 0.0585,          # fitted to 14,000 / 16,000 / 18,000 -> 21.7 / 23.4 / 24.9 minutes
    "insight_per_minute_at_key7": 35000,  # doc 41 §7.1, from the 27,000 to 34,000 a year logged in slice 1
}

# LIVE_E6: natural play on the current build (E5 and E6 promoted, no grants), Industry mode (identical to Discovery until KEY-7; checked on seed 1).
# `civsim-harness e7-probe --pack civsim.pack --seed {1,3,5,7} --seeds 2 --minutes 140`, 8 worlds x 4 seats (docs/MVP/balance/m14-wp3-e7-probe-output.txt
# and m14-wp1-live-anchor-output.txt: the second run records Insight at each keystone). Edit by hand only with a new run.
LIVE_E6 = {
    "label": "e7-probe natural play, 8 worlds x 4 seats (2026-11-28)",
    "minutes_key6_to_key7_mean": 14.5,    # 31 of 32 seats reached KEY-7 by minute 140; mean 14.5, median 15.0, range 9.4 to 18.3; by archetype Builder 11.8, Warlord 13.8, Grower 16.0, Sage 16.2
    "minutes_key5_to_key6_mean": 20.3,    # range 16.3 to 24.4
    "minutes_key4_to_key5_mean": 19.7,
    "insight_per_minute_at_key7_median": 45036,  # 31 seats; mean 45,943, p25 37,672, p75 54,602 (Insight a year = a minute: four seasons a minute)
    "insight_per_minute_at_key6_median": 28981,
    "growth_per_minute_key6_to_key7": 0.0359,    # median per seat of ln(I_key7 / I_key6) / minutes; KEY-5 to KEY-6 was 0.0722 (the growth is already slowing as the map fills)
}
