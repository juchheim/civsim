# M14 WP-E7-5 slice 3: firedamp, the safety lamp and dynamite (2026-11-28)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Third slice of system A ([41 §5.1](../41-industry-age.md)); continues [slice 1](m14-wp5-steam-slice1.md) and [slice 2](m14-wp5-steam-slice2.md). Inert unless the match plays the Industry chapter; every E7 row is still `draft`. Numbers are provisional.

## What was built

| Piece | Detail |
|---|---|
| Firedamp (MIN-11) | A **built coal camp on a deep seam** (depth tier 3) of a civilization that has MIN-11 rolls a seeded chance each season: **1%** (`Pcg32.ForStream(seed, "economy.firedamp", camp, season)`, so a replay and a restore give the same strikes). On a strike the camp is **idle that season** (no digging) and **a quarter of its crew, at least one, die of injury in that season's death pass**, with the same Cohesion cost as a natural death. Shallow seams, Discovery matches and civilizations without MIN-11 never roll. |
| Safety lamp (MIN-17) | The chance falls from 1% to **0.2%** (-80%). |
| Dynamite (MIN-12 with CHM-11) | A town with dynamite in store (at least 0.05) blasts with it instead of powder: output is the civilization's `mine_quarry_output` modifier, **x4** while MIN-10 and MIN-12 are both learned (each row is x2 and they multiply; see below), and it pays **0.01 dynamite a litre dug or quarried**, half the powder's 0.02. With no dynamite the town falls back to powder as before; Discovery matches never use dynamite. |
| State | None new: the strike is a function of (seed, camp, season), the struck crew live in a list that exists only within one season's step (cleared after the death pass), and a diagnostic counter `FiredampEvents` is neither hashed nor saved. Dynamite is stock in the Industry goods array of slice 2. |

## Tests (`IndustryMiningTests`, 4)

A deep camp strikes in **140 to 260 of 20,000 seasons** (1% is 200) and in exactly the same seasons when asked twice; with MIN-17 it strikes in **20 to 70** (0.2% is 40), under a third as often. No strikes without MIN-11, on a shallow seam, in Discovery, or in a camp that is not built. A strike marks `max(1, crew/4)` of the crew, and the next season's death pass kills exactly those figures and empties the list. Dynamite output is x4 with MIN-10 and MIN-12, costs 1.0 dynamite per 100 litres, powder is paid only when there is none, and Discovery with the same projects stays at x1.

## Findings

- **x4 is a lot.** The rows as typed in WP-E7-2 each carry `mine_quarry_output x2`, so a civilization with both MIN-10 and MIN-12 and dynamite in store mines and quarries four times as fast as one with neither. Doc 41 says only "dynamite doubles mine and quarry output". Recommendation: the live fit sets MIN-12's own modifier to about 1.5 (x3 in all) or keeps it at x2 and relies on dynamite's supply being scarce: **the chain asks for sulfuric acid, blubber oil and clay**, and blubber oil comes only from marine hunting, so a town without a sea may never make any. Until the fit, the x4 is pinned by a test so a change is deliberate.
- **Firedamp is rare at 1%:** a deep camp strikes about once in a hundred seasons (25 years); a civilization with two or three deep camps meets it once or twice in an age. That is the "price" doc 41 wants, small enough to be flavour and large enough to be a Chronicle line; MIN-17 makes it a once-an-age event.
- The death is attributed to **injury**, so the 10% pollution ceiling and the per-cause health audit see it.

## Still to do in WP-E7-5

1. **Building:** cement used (BLD-14: large works labor x0.7, spending cement), the steam sawmill, MEC-11 (factory ceiling x3, repairs half), the generator's 10-in 8-out conversion.
2. A role of its own for the puddler; a per-works throughput cap if the live runs need one; a Chronicle line for a firedamp strike (the view layer).
