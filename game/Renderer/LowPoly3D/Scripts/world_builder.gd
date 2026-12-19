## Turns a M7WorldData frame into a diorama: terrain, water, rivers, borders, vegetation,
## settlements (procedural layout from structure counts), camps, people and herds.
class_name M7WorldBuilder
extends RefCounted

const RIVER_GRID_SIZE := 4.0
const RIVER_SEARCH_RADIUS := 2.0
const STATIC_CHUNK_SIZE := 40.0
const STATIC_DETAIL_CHUNK_SIZE := 12.0
const SETTLEMENT_LAYOUT_ARRAYS := ["hearths", "villages", "ziggurat_sites", "castle_sites", "harbor_sites", "forge_sites",
	"frontier_sites", "chimney_smokes", "aqueduct_sites", "beacon_fires", "lighthouse_sites", "siege_engines", "siege_cannons",
	"bridge_sites", "turnpike_sites", "civic_sites", "disc_works"]

const SPECIES := [
	# mesh, colour, scale
	["animal_slender", "#8b5a33", 1.0],   # Deer
	["animal_heavy", "#3b2c22", 1.05],    # Aurochs
	["animal_heavy", "#4a3d33", 0.72],    # Wild boar
	["animal_heavy", "#5a3d26", 1.12],    # Bison
	["animal_slender", "#9a6a3c", 1.18],  # Horse
	["animal_slender", "#8c8478", 1.0],   # Reindeer
	["animal_woolly", "#e3d9c3", 1.0],    # Wild goat / sheep
	["animal_slender", "#c79a5f", 0.85],  # Gazelle / antelope
	["animal_slender", "#c8a26e", 1.35],  # Camel / llama
	["animal_small", "#8f8372", 1.0],     # Small game
]

var w: M7WorldData
var kit: M7MeshKit
var mats: Dictionary
var props := M7Batcher.new()
var root: Node3D
var terrain_builder: M7TerrainBuilder
var settlement_props: Node3D
var actor_props: Node3D
var vegetation_props: Node3D
var settlement_multimeshes := {}
var actor_multimeshes := {}
var herd_props: Node3D
var herd_multimeshes := {}
var deposit_props: Node3D
var deposit_multimeshes := {}
var deposit_signature := -1
var deposit_placement_signature := -1
var herds_dirty := false   # herds and beacons rebuild one frame after people, so a publish never costs two frames' worth
var border_node: MeshInstance3D
var borders_far_node: MeshInstance3D
var river_node: MeshInstance3D
var structure_signature := -1
var settlement_layout_cache := {}
var _active_visual_records: Array = []
var _capture_visual_records := false
var last_settlement_layout_rebuilds := 0
var _camp_parent_fire_by_index := {}
var rig: M7MonumentRig
var boat_probe := Vector2.ZERO          # the last boat placed (dev scenarios aim the camera at it)
var chariot_probe := Vector2.ZERO       # the last chariot placed (dev scenarios aim the camera at it)
var knight_probe := Vector2.ZERO        # the last mounted knight placed (WAR-10)
var gunner_probe := Vector2.ZERO        # the last gunner placed in the field (WAR-12)
var decor_spots := {}                   # decor name -> where the last one was placed (dev scenarios aim the camera at it)
var trail_node: MeshInstance3D
var trail_signature := -1
var trail_polys: Array = []              # centre lines of the trail ribbons (trees are cleared along them)
var trails_changed := false
var road_node: MeshInstance3D
var road_signature := -1
var supply_node: MeshInstance3D
var supply_dirty := true
var supply_signature := -1
var border_signature := -1
var river_visibility_signature := -1
var regional_lod := false
var figure_tints := PackedColorArray()
var freefolk_tint: Color
var hearths := []          # world positions of settlement hearths (index = settlement)
var villages := []         # Vector3(x, z, radius) of trampled ground
var plot_display_mode := PackedByteArray() # 0 hidden by a simulation claim, 1 full tile
var plot_display_position := PackedVector2Array()
var plot_display_scale := PackedFloat32Array()
var plot_layout_signature := 0
var _visual_occupants := {}  # tile -> [[world position, clearance radius], ...] for deposit-marker placement
var _deposit_tiles := {}     # tiles with a visible marker, so only they need feature occupancy records
var _deposit_near_tiles := {} # tiles whose centre or neighbours include a visible deposit marker
var _claimed_core_tiles := {}
var _settlement_tiles := {}
var civic_sites: Array = []               # {kind, p, y, yaw, civ, seed, tile}: where each civic building (temple ...) stands, for its rig
var beacon_fires: Array = []            # {top, seed}: the Great Lighthouse's fire, for the war rig
var lighthouse_sites: Array = []        # {p, y}: where each Great Lighthouse stands
var aqueduct_sites: Array = []          # {p, y}: the aqueducts, for the scenarios' cameras
var chimney_smokes: Array = []          # {pos, seed}: bathhouse chimneys, for the war rig's smoke
var frontier_sites: Array = []          # {p, y}: the frontier wall runs
var forge_sites: Array = []             # {chimney, mouth, seed}: forges at work, for the war rig's flame and smoke
const RAIL_STEP := 0.2
const SPAN_STEP := 0.5
var disc_works: Array = []              # {kind, pos, yaw, scale, state, seed}: Discovery works for the discovery rig (docs/MVP/39 §9)
var disc_mines: Array = []              # Discovery coal pits for the discovery rig (like disc_works, but rebuilt with the deposits)
var modern_works: Array = []            # {kind, pos, yaw, scale, state, seed}: moving Modern works, only when frame data supports their state (docs/MVP/47 §7)
var modern_oil_tiles := {}              # visible deposit tiles already assigned to a rendered Modern well
var siege_cannons: Array = []           # {p, yaw, target, seed}: each cannon a besieger with gunpowder (WAR-12) trains on a wall, for the war rig (recoil, flash, smoke)
var siege_engines: Array = []           # {p, yaw, target, seed, k}: each siege engine standing round a besieged town, for the war rig
var harbor_sites: Array = []            # {p, y}: where each harbor stands
var turnpike_sites: Array = []          # {p, y}: where each toll gate stands (Discovery turnpikes)
var bridge_sites: Array = []            # {p, y}: where each stone bridge stands
var castle_sites: Array = []            # {p, y, yaw, stage, civ, tile}: where each castle (DEF-08) stands or is going up
var ziggurat_sites: Array = []           # {p, y, yaw, stage, civ, seed, tile}: where each ziggurat (BLD-08) stands, for its rig
var tree_points := PackedVector2Array()   # where full-size trees stand (the megalith ring keeps clear of them)

# Trees follow the tile's standing wood band (the Wood layer's four bands). Every tree a tile can have is built once; those above
# the band's share are shrunk to nothing in the MultiMesh buffer and brought back as the wood regrows. Land that was still unknown
# when the map was built gets its trees and ground cover too, hidden the same way until a viewer first sees the tile.
var vegetation_batcher: M7Batcher
var tree_group := PackedInt32Array()      # per tracked instance (a tree, or ground cover on a tile unknown at build): index into tree_group_keys
var tree_slot := PackedInt32Array()       # per tracked instance: instance index within its group
var tree_hidden := PackedByteArray()      # per tracked instance: 1 while shrunk away
var tree_group_keys: Array = []           # group keys (strings)
var tree_group_ids := {}                  # group key -> index into tree_group_keys
var tree_group_members: Array = []        # per group: Array of tracked instance ids
var tree_first := PackedInt32Array()      # per tile: id of its first tree, -1 for none (a tile's trees are contiguous)
var tree_count := PackedInt32Array()      # per tile: how many trees it has
var tree_tiles := PackedInt32Array()      # tiles that have trees
var tree_applied := PackedByteArray()     # per tile: the wood band its trees were last drawn for (TREES_FULL, or TREES_UNSEEN until first seen)
var tree_seen_band := PackedByteArray()
var tree_seen_visibility := PackedByteArray()
var unseen_tiles := PackedInt32Array()    # tiles still unknown (visibility 0) since the map was built
var unseen_extra := {}                    # unseen tile -> tracked ids of its non-tree props, revealed with it
var veg_dirty := {}                       # group ids whose MultiMesh buffer must be rewritten
const TREES_FULL := 4
const TREES_UNSEEN := 255
const TREES_BLOCKED := 253                # settlement ground: no trees
var tree_blocked := PackedByteArray()     # per tile: 1 where a settlement's ground (its tile, its ring, its core's outer works, its plots) keeps trees away
var tree_seen_reserved := PackedByteArray()
var tree_seen_outer := PackedInt32Array()
var river_segs := []       # [Vector2 a, Vector2 b] for layout avoidance
var river_grid := {}       # 4-unit cells to nearby river segment indices
var stats := {}
## Every live settlement uses the simulation's claimed core layout.
var core: M7CoreLayout
const ArtDefense := preload("res://Renderer/LowPoly3D/Scripts/art_defense.gd")
const SupplyBuilder := preload("res://Renderer/LowPoly3D/Scripts/supply_builder.gd")
const VS := 1.45            # village scale: structures are drawn larger than life so they read

func _init(world: M7WorldData, mesh_kit: M7MeshKit, materials: Dictionary) -> void:
	w = world
	kit = mesh_kit
	mats = materials
	for civ in 8:
		var colour := M7WorldData.civ_color(civ).srgb_to_linear()
		figure_tints.append(Color(colour.r, colour.g, colour.b, 1.0))
	var freefolk := Color("#9a9a9a").srgb_to_linear()
	freefolk_tint = Color(freefolk.r, freefolk.g, freefolk.b, 1.0)

func build() -> Node3D:
	var t0 := Time.get_ticks_msec()
	root = Node3D.new()
	root.name = "World"
	terrain_builder = M7TerrainBuilder.new(w)
	var terrain := Node3D.new()
	terrain.name = "Terrain"
	root.add_child(terrain)
	terrain_builder.build_terrain(terrain, mats.terrain)
	var t1 := Time.get_ticks_msec()

	var water := MeshInstance3D.new()
	var pm := PlaneMesh.new()
	pm.size = Vector2(w.width + 400, w.height * M7WorldData.S + 400)
	water.mesh = pm
	water.position = Vector3(w.width * 0.5, 0.0, w.height * M7WorldData.S * 0.5)
	water.material_override = mats.water
	water.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	water.name = "Water"
	root.add_child(water)
	# dark sea floor far outside the map so the horizon is not a void
	var floor := MeshInstance3D.new()
	var fm := PlaneMesh.new()
	fm.size = pm.size
	floor.mesh = fm
	floor.position = water.position + Vector3(0, -0.75, 0)
	var fmat := StandardMaterial3D.new()
	fmat.albedo_color = Color("#22495a")
	fmat.roughness = 1.0
	floor.material_override = fmat
	floor.name = "SeaFloor"
	root.add_child(floor)

	var rivers := MeshInstance3D.new()
	terrain_builder.compute_river_paths()
	rivers.mesh = terrain_builder.build_rivers()
	rivers.material_override = mats.river
	rivers.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	rivers.name = "Rivers"
	root.add_child(rivers)
	river_node = rivers
	_collect_river_segments(terrain_builder.river_paths)

	var borders := MeshInstance3D.new()
	borders.mesh = terrain_builder.build_borders(1.0)
	borders.material_override = mats.border
	borders.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	borders.name = "Borders"
	root.add_child(borders)
	border_node = borders
	var borders_far := MeshInstance3D.new()
	borders_far.mesh = terrain_builder.build_borders(3.2)
	borders_far.material_override = mats.border
	borders_far.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	borders_far.name = "BordersFar"
	borders_far.visible = false
	root.add_child(borders_far)
	borders_far_node = borders_far
	border_signature = _border_digest()
	river_visibility_signature = _visibility_digest()
	var t2 := Time.get_ticks_msec()

	props = M7Batcher.new()
	props.chunk_size = STATIC_CHUNK_SIZE
	props.detail_chunk_size = STATIC_DETAIL_CHUNK_SIZE
	# The frame's claimed core and outer hexes are village ground, so no trees grow under them.
	if core == null:
		core = M7CoreLayout.new(self)
	for rt in core.reserved_ring2():
		if int(w.reserved[rt]) == 0:
			w.reserved[rt] = 1
	_vegetation()
	vegetation_batcher = props
	vegetation_props = _build_props_node("Vegetation", props)
	_update_tree_density()
	props = M7Batcher.new()
	props.chunk_size = STATIC_CHUNK_SIZE
	props.detail_chunk_size = STATIC_DETAIL_CHUNK_SIZE
	var t3 := Time.get_ticks_msec()
	_settlements()
	_refresh_camp_fire_cache()
	_camps()
	settlement_props = _build_props_node("SettlementProps", props)
	structure_signature = _structure_digest()
	rig = M7MonumentRig.new(self)
	rig.set_monuments(w.monuments, structure_signature)
	trail_node = MeshInstance3D.new()
	trail_node.name = "Trails"
	trail_node.material_override = M7TrailBuilder.make_material()
	trail_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	root.add_child(trail_node)
	road_node = MeshInstance3D.new()
	road_node.name = "Roads"
	road_node.material_override = M7TrailBuilder.make_material()
	road_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	root.add_child(road_node)
	supply_node = MeshInstance3D.new()
	supply_node.name = "SupplyNetworks"
	supply_node.material_override = SupplyBuilder.make_material()
	supply_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	supply_node.visible = false
	root.add_child(supply_node)
	_update_trails()
	_update_roads()
	props = M7Batcher.new()
	_figures()
	actor_props = _build_props_node("Actors", props)
	props = M7Batcher.new()
	_herds()
	_beacons()
	herd_props = _build_props_node("Herds", props)
	props = M7Batcher.new()
	deposit_signature = _deposit_digest()
	_deposits()
	deposit_props = _build_props_node("Deposits", props)
	props = M7Batcher.new()
	var t4 := Time.get_ticks_msec()
	var t5 := Time.get_ticks_msec()
	stats.instances = stats.get("instances_vegetation", 0) + stats.get("instances_settlements", 0) + stats.get("instances_actors", 0)
	stats.ms_terrain = t1 - t0
	stats.ms_rivers_borders = t2 - t1
	stats.ms_vegetation = t3 - t2
	stats.ms_people = t4 - t3
	stats.ms_multimesh = t5 - t4
	return root

## Apply a newly published MatchFrame without rebuilding the terrain or vegetation.
func update_frame() -> bool:
	var started := Time.get_ticks_usec()
	last_settlement_layout_rebuilds = 0
	_refresh_camp_fire_cache()
	_update_tree_density()
	var new_river_signature := _visibility_digest()
	if new_river_signature != river_visibility_signature:
		river_visibility_signature = new_river_signature
		terrain_builder.compute_river_paths()
		river_node.mesh = terrain_builder.build_rivers()
		_collect_river_segments(terrain_builder.river_paths)
	var new_border_signature := _border_digest()
	if new_border_signature != border_signature:
		border_signature = new_border_signature
		border_node.mesh = terrain_builder.build_borders(1.0)
		borders_far_node.mesh = terrain_builder.build_borders(3.2)
	_update_trails()
	_update_roads()
	var next_supply_signature := _supply_digest()
	if next_supply_signature != supply_signature:
		if supply_node.visible:
			_update_supply_network()
		else:
			supply_dirty = true
			supply_signature = next_supply_signature
	var geometry_updated := Time.get_ticks_usec()
	var signature := _structure_digest()
	var digest_finished := Time.get_ticks_usec()
	var structures_changed := signature != structure_signature
	var layout_finished := digest_finished
	var camps_finished := digest_finished
	var settlement_upload_finished := digest_finished
	if structures_changed:
		structure_signature = signature
		hearths.clear()
		villages.clear()
		props = M7Batcher.new()
		props.chunk_size = STATIC_CHUNK_SIZE
		props.detail_chunk_size = STATIC_DETAIL_CHUNK_SIZE
		_settlements()
		layout_finished = Time.get_ticks_usec()
		_camps()
		camps_finished = Time.get_ticks_usec()
		settlement_multimeshes = props.update_existing(settlement_props, kit, _material_for, settlement_multimeshes)
		settlement_upload_finished = Time.get_ticks_usec()
		props = M7Batcher.new()
	rig.set_monuments(w.monuments, structure_signature)
	var rig_finished := Time.get_ticks_usec()
	var new_deposit_signature := _deposit_digest()
	var deposit_digest_finished := Time.get_ticks_usec()
	if new_deposit_signature != deposit_signature:
		deposit_signature = new_deposit_signature
		props = M7Batcher.new()
		_deposits()
		deposit_multimeshes = props.update_existing(deposit_props, kit, _material_for, deposit_multimeshes)
		props = M7Batcher.new()
	var deposits_finished := Time.get_ticks_usec()
	var settlements_updated := Time.get_ticks_usec()
	props = M7Batcher.new()
	var people_started := Time.get_ticks_usec()
	_figures()
	var people_finished := Time.get_ticks_usec()
	var herds_finished := people_finished
	var actors_batched := Time.get_ticks_usec()
	actor_multimeshes = props.update_existing(actor_props, kit, _material_for, actor_multimeshes)
	var actors_uploaded := Time.get_ticks_usec()
	props = M7Batcher.new()
	herds_dirty = true
	if "--perf-debug" in OS.get_cmdline_user_args():
		print("M7A_FRAME_SCENE geometry=", (geometry_updated - started) / 1000.0,
			" settlements=", (settlements_updated - geometry_updated) / 1000.0,
			" settlement_layouts=", last_settlement_layout_rebuilds,
			" structure_digest=", (digest_finished - geometry_updated) / 1000.0,
			" layout=", (layout_finished - digest_finished) / 1000.0,
			" camps=", (camps_finished - layout_finished) / 1000.0,
			" settlement_upload=", (settlement_upload_finished - camps_finished) / 1000.0,
			" monument_rig=", (rig_finished - settlement_upload_finished) / 1000.0,
			" deposit_digest=", (deposit_digest_finished - rig_finished) / 1000.0,
			" deposit_build_upload=", (deposits_finished - deposit_digest_finished) / 1000.0,
			" people=", (people_finished - people_started) / 1000.0,
			" herds=", (herds_finished - people_finished) / 1000.0,
			" actor_build=", (actors_batched - settlements_updated) / 1000.0,
			" actor_upload=", (actors_uploaded - actors_batched) / 1000.0,
			" actor_groups=", actor_multimeshes.size(),
			" structure_changed=", structures_changed)
	return structures_changed

func _update_supply_network() -> void:
	if supply_node != null:
		var network := SupplyBuilder.build(w)
		for label in supply_node.get_children():
			supply_node.remove_child(label)
			label.queue_free()
		supply_node.mesh = network["mesh"]
		for label in network["labels"]:
			supply_node.add_child(label)
		supply_dirty = false
		supply_signature = _supply_digest()

func _supply_digest() -> int:
	var digest := hash(w.supply_flows)
	for settlement in w.settlements:
		digest = hash([digest, int(settlement.get("tile", -1)), int(settlement.get("supplyShortage", 0)),
			bool(settlement.get("remembered", false))])
	return digest

func set_supply_network_visible(enabled: bool) -> void:
	if supply_node == null:
		return
	if enabled and (supply_node.mesh == null or supply_dirty):
		_update_supply_network()
	supply_node.visible = enabled

## Swap vegetation meshes and use compact actor silhouettes at regional zoom.
## Mesh swaps retain the existing MultiMesh buffers and draw-call grouping.
func set_regional_lod(enabled: bool) -> void:
	if regional_lod == enabled or vegetation_props == null:
		return
	regional_lod = enabled
	for child in vegetation_props.get_children():
		if not child is MultiMeshInstance3D:
			continue
		var instance := child as MultiMeshInstance3D
		var mesh_name := String(instance.get_meta("civsim_mesh_name", ""))
		var far_mesh := kit.get_far_tree_mesh(mesh_name)
		if far_mesh != null:
			instance.multimesh.mesh = far_mesh if enabled else kit.get_mesh(mesh_name)
			instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF if enabled \
				else GeometryInstance3D.SHADOW_CASTING_SETTING_ON
	props = M7Batcher.new()
	_figures()
	actor_multimeshes = props.update_existing(actor_props, kit, _material_for, actor_multimeshes)
	props = M7Batcher.new()
	herds_dirty = true
	update_herds()

## Rebuilds herds and beacons; called a frame after the people so the work is split across two frames.
func update_herds() -> void:
	if not herds_dirty:
		return
	herds_dirty = false
	var started := Time.get_ticks_usec()
	props = M7Batcher.new()
	_herds()
	_beacons()
	herd_multimeshes = props.update_existing(herd_props, kit, _material_for, herd_multimeshes)
	props = M7Batcher.new()
	if "--perf-debug" in OS.get_cmdline_user_args():
		print("M7A_FRAME_HERDS ms=", (Time.get_ticks_usec() - started) / 1000.0)

func _build_props_node(node_name: String, batcher: M7Batcher) -> Node3D:
	var node := Node3D.new()
	node.name = node_name
	root.add_child(node)
	var count: int
	if node_name == "Actors":
		actor_multimeshes = batcher.update_existing(node, kit, _material_for, {})
		count = batcher.instance_count
	elif node_name == "SettlementProps":
		settlement_multimeshes = batcher.update_existing(node, kit, _material_for, {})
		count = batcher.instance_count
	elif node_name == "Herds":
		herd_multimeshes = batcher.update_existing(node, kit, _material_for, {})
		count = batcher.instance_count
	elif node_name == "Deposits":
		deposit_multimeshes = batcher.update_existing(node, kit, _material_for, {})
		count = batcher.instance_count
	else:
		count = batcher.build(node, kit, _material_for)
	stats["instances_" + node_name.to_lower().trim_suffix("props").trim_suffix("s")] = count
	stats["multimesh_groups_" + node_name.to_lower()] = batcher.groups.size()
	return node

func _replace_props_node(previous: Node3D, node_name: String, batcher: M7Batcher) -> void:
	if is_instance_valid(previous):
		previous.queue_free()
	var node := _build_props_node(node_name, batcher)
	if node_name == "SettlementProps":
		settlement_props = node
	else:
		actor_props = node

## Rebuilds the paved roads when a road is finished, gains its bridge, or is seen (TRN-07).
func _update_roads() -> void:
	var sig := hash(w.road_meta) * 31 + hash(w.road_tiles)
	if sig == road_signature:
		return
	road_signature = sig
	road_node.mesh = M7TrailBuilder.build_roads(w, trail_polys)

## Rebuilds the trail ribbons when the routes, their wear or what is explored along them changes.
func _update_trails() -> void:
	var sig := hash(w.trail_meta) * 31 + hash(w.trail_tiles)
	if sig == trail_signature:
		return
	trail_signature = sig
	trail_polys = []
	trail_node.mesh = M7TrailBuilder.build(w, trail_polys)
	trails_changed = true

## Which field a plot tile shows: 0 the hoed field, 1 ploughed with the ard (AGR-05), 2 resting under fallow (AGR-07), 3 ploughed
## with the mouldboard (AGR-10). A third of the
## fields of a fallow-keeping civilization rest at a time, and which ones changes every other year.
func field_kind(t: int) -> int:
	var civ: int = w.owner[t]
	if w.has_look(civ, M7WorldData.LOOK_FALLOW):
		var xy := w.tile_xy(t)
		if M7WorldData.hash01(xy.x, xy.y, 313 + w.year / 2) < 0.34:
			return 2
	if w.has_look(civ, M7WorldData.LOOK_MOULDBOARD):
		return 3                  # AGR-10: deep ridge-and-furrow, drawn by a heavy team
	return 1 if w.has_look(civ, M7WorldData.LOOK_ARD) else 0

## Angle of a field's furrows (the field meshes run their rows along local X).
func field_angle(t: int) -> float:
	var xy := w.tile_xy(t)
	return PI / 3.0 * int(M7WorldData.hash01(xy.x, xy.y, 301) * 3.0)

## BLD-08: how far a settlement's ziggurat has come. 0 none, 1 to 3 rising (a third of the labour each), 4 standing.
## The stage, not the permille, goes into the structure digest: the permille changes almost every publish.
static func zig_stage(s: Dictionary) -> int:
	if int(s.get("ziggurats", 0)) > 0:
		return 4
	var pm := int(s.get("zigguratPermille", 0))
	return 0 if pm <= 0 else 1 + mini(2, pm * 3 / 1000)

## Whether a settlement's fire is burning now: the sim lights it only once the civilization has learned to keep fire, and
## clears it when the fire goes out. A village seen from memory shows no fire.
func _fire_lit(s: Dictionary) -> bool:
	return bool(s.get("fireLit", false)) and not bool(s.get("remembered"))

## Whether the fire of camp `ci` is burning: a camp keeps embers from the settlement that sent it out.
func _camp_fire_lit(ci: int) -> bool:
	return ci < w.camp_details.size() and bool(_camp_parent_fire_by_index.get(int(w.camp_details[ci][3]), false))

func _refresh_camp_fire_cache() -> void:
	_camp_parent_fire_by_index.clear()
	for s in w.settlements:
		var index := int(s.get("index", -1))
		if index >= 0:
			_camp_parent_fire_by_index[index] = _fire_lit(s)

const FIELD_MESHES := ["field", "field_ard", "field_fallow", "field_plough"]

func _structure_digest() -> int:
	var h := 17
	var flagships := _flagships()
	for si in w.settlements.size():
		var s: Dictionary = w.settlements[si]
		h = h * 31 + _settlement_layout_digest(si, s, flagships, 0)
	h = h * 31 + hash(w.road_meta) + hash(w.road_tiles) + hash(w.terrace_tiles) + hash(w.iron_looks)
	for i in range(0, w.plots.size(), 2):
		h = h * 31 + w.plots[i] * 7 + w.plots[i + 1] + (field_kind(w.plots[i]) * 3 if w.plots[i + 1] == 0 else 0)
	for ci in w.camps.size():
		var c: Array = w.camps[ci]
		h = h * 31 + int(c[0]) * 7 + int(c[1])
		h = h * 31 + (1 if _camp_fire_lit(ci) else 0)
	if w.modern_active:
		h = h * 31 + hash(w.modern_front_edges)
	return h

## Inputs to one settlement's cached layout. `environment` covers shared occupancy and plots that can affect its outer works.
func _settlement_layout_digest(si: int, s: Dictionary, flagships: Dictionary, environment: int) -> int:
	var h := 17
	h = h * 31 + int(s.tile)
	h = h * 31 + int(s.get("coreFront", 255))
	for outer in s.get("coreOuter", []):
		for value in outer:
			h = h * 31 + int(value)
	var civ := int(s.civ)
	h = h * 31 + civ
	h = h * 31 + environment
	h = h * 31 + (1 if bool(s.get("remembered")) else 0)
	h = h * 31 + hash(String(s.get("coreGallery", "")))
	h = h * 31 + hash(String(s.get("coreStage", "")))
	h = h * 31 + (w.civ_looks[civ] if civ >= 0 and civ < w.civ_looks.size() else 0)
	h = h * 31 + (1 if w.fief_active else 0)
	if not bool(s.get("remembered")):
		h = h * 31 + core.stage_of(s)
		h = h * 31 + _dwelling_signature(s.structures, int(s.get("halls", 0)), core.dwelling_capacity(s))
		for stock_flag in ["woolStock", "chariotStock", "barrelStock", "plankStock", "blownGlassStock"]:
			h = h * 31 + (1 if bool(s.get(stock_flag, false)) else 0)
		h = h * 31 + (1 if int(flagships.get(civ, -1)) == si else 0)
		h = h * 31 + zig_stage(s)
		h = h * 31 + mini(int(s.get("temples", 0)), 1)
		h = h * 31 + castle_stage(s) * 7 + w.iron_works(s, "gatehouse") + mini(int(s.get("soldiers", 0)), 6) * 3
		for wid in ["academy", "theatre_arena", "bathhouse", "crane", "aqueduct", "great_dome", "great_library", "great_lighthouse", "press", "windlass_well", "frontier_wall_segment", "galley", "water_mill", "temple_tier2"]:
			h = h * 31 + w.iron_works(s, wid)
		if w.fief_active:
			for wid in ["monastery", "university", "hospital", "windmill", "sawmill", "blast_furnace", "powder_mill", "print_shop", "cathedral_school", "gothic_cathedral", "arsenal", "concentric_castle"]:
				h = h * 31 + w.iron_works(s, wid)
			h = h * 31 + (1 if bool(w.fief_settlement(s).get("concentric_castle", false)) else 0)
			var fief := w.fief_settlement(s)
			h = h * 31 + int(fief.get("monks", 0)) * 3 + int(fief.get("scholars", 0)) * 5
			h = h * 31 + (1 if bool(fief.get("hospital_staffed", false)) else 0)
			h = h * 31 + (1 if int(fief.get("power_hours_raw", 0)) > 0 else 0)
			h = h * 31 + (1 if int(fief.get("sawing_used_raw", 0)) > 0 else 0)
			h = h * 31 + (1 if int(fief.get("craft_used_raw", 0)) > 0 else 0)
		if w.discovery_active:
			for wid in ["atmospheric_engine", "coke_oven", "factory", "bastion_fort", "botanical_garden", "learned_society", "exchange_house", "renaissance_palace", "galleon"]:
				h = h * 31 + w.iron_works(s, wid)
			var disc := w.discovery_settlement(s)
			h = h * 31 + (1 if int(disc.get("coal_raw", 0)) > 0 else 0)
			h = h * 31 + (1 if int(disc.get("factory_coverage_raw", 0)) > 0 else 0)
			h = h * 31 + (1 if bool(disc.get("garden_staffed", false)) else 0) + (2 if w.disc_society_staffed else 0) + (4 if w.disc_exchange_staffed else 0)
			h = h * 31 + int(disc.get("cargo", 0)) * 7 + int(disc.get("crop", 0)) * 13 + hash(disc.get("works", PackedByteArray()))
		if w.industry_active:
			for wid in ["watt_engine", "puddling_mill", "bessemer_converter", "generator_house", "gasworks", "waterworks", "polytechnic", "museum", "terrace_block", "sewer_system"]:
				h = h * 31 + w.iron_works(s, wid)
			var ind := w.industry_settlement(s)
			h = h * 31 + int(ind.get("watt", 0)) * 3 + int(ind.get("mills", 0)) * 5 + int(ind.get("converters", 0)) * 7 + int(ind.get("generators", 0)) * 11
			h = h * 31 + int(ind.get("strike", 0)) * 13 + int(ind.get("lit", 0)) * 17 + int(ind.get("waterworks", 0)) * 19 + int(ind.get("polytechnic", 0)) * 23 + int(ind.get("museum", 0)) * 29
		if w.modern_active:
			for wid in ["power_station", "grid_line", "hydroelectric_dam", "oil_well", "refinery", "research_laboratory", "computing_center", "reactor", "highway", "airfield", "broadcast_studio", "enrichment_works", "radar_station", "aquaculture_farm", "electric_arc_furnace"]:
				h = h * 31 + w.iron_works(s, wid)
			var modern := w.modern_settlement(s)
			h = h * 31 + int(modern.get("grid", 0)) * 3 + int(modern.get("operations", 0)) * 5 + int(modern.get("skyline", 0)) * 7
		h = h * 31 + int(s.get("ironBuildKind", -1)) * 3 + mini(2, int(s.get("ironBuildPermille", 0)) * 3 / 1000)
		h = h * 31 + int(s.get("faithForeign", 0)) / 150 + int(s.get("faithOur", 0)) / 150 * 7 + int(s.get("faithCiv", -1)) * 11
		h = h * 31 + int(s.get("provinceSeat", -1)) * 13 + int(s.get("contract", 0)) * 17
		h = h * 31 + int(s.get("facing", 0)) * 19 + hash(w.blockaders_of(int(s.get("index", -1))))
		h = h * 31 + (w.iron_looks[civ] if civ >= 0 and civ < w.iron_looks.size() else 0) * 23 + w.overlord_of(civ) * 29 + (1 if w.in_league(civ) else 0) * 31
		h = h * 31 + int(s.get("forge", 0)) * 5 + hash(w.siege_of(int(s.get("index", -1))))
	var K := M7WorldData.Kind
	for kind in s.structures.size():
		if kind in [K.LEAN_TO, K.HIDE_TENT, K.PIT_HOUSE, K.WATTLE_HOUSE, K.MUDBRICK_HOUSE, K.LONGHOUSE]:
			continue # _dwelling_signature covers only houses the core can display
		h = h * 31 + int(s.structures[kind])
	h = h * 31 + (1 if _fire_lit(s) else 0)
	for n in s.get("decor", PackedInt32Array()):
		h = h * 31 + int(n) + 1
	return h

func _border_digest() -> int:
	var h := 0
	for t in w.width * w.height:
		h = int((h * 65599 + (int(w.owner[t]) + 2) * 7 + int(w.visibility[t])) & 0x7fffffff)
	return h

func _visibility_digest() -> int:
	var h := 0
	for v in w.visibility:
		h = int((h * 65599 + int(v) + 1) & 0x7fffffff)
	return h

func _material_for(mesh_name: String) -> Material:
	if mesh_name == "flame":
		return mats.fire
	if mesh_name.begins_with("person"):
		return mats.figure
	if mesh_name == "shadow_disc":
		return mats.shadow_disc
	if mesh_name.begins_with("animal_"):
		return mats.animal
	if mesh_name.begins_with("banner"):
		return mats.banner
	if mesh_name.begins_with("deposit"):
		return mats.deposit
	if mesh_name.begins_with("detail_") or mesh_name.begins_with("tuft") or mesh_name == "reeds" or mesh_name.begins_with("tallgrass"):
		return mats.grass_wind
	if mesh_name.begins_with("conifer") or mesh_name.begins_with("broadleaf") or mesh_name.begins_with("acacia") \
			or mesh_name.begins_with("jungle"):
		return mats.prop_wind
	return mats.prop

static func rot_y(a: float) -> Basis:
	return Basis(Vector3.UP, a)

## One small billboard plate over each Legend the game named (docs/MVP/40 §6), in the settlement plates' style (docs/MVP/33, UiDome.DrawNames):
## a hex-ended dark ribbon with a keyline and a gold rim, a gold-star medallion where a settlement wears its dome, the name over the deed in caps,
## and a pointer down to the Legend. Each distinct plate is drawn once through a SubViewport and shown as a fixed-size Sprite3D; there are only a few.
func _update_legend_plates() -> void:
	if legend_node == null:
		legend_node = Node3D.new()
		legend_node.name = "LegendPlates"
		root.add_child(legend_node)
	for child in legend_node.get_children():
		legend_node.remove_child(child)
		child.queue_free()
	for mark in legend_marks:
		var text := String(w.legends.get(mark[0], ""))
		if text == "":
			continue
		var plate := _legend_plate(text)
		if plate[0] == null:
			continue          # still being drawn; _bake_legend_plate calls this again when it is ready
		var size: Vector2 = plate[1]
		var sprite := Sprite3D.new()
		sprite.texture = plate[0]
		sprite.pixel_size = LEGEND_PLATE_PIXEL / LEGEND_PLATE_SCALE
		sprite.billboard = BaseMaterial3D.BILLBOARD_ENABLED
		sprite.fixed_size = true
		sprite.no_depth_test = true
		sprite.shaded = false
		sprite.double_sided = true
		sprite.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
		sprite.render_priority = 14
		sprite.offset = Vector2(0.0, float(plate[3]) - size.y * 0.5 - 3.0 * LEGEND_PLATE_SCALE)   # the pointer's tip sits just over the figure's head
		sprite.position = Vector3((mark[1] as Vector2).x, float(mark[2]) + LEGEND_PLATE_LIFT * LEGEND_SCALE * 0.45, (mark[1] as Vector2).y)
		legend_node.add_child(sprite)

## [texture or null, size, viewport, tip y] for a plate text ("Ama · First discoverer"); the first request starts drawing it.
func _legend_plate(text: String) -> Array:
	if legend_plates.has(text):
		return legend_plates[text]
	var entry: Array = [null, Vector2.ZERO, null, 0.0]
	legend_plates[text] = entry
	_bake_legend_plate(text, entry)
	return entry

## Commissioner at a UiTheme voice (wght, FLAR, VOLM axes), with extra letter spacing for caps.
func _legend_font(weight: int, flare: int, volume: int, spacing: int) -> Font:
	var base := load(LEGEND_PLATE_FONT) as Font
	if base == null:
		return ThemeDB.fallback_font
	var ts := TextServerManager.get_primary_interface()
	var face := FontVariation.new()
	face.base_font = base
	face.variation_opentype = {ts.name_to_tag("wght"): weight, ts.name_to_tag("FLAR"): flare, ts.name_to_tag("VOLM"): volume, ts.name_to_tag("slnt"): 0}
	face.spacing_glyph = spacing
	return face

func _bake_legend_plate(text: String, entry: Array) -> void:
	var parts := text.split(" · ", false, 1)
	var who: String = parts[0]
	var deed: String = parts[1].to_upper() if parts.size() > 1 else ""
	var k := LEGEND_PLATE_SCALE
	if legend_bake == null:
		legend_bake = Node.new()
		legend_bake.name = "LegendPlateBake"
		root.add_child(legend_bake)
	if legend_fonts.is_empty():
		legend_fonts = [_legend_font(660, 100, 40, 0), _legend_font(600, 0, 0, int(round(0.7 * k)))]   # DisplaySemi for the name, the caps voice for the deed
	var name_font: Font = legend_fonts[0]
	var deed_font: Font = legend_fonts[1]
	# Layout in plate units (one unit = k texture pixels), origin at the ribbon's centre.
	var name_w := name_font.get_string_size(who, HORIZONTAL_ALIGNMENT_LEFT, -1, int(LP_NAME * k)).x / k
	var deed_w := deed_font.get_string_size(deed, HORIZONTAL_ALIGNMENT_LEFT, -1, int(LP_DEED * k)).x / k if deed != "" else 0.0
	var ribbon_h := LP_RIBBON_H if deed != "" else LP_RIBBON_H - 8.0
	var lead := LP_MEDAL_R + 4.0                     # the medallion's room at the left
	var ribbon_w: float = lead + maxf(name_w, deed_w) + 2.0 * LP_PAD_X
	var margin := LP_MEDAL_R + 2.0                   # room for the medallion and shadow around the ribbon
	var size := Vector2(ribbon_w + 2.0 * margin, ribbon_h + LP_POINTER_H + 2.0 * margin)
	var centre := Vector2(size.x * 0.5, margin + ribbon_h * 0.5)
	var spec := {"who": who, "deed": deed, "name_w": name_w, "deed_w": deed_w, "w": ribbon_w, "h": ribbon_h, "lead": lead, "centre": centre}
	var viewport := SubViewport.new()
	viewport.transparent_bg = true
	viewport.disable_3d = true
	viewport.size = Vector2i(int(ceil(size.x * k)), int(ceil(size.y * k)))
	viewport.render_target_update_mode = SubViewport.UPDATE_ONCE
	var canvas := Control.new()
	canvas.size = Vector2(viewport.size)
	canvas.draw.connect(_draw_legend_plate.bind(canvas, spec))
	viewport.add_child(canvas)
	legend_bake.add_child(viewport)
	var tree := Engine.get_main_loop() as SceneTree
	await tree.process_frame
	await tree.process_frame
	if not is_instance_valid(viewport):
		return
	entry[0] = viewport.get_texture()
	entry[1] = Vector2(viewport.size)
	entry[2] = viewport
	entry[3] = (centre.y + ribbon_h * 0.5 + LP_POINTER_H) * k
	_update_legend_plates()

## The colour to draw into a plate so it shows as `c` on screen. The plate is a 3D sprite, so the world's ACES tonemap, glow and contrast also pass
## over it and crush its dark browns to black; this inverts that per channel from a measured grey ramp (32 steps, day lighting), so the plate
## matches the 2D settlement plates drawn after the tonemap.
static func _lp_ink(c: Color) -> Color:
	return Color(_lp_unramp(c.r, LP_RAMP_R), _lp_unramp(c.g, LP_RAMP_G), _lp_unramp(c.b, LP_RAMP_B), c.a)

static func _lp_unramp(v: float, ramp: Array) -> float:
	var want := v * 255.0
	for i in range(1, ramp.size()):
		if float(ramp[i]) >= want:
			var lo := float(ramp[i - 1])
			var t := 0.0 if ramp[i] == ramp[i - 1] else clampf((want - lo) / (float(ramp[i]) - lo), 0.0, 1.0)
			return (i - 1 + t) / float(ramp.size() - 1)
	return 1.0

## Draws one Legend plate in plate units (scaled by LEGEND_PLATE_SCALE), with UiDome's colours and strokes.
func _draw_legend_plate(ci: Control, spec: Dictionary) -> void:
	var k := LEGEND_PLATE_SCALE
	var c: Vector2 = spec.centre
	var hw: float = spec.w * 0.5
	var h: float = spec.h
	var top := -h * 0.5
	var bottom := h * 0.5
	var cut := h * 0.2887
	var ribbon := PackedVector2Array([Vector2(-hw, 0), Vector2(-hw + cut, top), Vector2(hw - cut, top), Vector2(hw, 0), Vector2(hw - cut, bottom), Vector2(-hw + cut, bottom)])
	var loop := ribbon.duplicate()
	loop.append(ribbon[0])
	var pointer := PackedVector2Array([Vector2(-4.5, bottom - 1.0), Vector2(0.0, bottom + LP_POINTER_H), Vector2(4.5, bottom - 1.0)])
	var medal := Vector2(-hw + 2.0, 0.0)
	var r := LP_MEDAL_R
	var disc := PackedVector2Array()
	for i in 32:
		disc.append(medal + Vector2.from_angle(TAU * i / 32.0) * r)
	var ring := disc.duplicate()
	ring.append(disc[0])
	# 1. Soft two-step shadow, as on the settlement plates.
	for step in 2:
		ci.draw_set_transform(c * k + Vector2(0, (1.5 if step == 0 else 3.0) * k), 0.0, Vector2(k, k))
		var shade := Color(LP_SHADOW, 0.34 if step == 0 else 0.14)
		ci.draw_colored_polygon(ribbon, shade)
		ci.draw_colored_polygon(disc, shade)
	ci.draw_set_transform(c * k, 0.0, Vector2(k, k))
	# 2. Pointer down to the Legend.
	ci.draw_colored_polygon(pointer, _lp_ink(LP_RIBBON))
	ci.draw_polyline(pointer, _lp_ink(LP_KEYLINE), 1.0, true)
	# 3. Ribbon: fill, dark keyline, gold rim, a hairline of light along the top.
	ci.draw_colored_polygon(ribbon, _lp_ink(Color(LP_RIBBON, 0.97)))
	ci.draw_polyline(loop, _lp_ink(LP_KEYLINE), 2.5, true)
	ci.draw_polyline(loop, _lp_ink(Color(LP_GOLD, 0.85)), 1.0, true)
	var top_half := hw - cut - 1.5
	ci.draw_line(Vector2(-top_half, top + 1.2), Vector2(top_half, top + 1.2), _lp_ink(Color(LP_PARCHMENT, 0.10)), 0.8)
	# 4. Medallion: a dark disc lit from above, keyline, gold rim, bevel, and the gold star of a Legend.
	var shades := PackedColorArray()
	for p in disc:
		var t := clampf((medal.y - p.y) / r * 0.5 + 0.5, 0.0, 1.0)
		shades.append(_lp_ink(Color(LP_DOME_BASE.lerp(LP_DOME_TOP, t).lerp(LP_GOLD, 0.12 * t), 0.97)))
	ci.draw_polygon(disc, shades)
	ci.draw_polyline(ring, _lp_ink(LP_KEYLINE), 3.0, true)
	ci.draw_polyline(ring, _lp_ink(LP_GOLD), 1.3, true)
	ci.draw_arc(medal, r - 1.6, PI * 1.18, PI * 1.82, 12, _lp_ink(Color(LP_PARCHMENT, 0.18)), 0.8, true)
	var star := PackedVector2Array()
	for i in 10:
		var rr := r * (0.62 if i % 2 == 0 else 0.27)
		star.append(medal + Vector2.from_angle(-PI * 0.5 + PI * i / 5.0) * rr + Vector2(0, 0.4))
	var star_loop := star.duplicate()
	star_loop.append(star[0])
	ci.draw_polyline(star_loop, Color(0.05, 0.02, 0.01, 0.8), 1.6, true)
	ci.draw_colored_polygon(star, _lp_ink(LP_GOLD))
	ci.draw_line(star[9].lerp(star[0], 0.5), star[0], _lp_ink(Color(LP_PARCHMENT, 0.45)), 0.6, true)
	# 5. Name over the deed, in the space right of the medallion (drawn at full texture scale so the glyphs stay crisp).
	ci.draw_set_transform(Vector2.ZERO)
	var name_font: Font = legend_fonts[0]
	var deed_font: Font = legend_fonts[1]
	var left: float = -hw + spec.lead + LP_PAD_X
	var span: float = spec.w - spec.lead - 2.0 * LP_PAD_X
	var name_x: float = left + (span - spec.name_w) * 0.5
	var has_deed: bool = spec.deed != ""
	var name_base := (top + 13.2) if has_deed else (name_font.get_ascent(int(LP_NAME * k)) - name_font.get_descent(int(LP_NAME * k))) * 0.5 / k
	ci.draw_string(name_font, (c + Vector2(name_x, name_base)) * k, spec.who, HORIZONTAL_ALIGNMENT_LEFT, -1, int(LP_NAME * k), _lp_ink(LP_TEXT))
	if has_deed:
		var deed_x: float = left + (span - spec.deed_w) * 0.5
		ci.draw_string(deed_font, (c + Vector2(deed_x, top + 22.0)) * k, spec.deed, HORIZONTAL_ALIGNMENT_LEFT, -1, int(LP_DEED * k), _lp_ink(LP_DEED_INK))

func _xf(p2: Vector2, y: float, a: float, s: float) -> Transform3D:
	return Transform3D(rot_y(a).scaled(Vector3(s, s, s)), Vector3(p2.x, y, p2.y))

func _tint(k: float) -> Color:
	return Color(0.92 + 0.16 * k, 0.94 + 0.12 * M7WorldData.hash01(int(k * 9999.0), 3), 0.92 + 0.14 * k, k)

# ------------------------------------------------------------------ rivers for layout

func _collect_river_segments(paths: Array) -> void:
	river_segs.clear()
	river_grid.clear()
	for path in paths:
		for j in path.size() - 1:
			var a: Vector3 = path[j]
			var b: Vector3 = path[j + 1]
			river_segs.append([Vector2(a.x, a.z), Vector2(b.x, b.z)])
			var segment_index: int = river_segs.size() - 1
			var min_x := int(floor((minf(a.x, b.x) - RIVER_SEARCH_RADIUS) / RIVER_GRID_SIZE))
			var max_x := int(floor((maxf(a.x, b.x) + RIVER_SEARCH_RADIUS) / RIVER_GRID_SIZE))
			var min_z := int(floor((minf(a.z, b.z) - RIVER_SEARCH_RADIUS) / RIVER_GRID_SIZE))
			var max_z := int(floor((maxf(a.z, b.z) + RIVER_SEARCH_RADIUS) / RIVER_GRID_SIZE))
			for gz in range(min_z, max_z + 1):
				for gx in range(min_x, max_x + 1):
					var key := Vector2i(gx, gz)
					if not river_grid.has(key):
						river_grid[key] = []
					river_grid[key].append(segment_index)

## The nearest point on a river to p, as [distance, point, flow direction]; distance is huge when there is none in reach.
func _river_near(p: Vector2) -> Array:
	var best_squared := 1e18
	var best_point := p
	var best_dir := Vector2.ZERO
	var key := Vector2i(int(floor(p.x / RIVER_GRID_SIZE)), int(floor(p.y / RIVER_GRID_SIZE)))
	for segment_index in river_grid.get(key, []):
		var s: Array = river_segs[segment_index]
		var a: Vector2 = s[0]
		var ab: Vector2 = s[1] - a
		var length_squared := ab.length_squared()
		var along := clampf((p - a).dot(ab) / length_squared, 0.0, 1.0) if length_squared > 0.000001 else 0.0
		var at := a + ab * along
		var d := (p - at).length_squared()
		if d < best_squared:
			best_squared = d
			best_point = at
			best_dir = ab.normalized() if length_squared > 0.000001 else Vector2.ZERO
	return [sqrt(best_squared), best_point, best_dir]

const BOAT_REACH := 0.6      # a fisher this close to water takes to a boat; closer still and the boat is fully under them
const BOAT_NEAR := 0.1

## Where a fisher at p would float: the nearest river point or just off the nearest shore, with the boat's heading and how
## fully it has taken them (0 out of reach .. 1 afloat). Returns [point, heading, strength].
func _boat_spot(p: Vector2) -> Array:
	var best := BOAT_REACH
	var point := p
	var heading := Vector2.ZERO
	var river := _river_near(p)
	if float(river[0]) < best:
		best = river[0]
		point = river[1]
		heading = river[2]
	var t: int = w.tile_at(p)
	if t >= 0:
		var c: Vector2 = w.tile_center(t)
		for i in 6:
			var nb: int = w.neighbour(t, i)
			if nb >= 0 and w.is_water(nb):
				var wc: Vector2 = w.tile_center(nb)
				var q := c.lerp(wc, 0.62)
				var d := p.distance_to(q)
				if d < best:
					best = d
					point = q
					heading = (wc - c).normalized().rotated(PI * 0.5)
	return [point, heading, 1.0 - smoothstep(BOAT_NEAR, BOAT_REACH, best)]

func _river_dist(p: Vector2) -> float:
	var best_squared := 1e18
	var key := Vector2i(int(floor(p.x / RIVER_GRID_SIZE)), int(floor(p.y / RIVER_GRID_SIZE)))
	for segment_index in river_grid.get(key, []):
		var s: Array = river_segs[segment_index]
		var a: Vector2 = s[0]
		var ab: Vector2 = s[1] - a
		var length_squared := ab.length_squared()
		var along := clampf((p - a).dot(ab) / length_squared, 0.0, 1.0) if length_squared > 0.000001 else 0.0
		var offset := p - (a + ab * along)
		best_squared = minf(best_squared, offset.length_squared())
	return sqrt(best_squared)

# ------------------------------------------------------------------ vegetation

func _rand_in_hex(t: int, k: int, r: float) -> Vector2:
	var xy := w.tile_xy(t)
	var c := w.tile_center(t)
	for attempt in 6:
		var u := M7WorldData.hash01(xy.x * 31 + k, xy.y * 17 + attempt, 101) * 2.0 - 1.0
		var v := M7WorldData.hash01(xy.x * 13 + k, xy.y * 29 + attempt, 202) * 2.0 - 1.0
		var p := Vector2(u * 0.5, v * M7WorldData.R) * r
		# inside pointy-top hex of circumradius R*r?
		var ax := absf(p.x)
		var az := absf(p.y)
		if ax <= 0.5 * r and az <= M7WorldData.R * r - ax * 0.57735:
			return c + p
	return c

## How many of a tile's n trees show for a wood band (0 depleted, 1 low, 2 medium, 3 dense, TREES_FULL untouched): none or one lone tree,
## a third, two thirds, all of them. The same four bands the Wood layer paints.
func _trees_shown(n: int, band: int) -> int:
	match band:
		0: return n if n <= 2 else 0
		1: return int(round(n / 3.0))
		2: return int(round(n * 2.0 / 3.0))
	return n

## The outer-work tiles of every live settlement's core (the same ones the core layout reserves), for the settlement-ground test below.
func _core_outer_tiles() -> PackedInt32Array:
	var out := PackedInt32Array()
	for s in w.settlements:
		if bool(s.get("remembered")) or int(s.get("population", 0)) <= 0:
			continue
		for row in s.get("coreOuter", []):
			if int(row[0]) >= 0:
				out.append(int(row[0]))
	return out

## Keeps the drawn trees in step with each visible tile's wood band, and reveals the props of land explored since the map was built.
## Settlement ground (a settlement's tile, the ring around it, its core's outer works and its plots) shows no trees: those tiles are found again
## on every frame, because a settlement founded or grown after the map was built can stand on land that already has trees.
func _update_tree_density() -> void:
	if vegetation_batcher == null:
		return
	var tiles := w.width * w.height
	if w.visibility.size() != tiles:
		return
	var have_band := w.forest_overlay.size() == tiles
	var outer := _core_outer_tiles()
	var ground_changed := w.reserved != tree_seen_reserved or outer != tree_seen_outer
	if not ground_changed and veg_dirty.is_empty() and w.visibility == tree_seen_visibility and (not have_band or w.forest_overlay == tree_seen_band):
		return
	tree_seen_visibility = w.visibility
	tree_seen_band = w.forest_overlay
	if ground_changed:
		tree_seen_reserved = w.reserved
		tree_seen_outer = outer
		var ring := {}
		for t in outer:
			ring[int(t)] = true
		for t in tree_tiles:
			tree_blocked[t] = 1 if (int(w.reserved[t]) > 0 or ring.has(int(t))) else 0
	var dirty := veg_dirty
	veg_dirty = {}
	if not unseen_tiles.is_empty():
		var still := PackedInt32Array()
		for t in unseen_tiles:
			if w.visibility[t] == 0:
				still.append(t)
				continue
			for id in unseen_extra.get(t, PackedInt32Array()):
				tree_hidden[id] = 0
				dirty[int(tree_group[id])] = true
			unseen_extra.erase(t)
		unseen_tiles = still
	for t in tree_tiles:
		var vis := int(w.visibility[t])
		if vis == 0:
			continue   # still unknown: hidden
		var band := TREES_FULL
		if int(tree_blocked[t]) == 1:
			band = TREES_BLOCKED
		elif vis == 1 and int(tree_applied[t]) != TREES_UNSEEN and int(tree_applied[t]) != TREES_BLOCKED:
			continue   # out of sight: keep what was last seen
		elif vis == 2 and have_band and w.forest_overlay[t] > 0:
			band = int(w.forest_overlay[t]) - 1
		if band == int(tree_applied[t]):
			continue
		tree_applied[t] = band
		var n := int(tree_count[t])
		var shown := 0 if band == TREES_BLOCKED else _trees_shown(n, band)
		var first := int(tree_first[t])
		for i in n:
			var hide := 1 if i >= shown else 0
			if int(tree_hidden[first + i]) != hide:
				tree_hidden[first + i] = hide
				dirty[int(tree_group[first + i])] = true
	for gid in dirty:
		var key: String = tree_group_keys[gid]
		var group = vegetation_batcher.groups.get(key)
		var node = vegetation_batcher.nodes.get(key)
		if group == null or not is_instance_valid(node):
			continue
		var buffer: PackedFloat32Array = group.buffer.duplicate()
		for tid in tree_group_members[gid]:
			if int(tree_hidden[tid]) == 0:
				continue
			var o := int(tree_slot[tid]) * 16
			# zero the basis (not the origin or the custom data): the instance collapses to a point
			buffer[o] = 0.0; buffer[o + 1] = 0.0; buffer[o + 2] = 0.0
			buffer[o + 4] = 0.0; buffer[o + 5] = 0.0; buffer[o + 6] = 0.0
			buffer[o + 8] = 0.0; buffer[o + 9] = 0.0; buffer[o + 10] = 0.0
		(node as MultiMeshInstance3D).multimesh.buffer = buffer

## Records a prop placed with add_tracked so its MultiMesh slot can be hidden and shown later; returns its tracked id.
func _veg_register(placed: Array, hidden: int) -> int:
	var gkey: String = placed[0]
	if not tree_group_ids.has(gkey):
		tree_group_ids[gkey] = tree_group_keys.size()
		tree_group_keys.append(gkey)
		tree_group_members.append([])
	var gid: int = tree_group_ids[gkey]
	var tid := tree_group.size()
	tree_group.append(gid)
	tree_slot.append(int(placed[1]))
	tree_hidden.append(hidden)
	tree_group_members[gid].append(tid)
	if hidden != 0:
		veg_dirty[gid] = true
	return tid

## Adds a ground-cover or rock prop. On a tile unknown at build time it is tracked and hidden until the tile is first seen.
func _vadd(mesh_name: String, xf: Transform3D, custom: Color, unseen: bool, t: int) -> void:
	if not unseen:
		props.add(mesh_name, xf, custom)
		return
	var ids: PackedInt32Array = unseen_extra.get(t, PackedInt32Array())
	ids.append(_veg_register(props.add_tracked(mesh_name, xf, custom), 1))
	unseen_extra[t] = ids

func _vegetation() -> void:
	tree_points.clear()
	var tile_total := w.width * w.height
	tree_group.clear(); tree_slot.clear(); tree_hidden.clear()
	tree_group_keys.clear(); tree_group_ids.clear(); tree_group_members.clear()
	tree_tiles.clear()
	tree_first.resize(tile_total); tree_first.fill(-1)
	tree_count.resize(tile_total); tree_count.fill(0)
	tree_applied.resize(tile_total); tree_applied.fill(TREES_FULL)
	tree_seen_band = PackedByteArray()
	tree_seen_visibility = PackedByteArray()
	tree_blocked.resize(tile_total); tree_blocked.fill(0)
	tree_seen_reserved = PackedByteArray()
	tree_seen_outer = PackedInt32Array()
	unseen_tiles.clear(); unseen_extra.clear(); veg_dirty.clear()
	var B := M7WorldData.Biome
	var count := 0
	for t in w.width * w.height:
		var b := int(w.biome[t])
		if b <= B.COAST:
			continue
		var unseen := t < w.visibility.size() and w.visibility[t] == 0
		if unseen:
			unseen_tiles.append(t)
			tree_applied[t] = TREES_UNSEEN
		var res := int(w.reserved[t])
		if res >= 2:
			# settlement tile or farmed plot: only a few tufts at the rim
			continue
		var h: float = w.heights[t]
		var xy := w.tile_xy(t)
		var near := res == 1
		var river := (w.flags[t] & M7WorldData.FLAG_RIVER) != 0
		var trees := 0
		var tree_kind := ""
		var bushes := 0
		var tufts := 0
		var rocks := 0
		var reeds := 0
		var tuft_kind := "tuft0"
		var hk := M7WorldData.hash01(xy.x, xy.y, 55)
		match b:
			B.ICE:
				rocks = 1 if hk > 0.6 else 0
			B.TUNDRA:
				rocks = 1 + int(hk * 2.0)
				bushes = 2
				tufts = 3
				tuft_kind = "tuft1"
			B.TAIGA:
				trees = 6
				tree_kind = "conifer"
				rocks = 1
			B.TEMPERATE_FOREST:
				trees = 7
				tree_kind = "mixed"
				bushes = 1
			B.OPEN_WOODLAND:
				trees = 5 + int(hk * 3.0)
				tree_kind = "broadleaf"
				bushes = 2
				tufts = 6
			B.GRASSLAND:
				# 2 L of standing wood a tile: "depleted" on the Wood layer, so no trees (they would contradict it)
				trees = 0
				tree_kind = "broadleaf"
				bushes = 1
				tufts = 8
			B.SAVANNA:
				# 4 L a tile, also "depleted": only the odd lone acacia (the grove noise below thins these further)
				trees = 1 if hk > 0.7 else 0
				tree_kind = "acacia"
				bushes = 1 + int(hk * 2.0)
				tufts = 10
				tuft_kind = "tuft1"
			B.TROPICAL_FOREST:
				trees = 6
				tree_kind = "jungle"
				bushes = 2
			B.WETLAND:
				reeds = 6
				bushes = 2
				tufts = 3
			B.DESERT:
				rocks = 2
				bushes = 1 if hk > 0.5 else 0
				tuft_kind = "tuft1"
				tufts = 2
			B.MOUNTAIN, B.PEAK:
				var mi := (3 if b == B.PEAK else 0) + int(hk * 2.999)
				var s := 0.75 + 0.45 * M7WorldData.hash01(xy.x, xy.y, 57)
				var sy := 0.6 + 0.8 * M7WorldData.hash01(xy.x, xy.y, 58)
				var off := Vector2(M7WorldData.hash01(xy.x, xy.y, 59) - 0.5, M7WorldData.hash01(xy.x, xy.y, 60) - 0.5) * 0.36
				var mc := w.tile_center(t) + off
				var xf := Transform3D(rot_y(hk * TAU).scaled(Vector3(s, s * sy, s)), Vector3(mc.x, h - 0.03, mc.y))
				_vadd("mountain%d" % mi, xf, Color(1, 1, 1, hk), unseen, t)
				if M7WorldData.hash01(xy.x, xy.y, 61) > 0.6:
					# a smaller satellite peak breaks the one-peak-per-hex rhythm
					var mc2 := w.tile_center(t) - off * 1.4
					var s2 := s * 0.55
					_vadd("mountain%d" % ((mi + 1) % 6), Transform3D(rot_y(hk * 5.0).scaled(Vector3(s2, s2 * sy, s2)), Vector3(mc2.x, h - 0.03, mc2.y)), Color(1, 1, 1, hk), unseen, t)
				rocks = 1
				if b == B.MOUNTAIN and hk < 0.5:
					trees = 2
					tree_kind = "conifer"
		var grove := _grove(xy.x, xy.y)
		# Open woodland holds 30 L of standing wood a tile (a forest to the sim and the Forest layer), so its trees thin only a
		# little with the grove noise; grassland and savanna keep the strong thinning that makes them scattered-tree country.
		if tree_kind == "acacia" or (tree_kind == "broadleaf" and b != B.OPEN_WOODLAND):
			trees = int(round(trees * (0.1 + 2.0 * grove * grove)))
			tufts += int(4.0 * (1.0 - grove))
		elif trees > 0:
			trees = int(round(trees * (0.7 + 0.6 * grove)))
		if near:
			trees = trees / 2
			# the core's ring of hexes is the village's ground: grass only, no trees, bushes or rocks under the houses
			trees = 0
			bushes = 0
			rocks = 0
		if river:
			trees = trees * 2 / 3
			reeds += 2
		if w.flags[t] & M7WorldData.FLAG_COAST_ADJ:
			reeds += 1 if b != B.DESERT else 0
		var k := 0
		var c := w.tile_center(t)
		for i in trees:
			var p := _rand_in_hex(t, k, 0.85)
			k += 1
			if river and _river_dist(p) < 0.12:
				continue
			if near and _near_settlement(p, 0.55):
				continue
			var name := ""
			var hv := M7WorldData.hash01(xy.x * 7 + i, xy.y, 61)
			match tree_kind:
				"conifer": name = "conifer%d" % int(hv * 3.0)
				"broadleaf": name = "broadleaf%d" % int(hv * 3.0)
				"acacia": name = "acacia%d" % int(hv * 2.0)
				"jungle": name = ("jungle%d" % int(hv * 2.0)) if hv < 0.75 else "broadleaf%d" % int(hv * 3.0 - 2.0)
				"mixed": name = ("conifer%d" % int(hv * 3.0)) if M7WorldData.hash01(xy.x, xy.y * 3 + i, 62) < 0.45 else "broadleaf%d" % int(hv * 3.0)
			var s := 0.8 + 0.45 * M7WorldData.hash01(xy.x, xy.y + i, 63)
			var y := w.height_at(p)
			var placed: Array = props.add_tracked(name, _xf(p, y, hv * TAU, s), _tint(M7WorldData.hash01(xy.x + i, xy.y, 64)))
			var tid := _veg_register(placed, 1 if unseen else 0)
			if tree_first[t] < 0:
				tree_first[t] = tid
				tree_tiles.append(t)
			tree_count[t] += 1
			tree_points.append(p)
			count += 1
		for i in bushes:
			var p := _rand_in_hex(t, k, 0.9)
			k += 1
			if river and _river_dist(p) < 0.1:
				continue
			var hv := M7WorldData.hash01(xy.x * 5 + i, xy.y, 71)
			var nm := "shrub" if (b == B.TUNDRA or b == B.DESERT or b == B.SAVANNA) and hv > 0.4 else "bush"
			_vadd(nm, _xf(p, w.height_at(p), hv * TAU, 0.8 + 0.5 * hv), _tint(hv), unseen, t)
		for i in tufts:
			var p := _rand_in_hex(t, k, 0.95)
			k += 1
			var hv := M7WorldData.hash01(xy.x * 3 + i, xy.y, 81)
			var nm := tuft_kind
			if (b == B.SAVANNA or b == B.GRASSLAND or b == B.OPEN_WOODLAND) and hv > 0.45:
				nm = "tallgrass0" if b == B.SAVANNA else "tallgrass1"
			_vadd(nm, _xf(p, w.height_at(p), hv * TAU, 0.8 + 0.6 * hv), _tint(hv), unseen, t)
		# close-range detail grass (faded out beyond ~30 units)
		var detail := 0
		var dname := ""
		match b:
			B.SAVANNA:
				detail = 16
				dname = "detail_tallgrass0"
			B.GRASSLAND, B.OPEN_WOODLAND:
				detail = 14
				dname = "detail_tallgrass1"
			B.TEMPERATE_FOREST, B.TROPICAL_FOREST, B.TAIGA, B.WETLAND, B.TUNDRA:
				detail = 6
				dname = "detail_tuft0"
		for i in detail:
			var p := _rand_in_hex(t, 200 + i, 0.98)
			if river and _river_dist(p) < 0.1:
				continue
			var hv := M7WorldData.hash01(xy.x * 17 + i, xy.y, 83)
			var cl := _grove(int(p.x * 3.0), int(p.y * 3.0))
			if hv > 0.35 + 0.6 * cl:
				continue
			_vadd(dname, _xf(p, w.height_at(p), hv * TAU, 0.6 + 0.7 * hv), _tint(hv), unseen, t)
		for i in rocks:
			var p := _rand_in_hex(t, k, 0.8)
			k += 1
			var hv := M7WorldData.hash01(xy.x * 9 + i, xy.y, 91)
			_vadd("rock%d" % int(hv * 3.0), _xf(p, w.height_at(p) - 0.01, hv * TAU, 0.7 + 0.8 * hv), Color(1, 1, 1, hv), unseen, t)
		for i in reeds:
			var p: Vector2
			if river:
				# along the river banks
				p = _rand_in_hex(t, k, 0.6)
			else:
				p = _shore_point(t, k)
			k += 1
			var hv := M7WorldData.hash01(xy.x * 11 + i, xy.y, 95)
			_vadd("reeds", _xf(p, w.height_at(p), hv * TAU, 0.8 + 0.4 * hv), _tint(hv), unseen, t)
	stats.trees = count

## Smooth value noise over tiles (0..1): groves and clearings.
func _grove(x: int, y: int) -> float:
	var fx := x / 3.7
	var fy := y / 3.7
	var ix := int(floor(fx))
	var iy := int(floor(fy))
	var ux := fx - ix
	var uy := fy - iy
	ux = ux * ux * (3.0 - 2.0 * ux)
	uy = uy * uy * (3.0 - 2.0 * uy)
	var a := M7WorldData.hash01(ix, iy, 777)
	var b := M7WorldData.hash01(ix + 1, iy, 777)
	var c := M7WorldData.hash01(ix, iy + 1, 777)
	var d := M7WorldData.hash01(ix + 1, iy + 1, 777)
	return lerpf(lerpf(a, b, ux), lerpf(c, d, ux), uy)

## A point near the edge of t that faces water.
func _shore_point(t: int, k: int) -> Vector2:
	var c := w.tile_center(t)
	for i in 6:
		var e := (i + k) % 6
		var nb := w.neighbour(t, e)
		if nb >= 0 and w.is_water(nb):
			var a: Vector2 = M7WorldData.corner(e)
			var b: Vector2 = M7WorldData.corner((e + 1) % 6)
			var f := M7WorldData.hash01(t, k, 97)
			return c + (a.lerp(b, 0.2 + 0.6 * f)) * 0.86
	return _rand_in_hex(t, k, 0.9)

func _near_settlement(p: Vector2, r: float) -> bool:
	for s in w.settlements:
		if w.tile_center(int(s.tile)).distance_to(p) < r:
			return true
	return false

# ------------------------------------------------------------------ settlements

func _ok_site(p: Vector2, h0: float) -> bool:
	var t := w.tile_at(p)
	if t < 0 or not w.is_land(t):
		return false
	if absf(w.heights[t] - h0) > 0.06:
		return false
	if w.plot_kind[t] >= 0:
		return false
	if w.biome[t] >= M7WorldData.Biome.MOUNTAIN:
		return false
	if _river_dist(p) < 0.11:
		return false
	return true

func plot_mode(tile: int) -> int:
	return int(plot_display_mode[tile]) if tile >= 0 and tile < plot_display_mode.size() else 0

func plot_position(tile: int) -> Vector2:
	return plot_display_position[tile] if tile >= 0 and tile < plot_display_position.size() else w.tile_center(tile)

## Record settlement features so deposit markers can shift to clear positions. Plots stay on their tiles and are hidden only when
## the simulation claims that tile.
func _record_visual_occupancy(p: Vector2, radius: float) -> void:
	var r := maxf(radius, 0.04)
	var centre_tile := w.tile_at(p)
	if centre_tile < 0 or not _deposit_near_tiles.has(centre_tile):
		return
	if _capture_visual_records:
		_active_visual_records.append([p, r])
	if _deposit_tiles.has(centre_tile):
		var centre_occupants: Array = _visual_occupants.get(centre_tile, [])
		centre_occupants.append([p, r])
		_visual_occupants[centre_tile] = centre_occupants
	for d in 6:
		var tile := w.neighbour(centre_tile, d)
		if tile >= 0 and _deposit_tiles.has(tile) and p.distance_to(w.tile_center(tile)) <= r + 0.58:
			var neighbour_occupants: Array = _visual_occupants.get(tile, [])
			neighbour_occupants.append([p, r])
			_visual_occupants[tile] = neighbour_occupants

func _prepare_plot_visual_layout() -> void:
	var count := w.width * w.height
	plot_display_mode.resize(count)
	plot_display_mode.fill(0)
	plot_display_position.resize(count)
	plot_display_scale.resize(count)
	plot_display_scale.fill(0.0)
	_visual_occupants.clear()
	_deposit_tiles.clear()
	_deposit_near_tiles.clear()
	_claimed_core_tiles.clear()
	_settlement_tiles.clear()
	var deposit_bytes: PackedByteArray = w.e3_overlay_bytes
	if deposit_bytes.size() == count * 4:
		for tile in count:
			if deposit_bytes[tile * 4] > 0:
				_deposit_tiles[tile] = true
				_deposit_near_tiles[tile] = true
				for d in 6:
					var neighbour := w.neighbour(tile, d)
					if neighbour >= 0:
						_deposit_near_tiles[neighbour] = true
	if core != null:
		_claimed_core_tiles = core._sim_claimed_tiles.duplicate()
	for s in w.settlements:
		var tile := int(s.tile)
		if tile < 0 or tile >= count:
			continue
		_settlement_tiles[tile] = true
		if bool(s.get("remembered")):
			continue
		var centre: Vector2 = w.tile_center(tile)
		# People gather and sleep around the hearth. Keep deposit markers clear of this area.
		_record_visual_occupancy(centre, 0.30)
		_record_visual_occupancy(centre + Vector2(0.09, -0.07), 0.07)

func _merge_batcher_groups(target: M7Batcher, source_groups: Dictionary) -> void:
	for key in source_groups:
		var source: Dictionary = source_groups[key]
		var destination = target.groups.get(key)
		if destination == null:
			destination = {"mesh": source.mesh, "count": 0, "buffer": PackedFloat32Array()}
			target.groups[key] = destination
		var buffer: PackedFloat32Array = destination.buffer
		buffer.append_array(source.buffer)
		destination.count += int(source.count)

func _settlement_claims_signature() -> int:
	var claims := core._sim_claimed_tiles.keys()
	claims.sort()
	var h := 17
	for tile in claims:
		h = h * 31 + int(tile)
	return h

func _settlement_layout_environment(s: Dictionary, claims_signature: int) -> int:
	var h := claims_signature
	var terrace := {}
	for tile in w.terrace_tiles:
		terrace[int(tile)] = true
	var site := int(s.get("tile", -1))
	for d in 7:
		var tile := site if d == 0 else w.neighbour(site, d - 1)
		if tile >= 0 and tile < w.plot_kind.size():
			h = h * 31 + tile * 7 + int(w.plot_kind[tile])
	for row in s.get("coreOuter", []):
		var tile := int(row[0])
		if tile < 0 or tile >= w.plot_kind.size():
			continue
		h = h * 31 + tile * 7 + int(w.plot_kind[tile]) + (1 if terrace.has(tile) else 0) * 13
	return h

func _apply_settlement_layout_cache(cache: Dictionary) -> void:
	_merge_batcher_groups(props, cache.get("groups", {}))
	for field in SETTLEMENT_LAYOUT_ARRAYS:
		var rows: Array = cache.get(field, [])
		get(field).append_array(rows)
	for record in cache.get("visual_records", []):
		_record_visual_occupancy(record[0], float(record[1]))
	var row_offset := core._group - int(cache.get("group_start", 0))
	var cached_rows: Array = cache.get("layout_rows", []).duplicate(true)
	for row in cached_rows:
		for item in row.get("items", []):
			item["group"] = int(item.get("group", 0)) + row_offset
	core._rows.append_array(cached_rows)
	core._group += int(cache.get("group_count", 0))
	for cue in cache.get("garden_cues", {}):
		core.garden_cues[cue] = cache.garden_cues[cue]
	for name in cache.get("gallery", {}):
		core.gallery[name] = cache.gallery[name]
	for name in cache.get("decor_spots", {}):
		decor_spots[name] = cache.decor_spots[name]
	if bool(cache.get("boat_probe_changed", false)):
		boat_probe = cache.boat_probe
	if bool(cache.get("chariot_probe_changed", false)):
		chariot_probe = cache.chariot_probe
	if bool(cache.get("knight_probe_changed", false)):
		knight_probe = cache.knight_probe
	if bool(cache.get("gunner_probe_changed", false)):
		gunner_probe = cache.gunner_probe

## Deposits remain tied to their economic tile. Move and scale their marker on a settlement feature tile to keep it legible.
func _deposit_visual_placement(tile: int, preferred: Vector2) -> Array:
	var occupants: Array = _visual_occupants.get(tile, [])
	if not _settlement_tiles.has(tile) and occupants.is_empty() and plot_mode(tile) != 2:
		return [preferred, 1.0]
	var centre: Vector2 = w.tile_center(tile)
	var candidate_radius := 0.42 if _settlement_tiles.has(tile) else 0.34
	var best_position := centre
	var best_clearance := -INF
	for side in 6:
		var direction: Vector2 = M7WorldData.corner((tile + side) % 6).normalized()
		var candidate := centre + direction * candidate_radius
		var clearance := INF
		if _settlement_tiles.has(tile) and occupants.is_empty():
			clearance = candidate.distance_to(centre) - 0.30
		for occupied in occupants:
			clearance = minf(clearance, candidate.distance_to(occupied[0]) - float(occupied[1]))
		if plot_mode(tile) == 1:
			clearance = minf(clearance, candidate.distance_to(centre) - 0.25)
		elif plot_mode(tile) == 2:
			clearance = minf(clearance, candidate.distance_to(plot_position(tile)) - (0.05 + 0.3 * plot_display_scale[tile]))
		if clearance > best_clearance:
			best_clearance = clearance
			best_position = candidate
	var minimum_clearance := 0.025 + DEPOSIT_SCALE * 0.17 * 0.35
	if best_clearance < minimum_clearance:
		return []
	var scale_factor := clampf((best_clearance - 0.025) / (DEPOSIT_SCALE * 0.17), 0.35, 0.65)
	return [best_position, scale_factor]

## Keep economic plots at their actual tile and full scale. Core claims suppress them until the sim releases them.
func _finish_plot_visual_layout() -> void:
	var signature := 17
	for pi in range(0, w.plots.size(), 2):
		var tile := int(w.plots[pi])
		if tile < 0 or tile >= plot_display_mode.size():
			continue
		if _claimed_core_tiles.has(tile):
			continue
		plot_display_mode[tile] = 1
		plot_display_position[tile] = w.tile_center(tile)
		plot_display_scale[tile] = 1.0
		signature = signature * 31 + tile * 7 + int(w.plots[pi + 1]) + 1
	plot_layout_signature = signature

func _draw_plots(terrace_set: Dictionary) -> void:
	for pi in range(0, w.plots.size(), 2):
		var tile := int(w.plots[pi])
		var kind := int(w.plots[pi + 1])
		if tile < 0 or tile >= plot_display_mode.size() or not w.is_land(tile):
			continue
		var mode := int(plot_display_mode[tile])
		if mode == 0:
			continue
		var p: Vector2 = plot_display_position[tile]
		var scale: float = plot_display_scale[tile]
		var xy := w.tile_xy(tile)
		var hv := M7WorldData.hash01(xy.x, xy.y, 301)
		var h := w.height_at(p)
		if kind == 0:
			var mesh: String = "terrace_field" if terrace_set.has(tile) else FIELD_MESHES[field_kind(tile)]
			var angle := 0.0 if terrace_set.has(tile) else PI / 3.0 * int(hv * 3.0)
			props.add(mesh, _xf(p, h, angle, scale), Color(1, 1, 1, hv))
		elif w.has_look(int(w.owner[tile]), M7WorldData.LOOK_GRAFTING) and hv < 0.45:
			props.add("vineyard", _xf(p, h, PI / 3.0 * int(hv * 6.0), scale), Color(1, 1, 1, hv))
		elif mode == 1:
			for i in 7:
				var tree_p := p if i == 6 else p + Vector2(cos(TAU * i / 6.0), sin(TAU * i / 6.0)) * 0.27
				var hv2 := M7WorldData.hash01(xy.x + i, xy.y, 303)
				var grove := "olive_tree" if w.has_look(int(w.owner[tile]), M7WorldData.LOOK_GRAFTING) else "orchard_tree"
				props.add(grove, _xf(tree_p, h, hv2 * TAU, 0.9 + 0.3 * hv2), _tint(hv2))
			for i in 6:
				var tuft_p := _rand_in_hex(tile, 40 + i, 0.9)
				props.add("tuft0", _xf(tuft_p, h, i * 1.3, 1.0), _tint(0.5))
		else:
			# A reserved orchard keeps a small grove cue at the plot edge instead of
			# filling the settlement core with seven full-size trees.
			for i in 3:
				var a := TAU * float(i) / 3.0
				var tree_p := p + Vector2(cos(a), sin(a)) * 0.035 * (scale / 0.28)
				var grove := "olive_tree" if w.has_look(int(w.owner[tile]), M7WorldData.LOOK_GRAFTING) else "orchard_tree"
				props.add(grove, _xf(tree_p, h, a, 0.9 * scale), _tint(hv))

const ZIG_SCALE := 1.3         # drawn larger than life, like the megalith pieces
const ZIG_OFFSET := 0.46       # from the hearth to the ziggurat's centre

## Where a settlement's ziggurat stands: a ring of candidates round the hearth, first one on level, clear ground that is
## not under trees or on the banner. The stair faces the hearth (the city's fire below, the god's fire on top).
func _ziggurat_site(c: Vector2, h0: float, seed: float) -> Variant:
	var banner := c + Vector2(0.09, -0.07)
	for k in 12:
		var a := seed * TAU + PI + k * TAU / 12.0
		var p := c + Vector2(cos(a), sin(a)) * ZIG_OFFSET
		var yaw := atan2((c - p).x, (c - p).y)
		if not _ok_site(p, h0) or p.distance_to(banner) < 0.45:
			continue
		var y := w.height_at(p)
		var ok := true
		for lc in [Vector3(-0.25, 0, -0.215), Vector3(0.25, 0, -0.215), Vector3(0.25, 0, 0.3), Vector3(-0.25, 0, 0.3)]:
			var q3: Vector3 = rot_y(yaw) * (lc * ZIG_SCALE)
			var q := p + Vector2(q3.x, q3.z)
			if not _ok_site(q, h0):
				ok = false
				break
			y = minf(y, w.height_at(q))
		if ok:
			for tp in tree_points:
				if (tp as Vector2).distance_squared_to(p) < 0.36:
					ok = false
					break
		if ok:
			return {"p": p, "y": y, "yaw": yaw}
	return null

const CIVIC := {
	# kind: [mesh, scale, offset from the hearth, half the footprint (x, z) in mesh units, footprint radius in world units]
	"temple": ["temple", 1.3, 0.58, Vector2(0.19, 0.23), 0.36],
	# Iron Age civic works (art_works.gd)
	"academy": ["academy", 1.3, 0.64, Vector2(0.22, 0.2), 0.38],
	"theatre": ["amphitheatre", 1.15, 0.86, Vector2(0.31, 0.31), 0.5],
	"bathhouse": ["bathhouse", 1.3, 0.62, Vector2(0.15, 0.12), 0.28],
	"crane": ["crane", 1.3, 0.58, Vector2(0.1, 0.2), 0.26],
	"site": ["build_site_1", 1.3, 0.62, Vector2(0.21, 0.17), 0.32],
	# the Wonders (art_wonders.gd), and the bigger site one is raised on
	"dome": ["great_dome", 1.35, 1.05, Vector2(0.35, 0.36), 0.62],
	"library": ["great_library", 1.2, 1.0, Vector2(0.52, 0.3), 0.7],
	"wsite": ["build_site_1", 2.1, 1.05, Vector2(0.21, 0.17), 0.6],
	"press": ["press", 1.3, 0.56, Vector2(0.14, 0.11), 0.24],
	"well": ["windlass_well", 1.3, 0.5, Vector2(0.06, 0.06), 0.14],
}
## Iron works drawn as a civic building: the kind here, the id the sim counts it under, and a name for the site that carries it.
const CIVIC_WORKS := [["academy", "academy"], ["theatre", "theatre_arena"], ["bathhouse", "bathhouse"], ["crane", "crane"], ["dome", "great_dome"], ["library", "great_library"], ["press", "press"], ["well", "windlass_well"]]
## Iron works whose building under way is shown as a building site beside the village (the sim's id).
const SITE_KINDS := ["academy", "theatre_arena", "bathhouse", "crane", "aqueduct", "press", "windlass_well", "great_library", "great_lighthouse", "great_dome"]

## Where a civic building stands: rings of candidates round the hearth, first one on level, clear ground that is clear of trees, the
## banner and what is already placed (`placed` and `placed_r`, the latter in village-scale units). The front (+Z) faces the hearth.
func _civic_site(c: Vector2, h0: float, seed: float, kind: String, placed: Array, placed_r: Array) -> Variant:
	var spec: Array = CIVIC[kind]
	var sc: float = spec[1]
	var half: Vector2 = spec[3]
	var foot: float = spec[4]
	var banner := c + Vector2(0.09, -0.07)
	for ring in [1.0, 1.3, 1.6, 1.95, 2.3]:
		for k in 12:
			# north of the hearth first (the default camera then sees the front), then alternately either side of it
			var a := -PI * 0.5 + (((k + 1) / 2) * (1 if k % 2 == 1 else -1)) * TAU / 12.0
			var p: Vector2 = c + Vector2(cos(a), sin(a)) * float(spec[2]) * float(ring)
			var yaw := atan2((c - p).x, (c - p).y)
			if not _ok_site(p, h0) or p.distance_to(banner) < foot + 0.1:
				continue
			var y := w.height_at(p)
			var ok := true
			for lc in [Vector3(-half.x, 0, -half.y), Vector3(half.x, 0, -half.y), Vector3(half.x, 0, half.y), Vector3(-half.x, 0, half.y)]:
				var q3: Vector3 = rot_y(yaw) * (lc * sc)
				var q: Vector2 = p + Vector2(q3.x, q3.z)
				if not _ok_site(q, h0):
					ok = false
					break
				y = minf(y, w.height_at(q))
			if ok:
				for i in placed.size():
					if (placed[i] as Vector2).distance_to(p) < float(placed_r[i]) * VS + foot:
						ok = false
						break
			if ok:
				for tp in tree_points:
					if (tp as Vector2).distance_squared_to(p) < foot * foot:
						ok = false
						break
			if ok:
				return {"p": p, "y": y, "yaw": yaw}
	return null

func _settlements() -> void:
	var profile_started := Time.get_ticks_usec()
	if core == null:
		core = M7CoreLayout.new(self)
	core.begin()
	var profile_claims := Time.get_ticks_usec()
	_prepare_plot_visual_layout()
	var profile_plot_prep := Time.get_ticks_usec()
	hearths.clear()
	villages.clear()
	ziggurat_sites.clear()
	castle_sites.clear()
	harbor_sites.clear()
	forge_sites.clear()
	disc_works.clear()
	modern_works.clear()
	modern_oil_tiles.clear()
	frontier_sites.clear()
	chimney_smokes.clear()
	aqueduct_sites.clear()
	beacon_fires.clear()
	lighthouse_sites.clear()
	siege_engines.clear()
	siege_cannons.clear()
	bridge_sites.clear()
	turnpike_sites.clear()
	civic_sites.clear()
	var terrace_set := {}
	for tt in w.terrace_tiles:
		terrace_set[int(tt)] = true

	var flagship := _flagships()
	var claims_signature := _settlement_claims_signature()
	last_settlement_layout_rebuilds = 0
	for si in w.settlements.size():
		var s: Dictionary = w.settlements[si]
		var tile := int(s.tile)
		var h0: float = w.heights[tile]
		var centre := w.tile_center(tile)
		var hearth := centre
		if _river_dist(centre) < 0.14:
			for i in 12:
				var angle := TAU * i / 12.0
				var candidate := centre + Vector2(cos(angle), sin(angle)) * 0.2
				if _ok_site(candidate, h0) and _river_dist(candidate) > 0.16:
					hearth = candidate
					break
		if bool(s.get("remembered")):
			settlement_layout_cache.erase(si)
			_record_visual_occupancy(hearth, 0.13)
			_record_visual_occupancy(hearth + Vector2(0.09, -0.07), 0.07)
			hearths.append(Vector3(hearth.x, h0, hearth.y))
			villages.append(Vector3(hearth.x, hearth.y, 0.25))
			continue
		var layout_signature := _settlement_layout_digest(si, s, flagship, _settlement_layout_environment(s, claims_signature))
		var cached: Dictionary = settlement_layout_cache.get(si, {})
		if int(cached.get("signature", -1)) == layout_signature:
			_apply_settlement_layout_cache(cached)
			continue
		last_settlement_layout_rebuilds += 1
		var outer_props: M7Batcher = props
		props = M7Batcher.new()
		props.chunk_size = STATIC_CHUNK_SIZE
		props.detail_chunk_size = STATIC_DETAIL_CHUNK_SIZE
		var array_starts := {}
		for field in SETTLEMENT_LAYOUT_ARRAYS:
			array_starts[field] = get(field).size()
		var rows_start := core._rows.size()
		var group_start := core._group
		var garden_before: Dictionary = core.garden_cues.duplicate(true)
		var gallery_before: Dictionary = core.gallery.duplicate(true)
		var decor_before: Dictionary = decor_spots.duplicate(true)
		var boat_before := boat_probe
		var chariot_before := chariot_probe
		var knight_before := knight_probe
		var gunner_before := gunner_probe
		_active_visual_records = []
		_capture_visual_records = true
		_record_visual_occupancy(hearth, 0.13)
		_record_visual_occupancy(hearth + Vector2(0.09, -0.07), 0.07)
		hearths.append(Vector3(hearth.x, h0, hearth.y))
		core.settlement(si, s, hearth, flagship)
		_capture_visual_records = false
		var result := {"signature": layout_signature, "groups": props.groups, "visual_records": _active_visual_records.duplicate(true),
			"group_start": group_start, "group_count": core._group - group_start,
			"layout_rows": core._rows.slice(rows_start)}
		for field in SETTLEMENT_LAYOUT_ARRAYS:
			var entries: Array = get(field)
			result[field] = entries.slice(int(array_starts[field]))
		var changed_cues := {}
		for cue in core.garden_cues:
			if not garden_before.has(cue) or garden_before[cue] != core.garden_cues[cue]:
				changed_cues[cue] = core.garden_cues[cue]
		result["garden_cues"] = changed_cues
		var changed_gallery := {}
		for name in core.gallery:
			if not gallery_before.has(name) or gallery_before[name] != core.gallery[name]:
				changed_gallery[name] = core.gallery[name]
		result["gallery"] = changed_gallery
		var changed_decor := {}
		for name in decor_spots:
			if not decor_before.has(name) or decor_before[name] != decor_spots[name]:
				changed_decor[name] = decor_spots[name]
		result["decor_spots"] = changed_decor
		result["boat_probe_changed"] = boat_probe != boat_before
		result["boat_probe"] = boat_probe
		result["chariot_probe_changed"] = chariot_probe != chariot_before
		result["chariot_probe"] = chariot_probe
		result["knight_probe_changed"] = knight_probe != knight_before
		result["knight_probe"] = knight_probe
		result["gunner_probe_changed"] = gunner_probe != gunner_before
		result["gunner_probe"] = gunner_probe
		props = outer_props
		_merge_batcher_groups(props, result.groups)
		settlement_layout_cache[si] = result

	var profile_settlements := Time.get_ticks_usec()
	_bridges()
	_turnpikes()
	_industry_lines()
	var profile_bridges := Time.get_ticks_usec()
	_finish_plot_visual_layout()
	_apply_garden_cues()
	_draw_plots(terrace_set)
	var profile_plots := Time.get_ticks_usec()
	deposit_placement_signature = _deposit_placement_digest()
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--layout-dump="):
			core.write_dump(arg.trim_prefix("--layout-dump="))
	if OS.get_cmdline_user_args().has("--perf-debug"):
		print("M7A_SETTLEMENT_PHASE claims=", (profile_claims - profile_started) / 1000.0,
			" plot_prep=", (profile_plot_prep - profile_claims) / 1000.0,
			" layouts=", (profile_settlements - profile_plot_prep) / 1000.0,
			" bridges=", (profile_bridges - profile_settlements) / 1000.0,
			" plots=", (profile_plots - profile_bridges) / 1000.0,
			" total=", (profile_plots - profile_started) / 1000.0)

## Suppress plots on every simulation-claimed core or outer tile.
func _apply_garden_cues() -> void:
	for tile in core.garden_cues:
		if _claimed_core_tiles.has(tile):
			plot_display_mode[tile] = 0
			continue
		var cue: Array = core.garden_cues[tile]
		if float(cue[1]) <= 0.0:
			plot_display_mode[tile] = 0
		else:
			plot_display_mode[tile] = 2
			plot_display_position[tile] = cue[0]
			plot_display_scale[tile] = cue[1]
		plot_layout_signature = plot_layout_signature * 31 + int(tile) * 7 + int(plot_display_mode[tile]) + roundi(float(cue[1]) * 1000.0)

## Housing visuals show built structures only. Unhoused population and researched-but-unbuilt housing do not add or replace buildings.
const TILED_HOUSES := ["wattle", "mudbrick", "longhouse"]
const DWELL_DRAW_ORDER := ["hall", "longhouse", "mudbrick", "wattle", "pithouse", "hide_tent", "leanto"]
const DWELL_RADIUS := {"leanto": 0.085, "hide_tent": 0.08, "pithouse": 0.105, "wattle": 0.1, "mudbrick": 0.095, "longhouse": 0.165, "hall": 0.2,
	"totem": 0.06, "potters_workshop": 0.15}

func _dwelling_builds(st: Array, halls: int) -> Dictionary:
	return {
		"leanto": int(st[M7WorldData.Kind.LEAN_TO]), "hide_tent": int(st[M7WorldData.Kind.HIDE_TENT]),
		"pithouse": int(st[M7WorldData.Kind.PIT_HOUSE]), "wattle": int(st[M7WorldData.Kind.WATTLE_HOUSE]),
		"mudbrick": int(st[M7WorldData.Kind.MUDBRICK_HOUSE]), "longhouse": int(st[M7WorldData.Kind.LONGHOUSE]), "hall": halls,
	}

func _dwelling_signature(st: Array, halls: int, visual_capacity: int) -> int:
	var built := _dwelling_builds(st, halls)
	var remaining := maxi(0, visual_capacity)
	var signature := 17
	for nm in DWELL_DRAW_ORDER:
		var count := mini(maxi(0, int(built[nm])), remaining)
		if count > 0:
			signature = signature * 31 + hash(nm)
			signature = signature * 31 + count
			remaining -= count
		if remaining <= 0:
			break
	return signature

func _item_radius(mesh_name: String) -> float:
	return DWELL_RADIUS.get(mesh_name, 0.075)

func _dwellings(st: Array, halls: int, visual_capacity: int) -> Array:
	var built := _dwelling_builds(st, halls)
	var out := []
	var remaining := maxi(0, visual_capacity)
	for nm in DWELL_DRAW_ORDER:
		var count := mini(maxi(0, int(built[nm])), remaining)
		for i in count:
			out.append(nm)
		remaining -= count
		if remaining <= 0:
			break
	return out

## Kinds that sit on the village edge rather than among the houses.
const DECOR_FAR := ["cairn", "shrine", "signal", "charcoal", "grave", "quarry", "skypole"]
## Landmarks need room: the clear distance their spot keeps from every house and prop.
const DECOR_CLEAR := {"temple": 0.42, "chiefhall": 0.42}

## The greatest village of each civilization (by people, then by tile): where its temple and chief's hall stand.
func _flagships() -> Dictionary:
	var best := {}
	for si in w.settlements.size():
		var s: Dictionary = w.settlements[si]
		if bool(s.get("remembered")) or int(s.population) <= 0 or int(s.civ) < 0:
			continue
		var civ := int(s.civ)
		if not best.has(civ) or int(s.population) > int(w.settlements[best[civ]].population):
			best[civ] = si
	return best

## The props a village shows: explicitly supplied debug decor, built civic halls, and stock-backed goods. Knowledge can change their
## appearance, but a researched craft alone does not place its props in a settlement.
func _village_decor(host_decor, civ: int, si: int, flagship: Dictionary) -> Array:
	var out := []
	var names: Array = M7MeshKit.DECOR_NAMES
	var settlement: Dictionary = w.settlements[si]
	if int(flagship.get(civ, -1)) == si and int(settlement.get("halls", 0)) > 0 and w.has_look(civ, M7WorldData.LOOK_CHIEFDOM):
		out.append(names.find("chiefhall"))
	for k in host_decor:
		out.append(int(k))
	if bool(settlement.get("woolStock", false)) and w.has_look(civ, M7WorldData.LOOK_WOOL):
		out.append(names.find("woolbales"))
	if bool(settlement.get("chariotStock", false)) and w.has_look(civ, M7WorldData.LOOK_CHARIOTS):
		out.append(names.find("chariot"))
	return out

## Props explicitly supplied for a settlement. Placed on an outward spiral clear of the houses; the palisade rings the village,
## and `placed` holds the house spots so nothing overlaps.
func _place_decor(decor, t: int, c: Vector2, c0: Vector2, h0: float, seed: float, rmax: float, placed: Array, cc: Color,
		has_thorns: bool, landmarks_seed: Array = [], walled: bool = false) -> float:
	# A stone wall ring (DEF-05) takes the place of the palisade. Houses and the near props and landmarks stay inside it (the ring is drawn
	# round the farthest of them, see the return value); the far props (cairns, shrines, quarries ...) stand outside it.
	var near_r := rmax + 0.17
	var far_r := rmax + 0.3 + (WALL_CLEAR if walled else 0.0)
	var extent := 0.0
	var slot := 0
	var landmarks := landmarks_seed.duplicate()        # [spot, clear distance] of the big buildings placed so far
	for kind in decor:
		var kind_i := int(kind)
		if kind_i < 0 or kind_i >= M7MeshKit.DECOR_NAMES.size():
			continue
		var decor_name := String(M7MeshKit.DECOR_NAMES[kind_i])
		var mesh_name := "decor_" + decor_name
		var tint := Color(cc.r, cc.g, cc.b, M7WorldData.hash01(t, kind_i, 11))
		if decor_name == "palisade":
			if walled:
				continue
			_decor_palisade(t, c, seed, rmax + (0.2 if has_thorns else 0.13), tint)
			continue
		var base := far_r if DECOR_FAR.has(decor_name) else near_r
		var need: float = DECOR_CLEAR.get(decor_name, 0.17)
		if need > 0.2:
			base = rmax + need * 0.55
		var found := false
		var p := Vector2.ZERO
		for k in 40:
			var a := seed * TAU + (slot + k) * 2.39996
			var q := c + Vector2(cos(a), sin(a)) * (base + 0.035 * (k / 8))
			if not _ok_site(q, h0):
				continue
			var clear := true
			for pp in placed:
				if (pp as Vector2).distance_to(q) < need:
					clear = false
					break
			for lm in landmarks:
				if (lm[0] as Vector2).distance_to(q) < maxf(need, float(lm[1]) * 0.8):
					clear = false
					break
			if clear:
				p = q
				found = true
				break
		slot += 3
		if not found:
			continue
		if need > 0.2:
			landmarks.append([p, need])
		placed.append(p)
		decor_spots[decor_name] = p
		if not DECOR_FAR.has(decor_name):
			extent = maxf(extent, p.distance_to(c) + (need * 0.5 if need > 0.2 else 0.1))
		var d := c - p
		var ang := atan2(d.x, d.y)
		var sc := VS * (0.95 + 0.12 * M7WorldData.hash01(t, kind_i, 12))
		var y := w.height_at(p)
		props.add(mesh_name, _xf(p, y, ang, sc), tint)
		_record_visual_occupancy(p, maxf(0.12, need * VS + 0.04))
		if decor_name == "signal":
			props.add("flame", _xf(p, y + 0.05 * sc, ang, 0.8), Color(1, 1, 1, seed))
	return extent

const FORGE_SCALE := 1.2

## A civic building of the Iron Age (art_works.gd) at a free spot by the hearth, its front toward it. `stage` picks the building site's mesh (1 to 3).
func _place_civic(kind: String, s: Dictionary, t: int, c: Vector2, h0: float, seed: float, placed: Array, placed_r: Array, civ: int, cc: Color,
		stage: int = 0) -> void:
	var site = _civic_site(c, h0, seed, kind, placed, placed_r)
	if site == null:
		return
	var spec: Array = CIVIC[kind]
	var mesh_name: String = spec[0] if stage <= 0 else "build_site_%d" % stage
	var tp: Vector2 = site.p
	props.add(mesh_name, _xf(tp, site.y, site.yaw, spec[1]), Color(cc.r, cc.g, cc.b, M7WorldData.hash01(t, kind.length(), 93)))
	_record_visual_occupancy(tp, float(spec[4]) + 0.12)
	placed.append(tp)
	placed_r.append(float(spec[4]) / VS)
	civic_sites.append({"kind": kind, "p": tp, "y": site.y, "yaw": site.yaw, "civ": civ, "seed": seed, "tile": t})
	if kind == "bathhouse":
		# its furnace chimney draws (art_works.gd: the stack at (-0.08, 0.2, -0.05)); a thin smoke column rises from it
		var off: Vector3 = rot_y(float(site.yaw)) * (Vector3(-0.08, 0.205, -0.05) * float(spec[1]))
		chimney_smokes.append({"pos": Vector3(tp.x + off.x, float(site.y) + off.y, tp.y + off.z), "seed": seed})

const LIGHTHOUSE_SCALE := 1.1

## The Great Lighthouse (SEA-08): on the shore of the first water neighbour (the one the harbor and the boats use), a little way along it from the harbor, with a
## fire in its lantern (the war rig). Nothing if there is no shore.
func _lighthouse(s: Dictionary, t: int, c0: Vector2, seed: float) -> void:
	if w.iron_works(s, "great_lighthouse") <= 0:
		return
	for i in 6:
		var nb: int = w.neighbour(t, (i + int(seed * 6.0)) % 6)
		if nb < 0 or not w.is_water(nb):
			continue
		var dir: Vector2 = (w.tile_center(nb) - c0).normalized()
		var tangent := dir.rotated(PI * 0.5)
		for sgn in [1.0, -1.0]:
			var p: Vector2 = c0 + dir * 0.4 + tangent * 0.95 * sgn
			var tq := w.tile_at(p)
			if tq < 0 or not w.is_land(tq):
				continue
			var y := maxf(w.height_at(p), 0.05)
			props.add("great_lighthouse", _xf(p, y, 0.0, LIGHTHOUSE_SCALE), Color(1, 1, 1, seed))
			_record_visual_occupancy(p, 0.42)
			beacon_fires.append({"top": Vector3(p.x, y + 0.74 * LIGHTHOUSE_SCALE, p.y), "seed": seed})
			lighthouse_sites.append({"p": p, "y": y})
			return
		return

## How many structures of a Kind a settlement dictionary shows; zero when the frame carries fewer kinds than the renderer knows.
func _built(st: Array, kind: int) -> int:
	return int(st[kind]) if kind >= 0 and kind < st.size() else 0

## A free spot for a lone structure on a ring round the village: twelve bearings from `from_angle`, then the same a little farther out, the first on level
## clear ground that is `clear` from everything in `placed` and `taken` and clear of trees. Returns {p, y, yaw} (the front turned toward the hearth) or null.
func _edge_site(c: Vector2, h0: float, from_angle: float, radius: float, clear: float, placed: Array, taken: Array) -> Variant:
	for extra in [0.0, 0.09, 0.18]:
		for i in 12:
			var a := from_angle + TAU * i / 12.0
			var q := c + Vector2(cos(a), sin(a)) * (radius + float(extra))
			if not _ok_site(q, h0):
				continue
			var ok := true
			for pp in placed:
				if (pp as Vector2).distance_to(q) < clear:
					ok = false
					break
			if ok:
				for pp in taken:
					if (pp as Vector2).distance_to(q) < clear:
						ok = false
						break
			if ok:
				for tp in tree_points:
					if (tp as Vector2).distance_squared_to(q) < 0.0144:
						ok = false
						break
			if ok:
				return {"p": q, "y": w.height_at(q), "yaw": atan2((c - q).x, (c - q).y)}
	return null

## The seasonal camps (politics camps, kind 0) the frame shows for a settlement, by its index in the sim.
func _seasonal_camps_of(sim_index: int) -> int:
	var n := 0
	for cd in w.camp_details:
		if int(cd[2]) == 0 and int(cd[3]) == sim_index:
			n += 1
	return n

## What a settlement raises beyond its houses (docs/MVP/29): the pilgrimage shrine (BEL-05) on a bearing outside the walls or the far props, the markers
## (TER-03) its seasonal camps do not carry (`_camps` puts one on each camp; a settlement with none, or with more markers than camps, shows the rest here),
## and the water mill (NRG-03) on the river bank. `outer` is the radius the village, its landmarks and its wall ring reach.
func _outer_works(s: Dictionary, c: Vector2, h0: float, seed: float, outer: float, placed: Array, cc: Color) -> void:
	var K := M7WorldData.Kind
	var st: Array = s.structures
	var tint := Color(cc.r, cc.g, cc.b, seed)
	var taken := []
	if _built(st, K.SHRINE) > 0:
		var shrine = _edge_site(c, h0, seed * TAU + 2.4, outer + 0.3, 0.3, placed, taken)
		if shrine != null:
			props.add("shrine", _xf(shrine.p, shrine.y, shrine.yaw, VS), tint)
			_record_visual_occupancy(shrine.p, 0.22)
			placed.append(shrine.p)
			taken.append(shrine.p)
	var loose := mini(_built(st, K.MARKER), MARKERS_SHOWN) - _seasonal_camps_of(int(s.get("index", -1)))
	for k in maxi(loose, 0):
		var marker = _edge_site(c, h0, seed * TAU + 4.1 + 1.7 * k, outer + 0.2, 0.2, placed, taken)
		if marker != null:
			props.add("marker", _xf(marker.p, marker.y, marker.yaw + 0.9 * k, 1.3), tint)
			_record_visual_occupancy(marker.p, 0.1)
			placed.append(marker.p)
			taken.append(marker.p)
	_water_mill(s, c, h0, seed, outer, placed, tint)

const MARKERS_SHOWN := 2         # the sim raises at most two per settlement
const MILL_SCALE := 1.3
const MILL_BANK := 0.2           # from the river's middle to the mill's middle: the wheel stands at the water's edge

## The water mill (NRG-03) on the bank of the nearest river reach beyond the village (outside `outer` + 0.3, within a short ride of it), on the side toward
## the hearth, its wheel (+X) toward the water and its door toward the village. Nothing if there is no river or no level, clear ground beside one.
func _water_mill(s: Dictionary, c: Vector2, h0: float, seed: float, outer: float, placed: Array, tint: Color, claimed: Dictionary = {}, avoid_footprints: Array = [], mesh_name: String = "water_mill") -> void:
	if w.iron_works(s, "water_mill") <= 0:
		return
	var best_d := 1e9
	var best_p := Vector2.ZERO
	var best_n := Vector2.ZERO
	for sgi in river_segs:
		var a2: Vector2 = sgi[0]
		var b2: Vector2 = sgi[1]
		var m := (a2 + b2) * 0.5
		var d := m.distance_to(c)
		if d < outer + 0.3 or d > outer + 1.4 or d >= best_d or a2.distance_squared_to(b2) < 0.000001:
			continue
		var n := (b2 - a2).normalized().rotated(PI * 0.5)
		if n.dot(c - m) < 0.0:
			n = -n
		var p := m + n * MILL_BANK
		var tp := w.tile_at(p)
		if tp < 0 or claimed.has(tp) or not w.is_land(tp) or w.biome[tp] >= M7WorldData.Biome.MOUNTAIN or absf(w.heights[tp] - w.height_at(m)) > 0.1 or _river_dist(p) < 0.1:
			continue
		var clear := true
		for pp in placed:
			if (pp as Vector2).distance_to(p) < 0.35:
				clear = false
				break
		if clear:
			for footprint in avoid_footprints:
				var at: Vector2 = footprint[0]
				if at.distance_to(p) < float(footprint[1]) + 0.32:
					clear = false
					break
		if clear:
			best_d = d
			best_p = p
			best_n = n
	if best_d >= 1e9:
		return
	props.add(mesh_name, _xf(best_p, w.height_at(best_p), atan2(best_n.y, -best_n.x), MILL_SCALE), tint)
	_record_visual_occupancy(best_p, 0.3)
	placed.append(best_p)

## The colonnade (STN-12 `temple_tier2`) a Temple town adds: a stoa on the flank of the temple, on whichever side (right first) has level, free ground.
## `tsite` is the temple's site ({p, y, yaw}); the temple is drawn at CIVIC["temple"]'s scale, and the stoa runs along its length.
func _colonnade(tsite: Dictionary, h0: float, cc: Color, t: int, placed: Array, placed_r: Array) -> void:
	var spec: Array = CIVIC["temple"]
	var sc: float = spec[1]
	var yaw: float = tsite.yaw
	var tp: Vector2 = tsite.p
	for side in [1.0, -1.0]:
		var off: Vector3 = rot_y(yaw) * (Vector3(float(side) * (float(spec[3].x) + 0.14), 0.0, 0.0) * sc)
		var q := tp + Vector2(off.x, off.z)
		var ok := true
		for end in [-1.0, 0.0, 1.0]:
			var e3: Vector3 = rot_y(yaw) * (Vector3(0.0, 0.0, float(end) * 0.2) * sc)
			if not _ok_site(q + Vector2(e3.x, e3.z), h0):
				ok = false
				break
		if not ok:
			continue
		props.add("colonnade", _xf(q, w.height_at(q), yaw + PI * 0.5, sc), Color(cc.r, cc.g, cc.b, M7WorldData.hash01(t, 0, 94)))
		_record_visual_occupancy(q, 0.3)
		placed.append(q)
		placed_r.append(0.2)
		return

const AQUEDUCT_SCALE := 1.3

## The aqueduct (BLD-10): a water tower inside the village edge and four spans of arched channel running out from it, leveled over uneven ground (the arches
## stand taller over dips), toward the nearest river when there is one. The line keeps off the gate, the castle and the civic buildings.
func _aqueduct(s: Dictionary, c: Vector2, h0: float, seed: float, base_r: float, gate_at: Vector2) -> void:
	if w.iron_works(s, "aqueduct") <= 0:
		return
	var pref := seed * TAU + 1.0
	var river := _river_near(c)
	if float(river[0]) < 4.0:
		var d: Vector2 = (river[1] as Vector2) - c
		if d.length() > 0.01:
			pref = atan2(d.y, d.x)
	var spans := 4
	var half_end := 0.07 * AQUEDUCT_SCALE
	var run := 0.3 * AQUEDUCT_SCALE
	var chosen := INF
	for k in 12:
		var a := pref + TAU / 12.0 * (((k + 1) / 2) * (1 if k % 2 == 1 else -1))
		var dir := Vector2(cos(a), sin(a))
		var ok := true
		for j in spans + 1:
			var p := c + dir * (base_r + half_end + run * (j - 0.5 if j > 0 else -0.3))
			var tq := w.tile_at(p)
			if tq < 0 or not w.is_land(tq) or w.biome[tq] >= M7WorldData.Biome.MOUNTAIN:
				ok = false
				break
			if gate_at.distance_to(p) < 0.55:
				ok = false
				break
			for cs in castle_sites:
				if (cs.p as Vector2).distance_to(p) < 0.6:
					ok = false
			for cv in civic_sites:
				if int(cv.tile) == int(w.tile_at(c)) and (cv.p as Vector2).distance_to(p) < 0.45:
					ok = false
		if ok:
			chosen = a
			break
	if chosen == INF:
		return
	var dir := Vector2(cos(chosen), sin(chosen))
	var yaw := -chosen
	# the deck's level: above the highest ground under the line
	var grounds: Array = []
	var level := w.height_at(c + dir * base_r)
	var end_p := c + dir * (base_r - 0.04)
	grounds.append(w.height_at(end_p))
	for j in spans:
		var p := c + dir * (base_r + half_end + run * (j + 0.5))
		grounds.append(w.height_at(p))
	for g in grounds:
		level = maxf(level, float(g))
	var deck := level + 0.16 * AQUEDUCT_SCALE
	var end_sy := clampf((deck - float(grounds[0])) / (0.15 * AQUEDUCT_SCALE), 0.6, 4.0)
	props.add("aqueduct_end", Transform3D(Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3(AQUEDUCT_SCALE, AQUEDUCT_SCALE * end_sy, AQUEDUCT_SCALE)),
		Vector3(end_p.x, float(grounds[0]), end_p.y)), Color(1, 1, 1, seed))
	_record_visual_occupancy(end_p, 0.22)
	for j in spans:
		var p := c + dir * (base_r + half_end + run * (j + 0.5))
		var gy: float = grounds[j + 1]
		var sy := clampf((deck - gy) / (0.14 * AQUEDUCT_SCALE), 0.5, 4.0)
		props.add("aqueduct_run", Transform3D(Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3(AQUEDUCT_SCALE, AQUEDUCT_SCALE * sy, AQUEDUCT_SCALE)),
			Vector3(p.x, gy, p.y)), Color(1, 1, 1, seed))
		_record_visual_occupancy(p, 0.18)
	aqueduct_sites.append({"p": end_p + dir * 0.6, "y": float(grounds[0])})

## Frontier wall segments (DEF-07): a straight run of wall with towers at its ends, out in the claim on the side facing the civilization each segment answers
## (the nearest settlement of that civilization), one run for each such civilization, as long as the number of segments.
func _frontier_walls(s: Dictionary, si: int, c: Vector2, h0: float, seed: float, base_r: float) -> void:
	var mask := int(s.get("facing", 0))
	var segments := w.iron_works(s, "frontier_wall_segment")
	if segments <= 0:
		return
	var civ_self := int(s.civ)
	for foe in 8:
		if (mask >> foe) & 1 == 0 and mask != 0:
			continue
		if mask == 0 and foe != 0:
			break
		# the direction of the nearest settlement of the faced civilization (or of any other civilization when the facing is not known)
		var best := 1e9
		var dir := Vector2.ZERO
		for other in w.settlements:
			var oc := int(other.civ)
			if oc == civ_self or (mask != 0 and oc != foe):
				continue
			var d: Vector2 = w.tile_center(int(other.tile)) - c
			if d.length() < best and d.length() > 0.1:
				best = d.length()
				dir = d.normalized()
		if dir == Vector2.ZERO:
			continue
		var mid := c + dir * (base_r + 1.35)
		var tangent := dir.rotated(PI * 0.5)
		var n := clampi(2 + segments * 2, 3, 9)
		var yaw := -atan2(tangent.y, tangent.x)
		var seg_len := ArtDefense.SEG * WALL_SCALE
		for k in n:
			var p := mid + tangent * ((k - (n - 1) * 0.5) * seg_len * 0.97)
			var tq := w.tile_at(p)
			if tq < 0 or not w.is_land(tq) or _river_dist(p) < 0.08:
				continue
			props.add("wall_seg", Transform3D(Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3(0.97, WALL_SCALE, WALL_SCALE)), Vector3(p.x, w.height_at(p), p.y)),
				Color(1, 1, 1, seed))
			_record_visual_occupancy(p, 0.14)
		for end_k: int in [0, n - 1]:
			var tp: Vector2 = mid + tangent * ((float(end_k) - (n - 1) * 0.5) * seg_len * 0.97)
			var ttq := w.tile_at(tp)
			if ttq >= 0 and w.is_land(ttq):
				props.add("wall_tower", Transform3D(Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3.ONE * WALL_SCALE), Vector3(tp.x, w.height_at(tp), tp.y)), Color(1, 1, 1, seed))
				_record_visual_occupancy(tp, 0.18)
		frontier_sites.append({"p": mid, "y": w.height_at(mid)})

## An Iron forge yard (MET-09) at the edge of the village, its front toward the hearth: the bloomery stack, anvil, charcoal and ore, and, when the forge is at
## work, a glowing furnace mouth with flame and smoke (the war rig). Returns how far from the hearth it reaches, 0 with no forge.
func _forge_yard(s: Dictionary, c: Vector2, h0: float, seed: float, rmax: float, placed: Array) -> float:
	var state := int(s.get("forge", 0))
	if state <= 0:
		return 0.0
	for k in 36:
		var a := seed * TAU + 1.3 + k * 2.39996
		var q := c + Vector2(cos(a), sin(a)) * (rmax + 0.2 + 0.03 * (k / 12))
		if not _ok_site(q, h0):
			continue
		var clear := true
		for pp in placed:
			if (pp as Vector2).distance_to(q) < 0.36:
				clear = false
				break
		if not clear:
			continue
		var yaw := atan2((c - q).x, (c - q).y)
		var y := w.height_at(q)
		props.add("forge_yard_hot" if state >= 2 else "forge_yard", _xf(q, y, yaw, FORGE_SCALE), Color(1, 1, 1, seed))
		_record_visual_occupancy(q, 0.34)
		placed.append(q)
		if state >= 2:
			var rot := rot_y(yaw)
			var chimney: Vector3 = rot * (Vector3(0, 0.185, -0.05) * FORGE_SCALE)
			var mouth: Vector3 = rot * (Vector3(0, 0.04, 0.014) * FORGE_SCALE)
			forge_sites.append({"chimney": Vector3(q.x + chimney.x, y + chimney.y, q.y + chimney.z),
				"mouth": Vector3(q.x + mouth.x, y + mouth.y, q.y + mouth.z), "seed": seed})
		return q.distance_to(c) + 0.26
	return 0.0

## Stocked trade goods: barrels (WOD-07), sawn planks (WOD-08) and shelves of blown glass (CER-07), each at its own spot at the edge.
## Returns how far they reach.
func _goods(s: Dictionary, c: Vector2, h0: float, seed: float, rmax: float, placed: Array, civ: int) -> float:
	if not w.iron_looks.size() > civ or civ < 0:
		return 0.0
	var extent := 0.0
	var specs := [[M7WorldData.IRON_BARRELS, "barrel_stack", 5.3, "barrelStock"], [M7WorldData.IRON_PLANKS, "plank_stack", 0.9, "plankStock"], [M7WorldData.IRON_GLASS, "glass_shelf", 2.9, "blownGlassStock"]]
	for sp in specs:
		if not w.has_iron_look(civ, int(sp[0])) or not bool(s.get(String(sp[3]), false)):
			continue
		var spot = _edge_spot(c, h0, seed, rmax, placed, float(sp[2]), 0.2)
		if spot == null:
			continue
		var q: Vector2 = spot
		props.add(String(sp[1]), _xf(q, w.height_at(q), atan2((c - q).x, (c - q).y), 1.35), Color(1, 1, 1, seed))
		placed.append(q)
		extent = maxf(extent, q.distance_to(c) + 0.1)
	return extent

## The pacts of the Iron Age on a civilization's greatest village: the overlord's long banner under a chain (a subject paying tribute, DIP-06), and a league
## standard (DIP-07), both at the edge.
func _pacts(si: int, c: Vector2, h0: float, seed: float, rmax: float, placed: Array, civ: int, flagship: Dictionary) -> float:
	if int(flagship.get(civ, -1)) != si:
		return 0.0
	var extent := 0.0
	var overlord := w.overlord_of(civ)
	if overlord >= 0:
		var spot = _edge_spot(c, h0, seed, rmax, placed, 4.4, 0.24)
		if spot != null:
			var q: Vector2 = spot
			var tint := M7MeshBuilder.lin(M7WorldData.civ_color(overlord), 0.5)
			props.add("vassal_banner", _xf(q, w.height_at(q), atan2((c - q).x, (c - q).y), 1.35), Color(tint.r, tint.g, tint.b, seed))
			placed.append(q)
			extent = q.distance_to(c) + 0.1
	if w.in_league(civ):
		var spot2 = _edge_spot(c, h0, seed, rmax, placed, 6.0, 0.24)
		if spot2 != null:
			var q2: Vector2 = spot2
			var tint2 := M7MeshBuilder.lin(M7WorldData.civ_color(civ), 0.5)
			props.add("league_standard", _xf(q2, w.height_at(q2), atan2((c - q2).x, (c - q2).y), 1.35), Color(tint2.r, tint2.g, tint2.b, seed))
			placed.append(q2)
			extent = maxf(extent, q2.distance_to(c) + 0.1)
	return extent

## A free spot at the village edge, clear of what is placed, for a small prop: tried round the edge from `phase`. `null` when there is none.
func _edge_spot(c: Vector2, h0: float, seed: float, rmax: float, placed: Array, phase: float, clear: float = 0.2) -> Variant:
	for k in 60:
		var a := seed * TAU + phase + k * 2.39996
		var q := c + Vector2(cos(a), sin(a)) * (rmax + 0.14 + 0.07 * (k / 12))
		if not _ok_site(q, h0):
			continue
		var free := true
		for pp in placed:
			if (pp as Vector2).distance_to(q) < clear:
				free = false
				break
		if free:
			_record_visual_occupancy(q, maxf(0.12, clear))
			return q
	return null

## The standards of a spreading faith (BEL-09): a cairn with a tall pennant in the faith's colour for each share of the town that follows it, 20, 45 and
## 70 per cent. In a town of the viewer's own it is the strongest foreign faith there; in a rival's town the viewer sees, the viewer's faith. Returns how far
## it reaches.
func _faith_standards(s: Dictionary, c: Vector2, h0: float, seed: float, rmax: float, placed: Array) -> float:
	var permille := 0
	var faith_civ := -1
	if int(s.get("faithForeign", 0)) > 0:
		permille = int(s.faithForeign)
		faith_civ = int(s.get("faithCiv", -1))
	elif int(s.get("faithOur", 0)) > 0:
		permille = int(s.faithOur)
		faith_civ = w.viewer_civ
	if faith_civ < 0 or permille < 200:
		return 0.0
	var count := 1 + (1 if permille >= 450 else 0) + (1 if permille >= 700 else 0)
	var spot = _edge_spot(c, h0, seed, rmax, placed, 2.2, 0.26)
	if spot == null:
		return 0.0
	var q: Vector2 = spot
	var tint := M7MeshBuilder.lin(M7WorldData.civ_color(faith_civ), 0.5)
	var face := atan2((c - q).x, (c - q).y)
	var across := Vector2(cos(face), -sin(face))
	for i in count:
		var p := q + across * ((i - (count - 1) * 0.5) * 0.09)
		props.add("faith_standard", _xf(p, w.height_at(p), face, 1.3), Color(tint.r, tint.g, tint.b, M7WorldData.hash01(i, 5, 94)))
	placed.append(q)
	return q.distance_to(c) + 0.12

## A province seat's standard (TER-08) and the banner of the feudal contract (GOV-09), in the owner's colour, at the village edge: for the viewer's own towns.
func _province_standards(s: Dictionary, si: int, c: Vector2, h0: float, seed: float, rmax: float, placed: Array, cc: Color) -> float:
	var extent := 0.0
	var seat := int(s.get("provinceSeat", -1))
	if seat >= 0 and seat == si:
		var spot = _edge_spot(c, h0, seed, rmax, placed, 0.7, 0.24)
		if spot != null:
			var q: Vector2 = spot
			props.add("province_standard", _xf(q, w.height_at(q), atan2((c - q).x, (c - q).y), 1.3), Color(cc.r, cc.g, cc.b, seed))
			placed.append(q)
			extent = q.distance_to(c) + 0.12
	if int(s.get("contract", 0)) > 0:
		var spot2 = _edge_spot(c, h0, seed, rmax, placed, 3.1, 0.22)
		if spot2 != null:
			var q2: Vector2 = spot2
			props.add("feudal_banner", _xf(q2, w.height_at(q2), atan2((c - q2).x, (c - q2).y), 1.3), Color(cc.r, cc.g, cc.b, seed))
			placed.append(q2)
			extent = maxf(extent, q2.distance_to(c) + 0.1)
	return extent

## A bow figure for the debug fills, by a stable hash of the civilization (the real figures follow the bows the settlements hold).
func _bow_mesh(civ: int) -> String:
	return "person_longbow" if M7WorldData.hash01(civ, 0, 113) < 0.5 else "person_crossbow"

## The firearm infantryman of a civilization's age: the rifleman with Rifles & Artillery (WAR-14), the musketeer with Pike & Musket Drill (WAR-13), else the early
## gunner with his linstock (WAR-12).
func _shot_mesh(civ: int) -> String:
	if civ >= 0 and w.has_iron_look(civ, M7WorldData.IRON_RIFLES):
		return "person_rifleman"
	if civ >= 0 and w.has_iron_look(civ, M7WorldData.IRON_MUSKETS):
		return "person_musketeer"
	return "person_gunner"

## What an armed figure of a settlement carries (docs/MVP/35 §3.1), one rule for walking people. `seed` is the person's own stable random number. Gunpowder (WAR-12)
## takes the top three in ten; then the person carries what the settlement's stock says: the sim's frame gives the share of its fighters holding a crossbow, a
## longbow and the war bow (docs/MVP/36), and a person's own roll against those shares, best first, picks theirs (the longbow figure also stands for the war bow of
## Archery Warfare). Otherwise iron arms (WAR-08) give the soldier, and last the spear.
func _arms_mesh(civ: int, seed: float, home: int) -> String:
	# the drilled levy (WAR-13, docs/MVP/39 section 6): a person's own roll against the share of the town's fighters who hold a musket makes them a musketeer in a
	# coat and cross-belts; the share is the stock the sim holds, so a town with no muskets draws none, and Faith & Fief (no muskets) is unchanged
	if civ >= 0 and w.has_iron_look(civ, M7WorldData.IRON_MUSKETS) and fposmod(seed * 5.17 + 0.61, 1.0) < float(w.musket_pct(home)) / 100.0:
		return "person_musketeer"
	if civ >= 0 and seed >= 0.7 and w.has_look(civ, M7WorldData.LOOK_GUNPOWDER):
		return _shot_mesh(civ)
	# a drilled army (docs/MVP/35 section 7): with rifles most armed people are riflemen; with pike and musket drill the band under the shot is pike
	if civ >= 0 and w.has_iron_look(civ, M7WorldData.IRON_RIFLES) and seed >= 0.35:
		return "person_rifleman"
	if civ >= 0 and w.has_iron_look(civ, M7WorldData.IRON_MUSKETS) and seed >= 0.45:
		return "person_pikeman"
	var roll := fposmod(seed * 7.31 + 0.37, 1.0)          # independent of the gunner's roll above
	var cb := float(w.bow_pct(home, 0)) / 100.0
	var lb := float(w.bow_pct(home, 1)) / 100.0
	var wb := float(w.bow_pct(home, 2)) / 100.0
	if roll < cb:
		return "person_crossbow"
	if roll < cb + lb + wb:
		return "person_longbow"
	if civ >= 0 and w.has_look(civ, M7WorldData.LOOK_IRON_ARMS):
		return "person_soldier"
	return "person_spear"

## A posted soldier's figure in slot `i` of six (the garrison ring or the drill ground), given the settlement's `bows` (crossbow, longbow, war bow percent): the last
## two slots are gunners with gunpowder, else bows if the town holds crossbows or longbows, else soldiers like the rest.
func garrison_mesh(civ: int, i: int, bows: Variant = null) -> String:
	if i < 4:
		return "person_soldier"
	if civ >= 0 and w.has_look(civ, M7WorldData.LOOK_GUNPOWDER):
		return _shot_mesh(civ)
	var cb := 0
	var lb := 0
	if M7WorldData.LOOKS_DEBUG:
		cb = w.bow_pct(0, 0)
		lb = w.bow_pct(0, 1)
	elif bows is Array or bows is PackedInt32Array:
		cb = int(bows[0])
		lb = int(bows[1])
	if cb + lb <= 0:
		return "person_soldier"
	return "person_crossbow" if cb >= lb else "person_longbow"

## The soldiers posted in a village of the viewer's own (WAR-07): up to six iron-armed soldiers drawn up in two ranks on a drill ground at the edge, facing the
## hearth. Returns how far it reaches, 0 with none.
func _drill(s: Dictionary, c: Vector2, h0: float, seed: float, rmax: float, placed: Array, civ: int) -> float:
	var count := mini(int(s.get("soldiers", 0)), 6)
	if count <= 0:
		return 0.0
	for k in 36:
		var a := seed * TAU + 4.1 + k * 2.39996
		var q := c + Vector2(cos(a), sin(a)) * (rmax + 0.16 + 0.03 * (k / 12))
		if not _ok_site(q, h0):
			continue
		var clear := true
		for pp in placed:
			if (pp as Vector2).distance_to(q) < 0.3:
				clear = false
				break
		if not clear:
			continue
		var face := atan2((c - q).x, (c - q).y)
		var across := Vector2(cos(face), -sin(face))    # to the soldiers' right
		var fwd := (c - q).normalized()
		for i in count:
			var rank := i / 3
			var file := i % 3 - 1
			var p := q + across * (file * 0.1) - fwd * (rank * 0.1)
			props.add(garrison_mesh(civ, i, s.get("bows")), _xf(p, w.height_at(p), face, 1.0), Color(float(civ) + 0.5 * 0.98, 0.0, 0.0, 0.0))
		placed.append(q)
		return q.distance_to(c) + 0.2
	return 0.0

## The siege laid on a town (WAR-09), from the sim's row: the way the engines stand (toward the besieger's host when known, else a way the seed picks),
## the wall's integrity, the engines and the besieger. Empty when the town is not besieged.
func _siege_info(s: Dictionary, c: Vector2, seed: float) -> Dictionary:
	var row := w.siege_of(int(s.get("index", -1)))
	if row.is_empty():
		return {}
	var angle := seed * TAU + PI
	var origin := int(row[4])
	if origin >= 0 and origin < w.width * w.height:
		var d := w.tile_center(origin) - c
		if d.length() > 0.01:
			angle = atan2(d.y, d.x)
	return {"angle": angle, "integrity": int(row[3]), "engines": int(row[1]), "civ": int(row[0])}

## The besieger's camp: up to four counterweighted engines in an arc outside the wall, facing it (their arms and shot are the war rig's), a stack of shot beside
## each, tents behind and the besieger's banner.
func _siege_camp(c: Vector2, seed: float, ring: float, siege: Dictionary, cc: Color) -> void:
	var angle: float = siege.angle
	var count := clampi(int(siege.engines), 1, 4)
	var civ := int(siege.civ)
	var tint := M7MeshBuilder.lin(M7WorldData.civ_color(civ), 0.5)
	for k in count:
		var spread := (k - (count - 1) * 0.5) * 0.3
		var dir := Vector2(cos(angle + spread), sin(angle + spread))
		var p := c + dir * (ring + 0.75)
		var tq := w.tile_at(p)
		if tq < 0 or not w.is_land(tq):
			continue
		var y := w.height_at(p)
		var yaw := atan2((c - p).x, (c - p).y)
		props.add("siege_base", Transform3D(Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3.ONE * 1.2), Vector3(p.x, y, p.y)), Color(1, 1, 1, 0.5))
		_record_visual_occupancy(p, 0.28)
		var impact := c + dir * ring
		siege_engines.append({"p": Vector3(p.x, y, p.y), "yaw": yaw, "target": Vector3(impact.x, w.height_at(impact) + 0.1, impact.y),
			"seed": M7WorldData.hash01(int(p.x * 100.0), int(p.y * 100.0), 81), "k": k})
		var side := Vector2(-dir.y, dir.x)
		for j in 3:
			var sp := p + side * (0.12 + 0.03 * j) - dir * 0.04 * j
			props.add("siege_stone", Transform3D(Basis.from_scale(Vector3.ONE * 1.2), Vector3(sp.x, w.height_at(sp) + 0.012, sp.y)), Color(1, 1, 1, 0.5))
			_record_visual_occupancy(sp, 0.08)
	# a besieger with gunpowder (WAR-12) also trains a cannon on the wall from the end of the line, with two gunners at its carriage
	if civ >= 0 and w.has_look(civ, M7WorldData.LOOK_GUNPOWDER):
		var ca := angle - ((count - 1) * 0.15 + 0.3)
		var cdir := Vector2(cos(ca), sin(ca))
		var cp := c + cdir * (ring + 0.75)
		var ctq := w.tile_at(cp)
		if ctq >= 0 and w.is_land(ctq):
			var cyaw := atan2((c - cp).x, (c - cp).y)
			# the cannon itself is the war rig's (it recoils when it fires); here is only where it stands and what it is aimed at
			var cimpact := c + cdir * ring
			var rifled := w.has_iron_look(civ, M7WorldData.IRON_RIFLES)      # Rifles & Artillery (WAR-14): a long rifled field gun instead of the old cannon
			siege_cannons.append({"p": Vector3(cp.x, w.height_at(cp), cp.y), "yaw": cyaw, "target": Vector3(cimpact.x, w.height_at(cimpact) + 0.1, cimpact.y),
				"seed": M7WorldData.hash01(int(cp.x * 100.0), int(cp.y * 100.0), 83),
				"mesh": "field_gun" if rifled else "cannon", "muzzle": Vector3(0.0, 0.05, 0.119) if rifled else Vector3(0.0, 0.046, 0.067)})
			_record_visual_occupancy(cp, 0.26)
			var cside := Vector2(-cdir.y, cdir.x)
			for gs in [-1.0, 1.0]:
				var gp: Vector2 = cp + cside * (0.17 * gs) - cdir * 0.06
				props.add(_shot_mesh(civ), _xf(gp, w.height_at(gp), cyaw, 1.0), Color(float(civ) + 0.5 * 0.98, 0.0, 0.0, 0.0))
	# the camp behind the engines
	for j in 4:
		var a2 := angle + (j - 1.5) * 0.28
		var tp := c + Vector2(cos(a2), sin(a2)) * (ring + 1.35)
		var ttq := w.tile_at(tp)
		if ttq < 0 or not w.is_land(ttq):
			continue
		props.add("hide_tent", _xf(tp, w.height_at(tp), -a2 + PI * 0.5, 1.2), Color(tint.r, tint.g, tint.b, M7WorldData.hash01(j, 3, 82)))
		_record_visual_occupancy(tp, 0.16)
	var bp := c + Vector2(cos(angle), sin(angle)) * (ring + 1.1)
	props.add("banner%d" % civ, _xf(bp, w.height_at(bp), -0.4, 1.3), Color(tint.r, tint.g, tint.b, seed))
	_record_visual_occupancy(bp, 0.16)

const WALL_RING := 0.26        # from the outermost house to the stone wall ring
const WALL_CLEAR := 0.45       # props that stood just outside the houses stand this much farther out behind a stone wall
const WALL_SCALE := 1.2        # the wall pieces are drawn larger than life, like the rest of the village
const CASTLE_GAP_WALLED := 0.66   # from the stone wall ring to the castle's middle
const CASTLE_GAP_OPEN := 0.78     # from the outermost house to the castle's middle when the village has no wall
const CASTLE_SCALE := 1.25

## The stone wall ring of a village (DEF-05): runs of curtain wall round it with towers at intervals, a gate facing a seed-chosen way,
## and, with a gatehouse (DEF-06), two roofed towers and a bridge room over the gate. A bigger settlement has a higher wall and more towers
## (`rings` is the sim's count: 1 village, 2 town, 3 city). Segments stop at water and at rivers, as the palisade does.
func _stone_walls(t: int, c: Vector2, seed: float, ring: float, rings: int, gatehouse: bool, gate_pref: float, siege: Dictionary = {}) -> Vector2:
	var n := int(ceil(TAU * ring / (ArtDefense.SEG * WALL_SCALE * 0.97)))
	var chord := 2.0 * ring * sin(PI / n) * 1.04
	var sy := 1.0 + 0.2 * (rings - 1)
	# the gate faces the preferred way unless that is water or a riverbank: then the nearest way (30 degrees at a time) that is not
	var gate_a := gate_pref
	for k in 12:
		var ga := gate_pref + TAU / 12.0 * (((k + 1) / 2) * (1 if k % 2 == 1 else -1))
		var gq := c + Vector2(cos(ga), sin(ga)) * ring
		var gt := w.tile_at(gq)
		if gt >= 0 and w.is_land(gt) and _river_dist(gq) >= 0.14:
			gate_a = ga
			break
	var tower_every := maxi(3, n / (6 + 2 * rings))
	# a siege (WAR-09) wears the wall down on the side the engines stand: the lower the integrity, the more runs are broken, then heaped
	var integrity := int(siege.get("integrity", 1000)) if not siege.is_empty() else 1000
	var broken := roundi((1.0 - integrity / 1000.0) * 7.0)
	var breach_i := roundi(fposmod(float(siege.get("angle", 0.0)) - gate_a, TAU) / TAU * n) % n if not siege.is_empty() else 0
	for i in n:
		var a := gate_a + TAU * i / n
		var q := c + Vector2(cos(a), sin(a)) * ring
		var tq := w.tile_at(q)
		var tang := a + PI * 0.5
		if i == 0:
			# the gate, in the middle of the first slot, its front toward the village
			var mesh_name := "wall_gatehouse" if gatehouse else "wall_gate"
			var gb := Basis(Vector3.UP, -tang) * Basis.from_scale(Vector3(WALL_SCALE, WALL_SCALE * sy, WALL_SCALE))
			props.add(mesh_name, Transform3D(gb, Vector3(q.x, w.height_at(q), q.y)), Color(1, 1, 1, seed))
			_record_visual_occupancy(q, 0.22)
			continue
		if tq < 0 or not w.is_land(tq) or _river_dist(q) < 0.08:
			continue
		var segb := Basis(Vector3.UP, -tang) * Basis.from_scale(Vector3(chord / ArtDefense.SEG, WALL_SCALE * sy, WALL_SCALE))
		var off_breach := mini(absi(i - breach_i), n - absi(i - breach_i))
		var seg_mesh := "wall_seg"
		if broken > 0 and off_breach * 2 <= broken:
			seg_mesh = "wall_rubble" if (integrity <= 150 and off_breach <= 1) else "wall_ruin"
		props.add(seg_mesh, Transform3D(segb, Vector3(q.x, w.height_at(q), q.y)), Color(1, 1, 1, seed))
		_record_visual_occupancy(q, 0.14)
		# a tower where this run meets the next (a tower beside a breach comes down with it)
		if i % tower_every == 0 and not (broken > 3 and off_breach <= 2):
			var ab := a + TAU * 0.5 / n
			var tp := c + Vector2(cos(ab), sin(ab)) * ring
			var ttq := w.tile_at(tp)
			if ttq >= 0 and w.is_land(ttq) and _river_dist(tp) >= 0.08:
				var tb := Basis(Vector3.UP, -(ab + PI * 0.5)) * Basis.from_scale(Vector3(WALL_SCALE, WALL_SCALE * (1.0 + 0.15 * (rings - 1)), WALL_SCALE))
				props.add("wall_tower", Transform3D(tb, Vector3(tp.x, w.height_at(tp), tp.y)), Color(1, 1, 1, seed))
				_record_visual_occupancy(tp, 0.18)
	return c + Vector2(cos(gate_a), sin(gate_a)) * ring

## The castle stage a settlement shows: 4 built, 1 to 3 while one is going up (a third of the labor each), 0 none.
func castle_stage(s: Dictionary) -> int:
	if w.iron_works(s, "castle") > 0:
		return 4
	var k := w.iron_work_ids.find("castle")
	if k >= 0 and int(s.get("ironBuildKind", -1)) == k:
		var pm := int(s.get("ironBuildPermille", 0))
		return 0 if pm <= 0 else 1 + mini(2, pm * 3 / 1000)
	return 0

## Ground a castle may stand on: dry land that is not a field, a mountain or a riverbank, within a modest climb of the village's own level.
func _castle_ground_ok(p: Vector2, h0: float) -> bool:
	var t := w.tile_at(p)
	if t < 0 or not w.is_land(t) or absf(w.heights[t] - h0) > 0.35:
		return false
	return w.plot_kind[t] < 0 and w.biome[t] < M7WorldData.Biome.MOUNTAIN and _river_dist(p) >= 0.11

## Where a castle stands: on the highest level, clear ground in a ring round the village (a castle holds ground), clear of what is placed.
func _castle_site(c: Vector2, h0: float, seed: float, radius: float, placed: Array, gate_at: Vector2) -> Variant:
	var half := Vector2(0.28, 0.27) * CASTLE_SCALE
	var best: Variant = null
	var best_score := -1e9
	for ring_k in 3:
		for k in 24:
			var a := seed * TAU + TAU * k / 24.0
			var p := c + Vector2(cos(a), sin(a)) * (radius + 0.12 * ring_k)
			if not _castle_ground_ok(p, h0):
				continue
			var yaw := atan2((c - p).x, (c - p).y)
			var y := w.height_at(p)
			var ok := true
			for lc in [Vector2(-half.x, -half.y), Vector2(half.x, -half.y), Vector2(half.x, half.y), Vector2(-half.x, half.y)]:
				var q3: Vector3 = rot_y(yaw) * Vector3(lc.x, 0, lc.y)
				var q := p + Vector2(q3.x, q3.z)
				if not _castle_ground_ok(q, h0):
					ok = false
					break
				y = minf(y, w.height_at(q))
			if not ok:
				continue
			for pp in placed:
				if (pp as Vector2).distance_to(p) < 0.4:
					ok = false
					break
			if ok and gate_at.distance_to(p) < 0.95:
				ok = false        # the way into the village stays clear
			if ok:
				# a ziggurat or temple keeps its ground
				for zs in ziggurat_sites:
					if (zs.p as Vector2).distance_to(p) < 0.85:
						ok = false
						break
				for cs in civic_sites:
					if (cs.p as Vector2).distance_to(p) < 0.7:
						ok = false
						break
			if ok:
				for tp in tree_points:
					if (tp as Vector2).distance_squared_to(p) < 0.12:
						ok = false
						break
			if not ok:
				continue
			var score := y * 4.0 - ring_k * 0.3 + M7WorldData.hash01(int(a * 100.0), ring_k, 77) * 0.05
			if score > best_score:
				best_score = score
				best = {"p": p, "y": y, "yaw": yaw}
		if best != null:
			break
	return best

## A castle (DEF-08), or the stages of one being raised, beside the village; the owner's banner flies from the keep and, when soldiers
## are posted, guards stand on its walls.
func _castle(s: Dictionary, t: int, c: Vector2, h0: float, seed: float, radius: float, placed: Array, cc: Color, gate_at: Vector2) -> void:
	var stage := castle_stage(s)
	if stage <= 0:
		return
	var site = _castle_site(c, h0, seed, radius, placed, gate_at)
	if site == null:
		return
	var p: Vector2 = site.p
	var yaw: float = site.yaw
	var basis := Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3.ONE * CASTLE_SCALE)
	props.add("castle_%d" % stage, Transform3D(basis, Vector3(p.x, site.y, p.y)), Color(cc.r, cc.g, cc.b, seed))
	_record_visual_occupancy(p, 0.48)
	placed.append(p)
	castle_sites.append({"p": p, "y": site.y, "yaw": yaw, "stage": stage, "civ": int(s.civ), "tile": t})
	var guards := mini(int(s.get("soldiers", 0)), 6) if stage == 4 else 0
	var civ := int(s.civ)
	for gi in guards:
		var ang := TAU * gi / 6.0 + 0.4
		var local := Vector3(cos(ang), 0.0, sin(ang)) * 0.15 * CASTLE_SCALE
		var gp: Vector3 = rot_y(yaw) * local
		var wp := p + Vector2(gp.x, gp.z)
		var gmesh := garrison_mesh(civ, gi, s.get("bows"))
		# the soldiers walk the wall; the bowmen and gunners stand facing outward over it
		var gface := yaw + ang + PI * 0.5 if gmesh == "person_soldier" else atan2(gp.x, gp.z)
		var gb := Basis(Vector3.UP, gface) * Basis.from_scale(Vector3.ONE * 1.1)
		props.add(gmesh, Transform3D(gb, Vector3(wp.x, site.y + 0.02 * CASTLE_SCALE, wp.y)), Color(float(civ) + 0.5 * 0.98, 0.0, 0.0, 0.0))

## A ring of palisade segments with a gate, outside the houses (and the thorn hedge if there is one).
func _decor_palisade(t: int, c: Vector2, seed: float, ring: float, tint: Color) -> void:
	var nseg := int(ceil(TAU * ring / 0.13))
	var gate := int(seed * nseg)
	for i in nseg:
		if i == gate or i == (gate + 1) % nseg:
			continue
		var a := TAU * (i + 0.5) / nseg
		var q := c + Vector2(cos(a), sin(a)) * ring * (1.0 + 0.05 * sin(a * 3.0 + seed * 7.0))
		var tq := w.tile_at(q)
		if tq < 0 or not w.is_land(tq) or _river_dist(q) < 0.08:
			continue
		var tang := a + PI * 0.5
		props.add("decor_palisade", _xf(q, w.height_at(q), -tang, 1.1), tint)

const HARBOR_SCALE := 1.15

## A harbor (SEA-07): a quay on the shore of the first water neighbour and two piers out over the water. True when
## it stands (a village on a river with no sea beside it has none).
func _harbor(s: Dictionary, t: int, c0: Vector2, seed: float, cc: Color, front_override: int = -1) -> bool:
	var directions := 1 if front_override >= 0 else 6
	for i in directions:
		var direction := front_override if front_override >= 0 else (i + int(seed * 6.0)) % 6
		var nb: int = w.neighbour(t, direction)
		if nb >= 0 and w.is_water(nb):
			var dir: Vector2 = (w.tile_center(nb) - c0).normalized()
			var at := c0 + dir * 0.5
			var yaw := atan2(-dir.x, -dir.y)
			props.add("harbor", Transform3D(Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3.ONE * HARBOR_SCALE), Vector3(at.x, 0.0, at.y)),
				Color(cc.r, cc.g, cc.b, seed))
			_record_visual_occupancy(at, 0.42)
			harbor_sites.append({"p": at, "y": 0.0})
			# a war galley (SEA-09) lies between the piers off the end of the quay; a blockade (a rival's galleys) holds the harbor mouth
			var tangent := dir.rotated(PI * 0.5)
			var tint := M7MeshBuilder.lin(cc, 0.5)
			if w.iron_works(s, "galley") > 0:
				var gp := c0 + dir * 1.18
				props.add("galley", Transform3D(Basis(Vector3.UP, atan2(tangent.x, tangent.y) + PI * 0.0) * Basis.from_scale(Vector3.ONE * 1.1), Vector3(gp.x, -0.02, gp.y)),
					Color(cc.r, cc.g, cc.b, seed))
			if w.discovery_active and w.iron_works(s, "galleon") > 0:
				# SEA-13 (docs/MVP/39 §7.1): the galleon lies at the quay beyond the galley, the biggest ship on the map (art_disc_sea.gd; the mesh builds on first use)
				kit.ensure_discovery()
				var gnp := c0 + dir * 1.5 + tangent * 0.34
				props.add("galleon", Transform3D(Basis(Vector3.UP, atan2(tangent.x, tangent.y)) * Basis.from_scale(Vector3.ONE * 1.0), Vector3(gnp.x, -0.02, gnp.y)),
					Color(cc.r, cc.g, cc.b, seed))
				# a galleon that cannot sail wears the caution mark: no harbor or no crew of supplied soldiers (docs/MVP/39 §8.1)
				var galleon_state := int(M7WorldData.disc_work(w.discovery_settlement(s).get("works", PackedByteArray()), 7).state)
				if galleon_state == 4:
					props.add("mark_blocked", _xf(gnp, 0.58, 0.0, 2.2), Color(1.0, 1.0, 1.0, 0.5))
				elif galleon_state == 1:
					# a crewed galleon lies on station at its home harbor: its crew is out of the defense pool (docs/MVP/39 §7.1, A-17)
					props.add("mark_anchor", _xf(gnp, 0.58, 0.0, 2.2), Color(1.0, 1.0, 1.0, 0.5))
			if w.discovery_active:
				var disc_h := w.discovery_settlement(s)
				# HNT-12 (docs/MVP/39 §5, §7.1): a town that sends a fleet to sea has a lugger at its quay and a bank out on the water where the fleet fishes; WAY-10: a navigator
				# stands on the quay while the realm holds a chronometer. Each is drawn only where the sim holds it (the frame's fleet flag, the realm's chronometer).
				if bool(disc_h.get("fleet", false)):
					kit.ensure_discovery()
					var lp := c0 + dir * 1.5 - tangent * 0.34
					props.add("lugger", Transform3D(Basis(Vector3.UP, atan2(tangent.x, tangent.y)) * Basis.from_scale(Vector3.ONE * 1.0), Vector3(lp.x, -0.02, lp.y)),
						Color(cc.r, cc.g, cc.b, seed))
					var bp2 := c0 + dir * 2.7 + tangent * 0.1
					var bt2 := w.tile_at(bp2)
					if bt2 >= 0 and w.is_water(bt2):
						props.add("fishing_bank", Transform3D(Basis(Vector3.UP, seed * TAU), Vector3(bp2.x, -0.015, bp2.y)), Color(cc.r, cc.g, cc.b, seed))
				if w.disc_chronometer and w.discovery_active:
					kit.ensure_discovery()
					var np := c0 + dir * 0.7 + tangent * 0.13
					props.add("person_navigator", Transform3D(Basis(Vector3.UP, atan2(dir.x, dir.y)), Vector3(np.x, 0.02, np.y)), Color(float(int(s.civ)) + 0.5 * 0.98, 0.0, 0.0, 0.0))
				# the goods the town really holds that sail: crates on the quay beside the navigator (docs/MVP/39 §7.4), only for a stock above zero
				if w.discovery_active:
					var quay_cargo := int(w.discovery_settlement(s).get("cargo", 0))
					var qk := 0
					for qc in [[M7WorldData.CARGO_INSTRUMENTS, "cargo_instruments"], [M7WorldData.CARGO_SUGAR, "cargo_sugar"], [M7WorldData.CARGO_COD, "cargo_cod"]]:
						if (quay_cargo & int(qc[0])) == 0:
							continue
						kit.ensure_discovery()
						var qp := c0 + dir * 0.82 + tangent * (-0.2 + 0.14 * qk)
						props.add(String(qc[1]), Transform3D(Basis(Vector3.UP, atan2(dir.x, dir.y) + 0.4 * qk).scaled(Vector3.ONE * 1.5), Vector3(qp.x, 0.02, qp.y)), Color(cc.r, cc.g, cc.b, seed))
						qk += 1
			if w.industry_active:
				# the Industry age's harbor works (docs/MVP/46 §7): the ironclad lies out beyond the galleon's berth, the coaling station, the cable station and the coastal battery
				# stand on the shore beside the quay; each only where the sim holds it and only on ground that is land (or, for the ship, water)
				kit.ensure_industry()
				var face := atan2(dir.x, dir.y)
				if w.iron_works(s, "ironclad") > 0:
					var ip2 := c0 + dir * 1.95
					var it2 := w.tile_at(ip2)
					if it2 >= 0 and w.is_water(it2):
						props.add("ironclad", Transform3D(Basis(Vector3.UP, atan2(tangent.x, tangent.y)) * Basis.from_scale(Vector3.ONE * 1.0), Vector3(ip2.x, -0.02, ip2.y)),
							Color(cc.r, cc.g, cc.b, seed))
				for shore in [["coaling_station", 0.62, 0.62, 1.0], ["cable_station", 0.5, -0.66, 1.0], ["coastal_battery", 0.34, 0.95, 1.0]]:
					if w.iron_works(s, String(shore[0])) <= 0:
						continue
					var sp := c0 + dir * float(shore[1]) + tangent * float(shore[2])
					var st2 := w.tile_at(sp)
					if st2 >= 0 and w.is_land(st2):
						props.add(String(shore[0]), Transform3D(Basis(Vector3.UP, face) * Basis.from_scale(Vector3.ONE * float(shore[3])), Vector3(sp.x, maxf(w.height_at(sp), 0.0), sp.y)),
							Color(cc.r, cc.g, cc.b, seed))
						_record_visual_occupancy(sp, 0.3)
			if w.modern_active and w.iron_works(s, "aquaculture_farm") > 0:
				# HNT-14 pens occupy shallow water beside the harbor; the fish_pens mesh was built in the merged Modern art pass.
				kit.ensure_modern()
				var pen_pos := c0 + dir * 2.55 + tangent * 0.1
				var pen_tile := w.tile_at(pen_pos)
				if pen_tile >= 0 and w.is_water(pen_tile):
					var pen_yaw := atan2(tangent.x, tangent.y)
					props.add("fish_pens", Transform3D(Basis(Vector3.UP, pen_yaw).scaled(Vector3.ONE * 0.85), Vector3(pen_pos.x, -0.015, pen_pos.y)),
						Color(cc.r, cc.g, cc.b, seed))
			var enemy := w.blockaders_of(int(s.get("index", -1)))
			for k in enemy.size():
				var civ_b := int(enemy[k])
				var et := M7MeshBuilder.lin(M7WorldData.civ_color(civ_b), 0.5)
				for j in 2:
					var bp := c0 + dir * 2.2 + tangent * (j - 0.5) * 0.7
					var bt := w.tile_at(bp)
					if bt >= 0 and w.is_water(bt):
						props.add("galley", Transform3D(Basis(Vector3.UP, atan2(tangent.x, tangent.y) + PI * 0.15 * (1.0 if j == 0 else -1.0)) * Basis.from_scale(Vector3.ONE * 1.1),
							Vector3(bp.x, -0.02, bp.y)), Color(et.r, et.g, et.b, 0.5))
			return true
	return false

## TRN-10 (docs/MVP/39 §5): a paved road of a realm that holds turnpikes carries a toll gate with its toll house where it leaves the town's built-up ground (two tiles out
## from the town), and one stage coach that shuttles along it between the capital's edge and the gate (the discovery rig moves it). Only a road the sim says is paved (the road
## list is the sim's), of a civilization whose look bit says it holds TRN-10, and only tiles in sight: a road the viewer cannot see in full gets a gate but no coach.
func _turnpikes() -> void:
	if not w.discovery_active:
		return
	for ri in range(0, w.road_meta.size(), 4):
		var row := w.road_meta[ri]
		if row < 0 or row >= w.settlements.size():
			continue
		var sd: Dictionary = w.settlements[row]
		var civ := int(sd.get("civ", -1))
		if bool(sd.get("remembered", false)) or not w.has_iron_look(civ, M7WorldData.IRON_TURNPIKE):
			continue
		var start := w.road_meta[ri + 1]
		var length := w.road_meta[ri + 2]
		if length < 6:
			continue    # a road this short is all town
		# the whole road must be in sight (-1 is a tile of someone else's road the viewer cannot see); the list runs from the capital to the town
		var run := PackedInt32Array()
		for j in length:
			run.append(w.road_tiles[start + j])
		if run.has(-1):
			continue
		# the road's own centre line, the one the ribbon is laid along (trail_builder.gd), so the gate and the coach stand on the paving and not beside it
		var line := M7TrailBuilder._smooth(w, run)
		var total := M7TrailBuilder._length(line)
		var gate_at := total - 2.0         # two tiles out from the town
		if gate_at < 2.2:
			continue
		var gate := _along_line(line, gate_at)
		var gp: Vector2 = gate[0]
		var gd: Vector2 = gate[1]
		if not w.is_land(w.tile_at(gp)):
			continue
		kit.ensure_discovery()
		props.add("toll_gate", Transform3D(Basis(Vector3.UP, atan2(-gd.y, gd.x)) * Basis.from_scale(Vector3.ONE * 1.6), Vector3(gp.x, maxf(w.height_at(gp), 0.0) - 0.006, gp.y)), Color(1, 1, 1, 0.5))   # sunk a hair: the mesh's own paving stub then lies under the real road, which is wider and curves
		_record_visual_occupancy(gp, 0.2)
		turnpike_sites.append({"p": gp, "y": w.height_at(gp)})
		# the coach shuttles between a point just outside the capital's built-up ground and the gate
		var pts: Array = []
		var d := 1.6
		while d < gate_at - 0.1:
			var at: Array = _along_line(line, d)
			var c2: Vector2 = at[0]
			pts.append(Vector3(c2.x, maxf(w.height_at(c2), 0.0) + 0.02, c2.y))
			d += 0.25
		if pts.size() >= 2:
			var cc := M7MeshBuilder.lin(M7WorldData.civ_color(civ), 0.5)
			disc_works.append({"kind": "coach", "path": pts, "state": "work", "seed": "coach%d" % row, "pos": pts[0], "civ": civ, "tint": Color(cc.r, cc.g, cc.b, 0.5)})

## The Industry age's lines (docs/MVP/46 §6): for each own town the sim links by railway, a track along its road's centre line (or the straight hex line to the capital when
## it has no paved road), with a locomotive and wagons the rig shuttles (running), parked (standing) or halted short of a cut; the telegraph's poles beside it; and the gas
## lamps along the last stretch into a lit town. The line starts outside the capital's built-up ground and stops short of the town's own, as the road does.
func _industry_lines() -> void:
	if not w.industry_active:
		return
	if w.modern_active:
		_modern_power_lines()
		_modern_transport_routes()
	var done := {}
	for si in w.settlements.size():
		var sd: Dictionary = w.settlements[si]
		var ind := w.industry_settlement(sd)
		if ind.is_empty() or bool(sd.get("remembered", false)):
			continue
		var rail := int(ind.get("rail", 0))
		var wire := int(ind.get("telegraph", 0))
		var lit := int(ind.get("lit", 0))
		if rail == 0 and wire == 0 and lit == 0:
			continue
		if done.has(si):
			continue
		done[si] = true
		# the line: the paved road's own centre line when the town has one in full sight, otherwise the straight run from the capital's tile
		var line := PackedVector2Array()
		for rr in range(0, w.road_meta.size(), 4):
			if w.road_meta[rr] != si:
				continue
			var run := PackedInt32Array()
			for j in w.road_meta[rr + 2]:
				run.append(w.road_tiles[w.road_meta[rr + 1] + j])
			if not run.has(-1) and run.size() >= 2:
				line = M7TrailBuilder._smooth(w, run)
			break
		if line.size() < 2 and w.disc_capital_tile >= 0 and int(sd.get("tile", -1)) >= 0 and int(sd.get("tile", -1)) != w.disc_capital_tile:
			line = PackedVector2Array([w.tile_center(w.disc_capital_tile), w.tile_center(int(sd.get("tile", -1)))])
		if line.size() < 2:
			continue
		var total := M7TrailBuilder._length(line)
		if total < 3.0:
			continue
		kit.ensure_industry()
		var civ := int(sd.get("civ", -1))
		var cc := M7MeshBuilder.lin(M7WorldData.civ_color(civ), 0.5)
		var tint := Color(cc.r, cc.g, cc.b, 0.5)
		var d0 := 1.4
		var d1 := total - 1.0
		if rail > 0 and d1 - d0 > 1.0:
			var mid := (d0 + d1) * 0.5
			var d := d0
			while d <= d1:
				if rail == 3 and absf(d - mid) < 0.5:
					d += RAIL_STEP
					continue
				var at: Array = _along_line(line, d)
				var p: Vector2 = at[0]
				var dir: Vector2 = at[1]
				if w.is_land(w.tile_at(p)):
					props.add("rail_seg", Transform3D(Basis(Vector3.UP, atan2(dir.x, dir.y)), Vector3(p.x, maxf(w.height_at(p), 0.0) + 0.002, p.y)), tint)
				d += RAIL_STEP
			if rail == 3:
				var cm: Array = _along_line(line, mid)
				var cp: Vector2 = cm[0]
				var cd: Vector2 = cm[1]
				props.add("rail_cut", Transform3D(Basis(Vector3.UP, atan2(cd.x, cd.y)), Vector3(cp.x, maxf(w.height_at(cp), 0.0) + 0.002, cp.y)), tint)
			var pts: Array = []
			var dd := d0
			while dd <= d1:
				var at2: Array = _along_line(line, dd)
				var q: Vector2 = at2[0]
				pts.append(Vector3(q.x, maxf(w.height_at(q), 0.0) + 0.012, q.y))
				dd += 0.25
			if pts.size() >= 3:
				var state := "work" if rail == 2 else "idle"
				var rest := _polyline_length(pts)
				if rail == 3:
					rest = maxf(0.0, rest * 0.5 - 0.75)   # halted before the cut, on the capital's side... the path runs capital to town, so the cut lies at half way
				disc_works.append({"kind": "train", "path": pts, "state": state, "rest": rest, "seed": "train%d" % si, "pos": pts[0], "yaw": 0.0, "scale": 1.0})
		if wire > 0:
			var k := 0
			var pd := d0 - 0.2
			while pd < d1 + 0.2:
				var pa: Array = _along_line(line, pd)
				var pn: Array = _along_line(line, pd + SPAN_STEP)
				var pp: Vector2 = pa[0]
				var pdir: Vector2 = pa[1]
				var nxt: Vector2 = pn[0]
				var side := Vector2(-pdir.y, pdir.x) * 0.1
				var here := pp + side
				var there := nxt + (Vector2(-pn[1].y, pn[1].x) as Vector2) * 0.1
				var span := there - here
				if w.is_land(w.tile_at(here)) and span.length() > 0.2:
					props.add("tel_span", Transform3D(Basis(Vector3.UP, atan2(span.x, span.y)) * Basis.from_scale(Vector3(1.0, 1.0, span.length() / SPAN_STEP)), Vector3(here.x, maxf(w.height_at(here), 0.0), here.y)), Color(1, 1, 1, 0.5))
				pd += SPAN_STEP
				k += 1
		if lit > 0:
			# gas lamps on both sides of the road for the last two tiles into the town
			var ld := maxf(d1 - 2.0, d0)
			while ld < d1 + 0.5:
				var la: Array = _along_line(line, ld)
				var lp: Vector2 = la[0]
				var ldir: Vector2 = la[1]
				for sgn in [-1.0, 1.0]:
					var off := Vector2(-ldir.y, ldir.x) * (0.13 * float(sgn))
					var q2 := lp + off
					if w.is_land(w.tile_at(q2)):
						props.add("gas_lamp", Transform3D(Basis(Vector3.UP, atan2(ldir.x, ldir.y) + (PI * 0.5 if sgn > 0 else -PI * 0.5)), Vector3(q2.x, maxf(w.height_at(q2), 0.0), q2.y)), Color(1, 1, 1, 0.5))
				ld += 0.4

## E8 power lines follow the live capital-linked grid structures. The Industry telegraph-span mesh is reused at greater scale and lifted slightly above the older wire.
func _modern_power_lines() -> void:
	var capitals := {}
	for s in w.settlements:
		if bool(s.get("capital", false)) and not bool(s.get("remembered", false)):
			capitals[int(s.get("civ", -1))] = int(s.get("tile", -1))
	for s in w.settlements:
		if bool(s.get("remembered", false)) or int(s.get("civ", -1)) != w.viewer_civ or w.iron_works(s, "grid_line") <= 0:
			continue
		var civ := int(s.get("civ", -1))
		var capital_tile := int(capitals.get(civ, -1))
		var town_tile := int(s.get("tile", -1))
		if capital_tile < 0 or town_tile < 0 or capital_tile == town_tile:
			continue
		var line := PackedVector2Array([w.tile_center(capital_tile), w.tile_center(town_tile)])
		var total := M7TrailBuilder._length(line)
		if total < 3.0:
			continue
		kit.ensure_modern()
		var grid := w.modern_settlement(s)
		var tint := Color(0.58, 0.91, 1.0, 0.82 if int(grid.get("grid", 0)) > 0 else 0.44)
		var d := 1.4
		var end := total - 1.0
		var powered := int(grid.get("grid", 0)) > 0
		var cut_tile := int(grid.get("cut_tile", -1))
		var cut_distance := -1.0
		if cut_tile >= 0 and cut_tile < w.width * w.height:
			var line_start := w.tile_center(capital_tile)
			var line_direction := (w.tile_center(town_tile) - line_start).normalized()
			cut_distance = clampf((w.tile_center(cut_tile) - line_start).dot(line_direction), 0.0, total)
		var pulse_path: Array = []
		while d < end:
			var here_at: Array = _along_line(line, d)
			var next_at: Array = _along_line(line, minf(d + SPAN_STEP, end))
			var direction: Vector2 = here_at[1]
			var next_direction: Vector2 = next_at[1]
			var here: Vector2 = here_at[0] + Vector2(-direction.y, direction.x) * 0.22
			var there: Vector2 = next_at[0] + Vector2(-next_direction.y, next_direction.x) * 0.22
			var span := there - here
			var crosses_cut := cut_distance >= 0.0 and d < cut_distance + 0.42 and d + SPAN_STEP > cut_distance - 0.42
			if not crosses_cut and w.is_land(w.tile_at(here)) and span.length() > 0.2:
				var xf := Transform3D(Basis(Vector3.UP, atan2(span.x, span.y)) * Basis.from_scale(Vector3(1.0, 1.0, span.length() / SPAN_STEP)), Vector3(here.x, maxf(w.height_at(here), 0.0) + 0.035, here.y))
				props.add("pylon_span", xf, tint)
				if powered and (cut_distance < 0.0 or d < cut_distance - 0.42):
					pulse_path.append(Vector3(here.x, maxf(w.height_at(here), 0.0) + 0.035, here.y))
			d += SPAN_STEP
		if cut_distance >= 0.0:
			kit.ensure_industry()
			var cut_at: Array = _along_line(line, cut_distance)
			var cut_point: Vector2 = cut_at[0]
			var cut_direction: Vector2 = cut_at[1]
			var cut_basis := Basis(Vector3.UP, atan2(cut_direction.x, cut_direction.y)) * Basis.from_scale(Vector3(2.4, 2.4, 2.4))
			props.add("rail_cut", Transform3D(cut_basis, Vector3(cut_point.x, maxf(w.height_at(cut_point), 0.0) + 0.12, cut_point.y)), Color.WHITE)
		if powered and pulse_path.size() >= 2:
			var last_at: Array = _along_line(line, end)
			var last_p: Vector2 = last_at[0] + Vector2(-last_at[1].y, last_at[1].x) * 0.22
			pulse_path.append(Vector3(last_p.x, maxf(w.height_at(last_p), 0.0) + 0.035, last_p.y))
			modern_works.append({"kind": "grid_pulse", "path": pulse_path, "state": "work", "seed": "grid%d" % town_tile})

## E8 highways and aircraft use only connected/operational links supplied for the viewer by ModernFrame.
func _modern_transport_routes() -> void:
	if w.viewer_civ < 0:
		return
	kit.ensure_modern()
	_modern_front_lines()
	var tint := M7MeshBuilder.lin(M7WorldData.civ_color(w.viewer_civ), 0.5)
	for ri in range(0, w.modern_highway_routes.size(), 2):
		var from_tile := int(w.modern_highway_routes[ri])
		var to_tile := int(w.modern_highway_routes[ri + 1])
		var tiles := _modern_land_path(from_tile, to_tile)
		if tiles.size() < 2:
			continue
		var line := PackedVector2Array()
		for tile in tiles:
			line.append(w.tile_center(int(tile)))
		var total := M7TrailBuilder._length(line)
		if total < 1.0:
			continue
		var start := minf(1.0, total * 0.2)
		var finish := maxf(start, total - minf(1.0, total * 0.2))
		if finish - start < 0.2:
			start = 0.0
			finish = total
		var route: Array = []
		var distance := start
		while distance < finish:
			var at: Array = _along_line(line, distance)
			var p: Vector2 = at[0]
			var y := maxf(w.height_at(p), 0.0)
			route.append(Vector3(p.x, y, p.y))
			var direction: Vector2 = at[1]
			props.add("highway_seg", Transform3D(Basis(Vector3.UP, atan2(direction.x, direction.y)), Vector3(p.x, y, p.y)), tint)
			distance += 0.2
		var end_at: Array = _along_line(line, finish)
		var end_p: Vector2 = end_at[0]
		route.append(Vector3(end_p.x, maxf(w.height_at(end_p), 0.0), end_p.y))
		var vehicles := int(w.modern_highway_traffic[ri / 2]) if ri / 2 < w.modern_highway_traffic.size() else 0
		if route.size() >= 2 and vehicles > 0:
			var cars := int(ceil(float(vehicles) * 5.0 / 7.0))
			var trucks := maxi(0, vehicles - cars)
			if vehicles >= 2 and trucks == 0:
				cars -= 1
				trucks = 1
			modern_works.append({"kind": "traffic", "path": route, "state": "work", "cars": cars, "trucks": trucks,
				"tint": Color(tint.r, tint.g, tint.b, 0.5), "seed": "highway%d_%d" % [from_tile, to_tile], "pos": route[0]})
	for ri in range(0, w.modern_air_routes.size(), 2):
		var from_air := int(w.modern_air_routes[ri])
		var to_air := int(w.modern_air_routes[ri + 1])
		if from_air < 0 or to_air < 0 or from_air >= w.width * w.height or to_air >= w.width * w.height:
			continue
		var a := w.tile_center(from_air)
		var b := w.tile_center(to_air)
		var path: Array = [Vector3(a.x, maxf(w.height_at(a), 0.0), a.y), Vector3(b.x, maxf(w.height_at(b), 0.0), b.y)]
		modern_works.append({"kind": "air", "path": path, "state": "work", "planes": 1,
			"tint": Color(tint.r, tint.g, tint.b, 0.5), "seed": "air%d_%d" % [from_air, to_air], "pos": path[0]})

## Renders only the currently visible DEF-12 front edges supplied by the simulation frame.
func _modern_front_lines() -> void:
	var tile_count := w.width * w.height
	for edge_index in range(0, w.modern_front_edges.size(), 2):
		var tile_a := int(w.modern_front_edges[edge_index])
		var tile_b := int(w.modern_front_edges[edge_index + 1])
		if tile_a < 0 or tile_b < 0 or tile_a >= tile_count or tile_b >= tile_count:
			continue
		if tile_a >= w.visibility.size() or tile_b >= w.visibility.size() or w.visibility[tile_a] == 0 or w.visibility[tile_b] == 0:
			continue
		var side := -1
		for candidate in 6:
			if w.neighbour(tile_a, candidate) == tile_b:
				side = candidate
				break
		if side < 0:
			continue
		var centre := w.tile_center(tile_a)
		var p0 := centre + M7WorldData.corner(side) * M7WorldData.R
		var p1 := centre + M7WorldData.corner((side + 1) % 6) * M7WorldData.R
		var edge := p1 - p0
		var edge_length := edge.length()
		if edge_length <= 0.01:
			continue
		var segment_count := maxi(1, int(ceil(edge_length / 0.2)))
		var segment_scale := edge_length / (segment_count * 0.2)
		var yaw := atan2(edge.x, edge.y)
		for segment in segment_count:
			var p := p0.lerp(p1, (float(segment) + 0.5) / segment_count)
			var y := maxf(w.height_at(p), 0.0) + 0.012
			var basis := Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3(1.0, 1.0, segment_scale))
			props.add("trench_seg", Transform3D(basis, Vector3(p.x, y, p.y)), Color.WHITE)

## Stable shortest land path used to lay a connected Modern highway from its frame-provided endpoints.
func _modern_land_path(start_tile: int, goal_tile: int) -> PackedInt32Array:
	var path := PackedInt32Array()
	var tile_count := w.width * w.height
	if start_tile < 0 or goal_tile < 0 or start_tile >= tile_count or goal_tile >= tile_count:
		return path
	if not w.is_land(start_tile) or not w.is_land(goal_tile) or w.visibility[start_tile] == 0 or w.visibility[goal_tile] == 0:
		return path
	var previous := PackedInt32Array()
	previous.resize(tile_count)
	previous.fill(-2)
	previous[start_tile] = -1
	var queue := PackedInt32Array([start_tile])
	var head := 0
	while head < queue.size() and previous[goal_tile] == -2:
		var current := int(queue[head])
		head += 1
		for neighbor_value in w.neighbours(current):
			var neighbor := int(neighbor_value)
			if neighbor < 0 or previous[neighbor] != -2 or not w.is_land(neighbor) or w.visibility[neighbor] == 0:
				continue
			previous[neighbor] = current
			queue.append(neighbor)
	if previous[goal_tile] == -2:
		return path
	var reversed := PackedInt32Array()
	var tile := goal_tile
	while tile >= 0:
		reversed.append(tile)
		tile = previous[tile]
	for i in range(reversed.size() - 1, -1, -1):
		path.append(reversed[i])
	return path

## Length of a polyline of 3D points.
static func _polyline_length(pts: Array) -> float:
	var n := 0.0
	for i in pts.size() - 1:
		n += (pts[i + 1] as Vector3).distance_to(pts[i] as Vector3)
	return n

## The point `distance` along a polyline and the unit direction of the line there.
static func _along_line(line: PackedVector2Array, distance: float) -> Array:
	var left := distance
	for i in line.size() - 1:
		var seg := line[i].distance_to(line[i + 1])
		if left <= seg or i == line.size() - 2:
			var t := clampf(left / maxf(seg, 0.0001), 0.0, 1.0)
			return [line[i].lerp(line[i + 1], t), (line[i + 1] - line[i]).normalized()]
		left -= seg
	return [line[0], Vector2.RIGHT]

## The stone bridges (TRN-08) where a bridged paved road crosses a river: one per run of river tiles on a road, over the nearest river reach,
## turned to cross the river squarely.
func _bridges() -> void:
	var done := {}
	for ri in range(0, w.road_meta.size(), 4):
		if w.road_meta[ri + 3] == 0:
			continue
		var start := w.road_meta[ri + 1]
		var length := w.road_meta[ri + 2]
		var j := 1
		while j < length - 1:
			var t := w.road_tiles[start + j]
			if t < 0 or (w.flags[t] & M7WorldData.FLAG_RIVER) == 0:
				j += 1
				continue
			var j0 := j
			while j < length - 1 and w.road_tiles[start + j] >= 0 and (w.flags[w.road_tiles[start + j]] & M7WorldData.FLAG_RIVER) != 0:
				j += 1
			var jm := (j0 + j - 1) / 2
			var tm := w.road_tiles[start + jm]
			var tp := w.road_tiles[start + jm - 1]
			var tn := w.road_tiles[start + jm + 1]
			if tm < 0 or tp < 0 or tn < 0 or done.has(tm):
				continue
			done[tm] = true
			var d: Vector2 = (w.tile_center(tn) - w.tile_center(tp)).normalized()
			var p := w.tile_center(tm)
			var river := _river_near(p)
			if float(river[0]) > 0.6:
				continue
			p = river[1]
			var rdir: Vector2 = river[2]
			if rdir != Vector2.ZERO and absf(d.cross(rdir)) < 0.7:
				var perp := rdir.rotated(PI * 0.5)
				d = perp if perp.dot(d) >= 0.0 else -perp
			var yaw := atan2(-d.y, d.x)
			var y := maxf(w.height_at(p), 0.0)
			props.add("bridge", Transform3D(Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3.ONE * 1.0), Vector3(p.x, y, p.y)), Color(1, 1, 1, 0.5))
			_record_visual_occupancy(p, 0.2)
			bridge_sites.append({"p": p, "y": y})


func _camps() -> void:
	# markers (TER-03): the sim raises one at each seasonal camp of a settlement, up to its count; a settlement's camps are taken in the frame's order
	var marker_budget := {}
	for s in w.settlements:
		if not bool(s.get("remembered")):
			marker_budget[int(s.get("index", -1))] = mini(_built(s.structures, M7WorldData.Kind.MARKER), MARKERS_SHOWN)
	for ci in w.camps.size():
		var cp: Array = w.camps[ci]
		var t := int(cp[0])
		var civ := int(cp[1])
		if not w.is_land(t):
			continue
		var c := w.tile_center(t) + Vector2(0.12, 0.05)
		var h: float = w.heights[t]
		var cc := M7MeshBuilder.lin(M7WorldData.civ_color(civ), 0.5)
		var seed := float(t % 113) / 113.0
		villages.append(Vector3(c.x + 0.05, c.y + 0.05, 0.12))
		props.add("camp", _xf(c, h, seed * TAU, 1.0), Color(cc.r, cc.g, cc.b, seed))
		props.add("camp", _xf(c + Vector2(0.1, 0.06), h, seed * TAU + 2.0, 0.85), Color(cc.r, cc.g, cc.b, seed))
		props.add("hearth", _xf(c + Vector2(0.03, 0.12), h, seed, 0.7), Color(1, 1, 1, seed))
		if _camp_fire_lit(ci):
			props.add("flame", _xf(c + Vector2(0.03, 0.12), h + 0.003, seed, 0.6), Color(1, 1, 1, seed))
		props.add("banner_small%d" % civ, _xf(c + Vector2(-0.07, -0.02), h, -0.4, 1.0), Color(cc.r, cc.g, cc.b, seed))
		if ci < w.camp_details.size() and int(w.camp_details[ci][2]) == 0:
			var parent := int(w.camp_details[ci][3])
			if int(marker_budget.get(parent, 0)) > 0:
				marker_budget[parent] = int(marker_budget[parent]) - 1
				props.add("marker", _xf(c + Vector2(-0.1, 0.09), h, seed * TAU + 1.0, 1.3), Color(cc.r, cc.g, cc.b, seed))

# ------------------------------------------------------------------ deposits

## A marker on every identified deposit and generic geological clue (red channel: DepositKind + 1, or 23 for a clue).
## It stands to one side of the tile's middle, clear of a village's hearth, and keeps the same spot for the life of the match.
const DEPOSIT_SCALE := 1.3
const MINE_AWAY_FROM_CAMP := PI + 0.58   # opposite the centroid of a camp's props, about (0.14, 0.09) from the tile centre

## Byte 1 of a tile's e3 overlay entry is a bitfield (Game.cs `BuildE3OverlayBytes`).
const MINE_WORKED := 1      # the deposit has produced ore
const MINE_REACH := 2       # within a settlement's mining reach (terrain overlay only)
const MINE_DEEP := 4        # a known deposit of depth >= 2 (needs a shaft)
const MINE_EXHAUSTED := 8   # no ore left; only ever set together with MINE_WORKED
const MINE_PUMPED := 32    # a worked deep coal seam an engine keeps drained (Discovery): the pit gets its pump pipe and stream
const MINE_FLOODED := 16    # a worked deep coal seam no engine pumps (Discovery): rides the overlay bytes so the pit is redrawn when it floods or is drained

## The mesh a deposit of `kind` shows for its byte-1 bits `g` (art_deposits.gd / art_mines.gd), `camp_head` when the mining camp on the
## tile has built its mine head. Untouched: the marker. Worked: copper ore, arsenical copper and iron show the adit, or the headframe
## when the deposit is deep or the camp has its mine head; tin shows the stream working, or the headframe only when it is a deep lode
## (a shaft over a placer makes no sense); gold and silver are always panned; salt is always the salt works. Exhausted: the same family's
## `_spent` mesh. Without the `_tall` suffix that mountain tiles add.
static func mine_mesh_name(kind: int, g: int, camp_head: bool) -> String:
	if (g & MINE_WORKED) == 0 or kind not in M7_MINED_KINDS:
		return "deposit%d" % kind
	var deep := (g & MINE_DEEP) != 0
	var head := false
	if kind in [6, 7, 11]:
		head = deep or camp_head
	elif kind == 8:
		head = deep
	var name := "deposit_mine%d%s" % [kind, "_head" if head else ""]
	if (g & MINE_EXHAUSTED) != 0:
		name += "_spent"
	return name

const M7_MINED_KINDS := [6, 7, 8, 9, 10, 11, 12]
const COAL_KIND := 13       # DepositKind.Coal (a Discovery pit, see _deposits)
const BAUXITE_KIND := 17    # DepositKind.Bauxite (the Modern open pit stands on its mined tile)
const CANE_KIND := 21       # DepositKind.Sugarcane (a Discovery cane field when the realm holds FOD-10)
var _cane_tiles: Array = []   # the cane tiles drawn as fields by the last `_deposits` pass, so the digest can see an owner change

## A known deposit shows its marker; once it has produced ore its working replaces the marker on the same spot and turn (or, on a tile
## with a mining camp, on the far side of the tile from the camp), see `mine_mesh_name`. A working's pennant takes the colour of the
## camp's civilization, else the tile owner's, else plain hide brown; a spent working has no pennant.
func _deposits() -> void:
	var bytes := w.e3_overlay_bytes
	var tiles := w.width * w.height
	if bytes.size() != tiles * 4:
		return
	disc_mines.clear()
	_cane_tiles.clear()
	var camps := _mining_camps_by_tile()
	var gallery := _mine_gallery(bytes) if MINE_GALLERY else {}
	for t in tiles:
		var kind := int(bytes[t * 4]) - 1
		var g := int(bytes[t * 4 + 1])
		var camp_head := camps.has(t) and int(camps[t][1]) != 0
		if MINE_DEBUG and kind > 0:
			g |= MINE_WORKED
			if M7WorldData.hash01(t, 37) < 0.2:
				g |= MINE_EXHAUSTED
			if not camps.has(t):
				camp_head = M7WorldData.hash01(t, 29) < 0.5
		var a := M7WorldData.hash01(t, 17) * TAU
		var p := w.tile_center(t) + Vector2(cos(a), sin(a)) * 0.2
		var yaw := M7WorldData.hash01(t, 19) * TAU
		var seed := M7WorldData.hash01(t, 23)
		if gallery.has(t):
			kind = int(gallery[t][0])
			g = int(gallery[t][1])
			camp_head = bool(gallery[t][2])
			p = w.tile_center(t)
			yaw = 0.0
		if w.modern_active and kind == BAUXITE_KIND and w.is_land(t) and (g & MINE_WORKED) != 0:
			var bauxite_pit_p := w.tile_center(t) + Vector2(cos(a), sin(a)) * 0.2
			var bauxite_pit_placement := _deposit_visual_placement(t, bauxite_pit_p)
			if not bauxite_pit_placement.is_empty():
				kit.ensure_modern()
				bauxite_pit_p = bauxite_pit_placement[0]
				var bauxite_pit_scale := 0.9 * float(bauxite_pit_placement[1])
				var bauxite_mine_civ := int(w.owner[t]) if t < w.owner.size() else -1
				var bauxite_mine_color := M7MeshBuilder.lin(M7WorldData.civ_color(bauxite_mine_civ) if bauxite_mine_civ >= 0 else Color("#9c8466"), 0.5)
				var bauxite_pit_mesh := "open_pit_idle" if (g & MINE_EXHAUSTED) != 0 else "open_pit"
				props.add(bauxite_pit_mesh, _xf(bauxite_pit_p, w.height_at(bauxite_pit_p), yaw, bauxite_pit_scale), Color(bauxite_mine_color.r, bauxite_mine_color.g, bauxite_mine_color.b, seed))
				var pit_bounds: AABB = (kit.meshes[bauxite_pit_mesh] as ArrayMesh).get_aabb()
				var pit_roof := maxf(0.03, float(pit_bounds.position.y + pit_bounds.size.y) * bauxite_pit_scale) + 0.055
				props.add("mod_sign_drop", _xf(bauxite_pit_p, w.height_at(bauxite_pit_p) + pit_roof, yaw, 1.6), Color.WHITE)
				_record_visual_occupancy(bauxite_pit_p, 0.22 * bauxite_pit_scale)
			continue
		if kind <= 0 or not w.is_land(t) or not kit.meshes.has("deposit%d" % kind):
			continue
		var tall := "_tall" if w.biome[t] >= M7WorldData.Biome.MOUNTAIN else ""
		if w.discovery_active and kind == COAL_KIND and (g & MINE_WORKED) != 0 and not gallery.has(t):
			# MIN-09 (docs/MVP/39 §4.1): a dug coal seam is a headframe pit, not a marker. Working turns its wheel (the rig); spent is the still, shuttered pit.
			var spent := (g & MINE_EXHAUSTED) != 0
			var pit_p := w.tile_center(t) + Vector2(cos(MINE_AWAY_FROM_CAMP), sin(MINE_AWAY_FROM_CAMP)) * 0.2
			var pit_placement := _deposit_visual_placement(t, pit_p)
			if pit_placement.is_empty():
				continue
			pit_p = pit_placement[0]
			var pit_scale: float = 1.35 * float(pit_placement[1])
			kit.ensure_discovery()
			var pit_civ: int = int(camps[t][0]) if camps.has(t) else (w.owner[t] if t < w.owner.size() else -1)
			var pit_cc := M7MeshBuilder.lin(M7WorldData.civ_color(pit_civ) if pit_civ >= 0 else Color("#9c8466"), 0.5)
			# a deep seam with no pumping engine is flooded (docs/MVP/39 §4.1, doc 38 §5.1): the locked wheel, a dark pool and a blue drop plate; a pumped one works as any
			var flooded := not spent and (g & MINE_FLOODED) != 0
			var pumped := not spent and not flooded and (g & MINE_PUMPED) != 0
			props.add("coal_mine_idle" if spent else ("coal_mine_flooded" if flooded else ("coal_mine_pumped_body" if pumped else "coal_mine_body")), _xf(pit_p, w.height_at(pit_p), yaw, pit_scale), Color(pit_cc.r, pit_cc.g, pit_cc.b, seed))
			if flooded:
				props.add("mark_flooded", _xf(pit_p, w.height_at(pit_p) + 0.41 * pit_scale + 0.1, 0.0, 2.2), Color(1.0, 1.0, 1.0, 0.5))
			if not spent and not flooded:
				# the pit's crew (docs/MVP/39 §6): two sooty miners at the shaft head while it is worked
				for mk in 2:
					var mp := pit_p + Vector2(0.17 + 0.06 * mk, 0.1 - 0.13 * mk) * (pit_scale / 1.35)
					props.add("person_miner", _xf(mp, w.height_at(mp), yaw + 1.7 * mk, 1.0), Color(float(maxi(pit_civ, 0)) + 0.5 * 0.98, 0.0, 0.0, 0.0))
			disc_mines.append({"kind": "coal_mine", "pos": Vector3(pit_p.x, w.height_at(pit_p), pit_p.y), "yaw": yaw, "scale": pit_scale,
				"state": "idle" if spent else ("flooded" if flooded else "work"), "seed": "coal%d" % t, "tile": t})
			continue
		# FOD-10 (docs/MVP/39 §5): a cane tile inside a realm that holds sugar refining is a cane field, cut at harvest in autumn. The sim carries no cane stock, so the field
		# stands for what the realm can work: its own tile, its own knowledge. It replaces the marker.
		if w.discovery_active and kind == CANE_KIND and not gallery.has(t):
			var cane_owner := int(w.owner[t]) if t < w.owner.size() else -1
			if cane_owner >= 0 and w.has_iron_look(cane_owner, M7WorldData.IRON_CANE):
				kit.ensure_discovery()
				_cane_tiles.append(t)
				var cane_p := w.tile_center(t)
				props.add("field_cane_cut" if w.season == 2 else "field_cane", _xf(cane_p, w.height_at(cane_p), yaw, 1.7), Color(1.0, 1.0, 1.0, seed))
				continue
		# MIN-09 queued (docs/MVP/39 §8.1): a camp the town opened on a coal seam it has not dug yet shows the headframe going up
		if w.discovery_active and kind == COAL_KIND and (g & MINE_WORKED) == 0 and camps.has(t) and not gallery.has(t):
			var site_p := w.tile_center(t) + Vector2(cos(MINE_AWAY_FROM_CAMP), sin(MINE_AWAY_FROM_CAMP)) * 0.2
			var site_placement := _deposit_visual_placement(t, site_p)
			if not site_placement.is_empty():
				kit.ensure_discovery()
				var site_at: Vector2 = site_placement[0]
				var site_civ := int(camps[t][0])
				var site_cc := M7MeshBuilder.lin(M7WorldData.civ_color(site_civ) if site_civ >= 0 else Color("#9c8466"), 0.5)
				props.add("coal_mine_site", _xf(site_at, w.height_at(site_at), yaw, 1.35 * float(site_placement[1])), Color(site_cc.r, site_cc.g, site_cc.b, seed))
				continue
		var mesh := mine_mesh_name(kind, g, camp_head)
		if not kit.meshes.has(mesh + tall):
			mesh = "deposit%d" % kind
		if mesh.begins_with("deposit_mine"):
			if camps.has(t) and not gallery.has(t):
				# the camp's tents, hearth and banner stand at +(0.12, 0.05) (`_camps`): dig on the far side of the tile from them
				a = MINE_AWAY_FROM_CAMP + (M7WorldData.hash01(t, 17) - 0.5) * 1.1
				p = w.tile_center(t) + Vector2(cos(a), sin(a)) * 0.22
		var display_scale := DEPOSIT_SCALE
		if not gallery.has(t):
			var placement := _deposit_visual_placement(t, p)
			if placement.is_empty():
				continue
			p = placement[0]
			display_scale *= float(placement[1])
		if mesh.begins_with("deposit_mine"):
			var civ: int = int(camps[t][0]) if camps.has(t) else (w.owner[t] if t < w.owner.size() else -1)
			var cc := M7MeshBuilder.lin(M7WorldData.civ_color(civ) if civ >= 0 else Color("#9c8466"), 0.5)
			props.add(mesh + tall, _xf(p, w.height_at(p), yaw, display_scale), Color(cc.r, cc.g, cc.b, seed))
			continue
		props.add(mesh + tall, _xf(p, w.height_at(p), yaw, display_scale), Color(1, 1, 1, seed))
	_navigation_canals()

## TRN-11 (docs/MVP/39 §5): a town that has dug a navigation canal has one running out to the nearest worked coal pit three or more tiles away, a stone-faced channel with a
## towpath and a lock every third tile, and a coal barge poled along it by a bargeman (the discovery rig moves it). Drawn only for a town the sim says has the canal and a pit that is
## being worked; the canal is a chain of tiles walked greedily toward the pit, and a tile of water gets no channel.
func _navigation_canals() -> void:
	if not w.discovery_active:
		return
	for sd in w.settlements:
		if not bool(w.discovery_settlement(sd).get("canal", false)):
			continue
		var home := int(sd.get("tile", -1))
		if home < 0:
			continue
		var best: Dictionary = {}
		var best_d := 1e9
		for m in disc_mines:
			if String(m.get("kind", "")) != "coal_mine" or String(m.get("state", "")) != "work" or not m.has("tile"):
				continue
			var d := w.tile_center(home).distance_to(w.tile_center(int(m.tile)))
			if d >= 2.6 and d < best_d:
				best_d = d
				best = m
		if best.is_empty():
			continue
		kit.ensure_discovery()
		var goal := w.tile_center(int(best.tile))
		var chain: Array = []
		var at := home
		for step in 14:
			var next := -1
			var nd := 1e9
			for i in 6:
				var nb: int = w.neighbour(at, i)
				if nb < 0:
					continue
				var dd := w.tile_center(nb).distance_to(goal)
				if dd < nd:
					nd = dd
					next = nb
			if next < 0 or next == at or next == int(best.tile):
				break
			chain.append(next)
			at = next
		if chain.is_empty():
			continue
		var points: Array = [Vector3(w.tile_center(home).x, w.height_at(w.tile_center(home)) + 0.012, w.tile_center(home).y)]
		var prev := home
		for ci in chain.size():
			var tile: int = chain[ci]
			var c2 := w.tile_center(tile)
			var from_c := w.tile_center(prev)
			var to_c := w.tile_center(chain[ci + 1]) if ci + 1 < chain.size() else goal
			var dir := (to_c - from_c).normalized()
			if w.is_land(tile):
				var lock: bool = ci % 3 == 2
				props.add("canal_nav_lock" if lock else "canal_nav_straight", _xf(c2, w.height_at(c2), atan2(-dir.y, dir.x), 1.0), Color(1, 1, 1, 0.5))
			points.append(Vector3(c2.x, w.height_at(c2) + 0.012, c2.y))
			prev = tile
		points.append(Vector3(goal.x, w.height_at(goal) + 0.012, goal.y))
		disc_mines.append({"kind": "barge", "path": points, "state": "work", "seed": "barge%d" % home, "pos": points[0]})

## What the deposit props depend on: the e3 overlay (kind, worked bit) and each mining camp's tile, civilization and mine head.
func _deposit_digest() -> int:
	var h := hash(w.e3_overlay_bytes) * 31 + deposit_placement_signature
	h = h * 31 + (1 if w.modern_active else 0)
	if w.discovery_active:
		for sd in w.settlements:
			h = h * 31 + (1 if bool(w.discovery_settlement(sd).get("canal", false)) else 0)
		# cane fields follow the realm's sugar knowledge, the tile's owner and the season (cut in autumn)
		h = h * 31 + w.season * 7 + hash(w.iron_looks)
		for ct in _cane_tiles:
			h = h * 31 + int(w.owner[int(ct)]) + 2
	for cd in w.camp_details:
		if int(cd[2]) == 1:
			h = int((h * 31 + int(cd[0]) * 17 + int(cd[1]) * 3 + int(cd[7])) & 0x7fffffff)
	return h

## Deposit positions depend on the visible settlement occupancy and plot placement, not every change to settlement structure counts.
func _deposit_placement_digest() -> int:
	var h := (hash(_visual_occupants) * 31 + hash(_settlement_tiles)) * 31 + plot_layout_signature
	h = h * 31 + hash(plot_display_mode)
	h = h * 31 + hash(plot_display_position)
	return h * 31 + hash(plot_display_scale)

## tile -> [civ, mine head 0/1] for every mining camp in the frame (camp_details kind 1; the camp stands on the deposit it digs).
func _mining_camps_by_tile() -> Dictionary:
	var out := {}
	for cd in w.camp_details:
		if int(cd[2]) == 1:
			out[int(cd[0])] = [int(cd[1]), int(cd[7])]
	return out

## `--mine-debug` draws every known deposit of the mined kinds as worked, about a fifth of them exhausted, and on tiles without a camp
## gives about half a camp mine head. `--mine-gallery` also relabels five rows of eight tiles around the busiest known deposit cluster
## (the tile the `deposits` scenario centres on), columns copper ore, arsenical copper, iron, tin placer, tin lode (deep), gold, silver,
## salt; rows north to south: untouched marker, working, working with a camp mine head, exhausted, exhausted with a camp mine head. All
## drawn at the tile centre facing south. Renderer only: the simulation never sees either.
var MINE_GALLERY: bool = "--mine-gallery" in OS.get_cmdline_user_args()
var MINE_DEBUG: bool = MINE_GALLERY or "--mine-debug" in OS.get_cmdline_user_args()
const MINE_GALLERY_COLUMNS := [[6, 0], [7, 0], [11, 0], [8, 0], [8, MINE_DEEP], [9, 0], [10, 0], [12, 0]]
const MINE_GALLERY_ROWS := [[0, false], [MINE_WORKED, false], [MINE_WORKED, true], [MINE_WORKED | MINE_EXHAUSTED, false],
	[MINE_WORKED | MINE_EXHAUSTED, true]]

func _mine_gallery(bytes: PackedByteArray) -> Dictionary:
	var best := -1
	var best_count := 0
	for t in w.width * w.height:
		if bytes[t * 4] == 0:
			continue
		var count := 0
		var x0 := t % w.width
		var y0 := t / w.width
		for dy in range(-3, 4):
			for dx in range(-3, 4):
				var x := x0 + dx
				var y := y0 + dy
				if x >= 0 and y >= 0 and x < w.width and y < w.height and bytes[(y * w.width + x) * 4] != 0:
					count += 1
		if count > best_count:
			best_count = count
			best = t
	var out := {}
	if best < 0:
		return out
	var cx := best % w.width
	var cy := best / w.width
	for row in MINE_GALLERY_ROWS.size():
		var y := cy - 4 + row * 2   # every other row, so the hex stagger keeps the columns straight
		for i in MINE_GALLERY_COLUMNS.size():
			var x := cx - 4 + i
			if x < 0 or y < 0 or x >= w.width or y >= w.height:
				continue
			var col: Array = MINE_GALLERY_COLUMNS[i]
			out[y * w.width + x] = [col[0], int(MINE_GALLERY_ROWS[row][0]) | int(col[1]), MINE_GALLERY_ROWS[row][1]]
	return out

# ------------------------------------------------------------------ people

## `--boat-debug` puts every adult near water in a boat, tier 1 to 4 by figure index.
var BOAT_DEBUG: bool = "--boat-debug" in OS.get_cmdline_user_args()

func _debug_boat_tier(fi: int) -> int:
	return 1 + (fi / 11) % 6

## `--tier-debug` gives every adult a tool and cycles the tier by figure index so all four looks can be seen at once.
var TIER_DEBUG: bool = "--tier-debug" in OS.get_cmdline_user_args()

## The farm ladder's rung for the iron scythe (AGR-09; ard plough is 3).
const IRON_SCYTHE_RUNG := 4

const TOOL_BY_ACTIVITY := {
	0: "plain", 1: "basket", 2: "spear", 3: "pole", 4: "hoe", 5: "axe", 6: "basket", 7: "hammer", 8: "hammer",
	9: "plain", 10: "plain", 11: "plain", 12: "plain", 15: "bundle", 16: "bundle", 17: "spear", 18: "spear", 19: "spear", 22: "spear",
}

## Where a figure stands on a given map position: people at home gather around the hearth, away from the river.
## Returns [world position, facing].
func _place_figure(mx: int, my: int, home: int, face: float) -> Array:
	var p := w.map_to_world2(float(mx), float(my))
	if home >= 0 and home < hearths.size():
		var hc: Vector3 = hearths[home]
		var h2 := Vector2(hc.x, hc.z)
		var d := p - h2
		if d.length() < 0.45:
			var r := d.length()
			var dir := d / r if r > 0.0001 else Vector2(cos(face), sin(face))
			var nr := 0.07 + r * 0.55
			p = h2 + dir * nr
			# keep people out of the river that runs past the hearth
			var tries := 0
			while _river_dist(p) < 0.07 and tries < 12:
				dir = dir.rotated(0.5)
				p = h2 + dir * nr
				tries += 1
			var to := h2 - p
			face = atan2(to.x, to.y) + (face / TAU - 0.5) * 1.2
	return [p, face]

## Per-instance custom data for gliding actors (see prop.gdshader):
## r = palette index + mode * stride + seed fraction, g = height offset, b/a = ground offset from where it stands now to
## where it was one publish ago. The shader eases that offset away with the global fig_lerp.
static func _glide_custom(palette: int, mode_offset: int, seed: float, dy: float, offset: Vector2) -> Color:
	return Color(float(palette + mode_offset) + seed * 0.98, dy, offset.x, offset.y)

const LEGEND_SCALE := 1.6      # a Legend is this much larger than the people around them
const LEGEND_PLATE_PIXEL := 0.00055  # one plate pixel on screen (the old single-line label's scale)
const LEGEND_PLATE_SCALE := 3.0      # plates are drawn at this multiple and shown at 1/this so the text stays crisp
const LEGEND_PLATE_FONT := "res://assets/fonts/commissioner/Commissioner-Variable.ttf"
const LEGEND_PLATE_LIFT := 0.19  # the plate floats this far above a Legend's feet, before the Legend's own scale

var legend_node: Node3D
var legend_bake: Node
var legend_plates := {}    # plate text -> [texture, size, viewport, tip y]
var legend_fonts: Array = []
# Legend plate look, from UiDome / UiTokens (docs/MVP/33): sizes in plate units, then colours.
const LP_NAME := 12.0
const LP_DEED := 7.5
const LP_RIBBON_H := 27.0
const LP_PAD_X := 8.0
const LP_POINTER_H := 6.0
const LP_MEDAL_R := 10.0
const LP_RIBBON := Color("#2A1911")
const LP_DOME_TOP := Color("#41291D")
const LP_DOME_BASE := Color("#1B100B")
const LP_KEYLINE := Color(0.051, 0.024, 0.016, 0.62)
const LP_SHADOW := Color(0.04, 0.02, 0.012)
const LP_GOLD := Color("#E8B54A")
const LP_PARCHMENT := Color("#F5EAD7")
const LP_TEXT := Color("#F5EAD7")
const LP_DEED_INK := Color("#DDBF86")
const LP_RAMP_R := [0, 0, 0, 0, 8, 18, 28, 42, 54, 68, 81, 95, 110, 123, 136, 147, 160, 170, 179, 188, 196, 203, 209, 215, 220, 225, 229, 232, 235, 238, 241, 244]
const LP_RAMP_G := [0, 0, 0, 3, 11, 21, 31, 44, 56, 70, 83, 96, 111, 124, 136, 147, 159, 169, 178, 186, 195, 202, 208, 213, 218, 223, 227, 230, 233, 236, 239, 241]
const LP_RAMP_B := [6, 6, 6, 8, 16, 26, 35, 48, 59, 72, 84, 97, 111, 124, 135, 146, 158, 167, 176, 184, 191, 198, 204, 209, 213, 218, 222, 225, 228, 231, 234, 236]
var legend_marks: Array = []

func _figures() -> void:
	legend_marks = []
	var n := 0
	for fi in range(0, w.figures.size(), 11):
		var mx := w.figures[fi]
		var my := w.figures[fi + 1]
		var civ := w.figures[fi + 2]
		var age := w.figures[fi + 3]
		var act := w.figures[fi + 4]
		var fl := w.figures[fi + 5]
		var rung := w.figures[fi + 6]
		var home := w.figures[fi + 7]
		var id := w.figures[fi + 8]
		var pmx := w.figures[fi + 9]
		var pmy := w.figures[fi + 10]
		var seed := M7WorldData.hash01(id & 0xffff, (id >> 16) & 0x3fff, 7)
		var tint := 8 if (fl & 1024) else civ % 8
		var mode_offset := 16 if pmx < 0 else 0     # new this publish: grow in
		var placed := _place_figure(mx, my, home, seed * TAU)
		var p: Vector2 = placed[0]
		var face: float = placed[1]
		# Farmers stay with a compact edge patch when their economic field shares a
		# settlement tile with higher-priority visuals. Other people keep their own
		# placement around the hearth; farm crews are handled by M7FarmRig.
		var field_tile := w.tile_at(p)
		if act == 4 and field_tile >= 0 and w.plot_kind[field_tile] == 0 and plot_mode(field_tile) == 2:
			p = plot_position(field_tile)
		# fishers who know a boat take to it near a river or shore (not while still at home)
		var boat_tier := 0
		var boat_strength := 0.0
		var boat_heading_set := false
		if (act == 3 or BOAT_DEBUG) and age == 1 and not regional_lod and civ >= 0 and civ < w.sea_tier.size():
			boat_tier = _debug_boat_tier(fi) if BOAT_DEBUG else w.sea_tier[civ]
			if boat_tier > 0 and (BOAT_DEBUG or (home >= 0 and home < w.settlements.size() and w.tile_at(p) != int(w.settlements[home].tile))):
				var spot := _boat_spot(p)
				boat_strength = spot[2]
				if boat_strength > 0.0:
					p = p.lerp(spot[0], boat_strength)
					if (spot[1] as Vector2) != Vector2.ZERO:
						face = atan2((spot[1] as Vector2).x, (spot[1] as Vector2).y)
						boat_heading_set = true
		# anyone standing on open water (a party under way to an island) is in a boat of their civilization's best kind
		if boat_strength < 1.0 and not regional_lod and civ >= 0 and civ < w.sea_tier.size() and w.sea_tier[civ] > 0:
			var here: int = w.tile_at(p)
			if here >= 0 and w.is_water(here):
				boat_strength = 1.0
				boat_tier = w.sea_tier[civ]
		var y := maxf(w.height_at(p), 0.0)
		# a living Legend (FigureFlags.Legend, docs/MVP/40) stands larger than the people around them and carries a name plate when the game gave one
		var fs := LEGEND_SCALE if (fl & 2048) != 0 and not regional_lod else 1.0
		if fs > 1.0:
			legend_marks.append([id, p, y])
		if boat_strength > 0.0:
			y += 0.006 * boat_strength
		var offset := Vector2.ZERO
		var dy := 0.0
		if pmx >= 0 and (pmx != mx or pmy != my):
			var pp: Vector2 = _place_figure(pmx, pmy, home, seed * TAU)[0]
			var previous_tile := w.tile_at(pp)
			if act == 4 and previous_tile >= 0 and w.plot_kind[previous_tile] == 0 and plot_mode(previous_tile) == 2:
				pp = plot_position(previous_tile)
			if boat_strength > 0.0:
				var prev_spot := _boat_spot(pp)
				pp = pp.lerp(prev_spot[0], prev_spot[2])
			offset = pp - p
			dy = maxf(w.height_at(pp), 0.0) - y
			if offset.length() > 0.004 and not boat_heading_set:
				face = atan2(-offset.x, -offset.y)     # walking from pp to p
		var custom := _glide_custom(tint, mode_offset, seed, dy, offset)
		if regional_lod:
			props.add("person_far", _xf(p, y, 0.0, 1.0), custom)
			n += 1
			continue
		# trained warriors of a civilization with heavy cavalry (WAR-10) ride as mounted knights over open ground; a called-up farmer never does (docs/MVP/35 Q4)
		var debug_knight := M7WorldData.LOOKS_DEBUG and (fi / 11) % 5 == 2     # --looks-debug: every fifth figure rides, so the knight can be inspected
		if boat_strength <= 0.0 and age == 1 and civ >= 0 and (((fl & 256) != 0 and (fl & 128) != 0 and seed < 0.6) or debug_knight) and w.has_look(civ, M7WorldData.LOOK_KNIGHTS):
			var riding := act == 17 or act == 18 or act == 19 or debug_knight
			var knight_tile: int = w.tile_at(p)
			if riding and knight_tile >= 0 and _open_ground(knight_tile):
				props.add("person_knight", _xf(p, y, face, fs), custom)
				props.add("shadow_disc", _xf(p, y + 0.001, 0.0, 2.4 * fs), Color(offset.x, dy, offset.y, float(mode_offset / 16)))
				knight_probe = p
				n += 1
				continue
		# raiders of a civilization with chariots (WAR-06) ride them over open ground, until it has heavy cavalry: a knightly army does not keep a Bronze Age look (the
		# chariots that stand in its villages stay; `--looks-debug` keeps both so each can be inspected)
		if boat_strength <= 0.0 and age == 1 and civ >= 0 and w.has_look(civ, M7WorldData.LOOK_CHARIOTS) and (M7WorldData.LOOKS_DEBUG or not w.has_look(civ, M7WorldData.LOOK_KNIGHTS)):
			var raiding := act == 17 or act == 18 or act == 19
			var on_wheels := (raiding and seed < 0.7) or (M7WorldData.LOOKS_DEBUG and (fi / 11) % 5 == 0)
			var here_tile: int = w.tile_at(p)
			if on_wheels and here_tile >= 0 and _open_ground(here_tile):
				props.add("person_chariot", _xf(p, y, face, fs), custom)
				props.add("shadow_disc", _xf(p, y + 0.001, 0.0, 2.4 * fs), Color(offset.x, dy, offset.y, float(mode_offset / 16)))
				chariot_probe = p
				n += 1
				continue
		var mesh := "person_plain"
		if act == 14:
			mesh = "person_lying"
		elif age == 0 or act == 13:
			mesh = "person_child"
		elif age == 2:
			mesh = "person_elder"
		else:
			mesh = "person_" + str(TOOL_BY_ACTIVITY.get(act, "plain"))
			if act == 12 and civ >= 0 and w.has_look(civ, M7WorldData.LOOK_HERD_FOLLOWING):
				mesh = "person_crook"     # herders walk with a crook once they follow the herds (HUS-02)
			var iron_armed := false
			if fl & 256:
				mesh = _arms_mesh(civ, seed, home)   # spear, iron soldier, crossbow or longbow from the settlement's stock, or gunner (docs/MVP/35 §3.1)
				iron_armed = mesh != "person_spear"
			if M7WorldData.LOOKS_DEBUG and civ >= 0 and age == 1 and (fi / 11) % 5 == 3 and w.has_look(civ, M7WorldData.LOOK_GUNPOWDER):
				mesh = "person_gunner"
				iron_armed = true
			if mesh == "person_gunner":
				gunner_probe = p
			# bladed and headed tools show the tier of the method in use: stone, polished stone, copper, bronze
			var tier := M7MeshKit.tool_tier_for_rung(rung) if rung >= 0 else 0
			# the iron kits (11, 12) show on the figure that holds one: dark iron, then bright tempered steel (MET-09, MET-10)
			var kit_tier := (fl >> 20) & 15
			if kit_tier >= 4:
				tier = kit_tier
			# AGR-09 Iron Sickle & Scythe: a farmer on the scythe rung of the farm ladder swings one
			if act == 4 and rung >= IRON_SCYTHE_RUNG and not (fl & 256):
				mesh = "person_scythe"
				tier = maxi(tier, 4)
			if TIER_DEBUG:
				var idx := fi / 11
				mesh = ["person_spear", "person_axe", "person_hoe", "person_hammer", "person_scythe"][idx % 5]
				tier = (idx / 3) % M7MeshKit.TOOL_TIERS
				if mesh == "person_scythe":
					tier = maxi(tier, 4)
			if tier > 0 and not iron_armed and mesh in ["person_spear", "person_axe", "person_hoe", "person_hammer", "person_scythe"]:
				mesh += "_t" + str(tier)
		if civ >= 0 and act != 14 and w.has_look(civ, M7WorldData.LOOK_TAILORED):
			if kit.meshes.has(mesh + "_g"):
				mesh += "_g"               # fitted parkas, sleeves, leggings and boots (FIB-04); the gunner has no tailored variant
		if boat_strength > 0.0:
			# the fisher stands in the boat; the hull shrinks away as they leave the water
			props.add("person_boat_%d" % boat_tier, _xf(p, y - 0.006 * boat_strength, face, boat_strength), custom)
			y += 0.014 * boat_strength
			boat_probe = p
		props.add(mesh, _xf(p, y, face, fs), custom)
		var carry := (fl >> 16) & 15
		if TIER_DEBUG and carry == 0:
			carry = 1 + (fi / 11) % 8
		if carry > 0 and carry < M7MeshKit.CARRY_NAMES.size() and age == 1 and act != 13 and act != 14:
			props.add("person_carry_" + M7MeshKit.CARRY_NAMES[carry], _xf(p, y, face, fs), custom)
		props.add("shadow_disc", _xf(p, y + 0.001, 0.0, fs), Color(offset.x, dy, offset.y, float(mode_offset / 16)))
		n += 1
	# people who just left: stay where they stood for one glide and fade out
	if not regional_lod:
		for gi in range(0, w.ghosts.size(), 8):
			var gmx := w.ghosts[gi]
			var gmy := w.ghosts[gi + 1]
			var gcivv := w.ghosts[gi + 2]
			var gfl := w.ghosts[gi + 5]
			var ghome := w.ghosts[gi + 6]
			var gid := w.ghosts[gi + 7]
			var gseed := M7WorldData.hash01(gid & 0xffff, (gid >> 16) & 0x3fff, 7)
			var gp: Vector2 = _place_figure(gmx, gmy, ghome, gseed * TAU)[0]
			var gy := maxf(w.height_at(gp), 0.0)
			var gtint := 8 if (gfl & 1024) else gcivv % 8
			props.add("person_plain", _xf(gp, gy, gseed * TAU, 1.0), _glide_custom(gtint, 32, gseed, 0.0, Vector2.ZERO))
			props.add("shadow_disc", _xf(gp, gy + 0.001, 0.0, 1.0), Color(0.0, 0.0, 0.0, 2.0))
	stats.figures = n
	_update_legend_plates()
	if "--perf-debug" in OS.get_cmdline_user_args():
		var moved := 0
		var added := 0
		var maxd := 0.0
		for fi in range(0, w.figures.size(), 11):
			if w.figures[fi + 9] < 0:
				added += 1
			elif w.figures[fi + 9] != w.figures[fi] or w.figures[fi + 10] != w.figures[fi + 1]:
				moved += 1
				maxd = maxf(maxd, Vector2(w.figures[fi + 9] - w.figures[fi], w.figures[fi + 10] - w.figures[fi + 1]).length() / w.MAP_UNITS)
		print("GLIDE figures=", n, " moved=", moved, " new=", added, " ghosts=", w.ghosts.size() / 8, " max_tiles=", snappedf(maxd, 0.01))

## Ground a chariot can run on: no forest, wetland or mountain.
func _open_ground(t: int) -> bool:
	var B := M7WorldData.Biome
	var b := int(w.biome[t])
	return b == B.TUNDRA or b == B.GRASSLAND or b == B.SAVANNA or b == B.OPEN_WOODLAND or b == B.DESERT

## Keep wildlife visuals out of settlement cores without changing their simulated tile.
func _herd_display_position(p: Vector2, id: int) -> Array:
	var tile := w.tile_at(p)
	if tile < 0 or not _settlement_tiles.has(tile):
		return [p, true]
	var origin: Vector2 = w.tile_center(tile)
	var frontier: Array = [tile]
	var seen := {tile: true}
	var first_direction := int(M7WorldData.hash01(id, tile, 94) * 6.0)
	for depth in 3:
		var next_frontier: Array = []
		var candidates: Array[int] = []
		for current in frontier:
			for step in 6:
				var neighbour := w.neighbour(int(current), (step + first_direction) % 6)
				if neighbour < 0 or seen.has(neighbour):
					continue
				seen[neighbour] = true
				if not w.is_land(neighbour) or (neighbour < w.visibility.size() and w.visibility[neighbour] == 0):
					continue
				next_frontier.append(neighbour)
				if _settlement_tiles.has(neighbour):
					continue
				candidates.append(neighbour)
		if not candidates.is_empty():
			candidates.sort()
			var choice := int(M7WorldData.hash01(id, tile, 95) * candidates.size()) % candidates.size()
			var destination := int(candidates[choice])
			return [w.tile_center(destination) + (p - origin) * 0.5, true]
		frontier = next_frontier
	return [p, false]

func _herds() -> void:
	var n := 0
	for hi in range(0, w.herds.size(), 7):
		var mx := w.herds[hi]
		var my := w.herds[hi + 1]
		var sp := clampi(w.herds[hi + 2], 0, SPECIES.size() - 1)
		var animals := w.herds[hi + 3]
		var id := w.herds[hi + 4]
		var pmx := w.herds[hi + 5]
		var pmy := w.herds[hi + 6]
		var p := w.map_to_world2(float(mx), float(my))
		var pp := p
		var moved := pmx >= 0 and (pmx != mx or pmy != my)
		if moved:
			pp = w.map_to_world2(float(pmx), float(pmy))
		var display_now := _herd_display_position(p, id)
		if not bool(display_now[1]):
			continue
		p = display_now[0]
		if moved:
			var display_previous := _herd_display_position(pp, id)
			pp = display_previous[0] if bool(display_previous[1]) else p
		var cfg: Array = SPECIES[sp]
		var cnt := clampi(int(round(animals / 7.0)), 2, 7)
		var heading := M7WorldData.hash01(id, 0, 1) * TAU
		if moved and (p - pp).length() > 0.004:
			heading = atan2(p.x - pp.x, p.y - pp.y)
		var mode_offset := 128 if pmx < 0 else 0
		for i in cnt:
			var a := i * 2.39996 + M7WorldData.hash01(id, 0, 1) * TAU
			var r := 0.055 * sqrt(i + 0.5) * float(cfg[2])
			var q := p + Vector2(cos(a), sin(a)) * r
			var t := w.tile_at(q)
			if t < 0 or not w.is_land(t) or _settlement_tiles.has(t):
				continue
			var hv := M7WorldData.hash01(id + i, 0, 2)
			var offset := pp - p
			var dy := 0.0
			if moved:
				dy = maxf(w.height_at(q + offset), 0.0) - w.heights[t]
			else:
				offset = Vector2.ZERO
			var bin := clampi(int(hv * 8.0), 0, 7)
			props.add(cfg[0], _xf(q, w.heights[t], heading + (hv - 0.5) * 1.4, float(cfg[2]) * (0.85 + 0.25 * hv)),
				_glide_custom(sp * 8 + bin, mode_offset, hv, dy, offset))
			n += 1
		_herders(p, pp, moved, heading, cnt, id, pmx < 0, _settlement_tiles)
	stats.animals = n

## Herd following (HUS-02): one or two herders walk beside a wild herd on the land of a civilization that knows it, one on each
## flank, moving with it. They glide like any other figure.
func _herders(p: Vector2, pp: Vector2, moved: bool, heading: float, animals: int, id: int, fresh: bool, settlement_tiles: Dictionary) -> void:
	var here: int = w.tile_at(p)
	var keeper: int = w.owner[here] if here >= 0 else -1
	if keeper < 0 or animals < 3 or not w.has_look(keeper, M7WorldData.LOOK_HERD_FOLLOWING):
		return
	var travel := Vector2(sin(heading), cos(heading))
	var side := Vector2(cos(heading), -sin(heading))
	var mesh := "person_crook_g" if w.has_look(keeper, M7WorldData.LOOK_TAILORED) else "person_crook"
	for i in (2 if animals >= 5 else 1):
		var q := p + side * (0.11 if i == 0 else -0.12) - travel * (0.0 if i == 0 else 0.06)
		var tile := w.tile_at(q)
		if tile < 0 or not w.is_land(tile) or settlement_tiles.has(tile):
			continue
		var hv := M7WorldData.hash01(id + i, 0, 3)
		var offset := Vector2.ZERO
		var dy := 0.0
		if moved:
			offset = pp - p
			dy = maxf(w.height_at(q + offset), 0.0) - w.heights[tile]
		var custom := _glide_custom(keeper % 8, 16 if fresh else 0, hv, dy, offset)
		props.add(mesh, _xf(q, w.heights[tile], heading, 1.0), custom)
		props.add("shadow_disc", _xf(q, w.heights[tile] + 0.001, 0.0, 1.0), Color(offset.x, dy, offset.y, float(16 / 16 if fresh else 0)))

func _beacons() -> void:
	for beacon in w.beacons:
		var t := int(beacon[0])
		if not w.is_land(t) or (t < w.visibility.size() and w.visibility[t] == 0):
			continue
		var c := w.tile_center(t)
		var cc := M7WorldData.civ_color(int(beacon[1]))
		props.add("beacon", _xf(c, w.heights[t], float(t) * 0.03, 1.25), Color(cc.r, cc.g, cc.b, 0.5))
