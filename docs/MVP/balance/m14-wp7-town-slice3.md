# M14 WP-E7-7 slice 3: boom and bust, and terraced housing (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Third slice of system C ([41 §5.3](../41-industry-age.md)).

## What was built

| Piece | Detail |
|---|---|
| Factory build speed (TRD-12) | The typed `factory_build_speed x2` is read in `IronLaborOf`: a factory costs half the labor. No other works changes. |
| Boom and bust (TRD-12) | `Economy/LivingEconomyModel.Town.cs`. Each civilization with TRD-12 has a **bust year one year in five** (200 permille), a pure function of the seed, the civilization and the year (stream `economy.bust`), so nothing is stored and a replay busts in the same years. In a bust year the factory's coverage runs at **0.8** and the factory gate refuses a **new** factory (`BuildWhy.BustNoStart`, "Trade is in a bust year; no new factory is started until it turns."). A factory already standing is never lost. |
| Terrace block (BLD-18) | New `IronStructure.TerraceBlock` (appended; Industry only): one to a Town or City, labor 25, 16 block and 6 timber (stone block and timber stand in for the registry's fired brick and tile, as the coaling station did), wanted when the town holds 90% of its housing. Raises the housing cap **x1.3** in a Town or City. |
| Crowding fever | A terraced town adds **x1.2 to its endemic hazard** unless it has waterworks or sewers. Those structures come with WP-E7-8; until then `CleanWaterIn` is false, so a terrace block always carries the fever. |

## Tests (`IndustryTownTests`, 5)

One year in five busts (55 to 105 of 400), the pattern repeats in a replay, none without TRD-12 or in Discovery. A bust runs the factory at exactly 0.8 of its boom coverage and the gate says `BustNoStart`. TRD-12 halves factory labor and leaves the mill alone. A terrace block lifts housing x1.3 and fever x1.2; without BLD-18 neither. The gate needs BLD-18, a town, one a town, and an Industry match.

## Findings and omissions

- **Snapshot layout:** the Industry snapshot now has one more structure kind. Discovery and older modes keep their old count.
- **Not modelled:** the doc's "no new factory starts" covers the gate only; a factory under construction when a bust begins carries on. Housing also lifts the crowding term of Cohesion and the growth cap, which already read `HousingCap`.
- **Open for WP-E7-8:** `CleanWaterIn` must read the waterworks and sewer structures.
- **Not yet measured:** how much a bust year costs a civilization over a match (the oracle assumed a mild effect); it will show in the pacing sweep.
