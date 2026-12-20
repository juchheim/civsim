## The production low-poly renderer. C# owns the simulation and supplies immutable
## viewer-filtered MatchFrame snapshots; this script only builds and updates visuals.
extends Node3D

const M7WorldData = preload("res://Renderer/LowPoly3D/Scripts/world_data.gd")
const M7MeshKit = preload("res://Renderer/LowPoly3D/Scripts/mesh_kit.gd")
const M7WorldBuilder = preload("res://Renderer/LowPoly3D/Scripts/world_builder.gd")
const M7ZigguratRig = preload("res://Renderer/LowPoly3D/Scripts/zig_rig.gd")
const M7WarRig = preload("res://Renderer/LowPoly3D/Scripts/war_rig.gd")
const M7DiscoveryRig = preload("res://Renderer/LowPoly3D/Scripts/discovery_rig.gd")
const M7ModernRig = preload("res://Renderer/LowPoly3D/Scripts/modern_rig.gd")
const M7ModernWorldLayer = preload("res://Renderer/LowPoly3D/Scripts/world_layer.gd")
const M7SkirmishRig = preload("res://Renderer/LowPoly3D/Scripts/skirmish_rig.gd")
const M7FiefOverlay = preload("res://Renderer/LowPoly3D/Scripts/fief_overlay.gd")
const M7LaneOverlay = preload("res://Renderer/LowPoly3D/Scripts/lane_overlay.gd")
const M7ColonyOverlay = preload("res://Renderer/LowPoly3D/Scripts/colony_overlay.gd")

var world: M7WorldData
var kit: M7MeshKit
var mats := {}
var builder: M7WorldBuilder
var world_root: Node3D
var camera: Camera3D
var sun: DirectionalLight3D
var environment: Environment
var camera_attributes: CameraAttributesPractical
var state_image: Image
var state_texture: ImageTexture
var overlay_image: Image
var overlay_texture: ImageTexture
var e3_overlay_image: Image
var e3_overlay_texture: ImageTexture
var forest_overlay_image: Image
var forest_overlay_texture: ImageTexture
var beacon_site_image: Image
var beacon_site_texture: ImageTexture
var overlay_mode := 0 # 0 none, 1 claims, 2 food, 3 methods, 4 deposits, 5 trade, 6 cohesion, 7 forest
var beacon_preview_tile := -1
var hearth_fx_by_tile := {}
var last_season := -1
var season_lock := -1                  # dev aid for scenarios: show this season whatever the date (-1 follows the frame)
var signal_rig: M7SignalRig
var burn_rig: M7BurnRig
var feast_rig: M7FeastRig
var dog_rig: M7DogRig
var farm_rig: M7FarmRig
var colony_overlay: M7ColonyOverlay     # Discovery colonies: pennant, state ring, tether, founding and breakaway (docs/MVP/39 §7.3); draws nothing until the frame has the data
var lane_overlay: M7LaneOverlay         # Discovery ocean lanes, their ship tokens and wrecks (docs/MVP/39 §7.2); draws nothing until the frame has the data
var fief_overlay: M7FiefOverlay        # Faith & Fief pilgrim routes, quarantine and spread (docs/MVP/32); draws nothing until the frame has the data
var skirmish_rig: M7SkirmishRig
var zig_rig: M7ZigguratRig
var war_rig: M7WarRig
var discovery_rig: M7DiscoveryRig
var world_layer: M7ModernWorldLayer    # Modern world layer: Charter badges, soft-claim, fallout, bloc pennants and strike effects are wired to viewer-filtered frame data (docs/MVP/47 §5)
var modern_rig: M7ModernRig            # Modern operating works and routes: smoke, pumpjacks, aircraft, traffic, radar, masts, city glow and the owner's launch (docs/MVP/47 §7)
var golden_hour := false
var camera_focus := Vector3.ZERO
var camera_distance := 40.0
var regional_render_scale_active := false
var _render_tick_profile_max_usec := 0
var _render_tick_profile_parts: Dictionary = {}

func setup_frame(frame_data: Dictionary) -> void:
	M7BurnRig.install_empty()
	world = M7WorldData.new()
	if not world.load_frame_data(frame_data, true):
		push_error("Could not read initial MatchFrame")
		return
	kit = M7MeshKit.new()
	_make_state_texture()
	_make_overlay_texture()
	_make_beacon_site_texture()
	_make_materials()
	_make_environment()
	_make_camera()
	_make_grade_overlay()
	RenderingServer.global_shader_parameter_set("map_lat", Vector2(world.height * M7WorldData.S * 0.5, world.height * M7WorldData.S * 0.5))
	builder = M7WorldBuilder.new(world, kit, mats)
	world_root = builder.build()
	add_child(world_root)
	signal_rig = M7SignalRig.new(builder, world_root, Callable(self, "_make_smoke"))
	signal_rig.sync()
	burn_rig = M7BurnRig.new(builder, world_root, Callable(self, "_make_smoke"))
	burn_rig.sync(float(world.tick))
	burn_rig.set_corridors(builder.trail_polys)
	builder.trails_changed = false
	feast_rig = M7FeastRig.new(builder, world_root)
	feast_rig.sync(float(world.tick))
	dog_rig = M7DogRig.new(builder, world_root)
	dog_rig.sync()
	farm_rig = M7FarmRig.new(builder, world_root)
	farm_rig.sync()
	fief_overlay = M7FiefOverlay.new(builder, world_root)
	fief_overlay.sync()
	lane_overlay = M7LaneOverlay.new(builder, world_root)
	lane_overlay.smoke_factory = Callable(self, "_make_smoke")
	colony_overlay = M7ColonyOverlay.new(builder, world_root)
	skirmish_rig = M7SkirmishRig.new(builder, world_root)
	zig_rig = M7ZigguratRig.new(builder, world_root, Callable(self, "_make_smoke"))
	zig_rig.sync()
	war_rig = M7WarRig.new(builder, world_root, Callable(self, "_make_smoke"))
	war_rig.sync()
	discovery_rig = M7DiscoveryRig.new(builder, world_root, Callable(self, "_make_smoke"))
	modern_rig = M7ModernRig.new(builder, world_root, Callable(self, "_make_smoke"))
	modern_rig.sync(builder.modern_works)
	world_layer = M7ModernWorldLayer.new(builder, world_root)
	world_layer.camera = camera
	_apply_season(world.season)
	_set_villages()
	_sync_hearth_fx()
	print("M7a low-poly world built: ", builder.stats)

## Public Charter badges and contact-filtered pact membership come from the frame. Fallout is sent only for currently visible tiles.
func _modern_world_data() -> Dictionary:
	var badges: Array = []
	var blocs: Array = []
	var fallout: Array = []
	var reservoir: Array = []
	var halo: Array = []
	var strikes: Array = []
	for s in world.settlements:
		var civ := int(s.get("civ", -1))
		var settlement_tile := int(s.get("tile", -1))
		if settlement_tile < 0 or settlement_tile >= world.width * world.height:
			continue
		var settlement_centre := world.tile_center(settlement_tile)
		var settlement_pos := Vector3(settlement_centre.x, maxf(world.height_at(settlement_centre), 0.0), settlement_centre.y)
		if civ >= 0 and civ < world.civ_charters.size():
			var charter := int(world.civ_charters[civ])
			if charter > 0:
				badges.append({"pos": settlement_pos, "tile": settlement_tile, "charter": charter, "remembered": bool(s.get("remembered", false))})
		if world.in_modern_bloc(civ):
			var color := M7WorldData.civ_color(civ)
			blocs.append({"pos": settlement_pos, "tint": Color(color.r, color.g, color.b, 0.85)})
	for i in range(0, world.modern_fallout.size(), 2):
		var fallout_tile := int(world.modern_fallout[i])
		if fallout_tile < 0 or fallout_tile >= world.width * world.height or world.visibility[fallout_tile] != 2:
			continue
		var fallout_centre := world.tile_center(fallout_tile)
		var fallout_pos := Vector3(fallout_centre.x, maxf(world.height_at(fallout_centre), 0.0), fallout_centre.y)
		fallout.append({"pos": fallout_pos, "level": int(world.modern_fallout[i + 1])})
	for tile in world.modern_reservoir:
		var reservoir_tile := int(tile)
		if reservoir_tile < 0 or reservoir_tile >= world.width * world.height or world.visibility[reservoir_tile] != 2:
			continue
		var reservoir_centre := world.tile_center(reservoir_tile)
		var reservoir_pos := Vector3(reservoir_centre.x, maxf(world.height_at(reservoir_centre), 0.0), reservoir_centre.y)
		reservoir.append({"pos": reservoir_pos})
	for i in range(0, world.modern_soft_claim.size(), 3):
		var halo_tile := int(world.modern_soft_claim[i])
		var projector := int(world.modern_soft_claim[i + 1])
		if halo_tile < 0 or halo_tile >= world.width * world.height or projector < 0 or projector >= 8:
			continue
		var halo_centre := world.tile_center(halo_tile)
		var halo_pos := Vector3(halo_centre.x, maxf(world.height_at(halo_centre), 0.0), halo_centre.y)
		var halo_color := M7WorldData.civ_color(projector)
		halo.append({"pos": halo_pos, "tint": Color(halo_color.r, halo_color.g, halo_color.b, 0.55), "strength": float(world.modern_soft_claim[i + 2]) / 100.0})
	for i in range(0, world.modern_strikes.size(), 3):
		var from_tile := int(world.modern_strikes[i])
		var to_tile := int(world.modern_strikes[i + 1])
		if from_tile < 0 or from_tile >= world.width * world.height or to_tile < 0 or to_tile >= world.width * world.height:
			continue
		var from_centre := world.tile_center(from_tile)
		var to_centre := world.tile_center(to_tile)
		var from_pos := Vector3(from_centre.x, maxf(world.height_at(from_centre), 0.0), from_centre.y)
		var to_pos := Vector3(to_centre.x, maxf(world.height_at(to_centre), 0.0), to_centre.y)
		strikes.append({"from": from_pos, "to": to_pos, "t0": float(world.modern_strikes[i + 2]) * 0.1})
	var data := {}
	if not badges.is_empty(): data["badges"] = badges
	if not blocs.is_empty(): data["blocs"] = blocs
	if not fallout.is_empty(): data["fallout"] = fallout
	if not reservoir.is_empty(): data["reservoir"] = reservoir
	if not halo.is_empty(): data["halo"] = halo
	if not strikes.is_empty(): data["strikes"] = strikes
	return data

## Briefly lift the chosen Charter pip over the capital after the Council seal moment.
func raise_charter_badge(tile: int, charter: int) -> void:
	if world_layer != null:
		world_layer.raise_charter_badge(tile, charter)

## The viewer's overseas colonies (docs/MVP/39 §7.3): a pennant, a state ring when strained or blockaded, and a tether to the capital. The sim's colony state
## (0 none, 1 content, 2 strained, 3 blockaded, 4 independent) says which; a colony that has broken away keeps its place in the list as state 4: the pennant is struck, the
## Free Folk flag flies and a pulse spreads. A founding shows a beached caravel and settlers for a few seconds.
func _sync_colonies() -> void:
	var colonies: Array = []
	if world.discovery_active:
		var capital := world.tile_center(world.disc_capital_tile) if world.disc_capital_tile >= 0 else Vector2.ZERO
		for s in world.settlements:
			var state := int(world.discovery_settlement(s).get("colony", 0))
			if state <= 0 or bool(s.get("remembered", false)):
				continue
			var pos := world.tile_center(int(s.tile))
			colonies.append({"pos": pos, "capital": capital if world.disc_capital_tile >= 0 else pos, "civ": int(s.civ), "state": state})
	# a founding Moment (docs/MVP/39 §7.3): the frame lists the tiles of colonies landed in the last few seconds; a caravel is hauled up on each shore and settlers stand by it
	var foundings: Array = []
	var fd := world.disc_foundings
	for i in fd.size():
		var at := int(fd[i])
		foundings.append({"pos": world.tile_center(at), "yaw": M7WorldData.hash01(at, 53) * TAU, "civ": maxi(world.viewer_civ, 0)})
	colony_overlay.sync(colonies, foundings)

## Ocean lanes from the Discovery frame (docs/MVP/39 §7.2): a dashed arc between the two harbors of each deep-ocean trade route, a caravel on it (two on a busy one).
## Only what the frame lists is drawn; nothing is invented.
func _sync_ocean_lanes() -> void:
	var lanes: Array = []
	var tokens: Array = []
	var flat := world.disc_lanes
	for i in range(0, flat.size() - 3, 4):
		var volume := clampf(float(flat[i + 3]) / 1000.0, 0.15, 1.0)
		var lane_index := lanes.size()
		lanes.append({"from": world.tile_center(int(flat[i])), "to": world.tile_center(int(flat[i + 1])), "civ": int(flat[i + 2]), "volume": volume, "age": 0, "bulge": 0.8})
		# SEA-15 freighters supersede steamships in Modern; SEA-14 steamships supersede caravels in Industry.
		var civ := int(flat[i + 2])
		var ship := "caravel"
		if world.modern_active and world.has_iron_look(civ, M7WorldData.IRON_STEEL_HULLS):
			ship = "steel_freighter"
		elif world.industry_active and world.has_iron_look(civ, M7WorldData.IRON_STEAM):
			ship = "steamship"
		tokens.append({"lane": lane_index, "phase": fposmod(0.37 * lane_index, 1.0), "dir": 1, "kind": ship})
		if volume > 0.6:
			tokens.append({"lane": lane_index, "phase": fposmod(0.37 * lane_index + 0.5, 1.0), "dir": -1, "kind": ship})
	# a wreck where the viewer's voyage was lost in the last season (docs/MVP/39 §7.1): the frame lists the tile and how many ticks ago
	var wrecks: Array = []
	var wr := world.disc_wrecks
	for i in range(0, wr.size() - 1, 2):
		wrecks.append({"pos": world.tile_center(int(wr[i])), "seed": int(wr[i])})
	lane_overlay.sync(lanes, tokens, wrecks)

func update_frame(frame_data: Dictionary) -> void:
	var started := Time.get_ticks_usec()
	if world == null or builder == null or not world.load_frame_data(frame_data):
		return
	var loaded := Time.get_ticks_usec()
	_update_state_texture()
	_update_overlay_texture()
	_update_e3_overlay_texture()
	_update_forest_overlay_texture()
	var tile_state := Time.get_ticks_usec()
	_apply_season(season_lock if season_lock >= 0 else world.season)
	if mats.has("terrain"):
		mats.terrain.set_shader_parameter("overlay_forecast", 1.0 if world.season >= 2 else 0.0)
	var structures_changed := builder.update_frame()
	if world.modern_active:
		set_climate(float(world.modern_climate_stress_percent))
	if builder.trails_changed:
		builder.trails_changed = false
		burn_rig.set_corridors(builder.trail_polys)
	signal_rig.sync()
	dog_rig.sync()
	farm_rig.sync()
	fief_overlay.sync()
	zig_rig.sync()
	war_rig.sync()
	if discovery_rig != null and not discovery_rig.demo:
		discovery_rig.sync(builder.disc_works + builder.disc_mines)
	if modern_rig != null and not modern_rig.demo:
		modern_rig.sync(builder.modern_works)
	if world_layer != null and not world_layer.demo:
		world_layer.sync(_modern_world_data() if world.modern_active else {})
	if lane_overlay != null and not lane_overlay.demo:
		_sync_ocean_lanes()
	if colony_overlay != null and not colony_overlay.demo:
		_sync_colonies()
	var built := Time.get_ticks_usec()
	_set_villages()
	if structures_changed:
		_sync_hearth_fx()
	if "--perf-debug" in OS.get_cmdline_user_args():
		print("M7A_FRAME_GDSCRIPT load=", (loaded - started) / 1000.0,
			" tile_state=", (tile_state - loaded) / 1000.0,
			" scene=", (built - tile_state) / 1000.0,
			" rest=", (Time.get_ticks_usec() - built) / 1000.0)

## The host's smooth simulation tick, every frame: the megalith's raising is played from it.
func set_render_tick(tick: float, profile: bool = false) -> void:
	var profile_started := Time.get_ticks_usec() if profile else 0
	var phase_started := profile_started
	var parts: Dictionary = {}
	if builder != null and builder.rig != null:
		builder.rig.update(tick)
		if profile:
			parts["monument"] = Time.get_ticks_usec() - phase_started
			phase_started = Time.get_ticks_usec()
	if burn_rig != null:
		burn_rig.sync(tick)
		if profile:
			parts["burn_sync"] = Time.get_ticks_usec() - phase_started
			phase_started = Time.get_ticks_usec()
		burn_rig.update(tick)
		if profile:
			parts["burn_update"] = Time.get_ticks_usec() - phase_started
			phase_started = Time.get_ticks_usec()
	if feast_rig != null:
		feast_rig.sync(tick)
		if profile:
			parts["feast_sync"] = Time.get_ticks_usec() - phase_started
			phase_started = Time.get_ticks_usec()
		feast_rig.update(tick)
		if profile:
			parts["feast_update"] = Time.get_ticks_usec() - phase_started
			phase_started = Time.get_ticks_usec()
	if dog_rig != null:
		dog_rig.update(tick)
		if profile:
			parts["dog_update"] = Time.get_ticks_usec() - phase_started
			phase_started = Time.get_ticks_usec()
	if farm_rig != null:
		farm_rig.update(tick)
		if profile:
			parts["farm_update"] = Time.get_ticks_usec() - phase_started
	if fief_overlay != null:
		fief_overlay.update(tick)
	if zig_rig != null:
		zig_rig.update(tick)
	if war_rig != null:
		war_rig.update(tick)
	if discovery_rig != null and not discovery_rig.demo:
		discovery_rig.update(tick * 0.1)
	if modern_rig != null and not modern_rig.demo:
		modern_rig.update(tick * 0.1)
	if world_layer != null and not world_layer.demo:
		world_layer.update(tick * 0.1)
	if lane_overlay != null and not lane_overlay.demo:
		lane_overlay.update(tick * 0.1)
	if colony_overlay != null and not colony_overlay.demo:
		colony_overlay.update(tick * 0.1)
	if profile:
		var total_usec := Time.get_ticks_usec() - profile_started
		if total_usec > _render_tick_profile_max_usec:
			_render_tick_profile_max_usec = total_usec
			_render_tick_profile_parts = parts

func reset_render_tick_profile() -> void:
	_render_tick_profile_max_usec = 0
	_render_tick_profile_parts.clear()

func get_render_tick_profile() -> String:
	return "tick_us=%d parts=%s" % [_render_tick_profile_max_usec, _render_tick_profile_parts]

## Dev aid for scenarios: show one season (0 spring .. 3 winter) whatever the date; -1 lets the frame decide again.
func lock_season(season: int) -> void:
	season_lock = season
	if season >= 0:
		_apply_season(season)

## Dev aid for scenarios: the first monument's ring centre in world coordinates (or the origin when there is none).
func monument_focus() -> Vector3:
	if builder == null or builder.rig == null or builder.rig.sites.is_empty():
		return Vector3.ZERO
	var c: Vector2 = builder.rig.sites[0].center
	return Vector3(c.x, maxf(world.height_at(c), 0.0), c.y)

## Dev aid for scenarios: the middle of the first trail, or the origin when there is none.
func trail_focus() -> Vector3:
	if world == null or world.trail_meta.size() < 5:
		return Vector3.ZERO
	var start := world.trail_meta[3]
	var length := world.trail_meta[4]
	var tile := world.trail_tiles[start + length / 2]
	if tile < 0:
		return Vector3.ZERO
	var c: Vector2 = world.tile_center(tile)
	return Vector3(c.x, maxf(world.height_at(c), 0.0), c.y)

## Dev aid for scenarios: where the last boat was placed (the origin when none).
func boat_focus() -> Vector3:
	if builder == null or builder.boat_probe == Vector2.ZERO:
		return Vector3.ZERO
	var c: Vector2 = builder.boat_probe
	return Vector3(c.x, maxf(world.height_at(c), 0.0), c.y)

## Dev aids for scenarios: how many signal posts stand, and where the first one is (the origin when none).
func signal_count() -> int:
	return signal_rig.posts.size() if signal_rig != null else 0

func signal_focus() -> Vector3:
	if signal_rig == null or signal_rig.posts.is_empty():
		return Vector3.ZERO
	var p: Vector2 = signal_rig.posts[0].pos
	return Vector3(p.x, maxf(world.height_at(p), 0.0), p.y)

## Dev aid for scenarios: where a fire is burning now (the origin when none).
func burn_focus() -> Vector3:
	if burn_rig == null or not burn_rig.fx_active:
		return Vector3.ZERO
	var c: Vector2 = burn_rig.fx_focus
	return Vector3(c.x, maxf(world.height_at(c), 0.0), c.y)

## Dev aids for scenarios: where a village dog is, and the middle of the first track a dog hauls along (the origin when none).
func dog_count() -> Vector2i:
	return Vector2i(dog_rig.dogs.size(), dog_rig.haulers.size()) if dog_rig != null else Vector2i.ZERO

func dog_focus() -> Vector3:
	return dog_rig.focus() if dog_rig != null else Vector3.ZERO

func haul_focus() -> Vector3:
	return dog_rig.haul_focus() if dog_rig != null else Vector3.ZERO

## Dev aids for scenarios: where an ard team is ploughing, where cattle graze a resting field, where an ox cart is on its trail and
## where a chariot was last placed (the origin when none).
func team_focus() -> Vector3:
	return farm_rig.team_focus() if farm_rig != null else Vector3.ZERO

func graze_focus() -> Vector3:
	return farm_rig.graze_focus() if farm_rig != null else Vector3.ZERO

func cart_focus() -> Vector3:
	return farm_rig.cart_focus() if farm_rig != null else Vector3.ZERO

func chariot_focus() -> Vector3:
	if builder == null or builder.chariot_probe == Vector2.ZERO:
		return Vector3.ZERO
	var c: Vector2 = builder.chariot_probe
	return Vector3(c.x, maxf(world.height_at(c), 0.0), c.y)

func knight_focus() -> Vector3:
	if builder == null or builder.knight_probe == Vector2.ZERO:
		return Vector3.ZERO
	var c: Vector2 = builder.knight_probe
	return Vector3(c.x, maxf(world.height_at(c), 0.0), c.y)

func gunner_focus() -> Vector3:
	if builder == null or builder.gunner_probe == Vector2.ZERO:
		return Vector3.ZERO
	var c: Vector2 = builder.gunner_probe
	return Vector3(c.x, maxf(world.height_at(c), 0.0), c.y)

## Dev aid for scenarios: where the last decor of a kind (temple, chiefhall, woolbales, chariot ...) was placed (the origin when none).
## Dev aid for scenarios: where the first civic building of a kind ("academy", "theatre", "bathhouse", "crane", "site") stands; the aqueduct for "aqueduct".
func works_focus(kind: String) -> Vector3:
	if builder == null:
		return Vector3.ZERO
	if kind == "relay":
		if builder.relay_sites.is_empty():
			return Vector3.ZERO
		var rs: Dictionary = builder.relay_sites[0]
		return Vector3(rs.p.x, rs.y, rs.p.y)
	if kind == "frontier":
		if builder.frontier_sites.is_empty():
			return Vector3.ZERO
		var fs: Dictionary = builder.frontier_sites[0]
		return Vector3(fs.p.x, fs.y, fs.p.y)
	if kind == "lighthouse":
		if builder.lighthouse_sites.is_empty():
			return Vector3.ZERO
		var lh: Dictionary = builder.lighthouse_sites[0]
		return Vector3(lh.p.x, lh.y, lh.p.y)
	if kind == "aqueduct":
		if builder.aqueduct_sites.is_empty():
			return Vector3.ZERO
		var a: Dictionary = builder.aqueduct_sites[0]
		return Vector3(a.p.x, a.y, a.p.y)
	for cs in builder.civic_sites:
		if String(cs.kind) == kind:
			return Vector3(cs.p.x, cs.y, cs.p.y)
	return Vector3.ZERO

## Dev aid for scenarios: where the first siege engine stands (the origin when none).
func siege_focus() -> Vector3:
	if builder == null or builder.siege_engines.is_empty():
		return Vector3.ZERO
	return builder.siege_engines[0].p

## Dev aid for scenarios: where the first besieger's cannon stands (the origin when none).
func cannon_focus() -> Vector3:
	if builder == null or builder.siege_cannons.is_empty():
		return Vector3.ZERO
	return builder.siege_cannons[0].p

## Dev aid for scenarios: where the first forge at work is (the origin when none).
func forge_focus() -> Vector3:
	if builder == null or builder.forge_sites.is_empty():
		return Vector3.ZERO
	return builder.forge_sites[0].mouth

## Dev aid for scenarios: where the first harbor / stone bridge stands (the origin when none).
func harbor_focus() -> Vector3:
	if builder == null or builder.harbor_sites.is_empty():
		return Vector3.ZERO
	var site: Dictionary = builder.harbor_sites[0]
	return Vector3(site.p.x, site.y, site.p.y)

## Dev aid for scenarios: where the first turnpike's toll gate stands (the origin when none).
func turnpike_focus() -> Vector3:
	if builder == null or builder.turnpike_sites.is_empty():
		return Vector3.ZERO
	var site: Dictionary = builder.turnpike_sites[0]
	return Vector3(site.p.x, site.y, site.p.y)

func bridge_focus() -> Vector3:
	if builder == null or builder.bridge_sites.is_empty():
		return Vector3.ZERO
	var site: Dictionary = builder.bridge_sites[0]
	return Vector3(site.p.x, site.y, site.p.y)

## Dev aid for scenarios: where the first castle stands (the origin when none).
func castle_focus() -> Vector3:
	if builder == null or builder.castle_sites.is_empty():
		return Vector3.ZERO
	var site: Dictionary = builder.castle_sites[0]
	return Vector3(site.p.x, site.y, site.p.y)

## Dev aid for the core-gallery scenario: the site tile of the settlement --dev-core-gallery dressed as `name` (the origin when none). Read
## from the frame, so gallery captures use the same camera as the default game.
func core_gallery_focus(name: String) -> Vector3:
	if world == null:
		return Vector3.ZERO
	for s in world.settlements:
		if String(s.get("coreGallery", "")) == name:
			var t := int(s.tile)
			var c := world.tile_center(t)
			return Vector3(c.x, maxf(world.heights[t], 0.0), c.y)
	return Vector3.ZERO

func landmark_focus(kind: String) -> Vector3:
	if builder == null or not builder.decor_spots.has(kind):
		return Vector3.ZERO
	var c: Vector2 = builder.decor_spots[kind]
	return Vector3(c.x, maxf(world.height_at(c), 0.0), c.y)

## Dev aid for scenarios: lays the meshes of the looks projects out in rows on a plain stage beside the map, to be photographed one
## row at a time (rows are 0.7 apart, rows 0 to 4 from the nearest: people, houses and landmarks, boats and chariots, teams and carts,
## fields). Returns the stage centre.
func show_gallery() -> Vector3:
	var stage := Node3D.new()
	stage.name = "Gallery"
	var centre := Vector3(-5.0, 0.25, world.height * M7WorldData.S * 0.5)    # over the sea off the map's west edge, at the warm middle latitude
	stage.position = centre
	world_root.add_child(stage)
	var floor_mesh := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(9.0, 7.0)
	floor_mesh.mesh = plane
	floor_mesh.position = Vector3(0.0, -0.01, 0.0)
	var floor_material := StandardMaterial3D.new()
	floor_material.albedo_color = Color("#7a9a52")
	floor_material.roughness = 1.0
	floor_mesh.material_override = floor_material
	stage.add_child(floor_mesh)
	var batch := M7Batcher.new()
	batch.chunk_size = 100.0
	var rows := [
		# people: bare and tailored side by side, tool by tool
		[["person_plain", 0.18, 1.0], ["person_plain_g", 0.18, 1.0], ["person_spear", 0.18, 1.0], ["person_spear_g", 0.18, 1.0],
			["person_hoe", 0.18, 1.0], ["person_hoe_g", 0.18, 1.0], ["person_child", 0.18, 1.0], ["person_child_g", 0.18, 1.0],
			["person_elder", 0.18, 1.0], ["person_elder_g", 0.18, 1.0], ["person_crook", 0.18, 1.0], ["person_crook_g", 0.18, 1.0]],
		# landmarks and props at village scale
		[["decor_temple", 0.8, 1.45], ["decor_chiefhall", 0.8, 1.45], ["decor_woolbales", 0.5, 1.45], ["decor_chariot", 0.5, 1.45],
			["longhouse", 0.7, 1.45]],
		# boats of every age and chariots
		[["person_boat_3", 0.5, 1.0], ["person_boat_4", 0.5, 1.0], ["person_boat_5", 0.6, 1.0], ["person_boat_6", 0.6, 1.0],
			["person_chariot", 0.5, 1.0]],
		# teams and carts
		[["ard_team_a", 0.55, 1.2], ["ard_team_b", 0.55, 1.2], ["ox_cart_a", 0.65, 1.2], ["ox_cart_b", 0.65, 1.2]],
		# fields
		[["field", 1.1, 1.0], ["field_ard", 1.1, 1.0], ["field_fallow", 1.1, 1.0]],
	]
	for r in rows.size():
		var row: Array = rows[r]
		var total := 0.0
		for item in row:
			total += float(item[1])
		var x := -total * 0.5
		var z: float = [2.8, 1.5, 0.3, -0.9, -2.3][r]
		for i in row.size():
			var item: Array = row[i]
			x += float(item[1]) * 0.5
			var name: String = item[0]
			var civ := i % 4
			var tint := M7MeshBuilder.lin(M7WorldData.civ_color(civ), 0.5)
			var custom := Color(tint.r, tint.g, tint.b, 0.5)
			if name.begins_with("person") or name.begins_with("ard_") or name.begins_with("ox_"):
				custom = Color(float(civ) + 0.5 * 0.98, 0.0, 0.0, 0.0)
			var yaw := 0.0
			if name.begins_with("ard_") or name.begins_with("ox_"):
				yaw = PI * 0.5
			batch.add(name, Transform3D(Basis(Vector3.UP, yaw).scaled(Vector3.ONE * float(item[2])), Vector3(x, 0.0, z)), custom, false)
			x += float(item[1]) * 0.5
	batch.build(stage, kit, Callable(builder, "_material_for"))
	return centre

## Dev aid for scenarios: lays every building and village prop out in rows on a plain stage at village scale (see the buildings-gallery
## scenario): dwellings, yard structures, defenses and land, three rows of decor, then the landmarks. Rows are 1.4 apart (row 0 is the
## nearest, at +z). Returns the stage centre.
func show_buildings_gallery() -> Vector3:
	var stage := Node3D.new()
	stage.name = "BuildingsGallery"
	var centre := Vector3(-5.0, 0.25, world.height * M7WorldData.S * 0.5)
	stage.position = centre
	world_root.add_child(stage)
	var floor_mesh := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(8.0, 13.0)
	floor_mesh.mesh = plane
	floor_mesh.position = Vector3(0.0, -0.01, -0.7)
	var floor_material := StandardMaterial3D.new()
	floor_material.albedo_color = Color("#7a9a52")
	floor_material.roughness = 1.0
	floor_mesh.material_override = floor_material
	stage.add_child(floor_mesh)
	var batch := M7Batcher.new()
	batch.chunk_size = 100.0
	var vs := 1.45
	# [mesh, width it needs, scale]
	var rows := [
		[["tent", 0.34, vs], ["leanto", 0.36, vs], ["hide_tent", 0.34, vs], ["pithouse", 0.44, vs], ["wattle", 0.42, vs], ["mudbrick", 0.42, vs], ["longhouse", 0.7, vs], ["hall", 0.85, vs]],
		[["hearth", 0.4, vs], ["storagepit", 0.4, vs], ["dryingrack", 0.4, vs], ["granary", 0.4, vs], ["kiln", 0.4, vs], ["quern", 0.4, vs],
			["camp", 0.5, 1.0], ["lookout", 0.4, vs]],
		[["thorn", 0.4, 1.2], ["thorn", 0.4, 1.2], ["fence", 0.4, 1.15], ["weir", 0.5, 1.0], ["decor_palisade", 0.4, vs], ["beacon", 0.4, 1.25],
			["orchard_tree", 0.5, 1.0], ["orchard_tree", 0.5, 1.0]],
		[["decor_totem", 0.5, vs], ["decor_cairn", 0.5, vs], ["decor_hideframe", 0.5, vs], ["decor_pots", 0.5, vs], ["decor_loom", 0.5, vs], ["decor_shrine", 0.5, vs]],
		[["decor_signal", 0.5, vs], ["decor_charcoal", 0.5, vs], ["decor_furnace", 0.5, vs], ["decor_sledge", 0.5, vs], ["decor_spearrack", 0.5, vs], ["decor_grave", 0.5, vs]],
		[["decor_council", 0.5, vs], ["decor_quarry", 0.5, vs], ["decor_skypole", 0.5, vs], ["decor_bricks", 0.5, vs], ["decor_baskets", 0.5, vs], ["decor_woodwork", 0.5, vs]],
		[["decor_temple", 0.8, vs], ["decor_chiefhall", 0.8, vs], ["decor_woolbales", 0.5, vs], ["ziggurat", 0.8, 1.3], ["monument_menhir", 0.4, 1.3], ["monument_lintel", 0.5, 1.3]],
		[["temple", 0.9, 1.3]],
	]
	for r in rows.size():
		var row: Array = rows[r]
		var total := 0.0
		for item in row:
			total += float(item[1])
		var x := -total * 0.5
		var z := 4.2 - 1.4 * r
		for i in row.size():
			var item: Array = row[i]
			x += float(item[1]) * 0.5
			var name: String = item[0]
			var tint := M7MeshBuilder.lin(M7WorldData.civ_color(i % 4), 0.5)
			var custom := Color(tint.r, tint.g, tint.b, 0.5)
			var at := Vector3(x, 0.0, z)
			batch.add(name, Transform3D(Basis(Vector3.UP, 0.0).scaled(Vector3.ONE * float(item[2])), at), custom, false)
			if name == "hearth":
				batch.add("flame", Transform3D(Basis(Vector3.UP, 0.0).scaled(Vector3.ONE * vs), at + Vector3(0, 0.004, 0)), Color(1, 1, 1, 0.5), false)
			x += float(item[1]) * 0.5
	batch.build(stage, kit, Callable(builder, "_material_for"))
	return centre

## Dev aid for scenarios (iron-gallery): the Iron Age meshes laid out beside their older versions on a plain stage, rows 1.3 apart from
## the nearest (+z): workers by tool tier (bronze, iron, steel, scythe), houses (thatch / mud roof beside the tiled one), then fields and
## ox teams (ard beside mouldboard). Returns the stage centre.
func show_iron_gallery() -> Vector3:
	var stage := Node3D.new()
	stage.name = "IronGallery"
	var centre := Vector3(-5.0, 0.25, world.height * M7WorldData.S * 0.5)
	stage.position = centre
	world_root.add_child(stage)
	var floor_mesh := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(9.0, 36.0)
	floor_mesh.mesh = plane
	floor_mesh.position = Vector3(0.0, -0.01, -12.8)
	var floor_material := StandardMaterial3D.new()
	floor_material.albedo_color = Color("#7a9a52")
	floor_material.roughness = 1.0
	floor_mesh.material_override = floor_material
	stage.add_child(floor_mesh)
	var batch := M7Batcher.new()
	batch.chunk_size = 100.0
	var vs := 1.45
	# [mesh, width it needs, scale]
	var rows := [
		# axes, hoes and hammers from bronze to steel, then the scythes
		[["person_axe_t3", 0.2, 1.0], ["person_axe_t4", 0.2, 1.0], ["person_axe_t5", 0.2, 1.0], ["person_hoe_t3", 0.2, 1.0], ["person_hoe_t4", 0.2, 1.0],
			["person_hoe_t5", 0.2, 1.0], ["person_hammer_t3", 0.2, 1.0], ["person_hammer_t4", 0.2, 1.0], ["person_hammer_t5", 0.2, 1.0],
			["person_spear_t3", 0.2, 1.0], ["person_spear_t4", 0.2, 1.0], ["person_scythe_t4", 0.2, 1.0], ["person_scythe_t5", 0.2, 1.0]],
		[["wattle", 0.42, vs], ["wattle_tile", 0.42, vs], ["mudbrick", 0.42, vs], ["mudbrick_tile", 0.42, vs], ["longhouse", 0.7, vs], ["longhouse_tile", 0.7, vs]],
		[["ard_team_a", 0.75, 1.2], ["plough_team_a", 0.95, 1.2], ["plough_team_b", 0.95, 1.2]],
		[["field_ard", 1.1, 1.0], ["field_plough", 1.1, 1.0], ["field_fallow", 1.1, 1.0]],
		# DEF-05 / DEF-06: a wall run, a tower, a plain gate and a gatehouse (at the size the village draws them)
		[["wall_seg", 0.4, 1.2], ["wall_tower", 0.4, 1.2], ["wall_gate", 0.5, 1.2], ["wall_gatehouse", 0.7, 1.2]],
		# DEF-08: the castle going up, stage by stage, and finished
		[["castle_1", 1.0, 1.25], ["castle_2", 1.0, 1.25], ["castle_3", 1.0, 1.25], ["castle_4", 1.0, 1.25]],
		# TRN-08 / SEA-07: a stone bridge and a harbor (its quay at the bottom, its piers running up and away)
		[["bridge", 0.9, 1.3], ["harbor", 1.4, 1.15]],
		# MET-09 / WAR-07-09: the forge yard cold and at work, a soldier and a shieldless spearman, a siege engine's frame, a ruined wall and rubble
		[["forge_yard", 0.6, 1.2], ["forge_yard_hot", 0.6, 1.2], ["person_soldier", 0.25, 1.0], ["person_spear_t4", 0.25, 1.0], ["siege_base", 0.55, 1.2],
			["wall_seg", 0.3, 1.2], ["wall_ruin", 0.3, 1.2], ["wall_rubble", 0.3, 1.2]],
		# ART-08 / LRN-05 / MED-06 / MEC-06: the civic works at the size the village draws them
		[["academy", 0.9, 1.3], ["amphitheatre", 0.9, 1.15], ["bathhouse", 0.6, 1.3], ["crane", 0.5, 1.3], ["aqueduct_end", 0.4, 1.3], ["aqueduct_run", 0.5, 1.3],
			["aqueduct_run", 0.5, 1.3]],
		# the building site in its three stages
		[["build_site_1", 0.7, 1.3], ["build_site_2", 0.7, 1.3], ["build_site_3", 0.7, 1.3]],
		# the Wonders: the Great Dome, the Great Library and the Great Lighthouse
		[["great_dome", 1.4, 1.35], ["great_library", 1.6, 1.2], ["great_lighthouse", 0.8, 1.3]],
		# STN-12 / BEL-09 / TER-08 / GOV-09: the colonnaded temple beside the old one, the faith standard, the province standard and the feudal banner
		[["temple", 0.9, 1.3], ["temple_tier2", 0.9, 1.3], ["faith_standard", 0.3, 1.3], ["province_standard", 0.3, 1.3], ["feudal_banner", 0.3, 1.3]],
		# AGR-08 / FOR-08 / MEC-05 / MEC-04 / SEA-09: the terraced field, a vineyard, an olive tree, the press, the well and the war galley
		[["terrace_field", 1.1, 1.0], ["vineyard", 1.1, 1.0], ["olive_tree", 0.4, 1.3], ["olive_tree", 0.4, 1.3]],
		[["press", 0.6, 1.3], ["windlass_well", 0.4, 1.3], ["galley", 0.9, 1.1]],
		# COM-08 / HUS-09 / WOD-07 / WOD-08 / CER-07 / DIP-06 / DIP-07: the relay post, a camel train, the stacks of goods, the vassal banner and the league standard
		[["relay_post", 0.6, 1.3], ["camel_train_a", 0.9, 1.2], ["barrel_stack", 0.4, 1.35], ["plank_stack", 0.4, 1.35], ["glass_shelf", 0.4, 1.35],
			["vassal_banner", 0.3, 1.35], ["league_standard", 0.3, 1.35]],
	]
	for r in rows.size():
		var row: Array = rows[r]
		var total := 0.0
		for item in row:
			total += float(item[1])
		var x := -total * 0.5
		var z: float = [2.6, 1.2, -0.1, -1.7, -3.0, -4.6, -6.4, -8.0, -9.6, -11.2, -13.2, -15.0, -16.8, -18.6, -20.4][r]
		for i in row.size():
			var item: Array = row[i]
			x += float(item[1]) * 0.5
			var name: String = item[0]
			var civ := i % 4
			var tint := M7MeshBuilder.lin(M7WorldData.civ_color(civ), 0.5)
			var custom := Color(tint.r, tint.g, tint.b, 0.5)
			var yaw := 0.0
			if name.begins_with("person") or name.contains("_team_") or name.contains("_train_"):
				custom = Color(float(civ) + 0.5 * 0.98, 0.0, 0.0, 0.0)
			if name.contains("_team_") or name.contains("_train_"):
				yaw = PI * 0.5
			batch.add(name, Transform3D(Basis(Vector3.UP, yaw).scaled(Vector3.ONE * float(item[2])), Vector3(x, 0.0, z)), custom, false)
			x += float(item[1]) * 0.5
	batch.build(stage, kit, Callable(builder, "_material_for"))
	return centre

## Dev aid for scenarios (fief-gallery, docs/MVP/32): the Faith & Fief meshes on a plain stage, rows 2.2 apart from the nearest (+z): the windmill
## (with and without its sails) and the blast furnace hot and banked, the monastery staffed, dormant and as a site, the concentric castle in its four
## stages and idle, and the Gothic Cathedral in its four stages, the three-field rotation and the cogs. Returns the stage centre.
func show_fief_gallery() -> Vector3:
	var stage := Node3D.new()
	stage.name = "FiefGallery"
	var centre := Vector3(-5.0, 0.25, world.height * M7WorldData.S * 0.5)
	stage.position = centre
	world_root.add_child(stage)
	var floor_mesh := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(11.0, 36.0)
	floor_mesh.mesh = plane
	floor_mesh.position = Vector3(0.0, -0.01, -11.4)
	var floor_material := StandardMaterial3D.new()
	floor_material.albedo_color = Color("#7a9a52")
	floor_material.roughness = 1.0
	floor_mesh.material_override = floor_material
	stage.add_child(floor_mesh)
	var batch := M7Batcher.new()
	batch.chunk_size = 100.0
	# [mesh, width it needs, scale]; a windmill_body gets its sails fitted at the hub
	var rows := [
		[["windmill", 0.6, 1.5], ["windmill_body", 0.6, 1.5], ["blast_furnace", 0.9, 1.25], ["blast_furnace_cold", 0.9, 1.25]],
		[["monastery", 0.95, 1.2], ["monastery_idle", 0.95, 1.2], ["monastery_site", 0.95, 1.2]],
		[["concentric_1", 1.25, 1.1], ["concentric_2", 1.25, 1.1], ["concentric_3", 1.25, 1.1], ["concentric_4", 1.25, 1.1], ["concentric_4_idle", 1.25, 1.1]],
		[["gothic_cathedral_1", 1.2, 1.25], ["gothic_cathedral_2", 1.2, 1.25], ["gothic_cathedral_3", 1.2, 1.25], ["gothic_cathedral_4", 1.2, 1.25]],
		# AGR-11: the three-field rotation in its three phases, beside the old ard field and the fallow field for comparison
		[["field_ard", 1.1, 1.0], ["field_three_0", 1.1, 1.0], ["field_three_1", 1.1, 1.0], ["field_three_2", 1.1, 1.0], ["field_fallow", 1.1, 1.0]],
		# SEA-10 / SEA-11: the galley for scale, the cog, and the cog with its lateen mizzen and sternpost rudder
		[["galley", 0.9, 1.25], ["cog", 0.9, 1.25], ["cog_lateen", 1.0, 1.25]],
		# LRN-08 / MED-07 / MEC-08 / COM-10: the university, hospital, clock tower and print shop, working and idle
		[["university", 0.85, 1.3], ["university_idle", 0.85, 1.3], ["hospital", 0.7, 1.3], ["hospital_idle", 0.7, 1.3], ["clock_tower", 0.4, 1.4], ["print_shop", 0.45, 1.5], ["print_shop_idle", 0.45, 1.5]],
		# WOD-09 / CHM-07: the water mill it is built on, the sawmill working and idle, the powder mill working and idle
		[["water_mill", 0.6, 1.2], ["sawmill", 1.0, 1.2], ["sawmill_idle", 1.0, 1.2], ["powder_mill", 0.8, 1.2], ["powder_mill_idle", 0.8, 1.2]],
		# WAR-12 / the walls under siege: a cannon, then wall, tower and gate whole, cracked, breached and ruined (the ruin is the Iron one)
		[["cannon", 0.4, 1.6], ["wall_seg", 0.4, 1.6], ["wall_seg_cracked", 0.4, 1.6], ["wall_seg_breach", 0.4, 1.6], ["wall_ruin", 0.4, 1.6], ["wall_tower", 0.25, 1.6],
			["wall_tower_cracked", 0.25, 1.6], ["wall_tower_breach", 0.3, 1.6], ["wall_gate", 0.4, 1.6], ["wall_gate_broken", 0.4, 1.6]],
		# the figures (a soldier for scale) and the route markers
		[["person_soldier", 0.3, 2.4], ["person_monk", 0.3, 2.4], ["person_monk_book", 0.3, 2.4], ["person_gunner", 0.3, 2.4], ["person_pilgrim", 0.3, 2.4], ["person_knight", 0.55, 2.2],
			["pilgrim_marker", 0.4, 2.0], ["quarantine_gate", 0.5, 2.0]],
		# WAR-11 (docs/MVP/35): the levy beside the soldier it stands with: a spearman, a soldier, a crossbowman, an archer, a gunner, then the tailored pair
		[["person_spear", 0.3, 2.4], ["person_soldier", 0.3, 2.4], ["person_crossbow", 0.3, 2.4], ["person_longbow", 0.3, 2.4], ["person_gunner", 0.3, 2.4],
			["person_crossbow_g", 0.3, 2.4], ["person_longbow_g", 0.3, 2.4], ["person_gunner_g", 0.3, 2.4]],
		# WAR-13 / WAR-14 (docs/MVP/35 §7): the drilled armies and the field gun
		[["person_pikeman", 0.3, 2.4], ["person_musketeer", 0.3, 2.4], ["person_rifleman", 0.3, 2.4], ["person_gunner", 0.3, 2.4], ["cannon", 0.4, 1.6], ["field_gun", 0.4, 1.6]],
	]
	var hub := Vector3(0.0, 0.245, 0.075)
	for r in rows.size():
		var row: Array = rows[r]
		var total := 0.0
		for item in row:
			total += float(item[1])
		var x := -total * 0.5
		var z: float = [2.4, 0.2, -2.2, -5.2, -8.0, -10.4, -12.8, -15.0, -17.2, -19.4, -21.6, -23.8][r]
		for i in row.size():
			var item: Array = row[i]
			x += float(item[1]) * 0.5
			var name: String = item[0]
			var tint := M7MeshBuilder.lin(M7WorldData.civ_color(i % 4), 0.5)
			var custom := Color(tint.r, tint.g, tint.b, 0.5)
			if name.begins_with("person"):
				custom = Color(float(i % 4) + 0.5 * 0.98, 0.0, 0.0, 0.0)
			var s := float(item[2])
			var at := Vector3(x, 0.0, z)
			batch.add(name, Transform3D(Basis(Vector3.UP, 0.0).scaled(Vector3.ONE * s), at), custom, false)
			if name == "windmill_body":
				batch.add("windmill_sails", Transform3D(Basis(Vector3.UP, 0.0).scaled(Vector3.ONE * s), at + hub * s), custom, false)
			x += float(item[1]) * 0.5
	batch.build(stage, kit, Callable(builder, "_material_for"))
	return centre

## Dev aid for scenarios (discovery-gallery, docs/MVP/39): the Discovery meshes on a plain stage, rows 2.4 apart from the nearest (+z): the coal mine working,
## idle, flooded and as a site, the engine working and banked, the factory lit, cold and as a site, the bastion fort in its four stages and idle, the ships
## (the galley and the cog beside them for scale), the four-course fields beside the three-field one, and the state marks. Returns the stage centre.
## Dev aid for scenarios (industry-gallery, docs/MVP/46): the Industry meshes on a stage above the map, each in its states, in rows from +Z (near) to -Z. Returns the stage centre.
func show_industry_gallery() -> Vector3:
	kit.ensure_industry()
	var stage := Node3D.new()
	stage.name = "IndustryGallery"
	var centre := Vector3(-5.0, 0.25, world.height * M7WorldData.S * 0.5)
	stage.position = centre
	world_root.add_child(stage)
	var floor_mesh := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(14.0, 40.0)
	floor_mesh.mesh = plane
	floor_mesh.position = Vector3(0.0, -0.01, -6.0)
	var floor_material := StandardMaterial3D.new()
	floor_material.albedo_color = Color("#7a9a52")
	floor_material.roughness = 1.0
	floor_mesh.material_override = floor_material
	stage.add_child(floor_mesh)
	var batch := M7Batcher.new()
	batch.chunk_size = 100.0
	var rig_works: Array = []
	# [mesh, width it needs, scale]
	var rows := [
		[["watt_engine", 0.75, 1.5], ["watt_engine_idle", 0.75, 1.5], ["puddling_mill", 0.85, 1.4], ["puddling_mill_idle", 0.85, 1.4]],
		[["bessemer_converter", 0.75, 1.4], ["bessemer_converter_idle", 0.75, 1.4], ["generator_house", 0.85, 1.4], ["generator_house_idle", 0.85, 1.4]],
		[["gasworks", 0.8, 1.4], ["gasworks_idle", 0.8, 1.4], ["waterworks", 0.7, 1.4], ["waterworks_idle", 0.7, 1.4]],
		[["polytechnic", 0.7, 1.4], ["polytechnic_idle", 0.7, 1.4], ["museum", 0.7, 1.4], ["museum_idle", 0.7, 1.4]],
		[["terrace_block", 0.8, 1.4], ["sewer_outfall", 0.5, 1.6], ["strike_placard", 0.3, 2.4], ["person_operative", 0.3, 2.4], ["person_operative", 0.3, 2.4], ["factory", 0.8, 1.3], ["factory_cold", 0.8, 1.3]],
		# lines and vehicles: a locomotive with two wagons, three pieces of track, the cut, a telegraph span, a gas lamp, the engine's flywheel
		[["locomotive", 0.45, 2.0], ["wagon_coal", 0.3, 2.0], ["wagon_goods", 0.3, 2.0], ["rail_seg", 0.25, 2.0], ["rail_seg", 0.25, 2.0], ["rail_cut", 0.3, 2.0], ["tel_span", 0.6, 2.0], ["gas_lamp", 0.3, 3.0], ["watt_flywheel", 0.3, 2.0]],
		# harbor and sea works: a steamship and an ironclad (a galleon beside them for scale), the coaling station, the cable station, the coastal battery
		[["steamship", 0.7, 1.4], ["ironclad", 0.7, 1.4], ["galleon", 0.8, 1.4], ["coaling_station", 0.6, 1.4], ["cable_station", 0.5, 1.4], ["coastal_battery", 0.6, 1.4]],
		# the Great Exhibition Hall at its four stages
		[["great_exhibition_hall_1", 1.1, 0.9], ["great_exhibition_hall_2", 1.1, 0.9], ["great_exhibition_hall_3", 1.1, 0.9], ["great_exhibition_hall_4", 1.1, 0.9]],
	]
	for r in rows.size():
		var row: Array = rows[r]
		var total := 0.0
		for item in row:
			total += float(item[1])
		var x := -total * 0.5
		var z: float = [2.4, -0.6, -3.6, -6.6, -9.6, -12.6, 5.6, 9.4][r]
		for i in row.size():
			var item: Array = row[i]
			x += float(item[1]) * 0.5
			var name: String = item[0]
			var tint := M7MeshBuilder.lin(M7WorldData.civ_color(i % 4), 0.5)
			var custom := Color(tint.r, tint.g, tint.b, 0.5)
			if name.begins_with("person"):
				custom = Color(float(i % 4) + 0.5 * 0.98, 0.0, 0.0, 0.0)
			batch.add(name, Transform3D(Basis(Vector3.UP, 0.0).scaled(Vector3.ONE * float(item[2])), Vector3(x, 0.0, z)), custom, false)
			# the working works smoke, spin and flicker as they do in a town: the rig is fed one entry each (the idle meshes stay cold)
			if name in ["watt_engine", "puddling_mill", "bessemer_converter", "generator_house", "gasworks", "waterworks"]:
				rig_works.append({"kind": name, "pos": centre + Vector3(x, 0.0, z), "yaw": 0.0, "scale": float(item[2]), "state": "work", "seed": "%s%d" % [name, r]})
			x += float(item[1]) * 0.5
	batch.build(stage, kit, Callable(builder, "_material_for"))
	# a thick haze over the first rows (pollution 70), a steamship lane off to the side of the sea row
	rig_works.append({"kind": "haze", "pos": centre + Vector3(0.0, 0.0, 0.6), "yaw": 0.0, "scale": 1.0, "state": "work", "strength": 70, "seed": "gallery-haze"})
	if discovery_rig != null:
		discovery_rig.demo = true
		discovery_rig.sync(rig_works)
	if lane_overlay != null:
		lane_overlay.load_demo(centre + Vector3(6.5, 0.0, 45.0))
	return centre

## Dev aid for scenarios (modern-gallery, docs/MVP/47 §2): the Modern meshes on a stage above the map, each in its states, in rows from +Z (near) to -Z. Rows so far: 0 the nine era type signs,
## 1 a scale row (an adult and the two Industry works Modern replaces), 2 the power stations and the grid, 3 the oil well and refinery, 4 the dam, 5 the highway with its vehicles, 6 the city (skyscrapers,
## suburb, assembly hall), 7 the laboratory, hospital, studio and mast, 8 the airfield and aircraft, 9 the pit, fertilizer works and cold store, 10 the aluminium works, arc furnace, freighter, tractor and figures. Each later slice
## appends its rows to `rows` and its shots to the scenario. The working works smoke, nod and flicker through the Modern rig, driven from the wall clock. Returns the stage centre.
func show_modern_gallery() -> Vector3:
	kit.ensure_industry()   # the scale row borrows Industry meshes
	kit.ensure_modern()
	var stage := Node3D.new()
	stage.name = "ModernGallery"
	var centre := Vector3(-5.0, 0.25, world.height * M7WorldData.S * 0.5)
	stage.position = centre
	world_root.add_child(stage)
	var floor_mesh := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(16.0, 64.0)
	floor_mesh.mesh = plane
	floor_mesh.position = Vector3(0.0, -0.01, -10.0)
	var floor_material := StandardMaterial3D.new()
	floor_material.albedo_color = Color("#7a9a52")
	floor_material.roughness = 1.0
	floor_mesh.material_override = floor_material
	stage.add_child(floor_mesh)
	var batch := M7Batcher.new()
	batch.chunk_size = 100.0
	# [mesh, width it needs, scale, (optional) z offset from the row]; rows are listed near (+Z) to far (-Z), z below
	var rows := [
		# row 0 (z 2.4): the nine era type signs, enlarged so the glyphs read
		[["mod_sign_bolt", 0.4, 6.0], ["mod_sign_drop", 0.4, 6.0], ["mod_sign_tower", 0.4, 6.0], ["mod_sign_wing", 0.4, 6.0], ["mod_sign_wave", 0.4, 6.0],
			["mod_sign_atom", 0.4, 6.0], ["mod_sign_arrow", 0.4, 6.0], ["mod_sign_flask", 0.4, 6.0], ["mod_sign_cross", 0.4, 6.0]],
		# row 1 (z -0.6): a generator house and a terrace block (the Industry works Modern replaces), two adults for height, and three signs at the size they take over a building
		[["generator_house", 0.85, 1.4], ["terrace_block", 0.8, 1.4], ["person_plain", 0.3, 2.4], ["person_plain", 0.3, 2.4], ["mod_sign_bolt", 0.2, 2.0], ["mod_sign_tower", 0.2, 2.0], ["mod_sign_atom", 0.2, 2.0]],
		# row 2 (z -3.6): the coal and oil power stations, working and idle, then two pylons (a span of wire between each pair) and the substation
		[["power_station_coal", 0.75, 1.3], ["power_station_coal_idle", 0.75, 1.3], ["power_station_oil", 0.75, 1.3], ["power_station_oil_idle", 0.75, 1.3],
			["pylon_span", 0.3, 1.4], ["substation", 0.35, 1.4]],
		# row 3 (z -6.6): the oil well working (the beam is the rig's) and parked, then the refinery working and idle
		[["oil_well", 0.55, 1.6], ["oil_well_idle", 0.55, 1.6], ["refinery", 0.75, 1.3], ["refinery_idle", 0.75, 1.3]],
		# row 4 (z -9.6): the dam running and dry, each with its reservoir behind it
		[["dam", 1.3, 0.95], ["reservoir_water", 0.0, 0.95], ["dam_dry", 1.3, 0.95], ["reservoir_water", 0.0, 0.95]],
		# row 5 (z -12.6): five highway pieces laid end to end (the traffic runs on them), a car and a truck standing for scale beside two adults
		[["highway_seg", 0.25, 1.0, -0.4], ["highway_seg", 0.0, 1.0, -0.2], ["highway_seg", 0.0, 1.0, 0.0], ["highway_seg", 0.0, 1.0, 0.2], ["highway_seg", 0.0, 1.0, 0.4],
			["mod_car", 0.4, 1.7], ["mod_truck", 0.4, 1.7], ["person_plain", 0.3, 2.4], ["person_plain", 0.3, 2.4]],
		# row 6 (z 5.6): the skyscraper block with one, two and three towers, the suburb, the assembly hall working and idle
		[["sky_block_1", 0.6, 1.0], ["sky_block_2", 0.6, 1.0], ["sky_block_3", 0.6, 1.0], ["suburb_block", 0.7, 1.0], ["assembly_hall", 0.8, 1.0], ["assembly_hall_idle", 0.8, 1.0]],
		# row 7 (z 9.4): the laboratory and the hospital, the studio and the broadcast mast, each working and idle where it has a state
		[["laboratory", 0.5, 1.0], ["laboratory_idle", 0.5, 1.0], ["hospital", 0.55, 1.0], ["studio", 0.38, 1.0], ["studio_idle", 0.38, 1.0], ["broadcast_mast", 0.22, 1.1], ["broadcast_mast_idle", 0.22, 1.1]],
		# row 8 (z 13.0): the airfield working and idle, an aircraft standing for scale beside an adult (the flying ones are the rig's, over z 12 from x -2.4 to 2.4)
		[["airfield", 1.0, 0.9], ["airfield_idle", 1.0, 0.9], ["mod_aircraft", 0.4, 1.7], ["mod_aircraft_parked", 0.4, 1.7], ["person_plain", 0.3, 2.4]],
		# row 9 (z -15.6): the open pit, the fertilizer works and the cold store, each working and idle
		[["open_pit", 0.8, 0.9], ["open_pit_idle", 0.8, 0.9], ["fertilizer_works", 0.65, 1.0], ["fertilizer_works_idle", 0.65, 1.0], ["cold_store", 0.6, 1.0], ["cold_store_idle", 0.6, 1.0]],
		# row 10 (z -18.6): the aluminium works and the arc furnace working and idle, a steel freighter, a tractor, and two researchers and two operators for scale
		[["aluminium_works", 0.75, 0.9], ["aluminium_works_idle", 0.75, 0.9], ["arc_furnace", 0.65, 1.0], ["arc_furnace_idle", 0.65, 1.0], ["steel_freighter", 0.7, 1.0], ["mod_tractor", 0.3, 1.7],
			["person_researcher", 0.3, 2.4], ["person_researcher", 0.3, 2.4], ["person_operator", 0.3, 2.4], ["person_operator", 0.3, 2.4]],
		# row 11 (z -21.6): the reactor working, idle and melted down, and the enrichment works as a rival sees it (working, idle) and as its owner does (working, idle)
		[["reactor", 1.0, 0.9], ["reactor_idle", 1.0, 0.9], ["reactor_melted", 1.0, 0.9], ["enrichment_works", 0.75, 0.9], ["enrichment_works_idle", 0.75, 0.9], ["enrichment_works_own", 0.75, 0.9], ["enrichment_works_own_idle", 0.75, 0.9]],
		# row 12 (z -24.6): the radar mast working and idle, a tank and a bomber, three trench pieces laid end to end, the intelligence office working and idle, an emission scrubber
		[["radar_mast", 0.3, 1.2], ["radar_mast_idle", 0.3, 1.2], ["mod_tank", 0.3, 1.7], ["mod_bomber", 0.4, 1.7], ["trench_seg", 0.3, 1.0, -0.2], ["trench_seg", 0.0, 1.0, 0.0], ["trench_seg", 0.0, 1.0, 0.2],
			["intelligence_office", 0.5, 1.0], ["intelligence_office_idle", 0.5, 1.0], ["emission_scrubber", 0.3, 1.0]],
		# row 13 (z -27.6): the three Charter badges, a bloc pennant, a crater, the strike flash, the rocket and the launch trail (the strike itself is the world layer's)
		[["badge_concord", 0.35, 4.0], ["badge_ascendancy", 0.35, 4.0], ["badge_renown", 0.35, 4.0], ["bloc_pennant", 0.25, 2.2], ["crater", 0.5, 1.4], ["strike_flash", 0.4, 0.8], ["mod_rocket", 0.25, 0.9], ["launch_trail", 0.5, 2.0]],
		# row 14 (z -31.0): the Orbital Launch Wonder in its four stages
		[["launch_pad_1", 1.1, 0.95], ["launch_pad_2", 1.1, 0.95], ["launch_pad_3", 1.1, 0.95], ["launch_pad_4", 1.1, 0.95], ["launch_pad_launched", 1.1, 0.95]],
		# row 15 (z -34.4): the P2 props: a billboard and a cinema (lit and dark), the satellite dish, the aquaculture pens and the two yard props
		[["mod_billboard", 0.3, 1.2], ["mod_billboard_idle", 0.3, 1.2], ["cinema", 0.45, 1.0], ["cinema_idle", 0.45, 1.0], ["satellite_dish", 0.45, 1.0], ["fish_pens", 0.8, 0.9], ["yard_plywood", 0.5, 1.0], ["yard_plastics", 0.5, 1.0]],
		# row 16 (z -37.4): the suit and the overall, two of each, and a researcher and an operator for scale (the owner's launch plays over the launched pad at the end of row 14, in the rig)
		[["person_suit", 0.3, 2.4], ["person_suit", 0.3, 2.4], ["person_overall", 0.3, 2.4], ["person_overall", 0.3, 2.4], ["person_researcher", 0.3, 2.4], ["person_operator", 0.3, 2.4]],
	]
	var zs := [2.4, -0.6, -3.6, -6.6, -9.6, -12.6, 5.6, 9.4, 13.0, -15.6, -18.6, -21.6, -24.6, -27.6, -31.0, -34.4, -37.4]
	var rig_works: Array = []
	for r in rows.size():
		var row: Array = rows[r]
		var total := 0.0
		for item in row:
			total += float(item[1])
		var x := -total * 0.5
		var z: float = zs[r]
		var last_x := 0.0
		for i in row.size():
			var item: Array = row[i]
			x += float(item[1]) * 0.5
			var name: String = item[0]
			var tint := M7MeshBuilder.lin(M7WorldData.civ_color(i % 4), 0.5)
			var custom := Color(tint.r, tint.g, tint.b, 0.5)
			if name.begins_with("person"):
				custom = Color(float(i % 4) + 0.5 * 0.98, 0.0, 0.0, 0.0)
			# a small sign floats at roof height, as it will over a building at overview zoom
			var y := 0.0
			if name.begins_with("badge_"):
				y = 0.0345 * float(item[2]) + 0.01
			elif name.begins_with("mod_sign"):
				# a plate is centred on its origin, so a sign stands on its own radius; small ones hang at roof height instead
				y = 0.42 if float(item[2]) < 4.0 else 0.03 * float(item[2]) + 0.01
			# a piece with a zero width shares the x of the one before it (a reservoir behind its dam, highway pieces end to end)
			var px := last_x if float(item[1]) == 0.0 else x
			var pz := z + (float(item[3]) if item.size() > 3 else 0.0)
			batch.add(name, Transform3D(Basis(Vector3.UP, 0.0).scaled(Vector3.ONE * float(item[2])), Vector3(px, y, pz)), custom, false)
			# the working works move: smoke, the pumpjack's beam, the flare and the traffic go through the rig
			var rig_kind := ""
			match name:
				"power_station_coal": rig_kind = "power_coal"
				"power_station_oil": rig_kind = "power_oil"
				"oil_well": rig_kind = "oil_well"
				"refinery": rig_kind = "refinery"
				"assembly_hall": rig_kind = "assembly_hall"
				"fertilizer_works": rig_kind = "fertilizer_works"
				"aluminium_works": rig_kind = "aluminium_works"
				"arc_furnace": rig_kind = "arc_furnace"
				"broadcast_mast": rig_kind = "broadcast_mast"
				"reactor": rig_kind = "reactor"
				"enrichment_works_own": rig_kind = "enrichment_works_own"
				"radar_mast": rig_kind = "radar"
				"sky_block_1", "sky_block_2", "sky_block_3", "suburb_block": rig_kind = "glow"   # a lit town's night glow; it shows only under the night look
			if rig_kind != "":
				rig_works.append({"kind": rig_kind, "pos": centre + Vector3(px, 0.0, pz), "yaw": 0.0, "scale": float(item[2]), "state": "work", "seed": "%s%d" % [name, r]})
			if float(item[1]) > 0.0:
				last_x = x
			x += float(item[1]) * 0.5
	batch.build(stage, kit, Callable(builder, "_material_for"))
	# the traffic: cars and trucks both ways along the five highway pieces (x of that row's first piece, z -13.0 to -12.2)
	var hx := _gallery_x(rows[5], 0)
	var tint0 := M7MeshBuilder.lin(M7WorldData.civ_color(0), 0.5)
	rig_works.append({"kind": "traffic", "pos": centre, "path": [centre + Vector3(hx, 0.0, zs[5] - 0.5), centre + Vector3(hx, 0.0, zs[5] + 0.5)], "state": "work", "cars": 4, "trucks": 2,
		"tint": Color(tint0.r, tint0.g, tint0.b, 0.5), "seed": "gallery-highway"})
	# three aircraft shuttling over a route along the airfield row's front (x -2.4 to 2.4, z 11.9), climbing from one end and descending to the other
	rig_works.append({"kind": "air", "pos": centre, "path": [centre + Vector3(-2.4, 0.0, 11.9), centre + Vector3(2.4, 0.0, 11.9)], "state": "work", "planes": 3,
		"tint": Color(tint0.r, tint0.g, tint0.b, 0.5), "seed": "gallery-air"})
	# the launch: the rocket rises from the launched pad (row 14, x 2.75) every 14 s
	var pad_x := _gallery_x(rows[14], 4)
	rig_works.append({"kind": "launch", "pos": centre + Vector3(pad_x, 0.0, zs[14]), "yaw": 0.0, "scale": 0.95, "state": "work", "t0": 0.0, "loop": 14.0, "seed": "gallery-launch"})
	if modern_rig != null:
		modern_rig.demo = true
		modern_rig.sync(rig_works)
	return centre

## The x the gallery gives row item `index` (the same running layout the loop uses; zero-width pieces share their neighbour's x). Used to lay the traffic over the highway pieces.
static func _gallery_x(row: Array, index: int) -> float:
	var total := 0.0
	for item in row:
		total += float(item[1])
	var x := -total * 0.5
	var last_x := 0.0
	for i in row.size():
		var item: Array = row[i]
		x += float(item[1]) * 0.5
		var px := last_x if float(item[1]) == 0.0 else x
		if i == index:
			return px
		if float(item[1]) > 0.0:
			last_x = x
		x += float(item[1]) * 0.5
	return 0.0

## The climate's tint on the world (docs/MVP/47 §5.6, D6): the shared climate stress, 0 to 100, warms and dirties the distance haze, capped so the map stays readable. The depth fog's colour is the only
## thing touched (the day and night looks leave it alone); 0 restores the clear day.
const CLEAR_FOG := Color("#c9dbe2")
const SMOG_FOG := Color("#c9ab7c")
func set_climate(stress: float) -> void:
	if environment == null:
		return
	var k := clampf(stress / 100.0, 0.0, 1.0)
	environment.fog_light_color = CLEAR_FOG.lerp(SMOG_FOG, 0.6 * k)

## Dev aid for scenarios (modern-world, docs/MVP/47 §5): the Modern world layer over a real stretch of map around `centre` (the capital's view): a soft-claim halo over a ring of rival tiles to the north-west,
## fallout over a poisoned patch to the east that a strike has just hit (it replays every 9 s), Charter badges over the town and over a rival's, a bloc pennant, and the climate at `climate`. Returns `centre`.
func show_modern_world(centre: Vector3, climate: float, capital_tile: int = -1) -> Vector3:
	set_climate(climate)
	var ground := func(x: float, z: float) -> Vector3:
		return Vector3(x, maxf(world.height_at(Vector2(x, z)), 0.0), z)
	# the hex neighbours of a tile: two on its row, four on the rows above and below
	var ring1 := [Vector2(1.0, 0.0), Vector2(-1.0, 0.0), Vector2(0.5, 0.866), Vector2(-0.5, 0.866), Vector2(0.5, -0.866), Vector2(-0.5, -0.866)]
	var ring2 := [Vector2(2.0, 0.0), Vector2(-2.0, 0.0), Vector2(1.0, 1.732), Vector2(-1.0, 1.732), Vector2(1.0, -1.732), Vector2(-1.0, -1.732), Vector2(1.5, 0.866), Vector2(-1.5, 0.866), Vector2(1.5, -0.866), Vector2(-1.5, -0.866)]
	var halo_centre := Vector2(centre.x - 2.5, centre.z - 1.8)
	var halo: Array = []
	var tint := M7MeshBuilder.lin(M7WorldData.civ_color(1), 0.5)
	halo.append({"pos": ground.call(halo_centre.x, halo_centre.y), "tint": Color(tint.r, tint.g, tint.b, 0.5), "strength": 1.0})
	for off in ring1:
		halo.append({"pos": ground.call(halo_centre.x + off.x, halo_centre.y + off.y), "tint": Color(tint.r, tint.g, tint.b, 0.5), "strength": 0.8})
	for off in ring2:
		halo.append({"pos": ground.call(halo_centre.x + off.x, halo_centre.y + off.y), "tint": Color(tint.r, tint.g, tint.b, 0.5), "strength": 0.35})
	var hit := Vector2(centre.x + 2.6, centre.z + 1.2)
	var fallout: Array = [{"pos": ground.call(hit.x, hit.y), "level": 90.0}]
	for off in ring1:
		fallout.append({"pos": ground.call(hit.x + off.x, hit.y + off.y), "level": 55.0})
	for k in ring2.size():
		if k % 2 == 0:
			fallout.append({"pos": ground.call(hit.x + ring2[k].x, hit.y + ring2[k].y), "level": 18.0})
	var tint0 := M7MeshBuilder.lin(M7WorldData.civ_color(0), 0.5)
	var data := {
		"halo": halo,
		"fallout": fallout,
		"badges": [{"pos": ground.call(centre.x, centre.z), "tile": capital_tile, "charter": 1}, {"pos": ground.call(halo_centre.x, halo_centre.y), "charter": 3, "remembered": true}, {"pos": ground.call(hit.x, hit.y), "charter": 2}],
		"blocs": [{"pos": ground.call(centre.x, centre.z), "tint": Color(tint0.r, tint0.g, tint0.b, 0.5)}],
		"strikes": [{"from": ground.call(centre.x - 4.2, centre.z + 3.4), "to": ground.call(hit.x, hit.y), "t0": 0.0, "loop": 9.0}],
	}
	if world_layer != null:
		world_layer.demo = true
		world_layer.camera = camera
		world_layer.sync(data)
	return centre

## Dev aid: holds every strike of the world layer at `t` seconds into its run (-1 lets it play), so a capture can photograph the trail (0 to 1.5), the flash (1.5 to 2.4) or the crater (after).
## Dev aid: the stage centre of the Modern gallery already built (the origin when none), so a scenario can move the camera along it without building it twice.
func show_modern_gallery_origin() -> Vector3:
	var stage := world_root.get_node_or_null("ModernGallery") as Node3D
	return stage.position if stage != null else Vector3.ZERO

func modern_kit_built() -> bool:
	return kit != null and kit.modern_built

## Dev aid: holds every launch of the Modern rig at `t` seconds into its run (-1 lets it play): 0 to 1.5 the rocket stands, 1.5 to 3 the flame lights, after 3 it climbs.
func hold_modern_launch(t: float) -> void:
	if modern_rig != null:
		modern_rig.launch_clock = t

func hold_modern_strike(t: float) -> void:
	if world_layer != null:
		world_layer.fixed_time = t

func show_discovery_gallery() -> Vector3:
	kit.ensure_discovery()
	var stage := Node3D.new()
	stage.name = "DiscoveryGallery"
	var centre := Vector3(-5.0, 0.25, world.height * M7WorldData.S * 0.5)
	stage.position = centre
	world_root.add_child(stage)
	var floor_mesh := MeshInstance3D.new()
	var plane := PlaneMesh.new()
	plane.size = Vector2(12.0, 72.0)
	floor_mesh.mesh = plane
	floor_mesh.position = Vector3(0.0, -0.01, -21.2)
	var floor_material := StandardMaterial3D.new()
	floor_material.albedo_color = Color("#7a9a52")
	floor_material.roughness = 1.0
	floor_mesh.material_override = floor_material
	stage.add_child(floor_mesh)
	var batch := M7Batcher.new()
	batch.chunk_size = 100.0
	# [mesh, width it needs, scale]; the coal mine's body gets its wheel and the engine its beam fitted at the pivot
	var rows := [
		[["coal_mine", 0.7, 1.35], ["coal_mine_idle", 0.7, 1.35], ["coal_mine_flooded", 0.7, 1.35], ["coal_mine_pumped", 0.7, 1.35], ["coal_mine_site", 0.6, 1.35]],
		[["atmospheric_engine", 0.7, 1.35], ["atmospheric_engine_idle", 0.7, 1.35], ["factory", 0.75, 1.3], ["factory_cold", 0.75, 1.3], ["factory_site", 0.7, 1.3]],
		[["bastion_1", 1.0, 1.0], ["bastion_2", 1.0, 1.0], ["bastion_3", 1.0, 1.0], ["bastion_4", 1.0, 1.0], ["bastion_4_idle", 1.0, 1.0]],
		[["galley", 0.8, 1.3], ["cog", 0.8, 1.3], ["caravel", 0.75, 1.3], ["galleon", 0.9, 1.3]],
		[["field_three_0", 1.1, 1.0], ["field_four_0", 1.1, 1.0], ["field_four_1", 1.1, 1.0], ["field_four_2", 1.1, 1.0], ["field_four_3", 1.1, 1.0], ["hedge_line", 0.4, 1.4]],
		[["colony_pennant", 0.4, 1.6], ["mark_dormant", 0.3, 2.4], ["mark_blocked", 0.3, 2.4], ["mark_flooded", 0.3, 2.4], ["mark_anchor", 0.3, 2.4], ["mark_strained", 0.3, 2.4], ["mark_blockaded", 0.3, 2.4]],
		# P1: the coke oven, the navigation canal tile, the lock and a barge on it (the barge is set by hand below), the toll gate
		[["coke_oven", 0.5, 1.5], ["coke_oven_idle", 0.5, 1.5], ["canal_nav_straight", 0.9, 1.0], ["canal_nav_lock", 0.9, 1.0], ["toll_gate", 0.5, 1.8]],
		# P1: the garden, the society and the exchange house, working and idle
		[["botanical_garden", 0.6, 1.4], ["botanical_garden_idle", 0.6, 1.4], ["learned_society", 0.35, 1.8], ["learned_society_idle", 0.35, 1.8], ["exchange_house", 0.45, 1.6], ["exchange_house_idle", 0.45, 1.6]],
		# P1: the Renaissance Palace, its plot and its four stages
		[["renaissance_palace_site", 1.1, 0.9], ["renaissance_palace_1", 1.1, 0.9], ["renaissance_palace_2", 1.1, 0.9], ["renaissance_palace_3", 1.1, 0.9], ["renaissance_palace_4", 1.1, 0.9]],
		# P1 figures: a soldier for scale, then the engineer, miner, navigator, botanist, operative, bargeman and coachman, and the turnpike coach
		[["person_soldier", 0.3, 2.4], ["person_engineer", 0.3, 2.4], ["person_miner", 0.3, 2.4], ["person_navigator", 0.4, 2.4], ["person_botanist", 0.35, 2.4], ["person_operative", 0.3, 2.4],
			["person_bargeman", 0.4, 2.4], ["person_coachman", 0.4, 2.4], ["coach", 0.6, 2.0]],
		# P1 bastion damage (docs/MVP/39 §4.5): the whole fort, then cracked, breached and ruined, each turned about Y by 90 degrees so the break faces +X (an
		# attacker's side); beside them the E5 wall at the same bands for scale
		[["bastion_4", 1.0, 1.0, 1.5708], ["bastion_cracked", 1.0, 1.0, 1.5708], ["bastion_breach", 1.0, 1.0, 1.5708], ["bastion_ruin", 1.1, 1.0, 1.5708],
			["wall_seg", 0.4, 1.6], ["wall_seg_cracked", 0.4, 1.6], ["wall_seg_breach", 0.4, 1.6]],
		# P1 fishing and sugar: the lugger stowed and trawling, the offshore bank, the cane field growing and at harvest
		[["lugger", 0.5, 1.8], ["lugger_netting", 0.7, 1.8], ["fishing_bank", 0.7, 1.5], ["field_cane", 1.1, 1.0], ["field_cane_cut", 1.1, 1.0]],
		# P1 cargo for the flows layer: coal, coke, sugar loaves and salt cod
		[["cargo_coal", 0.2, 3.0], ["cargo_coke", 0.2, 3.0], ["cargo_sugar", 0.2, 3.0], ["cargo_cod", 0.2, 3.0]],
		# P2 buildings and props: embassy flag, observatory, greenhouse, news board, the E4 harbor beside a galleon (the scale audit), the three exchange crops
		[["embassy_flag", 0.4, 2.0], ["observatory", 0.5, 2.0], ["greenhouse", 0.7, 1.7], ["news_board", 0.5, 2.0], ["harbor", 0.9, 1.3], ["galleon", 0.9, 1.3],
			["crop_maize", 0.2, 3.5], ["crop_potato", 0.2, 3.5], ["crop_tobacco", 0.2, 3.5]],
		# P2 figures (a soldier for scale) and the extra cargo: plate glass, parts, acid, alkali, pamphlets, instruments
		[["person_soldier", 0.3, 2.4], ["person_merchant", 0.3, 2.4], ["person_master_mason", 0.3, 2.4], ["cargo_glass", 0.2, 3.0], ["cargo_parts", 0.2, 3.0],
			["cargo_acid", 0.2, 3.0], ["cargo_alkali", 0.2, 3.0], ["cargo_pamphlets", 0.2, 3.0], ["cargo_instruments", 0.2, 3.0]],
	]
	var rig_works := []
	for r in rows.size():
		var row: Array = rows[r]
		var total := 0.0
		for item in row:
			total += float(item[1])
		var x := -total * 0.5
		var z: float = [2.4, 0.2, -2.2, -5.2, -8.0, -10.4, -12.8, -15.2, -18.4, -21.6, -24.6, -27.4, -29.8, 5.4, 8.2][r]
		for i in row.size():
			var item: Array = row[i]
			x += float(item[1]) * 0.5
			var name: String = item[0]
			var tint := M7MeshBuilder.lin(M7WorldData.civ_color(i % 4), 0.5)
			var custom := Color(tint.r, tint.g, tint.b, 0.5)
			var s := float(item[2])
			var y := 0.0
			if name.begins_with("mark_"):
				y = 0.2
			if name.begins_with("person"):
				custom = Color(float(i % 4) + 0.5 * 0.98, 0.0, 0.0, 0.0)
			# works that move are drawn from their body meshes and handed to the Discovery rig (the wheel and the beam turn; the chimneys smoke)
			var rig_kind := ""
			var rig_state := ""
			match name:
				"coal_mine": rig_kind = "coal_mine"; rig_state = "work"; name = "coal_mine_body"
				"atmospheric_engine": rig_kind = "atmospheric_engine"; rig_state = "work"; name = "atmospheric_engine_body"
				"factory": rig_kind = "factory"; rig_state = "work"
				"coke_oven": rig_kind = "coke_oven"; rig_state = "work"
			if rig_kind != "":
				rig_works.append({"kind": rig_kind, "pos": centre + Vector3(x, y, z), "yaw": 0.0, "scale": s, "state": rig_state, "seed": "%s%d" % [rig_kind, i]})
			var yaw: float = float(item[3]) if item.size() > 3 else 0.0
			var dmg_state := ""
			match name:
				"bastion_cracked": dmg_state = "cracked"
				"bastion_breach": dmg_state = "breach"
				"bastion_ruin": dmg_state = "ruin"
			if dmg_state != "":
				rig_works.append({"kind": "bastion_fort", "pos": centre + Vector3(x, y, z), "yaw": yaw, "scale": s, "state": dmg_state, "seed": name})
			batch.add(name, Transform3D(Basis(Vector3.UP, yaw).scaled(Vector3.ONE * s), Vector3(x, y, z)), custom, false)
			if name == "canal_nav_lock":
				# a coal barge in the lock chamber, lying along the canal (the barge's bow is +Z, the canal runs along X)
				batch.add("barge_coal", Transform3D(Basis(Vector3.UP, PI * 0.5).scaled(Vector3.ONE * s), Vector3(x, 0.0, z)), custom, false)
			elif name == "canal_nav_straight":
				batch.add("barge_coal", Transform3D(Basis(Vector3.UP, PI * 0.5).scaled(Vector3.ONE * s), Vector3(x + 0.05, 0.0, z)), custom, false)
			x += float(item[1]) * 0.5
	batch.build(stage, kit, Callable(builder, "_material_for"))
	if discovery_rig != null:
		discovery_rig.demo = true
		discovery_rig.sync(rig_works)
	if lane_overlay != null:
		lane_overlay.load_demo(centre)
	if colony_overlay != null:
		colony_overlay.load_demo(centre)
	return centre

## Dev aid for scenarios (fief-overlays, docs/MVP/32): fills the Faith & Fief overlay tables from the live map round the human capital (pilgrimage routes,
## quarantine, disease spreading, outbreaks) and returns where to look (the origin when the map has no suitable ground).
func show_fief_overlay_demo() -> Vector3:
	return fief_overlay.load_demo() if fief_overlay != null else Vector3.ZERO

## Dev aid for scenarios (ind-town): where the first railway's train is now (the origin when no railway is drawn).
func train_focus() -> Vector3:
	if discovery_rig == null or discovery_rig.trains.is_empty():
		return Vector3.ZERO
	return (discovery_rig.trains[0].nodes[0] as MeshInstance3D).global_position

## Dev aid for Modern route captures: the first operational aircraft's live position.
func modern_aircraft_focus() -> Vector3:
	return modern_rig.aircraft_focus() if modern_rig != null else Vector3.ZERO

## Dev aid for scenarios: where the first quarantine gate of the overlay demo stands (the origin when none).
func fief_gate_focus() -> Vector3:
	return fief_overlay.gate_focus if fief_overlay != null else Vector3.ZERO

## A raid or assault skirmish on the map (see skirmish_rig.gd); returns [id, seconds], or [-1, 0] when it cannot play there.
func skirmish_start(spec: Dictionary) -> Array:
	return skirmish_rig.start(spec) if skirmish_rig != null else [-1, 0.0]

func skirmish_alive(id: int) -> bool:
	return skirmish_rig != null and skirmish_rig.alive(id)

func skirmish_clear() -> void:
	if skirmish_rig != null:
		skirmish_rig.clear()

## Dev aid for scenarios: where the latest skirmish is being fought (the origin when none).
func skirmish_focus() -> Vector3:
	return skirmish_rig.focus() if skirmish_rig != null else Vector3.ZERO

## Dev aid for scenarios: where a feast is under way now (the origin when none).
func feast_focus() -> Vector3:
	if feast_rig == null:
		return Vector3.ZERO
	for site in feast_rig.sites:
		if site.shown:
			var c: Vector2 = site.centre
			return Vector3(c.x, maxf(world.height_at(c), 0.0), c.y)
	return Vector3.ZERO

func _process(_delta: float) -> void:
	_tick_night_moment(_delta)
	if builder != null:
		builder.update_herds()
	if skirmish_rig != null and not skirmish_rig.fights.is_empty():
		skirmish_rig.update(_delta, clampf(1.25 + (camera_distance - 8.0) / 24.0, 1.25, 2.6), clampf(camera_distance / 12.0, 1.0, 6.0), camera.global_position if camera != null else Vector3.ZERO)
	if signal_rig != null:
		signal_rig.update(Time.get_ticks_msec() / 1000.0)
	if discovery_rig != null and discovery_rig.demo:
		discovery_rig.update(Time.get_ticks_msec() / 1000.0)
	if modern_rig != null and modern_rig.demo:
		modern_rig.update(Time.get_ticks_msec() / 1000.0)
	if world_layer != null and world_layer.demo:
		world_layer.update(Time.get_ticks_msec() / 1000.0)
	if lane_overlay != null and lane_overlay.demo:
		lane_overlay.update(Time.get_ticks_msec() / 1000.0)
	if colony_overlay != null and colony_overlay.demo:
		colony_overlay.update(Time.get_ticks_msec() / 1000.0)

func set_season(season: int) -> void:
	_apply_season(season)
	if mats.has("terrain"):
		mats.terrain.set_shader_parameter("overlay_forecast", 1.0 if season >= 2 else 0.0)

func set_overlay(mode: int) -> void:
	overlay_mode = clampi(mode, 0, 7)
	if mats.has("terrain"):
		mats.terrain.set_shader_parameter("overlay_mode", overlay_mode)
		mats.terrain.set_shader_parameter("claim_overlay_strength", 1.35 if overlay_mode == 1 else 0.0)

## The Health layer (docs/MVP/32 §8.4): the land greys so the stain, the signs and the whole three-year trail of where sickness travelled stand out.
func set_health_layer(on: bool) -> void:
	if mats.has("terrain"):
		mats.terrain.set_shader_parameter("health_dim", 1.0 if on else 0.0)
	if fief_overlay != null:
		fief_overlay.set_health_view(on)

func set_supply_network_visible(enabled: bool) -> void:
	if builder != null:
		builder.set_supply_network_visible(enabled)

## Preview the Beacon's exact hex influence field, site-fit heatmap, and hovered fit.
## site_fit is -1 when the tile is unexplored, otherwise 0..1. site_state is RGBA8 per map tile.
func set_beacon_preview(tile: int, site_fit: float, site_state: PackedByteArray) -> void:
	beacon_preview_tile = tile
	if not mats.has("terrain"):
		return
	if site_state.size() != world.width * world.height * 4:
		site_state = PackedByteArray()
		site_state.resize(world.width * world.height * 4)
	beacon_site_image.set_data(world.width, world.height, false, Image.FORMAT_RGBA8, site_state)
	beacon_site_texture.update(beacon_site_image)
	mats.terrain.set_shader_parameter("beacon_site_state", beacon_site_texture)
	var enabled := tile >= 0 and tile < world.width * world.height
	mats.terrain.set_shader_parameter("beacon_preview_enabled", enabled)
	if not enabled:
		return
	var xy: Vector2i = world.tile_xy(tile)
	var axial_q := xy.x - int((xy.y - (xy.y & 1)) / 2)
	mats.terrain.set_shader_parameter("beacon_preview_axial", Vector2(axial_q, xy.y))
	mats.terrain.set_shader_parameter("beacon_preview_uv", Vector2((xy.x + 0.5) / float(world.width), (xy.y + 0.5) / float(world.height)))
	mats.terrain.set_shader_parameter("beacon_preview_fit", clampf(site_fit, -1.0, 1.0))

func set_camera(target: Vector3, yaw: float, pitch: float, distance: float) -> void:
	if camera == null:
		return
	camera_focus = target
	camera_distance = distance
	if builder != null and builder.trail_node != null:
		# tracks widen as the camera pulls back, so a footpath is still there at region zoom
		(builder.trail_node.material_override as ShaderMaterial).set_shader_parameter("width_boost", clampf(distance / 16.0, 1.0, 3.6))
		if builder.road_node != null:
			(builder.road_node.material_override as ShaderMaterial).set_shader_parameter("width_boost", clampf(distance / 22.0, 1.0, 2.6))
	if fief_overlay != null:
		fief_overlay.set_boost(clampf(distance / 22.0, 1.0, 2.6))
	if lane_overlay != null:
		lane_overlay.set_boost(clampf(distance / 22.0, 1.0, 2.6))
	if colony_overlay != null:
		colony_overlay.set_boost(clampf(distance / 22.0, 1.0, 2.6))
	var regional := distance > 38.0
	if builder != null:
		builder.set_regional_lod(regional)
	if regional != regional_render_scale_active:
		regional_render_scale_active = regional
		var viewport := get_viewport()
		viewport.scaling_3d_mode = Viewport.SCALING_3D_MODE_FSR
		viewport.scaling_3d_scale = 0.75 if regional else 1.0
	var off := Vector3(sin(yaw) * cos(pitch), sin(pitch), cos(yaw) * cos(pitch)) * distance
	camera.position = target + off
	camera.look_at(target, Vector3.UP)
	sun.rotation = Vector3(deg_to_rad(-38.0 if world.season != 3 else -28.0), yaw - deg_to_rad(40.0), 0)
	sun.directional_shadow_max_distance = clampf(distance * 1.7, 10.0, 220.0)
	sun.directional_shadow_mode = DirectionalLight3D.SHADOW_PARALLEL_4_SPLITS if distance < 10.0 else DirectionalLight3D.SHADOW_PARALLEL_2_SPLITS
	RenderingServer.global_shader_parameter_set("fig_scale", clampf(1.25 + (distance - 8.0) / 24.0, 1.25, 2.6))
	environment.fog_depth_begin = distance * 1.05
	environment.fog_depth_end = distance * 3.2
	environment.fog_depth_curve = 1.4
	environment.fog_density = 0.35 if distance < 120.0 else 0.25
	camera_attributes.dof_blur_far_enabled = distance < 10.0
	camera_attributes.dof_blur_far_distance = distance * 1.35
	camera_attributes.dof_blur_far_transition = distance * 0.9
	camera_attributes.dof_blur_near_enabled = distance < 10.0
	camera_attributes.dof_blur_near_distance = distance * 0.55
	camera_attributes.dof_blur_near_transition = distance * 0.3
	camera_attributes.dof_blur_amount = 0.05
	environment.ssao_radius = clampf(distance * 0.012, 0.12, 1.2)
	environment.ssao_enabled = distance < 10.0
	mats.terrain.set_shader_parameter("territory_strength", smoothstep(7.0, 60.0, distance) * 1.5 + smoothstep(60.0, 150.0, distance) * 0.9)
	mats.border.set_shader_parameter("glow_strength", 0.45 + 0.55 * smoothstep(6.0, 40.0, distance))
	var far := distance > 70.0
	world_root.get_node("Borders").visible = not far
	world_root.get_node("BordersFar").visible = far
	var detail := 1.0 if distance < 8.0 else (0.5 if distance < 24.0 else 0.0)
	mats.terrain.set_shader_parameter("terrain_detail", detail)
	mats.water.set_shader_parameter("water_detail", 1.0 if distance < 24.0 else 0.0)
	RenderingServer.global_shader_parameter_set("cloud_amount", 1.0 if distance < 24.0 else 0.0)
	_set_villages()

func _make_state_texture() -> void:
	state_image = Image.create(world.width, world.height, false, Image.FORMAT_RGBA8)
	state_texture = ImageTexture.create_from_image(state_image)
	_update_state_texture()

func _make_overlay_texture() -> void:
	var data := PackedByteArray()
	data.resize(world.width * world.height * 4)
	overlay_image = Image.create_from_data(world.width, world.height, false, Image.FORMAT_RGBA8, data)
	overlay_texture = ImageTexture.create_from_image(overlay_image)
	e3_overlay_image = Image.create(world.width, world.height, false, Image.FORMAT_RGBA8)
	e3_overlay_texture = ImageTexture.create_from_image(e3_overlay_image)
	forest_overlay_image = Image.create(world.width, world.height, false, Image.FORMAT_RGBA8)
	forest_overlay_texture = ImageTexture.create_from_image(forest_overlay_image)
	_update_overlay_texture()
	_update_e3_overlay_texture()
	_update_forest_overlay_texture()

func _make_beacon_site_texture() -> void:
	var data := PackedByteArray()
	data.resize(world.width * world.height * 4)
	beacon_site_image = Image.create_from_data(world.width, world.height, false, Image.FORMAT_RGBA8, data)
	beacon_site_texture = ImageTexture.create_from_image(beacon_site_image)

func _update_overlay_texture() -> void:
	if overlay_image == null or world == null:
		return
	if world.overlay_bytes.size() == world.width * world.height * 4:
		overlay_image.set_data(world.width, world.height, false, Image.FORMAT_RGBA8, world.overlay_bytes)
		overlay_texture.update(overlay_image)
		if mats.has("terrain"):
			mats.terrain.set_shader_parameter("overlay_state", overlay_texture)
		return
	var data := PackedByteArray()
	data.resize(world.width * world.height * 4)
	for t in world.width * world.height:
		var o := t * 4
		data[o] = world.food_overlay[t] if t < world.food_overlay.size() else 0
		data[o + 1] = world.forecast_overlay[t] if t < world.forecast_overlay.size() else 0
		data[o + 2] = world.method_overlay[t] if t < world.method_overlay.size() else 0
		data[o + 3] = world.method_fallback_overlay[t] if t < world.method_fallback_overlay.size() else 0
	overlay_image.set_data(world.width, world.height, false, Image.FORMAT_RGBA8, data)
	overlay_texture.update(overlay_image)
	if mats.has("terrain"):
		mats.terrain.set_shader_parameter("overlay_state", overlay_texture)

func _update_e3_overlay_texture() -> void:
	if e3_overlay_image == null or world == null:
		return
	if world.e3_overlay_bytes.size() == world.width * world.height * 4:
		e3_overlay_image.set_data(world.width, world.height, false, Image.FORMAT_RGBA8, world.e3_overlay_bytes)
		e3_overlay_texture.update(e3_overlay_image)
		if mats.has("terrain"):
			mats.terrain.set_shader_parameter("e3_overlay_state", e3_overlay_texture)
	elif e3_overlay_texture != null:
		var blank := PackedByteArray()
		blank.resize(world.width * world.height * 4)
		e3_overlay_image.set_data(world.width, world.height, false, Image.FORMAT_RGBA8, blank)
		e3_overlay_texture.update(e3_overlay_image)

func _update_forest_overlay_texture() -> void:
	if forest_overlay_image == null or world == null:
		return
	var data := PackedByteArray()
	data.resize(world.width * world.height * 4)
	for t in range(world.width * world.height):
		var o := t * 4
		var band: int = world.forest_overlay[t] if t < world.forest_overlay.size() else 0
		data[o] = band
		data[o + 3] = 255
	forest_overlay_image.set_data(world.width, world.height, false, Image.FORMAT_RGBA8, data)
	forest_overlay_texture.update(forest_overlay_image)
	if mats.has("terrain"):
		mats.terrain.set_shader_parameter("forest_overlay_state", forest_overlay_texture)

func _update_state_texture() -> void:
	if world.state_bytes.size() == world.width * world.height * 4:
		state_image.set_data(world.width, world.height, false, Image.FORMAT_RGBA8, world.state_bytes)
		state_texture.update(state_image)
		if mats.has("terrain"):
			mats.terrain.set_shader_parameter("tile_state", state_texture)
		return
	for t in world.width * world.height:
		var owner_code := clampi(world.owner[t] + 1, 0, 255)
		state_image.set_pixel(t % world.width, t / world.width,
			Color(owner_code / 255.0, world.claim[t] / 255.0, world.visibility[t] * 0.5,
				clampi(world.claimant[t] + 1, 0, 255) / 255.0))
	state_texture.update(state_image)
	if mats.has("terrain"):
		mats.terrain.set_shader_parameter("tile_state", state_texture)

func _make_materials() -> void:
	var civ_colors := PackedVector3Array()
	for i in 8:
		var c := M7WorldData.civ_color(i).srgb_to_linear()
		civ_colors.append(Vector3(c.r, c.g, c.b))
	var terrain := ShaderMaterial.new()
	terrain.shader = load("res://Renderer/LowPoly3D/Shaders/terrain.gdshader")
	terrain.set_shader_parameter("civ_col", civ_colors)
	terrain.set_shader_parameter("tile_state", state_texture)
	terrain.set_shader_parameter("overlay_state", overlay_texture)
	terrain.set_shader_parameter("e3_overlay_state", e3_overlay_texture)
	terrain.set_shader_parameter("forest_overlay_state", forest_overlay_texture)
	terrain.set_shader_parameter("beacon_site_state", beacon_site_texture)
	terrain.set_shader_parameter("map_size", Vector2(world.width, world.height))
	terrain.set_shader_parameter("overlay_forecast", 1.0 if world.season >= 2 else 0.0)
	mats.terrain = terrain
	set_overlay(overlay_mode)
	var water := ShaderMaterial.new()
	water.shader = load("res://Renderer/LowPoly3D/Shaders/water.gdshader")
	mats.water = water
	var river := ShaderMaterial.new()
	river.shader = load("res://Renderer/LowPoly3D/Shaders/river.gdshader")
	mats.river = river
	var border := ShaderMaterial.new()
	border.shader = load("res://Renderer/LowPoly3D/Shaders/border.gdshader")
	border.render_priority = 1
	mats.border = border
	var prop := ShaderMaterial.new()
	prop.shader = load("res://Renderer/LowPoly3D/Shaders/prop.gdshader")
	mats.prop = prop
	var prop_wind := ShaderMaterial.new()
	prop_wind.shader = prop.shader
	prop_wind.set_shader_parameter("wind", 0.35)
	prop_wind.set_shader_parameter("burn_hide", 2)      # trees burn away
	mats.prop_wind = prop_wind
	var grass_wind := ShaderMaterial.new()
	grass_wind.shader = prop.shader
	grass_wind.set_shader_parameter("wind", 0.35)
	grass_wind.set_shader_parameter("burn_hide", 1)     # grass and low plants burn away
	mats.grass_wind = grass_wind
	var banner := ShaderMaterial.new()
	banner.shader = prop.shader
	banner.set_shader_parameter("wind", 0.25)
	banner.set_shader_parameter("lod_grow", 1.5)
	banner.set_shader_parameter("billboard_y", true)
	mats.banner = banner
	var deposit := ShaderMaterial.new()                # grows with the camera distance like people do, so a deposit still reads zoomed out
	deposit.shader = prop.shader
	deposit.set_shader_parameter("lod_grow", 1.2)
	mats.deposit = deposit
	var figure := ShaderMaterial.new()
	figure.shader = prop.shader
	figure.set_shader_parameter("is_figure", true)
	var figure_tints := PackedVector3Array()
	for civ in 8:
		var lin := M7WorldData.civ_color(civ).srgb_to_linear()
		figure_tints.append(Vector3(lin.r, lin.g, lin.b))
	var free_folk := Color("#9a9a9a").srgb_to_linear()
	figure_tints.append(Vector3(free_folk.r, free_folk.g, free_folk.b))
	figure_tints.append(Vector3.ZERO)
	figure.set_shader_parameter("fig_tints", figure_tints)
	mats.figure = figure
	var animal := ShaderMaterial.new()
	animal.shader = prop.shader
	animal.set_shader_parameter("is_animal", true)
	var animal_tints := PackedVector3Array()
	for sp in M7WorldBuilder.SPECIES.size():
		for bin in 8:
			var hv := (bin + 0.5) / 8.0
			var lin := M7MeshBuilder.lin(Color(M7WorldBuilder.SPECIES[sp][1]).lightened(0.12 * (hv - 0.5)), 0.5)
			animal_tints.append(Vector3(lin.r, lin.g, lin.b))
	while animal_tints.size() < 80:
		animal_tints.append(Vector3.ZERO)
	animal.set_shader_parameter("animal_tints", animal_tints)
	mats.animal = animal
	var fire := ShaderMaterial.new()
	fire.shader = load("res://Renderer/LowPoly3D/Shaders/fire.gdshader")
	mats.fire = fire
	var shadow := ShaderMaterial.new()
	shadow.shader = load("res://Renderer/LowPoly3D/Shaders/shadow_disc.gdshader")
	mats.shadow_disc = shadow
	var smoke := ShaderMaterial.new()
	smoke.shader = load("res://Renderer/LowPoly3D/Shaders/smoke.gdshader")
	mats.smoke = smoke

func _make_environment() -> void:
	var world_environment := WorldEnvironment.new()
	environment = Environment.new()
	var sky := Sky.new()
	var sky_material := ProceduralSkyMaterial.new()
	sky_material.sky_top_color = Color("#5f93c9")
	sky_material.sky_horizon_color = Color("#cfe0e6")
	sky_material.ground_horizon_color = Color("#b9cbd0")
	sky_material.ground_bottom_color = Color("#56707a")
	sky_material.sun_angle_max = 20.0
	sky.sky_material = sky_material
	environment.sky = sky
	environment.background_mode = Environment.BG_SKY
	environment.ambient_light_source = Environment.AMBIENT_SOURCE_SKY
	environment.ambient_light_color = Color("#8fb3dc")
	environment.ambient_light_sky_contribution = 0.55
	environment.ambient_light_energy = 0.75
	environment.reflected_light_source = Environment.REFLECTION_SOURCE_SKY
	environment.tonemap_mode = Environment.TONE_MAPPER_ACES
	environment.tonemap_exposure = 1.05
	environment.tonemap_white = 6.0
	environment.ssao_enabled = true
	environment.ssao_radius = 0.35
	environment.ssao_intensity = 2.2
	environment.ssao_power = 1.6
	environment.ssao_detail = 0.6
	environment.ssao_horizon = 0.06
	environment.ssao_light_affect = 0.15
	environment.ssil_enabled = false
	environment.glow_enabled = true
	environment.glow_intensity = 0.55
	environment.glow_strength = 1.0
	environment.glow_bloom = 0.04
	environment.glow_hdr_threshold = 1.1
	environment.glow_blend_mode = Environment.GLOW_BLEND_MODE_SOFTLIGHT
	environment.fog_enabled = true
	environment.fog_mode = Environment.FOG_MODE_DEPTH
	environment.fog_light_color = Color("#c9dbe2")
	environment.fog_density = 0.6
	environment.fog_sky_affect = 0.6
	environment.fog_aerial_perspective = 0.25
	environment.adjustment_enabled = true
	environment.adjustment_brightness = 1.0
	environment.adjustment_contrast = 1.06
	environment.adjustment_saturation = 1.08
	world_environment.environment = environment
	add_child(world_environment)
	sun = DirectionalLight3D.new()
	sun.shadow_enabled = true
	sun.directional_shadow_mode = DirectionalLight3D.SHADOW_PARALLEL_4_SPLITS
	sun.directional_shadow_blend_splits = true
	sun.shadow_bias = 0.03
	sun.shadow_normal_bias = 0.8
	sun.light_angular_distance = 0.0
	sun.shadow_blur = 1.6
	add_child(sun)

func _make_camera() -> void:
	camera = Camera3D.new()
	camera.name = "Camera3D"
	camera.fov = 30.0
	camera.near = 0.05
	camera.far = 900.0
	camera_attributes = CameraAttributesPractical.new()
	camera.attributes = camera_attributes
	add_child(camera)
	camera.make_current()

## Discovery chart grain (docs/MVP/39 §5): a screen overlay under the HUD. It is created the first time the HUD turns it up (amount above 0) and hidden whenever the
## amount is 0, so a match that never asks for it, and Bronze, Iron and Fief in particular, has no extra full-screen pass at all.
var chart_grain_layer: CanvasLayer
var chart_grain_material: ShaderMaterial

func _make_chart_grain() -> void:
	chart_grain_layer = CanvasLayer.new()
	chart_grain_layer.layer = 0
	var rect := ColorRect.new()
	rect.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	rect.mouse_filter = Control.MOUSE_FILTER_IGNORE
	chart_grain_material = ShaderMaterial.new()
	chart_grain_material.shader = load("res://Renderer/LowPoly3D/Shaders/chart_grain.gdshader")
	rect.material = chart_grain_material
	chart_grain_layer.add_child(rect)
	add_child(chart_grain_layer)

func set_chart_grain(amount: float) -> void:
	if amount <= 0.0:
		if chart_grain_layer != null:
			chart_grain_layer.visible = false
		return
	if chart_grain_layer == null:
		_make_chart_grain()
	chart_grain_layer.visible = true
	chart_grain_material.set_shader_parameter("amount", clampf(amount, 0.0, 1.0))

func _make_grade_overlay() -> void:
	var layer := CanvasLayer.new()
	layer.layer = 0
	var rect := ColorRect.new()
	rect.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	rect.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var grade := ShaderMaterial.new()
	grade.shader = load("res://Renderer/LowPoly3D/Shaders/grade.gdshader")
	rect.material = grade
	layer.add_child(rect)
	add_child(layer)

## Dev-only night look for captures (the game has no day and night cycle): a dim blue sun and sky, cool ambient light, warm hearth lights turned up so lit windows, glowing furnaces and lamps can be photographed.
var dev_night := false

func set_dev_night(on: bool) -> void:
	dev_night = on
	if modern_rig != null:
		modern_rig.set_night(on)   # the Modern city glows show only at night (docs/MVP/47 §5.4)
	if on:
		sun.light_color = Color("#7f95d6")
		sun.light_energy = 0.7
		environment.ambient_light_color = Color("#4a5f94")
		environment.ambient_light_energy = 1.3
		environment.tonemap_exposure = 1.0
		var sky_mat := environment.sky.sky_material as ProceduralSkyMaterial
		sky_mat.sky_top_color = Color("#0b1330")
		sky_mat.sky_horizon_color = Color("#1d2a4d")
		sky_mat.ground_horizon_color = Color("#161f38")
		sky_mat.ground_bottom_color = Color("#0a0f1e")
		for fx in hearth_fx_by_tile.values():
			var light := fx.get("light") as OmniLight3D
			if is_instance_valid(light):
				light.light_energy = 0.8
				light.omni_range = 0.7
	else:
		last_season = -1   # the next season sync restores the day look
		environment.ambient_light_color = Color("#8fb3dc")
		environment.ambient_light_energy = 0.75
		var day := environment.sky.sky_material as ProceduralSkyMaterial
		day.sky_top_color = Color("#5f93c9")
		day.sky_horizon_color = Color("#cfe0e6")
		day.ground_horizon_color = Color("#b9cbd0")
		day.ground_bottom_color = Color("#56707a")

## The KEY-8 night-lights Moment (docs/MVP/41 §9, 46 §8): when a civilization completes Electrification dusk falls for `seconds` over its map, so the gas lamps, lit windows and
## furnace glow can be seen, then the day comes back. It borrows the dev night look; a scenario that already holds the night on is left as it was.
var night_moment_left := 0.0

func play_night_moment(seconds: float) -> void:
	if dev_night and night_moment_left <= 0.0:
		return      # a capture is holding the night itself
	night_moment_left = seconds
	set_dev_night(true)

func _tick_night_moment(delta: float) -> void:
	if night_moment_left <= 0.0:
		return
	night_moment_left -= delta
	if night_moment_left <= 0.0:
		night_moment_left = 0.0
		set_dev_night(false)

func _apply_season(season: int) -> void:
	if season == last_season:
		return
	last_season = season
	var spring := 0.0
	var autumn := 0.0
	var snow := 0.0
	var dry := 0.0
	var line := 1.3
	match season:
		0:
			spring = 1.0
			line = 0.86
		1:
			dry = 1.0
			line = 1.3
		2:
			autumn = 1.0
			line = 0.9
		3:
			snow = 1.0
			line = 0.2
	RenderingServer.global_shader_parameter_set("season_spring", spring)
	RenderingServer.global_shader_parameter_set("season_autumn", autumn)
	RenderingServer.global_shader_parameter_set("season_snow", snow)
	RenderingServer.global_shader_parameter_set("season_dry", dry)
	RenderingServer.global_shader_parameter_set("snow_line", line)
	sun.light_color = Color("#ffe8c6") if season != 3 else Color("#f2f2ff")
	sun.light_energy = 1.8 if season != 3 else 1.5
	for fx in hearth_fx_by_tile.values():
		var light := fx.get("light") as OmniLight3D
		if is_instance_valid(light):
			_set_hearth_light(light, season)
	if dev_night:
		set_dev_night(true)

func _set_villages() -> void:
	var values := PackedVector4Array()
	var limit := 8 if camera_distance < 10.0 else (12 if camera_distance < 24.0 else (6 if camera_distance > 38.0 else 16))
	limit = 48     # the growing core lists one ground patch per claimed ring-2 hex
	var nearest: Array = builder.villages.duplicate()
	nearest.sort_custom(func(a: Vector3, b: Vector3) -> bool:
		return Vector2(a.x - camera_focus.x, a.y - camera_focus.z).length_squared() < \
			Vector2(b.x - camera_focus.x, b.y - camera_focus.z).length_squared())
	for v in nearest:
		if values.size() >= limit:
			break
		values.append(Vector4(v.x, v.y, v.z, 0.0))
	while values.size() < 48:
		values.append(Vector4(-1000.0, -1000.0, 0.0, 0.0))
	mats.terrain.set_shader_parameter("villages", values)
	mats.terrain.set_shader_parameter("village_count", mini(builder.villages.size(), limit))

func _sync_hearth_fx() -> void:
	var active_tiles := {}
	for i in builder.hearths.size():
		var hearth: Vector3 = builder.hearths[i]
		var tile := int(builder.w.settlements[i].tile)
		# glow and smoke belong to a burning fire: none before fire is learned, none once it has gone out
		if not builder._fire_lit(builder.w.settlements[i]):
			continue
		active_tiles[tile] = true
		var fx: Dictionary = hearth_fx_by_tile.get(tile, {})
		var light := fx.get("light") as OmniLight3D
		if not is_instance_valid(light):
			light = OmniLight3D.new()
			light.light_color = Color("#ff9440")
			light.omni_attenuation = 1.6
			light.shadow_enabled = false
			world_root.add_child(light)
			fx["light"] = light
		_set_hearth_light(light, world.season)
		light.position = hearth + Vector3(0.0, 0.08, 0.0)
		var smoke := fx.get("smoke") as GPUParticles3D
		if not is_instance_valid(smoke):
			smoke = _make_smoke()
			world_root.add_child(smoke)
			fx["smoke"] = smoke
		smoke.position = hearth + Vector3(0.0, 0.07, 0.0)
		hearth_fx_by_tile[tile] = fx
	for tile in hearth_fx_by_tile.keys():
		if active_tiles.has(tile):
			continue
		var fx: Dictionary = hearth_fx_by_tile[tile]
		var light := fx.get("light") as OmniLight3D
		if is_instance_valid(light):
			light.queue_free()
		var smoke := fx.get("smoke") as GPUParticles3D
		if is_instance_valid(smoke):
			smoke.queue_free()
		hearth_fx_by_tile.erase(tile)

func _set_hearth_light(light: OmniLight3D, season: int) -> void:
	var energy := 0.18 if season == 3 else 1.2
	var light_range := 0.45 if season == 3 else 0.75
	if light.light_energy != energy:
		light.light_energy = energy
	if light.omni_range != light_range:
		light.omni_range = light_range

func _make_smoke() -> GPUParticles3D:
	var particles := GPUParticles3D.new()
	particles.amount = 14
	particles.lifetime = 5.0
	particles.preprocess = 6.0
	particles.local_coords = false
	var process_material := ParticleProcessMaterial.new()
	process_material.direction = Vector3(0.15, 1.0, 0.0)
	process_material.spread = 8.0
	process_material.initial_velocity_min = 0.05
	process_material.initial_velocity_max = 0.08
	process_material.gravity = Vector3(0.03, 0.005, 0.01)
	process_material.scale_min = 0.6
	process_material.scale_max = 1.0
	var curve := Curve.new()
	curve.add_point(Vector2(0.0, 0.35))
	curve.add_point(Vector2(1.0, 2.4))
	var curve_texture := CurveTexture.new()
	curve_texture.curve = curve
	process_material.scale_curve = curve_texture
	var gradient := Gradient.new()
	gradient.set_color(0, Color(1, 1, 1, 0))
	gradient.set_color(1, Color(1, 1, 1, 0))
	gradient.add_point(0.12, Color(1, 1, 1, 0.75))
	gradient.add_point(0.6, Color(1, 1, 1, 0.35))
	var gradient_texture := GradientTexture1D.new()
	gradient_texture.gradient = gradient
	process_material.color_ramp = gradient_texture
	particles.process_material = process_material
	var quad := QuadMesh.new()
	quad.size = Vector2(0.07, 0.07)
	quad.material = mats.smoke
	particles.draw_pass_1 = quad
	particles.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	particles.visibility_aabb = AABB(Vector3(-1, -0.5, -1), Vector3(2, 3, 2))
	return particles
