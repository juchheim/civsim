## Loads a frame dump (src/CivSim.Harness/FrameDump.cs) and answers tile questions:
## world position of a tile, terrain height, neighbours, point-to-tile.
## World units: 1.0 = one tile column. X east, Z south (map row direction), Y up.
class_name M7WorldData
extends RefCounted

const S := 0.8660254037844386          # row spacing (sqrt(3)/2 of a column)
const R := 0.5773502691896258          # hex circumradius for a tile 1.0 wide
const MAP_UNITS := 1024.0

enum Biome { OCEAN, COAST, ICE, TUNDRA, TAIGA, TEMPERATE_FOREST, OPEN_WOODLAND, GRASSLAND, SAVANNA,
	TROPICAL_FOREST, WETLAND, DESERT, MOUNTAIN, PEAK }

enum Kind { HEARTH, LEAN_TO, HIDE_TENT, PIT_HOUSE, WATTLE_HOUSE, MUDBRICK_HOUSE, LONGHOUSE, STORAGE_PIT,
	DRYING_RACK, GRANARY, KILN, QUERN, THORN_BARRIER, LOOKOUT, WEIR, FIELD, PASTURE, ORCHARD, HILLFORT, STONE_WALLS, PALISADE,
	TOTEM, MARKER, SHRINE, SIGNAL_POST, POTTERS_WORKSHOP }   # the last five were appended for docs/MVP/29 (Structure in LivingEconomyModel.cs)

## Bits of civ_looks (CivLook in src/CivSim.Sim/View/ViewTypes.cs): projects that change how land and people look.
const LOOK_ARD := 1
const LOOK_FALLOW := 2
const LOOK_HERD_FOLLOWING := 4
const LOOK_WOOL := 8
const LOOK_CARTS := 16
const LOOK_CHARIOTS := 32
const LOOK_STATE_CULT := 64
const LOOK_CHIEFDOM := 128
const LOOK_TAILORED := 256
const LOOK_MOULDBOARD := 512     # AGR-10 Heavy Plough
const LOOK_TILES := 1024         # CER-08 Fired Brick & Tile
const LOOK_IRON_ARMS := 2048     # WAR-08 Iron Weapons
const LOOK_COLONNADES := 4096    # STN-12 Ashlar & Columns
const LOOK_GRAFTING := 8192      # FOR-08 Grafting
const LOOK_KNIGHTS := 16384      # WAR-10 Heavy Cavalry
const LOOK_GUNPOWDER := 32768    # WAR-12 Gunpowder Weapons

## Bits of iron_looks (IronFrame.CivLooks): per civilization, the Iron projects that leave small props.
const IRON_CAMELS := 1      # HUS-09 Camels & Caravan Animals
const IRON_RELAYS := 2      # COM-08 Courier Relays
const IRON_BARRELS := 4     # WOD-07 Cooperage
const IRON_PLANKS := 8      # WOD-08 Frame & Crosscut Saws
const IRON_GLASS := 16      # CER-07 Glassblowing
const IRON_MUSKETS := 32    # WAR-13 Pike & Musket Drill: pikemen and musketeers
const IRON_RIFLES := 64     # WAR-14 Rifles & Artillery: riflemen and the field gun
# the Discovery chapter's small looks (docs/MVP/39 section 9), view only
const IRON_SCOPE := 128     # INQ-07 Telescope: a brass dome beside the learned society
const IRON_GLAZING := 256   # CER-11 plate glass: a glass lean-to on the garden
const IRON_PAMPHLETS := 512 # COM-11 newspapers: a broadsheet board by the print shop
const IRON_ENCLOSE := 1024  # AGR-12 four-course farming: hedged plots
const IRON_TURNPIKE := 2048 # TRN-10 turnpikes: a toll gate
const IRON_FLEETS := 4096   # HNT-12 offshore fleets: a lugger at the harbor and a bank at sea
const IRON_CANE := 8192     # FOD-10 sugar: cane fields
const IRON_CROPS := 16384   # FOR-10 the Columbian Exchange: new staples
const IRON_CHRONO := 32768  # WAY-10 chronometer: a navigator on the quay
const IRON_STEAM := 65536   # SEA-14 steamships: the lanes carry steamships (docs/MVP/46)
const IRON_STEEL_HULLS := 131072 # SEA-15: steel freighter replaces the steamship on sea lanes (docs/MVP/47)

const FLAG_RIVER := 1
const FLAG_LAKE := 2
const FLAG_SPRING := 4
const FLAG_SALMON := 8
const FLAG_WILDGRAIN := 16
const FLAG_COAST_ADJ := 32

const CIV_HEX := ["#E69F00", "#56B4E9", "#009E73", "#F0E442", "#0072B2", "#D55E00", "#CC79A7", "#4D4D4D"]

var width := 0
var height := 0
var tick := 0
var year := 0
var season := 0
var biome := PackedByteArray()
var elevation := PackedByteArray()
var flags := PackedInt32Array()
var owner := PackedInt32Array()
var claimant := PackedInt32Array()
var claim := PackedByteArray()
var visibility := PackedByteArray() # 0 unknown, 1 explored, 2 visible
var heights := PackedFloat32Array()
var camps: Array = []          # [tile, civ]
var beacons: Array = []        # [tile, civ]
var monuments := PackedInt32Array()     # stride 5: tile, civ, tick learned, population, id
var sea_tier := PackedInt32Array()       # per civilization: best boat known (0 none .. 4 outrigger)
var signal_civs := PackedInt32Array()    # per civilization: 1 when it keeps signal fires (COM-04)
var burn_learned := PackedInt32Array()   # per civilization: tick FIR-05 was learned, tick AGR-04 was learned (-1 = not yet)
var dog_civs := PackedInt32Array()      # per civilization: 0 no dogs, 1 dogs in the villages, 2 dogs also haul travois
var civ_looks := PackedInt32Array()     # per civilization: LOOK_* bits (ard plough, fallow, herders, wool, carts, chariots, temple, chief's hall, clothes)
var civ_charters := PackedInt32Array()  # viewer-known public Modern Charters, zero until contact or choice
var feast_learned := PackedInt32Array()  # per civilization: tick SOC-05 was learned (-1 = not yet)
var trail_meta := PackedInt32Array()     # stride 5: level, civ, trade, start, length
var trail_tiles := PackedInt32Array()    # flat tile list, -1 = unexplored or open water
# Faith & Fief overlays (docs/MVP/32 §7, §8.4 and §9; proposed). Empty until the frame supplies them, and nothing draws while they are. Each list is
# a table of rows and a flat tile list the rows index into, like trail_meta / trail_tiles; -1 is not used (the frame sends only tiles in sight).
var pilgrim_routes := PackedInt32Array()   # stride 5: route id, civ, start, length, flags (bit 0: the route ends at the Gothic Cathedral's settlement)
var pilgrim_tiles := PackedInt32Array()
var quarantine_links := PackedInt32Array() # stride 3: kind (0 route, 1 border), start, length
var quarantine_tiles := PackedInt32Array()
var spread_links := PackedInt32Array()     # stride 3: start, length, intensity (permille); a run goes from the source settlement's tile to the target's
var spread_tiles := PackedInt32Array()
var outbreaks := PackedInt32Array()        # stride 3: tile, intensity (permille), flags: bits 0-2 the sickness (1 fever, 2 flux, 3 pox, 4 plague; 0 is the gallery's), bits 3-4 where it came from (0 home-grown or unknown, 1 caught from another town, 2 by trade), bit 5 its second season
var outbreak_spreads := PackedInt32Array() # stride 4: from tile, to tile, kind | sickness << 4, seasons ago (0..12): the jumps of the last three years, oldest first
var sieges := PackedInt32Array()         # stride 6: settlement index in the sim, besieger civ, engines, seasons, wall integrity (permille), origin tile or -1
var terrace_tiles := PackedInt32Array()  # tiles of terraced fields (AGR-08)
var blockades := PackedInt32Array()      # stride 3: blockaded harbor's settlement index in the sim, blockader civ, blockader's origin settlement
var iron_looks := PackedInt32Array()   # per civilization: IRON_* bits
var tributes := PackedInt32Array()       # stride 2: overlord civ, subject civ
var leagues := PackedInt32Array()        # one civilization bit mask per league
var modern_blocs := PackedInt32Array()   # collective-security pact masks only (DIP-16)
var modern_fallout := PackedInt32Array() # stride 2: visible tile, fallout level (1..100)
var modern_reservoir := PackedInt32Array() # visible land tiles currently flooded by a Modern reservoir
var modern_soft_claim := PackedInt32Array() # stride 3: visible tile, projector civ, pressure (1..100)
var modern_highway_routes := PackedInt32Array() # stride 2: viewer-owned connected highway from/to tile pairs
var modern_highway_traffic := PackedInt32Array() # one fuel-backed vehicle-token count per connected highway
var modern_air_routes := PackedInt32Array() # stride 2: viewer-owned operational airfield from/to tile pairs
var modern_front_edges := PackedInt32Array() # stride 2: currently visible adjacent tile pairs with a DEF-12 front
var modern_strikes := PackedInt32Array() # stride 3: launch tile, target tile, successful strike tick; viewer-filtered simulation events
const MODERN_WORK_POWER_STATION := 1
const MODERN_WORK_POWER_STATION_OIL := 2
const MODERN_WORK_HYDRO_DAM := 4
const MODERN_WORK_OIL_WELL := 8
const MODERN_WORK_REFINERY := 16
const MODERN_WORK_REACTOR := 32
const MODERN_WORK_AIRFIELD := 64
const MODERN_WORK_STUDIO := 128
const MODERN_WORK_LABORATORY := 256
const MODERN_WORK_ENRICHMENT := 512
const MODERN_WORK_RADAR := 1024
const MODERN_WORK_INTELLIGENCE := 2048
const MODERN_WORK_ARC_FURNACE := 4096
const MODERN_SKYLINE_STATION_WORKING := 1
const MODERN_SKYLINE_REFINERY_FLARE := 2
const MODERN_SKYLINE_SKYSCRAPER := 4
const MODERN_SKYLINE_AIRFIELD := 8
const MODERN_SKYLINE_BROADCAST_MAST := 16
const MODERN_SKYLINE_REACTOR := 32
const MODERN_SKYLINE_LIT_GRID := 64
const MODERN_SKYLINE_SUBURB := 128
var road_meta := PackedInt32Array()      # stride 4: settlement index, start, length, bridged (paved roads to the capital, TRN-07)
var road_tiles := PackedInt32Array()     # flat tile list, -1 = a tile of someone else's road that is not in sight
var legends := {}                       # figure id (low 30 bits) -> plate text, for the viewer's living Legends (docs/MVP/40)
var figures := PackedInt32Array()       # stride 11: x, y, civ, age, activity, flags, tool rung, settlement, id, prev x, prev y (-1 = new)
var state_bytes := PackedByteArray()    # RGBA8 per tile: owner+1, claim, visibility (0/128/255), claimant+1
var overlay_bytes := PackedByteArray()  # RGBA8 per tile: food, forecast, method rung, method fallback
var e3_overlay_bytes := PackedByteArray() # RGBA8 per tile: deposit or clue marker, mine marker, cohesion band, compact/caravan
var forest_overlay := PackedByteArray() # visible ForestBand 0–3, zero elsewhere
var forest_fill := PackedByteArray()    # visible tiles' standing wood in sixteenths of a full stand (0–15); the trees drawn follow it
var supply_flows: Array = []          # settlement links: {from tile, to tile, kind, good, amount}
var camp_details := [] # [tile, civ, kind, parent, deposit, crew, built, minehead]
var ghosts := PackedInt32Array()        # stride 8: people who just left; fade out where they stood
var herds := PackedInt32Array()         # stride 7: x, y, species, animals, id, prev x, prev y (-1 = new)
var settlements: Array = []
var viewer_civ := -1                    # the civilization whose view this is (-1 sees everything)
var industry_active := false            # whether this frame carries the Industry-only settlement readout (docs/MVP/46 §9)
var modern_active := false              # Modern is live; its power network uses visible E8 structures and viewer-filtered town coverage
var modern_climate_active := false
var modern_climate_stress_percent := 0
var discovery_active := false           # whether this frame carries the Discovery-only settlement readout (a Discovery match is also a Fief one)
var disc_lanes := PackedInt32Array()        # Discovery ocean lanes, four ints each: from tile, to tile, civilization, volume permille (docs/MVP/39 §7.2)
var disc_capital_tile := -1               # the viewer's capital tile: where a colony's tether leads (docs/MVP/39 §7.3)
var disc_pits := {}                          # worked deep coal pits: tile -> 1 flooded, 2 pumped (docs/MVP/39 §4.1)
var disc_foundings := PackedInt32Array()    # tiles of colonies founded in the last few seconds: a beached caravel and settlers stand there (docs/MVP/39 §7.3)
var disc_wrecks := PackedInt32Array()       # voyages the viewer lost in the last season, two ints each: tile, age in ticks (docs/MVP/39 §7.1)
var disc_society_staffed := false          # the viewer's learned society has a scholar at work / its exchange house is staffed (docs/MVP/39 §8.1)
var disc_exchange_staffed := false
var disc_chronometer := false             # the viewer's realm holds a chronometer / a telescope / has resident embassies (bit c = civilization c)
var disc_telescope := false
var disc_embassy_mask := 0
var fief_active := false                # whether this frame carries the Fief-only settlement readout
var iron_work_ids: Array = []          # Iron works kinds in the order of each settlement's "ironWorks" counts (crane, windlass_well, ... castle, ...)
var core_district_ids: Array = []       # CoreDistrict names in the order used by each settlement's coreOuter rows
var plots := PackedInt32Array() # flat [tile, kind] pairs
var plot_kind := PackedInt32Array()   # -1 none, 0 field, 1 orchard
var reserved := PackedByteArray()     # tiles where wild vegetation is suppressed (settlements, plots)
var food_overlay := PackedByteArray() # 0 unknown/non-settlement, 1..4 food band
var forecast_overlay := PackedByteArray()
var method_overlay := PackedByteArray() # 0 none, 1+ best rung held by a visible/own worker
var method_fallback_overlay := PackedByteArray() # 255 where the visible worker knows a better but blocked rung

static var LOOKS_DEBUG: bool = "--looks-debug" in OS.get_cmdline_user_args()

## Whether a civilization knows the project behind a LOOK_* bit.
func has_look(civ: int, bit: int) -> bool:
	return civ >= 0 and civ < civ_looks.size() and (civ_looks[civ] & bit) != 0

## How many works of an Iron kind ("castle", "gatehouse" ...) a settlement dictionary shows; zero when the chapter is not Iron.
func iron_works(s: Dictionary, id: String) -> int:
	var works: Variant = s.get("ironWorks")
	if works == null:
		return 0
	var k := iron_work_ids.find(id)
	return int(works[k]) if k >= 0 and k < works.size() else 0

## Fief-only, viewer-filtered settlement values; returns an empty dictionary outside a Fief frame.
func fief_settlement(s: Dictionary) -> Dictionary:
	if not fief_active:
		return {}
	return {
		"water_mills": int(s.get("fiefWaterMillSources", 0)),
		"windmills": int(s.get("fiefWindmillSources", 0)),
		"power_hours_raw": int(s.get("fiefAvailablePowerHours", 0)),
		"grain_coverage_raw": int(s.get("fiefGrainCoverage", 0)),
		"sawing_used_raw": int(s.get("fiefSawingUsed", 0)),
		"craft_used_raw": int(s.get("fiefCraftUsed", 0)),
		"monks": int(s.get("fiefMonks", 0)),
		"monasteries": int(s.get("fiefMonasteries", 0)),
		"universities": int(s.get("fiefUniversities", 0)),
		"hospitals": int(s.get("fiefHospitals", 0)),
		"scholars": int(s.get("fiefScholars", 0)),
		"hospital_staffed": bool(s.get("fiefHospitalStaffed", false)),
		"concentric_castle": bool(s.get("fiefConcentricCastle", false)),
		"arsenal_stocked": bool(s.get("fiefArsenalStocked", false)),
	}

## Bits of a town's `cargo` mask (DiscoveryFrame.Cargo*): which E6 goods it really holds, each drawn as a crate.
const CARGO_COAL := 1
const CARGO_COKE := 2
const CARGO_GLASS := 4
const CARGO_PARTS := 8
const CARGO_ACID := 16
const CARGO_ALKALI := 32
const CARGO_PAMPHLETS := 64
const CARGO_INSTRUMENTS := 128
const CARGO_SUGAR := 256
const CARGO_COD := 512

## Discovery-only, viewer-filtered settlement values; returns an empty dictionary outside a Discovery frame.
## The Industry readout of one town (docs/MVP/46 §9): works at work, the pump house, institutes and lines, smoke, strikes and lamps. Empty outside an Industry match.
func industry_settlement(s: Dictionary) -> Dictionary:
	if not industry_active:
		return {}
	return {
		"watt": int(s.get("indWatt", 0)), "mills": int(s.get("indMills", 0)), "converters": int(s.get("indConverters", 0)), "generators": int(s.get("indGenerators", 0)),
		"teachers": int(s.get("indTeachers", 0)), "pollution": int(s.get("indPollution", 0)), "unrest": int(s.get("indUnrest", 0)), "strike": int(s.get("indStrike", 0)),
		"rail": int(s.get("indRail", 0)), "telegraph": int(s.get("indTelegraph", 0)), "cable": int(s.get("indCable", 0)), "lit": int(s.get("indLit", 0)),
		"sewer": int(s.get("indSewer", 0)), "terrace": int(s.get("indTerrace", 0)), "waterworks": int(s.get("indWaterworks", 0)),
		"polytechnic": int(s.get("indPolytechnic", 0)), "museum": int(s.get("indMuseum", 0)),
	}

## Modern-only, viewer-filtered town details (docs/MVP/42): zero coverage/stocks on rival towns are intentionally not inferred.
func modern_settlement(s: Dictionary) -> Dictionary:
	if not modern_active:
		return {}
	return {
		"grid": int(s.get("modernGrid", 0)), "cut_tile": int(s.get("modernGridCutTile", -1)),
		"crude": int(s.get("modernCrude", 0)),
		"fuel": int(s.get("modernFuel", 0)), "emissions": int(s.get("modernEmissions", 0)),
		"operations": int(s.get("modernOperating", 0)),
		"skyline": int(s.get("modernSkyline", 0)),
		"preview": bool(s.get("modernPreview", false)),
	}

func modern_skyline(modern: Dictionary, flag: int) -> bool:
	return (int(modern.get("skyline", 0)) & flag) != 0

func modern_working(modern: Dictionary, work_flag: int) -> bool:
	return (int(modern.get("operations", 0)) & work_flag) != 0

func discovery_settlement(s: Dictionary) -> Dictionary:
	if not discovery_active:
		return {}
	return {
		"coal_raw": int(s.get("discCoal", 0)),
		"colony": int(s.get("discColony", 0)),
		"engineers": int(s.get("discEngineers", 0)),
		"operatives": int(s.get("discOperatives", 0)),
		"garden_staffed": bool(s.get("discGardenStaffed", false)),
		"engines": int(s.get("discEngines", 0)),
		"ovens": int(s.get("discOvens", 0)),
		"factory_coverage_raw": int(s.get("discFactoryCoverage", 0)),
		"soot_raw": int(s.get("discSoot", 0)),
		"canal": bool(s.get("discCanal", false)),
		"fleet": bool(s.get("discFleet", false)),
		"cargo": int(s.get("discCargo", 0)),
		"crop": int(s.get("discCrop", 0)),
		"works": s.get("discWorks", PackedByteArray()),
	}

## State of one Discovery work of a town from its `works` bytes (docs/MVP/39 §8.1): {state: 0 none, 1 working, 2 queued, 3 dormant, 4 blocked, reason: int}. With no data (an older
## frame, a gallery) it answers none, so the caller falls back to its own reading.
static func disc_work(works: PackedByteArray, kind: int) -> Dictionary:
	if kind < 0 or kind >= works.size():
		return {"state": 0, "reason": 0}
	var packed := int(works[kind])
	return {"state": packed & 7, "reason": packed >> 3}

## The siege of a settlement (by its index in the sim): [besieger, engines, seasons, integrity permille, origin tile], or empty when it is not besieged.
func siege_of(sim_index: int) -> Array:
	for i in range(0, sieges.size(), 6):
		if sieges[i] == sim_index:
			return [sieges[i + 1], sieges[i + 2], sieges[i + 3], sieges[i + 4], sieges[i + 5]]
	return []

## The civilizations blockading a harbor (by the settlement's index in the sim), one entry per blockade.
func blockaders_of(sim_index: int) -> Array:
	var out := []
	for i in range(0, blockades.size(), 3):
		if blockades[i] == sim_index:
			out.append(blockades[i + 1])
	return out

## Whether a civilization has a small-prop look of the Iron Age (an IRON_* bit).
## The share, in percent, of a settlement's fighters holding a crossbow (kind 0), a longbow (1) or the war bow (2): what the sim's frame says it holds (docs/MVP/36).
## `--looks-debug` pretends every settlement holds some of each so the figures can be inspected.
func bow_pct(home: int, kind: int) -> int:
	if LOOKS_DEBUG:
		return [25, 25, 10][kind]
	if home < 0 or home >= settlements.size():
		return 0
	var bows = settlements[home].get("bows")
	return int(bows[kind]) if bows is Array or bows is PackedInt32Array else 0

## The share, in percent, of a settlement's fighters holding a musket (WAR-13, Discovery): what the frame says it holds, so the drilled levy's look follows the stock and
## not just the project. `--looks-debug` pretends every settlement holds some, so the musketeer can be inspected.
func musket_pct(home: int) -> int:
	if LOOKS_DEBUG:
		return 30
	if home < 0 or home >= settlements.size():
		return 0
	return int(settlements[home].get("muskets", 0))

## The bow mesh a civilization's fighters carry, from the bows its visible settlements hold: the crossbow when crossbows lead, else the longbow (which also stands
## for the war bow of Archery Warfare); empty when none holds a bow.
func civ_bow_mesh(civ: int) -> String:
	var cb := 0
	var lb := 0
	for si in settlements.size():
		if int(settlements[si].get("civ", -1)) != civ:
			continue
		cb += bow_pct(si, 0)
		lb += bow_pct(si, 1) + bow_pct(si, 2)
	if cb + lb <= 0:
		return ""
	return "person_crossbow" if cb >= lb else "person_longbow"

func has_iron_look(civ: int, bit: int) -> bool:
	return civ >= 0 and civ < iron_looks.size() and (iron_looks[civ] & bit) != 0

## Whether a civilization pays tribute (is a subject) and to whom (the overlord, or -1).
func overlord_of(civ: int) -> int:
	for i in range(0, tributes.size(), 2):
		if tributes[i + 1] == civ:
			return tributes[i]
	return -1

## Whether a civilization sits in a league.
func in_league(civ: int) -> bool:
	for m in leagues:
		if (int(m) >> civ) & 1 == 1:
			return true
	return false

func in_modern_bloc(civ: int) -> bool:
	if civ < 0 or civ >= 8:
		return false
	for m in modern_blocs:
		if (int(m) >> civ) & 1 == 1:
			return true
	return false

static func civ_color(civ: int) -> Color:
	if civ < 0:
		return Color(0.6, 0.6, 0.6)
	return Color(CIV_HEX[civ % 8])

func load_json(path: String) -> bool:
	var f := FileAccess.open(path, FileAccess.READ)
	if f == null:
		push_error("cannot open " + path)
		return false
	return load_frame_data(JSON.parse_string(f.get_as_text()), true)

## Reads the typed MatchFrame bridge payload. Static world arrays are present only
## on initial load; later payloads update viewer-filtered state in place.
func load_frame_data(value: Variant, include_world: bool = false) -> bool:
	if not value is Dictionary:
		push_error("invalid MatchFrame payload")
		return false
	var d: Dictionary = value
	if include_world:
		iron_work_ids = d.ironWorkIds if d.has("ironWorkIds") else []
		core_district_ids = d.coreDistrictIds if d.has("coreDistrictIds") else []
		width = int(d.width)
		height = int(d.height)
		biome = _byte_array(d.biome)
		elevation = _byte_array(d.elevation)
		flags = _int_array(d.flags)
		plot_kind.resize(width * height)
		reserved.resize(width * height)
		_compute_heights()
	elif width == 0 or height == 0:
		push_error("MatchFrame update arrived before initial world data")
		return false
	viewer_civ = int(d.viewerCiv) if d.has("viewerCiv") else -1
	fief_active = bool(d.get("fiefActive", false))
	discovery_active = bool(d.get("discoveryActive", false))
	industry_active = bool(d.get("industryActive", false))
	modern_active = bool(d.get("modernActive", false))
	modern_climate_active = bool(d.get("modernClimateActive", false))
	modern_climate_stress_percent = int(d.get("modernClimateStressPercent", 0))
	if d.has("outbreaks"):
		outbreaks = d.outbreaks
	if d.has("spreads"):
		outbreak_spreads = d.spreads
	disc_lanes = d.get("discLanes", PackedInt32Array())
	disc_capital_tile = int(d.get("discCapitalTile", -1))
	disc_pits.clear()
	var pits: PackedInt32Array = d.get("discPits", PackedInt32Array())
	for pi in range(0, pits.size() - 1, 2):
		disc_pits[pits[pi]] = pits[pi + 1]
	disc_wrecks = d.get("discWrecks", PackedInt32Array())
	disc_foundings = d.get("discFoundings", PackedInt32Array())
	disc_society_staffed = bool(d.get("discSocietyStaffed", false))
	disc_exchange_staffed = bool(d.get("discExchangeStaffed", false))
	disc_chronometer = bool(d.get("discChronometer", false))
	disc_telescope = bool(d.get("discTelescope", false))
	disc_embassy_mask = int(d.get("discEmbassyMask", 0))
	tick = int(d.tick)
	year = int(d.year)
	season = int(d.seasonOfYear)
	food_overlay = _byte_array(d.foodOverlay) if d.has("foodOverlay") else PackedByteArray()
	forecast_overlay = _byte_array(d.forecastOverlay) if d.has("forecastOverlay") else PackedByteArray()
	method_overlay = _byte_array(d.methodOverlay) if d.has("methodOverlay") else PackedByteArray()
	method_fallback_overlay = _byte_array(d.methodFallbackOverlay) if d.has("methodFallbackOverlay") else PackedByteArray()
	claim = _byte_array(d.claim)
	visibility = _byte_array(d.visibility) if d.has("visibility") else PackedByteArray()
	if visibility.is_empty():
		visibility.resize(width * height)
		visibility.fill(2)
	owner = _int_array(d.owner)
	claimant = _int_array(d.claimant) if d.has("claimant") else owner.duplicate()
	if claim.size() != width * height or visibility.size() != width * height:
		push_error("MatchFrame tile arrays have the wrong size")
		return false
	camps.clear()
	var ct: PackedInt32Array = _int_array(d.camps)
	var cc: PackedInt32Array = _int_array(d.campCiv)
	for i in ct.size():
		camps.append([int(ct[i]), int(cc[i])])
	beacons.clear()
	if d.has("beacons"):
		var bt: PackedInt32Array = _int_array(d.beacons)
		var bc: PackedInt32Array = _int_array(d.beaconCiv)
		for i in bt.size():
			beacons.append([int(bt[i]), int(bc[i])])
	monuments = _int_data(d.monuments, 5) if d.has("monuments") else PackedInt32Array()
	sea_tier = _int_data(d.seaTier, 1) if d.has("seaTier") else PackedInt32Array()
	signal_civs = _int_data(d.signalCivs, 1) if d.has("signalCivs") else PackedInt32Array()
	burn_learned = _int_data(d.burnLearned, 1) if d.has("burnLearned") else PackedInt32Array()
	feast_learned = _int_data(d.feastLearned, 1) if d.has("feastLearned") else PackedInt32Array()
	dog_civs = _int_data(d.dogCivs, 1) if d.has("dogCivs") else PackedInt32Array()
	civ_looks = _int_data(d.civLooks, 1) if d.has("civLooks") else PackedInt32Array()
	civ_charters = _int_data(d.civCharters, 1) if d.has("civCharters") else PackedInt32Array()
	if LOOKS_DEBUG:
		# --looks-debug: every civilization knows every look, so the visuals can be inspected without researching them
		civ_looks.resize(8)
		civ_looks.fill(65535)
	trail_meta = _int_data(d.trailMeta, 5) if d.has("trailMeta") else PackedInt32Array()
	trail_tiles = _int_data(d.trailTiles, 1) if d.has("trailTiles") else PackedInt32Array()
	sieges = _int_data(d.sieges, 6) if d.has("sieges") else PackedInt32Array()
	terrace_tiles = _int_data(d.terraceTiles, 1) if d.has("terraceTiles") else PackedInt32Array()
	blockades = _int_data(d.blockades, 3) if d.has("blockades") else PackedInt32Array()
	iron_looks = _int_data(d.ironLooks, 1) if d.has("ironLooks") else PackedInt32Array()
	if LOOKS_DEBUG:
		iron_looks.resize(8)
		iron_looks.fill(65535)
	tributes = _int_data(d.tributes, 2) if d.has("tributes") else PackedInt32Array()
	leagues = _int_data(d.leagues, 1) if d.has("leagues") else PackedInt32Array()
	modern_blocs = _int_data(d.modernBlocs, 1) if d.has("modernBlocs") else PackedInt32Array()
	modern_fallout = _int_data(d.modernFallout, 2) if d.has("modernFallout") else PackedInt32Array()
	modern_reservoir = _int_data(d.modernReservoir, 1) if d.has("modernReservoir") else PackedInt32Array()
	modern_soft_claim = _int_data(d.modernSoftClaim, 3) if d.has("modernSoftClaim") else PackedInt32Array()
	modern_highway_routes = _int_data(d.modernHighwayRoutes, 2) if d.has("modernHighwayRoutes") else PackedInt32Array()
	modern_highway_traffic = _int_data(d.modernHighwayTraffic, 1) if d.has("modernHighwayTraffic") else PackedInt32Array()
	modern_air_routes = _int_data(d.modernAirRoutes, 2) if d.has("modernAirRoutes") else PackedInt32Array()
	modern_front_edges = _int_data(d.modernFrontEdges, 2) if d.has("modernFrontEdges") else PackedInt32Array()
	modern_strikes = _int_data(d.modernStrikes, 3) if d.has("modernStrikes") else PackedInt32Array()
	road_meta = _int_data(d.roadMeta, 4) if d.has("roadMeta") else PackedInt32Array()
	road_tiles = _int_data(d.roadTiles, 1) if d.has("roadTiles") else PackedInt32Array()
	figures = _int_data(d.figures, 11)
	legends = d.legends if d.has("legends") else {}
	ghosts = _int_data(d.ghosts, 8) if d.has("ghosts") else PackedInt32Array()
	state_bytes = d.stateBytes if d.has("stateBytes") else PackedByteArray()
	overlay_bytes = d.overlayBytes if d.has("overlayBytes") else PackedByteArray()
	e3_overlay_bytes = d.e3OverlayBytes if d.has("e3OverlayBytes") else PackedByteArray()
	forest_overlay = _byte_array(d.forestOverlay) if d.has("forestOverlay") else PackedByteArray()
	forest_fill = _byte_array(d.forestFill) if d.has("forestFill") else PackedByteArray()
	supply_flows = d.supplyFlows if d.has("supplyFlows") else []
	camp_details.clear()
	if d.has("campKind"):
		var ck := _int_array(d.campKind)
		var cp := _int_array(d.campParent)
		var cd := _int_array(d.campDeposit)
		var cr := _int_array(d.campCrew)
		var cb := _int_array(d.campBuilt)
		var cm := _int_array(d.campMineHead)
		for i in camps.size():
			camp_details.append([int(camps[i][0]), int(camps[i][1]), int(ck[i]), int(cp[i]), int(cd[i]), int(cr[i]), int(cb[i]), int(cm[i])])
	herds = _int_data(d.herds, 7)
	settlements = d.settlements
	for settlement in settlements:
		if not settlement.has("coreFront"):
			settlement["coreFront"] = 255
		if not settlement.has("coreOuter"):
			settlement["coreOuter"] = []
	plots = _int_data(d.plots, 2)
	plot_kind.fill(-1)
	for i in range(0, plots.size(), 2):
		plot_kind[plots[i]] = plots[i + 1]
	reserved.fill(0)
	for s in settlements:
		var t := int(s.tile)
		if t < 0 or t >= reserved.size():
			continue
		reserved[t] = 2
		for nb in neighbours(t):
			if nb >= 0 and reserved[nb] == 0:
				reserved[nb] = 1
	for i in range(0, plots.size(), 2):
		reserved[plots[i]] = 3
	return true

func _byte_array(value: Variant) -> PackedByteArray:
	if value is PackedByteArray:
		return value
	if value is String:
		return Marshalls.base64_to_raw(value)
	var result := PackedByteArray()
	for v in value:
		result.append(int(v))
	return result

func _int_array(value: Variant) -> PackedInt32Array:
	if value is PackedInt32Array:
		return value
	var result := PackedInt32Array()
	for v in value:
		result.append(int(v))
	return result

func _int_data(value: Variant, stride: int) -> PackedInt32Array:
	if value is PackedInt32Array:
		return value
	var result := PackedInt32Array()
	if value is Array and not value.is_empty() and value[0] is Array:
		for row in value:
			for v in row:
				result.append(int(v))
	else:
		for v in value:
			result.append(int(v))
	if stride > 0 and result.size() % stride != 0:
		push_error("MatchFrame packed array has an invalid stride")
	return result

# ---------------------------------------------------------------- geometry

func tile_xy(t: int) -> Vector2i:
	return Vector2i(t % width, t / width)

func tile_center(t: int) -> Vector2:
	var x := t % width
	var y := t / width
	return Vector2(x + 0.5 + (0.5 if (y & 1) == 1 else 0.0), (y + 0.5) * S)

func map_to_world2(mx: float, my: float) -> Vector2:
	return Vector2(mx / MAP_UNITS, my / MAP_UNITS * S)

## Corner i of a pointy-top hex (i = 0 is east-north, clockwise in screen space with Z down).
static func corner(i: int) -> Vector2:
	var a := deg_to_rad(60.0 * i - 30.0)
	return Vector2(cos(a), sin(a)) * R

## Neighbour across edge i (edge i joins corner i and corner i+1).
func neighbour(t: int, i: int) -> int:
	var x := t % width
	var y := t / width
	var odd := (y & 1) == 1
	var nx := x
	var ny := y
	match i:
		0: nx = x + 1
		1:
			ny = y + 1
			nx = x + (1 if odd else 0)
		2:
			ny = y + 1
			nx = x + (0 if odd else -1)
		3: nx = x - 1
		4:
			ny = y - 1
			nx = x + (0 if odd else -1)
		5:
			ny = y - 1
			nx = x + (1 if odd else 0)
	if nx < 0 or ny < 0 or nx >= width or ny >= height:
		return -1
	return ny * width + nx

func neighbours(t: int) -> Array:
	var r := []
	for i in 6:
		r.append(neighbour(t, i))
	return r

## Tile whose centre is nearest to a world-space XZ point.
func tile_at(p: Vector2) -> int:
	var ry := int(floor(p.y / S))
	var best := -1
	var bd := 1e9
	for yy in range(ry - 1, ry + 2):
		if yy < 0 or yy >= height:
			continue
		var off := 0.5 if (yy & 1) == 1 else 0.0
		var q := p.x - off
		var cx := int(floor(q))
		# Centres in a row are one unit apart, so only the nearest column can
		# win. At exact ties keep the lower column, matching the old ascending scan.
		var xx := int(ceil(q)) - 1
		if xx < 0:
			if cx + 1 < 0:
				continue
			xx = 0
		elif xx >= width:
			if cx - 1 >= width:
				continue
			xx = width - 1
		var dx := xx + 0.5 + off - p.x
		var dz := (yy + 0.5) * S - p.y
		var d := dx * dx + dz * dz
		if d < bd:
			bd = d
			best = yy * width + xx
	return best

func height_at(p: Vector2) -> float:
	var t := tile_at(p)
	return heights[t] if t >= 0 else -0.6

func is_water(t: int) -> bool:
	return t < 0 or biome[t] <= Biome.COAST

func is_land(t: int) -> bool:
	return t >= 0 and biome[t] > Biome.COAST

# ---------------------------------------------------------------- heights

const STEP := 0.1

func _compute_heights() -> void:
	var n := width * height
	heights.resize(n)
	for t in n:
		heights[t] = base_height(t)
	# beaches: land next to the sea sits low so the shore reads as a gentle step
	for t in n:
		if biome[t] > Biome.COAST and biome[t] < Biome.MOUNTAIN:
			for nb in neighbours(t):
				if nb >= 0 and biome[nb] <= Biome.COAST:
					heights[t] = minf(heights[t], 0.08)
					break

func base_height(t: int) -> float:
	var b := biome[t]
	var e := float(elevation[t])
	if b == Biome.OCEAN:
		return -0.7
	if b == Biome.COAST:
		return -0.14
	if b == Biome.MOUNTAIN:
		return snappedf(1.0 + (e - 183.0) / 42.0 * 0.3, STEP)
	if b == Biome.PEAK:
		return snappedf(1.3 + (e - 226.0) / 14.0 * 0.2, STEP)
	var lv := 0.08 + clampf((e - 70.0) / 112.0, 0.0, 1.0) * 0.85
	return maxf(0.08, snappedf(lv, STEP))

## Deterministic hash in [0,1) for procedural variety.
static func hash01(a: int, b: int = 0, c: int = 0) -> float:
	var h := (a * 374761393 + b * 668265263 + c * 2147483647 + 1013904223) & 0x7fffffff
	h = ((h ^ (h >> 13)) * 1274126177) & 0x7fffffff
	h = h ^ (h >> 16)
	return float(h & 0xffffff) / 16777216.0
