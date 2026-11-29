# M14 WP-E7-7 slice 1: pollution (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). First slice of system C, the factory town ([41 §5.3](../41-industry-age.md)). Later slices: unrest and strikes (SOC-13, GOV-13, GOV-16), boom and bust (TRD-12), housing (BLD-18), gasworks and dyes (FIR-13, CHM-10).

## What was built

| Piece | Detail |
|---|---|
| Pollution field | `Economy/LivingEconomyModel.Pollution.cs`: a per-tile value 0 to 100, Industry only, hashed and snapshotted only there (optional section after the Industry goods). Fades a tenth a season, to zero under 0.01. |
| Who writes it | A civilization with its **own KEY-7**. Before it, the E6 soot rule runs unchanged; after it, the civ's works write pollution and stop writing soot (so the two never double). |
| What smokes | Per works: a powered factory, each running puddling mill, converter and steam sawmill, fired engines (while the town has steam power), coke ovens beside coal, and a running railway line at half a works. Gasworks and textile mills join with FIR-13 and CHM-10 in a later slice. |
| How much | 3 a season at the site and 1.5 on each of the six tiles beside it, per works (provisional): one works settles near 30, three near the 100 cap. |
| Hazard | Adults and elders (age 14 and up): endemic, epidemic and injury hazards x(1 + 0.3 P / 100) for the pollution P on the town's tile (1.3 at 100). Senescence, starvation and exposure are not touched. |
| Yield | A field on a polluted tile yields x(1 - 0.2 P / 100): terraces, flooded and dry fields, and the income estimate. |
| FIR-16 | The typed `pollution_emitted x0.6` cuts a works' emission by 40%; with it, 30% of the site's share moves evenly to the tiles two away (moved, not erased). |

## Tests (`IndustryPollutionTests`, 5)

Site value equals 3 per works and the ring is written; before KEY-7 there is soot and no pollution (and after, no soot); hazard 1.3 and 1.15, yield 0.8 at pollution 100 and 50, both exactly 1 in Discovery; a tenth fades a season (50, 45, 40.5); FIR-16 total ratio 0.6, site share under 0.6, more tiles polluted.

## Findings and open items

- **Not yet measured:** the N-T5 budget (dirty growth costs under 10% of deaths) needs a live trace with several works in one town; the constants (3 and 1.5, hazard 0.3, yield 0.2) are the doc's, the emission rate is provisional. A death attribution readout is the next addition to the harness.
- **Kept simple:** the hazard acts on three causes, not on every adult cause; GOV-16's "operatives' smoke hazard halved" is a slice-2 item.
- **The view** still draws soot as before; the pollution overlay and the town's smoke belong to WP-E7-12.
