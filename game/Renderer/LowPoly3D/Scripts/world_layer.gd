## The Modern world layer: what covers the whole map rather than one town, docs/MVP/47 §5.3, §5.5 and §5.7.
##
## Four things, each a quiet overlay that reads at the world zoom and fades into the background at game zoom (docs/MVP/47 rule 7):
##   the soft-claim halo   a dotted hexagon in the projecting civilization's colour over each rival tile in range of a staffed studio or station (`halo_tile`, one MultiMesh); it is never a fill and never
##                         touches the border line, because the sim says soft claim never flips a tile (docs/MVP/47 D8)
##   fallout               a dull ochre-grey stain over each poisoned tile (a reactor meltdown or a strike), its opacity following the sim's level, so it visibly fades over years
##   Charter badges        a small pip over a civilization's towns, one of three emblems, always turned toward the camera; and a pennant on each town of a bloc (DIP-16)
##   strikes               the launch trail, flash and crater of a resolved nuclear strike (docs/MVP/47 §5.5, D2), played once per sim strike event from the time it starts
## The climate gauge is a HUD control (game/Scripts/Ui/UiClimateGauge.cs) and the climate's tint on the world is the view's `set_climate`; this layer only holds what stands on the map.
##
## Live matches feed contact-filtered Charter badges and pact pennants, currently visible fallout and reservoir tiles, viewer-filtered soft-claim halos, and recent nuclear launches from the viewer-filtered event stream. The gallery's world demo
## (LowPoly3DView.show_modern_world) feeds a demo list around a town and drives it from the wall clock. Everything is a pure function of the time handed to `update`, so pause, speed and loading all work and nothing is stored.
##
## Data given to `sync` (a Dictionary, every key optional):
##   halo      [{pos: Vector3, tint: Color, strength: 0..1}]       a rival tile in range: where it stands, the projector's colour, how hard the pressure is
##   fallout   [{pos: Vector3, level: 0..100}]                     a poisoned tile and its level
##   badges    [{pos: Vector3, charter: 1..3, remembered: bool}]   a town's Charter pip (1 Concord, 2 Ascendancy, 3 Renown); a town the viewer only remembers keeps its pip, smaller and still (docs/MVP/47 slice 4)
##   blocs     [{pos: Vector3, tint: Color}]                       a town of a pact
##   strikes   [{from: Vector3, to: Vector3, t0: float, loop: float}]  a resolved strike: the launcher, the target, the clock time it began (loop > 0 repeats it, for the gallery)
class_name M7ModernWorldLayer
extends RefCounted

const MAX_HALO := 128
const MAX_FALLOUT := 64
const MAX_BADGES := 24
const TRAIL_TIME := 1.5            # seconds a launch trail takes to cross to its target
const FLASH_TIME := 0.9            # seconds the flash lasts after impact
const BADGE_MESHES := ["", "badge_concord", "badge_ascendancy", "badge_renown"]
const FALLOUT_COLOR := Color("#76693f")

var b                              # the M7WorldBuilder
var parent: Node3D
var holder: Node3D
var camera: Camera3D               # the badges turn to face it (the view sets it)
var halo_node: MultiMeshInstance3D
var reservoir_node: MultiMeshInstance3D
var fallout_nodes: Array = []
var badges: Array = []             # {node, pos}
var strikes: Array = []            # {trail, flash, crater, from, to, t0, loop}
var demo := false                  # the gallery drives the layer from the wall clock, the game from the render tick
var fixed_time := -1.0             # a capture holds every strike at this time (>= 0) to photograph the trail, the flash and the crater
var signature := -1
var _raised_badge_tile := -1
var _raised_badge_charter := 0
var _raised_badge_started_msec := -1

func _init(builder, parent_node: Node3D) -> void:
	b = builder
	parent = parent_node

func _clear() -> void:
	if holder != null:
		holder.queue_free()
	holder = Node3D.new()
	holder.name = "ModernWorldLayer"
	parent.add_child(holder)
	halo_node = null
	reservoir_node = null
	fallout_nodes.clear()
	badges.clear()
	strikes.clear()

## A prop-material MultiMesh of one mesh, one instance per entry; each instance carries its tint as custom data (the owner's colour on a TAG_CIV mesh).
func _multimesh(mesh_name: String, count: int) -> MultiMeshInstance3D:
	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.use_custom_data = true
	mm.mesh = b.kit.get_mesh(mesh_name)
	mm.instance_count = count
	var node := MultiMeshInstance3D.new()
	node.multimesh = mm
	node.material_override = b.mats.prop
	node.extra_cull_margin = 4.0
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	holder.add_child(node)
	return node

## A one-off prop mesh instance with the shared prop material.
func _prop(mesh_name: String, cast_shadow: bool = true) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = b.kit.get_mesh(mesh_name)
	node.material_override = b.mats.prop
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if cast_shadow else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	holder.add_child(node)
	return node

func sync(data: Dictionary) -> void:
	var sig := hash(data)
	if sig == signature:
		return
	signature = sig
	_clear()
	if data.is_empty():
		return
	b.kit.ensure_modern()
	# one shallow-water patch per currently visible flooded land tile; a MultiMesh keeps the map-wide footprint to one draw call
	var reservoir: Array = data.get("reservoir", [])
	var reservoir_n := mini(reservoir.size(), 256)
	if reservoir_n > 0:
		reservoir_node = _multimesh("reservoir_water", reservoir_n)
		for i in reservoir_n:
			var patch: Dictionary = reservoir[i]
			var p: Vector3 = patch.pos
			reservoir_node.multimesh.set_instance_transform(i, Transform3D(Basis.IDENTITY, p + Vector3(0.0, 0.006, 0.5)))
	# the soft-claim halo: one dotted hexagon per rival tile in range; strength shrinks it a little, so a weak pressure is a smaller ring, never a fill
	var halo: Array = data.get("halo", [])
	var halo_n := mini(halo.size(), MAX_HALO)
	if halo_n > 0:
		halo_node = _multimesh("halo_tile", halo_n)
		var mm := halo_node.multimesh
		for i in halo_n:
			var h: Dictionary = halo[i]
			var s := 0.78 + 0.2 * clampf(float(h.get("strength", 1.0)), 0.0, 1.0)
			mm.set_instance_transform(i, Transform3D(Basis.from_scale(Vector3(s, 1.0, s)), h.pos))
			mm.set_instance_custom_data(i, h.get("tint", Color(1, 1, 1, 0.5)))
	# fallout: a flat six-sided stain per tile; its opacity follows the level (a level of 100 is a heavy ochre-grey veil, 10 a faint one)
	var fallout: Array = data.get("fallout", [])
	for i in mini(fallout.size(), MAX_FALLOUT):
		var f: Dictionary = fallout[i]
		var level := clampf(float(f.get("level", 0)), 0.0, 100.0)
		if level < 1.0:
			continue
		var cyl := CylinderMesh.new()
		cyl.top_radius = 0.55           # the map's tiles are pointy-topped hexagons 1.0 wide: a circumradius of 0.577; a hair inside, so neighbours' stains do not merge
		cyl.bottom_radius = 0.55
		cyl.height = 0.004
		cyl.radial_segments = 6
		cyl.rings = 1
		var mat := StandardMaterial3D.new()
		mat.albedo_color = Color(FALLOUT_COLOR.r, FALLOUT_COLOR.g, FALLOUT_COLOR.b, lerpf(0.14, 0.72, level / 100.0))
		mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		mat.roughness = 1.0
		mat.disable_receive_shadows = true
		cyl.material = mat
		var node := MeshInstance3D.new()
		node.mesh = cyl
		node.position = (f.pos as Vector3) + Vector3(0.0, 0.016, 0.0)
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		holder.add_child(node)
		fallout_nodes.append(node)
	# Charter badges: a pip over the town, turned to the camera each frame
	var bd: Array = data.get("badges", [])
	for i in mini(bd.size(), MAX_BADGES):
		var e: Dictionary = bd[i]
		var charter := clampi(int(e.get("charter", 1)), 1, 3)
		var node2 := _prop(BADGE_MESHES[charter], false)
		var remembered: bool = bool(e.get("remembered", false))
		node2.scale = Vector3.ONE * (1.8 if remembered else 2.4)
		node2.position = (e.pos as Vector3) + Vector3(0.0, 0.6, 0.0)
		if remembered:
			node2.transparency = 0.45   # a town out of sight: the Charter is public and permanent, so its pip stays, but faded
		badges.append({"node": node2, "pos": (e.pos as Vector3) + Vector3(0.0, 0.6, 0.0), "tile": int(e.get("tile", -1)), "charter": charter, "remembered": remembered})
	# bloc pennants: one MultiMesh, an instance on each pact town, standing on the ground beside the town
	var blocs: Array = data.get("blocs", [])
	var bloc_n := mini(blocs.size(), MAX_BADGES)
	if bloc_n > 0:
		var node3 := _multimesh("bloc_pennant", bloc_n)
		for i in bloc_n:
			var e2: Dictionary = blocs[i]
			node3.multimesh.set_instance_transform(i, Transform3D(Basis.from_scale(Vector3.ONE * 1.6), (e2.pos as Vector3) + Vector3(0.28, 0.0, 0.22)))
			node3.multimesh.set_instance_custom_data(i, e2.get("tint", Color(1, 1, 1, 0.5)))
	# strikes: a trail, a flash and the crater it leaves, each hidden until its time
	var st: Array = data.get("strikes", [])
	for e3 in st:
		var trail := _prop("launch_trail", false)
		var flash := _prop("strike_flash", false)
		var crater := _prop("crater", true)
		trail.visible = false
		flash.visible = false
		crater.visible = false
		crater.position = e3.to
		strikes.append({"trail": trail, "flash": flash, "crater": crater, "from": e3.from, "to": e3.to, "t0": float(e3.get("t0", 0.0)), "loop": float(e3.get("loop", 0.0))})

## Raises the selected Charter badge over the capital for a short reveal.
func raise_charter_badge(tile: int, charter: int) -> void:
	_raised_badge_tile = tile
	_raised_badge_charter = charter
	_raised_badge_started_msec = Time.get_ticks_msec()

## Turns the badges to the camera and plays each strike for `seconds` of render time (the render tick * 0.1 in a match, the wall clock in the gallery).
func update(seconds: float) -> void:
	if camera != null:
		for bg in badges:
			var node := bg.node as MeshInstance3D
			var to_cam: Vector3 = camera.global_position - (bg.pos as Vector3)
			var yaw := atan2(to_cam.x, to_cam.z)
			var remembered: bool = bg.remembered
			var bob := 0.0 if remembered else 0.012 * sin(seconds * 1.4 + (bg.pos as Vector3).x)
			var scale := 1.8 if remembered else 2.4
			var lift := bob
			if not remembered and int(bg.tile) == _raised_badge_tile and int(bg.charter) == _raised_badge_charter and _raised_badge_started_msec >= 0:
				var elapsed := float(Time.get_ticks_msec() - _raised_badge_started_msec) / 1000.0
				if elapsed < 1.8:
					var rise := smoothstep(0.0, 0.32, elapsed)
					var settle := 1.0 - smoothstep(1.2, 1.8, elapsed)
					var reveal := rise * settle
					scale *= 1.0 + 0.42 * reveal
					lift += 0.62 * reveal
				else:
					_raised_badge_tile = -1
					_raised_badge_charter = 0
					_raised_badge_started_msec = -1
			node.transform = Transform3D(Basis(Vector3.UP, yaw) * Basis.from_scale(Vector3.ONE * scale), (bg.pos as Vector3) + Vector3(0.0, lift, 0.0))
	var clock := seconds if fixed_time < 0.0 else fixed_time
	for sk in strikes:
		var t: float = clock - float(sk.t0)
		if float(sk.loop) > 0.0:
			t = fposmod(t, float(sk.loop))
		var trail := sk.trail as MeshInstance3D
		var flash := sk.flash as MeshInstance3D
		var crater := sk.crater as MeshInstance3D
		var from: Vector3 = sk.from
		var to: Vector3 = sk.to
		# the trail crosses in an arc, head first, and is gone when it lands
		if t >= 0.0 and t < TRAIL_TIME:
			var u := t / TRAIL_TIME
			var arc := 0.15 * from.distance_to(to)
			var pos := from.lerp(to, u) + Vector3(0.0, arc * sin(PI * u) + 0.05, 0.0)
			var ahead := from.lerp(to, minf(u + 0.02, 1.0)) + Vector3(0.0, arc * sin(PI * minf(u + 0.02, 1.0)) + 0.05, 0.0)
			var dir := (ahead - pos).normalized()
			if dir.length() > 0.001:
				var side := Vector3.UP.cross(dir).normalized()
				var up := dir.cross(side).normalized()
				trail.transform = Transform3D(Basis(side, up, dir), pos)
			trail.visible = true
		else:
			trail.visible = false
		# the flash: a white ball that swells and thins away for a moment after the impact
		var ft := t - TRAIL_TIME
		if ft >= 0.0 and ft < FLASH_TIME:
			var fu := ft / FLASH_TIME
			var size := lerpf(0.4, 5.0, 1.0 - pow(1.0 - fu, 3.0)) * (1.0 - fu * fu)
			flash.transform = Transform3D(Basis.from_scale(Vector3.ONE * maxf(size, 0.01)), to + Vector3(0.0, 0.18, 0.0))
			flash.visible = true
		else:
			flash.visible = false
		# the crater stands from the impact on
		crater.visible = t >= TRAIL_TIME
