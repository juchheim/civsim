# M14 WP-E7-6 slice 2: the telegraph and the cable (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Second slice of system B ([41 §5.2](../41-industry-age.md)); continues [slice 1](m14-wp6-rail-slice1.md). Inert unless the match plays the Industry chapter; every E7 row is still `draft`.

## What was built

| Piece | Detail |
|---|---|
| Telegraph line (COM-12) | `IronStructure.TelegraphLine`: poles from a town to its capital over land, one to a town, wanted where the walk beats the free Overreach distance. It needs **one engineer** (the engineer role again, after the engines and the running mills, converters and generators have their crews) and is **cut** by a foreign-owned tile on its line, the same rule as a railway. |
| Overreach relief | A town a crewed, uncut line **or cable** serves has its Overreach cut by **40%**. The relief is now **scoped to the town** (COM-12 and COM-19 join GOV-07, TER-08 and COM-08 as scoped relief; the civilization-wide `admin` effects of their typed rows no longer apply to every town). |
| One cap with GOV-12 | GOV-12 already leaves 0.6 of the strain; with it, the telegraph leaves **2/3**, so the pair leaves **0.4: -60%, not -64%**, exactly the doc's cap. |
| Cable station (COM-19) | `IronStructure.CableStation`: at the **harbor of an overseas colony**, paid **4 lengths of cable** at completion, one to a town, one engineer. Cable is a new Industry good (`G-CABLE`, the recipe now uses birch tar, since coal tar waits for the gasworks) and the planner wants 4 at a colony harbor once COM-19 is learned. |
| Cabled colony | A cabled colony gets the same 40% Overreach relief **and carries half the sea share of its strain** (the colony rule's 50% becomes 25%); a **blockade of its harbor cuts the cable**, and both effects go with it. |
| State | None new: structure counts, the engineer crews, the existing blockade hook. Build text: `NeedsCable`, `WireNotNeeded`. Test hook: `FixtureTreatTownsAsColonies`. |

## Tests (`IndustryWireTests`, 3)

Relief 0.40 alone and `(1 - relief) x 0.6 = 0.4` with GOV-12; no line, no crew (before the first season), no COM-12, or a Discovery match: no relief and no gate. A cable station: its gate (harbor, colony, cable in store, one to a town, only an overseas colony), 4 lengths paid, a crew, the relief, a blockade cutting it, nothing without COM-19.

## Findings and omissions

- **"Orders take effect the same season"** is not modelled: commands in the simulation already apply in the tick they are issued, so there is no delay for the telegraph to shorten; the row keeps it as prose.
- **The generator's electricity is not a precondition.** COM-12 does not require NRG-08 in the catalog and a battery telegraph needs no generator; electricity is for the night lights (WP-E7-12).
- **The capital's end** of a line is not crewed separately: one engineer a line, at the town.
- The scoping of COM-12 and COM-19 closes a leak I introduced when typing the rows (WP-E7-2): left unscoped, completing either would have cut every town's Overreach by 40% at once. Doc 41 is unchanged by this; the relief now behaves as its text says.
- Hand-off to **TER-16** (colonial administration): its independence-roll reduction for a cabled colony reads `CableRunning`, the hook this slice adds.
