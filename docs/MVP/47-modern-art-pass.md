# 47: Modern (E8): the art pass

Status (2026-12-12): **the mesh, rig, gallery and world-layer assets for slices 0–4 are present; live match wiring is partial.** The art was ported from the owner's merged Modern art work into this E8 implementation worktree. Current live wiring places counted Modern works, positions wells only on known owned oil tiles and dams on visible river tiles, draws the viewer's capital-linked grid lines with night-only pulses on powered lines, connected highway surfaces and traffic, operational airfield routes, SEA-15 steel freighters, shared climate tint, contact-filtered Charter badges and pact pennants, visible fallout stains, viewer-filtered soft-claim halos, and recent launch trails/impacts from the viewer-filtered event stream. The Modern frame carries private operating flags for the viewer's works and transport links, a public radar tell plus eight coarse skyline cues for currently visible towns, and the visible flooded-land tiles; the map draws reservoir patches with one MultiMesh. Public skyline cues now drive generic active rival stations, refinery flare, skyscraper blocks, TER-13 suburbs over existing terrace blocks, airfield presence, broadcasting mast lights, reactor activity, lit-grid glow, and town rebuilds without revealing rival stocks or hidden operating details. Existing fixed-colour Modern sign meshes now appear over compatible visible structures, including the public skyline cues and owned bauxite pits; the rival enrichment sign is suppressed to preserve the site's private nuclear role. Owner launch sites show the four Orbital Launch construction stages, completed Wonders are visible to rivals, and the private WAR-19 office appears only in the owner's town. The earlier Debug build and `modern-world` capture completed eight screenshots after fixing the Modern skyline instance calls and outer-layout fallback list; current-worktree GDScript import/render verification remains open because no Godot CLI is available. Full fit, performance and integration review remain open. This doc is the "later art doc" that [42 §10](42-modern-age.md) promised: what to draw, in what order, what the sim must tell the renderer, and how we know it is done.

Sources: [42](42-modern-age.md) (§3 inventory, §5 mechanisms, §8.4 Charters, §10 what the player sees, §11 work packages), [43 §6.5](43-information-age.md) (the nuclear rules the strike art must follow), [46](46-industry-art-pass.md) (the E7 pass this one copies: kit layout, rig, frame plumbing, gallery, dev flags, acceptance), [39](39-discovery-art-pass.md) (the rules it inherits), [08 §3 and §13](08-ui-and-world-display.md) (era look, night, overlays, the world zoom Z4), [31a](31a-staged-core-and-building-budget.md) (where buildings may stand), [44](44-town-layout-pass.md) and [45](45-building-succession.md) (the two passes that wait for the last era), and the kit in `game/Renderer/LowPoly3D/Scripts/art_*.gd`.

## 0. In plain words

Industry was read from chimneys and rails. **Modern is read from the grid, the road and the sky**: a power station with pylons marching across the hills, an oil derrick and a refinery with a flare, trucks and cars streaming along a highway, tall towers in the middle of a lit city, an airfield with aircraft crossing the map, a dam holding back a lake, a white reactor dome, a broadcast mast, a launch pad. At night the cities glow and the power lines pulse.

Modern also has things Industry never had to draw:

- **Things that cover the whole world, not one town**: the soft-claim halo over rival tiles, the climate gauge, a Charter badge on every civilization's banner, a bloc's shared mark.
- **Things that must be seen but must not give anything away**: a rival's skyline shows, its warhead count does not.
- **One moment that has to land**: a nuclear strike (a flash, a crater, fallout that fades over years), and the Charter choice (a full-screen Moment the whole endgame hangs on).

Most E8 projects are numbers on a card. Only the ones in §1 get a picture.

Rules (the five of [39](39-discovery-art-pass.md) and [46](46-industry-art-pass.md), plus two new ones):

1. **Draw only what the sim holds.** A power station stands only where the sim says one exists; a pylon line only where a grid link exists; an aircraft only where a route is flown.
2. **Show idle.** A station with no fuel, a refinery with no crude, an airfield with no fuel: same mesh, light and smoke taken out. The red-flag cue of the cut rail line is reused for a cut grid link.
3. **Stay inside the building budget of 31a.** Modern adds many works (§3); most must **replace** an older mesh (the "best tier only" rule), not add to it.
4. **Honest sight.** A rival's works draw only where the viewer has seen the town; what is private stays private (§8).
5. **Modern is inert elsewhere.** Earlier chapters render byte-identically. The Modern meshes are built on first use (`ensure_modern`) and no other chapter calls them. Modern contains Industry, so the Industry art runs in a Modern match unchanged except where §3 says a Modern mesh supersedes it.
6. **The bomb is never decoration.** A flash, crater or fallout draws only from a strike the sim resolved, or from the sim's fallout array. No ambient mushroom clouds, no "test" art in a normal match.
7. **The world layer is quiet.** Halo, gauge and Charter badges must read at Z4 and vanish into the background at game zoom. They are information, not scenery.

## 1. Scope and priority

The P0 list is the one [42 §10](42-modern-age.md) named: power station and pylons, oil well and refinery, motor traffic on a highway, airfield and aircraft, skyscraper block, dam, reactor dome, broadcast mast, launch pad, soft-claim halo, climate gauge, the Charter Moment. This doc keeps all of them at P0 and adds the strike (it is an E8 mechanic, [42 §5.8a](42-modern-age.md)).

| Tier | Items | Slice |
|---|---|---|
| **P0** | power station (coal, oil), pylon line with night pulse, oil well, refinery with flare, highway with car and truck traffic, dam with reservoir | 1 |
| **P0** | skyscraper block, suburb ring, airfield, aircraft arcs on air routes, broadcast mast and studio, night city glow | 2 |
| **P0** | reactor dome, launch pad (Orbital Launch Wonder, four stages), soft-claim halo, climate gauge, Charter badge, the Charter Moment | 3 |
| **P0** | nuclear strike (launch trail, flash, crater), fallout stain that fades | 3 |
| **P1** | assembly hall (supersedes the Discovery factory), research laboratory, open pit mine, fertilizer works, cold store, hospital, aluminium works, electric arc furnace, steel hull ship | 2 |
| **P1** | enrichment works, radar mast, trench line, tank and bomber figures, bloc mark, intelligence office, emission-control scrubbers on stacks | 3 |
| **P1** | tractor and truck figures, researcher and operator figures, KEY-9 night Moment | 2, 3 |
| **P2** | suit and overall variants, billboard and cinema marquee, satellite dish, aquaculture pens, rocket on the pad, rival Charter pip on a remembered town, plywood and plastics yard props | 4 |
| **Card only** | most E8 projects: NRG-09 numbers, CER-13, STN-14, MED-13/14 (a hospital is the only cue), SOC-14, GOV-14, TRD-13/14, TER-14, BEL-14, INQ-14/15, NUM-13, LRN-11, DIP-12 (assembly is a card and a Chronicle line), DIP-13 treaty text, MEC-13 computer (it is the lab's rig), FOD-13, HUS-13, HNT-14 (pens at P2 only), WOD-12/13, FIB-14 | none |
| **Not E8** | uplinks, satellites, data-link arcs, sabotage marks, the Apex uplink alert: all E9 ([43](43-information-age.md)). E8 draws none, but leaves the world-layer hooks (§7) so E9 adds to them | none |

## 2. Kit conventions

- One script per family, `game/Renderer/LowPoly3D/Scripts/art_mod_<family>.gd`, `extends RefCounted`, `static func build(kit) -> void` filling `kit.meshes[...]`. Registered in `mesh_kit.gd` as `MODERN_PASSES` and built on first use by `ensure_modern()` (also called by `get_mesh` when a name is missing), the same pattern as `INDUSTRY_PASSES`.
  - `art_mod_power.gd`: power station, pylon, grid substation, dam, reactor dome, enrichment works, scrubbers, electric arc furnace, aluminium works.
  - `art_mod_oil.gd`: oil well, refinery, flare, tank farm, open pit, fertilizer works.
  - `art_mod_city.gd`: skyscraper blocks, suburb, assembly hall, laboratory, hospital, cold store, studio, mast.
  - `art_mod_land.gd`: highway pieces, overpass, reservoir water, pit scar, fallout stain, crater, trench line.
  - `art_mod_air.gd`: aircraft token, bomber, airfield and its tower, launch pad stages, rocket, radar mast.
  - `art_mod_war.gd`: tank, trench pieces, strike trail and flash pieces.
  - `art_mod_people.gd`: researcher, operator, driver, pilot, tank crew, suit and overall variants.
  - `art_mod_marks.gd`: Charter badges (3), bloc mark, halo tile, gauge glyphs, lane tokens (truck, car, aircraft).
- Units, facing and colour tags as [39 §2](39-discovery-art-pass.md): **1.0 = one tile column, an adult about 0.1 tall, buildings face +Z.** New palette entries only: **CONCRETE** (cool pale grey), **ASPHALT** (near-black road), **GLASS_BLUE** (curtain wall, emissive when lit), **ALUMINIUM** (bright cool metal), **REACTOR_WHITE** (the dome), **FLARE** (a refinery's flame), **STEAM_WHITE** (cooling plumes), **FALLOUT** (a dull ochre-grey stain).
- **Every working works comes as `<name>` and `<name>_idle`**, as in 46. The skyscraper, suburb and pylon have one state; the dam is always standing and shows its spillway only when running.
- **Smoke, steam and flame points** per works (`STATION_SMOKE`, `COOLING_STEAM`, `FLARE_POINT`, `REFINERY_SMOKE`), in the mesh's own frame, for the rig.
- **Era type sign** ([39 §2](39-discovery-art-pass.md)): each Modern structure carries one small glyph so a mixed skyline stays legible at zoom: bolt (power), drop (oil), tower (skyscraper), wing (airfield), wave (mast and studio), atom (reactor and enrichment), arrow-up (launch), flask (laboratory), cross (hospital).
- **Instanced traffic.** Cars, trucks and aircraft are drawn with `MultiMesh` (as the lane overlay does for ships), not one node each. This is the one place Modern could blow the draw budget (§10).
- Dev gallery `--scenario=modern-gallery` with `--modern-only=` filtering, one capture per mesh and per state, light and night, rows kept inside the camera's northern limit as in [46 §7](46-industry-art-pass.md).

## 3. Placement and the building budget

E8 adds more works than any age. A town that gets all of them cannot stand them all on its ring-2 outer tiles ([31a](31a-staged-core-and-building-budget.md)); the Industry works already compete for those tiles. Three rules keep it inside the budget:

1. **Best tier only (the supersede table).** A Modern mesh replaces the older one it grows out of; the older mesh is not drawn once the newer one is.

| Modern work | Replaces (drawn instead of) | Notes |
|---|---|---|
| Power station | Generator house (E7) | the generator house is drawn only until a station stands |
| Assembly hall | Discovery factory | the factory chimney is the same site; the hall is long and low with a roof of sawtooth lights |
| Skyscraper block | the central district's highest civic roofline | the district keeps its footprint, the towers rise inside it; 1 tower, then 2, then 3 with the sim's count |
| Suburb ring | Terrace blocks (E7) | terraces are drawn only where no suburb exists; both are housing-cap steps, not new people |
| Highway | Paved road (Iron) and railway bed on the same line | the rail stays visible beside it (a highway never removes a rail) |
| Laboratory | Polytechnic (E7) | same Learning hex, taller; the polytechnic is not drawn once a lab stands |
| Hospital | Waterworks plaque only | stands in the Learning hex beside the lab; small |

2. **Tile-bound works go where their tile is, not in the ring.** Oil well (on the seen oil tile, [art_deposits.gd](../../game/Renderer/LowPoly3D/Scripts/art_deposits.gd) already draws the seep and stays under it), open pit (on the mined tile), dam (a river tile with a gorge, `[Near: River]`), launch pad (see 3). They count against the town as one outer work each, never twice.
3. **Whole-hex newcomers are few:** the Orbital Launch Wonder (own hex, far ring, four stages, like the Great Exhibition Hall), the airfield (a flat tile in ring 2 to 3: a long runway needs its own hex, one per realm per sim count), and the reactor (ring 2, away from the hearth: downwind and, by the sim's meltdown risk, never beside the Heart).

Everything else is outer or small and shares candidates with the Discovery and Industry works through `_fief_outer_site`, a town that runs out dropping the work as before. **Docs [44](44-town-layout-pass.md) and [45](45-building-succession.md) wait for the last era**; E8 uses today's placement and the supersede table above, and records in each slice report which spots would move when those passes land.

| Work | Size | Stands |
|---|---|---|
| Power station | outer | ring 2, downwind, beside a coal heap (coal) or a tank (oil); pylons run from it to each linked town |
| Oil well | tile | on the seen oil tile the town works; one per sim well, in a cluster of up to three |
| Refinery | outer | outer ring, downwind, tank farm beside it; flare on its own tall stack |
| Dam | tile | on the river tile the sim chose; reservoir water over the flooded tiles |
| Reactor | outer | ring 2 to 3, away from the hearth; a security fence ring |
| Enrichment works | outer | ring 2 to 3; looks like a plain long hall to rivals (§8) |
| Airfield | whole | a flat tile in ring 2 to 3; runway, tower, hangar, aircraft parked |
| Studio and mast | small / outer | studio in the Market district; mast on the highest outer tile |
| Laboratory | small | the Learning hex (replaces the polytechnic) |
| Launch pad | whole | the Wonder hex, far ring, away from towns |

## 4. Buildings (specs)

Scales and footprints are (P), as in 39. Each entry gives silhouette, parts, states and reuse.

### 4.1 Power station (NRG-09, P0)
- **Silhouette:** a long **turbine hall** with two tall **cooling or smoke stacks** and a **pylon line** leaving the yard. Coal version: stacks plus a coal heap and conveyor; oil version: a tank beside it.
- **Parts:** hall (CONCRETE, a row of tall windows), 2 stacks (the coal one banded), a switchyard (gantry, three transformer boxes), the first pylon, a fuel heap or tank. A small bolt glyph.
- **Reuse:** the generator house's yard and pylon are the seed; the pylon is shared with §5.1.
- **Animation:** steam from the stack top and a pulse of light travelling along the pylon line at night while the station has fuel and crew.
- **States:** site, **working**, **idle** (no fuel or no crew: no steam, dark windows, no pulse). Hydro and reactor stations use their own meshes (§4.3, §4.4).
- **Footprint (P):** radius 0.2, height 0.34.

### 4.2 Oil well and refinery (MIN-13, NRG-10, P0)
- **Oil well:** a short **pumpjack** (a rocking beam on a frame, with a counterweight) on a stained patch, a tank beside it; up to three in a cluster. The beam rocks while the sim has a working well.
- **Refinery:** a cluster of **tall slim columns**, a tank farm of round roofs, a pipe rack, and a **flare stack** whose flame flickers (as the converter flame of [46 §7a](46-industry-art-pass.md)). The refinery's smoke is thin and grey.
- **States:** well **working** / **idle** (beam stopped, no stain growth); refinery **working** (flare lit, pipes warm) / **idle** (flare out, columns dark).
- **Reuse:** the oil pool already exists in `art_deposits.gd`; the well stands on it. The converter flame mesh is cloned for the flare.
- **Footprint (P):** well radius 0.08, refinery 0.22, height 0.3.

### 4.3 Dam and reservoir (NRG-11, P0)
- **Silhouette:** a **curved concrete wall** across a river gorge with a spillway, a small powerhouse at its foot, and a **lake** behind it over the flooded tiles.
- **Parts:** dam wall (CONCRETE, a gentle arc), spillway gates (open when running), powerhouse, pylon, reservoir water (a flat blue mesh on the drowned tiles, its edge soft).
- **Reuse:** the river-crossing mesh code gives the gorge; the reservoir reuses the lake water shader.
- **States:** always standing; **running** (spillway showing white water, pulse on the line) vs **dry** (no flow: a low lake, a shut spillway). Fields flooded by the reservoir are removed by the sim, so the view only draws water over tiles the sim says are lake.
- **Footprint (P):** the wall spans one tile edge; height 0.2.

### 4.4 Reactor (NRG-12, P0)
- **Silhouette:** a **white dome** on a squat base with a taller **vent stack**, two cooling towers on the larger sites, a security fence.
- **Parts:** dome (REACTOR_WHITE), turbine hall, fence ring with a gate, a faint steam plume. A bolt-and-atom glyph.
- **States:** **working** (steam plume, window glow), **idle** (shut: no plume). **Meltdown** (the sim's seeded roll, [42 §5.1](42-modern-age.md)): the dome greys, a dark stain and the fallout stain spread over the poisoned tiles, the pad stands abandoned. The stain draws from the sim's fallout array (§6).
- **Footprint (P):** radius 0.2, height 0.32.

### 4.5 Skyscraper block, suburb and highway (BLD-15, TER-13, TRN-14, P0)
- **Skyscraper block (the city centre):** one, two or three **glass-and-concrete towers** of different heights rising in the central district, GLASS_BLUE curtain walls that glow at night, a flat roof with a mast. The height steps follow the sim's count of towers (1, 2, 3).
- **Suburb ring:** a ring of **low detached houses with garages and short curved streets** at the town edge, a driveway grid, a few trees; replaces terraces where it stands. It is a housing-cap step ([42 §4](42-modern-age.md)), so the number of house meshes follows the sim count, not a free multiplier.
- **Highway:** a **wide asphalt road** with a centre line and shoulders, paved over the same line the Iron road and the railway take (`RoadTilesForView`), an overpass where it crosses a river or the railway, and streams of **cars and trucks** (MultiMesh, six to twelve per link) while the town has fuel. Idle (no fuel): the road is bare. A highway slowed by a cut grid or oil shortage shows fewer vehicles, never zero unless the sim has none.
- **Reuse:** road ribbons from `art_roads.gd`; the rail draw code for the rail bed beside it.
- **Footprint (P):** skyscraper radius 0.12 with height 0.5; suburb a ring; highway a ribbon 0.12 wide.

### 4.6 Airfield and aircraft (TRN-15, P0)
- **Silhouette:** a **long runway** with a control tower, a hangar and a windsock, two aircraft parked.
- **Parts:** runway (ASPHALT with dashes), tower (CONCRETE and glass cab), hangar (arch roof), windsock, 2 aircraft pieces. A wing glyph.
- **Aircraft token:** a single swept-wing airliner mesh (and a bomber variant for P1, §4.12) on a **high arc** between airfields along the air route, rising and landing at the ends, drawn like a ship lane token but above the map (the `lane_overlay.gd` path with a new `air` kind). Tokens appear only on routes the sim flies (an airfield with fuel and a linked destination).
- **States:** **working** (aircraft taxi and take off, windsock moving), **idle** (no fuel: aircraft parked, no motion).
- **Footprint (P):** the airfield is a whole hex.

### 4.7 Broadcast mast, studio, laboratory (COM-14/15, ART-12, LRN-12, P0/P1)
- **Mast:** a tall **lattice tower** with a red-light cap and a pair of dishes; stands on the highest outer tile. At night the red light blinks; a faint rising ring pulses while broadcasting. Idle: dark.
- **Studio:** a **windowless shed with a marquee**, a small mast and a billboard; in the Market district. It is the building the sim counts when ART-12/13 project the soft claim (§5.3).
- **Laboratory:** a tall **glass-fronted slab** with a rooftop array and two researchers (`person_researcher`) visible while staffed; replaces the polytechnic. Idle: dark windows, no figures.
- **Footprints (P):** mast radius 0.06 and height 0.45; studio 0.1; lab 0.14.

### 4.8 Launch pad (WAY-15 Orbital Launch, P0, Wonder)
- **Silhouette:** a **gantry tower** beside a **rocket**, on a concrete pad with a blast trench, tank spheres and a control bunker.
- **Four stages** (like the Great Exhibition Hall): 1 a levelled pad and blast trench; 2 the gantry and tank spheres; 3 the rocket arrives on its transporter; 4 the finished pad with the rocket upright and flags. Masons and engineers on the site while it goes up.
- **Own hex far from towns.** A launch itself (a flash, a rising trail) is **P2** and only for the owner's own pad; rivals' launches are not drawn (§8).
- **Footprint (P):** a whole hex; rocket height 0.55.

### 4.9 Assembly hall, open pit, fertilizer works, cold store, hospital (P1)
- **Assembly hall:** a long, low hall with a sawtooth roof and a conveyor shed, replacing the Discovery factory; working shows a roof light and a freight truck at the door. Strike (E7) idles it as before.
- **Open pit:** a **terraced spiral scar** in the ground with a haul road and a truck, on the mined tile; a rim of spoil. Idle: no truck.
- **Fertilizer works:** white silos and a pipe bank with a faint pale plume.
- **Cold store:** a plain windowless block with a rooftop condenser and a refrigerated truck.
- **Hospital:** a white block with a cross glyph and an ambulance bay.
- **Aluminium works and electric arc furnace:** a long pot-room shed with a bright vent and a furnace dome; both reuse the converter's glow pieces.
- **Footprints (P):** 0.14 to 0.2.

### 4.10 Enrichment works (WAR-16, P1) and warheads
- **Enrichment works:** a long, plain hall with two ventilation stacks and a fenced yard, a bolt-and-atom glyph, **no sign of warheads**. It looks like a power works because the viewer cannot tell from outside ([42 §5.8a](42-modern-age.md): warhead counts are hidden except through WAR-19 or a treaty).
- **Own towns only** show a closed hangar and a warhead trailer in the yard when the sim holds one; rivals show the plain hall. Warhead art never leaks a count.
- **States:** working (vent plume), idle (no plume). **Footprint (P):** radius 0.14.

### 4.11 Radar mast and trench line (DEF-13, DEF-12, P1)
- **Radar:** a small tower with a **rotating dish**, a hut and fence; on the frontier side of a town that holds DEF-13. The dish turns while staffed. It is a tell of air defence, so rivals see it too.
- **Trench line:** a zig-zag **earth trench** with a wire coil and sandbags along a front-line tile edge, drawn only where the sim marks a front line for a settlement at war with DEF-12 held. Reuses `skirmish_rig.gd`'s front markers.
- **Footprint (P):** radius 0.06 (radar); the trench is a ribbon.

### 4.12 War figures (WAR-15, P1)
- **Tank:** a low hull with a turret, tracks and the civ band; small groups on a mechanized levy.
- **Bomber:** the aircraft token with a darker hull and a civ band; drawn on a strike run or a raid (§5.4).
- **Researcher, operator, driver and pilot figures:** overall and suit variants on the existing adult kit; the researcher's lab coat is the marker of a staffed lab.

## 5. Flows, the sky and the world layer

### 5.1 Power lines
A grid link is a **line of pylons** from a station to each linked town, wires between, a pulse of light along the wires at night while the line carries power. The line follows the same straight hex line as the rail and highway; where it would cross a town it ends at the substation (a small fenced yard) at the town edge. A cut link ([42 §5.1](42-modern-age.md): grids can be cut by war or sabotage) shows a gap with torn wires and the same red flag as the E7 cut rail. Loss is a number on the card, not a visual.

### 5.2 Traffic and air routes
Highways carry MultiMesh car and truck tokens (§4.5); an air route carries an aircraft arc at altitude (§4.6). Both come from sim state (a linked highway with fuel; an airfield with a destination), never from decoration. At the world zoom a highway thickens into a line and air routes into fine arcs ([08 §3](08-ui-and-world-display.md)).

### 5.3 Soft-claim halo (ART-12/13, P0)
A faint **dotted halo** in the projecting civilization's colour over **rival tiles** within range of a staffed studio or station ([08](08-ui-and-world-display.md) overlays). It is an overlay (`soft_claim_overlay.gd`, a clone of `fief_overlay.gd`): the halo's strength follows the sim's pressure on that tile, and it **never changes tile ownership drawing** because the sim says soft claim never flips a tile ([42 §5.6, D8](42-modern-age.md)). Visible to the projecting civ on all tiles in range, to the target on its own tiles, and to others only where they see both.

### 5.4 Night and the grid
The cosmetic night ([08 §3.1](08-ui-and-world-display.md)) is where E8 shines: **city glow** at Z3 to Z4 (a warm bloom over towns with a skyscraper, suburb or lit grid link), **power-line pulses**, aircraft nav lights, blinking mast lights, refinery flare. The glow is a view-only overlay driven by the same frame bits as the works. The KEY-9 Moment ([46 §7](46-industry-art-pass.md)'s KEY-8 night Moment, cloned): `Game.Notify.cs` calls `play_night_moment(9 s)` on the viewer's own `EraAdvanced` with `A == 9`.

### 5.5 Strike and fallout (WAR-16, P0)
The **only** place the bomb is drawn, and only from a resolved sim strike ([42 §5.8a](42-modern-age.md), [43 §6.5](43-information-age.md)):
- **Launch (public at once):** a bright **launch trail** from a bomber or a rocket pad, visible to anyone who sees the launcher or the target, so the target can answer in the same season. Short, readable, no gore.
- **Impact:** a one-second **white flash** over the town, then a **dark crater** at the town centre. Everything within 1 tile is destroyed by the sim, so the standing meshes disappear through the normal rebuild (a ruin stain replaces them); the view does not delete anything itself.
- **Fallout (2 tiles, fades 5% a year):** a dull ochre-grey **stain** over the fallout tiles, its opacity following the sim's fallout level, so it visibly fades over years. A small hazard glyph on the town's banner. No founding or claiming shows as the "no-go" outline on those tiles above 50.
- **Reactor meltdown** uses the same stain, smaller, with no flash.
- Tone: the strike is stark and brief, not spectacular. The art serves the Legacy and coalition consequences, which are on the Chronicle and the cards.

### 5.6 Climate gauge (P0)
A **world-level gauge** at Z4, a thin vertical bar in the HUD corner (Z4 of [08 §3](08-ui-and-world-display.md)): it shows OFF until the first KEY-8, then fills from the sim's shared climate-stress value. Drought and flood odds scale continuously from the first positive stress, so the gauge does not show a separate event-threshold tick. The map also carries a **subtle world-tint** (a slight haze and warmer sky) as stress rises, capped so the map stays readable. Seeded climate events reuse the existing drought and flood art; this doc adds none. E9 adds the mitigation art.

### 5.7 Charter badge and the Charter Moment (GOV-17, P0)
- **Badge:** three emblems in `art_mod_marks.gd`, one per Charter (Concord: two interlocked rings with an olive sprig; Ascendancy: an upright shield with a lightning bar; Renown: a laurel around a lens-and-wave), drawn as a small pip on each civilization's banner and on its towns' name plates once chosen. Public from contact ([42 §8.4](42-modern-age.md)), never reversed, so a remembered town keeps its pip.
- **The Moment:** a modal overlay (the `UiSkin`, [34](34-era-ui-skins.md)) with the three Charters **side by side**, each with its emblem, what it makes easier, what it costs, the rival reaction and its nuclear price in plain words. The Council's current Leaning recommendation is marked on its card, and the line below explains that the Council chooses if the player leaves it open. The modal cannot be dismissed without a choice. After an untouched human choice window, a full-screen seal announces the Council's pick, then the camera pans to the capital and briefly lifts that Charter badge.
- **Bloc mark:** a pact (DIP-16) shows as a shared **small pennant** on member towns' banners and a thin common-colour ring on the Z4 contact lines.

## 6. What the sim must tell the renderer

E8 needs a `ModernFrame` (WP-E8-13), shaped like `IndustryFrame`: inactive outside Modern, per-town arrays aligned with the settlement block and filled for the viewer's own towns, a **public skyline byte** for any town the viewer sees, and a civilization and world block.

| Field | Meaning | Visibility |
|---|---|---|
| `Grid[town]` | 0 none, 1 standing but idle (no fuel or crew), 2 working, 3 cut (the town's link to the power source) | own towns |
| `PowerKind[town]` | which station stands: 1 coal, 2 oil, 3 hydro, 4 reactor | own towns |
| `Station`, `Refinery`, `Wells`, `Dam`, `Reactor`, `Enrichment`, `Airfield`, `Studio`, `Mast`, `Lab`, `Hospital`, `Radar`, `Trench` | 0 none, 1 standing but not working, 2 working; wells and towers as counts | own towns |
| `Highway[town]`, `Suburb[town]`, `Towers[town]` | 0 none to 3 (the count of towers; suburbs and highways 0, 1, 2 working) | own towns |
| `Skyline[town]` (public byte) | one bit each: station working, refinery flare, skyscraper, airfield, mast, reactor, lit grid, and TER-13 suburb presence. No counts, no fuel, no warheads | any town in sight |
| `Charter[civ]`, `Bloc[civ]` | 0 none, 1 Concord, 2 Ascendancy, 3 Renown; the pact id | every civ in contact (public) |
| `ClimateActive`, `ClimateStress` | whether shared effects have activated at the first KEY-8; stress from 0 to 100 | public, whole world |
| `Fallout[tile]` | per tile level, 0 to 100 (reactor meltdowns and strikes) | tiles in sight |
| `Reservoir[tile]` | flooded land tile occupied by a Modern reservoir | tiles in sight |
| `Strike` list | this season's launches and impacts (launcher tile, target town, kind), one entry each | anyone who sees the launcher or the target |
| `SoftClaim[tile]` | pressure and the projecting civ, for rival tiles in range | the projector and the target; others where both are seen |
| `LaunchPad` | stage 1 to 4 of the Wonder and, for the owner's own pad, a launch flag | own pad; the finished pad is public |

Warhead counts, enrichment output, intelligence results and uplink progress are **never** published through the public skyline byte. View-only: no sim state, hash or golden changes; `ModernRivalPrivacyViewTests.Visible_rival_airfield_uses_public_skyline_while_private_stocks_and_operations_stay_hidden` proves a visible, operational rival airfield keeps its public skyline cue while its private operating flags, fuel/oil/grid/electronics stores and warheads stay out of the viewer's town data. The test also checks the viewer's civilization warhead fields remain unknown without WAR-19 or a treaty.

The current renderer payload carries `ModernFrame.SettlementOperatingFlags`: bits 1, 2, 4, 8, 16, 32, 64, 128, 256, 512 and 1024 mean working station, refined-fuel station, hydro dam, oil well, refinery, reactor, airfield, studio, lab, enrichment works and radar, respectively. The private work bits are filled for the viewer's live towns; radar is also sent for currently visible towns. `SettlementSkylineFlags` is a separate public byte, sent only for own live towns and currently visible towns: bits 1, 2, 4, 8, 16, 32 and 64 mean working station, refinery flare, skyscraper, airfield, broadcasting mast, reactor and lit grid. It contains no counts, stocks, fuel type, grid links or idle-state details.

`Game.cs` copies the readout onto each own town and the public byte onto every seen town; `world_data.gd` exposes `modern_active` and `modern_settlement(s)`; the town rebuild signature in `world_builder.gd` covers the Modern works and states so a town redraws when one changes.

## 7. Rigs and overlays

- `modern_rig.gd` animates working Modern stations, refinery smoke and flare, pumpjacks, radar dishes, broadcast masts, reactor plumes, city glow, highway traffic, air routes and the owner's rocket launch. Idle works remain still; motion follows the simulation render clock.
- The Modern route data feeds car and truck MultiMeshes on highways and aircraft along operational air routes; density and counts are capped (§10).
- `world_layer.gd` draws the climate tint, Charter pips, bloc pennants, soft-claim halos, fallout and strikes, plus visible reservoir water. The place where E9's uplinks, data arcs and alerts will join.
- Night: `play_night_moment` and the dev night look gain the Modern lights (§5.4).

## 8. Honest sight and secrets

| What | Rival towns | Own towns |
|---|---|---|
| Power station, refinery flare, skyscraper, airfield, mast, reactor, lit grid | drawn from the `Skyline` bit when the viewer sees the town | drawn from counts and states |
| Grid link, highways, fuel stock, pollution, idle states | not shown (private) | shown |
| Enrichment works | a plain hall, no vents, no yard cue | working or idle with a warhead trailer when the sim holds one |
| Warhead count and strike plans | never | never (cards show own warhead count, not the art) |
| A launch (flash, trail) and a strike's impact | shown to anyone who sees the launcher or the target | same |
| Fallout and meltdown stain | drawn on any seen tile | same |
| Charter badge and bloc pennant | public from contact | public |
| Soft-claim halo | where the viewer sees both civs, else not | always |
| Rival launch pad | the finished Wonder is public; a launch is not drawn | drawn for the owner |

## 9. Order of work

Art was built alongside the simulation in the original slice order ([42 §11](42-modern-age.md)); live Modern frame wiring is summarized in §9g. Visual capture and real-match verification remain open where noted below.

| Slice | Contents | Depends on | Size |
|---|---|---|---|
| **0 Gallery and kit** (**built 2026-12-03**, §9a) | `ensure_modern`, `MODERN_PASSES`, the palette entries, the type-sign glyphs, `modern-gallery` scenario with filtering, a draw-cost baseline | nothing | S |
| **1 Grid, oil and road** (meshes, rig and gallery **built 2026-12-03**, §9b; core wiring now live) | power station, pylon line, oil well, refinery with flare, highway and traffic, dam and reservoir; `modern_rig.gd`; supersede table (generator house and station); `Grid`, `PowerKind`, `Highway` and `Skyline` fields | WP-E8-4/5/6; live integration in `world_builder.gd` | L |
| **2 City, air and voice** (**assets built 2026-12-03**, §9c and §9d; town wiring partial, assembly-hall replacement now live) | skyscraper block and public skyline cues, suburb, assembly hall, laboratory, hospital, airfield and aircraft arcs, mast and studio, night city glow, KEY-9 night Moment | slice 1; WP-E8-7/8/9 | L |
| **3 World, war and the Charter** (**assets built 2026-12-03**, §9e; live wiring in §9g) | reactor, launch pad (four stages), enrichment works, radar, trench line, tank and bomber, strike and fallout, soft-claim halo, climate gauge, Charter badge, bloc pennant, the Charter Moment | slice 2; WP-E8-10/11/11a | L |
| **4 Polish** (**built 2026-12-03**, §9f) | flare flicker and pumpjack tuning, suit and overall variants, billboard and marquee, satellite dish, aquaculture pens, rocket on the pad, rival Charter pip on a remembered town, real-match checks | slices 1 to 3; WP-E8-13/14 | M |

Dev aids follow E7 (Debug only): `--dev-modern-works` puts Modern works on the largest own town (`=strike` shows a strike and fallout), `--modern-night` holds the cosmetic night look during `mod-town` or `modern-gallery`, `--modern-focus` focuses the strongest visible Modern skyline during `mod-town`, and `--modern-focus-rival` focuses the strongest visible rival skyline. Other scenarios are `modern-gallery`, `mod-town`, `mod-town-cost` (matched live-town draw and emitter counts), `mod-strike`, `mod-charter` (the Moment), `mod-world` (the world layer at Z4), and `mod-cost` (gallery draw calls and emitters); `--dev-mod-coast` is for the dam-or-harbor checks. The strike scenario is Debug only and is never reachable in a normal build.

## 9a. Slice 0: what is built (2026-12-03)

Branch `codex/e8-art` (worktree `civsim-e8-art`, from `main` at `0e1cb96`, which carries the whole E7 art kit). Game-side files only; no simulation, content or golden change.

- **`MODERN_PASSES` and `ensure_modern()`** in `mesh_kit.gd`, the same pattern as `INDUSTRY_PASSES`: the Modern meshes are built on first use, `get_mesh` builds them when a name is missing, and nothing else calls them, so no earlier chapter (Industry included) pays for them.
- **`art_mod_palette.gd`** (builds nothing): CONCRETE (+ LIGHT, DARK), ASPHALT (+ LINE), GLASS_BLUE, GLASS_LIT, ALUMINIUM (+ DARK), REACTOR_WHITE, FLARE (+ HOT), STEAM_WHITE, FALLOUT (+ DARK), SIGN_PLATE, SIGN_FACE. Later families read it as `P.CONCRETE` after `const P := preload(...)`.
- **`art_mod_marks.gd`**: the nine era type signs, each a dark round plate with a pale glyph: `mod_sign_bolt` (power), `_drop` (oil), `_tower` (skyscraper and suburb), `_wing` (airfield), `_wave` (broadcast), `_atom` (reactor and enrichment), `_arrow` (launch pad), `_flask` (laboratory), `_cross` (hospital). Plates stand in the XY plane facing +Z, about 0.06 across. They are not wired to anything: a sign is drawn by a works' placement in slice 1 onward.
- **`show_modern_gallery()`** in `LowPoly3DView.gd` and the **`modern-gallery`** scenario in `Game.Scenarios.cs` (`--scenario=modern-gallery --modern-only=signs,sign-bolt,scale` filters the shots by name prefix, as `--industry-only=` does): row z 2.4 is the nine signs, enlarged; row z -0.6 is a generator house and a terrace block (the two Industry works Modern replaces, §3), two adults for height, and three signs at the size they take over a building. Later slices append their rows to `rows` and their shots to the scenario.
- **`mod-cost`** is a second label for the `ind-cost` counters scenario (§10); the Modern budget is measured against the Industry baseline below until a Modern town exists to measure.
- Capture command (a worktree needs the art imported once with `godot --headless --path game --import`, and a content pack with `dotnet run --project src/CivSim.Cli -c Release -- build-pack --out civsim.pack`):

```bash
godot --path game --always-on-top --position 0,0 -- --chapter=industry --seed=20261019 --research-era=7 --start-minute=20 --viewer=0 --scenario=modern-gallery --shots=/some/dir
```

**Seen** (2026-12-03): all nine signs read at the size they take over a building and at gallery size; the first capture sank the plates into the ground (they are centred on their origin), fixed by lifting each by its radius; the broadcast arcs first read as tick marks and the drop's belly was lumpy, both redrawn. The overview shot frames both rows.

**Draw-cost baseline** (`--scenario=ind-cost --dev-ind-works`, Industry match, seed 20261019, `--research-era=7 --start-minute=20`, a Debug build, zooms 7 / 4.2 / 15): draw calls 692 / 688 / 752, emitters 23 / 23 / 24, 60 / 60 / 58 fps. These match doc 46 §7a (693 / 687 / 778 and 22 to 23 emitters) to within a few calls, so the harness is trustworthy. The same match without `--dev-ind-works`: 633 / 630 / 724 draw calls, 13 emitters (50 / 58 / 59 fps; the 50 is a first-frame stall). So Industry's forced worst case costs +59 / +58 / +28 draw calls and +10 emitters, as doc 46 said (about +50 and +10). Section 10's Modern budget (+120 draw calls, +20 emitters over the same match without forced works) is read against these two rows. Slice 0 adds no map object, so a Modern match without forced works must show these same numbers: that is the isolation check (A-5) for the kit.

**Checks:** `dotnet test CivSim.slnx -c Release` passes (1,872 of 1,872); no simulation, content, golden or replay file changed. The Debug game builds with 0 warnings and 0 errors.

## 9b. Slice 1: grid, oil and road: what is built (2026-12-03)

Per D1 ("meshes now, wiring later") this slice builds everything that needs no simulation: the meshes, the rig and the gallery. Placing the works in a town, the supersede table at work, the `ModernFrame` fields and the pylon and highway lines laid between towns wait for WP-E8-4 (mode), WP-E8-5 and WP-E8-6 (grid, oil) and WP-E8-13 (frame). Nothing here is reachable from a normal match.

- **`art_mod_power.gd`**: `power_station_coal` and `power_station_oil`, each working and `_idle` (a long concrete turbine hall with a row of tall windows lit when working, a taller boiler house, banded red-and-white stacks, a switchyard of three transformers under a gantry; the coal one a coal heap and conveyor, the oil one two round fuel tanks and a pipe run); `pylon_span` (a lattice pylon with two crossarms and the wires sagging to the next one 0.9 along +Z); `substation` (a fenced yard with two transformers and a gantry); `dam` (running: white water over three spillway gates) and `dam_dry` (gates shut), each a curved concrete wall across a gorge between rock shoulders, with a crest road and a powerhouse; `reservoir_water` (a lake with a pale shallow rim, 0.5 behind the dam wall). Smoke points `STATION_SMOKE` and `STATION_SMOKE_B`.
- **`art_mod_oil.gd`**: `pumpjack_beam` (the walking beam alone, pivot at the origin, turned by the rig), `oil_well` (working: a concrete base, a samson post, a motor shed with crank, a wellhead and a tank on an oil stain; no beam) and `oil_well_idle` (the beam parked level on the pivot), `refinery` and `refinery_idle` (three fractionating columns on platforms, a fired heater with a stack, a pipe rack, three roofed tanks, a control hut, the flare stack), `refinery_flame` (the flare alone). Points `PUMPJACK_PIVOT`, `REFINERY_SMOKE`, `FLARE_POINT`.
- **`art_mod_land.gd`**: `highway_seg` (0.2 long, a 0.15-wide asphalt deck with shoulders, edge lines and a dashed centre line), `mod_car` (a saloon in the owner's colour) and `mod_truck` (a cab in the owner's colour pulling a pale box trailer), both with emissive headlamps.
- **`modern_rig.gd`** (`M7ModernRig`, built with the other rigs, driven from the render tick in a match and the wall clock in the gallery): a smoke column on each working coal station (soot, two stacks) and oil station (grey) and on the refinery heater; the pumpjack's beam nodding about its pivot (a little slower up than down, seeded per well); the flare's flicker (two beats and a shimmer, as the converter's); and **instanced traffic**, one `MultiMesh` of cars and one of trucks per highway, vehicles in both lanes (right of their direction of travel) at slightly different speeds, capped at 96 vehicles in the whole scene. Idle works give no smoke, flame or traffic.
- **Gallery rows 2 to 5** (z -3.6 power and grid, -6.6 oil, -9.6 dam, -12.6 highway, with a car and a truck and two adults for scale) and the shots `power-*`, `grid*`, `oil*`, `refinery*`, `dam*`, `road*` of `--scenario=modern-gallery` (`--modern-only=` filters by prefix). Dev note: when the Godot window is covered, a run can stall and save the same picture for several shots; run it again without touching the desktop.

**Seen:** the stations read in both states (lit windows and smoke, or dark and still), coal against oil told apart by the heap and two stacks against the tanks and one; the pumpjack, refinery and its flare read at gallery size; the pylon, wires and substation read; the dam running and dry with its lake; the traffic shuttles both ways on the five highway pieces with the vehicles in their own lanes. Changes made after the first look: the oil stain was smaller and browner (it read as a black shadow); the lake was a pinwheel of two blues and is now a deep centre with a pale rim; the cars' start phases were spread so they do not clump.

**Isolation check:** an Industry match without forced works (`--scenario=ind-cost`) shows 634 / 624 / 726 draw calls and 13 emitters, against 633 / 630 / 724 and 13 before the slice. The rig exists in every chapter but holds nothing until it is given works.

**Open, for wiring (waiting on the sim, D1):** place each work through `_fief_outer_site` with the supersede table of §3 (station over generator house); lay `pylon_span` and `highway_seg` along the link lines with the cut-link gap and flag; the night pulse on the pylon wires and the lit highway; the oil well on the seen oil tile, one per sim well in a cluster of up to three; the dam on its river tile with the reservoir over the flooded tiles; the type-sign plates over each works; the `ModernFrame` fields of §6. The vehicle scale (1.7) is a first guess: check it against a real town at game zoom once a Modern town exists.

## 9c. Slice 2: city, air and voice: what is built (2026-12-03)

Same terms as slice 1: meshes, rig and gallery only; placing them in a town waits for the sim (D1). Built:

- **`art_mod_city.gd`**: `sky_block_1`, `_2`, `_3` (a plaza with one, two or three glass towers of different heights, a blue curtain wall with a scatter of lit panes on all four faces, setback crowns and masts; the panes are emissive, so the block already reads at night), `suburb_block` (a plot of six detached houses with garages, driveways, back-yard trees and a curved street), `assembly_hall` and `_idle` (a long low hall with a sawtooth roof glazed toward +Z, a window ribbon, a loading dock with two bay doors, a conveyor gantry, a vent stack, a row of finished cars), `laboratory` and `_idle` (a tall glass-fronted slab on a lower wing, a roof dish and antennas), `hospital` (white block and wing, a red cross, a canopy over the ambulance bay, a rooftop helipad; one state), `studio` and `_idle` (a windowless shed with a lit marquee and billboard and a roof mast), `broadcast_mast` and `_idle` (a lattice mast banded red near the top, two dishes, a red lamp lit when working). Point constants `ASSEMBLY_SMOKE` and `MAST_TOP`.
- **`art_mod_air.gd`**: `airfield` and `_idle` (a runway with centre dashes, threshold bars and edge lights, a taxiway and apron, a control tower with a glass cab, an arched hangar with a lit door, a windsock, a parked airliner), `mod_aircraft` (a swept-wing airliner token with the owner's colour on its tail) and `mod_aircraft_parked` (the same on its gear, plain white tail).
- **Rig** (`modern_rig.gd`): the assembly hall's vent gives a thin steam plume while working; **air routes**: instanced aircraft (one `MultiMesh`, at most 8 in the whole scene) shuttling out and back along a route's ground track, climbing from one end and descending into the other on one sine arc, nose pitched with the arc's slope.
- **Gallery rows 6 to 8** (z 5.6 city, 9.4 laboratory to mast, 13.0 airfield and aircraft; the air route flies over z 11.9) and the shots `city`, `sky-*`, `suburb*`, `assembly*`, `lab*`, `hospital*`, `studio*`, `mast*`, `voice`, `air*` of `--scenario=modern-gallery`.

**Seen:** the three skyscraper blocks stepping up in count, the suburb, the hall working (dim amber glazing, plume) against idle (dark blue glazing); the laboratory lit and dark, the hospital cross, the studio marquee, the mast with its lamp lit and dark; the airfield with its parked aircraft, and three aircraft climbing and descending with their shadows crossing the grass. After the first look the assembly hall's working glazing was dimmed (a sawtooth roof's worth of full emissive light bloomed the whole building white).

**Isolation check:** an Industry match without forced works (`--scenario=ind-cost`) shows 634 / 621 / 721 draw calls and 13 emitters, against the 633 / 630 / 724 baseline, with no script errors.

**The rest of slice 2 is in §9d.** What stays open for wiring: all of §9b's list plus the supersede rows for the skyscraper, suburb, assembly hall and laboratory, the airfield as a whole hex on a flat tile, the type-sign plates over each work, the suburb ring layout (the block here is one housing step; the ring is placement), and the air route between airfields from the sim's route state.

## 9d. Slice 2, the rest: heavy works, ship, figures, night (2026-12-03)

- **`art_mod_works.gd`**: `open_pit` and `_idle` (a terraced crater: a spoil rim, three benches down to a dark ore floor, a haul ramp, a crusher and conveyor; working: a yellow haul truck on the ramp; idle: no truck and a pool of water on the floor), `fertilizer_works` and `_idle` (three white silos, a reactor column with a pale vent, a pipe bank, a bagging shed with sacks), `cold_store` and `_idle` (a windowless pale-blue block, a loading dock with strip curtains, four rooftop condenser fans, a snowflake sign lit when working), `aluminium_works` and `_idle` (a ribbed pot-room with a ridge vent that glows orange when working, a rectifier yard, two stacks, ingots), `arc_furnace` and `_idle` (a furnace shell with three graphite electrodes and a gantry crane, a scrap heap and a ladle, a dust stack; the pour door and lid glow when working). Points `FERT_VENT`, `ALU_SMOKE`, `ARC_SMOKE`; the rig gives the fertilizer works a pale vapour, the aluminium works a grey plume and the arc furnace a dark one while they work.
- **`art_mod_sea.gd`**: `steel_freighter` (SEA-15), a lane token in the manner of the steamship: a long steel hull from the Industry hull builder, a white three-tier superstructure aft with a lit bridge, a banded funnel, four cargo hatches with two cranes on king posts, a forecastle. It replaces the steamship on a realm's lanes once the sim publishes a SEA-15 look bit (set like `LookSteam`, wired with the frame); `FREIGHTER_SMOKE` is its funnel point.
- **Figures and a vehicle**: `person_researcher` (a long white lab coat, round glasses, a pen and a clipboard) and `person_operator` (blue overalls, an orange hi-vis vest with silver stripes, a yellow hard hat with ear defenders, a radio), built on the Discovery people helpers; `mod_tractor` (an owner-coloured tractor with an open cab, an exhaust stack, big rear wheels) in `art_mod_land.gd`.
- **The mast, alive.** The mast mesh's lamp is now a dark cap; the rig adds `mast_lamp` (a red lamp that blinks for a third of each 1.2 s) and two `mast_ring` pulses that spread from the cap to about three times their size and vanish, half a period apart, only while the mast is working.
- **Night.** `set_dev_night` now also tells the Modern rig (`set_night`), which shows the **city glows**: one soft warm additive billboard (a radial falloff) over a lit town, sized and strengthened by a strength reading; hidden by day. The first version was a hard yellow disc that hid the towers; it was cut to a faint centre with a long soft tail. The lit panes of the towers, the studio marquee, the lab windows and the hall's glazing already glow through the existing night look. `--scenario=modern-gallery --modern-night` photographs the Modern rows at night.
- **The KEY-9 night Moment.** `Game.Notify.cs` now plays the 9-second night Moment on `EraAdvanced` with `A == 8` (KEY-8, as before) **or `A == 9`** (KEY-9, Digital Revolution). The second case cannot happen in an Industry match (the chapter ends at KEY-8), so it is inert until Modern mode exists; the Moment itself is the one the Industry pass built and tested.
- **Gallery rows 9 and 10** (z -15.6 pit, fertilizer works, cold store; z -18.6 aluminium works, arc furnace, freighter, tractor, two researchers, two operators) and the shots `works`, `pit*`, `fert*`, `cold*`, `heavy`, `alu*`, `arc*`, `freighter*`, `tractor`, `folk`.

**Seen:** every new work in both states with its smoke or glow; the pit's terraces, the freighter, tractor and the four figures at gallery size; the mast's rings and the studio and tower windows at night; the soft glow over each lit block.

**Isolation check:** an Industry match without forced works shows 634 / 621 / 721 draw calls and 13 emitters, with no script errors (baseline 633 / 630 / 724).

**With this, slice 2's list in §1 is complete** except the suit and overall variants of the whole population (P2, slice 4) and the town wiring.

## 9e. Slice 3: world, war and the Charter: what is built (2026-12-03)

Same terms as slices 1 and 2: meshes, rigs, overlays and interface pieces; none is reachable from a normal match, and the town wiring and the sim's `ModernFrame` fields wait (D1).

- **Power and works** (`art_mod_power.gd`, `art_mod_works.gd`, `art_mod_city.gd`): `reactor` and `reactor_idle` (a white containment dome on a base, a turbine hall with a window row, a banded vent stack, two hyperbolic cooling towers, a security fence with a gate and a guard hut; working: lit windows and two steam plumes from the rig), `reactor_melted` (the same site after a meltdown: a greyed dome with a black breach and ember glow, soot streaks, no steam); `enrichment_works` and `_idle` (the plain hall with two stacks and a fenced yard that a **rival** sees, nothing to say what it makes) and `enrichment_works_own` and `_own_idle` (the owner's view: a closed hangar door and a covered warhead trailer; working: lit slits and a pale vent); `emission_scrubber` (NRG-17, a green-grey tower with a duct elbow to bolt beside a stack); `intelligence_office` and `_idle` (WAR-19, a plain grey block with a forest of antennas and a dish, a flagpole and a barrier gate; a few windows lit late when working).
- **Launch pad** (`art_mod_air.gd`): `launch_pad_1` to `_4` (the Orbital Launch Wonder: a levelled pad and blast trench under a crane and girders; the gantry tower, two propellant spheres and a bunker; the rocket arriving on its transporter; the rocket upright against the gantry with flags and searchlights) and `mod_rocket` (the rocket alone, 0.5 tall).
- **War** (`art_mod_war.gd`): `mod_tank` (olive hull on tracks, a turret in the owner's colour, a long gun), `mod_bomber` (four engines, a dark fuselage, the owner's colour on its fin), `trench_seg` (0.2 of zig-zag trench with parapets, sandbags and a wire coil), `radar_mast` and `_idle` with `radar_dish` (turned by the rig once every 5 s while working), and the strike's pieces `crater`, `strike_flash` and `launch_trail`.
- **Marks** (`art_mod_marks.gd`): `badge_concord`, `badge_ascendancy`, `badge_renown` (coloured plates with a gold rim: two interlocked rings over an olive sprig; a shield crossed by a lightning bar; laurel round a lens and a wave), `bloc_pennant` (a swallow-tailed pennant in the owner's colour with a white ring), `halo_tile` (a dotted pointy-topped hexagon lying flat, three dots to a side, in the owner's colour).
- **The world layer** (`world_layer.gd`, `M7ModernWorldLayer`, built with the other rigs and fed `sync(dict)`): the **soft-claim halo** as one MultiMesh of `halo_tile` over each rival tile in range (strength shrinks a ring a little, never a fill); **fallout** as a flat six-sided stain over each poisoned tile whose opacity follows the level (the stain is exactly one tile, aligned to the map's pointy hexes, ochre-brown, 14 to 72% opaque); **Charter badges** over towns, always turned to the camera with a slight bob; **bloc pennants** on pact towns; and **strikes**: a launch trail crossing in an arc for 1.5 s, a white flash that swells and thins for 0.9 s, then the crater, each a pure function of the clock and the strike's start time. `hold_modern_strike(t)` freezes the strikes at a time for captures.
- **The climate** (`LowPoly3DView.set_climate`): warms the depth fog from the clear blue-white toward a smoggy amber, at most 60% of the way, so the map stays readable; 0 restores the clear day.
- **Interface** (`Ui/UiCharterEmblem.cs`, `Ui/UiClimateGauge.cs`, `Hud/Game.Charter.cs`): the **climate gauge**, a slim vertical bar at the right under the top icons (green to amber to red, OFF before climate activates and a percentage afterward, with a tooltip in plain words); and the **Charter Moment**, a modal with the three Charters side by side, each with its emblem, tagline and four plain-language lines (what it makes easier, what it costs, how others see it, what it does to the bomb) and a "Choose ..." button; the card the Council would pick carries a "Your Council's pick" chip, a footnote says the Council will choose if the player does not, and the modal cannot be dismissed without a choice. The Modern frame carries the Council's current Charter recommendation so the chip uses the simulation's actual rule. `ShowCharterMoment(councilPick, chosen)` is the gallery entry point; the live frame opens the same modal when GOV-17 is complete, while the gauge reads its active state and stress from the frame.
- **Scenarios**: `modern-gallery` rows 11 to 14 (reactor and enrichment; radar, tank, bomber, trench, office, scrubber; badges, pennant, crater, flash, rocket, trail; the four launch-pad stages) with shots `war`, `reactor*`, `enrich*`, `radar*`, `tank`, `bomber`, `trench`, `office*`, `scrubber`, `badges`, `pennant`, `crater`, `flash`, `rocket`, `trail`, `pad*`; `modern-world` (`--climate=NN`: the halo, fallout, badges, pennant and a strike over the capital's real map, with the strike held at 0.75, 1.8 and 3.2 s); `modern-charter` (`--council=N`); `modern-gauge` (three readings). The gallery's floor was widened to reach row 14 (the stage sits over the sea at the map's west edge, so rows beyond the floor read as water).

**Seen:** the reactor working, idle and melted down; the enrichment works as a rival and as its owner sees it; the radar, tank, bomber and trench; the four launch-pad stages reading as a build and the finished rocket against its gantry; the three badges; the strike's trail, flash and crater over the capital with ochre stains fading from the impact outward and a pale-blue dotted halo over a rival's ring of tiles; the gauge at 8, 55 and 92 with the map's haze warming; the Charter Moment with the Council's pick marked. After the first look the stains were rotated to the map's pointy hexes (they sat flat-topped), darkened and made more opaque (they read as pale yellow), and the halo's dots enlarged (they vanished at world zoom); the gauge was moved up under the top-right icons (it sat under the toast stack).

**Isolation check:** an Industry match without forced works shows 634 / 621 / 721 draw calls and 13 emitters, with no script errors (baseline 633 / 630 / 724).

**Live trench wiring (2026-12-12):** when adjacent visible land tiles are at war and either owner has DEF-12, the Modern frame carries that front edge and the live map places the existing `trench_seg` along it. Release build and Godot 4.7.2 headless project import/script registration pass; in-game visual review remains open.

**Not done in slice 3, for wiring or slice 4:** the bomber on a strike run (the mesh exists; the air-route rig flies airliners only, and a strike's trail is the only delivery art); the owner's own rocket launch (P2; `mod_rocket` and a flame are the parts); tank groups placed on a front and a levy; the radar's placement on the frontier side; the badge on the town's name plate and the persisting pip on a remembered town (the layer draws pips over towns it is told of); tying the strike to the hearts' "alert on launch" and the retaliation order's UI; and the Charter Moment's hands-off animation (a seal, then a pan to the capital with the badge raised) beyond the open and the choice.

## 9f. Slice 4: polish, the P2 tier and the checks I can run now (2026-12-03)

- **`art_mod_props.gd`**: `mod_billboard` and `_idle` (a roadside hoarding on two legs with a catwalk, a painted picture in blocks of colour and three lamps on a boom, lit when working), `cinema` and `_idle` (a pale block with a tall vertical blade sign, a deep marquee with a row of bulbs and two poster cases, all lit when working), `satellite_dish` (a ground station: a big white dish tipped at the sky on a yoke, a feed on three struts, a hut and a fence), `fish_pens` (three round floating pens on the water with a walkway and a feed hut on a raft), `yard_plywood` (pallets of stacked sheets, a veneer crate, logs, forklift tracks) and `yard_plastics` (resin drums in three colours, pallets of pellet sacks, racked pipe).
- **Figures** (`art_mod_people.gd`): `person_suit` (a dark suit, pale shirt, narrow red tie, a briefcase) and `person_overall` (a tan one-piece with braces, a cloth cap, a canvas tool bag with a wrench sticking out), built on the Discovery people helpers like the researcher and operator.
- **The owner's rocket launch** (docs/MVP/47 §4.8, P2; D9: a rival's launch is never drawn): `launch_pad_launched` (the stage-4 pad without its rocket: the trench and pad scorched, the umbilical hanging slack), `rocket_flame` (the exhaust, a white core in an orange cone with red tail pieces), and the rig's `launch` kind: the rocket stands, the flame lights at 1.5 s, a white cloud builds at the pad, the rocket lifts at 3 s and climbs on an accelerating curve while leaning over a little, a trail follows it, and it is gone at 11.5 s. A pure function of the clock, like every rig; `hold_modern_launch(t)` freezes it for captures; `--scenario=modern-launch` photographs the stand, flame, lift, climb and gone moments.
- **Remembered towns**: the world layer's badge data takes `remembered: true`, drawn smaller, still and faded (the Charter is public and permanent, so a town the viewer only remembers keeps its pip). Badges were also enlarged (they were too small to read at game zoom) and the halo's dots trimmed.
- **Tuning pass at game zoom:** the flare and pumpjack were reviewed again at gallery zoom 3 and at the world zoom; their amplitudes stay. The launch flame was widened (it read as a thin streak). The strike's fallout, halo and badges were retuned in slice 3 and slice 4 as above.
- **`mod-cost`** is now a real scenario: it builds the whole Modern gallery (every work lit and smoking, traffic and aircraft moving, the launch playing) and prints the renderer counters at six camera spots at the game zoom (5): city 46 draw calls, power and oil 59, road and air 42, works 73, war and pad 73, props 75; 26 emitters in the scene; 59 to 61 fps. The stage sits off the map, so these are the Modern art's own cost without terrain: **at most 75 draw calls in view at any spot, against a budget of +120**. The 26 emitters are for the **whole** stage at once (about 20 working works and a launch); no real town will carry that many, but a realm with several stations and refineries could, so §10's cap (40 columns in the scene) stays and the +20 emitter budget is still to be measured in a real Modern town.
- **Isolation, proven in five chapters:** `--scenario=ind-cost` in Bronze, Iron, Faith & Fief, Discovery and Industry matches prints `KIT modern_built=false` in all five (the Modern meshes are built only by the gallery and the world demos), with no script errors. (These runs leave out `--research-era=7`, so their draw calls at zoom 7 (516, 527, 538, 514 and 514) are lower than the Industry baseline of 634 and are not a before-and-after comparison; the point is the `KIT` line. The before-and-after for an Industry match is §9a's table against §9b to §9e's repeats, 634 / 621 / 721 against 633 / 630 / 724.)

## 9g. Live E8 integration (updated 2026-12-10)

This is the current wiring state in the E8 implementation worktree; it updates the earlier "waiting on the sim" notes as to whether the ported art is connected, but does not change the visual acceptance results recorded in §9a–§9f.

- `core_layout.gd` uses current work counts for visible Modern sites, positions wells only on known Oil deposits that the viewer owns, and places dams on visible river tiles. A visible bauxite deposit with recorded extraction uses the existing open-pit mesh on its mined tile; a depleted deposit uses the idle mesh. The Discovery factory site becomes the existing Modern assembly hall in E8; its working/idle state follows the factory's sim work state, and the working hall gets the existing operator and truck meshes plus the `modern_rig.gd` vent plume. TER-13 Cities replace existing terrace-block meshes with the suburb mesh; the count follows the town's existing block count. Owner launch sites show their construction stage, while the finished Orbital Launch Wonder is public. The WAR-19 intelligence office is drawn only in the viewer's own town, with its private working state. `ModernFrame.SettlementOperatingFlags` carries private operating state for the viewer's own works and only the radar tell for currently visible rival towns. The existing working/idle meshes and `modern_rig.gd` respond to those flags; a working capital station uses the coal or oil silhouette matching its last-season fuel use.
- `world_builder.gd` draws the viewer's own capital-linked grid lines with the Modern pylon mesh and sends powered links to `modern_rig.gd` for a night-only pulse along the upper conductor. It does not infer or draw rival grid links. `LowPoly3DView.gd` feeds shared climate stress to the existing world tint.
- `Game.cs` passes contact-filtered `CivCharter` values to `world_data.gd`; `LowPoly3DView.gd` turns those values into public town badges, including remembered settlements.
- `ModernFrame` carries viewer-owned connected highway endpoints, fuel-backed traffic-token counts, operational airfield pairs and the first visible rival tile cutting each owned grid line. A route gets `ceil(total refined-fuel litres at both endpoints)` tokens, capped at 12; a cut grid halves that amount before rounding, while no fuel leaves the paved road bare. The renderer splits pylon spans around the visible cut and reuses E7's torn-rail/red-flag mesh at that tile. Discovery sea lanes reuse the steel-freighter mesh for SEA-15 holders, the steamship for SEA-14 holders, and the caravel otherwise. The frame also carries visible flooded land tiles, which the world layer draws with the existing reservoir-water mesh as a single MultiMesh. The renderer reads the public skyline byte for currently visible towns, drawing public skyscraper and city-glow cues, TER-13 suburbs over existing terrace blocks, station activity, refinery flares, reactor domes, airfield presence and broadcast-mast state. Suburb count remains tied to the town's terrace-block count. Rival enrichment works use a plain mesh; private rival fuel, grid, staffing and warhead state stay hidden. The skyline privacy capture and real-match review remain open (A-6, A-12).
- **Verification in this worktree:** `dotnet build game/CivSim.Game.csproj --no-restore` succeeds with 0 warnings and 0 errors; `git diff --check` succeeds. No Godot CLI is installed here, so GDScript import/render verification remains outstanding.

## 10. Draw cost and performance

Industry's worst case (`--dev-ind-works`, 9 works, 3 trains, haze, poles and lamps) added about 50 draw calls and 10 emitters over the same match without works; 60 fps held at game zoom ([46 §7a](46-industry-art-pass.md)). Modern's worst case adds traffic, aircraft, pylon lines and a lit skyline across many towns. Budgets (P, to be measured in slice 0):

- **Forced town in Modern, game zoom:** at most **+120 draw calls and +20 emitters** over the same Modern match without forced works; 60 fps.
- **Traffic is instanced:** cars, trucks and aircraft in MultiMesh batches, at most 12 vehicles per highway link, 8 aircraft in flight, and a hard cap per frame; beyond the cap tokens thin out, never pop.
- **World layer at Z4:** halo, Charter pips, fallout and the climate tint are draw-call-light overlays (one mesh each); they must not add per-tile nodes.
- The known `uniform_set is null` render errors ([46 §8](46-industry-art-pass.md) A-7) predate this art; new Modern passes must not add to them (checked by comparing counts in a Discovery and a Modern capture).

## 11. Acceptance (proposed)

| # | Check | Result |
|---|---|---|
| A-1 | Every P0 mesh exists in both states where it has one and reads at game zoom in the gallery and in `mod-town` | **Pass for gallery and forced town visual coverage:** the gallery shows the P0 states; the multi-town `mod-town` captures show the P0 city, grid, power, refinery, reactor, broadcast and transport families at game zoom. Its layout dump confirms the forced Modern town has an oil well, a dam on a visible river, and two suburb meshes on separate sites from the oil well. The seed had no eligible known-oil site or river in the town's outer ring, so the Debug-only renderer fixture supplied free view sites without changing simulation state. |
| A-2 | A town shows exactly the works the sim holds; the supersede table holds (no generator house beside a station, no terraces under a suburb) | **Pass for the sampled construction review:** the natural AI layout shows owned oil wells and a public power station, with no generator house beside that station; the Debug town layout confirms terrace blocks become suburb meshes with no old terrace mesh beside them. The natural sample did not build a TER-13 suburb |
| A-3 | The power line, highway, air route and traffic read in a forced town; a cut grid link shows its gap and flag; an idle highway is bare | **Pass for the forced-town acceptance:** a live `ModernFrame` check covers a connected highway, fuel-controlled traffic, two operational airfields, a visible cut tile and the highway's reduced traffic under that cut; Godot captures show the active route and the cut flag/gap. Zero-fuel frames leave the highway paved and bare. Natural KEY-8 progression remains A-12 |
| A-4 | Night: city glow at Z3 to Z4, power pulses, mast and aircraft lights; the KEY-9 Moment dims and restores the map | **Natural live-frame capture pass for the city glow and powered-grid pulse:** seed 12345 reached Year 221 / Modern 10 of 22 with no Modern work injection; zoom-7 and zoom-4.2 captures show lit town windows, city glow and pulsing pylons under the cosmetic night look. This sample has no broadcast mast or operational air route, and its selected settlement's station mesh was dropped for lack of a free outer site. KEY-9 remains draft/hidden, so mast/aircraft night cues and the Moment are still open |
| A-5 | Earlier chapters render unchanged (no Modern mesh built, no call); an Industry match renders as before | **Pass for the sampled integration check:** §9f's `ind-cost` runs report `modern_built=false` in Bronze, Iron, Faith & Fief, Discovery and Industry, with no script errors; the natural E8 capture recorded for A-4 shows live Modern city-light and powered-pylon assets rendering in a Year 221 Modern match without work injection. The known `uniform_set is null` renderer errors remain tracked separately under A-11 |
| A-6 | A rival's skyline draws from the public byte; its fuel, grid, counts and warheads stay hidden (test, plus a capture) | **Pass for the viewer payload and public cue:** `ModernRivalPrivacyViewTests.Visible_rival_airfield_uses_public_skyline_while_private_stocks_and_operations_stay_hidden` retains the public airfield bit and masks the active work, stocks, grid and warhead count. The natural E8 rival-focused capture logs civ 3 settlement 5 with public skyline byte 65 (working station and lit grid); no Modern works were injected. The public lit-grid cue drives the city-glow path. Its station mesh was dropped because the rival town's outer sites were full, so that structure is not visible in this sample. |
| A-7 | The strike: launch trail visible to the target, flash, crater, fallout stain that fades with the sim's level; replays of the same strike draw the same | **Pass:** the fixed-time `modern-world` captures show the trail, flash, crater and fading stains; `ModernStrikeReplayViewTests.Resolved_strike_renderer_rows_and_fallout_match_after_snapshot_replay` resolves a real rocket strike and proves its renderer rows, fallout tiles and levels, and simulation checksum match after snapshot restore. |
| A-8 | Soft-claim halo draws only on rival tiles in range, never alters ownership drawing, and fades at game zoom | **Pass:** the fixed-time `modern-world` capture shows the dotted halo over rival tiles. `ModernSoftClaimViewTests.Soft_claim_frame_uses_the_live_range_and_keeps_rival_ownership_unchanged` verifies a staffed studio projects into rival-owned land at radius 9, not radius 10; projector and target frames carry the in-range tile, and ownership remains with the rival. The test also covers frame-buffer growth past eight rows. |
| A-9 | Climate gauge and world tint follow the sim's value and stay readable; the tint caps | **Pass:** the fixed `modern-gauge` captures show the gauge at 8, 55 and 92 with the haze warming while remaining readable. `ModernClimateFrameViewTests.Climate_gauge_frame_tracks_activation_and_stress_through_its_cap` verifies OFF before KEY-8, active at 0%, a real shared 5% pulse, and 100% at saturation. The HUD clamps the frame value to 0–100 and the world fog blend clamps to 0–60% of the clear-to-smog colour range. |
| A-10 | The Charter Moment shows the three choices side by side with their one-line costs; a hands-off player sees the Council's pick; badges persist on remembered towns | **Pass:** the `modern-charter` gallery shows the three choices, Council recommendation and faded remembered badge; `ModernCharterMomentViewTests` exercises the live GOV-17 command and Modern frame, verifies the recommendation and full one-season human window, then confirms the Leaning-based Council choice. A human choice order resolves before that deadline. The live UI consumes the Council result with a seal, capital focus and raised Charter badge. |
| A-11 | Draw cost within §10's budgets in `mod-cost`; 60 fps at game zoom; no new `uniform_set` errors | **Partial:** `mod-cost` gallery remains at most 75 draw calls and 59–61 fps. The matched `mod-town-cost` runs add 58–67 draw calls and 6 emitters over the same Modern-active frame, within the +120/+20 budgets, and produce no GDScript or new `uniform_set` errors. The 1600×900 unforced map baseline was already 35–38 fps; with Modern works it was 34–36 fps at town zoom and 26 fps at wide zoom. The 60 fps live-map gate remains open because the baseline misses it too. |
| A-12 | A natural Modern match (no dev flags, AI-played, window around KEY-8 to KEY-9) shows the works as they are built, with no ghost buildings | **Pass for the natural E8 sample:** seed 12345, AI autoplay to Year 221, with no dev injection flags; six captures show the live Modern map and built works, with no ghost buildings observed. KEY-9 remains draft/hidden, so the sample is in the E8 window before KEY-9 |
| A-13 | An uncoached comprehension check: at least 5 of 8 players say what a pylon line, the halo and the fallout stain mean (feeds B8-13) | open (protocol ready at [47-modern-comprehension-protocol.md](47-modern-comprehension-protocol.md); needs eight uncoached participants on the same wired build) |

**Renderer bring-up (2026-12-18).** A fresh Debug build completed with zero warnings or errors. `playtest/make-modern-pack.sh` built an all-66 numeric scratch pack (SHA-256 `df967066c77687ecf1489ed4d3bb3ec404eb9977f422b4f99468815a373ca918`); repository content stayed draft. The Modern gallery's city selection produced `mod-all.png` and `mod-city.png` on Godot 4.7.2/macOS arm64. The first run found a GDScript compile error: `_outer` used `build_id` and `build_pm` before declaration, and type inference treated `_whole`'s Variant result as an error. Those declarations now precede the Modern rendering branch and the Variant return is explicitly typed. The repeat gallery and a `--chapter=modern` launch logged no GDScript parse or runtime errors; the launch screenshot was still at Year 1/Dawn, so this verifies the mode flag, not an active E8 frame. Both screenshot-driven exits logged Godot resource/RID cleanup diagnostics. A no-dev-flags `--start-minute=150 --autoplay-start` run on seed 12345 remained CPU-bound in synchronous fast-forward at 86 seconds; an optimized Debug retry was still advancing at 120 seconds and was stopped. No live KEY-8 visual acceptance is claimed; A-1 town review, A-2/A-3 real construction and route checks, and A-12 remain open.

**Forced live-frame renderer QA (2026-12-18).** On the all-numeric scratch pack, `--chapter=modern --dev-modern-works --scenario=mod-town` produced five captures from a generated world in a live Modern-active `MatchFrame`; the civilization remained in Dawn. The Debug-only fixture adds Modern render readouts and works to the largest own settlement without changing simulation state. After this run exposed that the city's view-only glow omitted `state` and `seed`, `modern_rig.gd` was hardened to read optional dictionary fields; the repeat capture produced all five screenshots with no GDScript parse or runtime errors. The close and wide views show the Modern settlement meshes and working effects on generated terrain. This does not validate research-unlocked construction, natural KEY-8 progression, or highway/air route delivery; the single-settlement capture has no inter-town route. Godot still logs renderer resource/RID cleanup diagnostics on screenshot-driven shutdown. Full A-1 P0 town coverage, A-2/A-3 construction and route checks, and A-12 remain open.

**Two-town renderer route smoke (2026-12-18).** A 60-minute startup with `--autoplay-start --dev-modern-works --scenario=mod-town` completed in about 42 seconds on the scratch pack and produced a Year 61 Bronze frame with nine own settlements. The capture showed the town meshes at game zoom and a forced highway/traffic/aircraft path between two generated own town tiles. No GDScript errors were logged. This was a renderer path smoke only; the Debug fixture injected the route endpoints, so it did not validate simulation route selection.

**A-10 Charter Moment completion (2026-12-19).** A live GOV-17 command now opens the human's Charter choice for the documented 150-tick season even with Council research enabled; AI civilizations still resolve immediately. The Modern frame carries the Leaning recommendation throughout the window, and a human choice command resolves ahead of the Council deadline. `ModernCharterMomentViewTests` covers both paths using the real `CompleteProject` and `ChooseWorldCharter` commands; its numeric fixture explicitly enables the current draft GOV-17 row. In the hands-off path, the UI closes the card sheet, plays the seal, focuses the capital and asks the renderer to lift the chosen public badge. Godot 4.7.2 captures from `modern-charter` at `/tmp/e8-a10-charter11/charter-moment.png`, `charter-seal.png` and `charter-capital.png` show the three-column layout and the staged presentation. Those UI captures use the gallery preview at Year 61; they do not claim a natural full-match route or a live endgame capture of GOV-17.

**A-11 live-town cost trial (2026-12-19).** Added `mod-town-cost`, which records the same generated Modern-active map with and without `--dev-modern-works` at zooms 7, 4.2 and 15. On Godot 4.7.2 / Apple M4 / 1600×900, baseline command `CIVSIM_PACK=/tmp/civsim-modern-e8-visual.pack godot --path game -- --chapter=modern --seed=12345 --start-minute=60 --scenario=mod-town-cost`, repeated with `--dev-modern-works`, produced the following counters: baseline draw calls were 407 / 381 / 394 with 9 emitters; the forced view was 474 / 439 / 453 with 15 emitters: deltas +67 / +58 / +59 and +6 emitters, all inside the +120/+20 budgets. Baseline FPS was 35 / 37 / 38 and forced FPS 34 / 36 / 26. A 1280×720 forced run also remained below 60 fps (33–37), so this is not a viewport-only issue. The Modern-specific cost delta is small at town zoom, but the absolute 60 fps live-map requirement remains open because the unforced scene already misses it. Neither paired run logged a GDScript parse/runtime or `uniform_set is null` error. Both retain the existing `burn_map` warnings and Godot shutdown resource/RID diagnostics; those did not come from this change.

**A-3 live route and grid check (2026-12-18).** `ModernRouteGridViewTests.Live_highway_airfield_and_cut_grid_frame_state_matches_their_operational_conditions` builds a real Modern `MatchFrame` with a connected TRN-14 highway and grid line. It verifies that zero fuel yields a paved highway with no traffic tokens; 0.5 L yields one token; fueled, staffed airfields at both ends create an air route; and when a visible rival tile cuts the grid, the cut tile is carried to the owned-town frame while the highway remains connected with one token instead of two. The renderer consumes that count, so a cut halves traffic and no fuel leaves no vehicle rig. Godot 4.7.2 captures at `/tmp/civsim-a3-final-route/mod-town-route-close.png`, `/tmp/civsim-a3-final-cut/mod-town-route-close.png` and `/tmp/civsim-a3-final-idle/mod-town-route-close.png` show the active road/grid/air route, cut flag/gap and bare idle road. Cut and idle screenshots use Debug-only view fixtures; simulation evidence comes from the live-frame test. Godot emitted no script/runtime errors; screenshot-driven shutdown still reports pre-existing resource/RID cleanup diagnostics.

**Natural E8 match review (2026-12-19).** On seed 12345 and the all-numeric E8 scratch pack, `CIVSIM_PACK=/tmp/civsim-modern-e8-visual.pack godot --path game -- --chapter=modern --seed=12345 --start-minute=220 --autoplay-start --scenario=mod-town --shots=/tmp/e8-a12-natural` ran all seats under AI autoplay through minute 220, then captured the live game with no `--dev-modern-*` flags. The handback log reports 39 settlements, 428 researched projects and era 8; the six captures show Year 221 / Modern 10 of 22 and naturally built town works. No ghost Modern buildings were observed. This checks the natural E8 window before KEY-9, which remains draft and hidden. Godot emitted the known `uniform_set is null` renderer errors and shutdown resource/RID diagnostics; the scenario captures completed, with no GDScript parse/runtime errors observed.

**P0 town coverage review (2026-12-19).** `CIVSIM_PACK=/tmp/civsim-modern-e8-visual.pack godot --path game -- --chapter=modern --seed=12345 --start-minute=60 --autoplay-start --dev-modern-works --scenario=mod-town --layout-dump=/tmp/e8-a1-layout.json --shots=/tmp/e8-a1-layout` produced six generated-town captures at Year 61 after AI autoplay. The Debug-only view fixture now supplies two terrace blocks so the live layout exercises their TER-13 suburb replacement. The dump lists a skyscraper, two `suburb_block`s, power station, refinery, lab, reactor, airfield, studio, enrichment, intelligence office, radar mast and broadcast mast; the captures also show pylon links and the road/air route cues. This seed did not supply an eligible known-oil tile or river site, so the oil well and dam were not placed in `mod-town`; they remain covered only by the gallery. A-1 stays open for those two site-dependent visuals. Godot completed all six captures without script errors; shutdown still reports renderer resource/RID diagnostics.

**Natural E8 construction review (2026-12-19).** The no-dev AI run used above for A-12 was repeated with `--layout-dump=/tmp/e8-a2-natural.json`. Its 123 settlement layouts include three viewer-owned oil wells and a public Modern power station; the station town has no generator house, while older generator houses remain only in other towns without a Modern station. The natural sample has no TER-13 suburb yet, so the no-terrace-under-suburb case is covered by the view-only fixture above: it records two `suburb_block` meshes and no old terrace mesh in the same town. The live map captures completed; Godot emitted the known `uniform_set is null` errors and shutdown resource/RID diagnostics.

**P0 town visual acceptance (2026-12-19).** `CIVSIM_PACK=/tmp/civsim-modern-e8-visual.pack godot --path game -- --chapter=modern --seed=12345 --start-minute=60 --autoplay-start --dev-modern-works --scenario=mod-town --layout-dump=/tmp/e8-a1-confirm.json --shots=/tmp/e8-a1-confirm` produced six generated-town captures. The zoom-7 and zoom-4.2 views show the forced Modern works at game zoom; the layout dump confirms an oil well on an unoccupied owned tile, a dam on a visible real river, two `suburb_block` meshes replacing the old terrace mesh, and no oil/suburb tile overlap. The oil and dam placement fallbacks are Debug-only view fixtures; they do not change simulation state. The build completed with zero warnings or errors, and no GDScript parse/runtime errors appeared. Godot emitted shutdown resource/RID cleanup diagnostics.

**Natural Modern night capture (2026-12-19).** `CIVSIM_PACK=/tmp/civsim-modern-e8-visual.pack godot --path game -- --chapter=modern --seed=12345 --start-minute=220 --autoplay-start --scenario=mod-town --modern-night --modern-focus --layout-dump=/tmp/e8-a4-focused-night.json --shots=/tmp/e8-a4-focused-night` handed back at minute 220 with 39 settlements, 428 researched projects and era 8. No `--dev-modern-works` flag was used; `--modern-night` changes only the cosmetic lighting because the game has no day/night cycle, and `--modern-focus` targets the strongest live skyline cue. The camera selected viewer settlement 9 with skyline flags 65 (working station and lit grid); the zoom-7/4.2 captures show city glow, lit windows and powered pylon pulses. Its layout dump lists the power-station mesh as dropped because the outer sites were full, so station placement is not verified here. The natural sample has no broadcast mast or operational air route, and KEY-9 remains draft/hidden, so those lights and the KEY-9 Moment remain open. Godot emitted repeated `uniform_set is null` render errors and shutdown cleanup diagnostics; no GDScript parse/runtime errors were observed.

**A-6 rival skyline and privacy capture (2026-12-19).** The new `--modern-focus-rival` option was used with the same seed, minute 220 and no `--dev-modern-*` flags. It selected rival civ 3 settlement 5 with `SettlementSkylineFlags=65`; the close capture is [`/tmp/e8-a6-rival-night/mod-town-a.png`](/tmp/e8-a6-rival-night/mod-town-a.png), and the wide view is [`/tmp/e8-a6-rival-night/mod-town-wide.png`](/tmp/e8-a6-rival-night/mod-town-wide.png). The lit-grid bit drives the public city-glow cue; the layout dump shows the town held a power station, but its station mesh was dropped because all outer sites were occupied. The dedicated frame test verifies the rival's active airfield and stocks are present in the simulation while per-settlement operations/stocks and the viewer's rival warhead count remain hidden. The focused run completed all six screenshots; the known `uniform_set is null` render errors and shutdown cleanup diagnostics remain tracked under A-11.

**A-7 resolved strike replay (2026-12-19).** `ModernStrikeReplayViewTests.Resolved_strike_renderer_rows_and_fallout_match_after_snapshot_replay` queues and resolves a real rocket strike, converts the viewer-filtered resolution event into the same origin/target/tick rows sent to `world_layer.gd`, and restores the pending-strike match plus `FrameBuilder` snapshot. The replay produces identical strike rows, fallout tile/level arrays and match checksum. The targeted test passes, and the game Debug build succeeds with zero warnings or errors. The fixed-time `modern-world` screenshots above provide the trail, flash, crater and fading-stain visual review.

**A-8 live soft-claim range (2026-12-19).** `ModernSoftClaimViewTests.Soft_claim_frame_uses_the_live_range_and_keeps_rival_ownership_unchanged` verifies the live broadcaster reaches a civ-1 owned tile at distance 9 and excludes a civ-1 owned tile at distance 10. The in-range projection appears in both the projector's and target's `ModernFrame`; the viewer's ownership field and the simulation's territory owner remain civ 1. The test required fixing `ModernFrame.EnsureSoftClaim`: growing beyond eight halo rows used to replace its arrays and discard the first eight; resizing now preserves them. All three `ModernSoftClaim` tests pass. Existing fixed-time `modern-world` captures cover the dotted halo's visual treatment.

**A-9 shared climate presentation (2026-12-19).** `ModernClimateFrameViewTests.Climate_gauge_frame_tracks_activation_and_stress_through_its_cap` verifies the real Modern frame stays OFF before KEY-8, turns active at 0%, follows the shared stress after a 5% nuclear pulse, and reads 100% when simulation stress saturates. `Game.TopBar.RefreshClimateGauge` passes that frame value to the bounded gauge; `LowPoly3DView.set_climate` clamps the same 0–100 range and limits the fog blend to 60%. The existing `modern-gauge` captures show 8%, 55% and 92% with the map haze warming and remaining readable. The focused frame test passes.

## 12. Decisions

| ID | Question | Recommendation | Status |
|---|---|---|---|
| D1 | Start the art before the sim frame exists? | **Yes for slice 0 and the meshes** (they need no sim, as E7's gallery showed); wire a slice only after its sim work package lands. | **Owner confirmed 2026-12-03** |
| D2 | Draw the strike at all? | **Yes, briefly and only from a resolved sim strike** (§5.5). A bomb the player can order but never see would hollow out the deterrent the owner asked for ([42 D10](42-modern-age.md)). | **Owner confirmed 2026-12-03** |
| D3 | Show a rival's warheads, enrichment output or fuel? | **No.** Public skyline byte only (§6, §8); matches the sim's hidden counts. | **Owner confirmed 2026-12-03** |
| D4 | Replace older meshes or add to them? | **Replace** through the supersede table (§3), so the building budget holds. Revisit when [44](44-town-layout-pass.md) and [45](45-building-succession.md) land. | **Owner confirmed 2026-12-03** |
| D5 | Does a highway hide the railway? | **No.** The rail stays visible beside it; a highway supplements rail ([42 §4](42-modern-age.md)). | **Owner confirmed 2026-12-03** |
| D6 | Climate art: tint the whole map or only a gauge? | **Gauge plus a capped, subtle world tint** (§5.6); no new event art in E8. | **Owner confirmed 2026-12-03** |
| D7 | Charter badge on every civilization's banner? | **Yes.** It is public and irreversible, so a pip is cheap and keeps rivals legible ([42 §8.4](42-modern-age.md)). | **Owner confirmed 2026-12-03** |
| D8 | Draw traffic as nodes or instances? | **Instances** (MultiMesh) with a hard cap (§10). | **Owner confirmed 2026-12-03** |
| D9 | Launches of a rival's rocket pad | **Not drawn** (only the finished Wonder is public); E9's uplinks and the shared sky change this. | **Owner confirmed 2026-12-03** |
| D10 | E9 art | **Out of scope here.** This doc leaves the world-layer hooks (§7); E9 gets its own art doc. | **Owner confirmed 2026-12-03** |

## 13. Risks

- **The sim frame does not exist yet.** All wiring waits for WP-E8-13; the field list in §6 is a proposal that the frame author may rename. The meshes and gallery are the safe early work.
- **Too many works for too few tiles.** E8 stacks on E6 and E7 works. The supersede table is the answer; if a real town still overflows, the sim's `_dropped` behaviour hides a work silently, which the playtest would read as a missing building. Check with a natural match, not only the forced town.
- **Traffic and aircraft could break the draw budget.** Instancing and caps are the defence; measure in slice 0 before building slice 2.
- **A mushroom cloud or flash reads as spectacle.** Keep it short and stark; the cost to the player is on the Chronicle and the coalition, not in the animation.
- **Soft-claim halo can look like territory.** It must read as influence, not ownership: dotted, civ-coloured, never filling a tile, never touching the border line (A-8).
- **Docs 44 and 45 will move buildings.** Anything placed by today's outer-site code may move; each slice records the spots that would.
- **Charter Moment is the endgame's front door.** It deserves a hands-on play of the Moment with a non-coached player before the art is called done (A-10, A-13).
