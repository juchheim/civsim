# M14 WP-E7-7 slice 2: unrest and strikes (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Second slice of system C ([41 §5.3](../41-industry-age.md)).

## What was built

| Piece | Detail |
|---|---|
| Unrest reading | `Economy/LivingEconomyModel.Unrest.cs`. For a town with a factory, puddling mill or converter: operatives' share of adults (x100, up to 30) + pollution on its tile / 4 (up to 25) + crowding against housing (up to 20) + food shortfall x30 (up to 30) + low Cohesion, `(60 - Cohesion) / 2` (up to 20). A calm, fed, crewed town reads about 15 to 25. |
| Strike roll | Each season, before the works are used: odds `min(400, 8 x (unrest - 30))` permille, times the typed `strike_odds` (SOC-13 x0.5, GOV-16 x0.5, both x0.25). A seeded stream `economy.strike` keyed on town and season, so a replay strikes in the same seasons. A town under 30 never strikes. |
| Effect | A strike idles the factory (coverage 0) and the puddling mills and converters for the season (and so their smoke and recipes). The generator house runs on. |
| Run | Strikes in a row are counted (a calm season takes one off). |
| Cohesion drain | A town whose factory is crewed by half its operatives or more loses **6** points of Cohesion target (SOC-13: 3). Industry only. |
| Secession feed | A run of 2 strikes with Cohesion under 30 counts the season toward the existing secession counter (below 15 for 8 seasons), at the typed `secession_roll` rate (GOV-13 x0.7: a seeded roll per season). The same modifier lowers the E6 colony independence odds. |
| GOV-16 | The typed `factory_coverage_cap` (0.85) now caps `FactoryCoverage`. |
| State | A per-town `struck` flag and strike run, hashed and snapshotted only in Industry (own section after pollution). |

## Tests (`IndustryUnrestTests`, 6)

The reading adds up (calm town 30 or less, +25 for pollution 100, +30 for hunger); odds follow the formula and SOC-13 and GOV-16 halve them (x0.5, x0.25); a strike idles the mill and ends; strikes are the same in two runs, occur under strain and never in a calm town over 12 seasons; the drain is 6 and 3 with SOC-13, none without a factory or in Discovery; a run of two feeds secession under 30 Cohesion and GOV-13 passes about 70% of seasons; GOV-16 caps coverage.

## Findings and omissions

- **SOC-13's typed `cohesion +3 here` is not read:** that scope needs a structure and never fires; the halving is in code (the drain), which is what the row text says. The typed effect is harmless prose.
- **GOV-16's inspector role and `inspect_works` action are not modelled:** the research alone takes the cap and the strike halving; a staffed inspector per district, and "the operatives' smoke hazard halved", are left for a later pass.
- **Not yet measured:** natural-play strike frequency (N-T6) and the share of strike-fed secessions. The odds constants (threshold 30, 8 permille a point, cap 40%) are provisional; they need the live trace that also measures pollution deaths (N-T5), to be run when slice 4 is done.
- **No Chronicle line or alert yet:** WP-E7-12.
