# M14 WP-E7-10 slice 3: army supply and the rail march (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Last slice of system G ([41 §5.7](../41-industry-age.md)); WP-E7-10 is built with it.

## What was built

| Piece | Detail |
|---|---|
| Army supply (FOD-11) | The typed `army_supply_range` x2 is read where a force is supplied: a town that holds **ten cans** of food (and the civilization FOD-11) supplies a siege or a campaign at **twice** the supply reach (10 tiles becomes 20), through `SupplyReachOf` in the two siege-supply checks. With nine cans, or without FOD-11, nothing changes. |
| Explorers | The same stat doubles `ExpeditionRange` for a civilization with such a town anywhere (its parties carry the cans). |
| Rail march (TRN-12) | `Travel` (the tiles a march or a party takes on foot) now reads the railway: from a **running** rail town to the capital, or back, the walk takes **a fifth** of the tiles (rounded up, at least one); between two running rail towns by way of the capital, the two legs at a fifth. A line with no coal, or cut, gives nothing. Industry only; every other mode keeps the walk. |
| Telegraph | The row says it "coordinates" armies; the sim has no order lag to remove, so its military effect is the Cohesion relief it already gives (WP-E7-6); no separate rule. |

## Tests (`IndustryMarchTests`, 2)

Canned food: supply reach 10 without cans or FOD-11, 20 with both, 10 again at nine cans, expedition range doubled and restored, Discovery 10. Rail march: a handed-over second town 21 tiles from the capital walks 21 with no line, and 5 once its line runs, both ways; with the coal gone it walks 21 again.

## Findings and omissions

- **Breech artillery is deliberately not typed:** the row asks for firepower x3 "fitted against the force tables before it is typed"; the combat oracle fits the rifle (slice 1) and the battery (slice 2) but has no artillery rung, so nothing is invented here. It is the one WAR-14 clause open; a fit belongs to the pacing and balance pass (WP-E7-13) if the large sample shows artillery missing.
- **CHM-11's shell filler** is the same clause (no artillery to fill).
- **WP-E7-10 as a whole:** rifle rung, war price, coastal battery, ironclad and blockade rule, canned supply, rail march. The AI (WP-E7-11) must learn to build and use them.
