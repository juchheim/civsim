# M14 WP-E7-8 slice 2: food (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Second and last slice of systems D and F ([41 §5.6](../41-industry-age.md)); WP-E7-8 is built with it.

## What was built

| Piece | Detail |
|---|---|
| Yield (AGR-13, FOR-11) | `Economy/LivingEconomyModel.Farm.cs`. `IndustryFieldYield` is folded into `FiefFieldYield` (so the harvest and the food-cap estimate agree): AGR-13 x**1.354** (the doc 09 §5 target 1.4^0.9, a constant) and FOR-11 the typed `crop_yield` x1.3 (target 1.4^0.8 = 1.309). Both together are 1.76. |
| Farm labor (AGR-13) | `FieldLaborNeed` is multiplied by the typed `farm_labor` 0.6: the fields need 40% fewer hands, and the adults it frees go to other work (they are not erased). |
| Fertilizer (AGR-18) | `IndustryGood.Fert`. Where a town holds one superphosphate for each two fields, its fields yield x1.2 that year and the stock is spent at the harvest; but the three yield steps share **one budget of 1.8** ("the gain is part of the cap, not added to it"), so with AGR-13 and FOR-11 learned fertilizer adds about 0.04, and alone it adds the full 0.2. `make_fertilizer` (2 bone, 1 acid, 3 superphosphate) is a registry recipe that now has a slot; the planner wants a year's worth for the fields. |
| Canning (FOD-11) | `IndustryGood.Canned`. Canned food counts as food (a ration a unit, in `MetalFoodStores` and `ConsumeMetalFood`, eaten after the milk, salted and cheese). A town holding a tenth of a ration a head halves its **starvation and winter-shortfall deaths** (typed `famine_loss` 0.5). `can_food` (4 food, 0.05 steel, 0.2 coal, 4 cans) is the registry recipe; the planner wants a tenth of a ration a head (8 at least) in a Town or City. |
| Statistics (NUM-12) | The planner doubles its canned reserve (`FarmWants`): the census-driven stockpile against a famine, as a planner rule. |

## Tests (`IndustryFarmTests`, 4)

Yield: 1, 1.354, 1.3, 1.76; fertilized x1.2 alone and the budget holds with all three; Discovery 1. The reaper takes the labor need to 0.6; spreading spends superphosphate. Canned food counts as food and halves famine only with FOD-11 and a reserve (40 cans for 160 people yes, 5 no). Per-batch conservation of `make_fertilizer` and `can_food` (with the 5% artisan loss); NUM-12 doubles the want.

## Findings and omissions

- **Army supply x2 (FOD-11) is not modeled:** no army-supply range exists in the sim; it moves to WP-E7-10 (war), where rifles and supply are fitted.
- **TRN-12 x1.5 and BLD-14 x1.2^0.6 food and housing caps** are met by the rail haul and concrete labor already built; they are not added again as caps (their typed `cap` effects stay documentation, like V15 for E0 to E2).
- **Famine in numbers:** the `famine_loss` halving covers starvation deaths only, not the Cohesion famine term, which already falls when canned food raises the winter food share.
- **Not yet measured:** the food cap against the 09 §5 E7 targets (needs the large sample); the planner's natural appetite for canned food and superphosphate (WP-E7-14).
