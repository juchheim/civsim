# M14 WP-E7-6 slice 1: the railway (2026-11-28)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). First slice of system B ([41 §5.2](../41-industry-age.md)). Inert unless the match plays the Industry chapter; every E7 row is still `draft`. Numbers follow [e7_power_oracle Part C](m14-wp1-oracles.md) and are provisional.

## What was built

| Piece | Detail |
|---|---|
| The line | `IronStructure.Railway` (appended, Industry snapshots only): **one line from a town to its capital** on the straight line the road, bridge and Cohesion rules already use. Gate: Industry, TRN-12, a member town that is not the capital, joined to the capital by land, a **bridge where a river lies on the line**, and **rails in store, one a tile** (the walking distance, at least one). Wanted where the walk beats the free Overreach distance or a coal camp lies three or more tiles out. Labor and sleepers are the spec's fixed part (36 work-seasons, 12 timber); the rails are paid at completion. |
| Running | A line **runs** while it is linked (TRN-12 learned, any river bridged), **uncut**, and the town holds the **coal for its trains**: 0.1 L a tile each season, burned at the season step. No coal, no trains: the line idles and burns nothing. |
| Cut | A line is cut where **any tile on its line belongs to another civilization** (a border crossed, an occupation or a siege front) and carries nothing until the tile is the civilization's own again. |
| People and armies x5 | A running line shrinks the Cohesion walk to a fifth (rounded up, at least one), beating the road's two thirds and the turnpike's four ninths. |
| Goods x20 | A running line hauls **everything its town's camps send home at x20**, replacing the cart's x5 and the canal's x10 (the largest applies, nothing stacks). Sharing legs between two running lines shrink to a fifth. |
| State | None new: the line is a structure count, its coal is the Discovery coal stock, and whether it runs is read from them. Hashing and snapshots are unchanged beyond the structure kind. |
| Text | Three new build reasons (`NeedsRails`, `NeedsBridge`, `RailNotNeeded`) with their sentences. |

## Tests (`IndustryRailTests`, 5)

A running line: walk 20 becomes 4, hauls at x20 and replaces the canal's x10, beats a road. No coal, no TRN-12 or a Discovery match: nothing. A standing line burns exactly 0.1 L a tile each season. In a real AI-played Industry match a town and its capital: the gate says "needs rails" with none in store, opens with them, completion spends one rail a tile and the town then holds one line; no TRN-12 no line. A foreign-owned tile on the line cuts it and clearing the tile restores it.

## Not yet in WP-E7-6

1. **Telegraph and cable** (COM-12, COM-19): poles between linked towns, Overreach -40% under one cap with GOV-12, the cable across the sea; uses the generator's electricity.
2. **Sea:** steamships, coaling stations and range, trawlers on the offshore banks with a depleting stock, colonial administration and independence rolls.
3. **Survey and cadastre** (WAY-11, TER-12).
4. **A line to a coal camp** as the doc words it: here the line to the capital also speeds the town's camps, which is the same effect without a second line kind; a separate camp spur is open if the live runs want it.
5. The hauling x20 applies to coal camps' haul only; the trade and sharing of finished goods use the leg rule above. A fuller "all goods on a linked pair" haul belongs with the trade routes.
