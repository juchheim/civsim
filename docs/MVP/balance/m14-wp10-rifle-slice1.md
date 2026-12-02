# M14 WP-E7-10 slice 1: the rifle rung (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). First slice of system G ([41 §5.7](../41-industry-age.md)); coastal batteries, ironclads and blockade (slice 2) and rail and supply (slice 3) follow.

## What was built

| Piece | Detail |
|---|---|
| Rifle good | `IndustryGood.Rifle` (`G-RIFLE`), appended; the registry recipe `make_rifle` (0.4 steel, 0.5 wood, 0.2 parts, at a forge) now has a slot. |
| Planner and stock | `Economy/LivingEconomyModel.Rifle.cs`: after WAR-14 a town wants one rifle per levy fighter (the bows' count, at most 40), at most three a season, from steel, parts and the cut wood above the reserve, in a season of enough food; rifles count in the arms the town holds (military good lists, targets and reserves), wear out in 60 seasons, and are lost with the fallen like muskets. |
| Weapon | `Combat.RifleStrength` **3.5** (oracle Part 1: a rifle levy at the x1.5 drill is 5.25, 21 levy against 20 steel professionals, ahead of a drilled musket line's 28 against 31). The levy fires before the melee and ignores shield casualty cuts, like a musket; a rifle outranks a musket in the ladder when both are held. The arms view carries `Rifle` and `StockRifle`. |
| War's price | WAR-14's typed `war_cohesion_cost` x1.5 is applied to every war Cohesion loss of the civilization that has it (`WarCohesion`): an E6 war costs 10, after WAR-14 15, and with DIP-11's halving 7.5, as the oracle's Part 3. |

## Tests (`IndustryRifleTests`, 5)

A rifle lifts the defenders and beats a musket in the same hands; rifles do nothing without WAR-14 or in Discovery; the planner wants up to three at a forge with steel, parts and wood and none without them, none when full, and they wear out; per-rifle conservation (with the 5% artisan loss); the war's Cohesion price x1.5 and the gain untouched.

## Findings and omissions

- **Breech artillery is not modelled:** the row's "rifles and breech artillery give firepower x3" has no artillery counterpart here; cannons keep their E5/E6 strength. The oracle fits only the rifle; an artillery row would need its own fit (WP-E7-13 or a later pass).
- **CHM-11 shell filler** has no consumer for the same reason; dynamite keeps its blasting use.
- **View:** the frame's arms share has no rifle percentage yet (`LookRifles` is already in the Iron frame's look bits); WP-E7-12.
- **No content change:** goldens unchanged; toy, research, politics and `validate --strict` pass.
- **Left in WP-E7-10:** slice 2 (DEF-11 coastal battery, SEA-17 ironclad, blockade rule, battery gun strength about 7 per oracle Part 2b) and slice 3 (FOD-11 army supply x2, rail x5 and telegraph coordination for armies).
