# M14: refitting the Discovery (E6) age to 25 minutes (2026-12-01)

**Status:** content change on branch `claude/e6-pacing-refit-42a7bc` (cut from `codex/e7-industry`, commit 6de05f9), **uncommitted**. Two numbers moved: the Discovery era base **18,000 to 30,500** and the Industry era base **64,000 to 68,000**.

## In plain words

The acceptance run for Industry found the Discovery age taking about 16 minutes instead of 25 (KEY-6 to KEY-7). The cause is drift, not one change: E5, E6 and the Industry work each made civilizations a little richer in Insight by the time they arrive. The cost was therefore too low. I raised it until the age takes 25 minutes again. Because Industry now starts about 10 minutes later and with more Insight in hand, Industry itself got about 2 minutes faster, so I raised its cost slightly (64,000 to 68,000) to put it back at about 32 minutes, where you accepted it.

## Method

Same as WP-E7-13 and the earlier E6 fits: the stock AI plays whole Industry-mode matches (four civilizations a seed) on a scratch copy of the content with the era base changed, and the time between a civilization's own KEY-6 and KEY-7 is read off (four seasons make a minute). `tools/e6_sweep.py BASE SEED MINUTES SCRATCH` does one match (it rewrites the Discovery base and scales the eight D9 rows, which must stay at twice the base times their type multiplier, 1.0 or 1.5).

**Sweep** (seeds 20261019 to 20261021, 170 minutes, 12 seats; one Grower on seed 20261020 never reached KEY-6, an early-age stall that is not E6, so 11 count):

| Discovery base | KEY-6 to KEY-7 mean | Range |
|---|---|---|
| 24,000 | 20.5 | 14.8 to 26.2 |
| 28,000 | 24.0 | 17.2 to 31.0 |
| 32,000 | 26.8 | 19.0 to 33.5 |

About 0.8 minutes per 1,000 of base. 29,000 was applied first (check cohort below: 23.8), then nudged to 30,500.

## Check cohort (seeds 20261100 to 20261108, the first nine of the Industry acceptance cohort, 36 seats; one seat unfinished or stalled each time)

Minutes, mean (median, p10 to p90, min to max):

| Setting | E5 KEY-5 to KEY-6 | **E6 KEY-6 to KEY-7** | E7 KEY-7 to KEY-8 | KEY-7 reached at minute |
|---|---|---|---|---|
| Before: E6 18,000, E7 64,000 (185 min) | 19.9 (17.2 to 22.0) | **15.1** (11.5 to 17.5; 10.8 to 19.5) | 31.2 (27.0 to 35.5) | 127.4 |
| E6 29,000, E7 64,000 (185 min) | 19.8 | 23.8 (19.5 to 26.8; 16.8 to 28.2) | 28.6 (25.2 to 31.8) | 136.0 |
| E6 30,500, E7 64,000 (215 min) | 19.6 (17.0 to 22.2) | **25.2** (20.5 to 29.0; 15.8 to 31.5) | 29.9 (25.5 to 34.8) | 137.2 |
| **After: E6 30,500, E7 68,000 (215 min)** | **19.6** (17.0 to 22.2) | **25.4** (median 25.8; p10 20.2, p90 29.5; 15.5 to 31.5) | **32.0** (median 31.8; p10 27.5, p90 37.5; 25.0 to 38.2) | 137.4 |

35 of 36 seats finished each age. The first two rows used a 185-minute cap, which cut off the slowest E7 seats and flatters the E7 mean slightly; the last two use 215 minutes. The unrefitted E6 read 15.1 on this cohort and 16.2 on the 40-match acceptance cohort (157 seats), the same drift.

## E5 and E7 bands

- **E5** is untouched (19.6 to 19.9 minutes throughout, about the 20 it was fitted to).
- **E7 left its band** once E6 was refitted: at the old 64,000 it fell from 31.2 to 29.9 (28.6 in the shorter-cap run), because a civilization that has spent longer in E6 arrives at KEY-7 with more Insight a year (the same compounding that made E6 so sensitive). So the E7 base was raised to **68,000** (the 22 late rows rescaled: 136,000 for a plain D9 row, the keystone at 2.5 times the base), which gives **32.0 minutes, the centre of the 30 to 35 window** and in line with the 31 to 34 you accepted.

## What changed

- `content/registries/eras.yaml`: Discovery `base_cost` 18000 to 30500; Industry 64000 to 68000.
- Eight Discovery D9 rows: six at 36,000 to **61,000**, MEC-10 and TRD-11 at 54,000 to **91,500**. The 22 Industry late rows rescaled to the 68,000 base. `cost_reason` texts name the new bases.
- `docs/MVP/38-discovery-age.md` (D8 and §3 length) and `41-industry-age.md` (E6 fit note) record the re-fit.
- New tool `tools/e6_sweep.py`.

## Goldens and checks

- **Content-pack golden changed** (`tests/golden/content-pack.txt`, hash `8e7127a8…`, 468,780 bytes): only because of the cost values above.
- **Toy, research and politics goldens are unchanged**: those checks run 12 to 24 minutes and never reach Discovery or Industry costs (checked, all pass).
- `validate --strict`: 0 errors, 0 warnings. Full suite: **1866 of 1866** pass.
- `playtest/discovery-numeric-e5.pack` is an older artifact (E5 drafts flipped for the playtest) and still carries the 18,000 base; it is not used by any test and was not rebuilt. The normal `civsim.pack` now has E5 numeric, so the playtest kit should use it.

## Caveats

1. The unit is the stock AI on nine seeds (35 seats). The range is wide (15.5 to 31.5) as in earlier E6 fits; a larger cohort would tighten the mean, which here is within a minute of the target.
2. The earlier 29,000 and 30,500 steps were interpolated at 0.8 minutes per 1,000; the cohort confirmed it (23.8 and 25.2).
3. Industry now begins at about minute 137 of a match instead of 127.

## Addendum: after merging main's E5 re-fit (2026-12-01)

Main independently re-fitted E5 (base 6,400 to 7,900). On the merged tree the same nine-seed cohort (215 minutes) read E5 25.4, E6 24.8 and **E7 29.8** (just under the 30 to 35 band), because slower E5 means civilizations arrive carrying more Insight. The E7 base was raised **68,000 to 72,000** (22 late rows rescaled by 18/17; the keystone follows the base).

| E7 base | E5 | E6 | E7 KEY-7 to KEY-8 |
|---|---|---|---|
| 68,000 | 25.4 | 24.8 | 29.8 (median 29.2) |
| **72,000** | 25.4 | 24.8 | **33.5** (median 33.2; p10 27.5, p90 39.8; 25.0 to 45.8; 44% in 30 to 35, 91% in 25 to 40) |

34 of 36 seats finished (2 unfinished at the 215-minute cap). Epidemics 8.04% of deaths, pollution deaths 0.86%, no coal camps ran dry. Sensitivity here was about 0.9 minutes per 1,000 of base. Content-pack golden regenerated; toy, research and politics goldens unchanged; 1869 of 1869 tests pass.
