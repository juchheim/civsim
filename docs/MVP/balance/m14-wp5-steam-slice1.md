# M14 WP-E7-5 slice 1: the Watt engine, INQ-12 and MIN-11 (2026-11-28)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). First slice of system A ([41 §5.1](../41-industry-age.md)); the rest of WP-E7-5 follows. Everything here is inert unless the match plays the Industry chapter; every E7 row is still `draft`, so only a test or a diagnostic grant can reach it. Numbers come from [e7_power_oracle](../balance/m14-wp1-oracles.md) and are provisional.

## What was built

| Piece | Detail |
|---|---|
| E7 works | `IronStructure` appended with `WattEngine, PuddlingMill, BessemerConverter, SteamSawmill, GeneratorHouse` and their specs (registry costs, cast and wrought iron counted as bloom iron, fired brick as block). Only the Watt engine has a gate yet; the other four stop at "no such structure" until their slices. |
| Snapshot layout | `SnapshotIronStructureCount` is the whole enum in Industry and **ends at the Renaissance Palace in Discovery**, so a Discovery save carries exactly the kinds it always did. `FixtureIronKindCount` follows. |
| Watt engine | Built in a Town of 80 or more with NRG-07, coal and a want (a flooded seam, or a power shortfall at 150 people); **at most two engines of either kind to a town**; once NRG-07 is learned no new atmospheric engine is built in Industry (Discovery is unchanged). Two engineers each, the same `engineer` role. |
| Power | **30 units on the 10 L an atmospheric engine burns** (one third of a litre a unit, e7_power_oracle Part A); **INQ-12 burns 5/7 of that**, adding no power. Watt engines are fired first; coal short of the full burn gives units in proportion; it drains a flooded seam with the same fixed 2-unit draw. One ledger, no stacking multiplier. |
| MIN-11 | A **pumped** deep seam yields twice a dry one (a flooded one still half); Industry only. |
| State | `EngineUnits` bound raised to 60 in Industry for the snapshot check; no new state, so no new bytes. |
| Fixtures | `BronzeFixture.CreateIndustryWithCoal` and `CreateIndustryWithDeepCoal`. |

## Isolation

The Discovery path of `BurnEngines`, `EngineCoalWants`, `SteamReadout` and the seam factor is the same code path as before when there is no Watt engine (the Watt branch runs only when `WattCount > 0`, which needs `IndustryChain`). The existing `DiscoverySteamTests` pass unchanged next to the six new `IndustrySteamTests`.

## Tests (`IndustrySteamTests`)

Gate (needs NRG-07, a town, coal and an Industry match; two engines of either kind fill a town; the Watt engine supersedes new atmospheric builds only in Industry); 30 units on 10 L; INQ-12 burns 7.14 L for the same 30 units; part-fed engine gives units in proportion; coalless and crewless engines idle; mixed engines fire Watt first and add in one ledger (30 + 10); a Watt engine pumps a flooded seam and opens its coal camp; MIN-11 doubles a pumped deep seam, never a flooded one, never in Discovery.

## Still to do in WP-E7-5

1. **Goods and mills:** an Industry goods block (rails, dynamite, cement), the puddling mill and the Bessemer converter, their recipes (`puddle_iron`, `roll_rails`, `bessemer_steel`) in the metal planner, power and puddler staffing, soot.
2. **Mining:** firedamp roll per deep camp-season (seeded, kills part of a crew, idles the camp), MIN-17 (-80%), MIN-12 and CHM-11 dynamite (x2 mine and quarry output).
3. **Building:** cement, BLD-14 (large works labor x0.7), the steam sawmill, MEC-11 (factory ceiling x3, repairs half), the generator's 10-in 8-out conversion.
4. Exit gate: the ledger conserves (inputs equal outputs per recipe), mills, converter and firedamp tests.
