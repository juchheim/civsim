# M14 WP-E7-9 slice 1: staffed schooling, polytechnics and museums (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). First slice of system E ([41 §5.5](../41-industry-age.md)). The gate of the package is "staffed-only benefits": every benefit here exists only while its people are in post.

## What was built

| Piece | Detail |
|---|---|
| Teacher role | `Role.Teacher` (byte 16, Industry only), staffed from the town's adults like every role (keeps four other working adults at home). A town asks for **one teacher a school** once LRN-10 is learned and **two a polytechnic** once LRN-15 is. |
| Public schooling (LRN-10) | The typed civ-wide `commons_insight x1.5` was a leak (an empty school paid it); the row now carries `school_commons_insight x1.5`, which the research side applies as `commons x (1 + 0.5 x taught share)`. The **taught share** is the share of a civilization's people who live in a town that has a school and a teacher for each school (`TaughtShare`, new `InsightInputs` field). With no teacher in post the bonus is exactly nothing. |
| Teacher Insight | Each teacher at work is a head of the `teacher` role (Insight 1, as the registry lists), through the same role-heads path as monks and scholars. |
| Polytechnic (LRN-15) | `IronStructure.Polytechnic` (appended), one to a Town, wanted where an engine or a factory runs. **Staffed** (both teachers): factory coverage x1.1 (typed `engine_factory_coverage`); empty: x1. |
| Museum (ART-11) | `IronStructure.Museum` (appended), one to a **City**, wanted at 200 people. It adds one **scholar seat**; it is staffed when every scholar seat of the town is filled. A staffed museum gives its City **+2 Cohesion** (the typed `local_city` scope, which until now meant "has a theatre", reads the museum for ART-11). Tourism trade income is not modelled (no tourist trade). |
| Gates | The project, a Town (a museum a City), one to a town; `BuildWhy.InstituteNotNeeded` otherwise (the polytechnic wants engines or a factory). |

## Tests (`IndustrySchoolTests`, 5)

A school asks for a teacher and the town staffs one (200 people); with LRN-10 unlearned or in Discovery nothing is wanted and the taught share is 0; five schools with fewer teachers are not taught; a polytechnic wants two, trains by x1.1 only when both are in post; gates; a museum needs ART-11 and is staffed only when its scholar is in post.

## Findings and omissions

- **Not run end to end:** the research-side formula (`commons x (1 + 0.5 x TaughtShare)`) is straightforward but the match-level Insight difference is not asserted (a draft row cannot be granted through the research command); WP-E7-13 promotes the rows and the pacing sweep will show it.
- **The AI forecast** no longer counts LRN-10's x1.5 as a plain Commons multiplier (the stat was renamed); WP-E7-11 refits the forecast.
- **Pack and goldens:** the content-pack, research and politics goldens were refreshed again (a stat renamed; checksum only; toy unchanged).
- **Still to do in WP-E7-9:** slice 2 (Great Exhibition Hall, microscope CER-12, INQ-10 research cost, INQ-13 reveal) and slice 3 (DIP-10 balance of power, DIP-11 international law, GOV-13 and BEL-13 Cohesion and faith).
