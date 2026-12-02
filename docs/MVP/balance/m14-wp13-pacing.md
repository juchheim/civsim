# M14 WP-E7-13: promotion and the pacing sweep (2026-11-29)

**Status:** content, tools and test updates, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). The 56 Era-7 rows are numeric and the stock AI plays the age in about 32 minutes.

## Promotion

All 56 E7 rows (55 projects and KEY-8) went from draft to numeric together. Costs come from the era formula (the 22 late rows keep their explicit D9 doubled costs). `validate --strict` was clean except 15 V14 warnings (a row's practice action must feed its own lineage); those rows now practise an action that does: ART-11 teach, BEL-13 ritual, DIP-10 meet strangers, DIP-11 trade, INQ-10 scout, INQ-11 run the telegraph, INQ-12 and INQ-13 scout, MEC-11 factory work, MED-12 heal, SEA-18 sail, SOC-13 socialize, TER-12 mark, WAY-11 scout, WOD-11 chop. The pack now has 419 numeric projects and 112 drafts (E8 and E9). Tests that assumed draft E7 rows or 363 numeric rows were updated (`ContentGoldenTests`, `ResearchSystemTests`, `ResearchSystemTests2`, `IndustryChapterTests.PromotedPack`), and the visible-change test now grants the E7 rows under Industry rules.

## The sweep

`tools/e7_sweep.py BASE SEED MINUTES SCRATCH` runs one stock-AI Industry match at a given E7 base in a scratch copy of the content (it scales the explicit late costs with the base and builds the pack with `--out`), and prints each civilization's KEY-7 and KEY-8 seasons and the minutes between (four seasons a minute). Four AI civilizations a seed, seed 20261019 unless stated:

| E7 base | KEY-7 to KEY-8, minutes (civilizations) |
|---|---|
| 110,000 (the draft input) | 70 to 73 |
| 70,000 | 33.8 to 36.5 |
| 62,000 | 27.8 to 29.0 |
| 65,000 | 30.5 to 32.0 (seed 20261019); seeds 20261020 and 20261021: 22 to 38 |
| 55,000 | 25.0 to 27.5 |
| 40,000 | 17.5 to 20.0 |
| **68,000, six seeds (24 seats)** | **mean 32.2 minutes over the 23 civilizations that reached KEY-8; range 24.5 to 46.8** |

The live curve is gentler than the oracle's closed form (r = 0.0585 would have given about 113,000): about **0.9 minutes for every 1,000 of base** near the target. The three held-out seeds (20261022 to 20261024: 24.5 to 46.8, mean 32.4) agree with the three fit seeds (22 to 38, mean 32.0). **The fitted base is 68,000** (eras.yaml; the 22 late rows scaled with it: 136,000 for a plain D9 row, the keystone at 2.5 times the base), inside the 30 to 35 window. One seat (a Grower, seed 20261020) never reached KEY-7 in the 215 to 230 minutes: that is the E6 pace of a slow civilization, not E7.

## Reading the spread

The 24.5 to 46.8 range is wider than E6's 19 to 31 for a 25-minute age (a 32-minute age has more room), and the slowest seats are those with a coal-poor or small realm: the per-civilization Insight at KEY-7 differs by half. WP-E7-14's large sample reports the unfinished share and the per-archetype spread; nothing here is imputed.

## Not done

- **The long-horizon behaviours:** polytechnics, museums, ironclads and batteries come late in the AI's order and are barely built by KEY-8; measured again in WP-E7-14.
- **Pacing knobs other than the base:** breadth stays 20 (KEY-8 needs 20 of the age's rows), D9 doubling and the 2.5 keystone multiple as drafted.
- **Goldens:** the pack, research and politics goldens were refreshed (checksum only; toy unchanged).
