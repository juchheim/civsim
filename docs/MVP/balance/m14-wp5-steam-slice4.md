# M14 WP-E7-5 slice 4: concrete, the steam sawmill, machine tools and the generator; WP-E7-5 closed (2026-11-28)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Last slice of system A ([41 §5.1](../41-industry-age.md)); continues slices [1](m14-wp5-steam-slice1.md), [2](m14-wp5-steam-slice2.md) and [3](m14-wp5-steam-slice3.md). Inert unless the match plays the Industry chapter; every E7 row is still `draft`. Numbers are provisional.

## What was built

| Row | Rule |
|---|---|
| BLD-14 reinforced concrete | Large works, infrastructure works and the factory cost **30% less labor** while the town holds **4 cement** for them, and spend that cement when they are finished (all there is, if it ran short). No cement, no discount. It stacks with the crane's halving only through the same labor function, once each. The row's steel is not charged (no steel consumer yet): noted. |
| WOD-11 steam sawmill | Built in a Town of 80 or more with steam power, one to a town, wanted only where no water or wind sawmill stands. It counts as a powered sawmill wherever the town holds steam power (no river), adds the sawing share to the shared ledger, saws at **twice the water mill** (the sawing labor factor 1/4 becomes 1/8) and soots its tile like a running mill. |
| MEC-11 machine tools | The factory's labor factor is `1 / (1 + gain x coverage)` with the gain **1 (x2 ceiling) rising to 2 (x3 ceiling)**: the same coverage rule, never a free multiplier. Discovery is unchanged. |
| NRG-08 generator house | Built beside a fired engine (at least 10 units of steam held), one to a town, three to a civilization. A running generator takes **10 power units** and gives **8 units of local electricity** (`ElectricityUnits`), needs a crew of two (the engineer role), and is served after the puddling mills and converters. The electricity has no consumer yet (the telegraph is WP-E7-6, KEY-8's night lights WP-E7-12); there is no grid (E8). |
| Mill allocation | `MillsRunning` now serves puddling mills, converters and generators in that order from the crews left after the engines and the power left in the ledger; with no generators and no new rows it gives the same answers as slice 2. |

## Tests (`IndustryBuildingTests`, 4)

Concrete: the discount appears only with cement in store, is 0.7 to the thousandth on an aqueduct, never touches a gatehouse, applies to a factory, spends 4 cement on completion, vanishes when cement runs short and never applies in Discovery. MEC-11: the factory's labor factor equals `1/(1+c)` without it and `1/(1+2c)` with it, to 1e-5. Steam sawmill: the gate (WOD-11, Town, steam power, no river sawmill, one to a town, not in Discovery) and the sawing demand appearing in the ledger. Generator: gate beside a fired engine, 8 electricity from 10 units, none without an engine, without NRG-08 or in Discovery.

## Findings and deliberate omissions

- **"Repairs -50% time" (MEC-11) is not modelled:** the simulation has no repair mechanism to shorten (the same situation as HUS-12's livestock disease). The factory ceiling is the row's effect in the sim; the repair clause stays prose in the row until a repair system exists.
- **Cement is bought by the large works, not stockpiled for long:** the standing want is 12 cement a town with a kiln, so a town with CHM-09 keeps enough for about three large works.
- **No consumer yet for electricity or rails:** WP-E7-6 (railway, telegraph) and WP-E7-12 (night lights) read them.

## WP-E7-5 status

**Closed.** All 11 rows of system A act in the simulation as typed: NRG-07, INQ-12, MET-14, MET-15, MIN-11, MIN-12, MIN-17, CHM-11, WOD-11, MEC-11, NRG-08, with CHM-09 and BLD-14 through cement. The exit gate (ledger conserves; mills, converter and firedamp tests) is met by `IndustryMillsTests` (exact per-batch conservation), `IndustryMiningTests` and `IndustrySteamTests`. Open follow-ups that do not block WP-E7-6: a dedicated puddler role (the mills use the engineer role), a per-works throughput cap, a Chronicle line for a firedamp strike, MEC-11's repair clause.
