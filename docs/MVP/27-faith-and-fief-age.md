# 27 — Faith & Fief (E5): Mills, Monasteries, Cannon and the Closing of the Old World

> **Final status — 2026-11-29.** Faith & Fief (E5) is complete and balanced by owner acceptance. All technical gates are closed, and the human comprehension study passed per the owner report under the locked ≥5/8 rule. All 50 E5 catalog rows are numeric. Release builds can start Fief with `--chapter=fief`; Discovery remains the default. The accepted E5 era base is 7,900: the 80-world holdout reached KEY-6 in 298/320 seats, with a completed-seat median KEY-5→KEY-6 time of 23.9 minutes (range 16.1–32.8), within the 22.5–27.5-minute band. B5-03 is an owner-approved partial-cohort pass: 180/1,000 Mac seeds and 310/1,000 Windows seeds completed; the full matrices were not run. See the [final E5 closeout](balance/m12-e5-nonhuman-closeout-status-2026-11-29.md) for evidence and exceptions.
>
> **Reading this document:** the design decisions and dated run-state notes below preserve the planning history. Earlier statements that acceptance is open, rows are draft, values are provisional, or Fief is unavailable are superseded by the final closeout above.
>
> **Historical audit baseline:** `main` at `6d6df44`; the implementation and default chapter have since advanced. Treat source observations and acceptance claims in the dated notes below as snapshots from their stated dates.

## 1. Which age is next, and why

The Iron chapter ends at the player's own **KEY-5 Feudal Order** ([25 §3](25-iron-age.md)). KEY-5 *enters* **E5 Faith & Fief** (the Medieval era, [01 §8](01-game-structure.md)), which is therefore the next age, and **KEY-6 Printing Revolution** is the keystone that leaves it.

| Check | Finding |
|---|---|
| Newest completed age | E4 Iron: all 57 nodes promoted to `numeric` ([m11-wp11](balance/m11-wp11-whole-match.md)); under whole-match balancing by another session. |
| Is any E5 content live? | Yes. `ChapterRules.Fief` runs E4 and E5 through KEY-6. Discovery is the standard chapter; `--chapter=fief` selects Faith & Fief, while `--chapter=iron` and `--chapter=bronze` select earlier chapters. |
| E5 catalog state | All 50 rows (49 regular projects plus KEY-6) are `status: numeric`. Their fitted values and systems have passed the recorded closeout; see the final status linked above. |
| Era row | `content/registries/eras.yaml` E5: base cost 7,900 *(accepted F-T1 fit)*, breadth 16, representation 1:5, claim radius 5, reach 25, child/adult/elder mortality 0.029 / 0.0105 / 0.051. |

The working name for the match rules is **FiefChapter** (E4 and E5 both play; KEY-6 ends the match). It is an explicitly selectable chapter inside the default Discovery game. Milestone name: **M12**.

## 2. What Faith & Fief should feel like

Iron spread tools and gave the state reach. Faith & Fief is where the countryside, the church and the town **start to pull against each other**, and where machines and gunpowder arrive. The player still sets three research slots and watches planners carry out the result.

| Tension | What pushes | What answers it |
|---|---|---|
| **Land against coin** | Manors, three-field farming, heavy cavalry and castles bind power to land. Guilds, banking, charters and parliaments bind it to towns and money. | Manorial estates cheapen rural claims; charters and banking grow cities and fund Wonders. Each has a real upkeep. |
| **Faith as an institution** | Monasteries preserve and farm, pilgrims move trade, a cathedral lifts the whole realm, hospitals and courts take over duties the state did alone. | Monks and scholars are real adults taken off other work. An empty monastery produces nothing (the lesson of E4's idle academies). |
| **Wheel, wind and furnace** | Mills turn rivers and wind into work; the blast furnace multiplies iron ×4. | Mills need a site and a gear train. The blast furnace is **a charcoal hog**: E5 is the second, harder fuel crunch (§5.2). |
| **Wall against powder** | Concentric castles double a castle's defense; gunpowder makes walls 70% less effective, but needs saltpeter and a cast-iron foundry. | Whoever has the powder chain breaks walls; whoever lacks it must keep investment, relief or peace as options. |

Also in this era: epidemics bite harder as towns grow (plague weight rises, [09 §10.2](09-population-and-health.md)), and open-sea ships appear (cogs, lateen sails, compass), but **the oceans open only at KEY-6** (catalog text), so E5 prepares sea power rather than playing it out.

## 3. Scope audit

### 3.1 Inventory *(verified from `content/catalog`)*

**49 regular projects (Craft 18, Kin 13, Reach 18) + KEY-6 = 50 nodes.** This matches [03 §4.1](03-research-catalog.md) exactly, so unlike E4 there is **no count discrepancy to resolve**. The 49 fall naturally into seven systems; each system becomes one work package (§9).

| System | Projects (id: intent in a few words) |
|---|---|
| **A. Power and machines** (7) | MEC-07 crank & camshaft (mill-driven crafts ×2) · NRG-04 horse collar (draft ×2) · NRG-05 windmill (milling without rivers, drainage) · WOD-09 water sawmill (saw mill ×4) · FIB-10 treadle loom (×2) · FIB-11 spinning wheel (×3) · MEC-08 mechanical clock (work +5%, clock tower) |
| **B. Iron, fire, powder, glass** (8) | MET-11 crucible steel (arms +20%, luxury blades) · MET-12 blast furnace & cast iron (iron ×4, cannon, parts) · FIR-10 chimneys (winter deaths −40%) · CHM-06 distillation · CHM-07 gunpowder (**needs Saltpeter**) · CER-09 porcelain (luxury export) · CER-10 lens grinding (spectacles, Elder Insight +25%) · MIN-08 mine surveying (reveal veins, yield +25%) |
| **C. Land and food** (5) | AGR-11 three-field rotation (land productivity +50%) · HUS-10 selective breeding · HNT-11 game reserves & falconry · TER-10 manorial estates (farm-tile claim upkeep −30%) · WOD-10 timber framing (building size +50%) |
| **D. Faith, learning, craft of the mind** (14) | BEL-10 monasticism · BEL-11 pilgrimage routes · ART-09 illuminated manuscripts · LRN-07 cathedral schools · LRN-08 universities · BLD-12 **Gothic Cathedral (Wonder)** · STN-13 master masons · COM-09 paper · COM-10 movable type · NUM-08 zero & positional numerals · NUM-09 algebra · INQ-06 optics & magnetism · MED-07 hospitals · MED-08 quarantine |
| **E. Law, money, guilds** (6) | GOV-10 canon & common law · GOV-11 charters & parliaments · SOC-11 guilds · TRD-08 banking · TRD-09 double-entry bookkeeping · DIP-08 dynastic marriages |
| **F. War** (5) | DEF-09 concentric castles · WAR-10 heavy cavalry · WAR-11 crossbows & longbows · WAR-12 gunpowder weapons · TRN-09 stirrup & horseshoe |
| **G. Sea and maps** (4) | SEA-10 keeled ships & cogs · SEA-11 lateen sail & sternpost rudder · WAY-08 magnetic compass · WAY-09 portolan charts & astrolabe |

### 3.2 KEY-6 closure *(verified by hand from `requires`)*

KEY-6 requires **COM-10, TRD-09, WAY-08, LRN-08** and **16 completed E5 projects**. The in-era critical path is exactly the 12 projects COM-09, COM-10, NUM-08, NUM-09, TRD-08, TRD-09, INQ-06, WAY-08, BEL-10, GOV-10, LRN-07, LRN-08, which matches [04 §2](04-research-paths.md) (12 critical, 4 free picks).

Two findings that shape the design:

1. **No Craft project is on the path.** All 12 are Reach or Kin. The 18 Craft projects (mills, blast furnace, looms, powder) are optional, so natural play will reach them only through the Council's leaning and free picks, **and E4's whole-match run showed that optional systems barely run when research finishes in the last minutes** ([m11-wp11](balance/m11-wp11-whole-match.md)). E5 therefore needs the same two answers E4 got: a `--grant-e5` harness mode to exercise systems when research is not the bottleneck, and pacing that gives them time to matter.
2. **Closure leaves E3/E4 alone.** COM-10 needs MEC-05 and MET-06, WAY-08 needs WAY-07, LRN-08 needs LRN-05/GOV-10, so a civilization that skipped Roman-style learning in E4 still has an EraLag-discounted route, but the *land* route through HUS and the *sea* route through SEA-07 must both stay viable (the E4 rule that geography cannot soft-lock a keystone applies again).

### 3.3 Code ceilings *(verified unless noted)*

| Boundary | State on `6d6df44` | Consequence for E5 |
|---|---|---|
| Chapter modes | `ChapterMode` = Bronze 0, Iron 1 | Add `Fief = 2`, default off, append-only. |
| Research ceiling | `ChapterRules.LastResearchEra` is 3 (Bronze) or 4 (Iron) | Fief carries 5. Hidden above it stays the rule. |
| Economy ceiling | `EconomyMaxEra` returns 3 **in both modes**; Iron is delivered through an `IronChain` flag and a `ProjectCeiling = MaxEra + 1` shim *(WP5 audit; re-verify)* | **Do not add a second flag.** Era-4 and era-5 demography, fission and reach rows need an explicit per-chapter economy profile. This shared-table decision was reviewed at E4 sign-off (§9, D3). |
| Forecast / Spark | `ForecastResult` has `Key1..Key5`; `Key5` is eligible only inside an Iron ceiling | Add `Key6` and a KEY-6 closure policy as new fields, not by reinterpreting Key5. |
| Replay / save / hash | Iron uses replay format 2, save version 5, extra hash and snapshot trailer; Bronze bytes unchanged | Fief appends the next versions; Bronze and Iron bytes must stay exact. |
| Frame / view | `IronFrame` is empty unless Iron | Add a `FiefFrame` block under the same rule; arrays only grow. |
| Generic visual kit | [08 §13](08-ui-and-world-display.md): bespoke Moments only for E0–E4 | E5 uses the generic kit (badge burst, tint, modular building kit), see §8. |

## 4. What E4 leaves for E5 to build on

| E5 project | Builds on (E4 system) | What to watch |
|---|---|---|
| DEF-09 concentric castles | DEF-08 castle + garrison, WAR-09 engine train | The registry's provisional x1.5 upgrade multiplies the existing x1.25 strongpoint to x1.875, below the 1.9 storm crossover; it requires the garrison. D17 now supplies the draft per-crew attrition rule: 1% per assigned adult per siege turn, raised to 1.25% against a garrisoned concentric castle. |
| WAR-12 gunpowder weapons | WAR-09 engines, wall integrity (1000 = intact) | Cannon is a new breaching tool on the same integrity track, not a second siege system. |
| MET-12 blast furnace | MET-10 steel, forge chain, I-T6 fuel accounting | The I-T6 fuel screen is the template; ×4 iron must be paid for in charcoal. |
| BEL-10 monasticism | BEL-09 missionaries, LRN-05 academies | Academies rarely got a scholar in E4; monasteries must not repeat that. |
| BLD-12 Gothic Cathedral | Wonder mechanism (Library, Lighthouse, Dome) | **No Wonder was finished in natural E4 play**: stone and wood in a town's range ran out. |
| MED-07 / MED-08 | MED-06 baths, outbreak model | Plague weight is 0.1 at E4, 0.15 at E6; staffed hospital −20% mortality, quarantine halves inter-settlement spread, gates half of route imports, and applies a separate ×0.75 roll to imported outbreaks. |
| TER-10 manorial estates, GOV-10/11 | Provinces, governors, feudal contract (distance strain only) | The catalog's "claim upkeep" has **no counterpart in the sim today** *(verified: no `ClaimUpkeep` in `src/CivSim.Sim`)*; it needs a definition (§5.3). |
| SEA-10/11, WAY-08/09 | Harbors, galleys, blockade | Open-sea routes are new; island-crossing rules are in [21](21-island-crossing.md). |
| NRG-05, WOD-09, FIB-10/11, MEC-07 | E4 water mill | The water mill now has a grinding model on main ([29](29-dead-unlocks.md): `MillGrainValue` 0.1, `MillPeople` 200, `MillLaborMult` 0.5, all provisional). The E5 power ledger (§5.1) must extend those constants, not replace them. |

## 5. New mechanisms (proposed bounded interpretations)

Each is a hypothesis for the E5 oracle to fit, in the same style as 25/26. "Physical" means it spends or moves ledgered goods, labor or sites; nothing is a bare multiplier.

### 5.1 Mechanical power ledger (system A)
A mill is a **site plus a power source plus a job**. Sources currently in the ledger: water wheel (river tile, E4) and windmill (open tile, NRG-05); horse-gin power remains unmodeled. A water wheel supplies 5 power-hours per season; a windmill supplies 4 at 80% availability (3.2 expected hours). One power-hour serves one powered worker for one season. The provisional oracle demand mix is 6% of resident work for grinding at ×5, 2% for sawing at ×4, and 4% for powered crafts at ×2. Each town spends its shared budget in that order, and a job receives only the fraction of its modeled workers it can power. Recipe savings, bellows output and furnace throughput use those same coverage fractions, so separate effects cannot spend the same hour twice. Treadle loom and spinning wheel are hand-powered kits. The clock tower is a civic structure with a small Cohesion effect, not a global +5% multiplier on everything. The F-T2 readout counts the share of residents within the per-source `MillPeople` capacity, adjusted for source availability and the funded grinding share. It is an adult-equivalent grain-coverage proxy, not a physical flour mass balance. The accepted F-T2 capacity proxy uses 260 residents per source in Fief only; shared Iron behavior stays at its existing value. The integrated natural cohort recorded the power ledger, and the final closeout accepts this measure. `fief-match --fief-power-ledger` reports each town's first 12 seasons after a source appears, the weighted coverage against the 60% target, power hours offered/used, and windows censored by the run horizon.

NRG-04 also improves direct draft work. In Fief after KEY-5, it halves the labor for the share of active field strips ploughed by tame horses; each horse has twice an NRG-02 ox pair's field capacity. Existing ox teams are credited first, so the same field labor is not saved twice. Where the economy already charges a distance-based haul component, a horse-holding town pays half that component. Both effects require a horse in that settlement's existing herd state; the accepted numeric values are in the E5 catalog. See [m12-wp8b-horse-collar](balance/m12-wp8b-horse-collar.md).

### 5.2 Blast furnace and the second fuel crunch (system B)
The WP-E5-5 first pass makes a mill-driven blast-furnace batch yield ×4 G-IRON from ×4 ore, ×2 charcoal and ×2 labor, so it halves charcoal and labor per litre. The first draft's separate pig-iron good was dropped; WP-E5-8 adds separate Fief goods slots for cast iron, powder and cannon bodies. No coal exists until E6 (MIN-09), so the furnace competes with houses and ships for forest. The I-T6 protocol (full-chain work share, clearing crossings, unmet planned charcoal) is reused as **F-T3**. Crucible steel (MET-11) is a luxury sub-chain (clay crucibles from CER, trade goods), not a bulk upgrade.

### 5.3 Land, estates and food (system C)
- **Three-field rotation (+50% land productivity):** Fief's post-KEY-5 farm uses a two-field baseline, with half the strips cropped each year. AGR-11 changes the deterministic field schedule to two of every three strips and adds a 1.125 legume yield, so `(2/3 × 1.125) / 1/2 = 1.5`; fallow strips recover soil. The schedule is derived from field order, year and completed research, not a free multiplier or saved state. The implementation and accepted land/food balance are recorded in the [final E5 closeout](balance/m12-e5-nonhuman-closeout-status-2026-11-29.md).
- **Manorial estates:** D4 defines Fief-only upkeep as 10% of realized farm yield from owned field tiles; TER-10 cuts the rate to 7%. Grain moves to the nearest staffed same-civilization town or city. Work-capable adults stand in for non-farming staff because the economy pools occupations and stores by settlement.
- **Selective breeding, game reserves and timber framing** use existing herd, ownership, cohesion and hall-capacity primitives. Their final numeric values are in the E5 catalog; the earlier mechanics report is [m12-wp8c-land-systems](balance/m12-wp8c-land-systems.md).

### 5.4 Faith, learning and knowledge (system D)
- **Monasteries (BEL-10)** are structures staffed by monks (adults off other work), and produce Insight only while staffed. Local Know-how is retained after capture or raze only when the monastery was staffed; the final behavior and numeric effects are included in E5 acceptance.
- **Universities, cathedral schools, paper, movable type, zero, algebra:** distinct Insight sources with the same staffing rule and the existing global diffusion-discount cap (a mechanism cannot reach zero cost). Movable type's "diffusion ×1.5" is subject to that cap.
- **Gothic Cathedral** is a normal Wonder (like the Great Dome in E4), with explicit stone, wood and master-mason labor. Because no E4 Wonder finished in natural play, the Wonder stone/wood problem is solved **once, before** adding a fifth Wonder (§9, WP-E5-0).
- **Hospitals and quarantine** are staffed structures and a route-level rule on the existing outbreak model; plague is not scripted.
- **Pilgrimage routes** are real trips along completed roads, with the trade bonus paid only on traveled routes.

### 5.5 Law, money and guilds (system E)
Banking and double-entry change **trade friction and Wonder funding** without minting money: credit moves existing goods earlier; it creates none. Guild "craft quality +20%" is bounded to eligible non-kit crafted goods' registry service life and recipe input loss, not output; apprentice speed ×1.5 reduces labor for eligible craft-role recipes. Charters and parliaments raise city growth and admin capacity with the E4 rule that benefits stop when the staff or structure is absent. **Accepted GOV-11 exception (D16, confirmed 2026-11-14):** GOV-11 plus City tier grants the charter and +10% conception probability automatically, with no additional staffed-office or structure requirement; this lifts births without adding 10% to the city's whole population in a year. Dynastic marriages protect alliances across leader change and give a bounded chance of inheriting a Free Folk region; it must not transfer land instantly or by score rank.

### 5.6 War (system F)
Heavy cavalry, crossbow/longbow and gunpowder weapons extend the existing combat tables by fixed-ratio rows (the E3/E4 oracle approach, `combat_e3.py`, `e4_combat_oracle.py`). Heavy cavalry needs horses in the herd and the stirrup/horseshoe kit; crossbows and longbows need wood/iron and a trained levy; gunpowder needs the powder chain (saltpeter deposit, charcoal, sulfur, a foundry). Walls are still not assaulted without a breach: the cannon joins engines as a way to reduce integrity, with powder as a consumed good per shot. DEF-09 applies the accepted x1.5 multiplier to the existing x1.25 garrisoned-castle strongpoint (x1.875 total, below the 1.9 storm crossover) and raises assigned-adult crew loss chance from 1% to 1.25% per siege turn against a garrisoned concentric castle. The controlled integrated siege gate passed; natural AI siege frequency is not claimed.

### 5.7 Sea and maps (system G)
SEA-10 doubles a Fief sea shipment from the catalogued SEA-05 plank-boat baseline of 12 L to 24 L; this is an accepted per-shipment cap. The earlier mechanic report is [m12-e5-8-way08-voyage-losses](balance/m12-e5-8-way08-voyage-losses.md). SEA-11's ×1.4 sea speed now applies to actual Fief water-crossing trips after research, composing with WAY-09's ×1.3 once sailing is enabled. WAY-09 also extends explored visibility over water tiles directly adjacent to already known land, without revealing neighboring land or interior terrain. Open-ocean crossings stay closed through E5 and unlock after the civilization completes KEY-6, as confirmed in D17. WAY-08 reduces Fief ship-loss risk.

## 6. Match structure: the FiefChapter contract

| Mode / civilization state | Research | Economy / systems | Ending |
|---|---|---|---|
| Bronze, Iron | exactly as today | exactly as today | unchanged (Bronze KEY-4, Iron KEY-5) |
| Fief, before own KEY-4 | E4 and E5 Hidden | nothing past E3 | KEY-5 does **not** end this mode |
| Fief, after own KEY-4 | E4 opens as in Iron | Iron systems active | unchanged until a civilization has KEY-5 |
| Fief, after own KEY-5 | E5 opens (or glimpses) by prerequisite and gate | E5 systems eligible; each still needs its local inputs, site, staff | the human completing KEY-6; **no rival countdown and no year cap** (D11, see below) |
| Fief, after own KEY-6 | E6 Hidden | E5 economy continues, no E6 systems | as above |

- **Ending (D11, user 2026-11-13: "no countdown"):** main removed the year cap on 2026-11-08 ([28 §17](28-production-gap.md)) and Iron ends on the human's KEY-5 or 48 seasons after the first rival's. For Fief, a rival completing KEY-6 **starts no clock**; the chapter ends only when the human completes KEY-6. The user confirmed this reading on 2026-11-13. Headless and AI-only runs are bounded by their own `--minutes` horizon, exactly as an Iron run that nobody finishes is (28 §17).
- **Length (D8, user 2026-11-13: "aim for 25"):** E5 aims for **25 minutes from own KEY-5 to own KEY-6**, the Iron target of [28 §7a](28-production-gap.md). The accepted 7,900 EraBase passed the fresh 80-world holdout: 298/320 seats reached KEY-6, with a 23.9-minute completed-seat median (range 16.1–32.8), inside the 22.5–27.5-minute band. See the [final E5 closeout](balance/m12-e5-nonhuman-closeout-status-2026-11-29.md).
- **Late projects (D9):** the 28 §7 and §16 rule (non-keystone projects with at least three projects in their own era's prerequisite chain cost twice the derived cost) applies to E5. By that definition only **7 of the 49** E5 projects qualify (BLD-12, GOV-11, LRN-08, SEA-11, TRD-09, WAR-12, WAY-09), two of them on the KEY-6 path, because most E5 prerequisites sit in E4. The doubling is therefore a small lever for E5; the era base is the real one.
- **Legacy (D10):** E5 uses main's current Legacy rules unchanged: Firsts pay nothing, Mastery 2 × (era + 1) per project, Wonder built 25 × (era + 1), and the Thriving score (√people ÷ 5 per season, less famine and disease). No E5-specific rescale.
- Dominion victory stays as it is (direct ownership, ≥50% and 2× runner-up for 5 years; tribute never counts as land), and early Dominion endings are reported separately from KEY-6 and cap endings.
- A Bronze or Iron save never becomes Fief implicitly; Fief writes the next replay, save and snapshot versions, and Bronze and Iron bytes and hashes stay identical.
- Representation: keep **the simulation at 1:1** as in E4's Q3. The catalog's 1:5 is applied only to the **view** if the figure budget (≤ 600 per civilization) is exceeded; the simulation remains 1:1 while the view caps figures at 600 per civilization; the natural and E5-granted performance cohorts validated the view cap.

## 7. Final balance-gate outcomes

The earlier draft targets and exploratory runs are retained in dated evidence files; the final outcomes below are authoritative. See the [final E5 closeout](balance/m12-e5-nonhuman-closeout-status-2026-11-29.md) for cohort pins, methods, and exceptions.

| Gate | Final outcome |
|---|---|
| F-T1 pacing | **Pass.** The accepted 80-world holdout reached KEY-6 in 298/320 seats; completed-seat median was 23.9 minutes (range 16.1–32.8), within the 22.5–27.5-minute band. |
| F-T2 milling coverage | **Closed.** Adult-equivalent milling capacity remains the accepted proxy; the integrated natural cohort records the power ledger. Physical flour inventory is not part of this gate. |
| F-T3 blast furnace | **Pass.** 45 valid pairs passed, 5 were fuel-censored, and none failed; maximum eligible work share was 10.92%, with zero forest crossings and zero material residuals. |
| F-T4 land and food | **Pass.** The 88-world matched holdout passed the frozen population/capacity tolerances. At +12 seasons, population, FoodCap, and sustainable-capacity mean ratios were 1.0197, 1.0979, and 1.1038; long-run checks stayed within the accepted bounds. |
| F-T5 siege | **Pass via controlled siege fixture.** The integrated Fief siege completed a paid cannon breach, storm, and capture, with focused supporting tests. The natural cohort did not expose AI siege investment, so natural siege frequency is not claimed. |
| F-T6/F-T7 institutions and health | **Closed in the final technical acceptance.** Natural valid quarantine-import exposure was absent in the recorded cohort; the gate does not claim such an event occurred naturally. |
| WP-E5-12 whole-match | **Pass.** All 80 accepted matches ran 130 minutes and passed replay/index verification; see the closeout report. |


## 8. View layer

E5 uses the **generic kit** of [08 §13](08-ui-and-world-display.md): badge burst for Moments, tool tint for method rungs, modular building forms with type signs, and institution banners. The visual read is manors and three-field strips, windmills on ridges, monasteries and a cathedral skyline, castle towers, cogs on sea lanes, and smoking blast furnaces. The integrated FiefFrame and game panels expose settlement, institution, combat, and KEY-6 state; see WP-E5-10 and the final closeout. Game text uses KEY-6 / Printing Revolution only in Fief mode.

## 9. Work packages and completion

E4 sign-off and all E5 work packages are complete. The table records final status; dated implementation and candidate snapshots are retained below as history:

| WP | Deliverable | Dependency / status basis | Main areas |
|---|---|---|---|
| **WP-E5-0 Wonder and range fix** | **Done 2026-11-13** ([report](balance/m12-wp7-build-wood.md)): the shortage was distribution, not supply (forests 93% intact). Timber is now requested for Iron structures, felling reaches 8 tiles, and sister towns lend stone; Wonders finished go from 0 to 11 in 8 matches (11 of 12 in long ones). Iron-chapter behavior changed; Bronze and the goldens did not | Changes Iron behavior; the frozen B4-06 block was not rerun | `LivingEconomyModel.BuildWood.cs`, one line each in the planner, felling and sharing |
| WP-E5-1 Scope and oracle | **First pass done 2026-11-05** ([report](balance/m12-wp1-oracle-fit.md)): `e5_research_oracle.py`, `e5_power_oracle.py` (power and blast-furnace fuel), `e5_combat_oracle.py`, `e5_economy_oracle.py`. Re-run and re-anchor on the live E4 trajectory after each E4 rebase | Reads E4 results; **no** | new tool files only |
| WP-E5-2 Content typing | **Done 2026-11-05 on branch `codex/e5-fief`**: all 49 + KEY-6 rows typed in place (typed effects, practice, flavor, moment); all 50 rows are now numeric under the final closeout, 16 goods, 11 structures, 4 roles, 2 actions, 2 practice rows and 14 recipes added, validator rule V22 (E5 catalog rows promote together), content-pack golden refreshed. Details in [m12-wp2-content-typing](balance/m12-wp2-content-typing.md) | E5 closeout complete | `content/catalog/*.yaml` E5 rows, registries |
| WP-E5-3 Geography audit | **Done 2026-11-05** ([report](balance/m12-wp3-e5-geography.md)): `e5-audit` over seeds 1–10,000. Saltpeter on own ground for 74.1% of starts (no start has it locally in 15.1% of worlds), rivers never limit, 12.6% of worlds have no wild horses; no world generation changed | No (read-only) | new harness command and report |
| WP-E5-4 Mode plumbing | **Done 2026-11-13** ([report](balance/m12-wp6-mode-plumbing.md)): `ChapterMode.Fief = 2`, ceiling 5, KEY-6 ends it with no rival countdown, mode byte in replays, snapshots and the research hash, `FiefChain` economy flag, `Key6` forecast field, `--mode fief` in the harness, 9 isolation tests. The power / furnace and field-rotation first slices now read the flag; the game now offers Fief explicitly with `--chapter=fief`; Discovery remains the default chapter | Small and additive, yes review | `ChapterRules`, `MatchEnd`, `MatchModel`, `MatchReplay`, `LivingEconomyModel.Fief.cs` |
| WP-E5-5 Power, food, fire | **Closed.** F-T2/F-T3/F-T4 and the related production/input checks are accepted; fitted numeric values are included in the 50-row E5 catalog. See the [final closeout](balance/m12-e5-nonhuman-closeout-status-2026-11-29.md). | E4 sign-off complete | simulation, ledger, balance evidence |
| WP-E5-6 Faith and learning | **Closed.** Faith, learning, health, printing, and institution effects are integrated and included in final technical acceptance. | E4 sign-off complete | simulation, content, focused and cohort evidence |
| WP-E5-7 Law and money | **Closed.** Charter, crime/dispute, credit, inheritance, and guild systems have accepted numeric values. | E4 sign-off complete | simulation, content, measurement evidence |
| WP-E5-8 War and sea | **Closed.** Powder/cannon, siege, castle, voyage, and sea rules are accepted. F-T5 passed by controlled siege; natural AI siege investment frequency remains unmeasured. | E4 sign-off complete | combat, voyage, content, evidence |
| WP-E5-9 AI and forecast | **Closed.** Current acceptance includes A1–A8 and the registered forecast/AI checks. A1 uses the owner-approved 74% floor where applicable; the closeout records the measured 82% run and evidence provenance. | E4 sign-off complete | AI, forecast, harness, evidence |
| WP-E5-10 View and game | **Integrated.** FiefFrame, HUD, renderer, save/replay mode persistence, and explicit `--chapter=fief` launch are available; Discovery remains the default. | Complete | game and UI |
| WP-E5-11 Promotion and technical gates | **Closed.** All 50 E5 catalog rows are numeric. B5-03 is closed by owner approval of the partial cohort; the full 1,000-seed-per-platform matrices were not run. | Complete by owner acceptance | content rows and gate evidence |
| WP-E5-12 Whole-match and human study | **Closed.** The 80-world holdout passed, and the owner reported that the comprehension study passed under the locked ≥5/8 rule. | Complete | whole-match and study dispositions |

**Final disposition — 2026-11-29.** E5 is balanced and complete by owner acceptance. The final closeout is authoritative for the accepted candidate, all technical gates, the human-study report, and the explicit B5-03 partial-cohort exception. Fief remains explicitly selectable with `--chapter=fief`; Discovery is the default. Historical run-state snapshots below are retained for provenance and are not current status.

## 10. Acceptance series B5-xx — final closeout

| Gate | Final status |
|---|---|
| B5-01 Isolation | **Closed.** E5 remains isolated from earlier chapters; see the current-source canary linked in the closeout. |
| B5-02 Completeness | **Closed.** All 50 E5 rows are typed and numeric. |
| B5-03 Determinism and Windows parity | **Closed by owner-approved partial-cohort disposition.** Mac completed 180/1,000 seeds; Windows completed 310/1,000; completed-shard parity and continuation checks passed. Full matrices and all-seed cross-host comparison were not run. |
| B5-04 Mode and end | **Closed.** Human KEY-6 ends Fief; there is no rival countdown or year cap; saves and replays preserve chapter mode. |
| B5-05 Pacing | **Closed.** F-T1 accepted holdout passed its completion and timing thresholds. |
| B5-06 Power and fuel | **Closed.** F-T2 and F-T3 accepted; F-T3 has 45 passing pairs, 5 censored, 0 failures. |
| B5-07 Food and health | **Closed.** F-T4 passed the frozen 88-world tolerances; health and institution checks are included in final acceptance. |
| B5-08 Siege | **Closed.** F-T5 passed the controlled integrated siege route and supporting tests. |
| B5-09 Institutions | **Closed.** Institution staffing/trace and related checks passed final technical acceptance. |
| B5-10 AI | **Closed.** A1–A8 acceptance is recorded in the closeout; preserve the owner-approved A1 criterion and source-provenance notes. |
| B5-11 Performance | **Closed.** Natural and E5-granted cohorts passed the registered simulation limits; view rendering was checked with the view cap. |
| B5-12 Comprehension | **Pass, owner-reported.** The owner reported the study passed under the locked ≥5/8 rule. |
| B5-13 Integration | **Closed by owner acceptance.** Release pack and game builds passed. The post-merge full Release suite was canceled before completion, so no pass is claimed for that run. |

See the [final E5 closeout](balance/m12-e5-nonhuman-closeout-status-2026-11-29.md) for exact results and evidence. The remaining material below is a historical candidate audit, not a list of open work.
### Historical candidate audits — 2026-11-16 (superseded by the final closeout)

The following records describe earlier dirty candidates only. Their pins, process IDs, and open-gate conclusions are not current; retain them solely as provenance.

The target is branch `codex/e5-fief`, HEAD `bd0f4b8c6d9c13a0c960be8d55a6d3af8cb3874c`, with a content/src/game aggregate `2fae166f4f3078097d44b5ed4642b758abb2793a3e78c0903cfb4fc30384f34e` across 1,043 files. The working tree also contains uncommitted user visual changes; preserve them. The available numeric scratch pack (`f360a3d9…`) and adjacent Release Harness/Sim (`aa7b830c…` / `a8cb7666…`) were built for the older `7decf87…` aggregate, not proven against `2fae166f…`. No current-source Release build/freeze exists, so older cohorts remain candidate-specific diagnostics unless exact observer neutrality is established.

- **WP-E5-5/6:** Earlier F-T1/F-T2 attempts used mismatched Harness/Sim binaries and have no qualifying current-source cohort. F-T3's ≤15% rolling-window result is a mechanics diagnostic, not full-match acceptance. F-T4 remains diagnostic under the confirmed choice to defer tolerances; F-T6/T7 evidence is historical, and F-T7 has no natural import exposure. A current-source audit and separate WP-E5-7 calibration/holdout seed preregistration are preserved in [the WP5/6 and WP7 readiness bundle](balance/m12-e5-7-prereg-2026-11-16/readiness.md). Its 20-seed calibration and 80-seed holdout blocks are disjoint from each other and the reserved WP-E5-12 block, but are not launchable until source, pack, Harness, and Sim are frozen and verified together.
- **WP-E5-7:** Exact-state four-season GOV-11 City-year treatment/control tracing and a manifest-checked analyzer are implemented. DIP-08 now emits a unique Free Folk settlement-season denominator, and TRD-09 records accepted offers through dispatch and delivery; focused trace-neutral tests pass 8/8 and 7/7 respectively. SOC-11 matched tests cover actual T12 wear, the no-effect kit boundary, non-kit goods aging, and trace neutrality (7/7). GOV-11 focused tests/analyzer cover paired City-year outcomes. These are instrumentation/fixture results; WP7 natural calibration/holdout cohorts and their provisional exposure/precision criteria remain open. No numeric row is promoted; see the [WP-E5-7 readiness bundle](balance/m12-e5-7-prereg-2026-11-16/readiness.md) and [measurement protocol audit](balance/m12-e5-7-measurement-protocol-audit-2026-11-15.md).
- **WP-E5-8:** The 20-seed natural siege screen had no persistent siege investment, shots, powder, breaches, or crew-seasons, so it is inconclusive. SEA-10 still lacks positive natural actual-water-route throughput. Current-source natural exposure and F-T8 trace validation/cohorts remain open; see the [WP-E5-8 gap audit](balance/m12-e5-8-current-candidate-gap-audit-2026-11-15.md) and [F-T8 protocol](balance/m12-wp8d-f-t8-measurement-protocol-2026-11-16.md).
- **WP-E5-9:** Existing passing A1–A7 and duel outputs are tied to older candidate tuples. A5 Warlord FFA remains live as PID 15753 on the older frozen numeric pack; its output is still empty, and it has not been stopped. A8's latest 2,304-row run is exit 1 on stale `7decf87…` provenance: 4 unseen-strict and 27 unseen-composite failures; 28 visible-fleet fixtures were unapplied, so that fixture arm is invalid. A8 has no qualifying current-source pass. See the [AI progress report](balance/m12-e5-9-ai-progress-2026-11-16.md).
- **WP-E5-10:** FiefFrame, HUD payload, save/replay mode persistence and standard Fief launch are integrated. The former Debug-only `--fief-playtest` flag remains a compatibility alias. Visual follow-up may continue without blocking normal play.
- **WP-E5-11:** Acceptance remains open. On 2026-11-20, the user directed early enablement regardless of the remaining gates; all 50 E5 rows are numeric and Fief is the standard launch mode. B5-03 determinism/parity, current-source F-T and AI cohorts, B5-11 performance, and B5-13 review remain outstanding; no balance sign-off is claimed.
- **WP-E5-12:** The reserved 80-seed natural holdout remains unused and must run only against the final promoted freeze. The eight-person uncoached comprehension study has not run and requires real participants. Windows x64 parity also requires an external host. B5-13 merge approval remains an explicit owner decision.

No E5 row was promoted and no commit or push was made. The live A5 process and exact evidence provenance are rechecked before each new build or cohort; do not compete with that process or repurpose consumed manifests/output paths.

## 11. Decision record

The choices below are resolved; launch behavior and final acceptance status are summarized at the top of this document.

| ID | Question | Recommendation | Needs the user? |
|---|---|---|---|
| D1 | Is the next age E5 Faith & Fief, as a default-off FiefChapter that includes E4? | Yes; it was first enabled before acceptance by owner direction. Since 2026-11-28, Discovery is the default chapter and `--chapter=fief` selects E5 explicitly. | Confirmed; launch behavior updated |
| D2 | Finish the whole age before any playtest, as you decided for Iron | The owner approved the completed E5 closeout on 2026-11-29. | Resolved |
| D3 | Raise the economy ceiling through a per-chapter economy profile instead of another flag | Yes; coordinate with the E4 balancer on the shared tables | No; E4 sign-off confirmed 2026-11-14 |
| D4 | Define "claim upkeep" for TER-10 in Fief mode only | Yes, a small per-tile grain/labor cost | **Confirmed 2026-11-05** (size to be fitted by the oracle) |
| D5 | Keep the simulation at 1:1; use 1:5 only to draw if the figure budget breaks | Yes | No |
| D6 | Branch and worktree: do E5 work in its own worktree and branch (like `civsim-e4`), never in the shared main tree | Yes; content-pack golden is refreshed only at merge time | No |
| D8 | How long should E5 be? | About 25 minutes, Iron's target rather than its measured 20. **Confirmed 2026-11-13**; the era base follows (§6) | No |
| D9 | Do E5 late projects cost double? | Yes. **Confirmed 2026-11-13** (7 of 49 by the 28 §7 definition) | No |
| D10 | Use the Thriving Legacy score? | Yes. **Confirmed 2026-11-13** | No |
| D11 | A countdown after the first rival's KEY-6? | None; only the human's KEY-6 ends Fief. **Confirmed 2026-11-13** | No |
| D7 | Which cut is acceptable if time runs short (tactical cavalry detail, bespoke art)? | None by default, same rule as 25 §15: no catalog promise is dropped silently | No |
| D12 | What closes F-T2's low-coverage question? | Keep adult-equivalent milling capacity as the measure; allow a second windmill when coverage is below 60%, capped at two. Physical flour stock is not required. **Confirmed 2026-11-14** | No |
| D13 | Which F-T3 work-share gate applies? | At most 15% in every mature rolling 12-season window. The corrected 45-pair holdout passes (5 censored, 0 failures; maximum eligible share 10.92%). **Confirmed 2026-11-14; acceptance closed 2026-11-29** | No |
| D14 | Are the F-T4 population-weighted capacity bands acceptance limits? | The early percentile bands remained diagnostic. The later frozen D20 tolerances governed final acceptance; the 88-world F-T4 holdout passed. **Confirmed 2026-11-14; acceptance closed 2026-11-29** | No |
| D15 | How does TRD-08 credit work? | Origination-valued in-kind claim for unpaid seller-requested value; seasonal partial repayment from surplus non-food goods at locked origination rates after forecast food needs plus one-season reserve; no interest; claim survives route termination and is locally collectible; write off on debtor-settlement loss; expire after eight seasons without payment. **Confirmed 2026-11-14** | No |
| D16 | How do GOV-10 and GOV-11 get minimal runtime rules? | GOV-11 charters each town on reaching City tier after research, applying +10% conception probability. GOV-10 checks once per settlement-year for seeded crime/dispute based on disorder; the accepted values are recorded in the catalog and WP-E5-7 evidence. The final E5 closeout marks the gate complete. **Confirmed 2026-11-14; acceptance closed 2026-11-29** | No |
| D17 | How do cannon crews, DEF-09 attrition and ocean crossings work? | Four adults per attacking engine/cannon; 1% seeded casualty chance per assigned adult per siege turn, raised to 1.25% against a garrisoned concentric castle under DEF-09. Open-ocean crossings stay closed during E5 and unlock after KEY-6. The controlled siege gate passes; natural AI investment frequency remains unmeasured. **Confirmed 2026-11-14; acceptance closed 2026-11-29** | No |
| D18 | Which B5 gates or Fief timing change? | The user enabled numeric E5 rows before acceptance. Technical gates are now closed, including the owner-approved partial B5-03 pass; the study passed by owner report. Discovery remains the default and `--chapter=fief` selects E5. | Closed; see final status |
| D19 | How are draft E5 numeric values used before promotion? | The user enabled all 50 rows before acceptance on 2026-11-20. Those rows and values are now accepted for E5 release; no additional catalog status patch is needed. | Closed; see final status |
| D20 | What F-T4 population/capacity tolerances close the gate? | The frozen 80-world rule in [the F-T4 acceptance note](balance/m12-wp8d-f-t4-acceptance-tolerances-2026-11-28.md) governed the holdout: at least 72/80 complete pairs; +12-season population-weighted mean FoodCap and sustainable-capacity ratios of 1.05–1.15 with 95% bootstrap lower bounds ≥1.05; weighted P5–P95 bands of 1.02–1.20 for each capacity measure; a +12-season population ratio of 0.95–1.10; and long-run population and sustainable-capacity ratios of 0.95–1.05 at +240 seasons and 180 minutes. The 88-world acceptance passed. All catalog rows, including AGR-11, are numeric. **Acceptance closed 2026-11-29** | No |
| D21 | What numeric rule makes D8's “about 25 minutes” F-T1 target testable without further input? | Under the user's autonomous-closure direction, use a completed-seat median own KEY-5→KEY-6 interval of **22.5–27.5 minutes** and require at least **256/320 seats (80%)** to complete KEY-6 in the frozen 80-world cohort by 130 minutes. No interval imputation; incomplete seats count against the completion floor. Fit only on the separate 20-world calibration block; freeze candidate/source/pack before holdout. If holdout results lead to a refit, consume a new untouched 80-world manifest. This is an autonomous gate interpretation, not separately user-confirmed. See the [F-T1 protocol](balance/m12-wp5-fief-ft1-final-code-preflight-2026-11-15.md). | No |

## 12. Historical planning risks

These were planning risks when recorded; current E5 gate status is in the final closeout linked at the top.

- **E4 may change after sign-off.** A later E4 era-base, cap or fuel rebase moves every E5 baseline; revalidate the E5 relationship if such a change is made.
- **The content-pack golden is shared.** Typing E5 YAML changes the pack hash, so two sessions editing YAML will collide on `tests/golden/content-pack.txt`. Refresh it once, at merge.
- **Craft is optional, so Craft systems may never run.** The accepted natural holdout and AI cohorts now cover whole matches; `--grant-e5` remains useful for targeted system checks.
- **Blast furnace can break the fuel balance again.** The furnace and constrained-intermediate gates are closed for this E5 release; revalidate if later balance changes alter their inputs.
- **Too many institutions.** Monastery, university, hospital, cathedral, mills all need adults; E4's idle-academy result says to check staffing before adding more.
- **Gunpowder can erase siege decisions.** Compare full force tables, not isolated −70% text.
- **Plague may need a story.** The historical Black Death is not scripted here; if playtests want one, add it as a bounded shock after the base rates are fitted.

## Historical implementation and run-state log

The dated entries below preserve what was known at the time. Their open-gate and draft-status language is superseded by the final closeout at the top of this document.

### Verification update — 2026-11-16

- WP-E5-7's guarded current-source calibration attempt stopped on its first registered seed before a terminal result. The snapshot validator incorrectly capped care work at 1.15 despite the Clock Tower's additional 1.05 work multiplier. The current fix validates against the maximum legal pace and recorded season work so a later levy cannot invalidate earlier care assignment. The hospital/snapshot and WP7 trace suites pass 4/4 and 6/6; a seed-45030844 software repro against the intermediate dynamic-capacity check remains active. The failed guarded run is not a pass. A fresh clean freeze and guarded calibration rerun are still required.
- WP-E5-8's focused siege exposure suite now has an explicit one-cannon/one-shot case and a no-powder control, checking the quarter-unit powder cost, breach, garrisoned concentric multiplier, four-person crew assignment, and exact seeded casualty IDs. The focused current-target suite passes 11/11; this closes a mechanics test gap, not the natural whole-match exposure gate.
- WP-E5-10's exact-HEAD isolated headless final review passed the Godot editor import, Debug build, Fief startup, and targeted persistence suites (26/26). Live visual inspection plus interactive quick-save/load and replay save/watch remain open because a Godot playtest process was active in the requested checkout. Evidence is in `/Users/ejuchheim/Projects/CivSim/civsim-e5-runs/wp-e5-10-final-review-20261116T1705Z/evidence.md`.
- A8's strict zero-difference criterion is an owner-approved exception on its earlier measured tuple: four observed differences were accepted as world-propagation/ID-channel effects. This is an exception, not a clean pass and not current-HEAD acceptance evidence. Candidate-sensitive A1–A7 and Legend gates still require current-source evidence.
- The isolated F-T1 and F-T2 cohorts remain diagnostic runs on the original `70a6b33` source tuple. The care-validator change means neither can serve as final integrated-source acceptance evidence; preserve their outputs and refreeze all source-dependent inputs before acceptance cohorts. All 50 E5 rows remain `draft`, ordinary/Release Fief selection remains closed, and no rival countdown is present.
- The post-fix scoped `content/src/game` aggregate is `89672cd0b0a2baf7bef6d5feb368ecbc722556b01c29ce3cb8cfeaba6d8ca91f` (1,052 files), but it is from the dirty working tree and is not a final candidate identity.


**Current diagnostic-candidate snapshot — 2026-11-16.** The authoritative external candidate is `5ee659bd` (HEAD `bd0f4b8c6d9c13a0c960be8d55a6d3af8cb3874c`, content/src/game aggregate `5ee659bd7303b24190f59ad01299f4d7430e18ce3adb0441470cab96b1452733`, 1,045 files; numeric pack `f360a3d93047ac248d97574af3bff24e9ffb28c13217a578c473e7dd02a0a05a`, Release Harness `26fd3451b52bf342c757118324fa2d6dd8b881d4dbda81435438e9285037d100`, Sim `b347189f8d386a4b2a2756271298a8a05e41e7abb82009566ccb8dfa2f631dfe`). These identities define a diagnostic candidate, not a final acceptance freeze. Its 20-seed F-T1 calibration completed 20/20 matches: 73/80 seats reached KEY-6 and the completed-seat median was 22.30 minutes; [the report](balance/m12-wp5-fief-ft1-calibration-analysis-5ee659bd-2026-11-16.md) is calibration-only. WP-E5-9 prior AI evidence remains historical or stale-candidate evidence unless it matches this full tuple. A5 stale `7dec` artifacts are preserved and its 120-seed metadata mismatch documented; WP7, F-T5, and F-T2/F-T3 entries are preflights only. All E5 numeric rows remain draft; ordinary/Release Fief selection remains closed; F-T4 remains diagnostic. WP-E5-11 acceptance and WP-E5-12 holdout/playtest gates remain open. See the [WP-E5-9 run-state report](balance/m12-e5-9-ai-progress-2026-11-16.md), [WP-E5-11 technical gate audit](balance/m12-wp11-technical-gate-audit-2026-11-16.md), and [WP-E5-5/6/7 readiness snapshot](balance/m12-e5-7-prereg-2026-11-16/readiness.md).

**Run-state update — 2026-11-16.** The pinned 5ee diagnostic candidate completed F-T1's 20-seed calibration: 20/20 matches exited successfully, 73/80 seats reached KEY-6, and the completed-seat median KEY-5→KEY-6 interval was 22.30 minutes (6 right-censored after KEY-5; 1 did not reach KEY-5). Calibration analysis is preserved in [the 5ee report](balance/m12-wp5-fief-ft1-calibration-analysis-5ee659bd-2026-11-16.md); it is not acceptance evidence. Applying the same proportional fit arithmetic previously used for the draft (6,000 × 25 / 22.30), rounded to the nearest 100, gives a **6,700 first-pass candidate**. The registry remains 6,000 until the integrated source freeze is ready; no holdout has been opened and no row promoted. Current-candidate preflights are prepared, not run, for F-T2–F-T7, WP-E5-8 siege/SEA-10, WP-E5-9 AI, and B5-11. WP-E5-7 still lacks paired realized City-year population outcomes; same-keyed-roll conception telemetry is diagnostic only. WP-E5-10's live late-age view/save/replay review and WP-E5-12's 80-match holdout, eight real uncoached sessions, Windows x64 parity, and B5-13 owner approval remain outstanding. All 50 E5 rows remain draft and ordinary/Release Fief selection remains closed.

**Superseding local verification update — 2026-11-16.** The paired GOV-11 City-year runner and strict seed-cluster analyzer are now implemented; the previous sentence saying those outcomes were missing is historical. The WP7 and WP6 fixture checks pass, and the WP8 cannon recipe regression passes. The full Release suite passes **1,446/1,446**; `dotnet build` passes with zero warnings/errors; strict content validation reports zero errors/warnings; content-pack, toy, research, and politics golden checks pass; and the balance-tool Python fixture suite passes **78/78**. These checks were run on the dirty draft worktree, not on a frozen/promoted candidate. The previously derived **6,700** F-T1 value is only a 5ee diagnostic arithmetic proposal and should not be carried into the current fit: WP7's GOV-11 growth effect changes the natural trajectory. This was the state before the `a7ad158` partial calibration below. The 80-seed F-T1 holdout remains untouched. Natural WP7, F-T2–F-T7, siege/SEA-10, and AI acceptance cohorts have not run on the current source; old pins are stale. Seven older WP8 harness matches were still consuming the host at verification time. Live WP10 visual/save review, external Windows parity, eight real comprehension participants, and B5-13 owner approval remain open.

### Superseding integration update — 2026-11-16

The `codex/e5-fief` source work after `ceaadef` is committed (the status measurement below was taken at HEAD `70a6b33`, before this documentation update). `hash_e5_workspace.py` reported a clean scoped `content/src/game` snapshot of 1,052 files and aggregate `bc3a8b1ebcaedafa3b313bc6ca3e407bd8bc3731e5af0d4899b12aa2be8a1915`; unrelated historical outputs remain untracked outside those roots. Recompute all pins after this documentation update because HEAD is part of the workspace identity; no final acceptance tuple exists.

- The complete Release suite passed **1,470/1,470**; strict validation passed with 0 errors and 0 warnings. The updated shared content-pack golden is 519 projects, 396,145 bytes, SHA-256 `144e53f9e835a6638e96b01de47d5857dd6be421c8973b8d521695328dfb7fc7`.
- Focused B5-03, B5-11, WP-E5-12, WP7 trace, and promotion-runner fixtures passed **56/56**; A8 whole-runner and validator fixtures passed **13/13**. These are guard/fixture checks, not acceptance matches.
- Godot 4.7.2 headless editor import and Debug build passed after the concentric-castle renderer fix. The isolated live review verified populated Shift-card lines and model-backed institution meshes using explicitly injected fixture state. Four natural 130-minute matches at HEAD `70a6b33` built castles, monasteries, universities, and hospitals in every seed without grants or injected state; all built institutions were working at the final season. This is buildability evidence, not a broad balance estimate. The final integrated-source live save/load/replay inspection remains open. Details are in the [WP10 preflight](balance/m12-wp10-late-review-preflight-2026-11-16.md) and [natural buildability evidence](</Users/ejuchheim/Projects/CivSim/civsim-e5-runs/wp-e5-10-natural-buildability-20261116-103001/evidence.md>).
- All 50 E5 catalog rows remain `draft`; ordinary and Release Fief selection remain closed. The Debug-only `--fief-playtest` path remains available. No rival countdown was added.
- No natural acceptance cohort was run. F-T1/F-T2/F-T3/F-T6/F-T7, WP7 calibration and holdout, F-T5/SEA-10, A1–A8/Legend, B5-03, B5-11, and final B5-13 candidate review remain open. F-T4 remains diagnostic per the user's instruction to wait for tolerances. Windows x64 parity, the eight-person study, and owner approval remain external gates.

### Fresh integrated-source verification — 2026-11-16

- WP-E5-7's current worktree now has focused DIP-08, TRD-09, and SOC-11 measurement-control coverage: 8/8, 7/7, and 7/7 Release tests respectively. The F-T2 ledger, promotion, and B5-03 fixture checks pass 13/13, 15/15, and 14/14. These are controlled/mechanics/tooling checks, not natural acceptance cohorts.
- WP-E5-10's isolated headless Debug game copied all 1,211 current `content/src/game` files byte-for-byte and passed Fief save, load after match replacement, replay write/watch, and 1/1 periodic checksum. See the [durable run evidence](/Users/ejuchheim/Projects/CivSim/civsim-e5-runs/wp-e5-10-integrated-live-20261116-current/). The natural institution/Shift-card graphical check remains open.
- The combined dirty-worktree Release suite passed **1,487/1,487**; strict validation reports 0 errors and 0 warnings; the content-pack golden check passed at SHA-256 `144e53f9e835a6638e96b01de47d5857dd6be421c8973b8d521695328dfb7fc7`. These validate this integration snapshot, not a clean final candidate.
- All 50 E5 rows remain `draft`; ordinary and Release Fief selection remain closed; no rival countdown was added. Candidate freeze, natural acceptance cohorts, Windows x64 parity, eight real comprehension participants, and final owner approval remain open.

### Current-source partial F-T1 fit — 2026-11-16

The interrupted `a7ad158` calibration has 15/20 completed matches, one interrupted match, and four unrun seeds. Its 60 observed seats contain 53 KEY-6 completions and seven right-censored seats; the completed-seat median is 23.30 minutes. The proportional first-pass fit is `6,000 × 25 / 23.30 = 6,437.8`, rounded to **6,400** to the nearest 100. This is a lower-confidence draft-value fit from incomplete calibration data. The 6,700 fit from the distinct 5ee source remains historical and was not pooled. All 50 E5 project rows remain `draft`; no acceptance is claimed. Run the planned fresh 80-world F-T1 holdout only once after the final source/candidate freeze. Details and limitations: [partial calibration record](balance/m12-e5-ft1-partial-calibration-fit-2026-11-16.md).
