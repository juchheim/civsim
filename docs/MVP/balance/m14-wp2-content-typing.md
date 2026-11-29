# M14 WP-E7-2: typing the Industry rows (2026-11-28)

**Status:** content and tests only, on branch `codex/e7-industry` (worktree `civsim-e7`, from `main` at `e74f7b0`). All 43 planned E7 projects, KEY-8 and the **12 new projects** of [41 §3.3](../41-industry-age.md) now carry typed effects, practice, flavor and a Moment: **56 rows**. **Every row is still `status: draft`**, so no match mode can reach any of it. Numbers marked P in effect notes are provisional and come from [41](../41-industry-age.md) §5; none is fitted. The authoring was a one-shot script; the YAML is the source of truth.

## What changed

| Area | Change |
|---|---|
| Catalog | 33 files: 44 E7 rows go from one `prose` effect to 1 to 6 typed effects each, and 12 rows are added (MIN-17, COM-19, SEA-18, TER-16, GOV-16, BLD-18, FIR-16, MED-16, AGR-18, LRN-15, BLD-17, SEA-17). **521 projects + 10 keystones** (was 509). Ids, names, types and requirements of the existing rows are untouched; every new row's prerequisites exist, none points to a later era, each has a cross-theme prerequisite. Craft 19, Kin 17, Reach 19 (was 15, 13, 15). |
| Era base and breadth | `eras.yaml` E7: base **110,000** (was 280,000, the doc 41 D13 draft input) and breadth **20** (was 14); KEY-8 `breadth.min` 20 (D3). The sim never reads `cost_mod` (see 41 §1). |
| Late-project doubling (D9/D5) | **22 rows** (the doc's count) cost 2 x 110,000 x type multiplier, each with a `cost_reason`: AGR-13, BLD-14, BLD-17, COM-12, COM-19, DEF-11, FIR-16, FOD-11, FOR-11, HNT-13, HUS-12, MEC-11, MED-12, MET-15, MIN-12, MIN-17, NRG-08, SEA-17, SEA-18, TER-16, TRN-12, WAR-14. Three are on the KEY-8 critical path (COM-12, NRG-08, TRN-12). Computed from the same-era chain depth (three or more), keystone excluded. |
| Goods (10) | G-RAIL, G-DYNAMITE, G-CEMENT, G-COALTAR, G-SYNDYE, G-FERT, G-CANNED, G-CABLE, G-MICROSCOPE, G-RIFLE (all `introduced_era: 7`). Wrought iron and steel already exist (E4). |
| Structures (18) | watt_engine, generator_house, puddling_mill, bessemer_converter, steam_sawmill, railway, telegraph_line, cable_station, coaling_station, textile_mill, gasworks, terrace_block, sewer_system, waterworks, polytechnic, museum, coastal_battery, great_exhibition_hall (Wonder). **Ships are not structures** (as the E6 galleon is not): SEA-14 and SEA-17 carry rule and combat effects only. |
| Roles (4) | puddler, telegraphist, teacher, inspector. |
| Actions and practice (4) | roll_iron, run_telegraph, lay_track, inspect_works, each with a Know-how mapping summing to 100. |
| Recipes (12) | puddle_iron, roll_rails, bessemer_steel, make_cement, make_dynamite, distil_coal, make_syndye, make_fertilizer, can_food, make_cable, make_microscope, make_rifle. |
| Validator | New check **V24** (E7 integrity), the twin of V23: E7 rows are promoted together, typed only, with a computed cost, flavor and Moment. `validate --strict`: 521 projects + 10 keystones, 0 errors, 0 warnings. |
| Tests | Counts updated (projects 531 with keystones, recipes 81, structures 99 each with a core size class, theme counts, KEY-8 breadth 20); the late-project doubling test knows E7 (22 rows); new `E7GeographyAuditTests`. |
| Goldens | `content-pack.txt` refreshed (projects 531, bytes 467,881, hash `f397d3df...`). **`research-v1.txt` and `politics-v1.txt` refreshed, explained below.** `toy-v1.txt` unchanged. |

## Why two behavioural goldens moved (and why that is not a behaviour change)

Project indices in the pack are dense and follow the project **id order**. Twelve new ids (for example AGR-18 after AGR-17) shift the index of every project that sorts after them, and the research checksum hashes each completed project by its index. So the research (12 minutes, grower) and politics (24 minutes) `final` and `digest` values change although nothing the player or the AI does changes. Checked: both harness runs were repeated with the pack from `e74f7b0` and with the new pack, and **the entire printed report is identical line for line apart from the `final` and `digest` lines** (research: the six-line civilization table; politics: the twenty report lines). The toy golden does not use the pack and passes unchanged. Every older chapter's golden values must therefore be re-read as "same behaviour, new indices": any later row added to the catalog has the same effect and the same remedy.

| Golden | Before | After |
|---|---|---|
| research-v1 | final `8243a9f72aba5291`, digest `69da0f91a8b8eb66` | final `c64c6c6832a14dfa`, digest `9ec0f3a15de93d3f` |
| politics-v1 | final `8dff024561450efe`, digest `8002412cf628ef95` | final `64a91aed919fca81`, digest `62cff7f707b421fb` |

## Decisions baked into the rows (all P, all for the oracles to refit)

- **Watt engine:** 30 power units on the same litre of coal per unit-season as the atmospheric engine (three times the power per litre), two engineers, at most two a town, in the one shared ledger; INQ-12 lowers coal per unit by 1/1.4.
- **Wrought iron, rails and steel:** a powered puddling mill makes wrought iron and rolls rails; a converter makes steel at ten times the crucible throughput. Rails are a good, so a railway is paid for in goods, not conjured.
- **Railway and telegraph:** link structures; rail hauls all goods x20 and armies x5 along a built, uncut line and burns coal; telegraph Overreach -40% under one combined cap with GOV-12 (at most -60%).
- **Pollution and strikes:** FIR-16 emits 40% less and moves part to tiles two away (moved, not erased); SOC-13 halves strike odds; GOV-16 caps factory coverage at 0.85 and halves them again with a staffed inspector. TRD-12's boom and bust is one bust year in five.
- **Health:** vaccination -80% of pox-class epidemics; germ theory -30% of disease; sewers -60% of density disease and housing +50%; waterworks -40%; all under one stacking cap.
- **Food caps:** AGR-13, FOR-11, FOD-11, TRN-12 and MED-12 carry the doc 09 §5 E7 cap targets; AGR-18 and BLD-18 fit inside that budget (decision D14).
- **HUS-12:** a small herd-yield effect (the sim has no livestock disease), as E6 did for HUS-11 (D12).
- **DIP-10:** symmetric, relations drift against whoever leads, the human included (D9).
- **No electricity good, no money, no grid:** the generator is a local conversion in the power ledger.

## Not done

- No E7 row is numeric and nothing in the simulation reads E7 effects yet; the effects are the spec for WP-E7-5 onward. The `mod` stat names are labels for the systems to read.
- E7 rows are not promoted (WP-E7-13), and the oracles (WP-E7-1) have not yet fitted any number here.
