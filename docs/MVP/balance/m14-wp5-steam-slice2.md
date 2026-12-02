# M14 WP-E7-5 slice 2: the Industry goods, the puddling mill and the Bessemer converter (2026-11-28)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Second slice of system A ([41 §5.1](../41-industry-age.md)); continues [slice 1](m14-wp5-steam-slice1.md). Inert unless the match plays the Industry chapter; every E7 row is still `draft`, so only a test or a diagnostic grant reaches it. Numbers follow [e7_power_oracle](m14-wp1-oracles.md) and are provisional.

## What was built

| Piece | Detail |
|---|---|
| Industry goods | `IndustryGood { Rail, Dynamite, Cement }` (G-RAIL, G-DYNAMITE, G-CEMENT) in **their own per-settlement array and snapshot tail**, after the Discovery goods; hashed and written only in an Industry match and only while non-zero. Slots, stock reads and writes, recipe slot resolution, the planner's slot count and the slot-to-id map all know them. A recipe that touches them is disabled outside Industry. |
| Puddling mill (MET-14) | Gate: Industry, a Town of 120 or more, a forge, coal, a power source; one to a town, **three to a civilization**; wanted where iron is smelted or held. Recipes `puddle_iron` (1.2 iron + 0.8 coal -> 1 wrought iron) and `roll_rails` (1.2 wrought -> 1 rail) run only while the mill **works**. |
| Bessemer converter (MET-15) | Gate: beside a puddling mill, coal; one to a town, **two to a civilization**. Recipe `bessemer_steel` (1.1 iron + 0.6 coal -> 1 steel). |
| Crews | A mill or converter takes **two engineers** (the engine's crew; the registry's puddler is counted in the engineer role until a role of its own lands). Engines are crewed first; mills take what is left. |
| Power | Each works draws **5 power units** from what the shared ledger has left after grinding, sawing and powered craft; puddling mills are served before converters. No crew or no power: the works idles and its recipes are unavailable. |
| Planner wants | A running mill wants 12 L of wrought iron and 6 rails, a converter 8 L of steel, a Town with a kiln and CHM-09 12 cement, a Town with MIN-12 and CHM-11 4 dynamite, and the coal the works burn (20 L a works on hand, so a camp is opened for it). The consumers (railways, rifles, building) arrive in later slices. |
| Soot | Each running mill or converter adds what a factory does to its tile and the ring around it (the factory's own rule is unchanged). |
| Build text | New reason `MillNotNeeded`, appended to the enum, with its sentence. |

## Isolation

New state exists only when `IndustryChain` is on: the goods array, its hash and snapshot sections, the crews and the soot of mills. Every touched shared path keeps its old result when there is no Industry state: the Discovery soot rule counts `FactoryCount` exactly as before, `EngineersWanted` adds a term that is zero outside Industry, and `PlanSlots` grows by zero. Goldens and the earlier suites are the check (below).

## Tests (`IndustryMillsTests`, 9)

Gate (needs MET-14, a Town, a forge, coal, power, an Industry match; the converter needs MET-15 and a mill beside it and is one to a town); **each batch spends exactly its inputs and makes exactly its output** (puddle, roll, Bessemer: every figure to 1e-5, with the 5% artisan loss every Fief-or-later recipe already carries); left to run, the mill meets its standing wants (12 L wrought, 6 rails) and never spends less than the recipe asks; the converter stops at its steel want; idle without a crew or power; soot rises only with a working mill; the new goods exist only in Industry and Discovery cannot run their recipes; the Industry goods survive a snapshot and move the checksum.

## Findings from the exploration

- In a lone 160-person town the metal planner's labor share is small, so a running mill makes about a litre of wrought iron a season until the wants are met (19 L of wrought iron, 6 rails by season 11). The pace is the existing metal economy's push cap, not the mill; a real Industry civilization has many more hands.
- Coal behaves as the oracle predicts: the engine's 10 L a season and the mill's 0.8 L a litre together drain a 300 L store in about 25 seasons and the engine's coal want then opens a camp.
- A civilization's mills are capped at three and its converters at two; **there is no per-mill throughput cap yet** (the oracle's "Bessemer x10" is not modelled): the planner's labor is the only limit.

## Still to do in WP-E7-5

1. **Mining:** firedamp roll per deep camp-season (seeded, kills part of a crew, idles the camp), MIN-17 (-80%), MIN-12 and CHM-11 dynamite (x2 mine and quarry output, consuming G-DYNAMITE).
2. **Building:** BLD-14 (large works labor x0.7, spending cement), the steam sawmill, MEC-11 (factory ceiling x3, repairs half), the generator's 10-in 8-out conversion.
3. A role of its own for the puddler, and a per-works throughput cap if the live runs need one.
