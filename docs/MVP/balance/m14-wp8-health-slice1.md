# M14 WP-E7-8 slice 1: sewers and waterworks (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). First slice of systems D and F ([41 §5.4](../41-industry-age.md)); food (AGR-13, AGR-18, FOR-11, FOD-11, NUM-12) is slice 2.

## What was built

| Piece | Detail |
|---|---|
| Sewer system (MED-12) | `IronStructure.SewerSystem` (appended), one to a Town or City, labor 60, 24 block (the registry's fired brick). The typed `sanitation 0.6` now counts **only in a town that has one**: density disease -60% (sanitation 0.6 exactly, with no soap needed). Raises the housing cap of the town by **1.384** (1.5 to the 0.8, the doc 09 §5 target). |
| Waterworks (MED-16) | `IronStructure.Waterworks`, labor 35, 10 block and 4 wrought iron. A **pump house**: it works only with an engineer to spare after the engines, mills and generators are crewed, and power hours to spare in the ledger (3 a season); otherwise it has no effect. Working, it cuts the town's **endemic hazard by 40%** and adds **24% sanitation** (40% of the waterborne and crowding classes, 60% of epidemic loss in the oracle). The typed civ-wide hazard is no longer applied everywhere (it was a leak: scope `waterborne_and_crowding` is skipped in the generic modifier). |
| One stacking cap | Sanitation of every kind in an Industry town is capped at **0.88**: density disease never falls below 12% of its raw size (the oracle's floor), so no town reaches zero. The shipped factors (sewer 0.4 x waterworks 0.76 = 0.30 of raw) do not reach it; the cap guards later additions. |
| Clean water | Either one lifts BLD-18's crowding fever (`CleanWaterIn`, the stub from slice 3 of WP-E7-7). |
| Crew and gates | Pump-house crews are wanted from the engineer role like the mills'. Gates: the project, a Town, one to a town, a pump house needs an engine with power hours (`NeedsPower`); both are wanted at 150 people or more (`SanitationNotNeeded` otherwise). |
| Soap | The E3 rule that sanitation counts in full only with soap in store now applies to the soap and older sanitation effects only; sewers and pump houses need none. Outside Industry the function returns exactly what it did. |

## Tests (`IndustryHealthTests`, 4)

Sewer: sanitation 0 before it is built, 0.6 after, only in a Town or City, housing x1.384; pump house: idle with no crew or no engine, then 0.6 endemic and 0.24 sanitation; both stack to 1 - 0.4 x 0.76 and the cap holds; either lifts the terrace fever; gates and Discovery.

## Findings and open items

- **Epidemic share not measured:** the oracle's 3.7% with both and 8.9% without are hypotheses on assumed class shares; the live death attribution comes with the trace in WP-E7-14.
- **MED-10 and MED-11** are applied as before (their typed civ-wide hazards, E6's rule and the generic modifier); only MED-16 was scoped to its town.
- **Left in WP-E7-8:** food (slice 2): AGR-13 (yield and farm labor), AGR-18 (fertilizer), FOR-11, FOD-11 (canning), NUM-12 (planner stockpile), with the 09 §5 cap checks.
