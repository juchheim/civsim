# M14 WP-E7-1: the E7 oracles (2026-11-28)

**Status:** python oracles and one harness extension, on branch `codex/e7-industry` (worktree `civsim-e7`). No simulation change. Exit gate of [41 §10](../41-industry-age.md): every `--check` passes, and the draft base and breadth are printed for 30, 32 and 35 minutes. Outputs: [research](m14-wp1-research-oracle-output.txt), [power](m14-wp1-power-oracle-output.txt), [health](m14-wp1-health-oracle-output.txt), [combat](m14-wp1-combat-oracle-output.txt), and the [live anchor run](m14-wp1-live-anchor-output.txt) (8 worlds, 32 seats, 140 minutes).

```bash
python3 docs/MVP/balance/tools/e7_research_oracle.py [--check]
python3 docs/MVP/balance/tools/e7_power_oracle.py    [--check]
python3 docs/MVP/balance/tools/e7_health_oracle.py   [--check]
python3 docs/MVP/balance/tools/e7_combat_oracle.py   [--check]
```

`e7_anchors.py` holds the live inputs in one place, each naming its source run. `e7-probe` now records the Insight a seat earns in the season each keystone completes.

## The headline: the anchor under doc 41's sizing has moved

Doc 41 §7 sized E7 from the **E6 fit of 2026-11-25** (base 18,000 gave 24.9 minutes from KEY-6 to KEY-7, 12 of 12 seats, measured with E5 granted). The **current build, natural play, no grants**, in 8 worlds and 32 seats:

| Interval | Mean | Median | Range |
|---|---|---|---|
| KEY-4 to KEY-5 | 19.7 min | 19.0 | 17.3 to 25.0 |
| KEY-5 to KEY-6 | 20.3 | 20.5 | 16.3 to 24.4 |
| **KEY-6 to KEY-7** | **14.5** | **15.0** | **9.4 to 18.3** (Builder 11.8, Warlord 13.8, Grower 16.0, Sage 16.2; 31 of 32 seats finished by minute 140) |

The same seed in plain Discovery mode gives identical key seasons (checked on seed 1), so this is the build, not the new mode. **E6 now runs about ten minutes shorter than its 25-minute target** (E4 and E5 about five shorter than theirs). That is outside this work package, but it moves every E7 number and it is the first thing to tell you: **an E6 refit is probably due**, and E7 must be re-anchored after any change below it.

Measured per seat (31 seats): Insight a minute at KEY-6 **28,981** (median), at KEY-7 **45,036** (p25 37,672, p75 54,602); growth between them **r = 0.036 a minute**, down from **0.072** between KEY-5 and KEY-6. The older anchor had r = 0.0585 and 35,000 at KEY-7.

## E7 sizing (research oracle)

- **Inventory (checked):** 55 regular projects plus KEY-8 (Craft 19, Kin 17, Reach 19; 29 M, 10 S, 10 I, 5 D, 1 W); KEY-8 closure is the **10 projects** NRG-07, MET-14, TRN-12, INQ-10, INQ-11, NRG-08, COM-12, CER-12, MED-10, MED-11 (4 Craft, 2 Kin, 4 Reach); breadth 20 leaves **10 free picks**; **22 late rows** double, three of them on the critical path; every typed cost equals 2 x base x multiplier, and `eras.yaml` and KEY-8 carry the typed base and breadth.
- **Backfill debt** (KEY-8 beyond KEY-7's closure, at EraLag 0.7^n and the live E5 and E6 bases): 35 projects, **275,000 Insight** (doc 41 estimated 267,000 on older bases).
- **Candidate sets (20 regular + KEY-8):** cheapest picks 25.9 base units (AGR-18, CHM-09, CHM-10, CHM-11, INQ-12, INQ-13, MIN-11, NUM-12, SEA-14, WAY-11); the age's **answers first** (BLD-18, CHM-09, FIB-13, FIR-13, FIR-16, GOV-13, INQ-12, MED-16, MIN-11, NUM-12) 28.2 units; Craft-only 27.7 units. At base 110,000 the cheapest set lists at 2.85 million.
- **Era base for the target, cheapest set** (base such that bill = Insight from KEY-7 over T minutes, minus backfill):

| Anchor | r | 30 min | **32 min** | 35 min | Minutes at the typed 110,000 |
|---|---|---|---|---|---|
| Older (24.9 min, r 0.0585, 35,000 at KEY-7) | 0.0585 | 99,535 | **116,065** | 144,786 | 31.3 |
| **Live (45,036 at KEY-7)** | 0.0200 | 60,859 | 67,325 | 77,520 | 43.5 |
| | 0.0300 | 73,983 | 82,799 | 97,055 | 37.5 |
| | **0.0359 (measured)** | 83,147 | **93,733** | 111,107 | **34.8** |
| | 0.0450 | 99,796 | 113,833 | 137,406 | 31.5 |
| | 0.0585 | 131,565 | 152,902 | 189,974 | 27.7 |

- The typed base **110,000 lands E7 at 32 minutes at r = 0.043 to 0.047** (the sets that price the answers cost more and need r slightly higher). At the measured r of 0.036 it runs about 35; at 0.0585 about 28; at 0.02 about 44. **It sits inside the owner's 30 to 35 for r from about 0.036 to 0.05. Recommendation: keep 110,000 as the draft input** (D13 stands), and fit it on live E7 runs; the number to watch is the E7 growth rate, which the audit says is falling as the map fills (full by minute 120). Each 10,000 of base is about 1.1 minutes near the typed base.
- The model's **lower-bound reading** of what an E6 seat spends (cheapest 14 plus KEY-7 plus backfill, 457,000) reproduces the measured Insight (41,600 to 46,800 a minute against 45,000), while the every-project upper bound (103,000 and up) does not: **seats pay roughly the cheapest path**, as the sizing assumed.

## Power oracle (N-T2, N-T3)

- **Watt engine reading decided and recorded:** 30 power units on the **10 L a season** an atmospheric engine burns, so **one third of a litre a unit** (0.238 with INQ-12). The WP-E7-2 rows had worded it as "1 L a unit", which would have made the engine only a larger atmospheric one; the typed NRG-07 note and the `watt_engine` structure text are corrected, and the pack golden refreshed.
- **Labor:** at 300 adults a Watt engine frees **+15 adults net** (atmospheric +2.1), +22.5 with MEC-11's x3, +23.5 with INQ-12; at 900 adults +47, +70 and +73; at 2,400 adults +128 to +196. Positive at every size. The cap of two engines a town (60 units) is what limits a big town, not the coal.
- **Coal budget** (a civilization, litres a season; reserve for a median start 281 a season over 128 seasons, p10 start 188, the whole world 1,125; live E6 burn 65): light 88 (0.3 of the median reserve), **typical 247 (0.88)**, heavy 526 (1.9). Engines and puddling dominate. So **a typical industrial civilization burns about as much as the median start can reach, a heavy one twice**: the age is coal-bound at the heavy end and the median start is the design point. A p10 start runs short at "typical". The levers in weight order: engines a town, INQ-12, puddling coal a litre, a seam's yield (MIN-11).
- **Rail:** a median railway (8 tiles to coal) costs **11.5 L of iron and 7.7 L of coal**; the capital line (23 tiles) 33 L and 22 L; iron is at most 0.2% of one tile. Rail is not limited by geography or iron; its limit is labor and puddling capacity.
- **Ships:** a steamship leg costs 2 L; 30 legs a season is 21% of the median reserve a season. The coaling station matters for range, not for the budget.

## Health oracle (N-T5, N-T7)

- **Epidemics** (doc 09 §10.6: 17% of deaths in E6, 3% in E7): under the stated hypotheses (epidemic loss 40% pox-class, 25% waterborne, 35% crowding) **MED-10 plus MED-11, the KEY-8 path, give x0.48 and an 8.9% share**; adding **MED-12 sewers and MED-16 waterworks** gives **x0.19 and 3.7%**. So doc 09's 3% holds for a civilization that also builds sanitation, not for one that only follows the KEY-8 path, which is the price-and-answer shape 41 §2 wants. If the target should hold for every civilization, vaccination and germ theory need to cut more. No town reaches zero: the combined multiplier is floored at 0.12.
- **Pollution:** emission fades a tenth a season, so a tile steadies at ten seasons of emission: one factory 20 (hazard x1.06), factory plus Watt engine 35, puddling mill plus engine 45, converter plus puddling mill 70, a whole mill quarter reaches the cap of 100 (x1.30). **FIR-16** (x0.6) puts the quarter at 63. A civilization with a quarter of its deaths in mill quarters at 60 adds **3.0%** to its deaths; one whole civilization at the cap adds **18%**. **The 10% ceiling of doc 09 §10.5 holds** unless most of a civilization lives in mill quarters at the cap, which the tile-and-neighbours rule makes impossible beyond a few towns.

## Combat oracle (N-T9)

- **Rifles:** against 20 shielded steel professionals a drilled musket host needs 24 figures; a rifle levy at strength 3.5, 4.2 and 5.6 (each x1.5 drill) needs **21, 18 and 16**, and against a 30-figure drilled musket line 28, 24 and 19. Recommend fitting WAR-14 near 4.2 (a levy matches professionals about one for one and clearly beats the E6 musket line without letting a small band beat a garrison).
- **Coastal battery:** with a draft gun strength of 3.0, four guns fall to **7 galleons**, a fleet a large realm can field, so the battery is a speed bump and **DEF-11's "immune to unarmored fleets" is not true at the draft**. At gun strength **7** four guns need **14 galleons** (more than a realm builds) while **4 to 6 ironclads** still win. Recommendation: type the battery gun at about 7 and the armor discount at 0.3 to 0.5, keeping the shore multiplier at or under 1.5 (below the 1.9 storm crossover).
- **Cohesion price:** WAR-14 raises the war cost by half; DIP-11's halving more than pays it back (10 to 15 to 7.5 on the P figures).

## Not done

- No oracle is a fit; every P input is a hypothesis for WP-E7-5 onward and the live sweep.
- E6 pacing (a refit may be due) is not touched.
- The combat oracle's ship rows use the fight engine as a stand-in for naval resolution; the live naval rows decide.
