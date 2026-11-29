# M14 WP-E7-9 slice 3: balance of power, international law, GOV-13 and BEL-13 (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Last slice of system E ([41 §5.5](../41-industry-age.md)); WP-E7-9 is built with it.

## What was built

| Piece | Detail |
|---|---|
| Balance of power (DIP-10) | `Politics/PoliticsSystem.Law.cs`. Once a year (with the existing Relations drift), every civilization that has learned DIP-10 sees its Relations with the **sole Legacy leader** slip by **3**, whichever seat the leader is: the human is leaned against exactly as an AI is (decision D9, one symmetric rule). Two DIP-10 civilizations that are not the leader draw **1** closer (a coalition against the leader, never "against the human"). No sole leader (a tie at the top, or nobody above zero), no contact, an alliance, or Discovery: no drift. |
| International law (DIP-11) | Two parts, Industry only. (1) A civilization that has it pays **half** of every war Cohesion loss in its own towns (raid target -10 and -5 with BEL-01, a failed raid's -10, a siege's -5 and -2; gains are untouched). (2) Of its **civilians** (figures who are not soldiers) who would have died in a battle, a seeded coin per figure and season (`politics.law`) leaves **half wounded instead**; soldiers fall as before. The typed civ-wide `cohesion +2` was a static gift and is replaced by this rule text. |
| GOV-13 | Its typed Cohesion +4 (`scope all`) now reaches the towns: **the cohesion-term reader ignored every Era-7 row** (it read E3 to E6 only), so GOV-13's +4 and ART-11's museum +2 (slice 1, which I had asserted only on staffing) were inert. The reader now takes E7 terms in an Industry match (new `Industry` flag, off elsewhere). SOC-13's typed `here` term still has no structure to count and stays inert; its halving of the factory drain is in code (WP-E7-7). |
| Secular humanism (BEL-13) | A BEL row's positive Cohesion term is three quarters of itself while BEL-13 is learned (faith "gives less"; BEL-07's +4 becomes +3). Insight +10% is the existing `insight_total` read. The "costs less" half has no faith cost in the sim to cut, and stays prose. |

## Tests (`IndustryLawTests`, 4; `IndustrySchoolTests` gains the museum +2)

DIP-10 leaders: the human leader is leaned against by the AIs (-3 each, +1 between them), an AI leader by the human and the other AI; no leader, no DIP-10, no contact, Discovery: nothing. DIP-11: a loss halves, a gain and a civilization without the law do not; about half of 8+ civilians are wounded, none of another civilization's. GOV-13: target +4; BEL-13: BEL-07's gift falls to three quarters. Museum: a staffed one lifts its City by 2 and an unstaffed or unlearned one does not.

## Findings and omissions

- **A real find:** the Era-7 cohesion terms had been dead since WP-E7-2; GOV-13 and the museum now work. Any later E7 cohesion row typed with a scope must be checked the same way.
- **Civilians are "figures who are not soldiers":** the sim draws defenders from a town's adults, so this is the closest honest reading of "civilian war deaths"; a town with a standing garrison loses its soldiers first by the existing party rules.
- **Pack and goldens refreshed** (the DIP-11 row text; checksum only; toy unchanged).
- **WP-E7-9 left:** nothing in the sim; the DIP-10 "AI relations" is read by the existing Civ Mind through `Relations`, no new AI code. Visible text and alerts (the leader named, a coalition forming) belong to WP-E7-12.
