# M14 WP-E7-6 slice 4: survey, cadastre and colonial administration (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Fourth and last slice of system B ([41 §5.2](../41-industry-age.md)); WP-E7-6 is complete with it.

## What was built

| Piece | Detail |
|---|---|
| Survey (WAY-11) | A typed data effect: `infrastructure_efficiency x1.15`, the same stat NUM-07 uses, so roads, canals, aqueducts, terraces, railways and telegraph lines cost labor /1.15 more (together with NUM-07: /1.3225). Nothing in code. The "reveal terrain" line stays prose: the map already shows a civilization its own ground. |
| Cadastre (TER-12) | `PoliticsSystem.CadastreFactor`: a civilization with TER-12 claims **a fifth more** (x1.2) from every settlement's emission, and the fission projection (parent after the split, new daughter) uses the same factor so a founding is judged on the claim it will really have. Read from the economy's project list (`CivHasProject`), because Politics' own "done" is false for a draft row. Industry only. |
| Colonial administration (TER-16) | Three parts, all for an overseas colony of a civilization with TER-16 in Industry: (1) the typed `colony_sea_strain x0.5` halves the sea share of the strain (a cabled colony halves it again: x0.25 of the E6 value); (2) a fed colony (food in store for at least 4 seasons of its own need, not blockaded) **sends a tenth of its grain to the capital each season**, the same units leaving one store and entering the other; (3) the yearly independence roll is **by size**: `min(140, 20 + people/5)` permille, a third of that when cabled, the blockade's extra on top. Without TER-16 the E6 rule stands (60, plus 60 cut off). Same seeded stream `economy.colony`. |
| Helpers | `CivHasProject`, and test hooks `FixtureEmissionOf`, `FixtureColonyStrain`, `FixtureGovernedOdds`, `FixtureSendColonyStaple`, `FixtureGrain`/`FixtureSetGrain`. |

## Tests (`IndustryColonyTests`, 5)

Cadastre: emission ratio 1.2 in Industry and exactly 1 in Discovery. Survey: road, railway and canal labor falls by 1/1.15, a non-infrastructure works is untouched. Strain: 20 becomes 10 without TER-16 and 5 with it. Odds: equal to the formula for the town's size, a third when a station is running. Grain: nothing moves before TER-16, a tenth moves after, the two stores sum to what they did, and a colony with little in store keeps it.

## Decisions and findings

- **Grain, not sugar.** The row says "a staple or cane". Cane and sugar exist in the registry but have no stock slot (no recipe produces them yet), so the tribute is grain, the one staple every colony has. The row text now says so. A sugar tribute can be added when cane gets a chain.
- **Size is the price of governing.** The ungoverned odds are flat (60). The governed odds are lower for a small colony (44 at 120 people) and pass the old value near 200 people, reaching the 140 cap at 600. This is the row's "a colony is governed, and the price is that it can leave". A cable cuts it to a third, which is the reason to lay one at a big colony.
- **Border disputes -50% is not modeled.** There is no border-dispute system in the sim; the row's "(P)" line stays prose.
- **Content pack changed** (WAY-11 gained a data effect, TER-16 text): `content-pack.txt` and the research and politics goldens refreshed (checksum only, as with every typed row); toy golden unchanged, `validate --strict` clean.

## WP-E7-6 as a whole

Rail (slice 1), telegraph and cable (2), steam, coaling and trawlers (3), survey, cadastre and colonial administration (4). Open items carried to later packages: the steam time halving in `Travel` is untested (needs a real sea route), steam burns per base per season, the telegraph's "same-season orders" are unmodeled.
