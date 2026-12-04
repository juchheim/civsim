# 46 — Industry (E7): the art pass

Status (2026-12-03): **all of it is built and on `main`** (slices 1 to 3: f1cd105, 5007038, 86ac2b1; polish slice §7a: 3e54708; sewer outfall, real-coast and natural-match checks §7b: 46bc9f6; the sickness cues the owner's playtest asked for are in [32 §8.4a](32-e5-art-pass.md): 609bd19). The owner's hand playtest passed apart from the sickness haze, and Industry is now the base game. Still open: a converter, generator house, outfall, Hall and steamship have not been seen in a natural match (the AI had not built them by minute 158); a rival's rail, a coal-camp train, the fished-out bank marker and the Chronicle as newsprint are not drawn.

Sources: [41](41-industry-age.md) §9 (what the player sees, the P0 and P1 silhouette lists), [39](39-discovery-art-pass.md) (the E6 pass this one copies: kit conventions, placement, work states, the `DiscoveryFrame` plumbing), `IndustryFrame` (`src/CivSim.Sim/View/IndustryFrame.cs`), and the kit in `game/Renderer/LowPoly3D/Scripts/art_*.gd`.

## 0. In plain words

Industry is read on the map from chimneys, lit windows, rails and smoke: **a tall Watt engine house, a long puddling mill with three stacks, a Bessemer converter throwing flame, a generator house with a pole line, a gasholder in its frame, a pump house and water tower, the polytechnic and the museum, and rows of terraced houses**. When a town's hands strike, the factory goes cold and its people stand outside with placards. Later slices add the lines that join towns (railway with trains, telegraph poles), steamships and coaling heaps, the brown-grey haze near industry, and gaslight at night.

Rules (the same five as doc 39, restated): draw only what the sim holds; show idle (a works the sim says is not at work is the same mesh with its light taken out); stay inside the building budget of 31a; honest sight (a rival's industry draws only where the viewer has seen it; `IndustryFrame` is the viewer's own towns); Industry is inert elsewhere (earlier chapters render byte-identically: the Industry meshes are built on first use and no other chapter calls them).

## 1. Scope and priority

| Tier | Items | Slice |
|---|---|---|
| **P0** | Watt engine house, puddling and rolling mill, Bessemer converter, generator house, terrace block, strike scene (idle factory, hands and placards outside) | 1 (**built**) |
| **P0** | railway line and locomotive, telegraph pole line, pollution haze, works' smoke | 2 (**built**) |
| **P0** | steamship, KEY-8 night-lights Moment | 3 (**built**) |
| **P1** | gas lamps along the road into a lit town | 2 (**built**; the lamps glow all day, a night look is slice 3) |
| **P1** | gasworks, waterworks, polytechnic, museum | 1 (**built**) |
| **P1** | coaling station, cable station, coastal battery, ironclad, Great Exhibition Hall (Wonder, four stages) | 3 (**built**) |
| **P1** | sewer outfall, converter flame flicker | **built** (§7b, §7a) |
| dropped | textile mill: the sim has no such structure (`IronStructure` has no mill beyond the puddling mill) | — |
| **Card only** | most E7 projects: numbers on a card, no map object | — |

## 2. Kit conventions

- `game/Renderer/LowPoly3D/Scripts/art_ind_works.gd` (`extends RefCounted`, `static func build(kit)` fills `kit.meshes[...]`), registered in `mesh_kit.gd` as `INDUSTRY_PASSES`, built on first use by `ensure_industry()` (and by `get_mesh` when a name is missing). Later families add files (`art_ind_land.gd` for rails and poles, `art_ind_sea.gd`, `art_ind_marks.gd`) to the same list.
- Units, facing and colour tags as doc 39 §2. New palette entries only: SLAG, WHITE_HOT (a furnace's glow), WATER_TANK.
- A smoke point per works (`WATT_SMOKE`, `MILL_SMOKE`, `CONVERTER_SMOKE`, `GAS_SMOKE`, `PUMP_SMOKE`), in the mesh's own frame, so a rig (as `discovery_rig.gd`) can put a plume on it in slice 2.
- Every works comes as a working and an idle mesh (`<name>` and `<name>_idle`); the terrace block and the placard have one.

## 3. Placement

Every slice-1 works is an outer work (31a): `_fief_outer_site` in `core_layout.gd` takes the next free ring-2 (or far) tile with no plot, so Industry works share the candidates with the Discovery and Fief ones and a town that runs out of tiles drops the work (`_dropped`) exactly as before. Works stand only where `iron_works(s, id) > 0`. A terrace block draws up to two (the sim's count). The strike scene stands at the factory's door.

## 4. What stands, and what each state means

| Works | Mesh | Alive when (`IndustryFrame`) | Cold when |
|---|---|---|---|
| Watt engine (NRG-07) | `watt_engine` | `WattEngines > 0` | none at work, or strike |
| Puddling mill (MET-14) | `puddling_mill` | `Mills > 0` | none at work, or strike |
| Bessemer converter (MET-15) | `bessemer_converter` | `Converters > 0` | none at work, or strike |
| Generator house (NRG-08) | `generator_house` | `Generators > 0` | none at work, or strike |
| Gasworks (FIR-13) | `gasworks` | `Lit > 0` (the town's lamps are lit) | no lamps |
| Waterworks (MED-16) | `waterworks` | `Waterworks == 2` | 1 (standing, not working) |
| Polytechnic (LRN-15) | `polytechnic` | `Polytechnic == 2` | 1 |
| Museum (ART-11) | `museum` | `Museum == 2` | 1 |
| Terrace block (BLD-18) | `terrace_block` | always | — |
| Strike (`Strike == 1`) | the factory goes `factory_cold`; six `person_operative` and two `strike_placard` stand 0.3 outside its door | | |

## 5. Slice 1: what is built

- **Meshes** (18, `art_ind_works.gd`): the nine works in both states plus the terrace block and the strike placard. Photographed in `--scenario=industry-gallery` (`show_industry_gallery` in `LowPoly3DView.gd`; `--industry-only=engine,mill,converter,generator,gas,water,poly,museum,terrace,strike` filters the shots, each name takes `-side`/`-back` too).
- **Frame to renderer**: `Game.cs` adds the `IndustryFrame` readout to each own town (`indWatt`, `indMills`, `indConverters`, `indGenerators`, `indTeachers`, `indPollution`, `indUnrest`, `indStrike`, `indRail`, `indTelegraph`, `indCable`, `indLit`, `indSewer`, `indTerrace`, `indWaterworks`, `indPolytechnic`, `indMuseum`) and `industryActive`; `world_data.gd` exposes `industry_active` and `industry_settlement(s)`. The town's rebuild signature (`world_builder.gd`) now covers the Industry works and states, so a town redraws when one changes.
- **Placement** (`core_layout.gd`): the nine works and the terrace block as above; the strike scene at the factory.
- **Dev aids** (Debug only): `--dev-ind-works` puts all nine works, two terrace blocks and a factory with power on the biggest own town; `--dev-ind-works=strike` adds a strike. `--scenario=ind-town` photographs the town at three distances (`--chapter=industry --research-era=7 --start-minute=20 --viewer=0 --dev-ind-works --dev-disc-works`).

## 6. Slice 2: lines, smoke and haze (built 2026-12-02)

**Built:** `art_ind_land.gd` (`rail_seg`, `rail_cut`, `locomotive`, `wagon_coal`, `wagon_goods`, `tel_span`, `gas_lamp`), `watt_flywheel` split out of the engine house, the Industry kinds in `discovery_rig.gd` (a smoke column on every working works, the flywheel turning, `haze`, and `train`), and `M7WorldBuilder._industry_lines` (track, cut, train, poles, lamps). A town linked by rail shows track from outside the capital's built-up ground to short of its own, a train shuttling end to end while the line runs (`Rail == 2`), parked at the town end when standing idle (1), and halted short of a gap with torn rail ends and a red flag when cut (3). The telegraph's poles stand every half tile on the road's left with two wires sagging between; gas lamps stand on both sides for the last two tiles into a lit town; the haze is a patch of slow brown-grey clouds at the first works, thicker with the pollution reading and absent below 8. The line is the paved road's centre line when the town has one in full sight, and otherwise the straight run from the capital's tile. Dev: `--dev-ind-works` also links every own town (`=strike` cuts the lines) and sets the pollution to 70; `--scenario=ind-town` adds the wide, the line and the train shots; `--scenario=industry-gallery --industry-only=land` photographs the pieces.

**Not yet:** a night look for the lamps (they glow always), the KEY-8 Moment, the converter's flame flicker, the haze tuned against a real town (it is faint at game zoom), a rival's rail (the frame is own towns only), trains on a link to a coal camp (the sim draws the line to the capital only here). Original plan for the slice, kept for the record:

| Art | Frame data | Notes |
|---|---|---|
| **Railway** from a town to the capital, a locomotive and a few wagons shuttling when `Rail == 2`, a cold standing line when 1, a cut gap when 3 | `IndustryFrame.Rail`; the line's tiles are the same straight hex line as the paved road (`RoadTilesForView`), so no new sim data | rails replace the road's paving on that run, with sleepers; the engine gets a smoke point; a cut shows the broken rail and a flag |
| **Telegraph poles** along the road, wires between them; a station mark at each end | `IndustryFrame.Telegraph` (2 working) | poles every second tile, wires as thin poles; cable station at a harbor town for `Cable` |
| **Haze** | `IndustryFrame.Pollution` (0 to 100), already carried per town | a brown-grey translucent plume sized by the reading, only near industry; none at 0. The same fief overlay mechanism as the outbreak stain (`fief_overlay.gd`) or a soot-tint on the ground mesh |
| **Smoke rig** | works' smoke points (§2) | `industry_rig.gd` clones `discovery_rig.gd`: a column on every alive works, the flywheel and beam turning, the converter's flame flickering |
| **Gaslight** | `IndustryFrame.Lit` | lamp posts along the town's road at night, window glow already in the meshes; the KEY-8 night-lights Moment |
| **Steamship and coaling** | sea routes of the Discovery frame | a funnelled hull on the lanes once the realm holds SEA-14; a coaling heap at the quay for SEA-18 |
| **Terrace at the town edge** | `IndustryFrame.Terrace` and the sim's terrace-block count | already placed as an outer work; slice 2 may move it to the town edge once doc 44 (town layout) lands |

## 7. Slice 3: sea works, the Hall and the night Moment (built 2026-12-02)

**Built** (`art_ind_sea.gd`): `steamship` (black iron hull with a white band, a tall funnel with a civ band, two masts with fore-and-aft sails, deckhouse and bridge), `ironclad` (a low iron hull, an armoured casemate with gun ports, a ram, one funnel and a stub mast), `coaling_station`, `cable_station`, `coastal_battery`, and `great_exhibition_hall_1..4` (a glass-and-iron nave with a transept: plinth and column stubs; columns, ribs and a scaffold; half glazed; the whole hall glazed and lit, with flags).

**Wiring**
- **Steamships on the lanes:** `IronFrame.LookSteam` (65536, view only, set by SEA-14 in `FrameBuilder.Iron.cs`) turns a civilization's lane tokens from `caravel` into `steamship` (`LowPoly3DView._sync_ocean_lanes`; `M7WorldData.IRON_STEAM`). The 247 frame, source-rule and Iron tests pass with it.
- **Harbor works** (`world_builder.gd`, inside the harbor placement): the ironclad lies out on the axis beyond the galleon's berth (water only); the coaling station, cable station and battery stand on the shore at fixed offsets from the quay (land only, each only where `iron_works` holds it). A work whose spot is water or off-map is silently left out.
- **The Hall** (`core_layout.gd`): a whole-hex Wonder placed like the Renaissance Palace, stage 1 to 4 by build progress, masons on the site while it goes up.
- **The KEY-8 night Moment:** `Game.Notify.cs` calls `play_night_moment(9 s)` on the viewer's own `EraAdvanced` with `A == 8`; `LowPoly3DView` borrows the dev night look for those seconds (lamps, windows and furnaces glow) and restores the day. A capture that already holds the night is left alone.
- Dev: `--dev-ind-works` also gives the town the four sea works and the Hall and the viewer SEA-14; the harbor works need `--dev-harbor --dev-sea` (`--scenario=disc-harbor`). `--scenario=ind-night` and `--scenario=ind-moment` photograph the night look and the Moment; `--industry-only=sea,hall` photographs the gallery rows (the new rows sit at z 5.6 and 9.4: the camera cannot go further north).
- Capture tip: on a busy desktop the game window can stall after two frames when something covers it; run it with `--always-on-top --position 0,0`.

**Not done at slice 3** (all closed in §7a and §7b except the Hall and a steamship in a natural match): the converter's flicker, the sewer outfall, steamship funnel smoke, the battery and ironclad at a real harbor.

## 7a. Polish slice (built 2026-12-02)

- **A rival's chimneys and lamps.** The sim publishes one new public byte per town the viewer sees now, own or rival (`IndustryFrame.Chimneys`: one bit each for a working Watt engine, puddling mill, converter, generator house, and gaslight). It carries no counts, pollution, unrest or strike, and a remembered town (out of sight) gets none, so the privacy test that hides a rival's pollution and strikes still holds. `Game.cs` turns the bits into a working works, a lit town and a modest haze (pollution 30) for a town whose own readout is empty, so a rival's works smoke and glow instead of standing cold. A rival's rail and telegraph are still not shown. View-only: no sim state, hash or golden changes. Test: `Chimneys_and_lamps_carry_across_the_land_but_a_rivals_counts_and_pollution_do_not`.
- **Converter flame flicker.** The flame is its own mesh (`converter_flame`, based at `CONVERTER_SMOKE`); the rig scales it in height and width from three sine beats per works (seeded per works so two converters do not pulse together). The converter mesh itself is now only the tower, pit and gantry, hot or idle.
- **Haze.** Cloud opacity was 0.10 + 0.0028 per point of pollution (0.30 at 70, capped 0.38); it is now 0.16 + 0.0036 per point (0.41 at 70, capped 0.42), and the clouds are larger (0.75 quad, 0.9 spread). A first try at 0.2 + 0.0045 per point was too heavy. At pollution 70 the town carries a clear brown veil without hiding the ground.
- **Steamship funnel smoke.** `lane_overlay.gd` gives each steamship token (at most 8 at once) a soot emitter that follows its funnel top (`STEAM_SMOKE`) and trails behind in world space. The Industry gallery now also drives the rig (every working works smokes and spins, a haze patch stands over the first rows) and carries a steamship lane (`--industry-only=lane,flame,haze`).
- **Draw cost** (`--scenario=ind-cost`, forced town at zoom 7 / 4.2 / 15; draw calls, emitters): Industry match with `--dev-ind-works` 693 / 687 / 778 and 22-23 emitters; the same match without the forced works 642 / 626 / 766 and 11-12; a Discovery town with `--dev-disc-works` 662 / 678 / 763 and 16. Frame rate holds 60 at game zoom. The forced town is the worst case: nine works, three trains, haze, poles and lamps.

## 7b. Sewer outfall, real coast, natural match (built 2026-12-02)

- **Sewer outfall** (`sewer_outfall`, in `art_ind_works.gd`): a stone headwall set into an earth bank, a brick pipe mouth with a grating, a murky brown-grey stream over a stone sill into a pool, a stained patch under the pipe. It stands once for each `sewer_system` the sim holds (MED-12, Town or City). `core_layout.gd` `_outfall_site` takes the free outer tile nearest a river (else the lowest ground), steps toward the water and faces it; with no river near it faces downhill, and failing that away from the hearth. A tile centre that falls on the river itself is stepped back onto the bank (the first version stood in the water and was hidden), and the outfall is first in the works list so the big works cannot crowd it out of the outer ring. Seen in a forced town at the river's edge beside the railway and telegraph poles; small at game zoom but readable. It is static (the sim reads sewer as present or not, with no working state). Gallery row 5 shows it; `--dev-ind-works` grants it.
- **The sea works at a real coast.** The dev sea hack bent the terrain, so the ironclad, coaling station, cable station and coastal battery were only seen in the gallery. `--dev-ind-coast` now gives them (and a harbor) to a town that really stands on a coast; `--scenario=ind-coast` photographs it (four turns and a wide shot; `--focus-tile=N` photographs any tile instead). In the seed-20261101 match one of the viewer's own towns is on a coast. Seen there: the ironclad lies on the water beyond the quay, the coaling station (a bunker on a plinth with a derrick) and the cable station (a hut with a mast and drum) stand on the quay's ends, and the battery is an earth mound behind a parapet with gun ports facing the water. Nothing overlaps the quay; the territory border line drawn through the ironclad is the claim outline, not the ship.
- **Playtest script.** `playtest/industry-playtest.sh` rebuilds the pack and the game and starts Godot in Industry mode (`realm`, `look` or `web`); see the kit.
- **Natural match** (`--chapter=industry --autoplay-start --start-minute=N --seed=20261019`, no dev flags; `--scenario=ind-natural` prints a census and photographs the most industrial towns). The stock AI reaches KEY-7 near minute 137 and, on this seed, KEY-8 before minute 165, so a window of about 140 to 160 shows the age. At minute 150 (era 7, 26 settlements, about 4,000 people) it had researched Puddling and Rolling Mills but built no Industry works yet; at minute 158 the census read 2 Watt engines, 1 puddling mill, 0 converters, 0 generator houses, 6 lit towns, 9 towns on rail, 14 on the telegraph, 6 with terraces, no strikes and no sewers. Seen at game zoom in that realm: rail track beside the paved road (the road carries telegraph poles and wires), smoke and steam columns over working works, the Discovery factory and coke oven as before, and no ghost buildings (everything drawn matched a frame count). The 150 and 158 runs used the human seat's auto-fill research, which finished Electrification during the tour at minute 159 and ended the match, so the later shots sit under the end screen; capture earlier or switch auto-fill off. Not yet seen naturally: a converter, a generator house, a sewer outfall, the Great Exhibition Hall and a steamship, because the AI had not built them by minute 158. The `uniform_set is null` render errors are still printed (886 in this run) and still predate this art.

## 8. Acceptance

| # | Check | Result |
|---|---|---|
| A-1 | Every slice-1 mesh exists in both states and reads at game zoom | seen in the gallery and in `ind-town` (2026-12-02) |
| A-2 | A town shows exactly the works the sim holds; a strike idles the Industry works | `--dev-ind-works[=strike]` capture (2026-12-02) |
| A-6 | Rail, wire, lamps, smoke, flywheel and haze read in a forced town; a cut line shows its flag and halted train | seen in `ind-town` (2026-12-02) |
| A-7 | The wide zoom prints thousands of `uniform_set is null` render errors | **not ours**: the same run in a Discovery match with none of this art prints 924 of them; cause not investigated |
| A-3 | Earlier chapters render unchanged (no Industry mesh built, no call) | by construction (`ensure_industry` only runs when `industry_active`); to confirm with a Bronze and an Iron capture |
| A-4 | Draw cost with a full Industry town | measured (§7a): about +50 draw calls and +10 emitters over the same match without works, 60 fps at game zoom |
| A-8 | Sea works, the Hall (four stages), steamship and the night look read in the gallery; the coaling and cable stations stand at a quay; the Moment dims and restores the map | seen (2026-12-02); battery and ironclad at a real harbor seen 2026-12-02 (§7b) |
| A-5 | A natural Industry match shows the works as they are built (the dev aid forces them) | **seen in part** (§7b): rail, wire, smoke and the first engines and mill at minute 150 to 158 of an AI-played realm, no ghosts; converters, generators, sewers, the Hall and steamships not yet built by the AI by then |

## 9. Decisions

- **Rival towns:** `IndustryFrame` is the viewer's own towns only, plus the public `Chimneys` byte (§7a) for any town in sight. A rival's works draw from the Iron frame's structure counts and smoke when its chimney bit is set; its strikes, pollution and lines stay private. Revisit if the playtest wants a rival's strike visible (the sim would have to publish it).
- **Chimney smoke is the rig's job**, not the mesh's, as in doc 39.
