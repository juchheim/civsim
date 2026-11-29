# M14 WP-E7-7 slice 4: gasworks and coal-tar dyes (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Last slice of system C ([41 §5.3](../41-industry-age.md)); WP-E7-7 is built with it, apart from the live trace listed below.

## What was built

| Piece | Detail |
|---|---|
| Gasworks (FIR-13) | `IronStructure.Gasworks` (appended): one to a town, needs coal to burn, labor 35, 16 block and 2 timber (block stands in for the registry's fired brick). Wanted in a City, or a town that already runs a factory or mill (`BuildWhy.GasNotNeeded` otherwise). |
| `distil_coal` | The registry recipe runs only where a gasworks stands: 3 coal give 0.4 coal tar **and 2 coke**. A recipe makes one slot, so the coke is a second output added in `RunRecipe` (Industry only), exactly 2 a batch; the 5% artisan loss is on the coal as for every recipe. |
| Goods | `IndustryGood.CoalTar` (`G-COALTAR`) and `SynDye` (`G-SYNDYE`) appended; the planner wants 6 dye and 6 dyed cloth where a gasworks stands and CHM-10 is learned, which back-chains tar, acid and alkali. |
| Dyes (CHM-10) | `make_syndye` (1 tar, 0.5 acid, 0.5 alkali make 2 dye) and a **new registry recipe `dye_cloth_syn`** (1 cloth and 0.5 synthetic dye make 1 dyed cloth). Dyed cloth is already a luxury for Cohesion; the typed `cloth_trade_value x1.2` is read there, so a dyed cloth counts a fifth more. Cloth is not a tradable good in this sim, so luxury weight is where "sells for more" lands. |
| Lit city (FIR-13) | A **City** with a gasworks and coal in store works craft recipes **10% better in winter** (typed `city_night_output`; the sim has no day, so night is the long winter nights). Exactly 1 elsewhere. |
| Smoke | A gasworks beside coal adds one works to the town's pollution. |

## Tests (`IndustryGasTests`, 4)

Gate (FIR-13, town, coal, one a town, wanted in a City, none in Discovery); exact per-batch conservation of `distil_coal` (coal, tar, coke), `make_syndye` and `dye_cloth_syn`; the lit-city factor is 1.1 in exactly one season of four, and 1 in a Town, without a gasworks, and in Discovery; dyed cloth weighs a fifth more as a luxury; a gasworks smokes.

## Findings and omissions

- **City Insight +10% at night is not modeled:** research Insight is not drawn per city in this sim; the typed effect is read for craft only.
- **Research, politics and pack goldens refreshed** (a registry recipe was added; checksums only, toy golden unchanged, `validate --strict` clean).
- **Not yet planned for:** the planner's real appetite for dyed cloth and coal tar in natural play (the want is small and fixed); gas as a stored good is deliberately absent.

## WP-E7-7 still to do: the live trace

N-T5 (pollution deaths under about 10% of deaths, FIR-16 moves and does not erase) and N-T6 (strikes, busts and secessions fire only by their seeded rules, no runaway secession chain in natural play) need a natural-start trace with works in a town, which the harness's `industry` mode can only give once WP-E7-11 (AI and forecast) lets a bot play the age. They move to WP-E7-14 with a death-attribution readout; the constants are provisional until then.
