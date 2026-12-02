# M14 WP-E7-11: the stock AI in an Industry match (2026-11-29)

**Status:** diagnostics, three fixes and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). The WP-E7-11 row: "stock AI reaches KEY-8 unaided; builds the answers it researches".

## Method

The E7 rows are still drafts (WP-E7-13 promotes them), and the stock AI researches only numeric rows. So the AI was run against a **scratch pack with the 56 E7 rows promoted** (`tools/e7_promote_scratch.py`; the real content and pack are untouched) in the harness's `discovery-match --mode industry`, seed 20261019, four AI civilizations, 200 to 230 minutes. The harness report now prints KEY-8's season and, for each civilization and each E7 structure, **blunder telemetry**: whether the project is learned, how many were built, and the first closed gate for each of its towns (N-T8).

## What the first run showed

| Finding | Detail |
|---|---|
| **The economy ignored every E7 completion** | `ProjectCeiling` stopped at Discovery's era 6, so a completed E7 project reached research but never the economy (every E7 "learned" read false, no E7 structure was ever built, in a run where the AI had researched all 418 rows). Fixed: Industry's ceiling is era 7. This also means every earlier E7 test that used `FixtureComplete` was right about the logic but the natural game had never run it. |
| **Nobody laid a railway** | A line's rails had to be in the line town's own store, but rails are made at a rolling-mill town, and nothing carries goods between towns. Fixed: the line is paid from the **realm's** rails (own first, then the other towns by id, as the Palace's plate glass is), and the rolling mills **want the rails the longest wanted line needs** (up to 40). After the fix the civilizations lay 2 to 12 lines each. |
| **The Council did not feel the factory town** | The urgency signals knew famine, threat, disease and low Cohesion only. Now (Industry) the **Cohesion signal** includes the share of factory towns striking or restless (SOC-13, GOV-16 answer it) and the **disease signal** the share of smoky towns (tile pollution 20 or more), and FIR-16 sits in the disease group, so smoke abatement and clean water rise when the towns suffer. |
| **What the AI now builds** (seed 20261019, per civilization, by minute 200) | telegraph lines 14 to 21, railways 2 to 12, gasworks, waterworks, sewers, terrace blocks, museums, polytechnics, Watt engines, puddling mills and converters, steam sawmills; nothing blocked for a reason no town can lift. Generator houses wait for engines with spare power; ironclads and batteries wait for their research and steel plate (the AI learns them last). |

## Pacing: a finding for WP-E7-13

With the E7 effects live, **KEY-7 to KEY-8 takes the stock AI about 70 to 73 minutes** (seasons 493 to 783; the E7 target is 32). KEY-7 itself falls at minute 123 to 125, as the WP-E7-3 audit said. This is a base-cost question (the oracle sized E7 at 110,000 for r about 0.045, and the live E6 growth is lower than assumed), not an AI blunder: the AI researches the whole age in a straight line. The sweep that fixes it is WP-E7-13's.

## Tests

`IndustryMarchTests` gains the realm-rail case (a line is paid from the capital's store, exactly a rail a tile, none from the town's own); `IndustryUnrestTests` gains the Council signals (factory unrest and smoke shares). The full suite is 1859 of 1859; the toy, research and politics goldens and `validate --strict` are unchanged.

## Not done

- **The AI's use of the war answers** (ironclads, batteries, a Dominion plan, the 35% coalition) is WP-E7-11's remaining row; it needs the AI to have learned SEA-17 and DEF-11, which in a straight-line research run come last, so it is better measured after WP-E7-13 retunes the cost. The forecast's `LmCommons` drops LRN-10's x1.5 (renamed stat) and so predicts a slightly slower Insight than the live match; the error is small (the bonus is conditional on teachers) and the forecast stays on the conservative side.
- **A longer horizon:** at 200 minutes the match ends just after KEY-8; towns still queue polytechnics and museums (open but not yet laid down).
