# 44: Town layout pass (roads and people movement)

**Status:** tickets only, written 2026-12-01 after the first Industry playtest. **Decision (owner, 2026-12-01):** wait until the last era is built, then do both as one pass, because roads, railways, gates and walking paths are one network and the buildings keep changing until the last era. Nothing here is started.

## T1. Roads run capital to town, not town to town, and end in the city center

**What the owner sees:** roads on the map are hectic and suboptimal. They only go from the capital outward, never from an ordinary town to an ordinary town, and they run into the middle of a town instead of stopping where its central area starts.

**What the code does today (read 2026-12-01, not yet changed):**
- A paved road (Iron, TRN-07) is a **simulation rule**, not just a drawing: `LivingEconomyModel.RoadTilesForView` and `RoadClaimTiles` (`Economy/LivingEconomyModel.Iron.cs`) take the straight hex line from the capital to the town. The same line decides which towns need a bridge (`RiversOnLink`), whether a town is "road-linked" (`RoadLinked`), the Cohesion strain's walking distance (`RoadAdjustedWalk`: x1.5 faster, TRN-10 a further x1.5, a running railway x5) and the road's claim bonus in Politics. So "capital outward" is how the rules are written.
- The worn trails drawn between villages (`View/FrameBuilder.Trails.cs`) are separate: view-only shortest walking paths, town to town within 16 tiles. They are not the paved roads.
- Ending at the center is a drawing matter: the line is taken tile to tile, including the settlement's own tile.

**Why it matters for the decision:** drawing roads town to town and ending them at the central area is cheap if it stays view-only. Making the **rules** follow a real network (a town reaches the capital through its neighbours, Cohesion and claims follow the network, rail follows the same network) is a sim change: it moves Cohesion, claims, bridge needs and the goldens, and needs re-tuning. Rail (`RealmRails`, `RailTilesNeeded`) should be decided together with it.

**Options to choose between at the time:**
1. View only: keep the capital-link rule for the numbers; draw the road along a town-to-town network and stop at the central area's edge (the Settlement Core, docs/MVP/31 and 31a, already defines the central area). No sim change. Risk: the picture and the rule disagree.
2. Network rule: build roads (and rails) as a graph over towns; the rules read the graph. Correct, but a balance and golden change for every era from Iron on.

**Done when:** a player sees roads join neighbouring towns, none cross a town's central area, bridges where the line crosses a river, and (if option 2) Cohesion, claims and rail agree with what is drawn.

## T2. People walk through buildings and walls

**What the owner sees:** figures cross buildings and walls. Fine in the early game; not now.

**Notes:** figure positions are a view concern (`FrameBuilder` positions with jitter around a home and a task; they do not touch simulation state or goldens). A proper fix needs a walkable map of each town: building footprints, wall lines with gate gaps, the roads from T1 as the cheap lanes. Paths must cost little per figure (hundreds of figures per frame at city size), so expect a shared per-town navigation grid rebuilt when buildings change, not a search per figure.

**Done when:** no figure's path crosses a building footprint or a wall except through a gate; figures prefer roads where one runs their way; frame time at a late-game city does not rise by more than the owner's budget (to set then).

## Sequence

Do T1 first (it decides the network), then T2 on top of it, after the last era's buildings exist, so footprints and gates are final. Measure the cost on the biggest late-game city.
