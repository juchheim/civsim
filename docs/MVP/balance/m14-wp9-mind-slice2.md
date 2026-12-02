# M14 WP-E7-9 slice 2: the Exhibition Hall, microscope, INQ-10 and INQ-13 (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Second slice of system E ([41 §5.5](../41-industry-age.md)).

## What was built

| Piece | Detail |
|---|---|
| Great Exhibition Hall (BLD-17) | `IronStructure.GreatExhibitionHall` (appended), built exactly like the Renaissance Palace: a Wonder (one in the world, in the realm's largest Town), needs BLD-17, STN-13 and a master mason (`NeedsMasterMason` until the town trains one), labor 160, 30 block, 24 iron (raw iron stands in for wrought) and **plate glass from the realm's stores** (20 as typed; **10 after WP-E7-14**, when no civilization could make 20) (the palace's rule: `PlateGlassWonderNeed` generalises the palace-only want, so the planner makes plate glass while either Wonder is being built; the palace still wants 6). Completing it earns the Wonder's Legacy (`WonderProject` BLD-17) and `HoldsWonder(civ, "great_exhibition_hall")` is true. |
| Microscope (CER-12) | `IndustryGood.Microscope` (`G-MICROSCOPE`); the registry recipe `make_microscope` now has a slot (0.5 plate glass, 1 part, 0.2 bronze make one). The planner wants one microscope in the realm. **Germ theory (MED-11) works only with one**: its typed all-disease x0.7 is taken out of the civilization-wide cause modifier and applied as `GermTheoryFactor` to the endemic hazard where the realm holds a microscope (the cache would otherwise go stale as the microscope appears and is lost). |
| Modern chemistry (INQ-10) | Research side: the typed `chm_met_research_cost` x0.85 multiplies the cost of every CHM and MET project through the same diffusion floor as INQ-08 and NUM-11 (`EffectiveCost`), so no stack passes the floor of 0.5. Like every cost discovery it spreads in as a skill: right after learning it the cut is a small part of the 15%. |
| Breeding theory (INQ-13) | The typed `for_hus_effects` x1.1 lifts every FOR and HUS effect a tenth (`BreedingLift`, the pattern of INQ-09's `NewtonLift`: `1 + (v - 1) x 1.1` for a multiplier, `v x 1.1` for a percentage). HUS-12's herd yield 1.10 becomes 1.11. Industry only. |

## Tests (`IndustryMindTests`, 4)

Hall: needs a master mason, then opens; held after it stands; one in the world; no BLD-17 or in Discovery, closed. Microscope: germ theory 1 without, 0.7 with one; no MED-11 or Discovery, 1; the recipe spends exactly its inputs. INQ-13: 1.10 to 1.11 on HUS-12, nothing else moves, Discovery unlifted. INQ-10: CHM and MET costs fall, an AGR cost does not (needs a numeric INQ-10 and the Discovery keystones including KEY-7 before an E7 grant).

## Findings and omissions

- **INQ-13's coal and oil reveal is not in the simulation:** there is no deposit fog in the economy (camps may be placed anywhere the planner can reach), so it belongs to the view (WP-E7-12): the player's map shows basins inside the civilization's own territory, never a rival's.
- **BLD-17's "+1 Beacon and city Cohesion while standing"** is not modelled; the typed row carries Legacy only, as the other Wonders in this sim do (the Dome, the Palace).
- **INQ-11 and CER-12's "enabling" role** are research prerequisites already; INQ-11 has no effect of its own.
- **INQ-10 adoption:** the same-day cost ratio is near 1; the full -15% appears as the discovery spreads (as for all skills). The pacing sweep (WP-E7-13) is where it counts.
- **Left in WP-E7-9:** slice 3: DIP-10 balance of power (symmetric), DIP-11 international law, GOV-13's Cohesion and BEL-13's faith loosening.
