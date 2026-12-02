## What moves in the Discovery age's works: the coal mine's winding wheel (MIN-09), the atmospheric engine's rocking beam and its steam (NRG-06), and the smoke
## over the factory (MEC-10), the engine house, the coke ovens (FIR-12) and the mine's winding house, docs/MVP/39 §4.1 to §4.4 and §8.1.
##
## The still pieces are the meshes of art_disc_power.gd, laid out with the village; this rig only adds what moves, as the war rig does for the Iron forge. It is
## given a list of works, each {kind, pos, yaw, scale, state} (kind: coal_mine, atmospheric_engine, factory, coke_oven; state: work, idle, flooded or cold), and
## animates only those whose state is `work`: an idle, flooded or cold works stands still and gives no smoke (docs/MVP/39 §8.1: an engine with no coal or staff
## must look cold). Everything is a pure function of the time handed to `update`, so pause, speed and loading all work and nothing is stored.
##
## Not wired to the simulation yet (the frame's `discWorks` and `discWorkState`, docs/MVP/39 §9, are what will feed `sync`); the Discovery gallery feeds it a demo list
## (LowPoly3DView.show_discovery_gallery) and drives it from the wall clock so the motion can be photographed on a paused match.
##
## Smoke budget (docs/MVP/39 §12): at most one smoke column per working industrial building (the engine adds one small steam puff, the mine's winding house a
## thin thread), and at most MAX_COLUMNS columns in the whole scene however many works there are; works beyond that animate their parts but are silent.
class_name M7DiscoveryRig
extends RefCounted

const MAX_COLUMNS := 40
const COACH_SCALE := 1.5           # the coach mesh is people-sized (a tenth tall); this makes it a road vehicle beside a hex
const COACH_SPEED := 0.3           # world units per second along a turnpike (a stage coach at a steady trot)
const BARGE_SPEED := 0.09          # world units per second along the canal (a slow, patient barge)
const WHEEL_SPEED := 1.4           # radians per second of the winding wheel
const BEAM_PERIOD := 4.0           # seconds per rock of the engine's beam
const BEAM_SWING := 0.15           # radians either side of level
const Power := preload("res://Renderer/LowPoly3D/Scripts/art_disc_power.gd")   # where each thing sits in its mesh's own frame is defined there, once
const Works := preload("res://Renderer/LowPoly3D/Scripts/art_ind_works.gd")     # the Industry works' smoke points and flywheel hub (docs/MVP/46)
const Land := preload("res://Renderer/LowPoly3D/Scripts/art_ind_land.gd")       # the locomotive's smoke point and the wagon spacing
const INDUSTRY_KINDS := ["watt_engine", "puddling_mill", "bessemer_converter", "generator_house", "gasworks", "waterworks", "haze", "train"]
const TRAIN_SPEED := 0.55          # world units per second along a railway (a quick goods train; the coach trots at 0.3)
const TRAIN_OFFSETS := [0.235, 0.36, 0.485]   # distance behind the locomotive's centre of each of the three wagons

var b                              # the M7WorldBuilder
var parent: Node3D
var smoke_factory: Callable
var holder: Node3D
var wheels: Array = []             # {node, base, hub, rot, spin}
var beams: Array = []              # {node, pivot, rot, scale, phase}
var coaches: Array = []            # {node, path, length, phase}: a stage coach shuttling along a turnpike road
var barges: Array = []             # {node, man, path, length, phase}: a coal barge and its bargeman poled along a navigation canal
var flames: Array = []             # {node, pos, rot, scale, seed}: a converter's flame, flickering in height and width (docs/MVP/46 §4)
var trains: Array = []             # {nodes, smoke, path, length, phase, moving}: a locomotive and three wagons shuttling along a railway (docs/MVP/46 §6)
var haze_material: ShaderMaterial  # the smoke shader set to a brown-grey, for the haze that hangs near industry
var columns: Array = []            # {smoke, work}
var soot_material: ShaderMaterial  # the shared smoke shader with its colour set near-black (it ignores a particle's own colour)
var steam_material: ShaderMaterial # and the same set white
var dust_material: ShaderMaterial  # and a pale brown for the dust of a wall under fire
var demo := false                  # the gallery drives the rig from the wall clock, the game from the render tick
var signature := -1

func _init(builder, parent_node: Node3D, smoke_maker: Callable) -> void:
	b = builder
	parent = parent_node
	smoke_factory = smoke_maker
	soot_material = _tinted(Color(0.2, 0.19, 0.19))
	steam_material = _tinted(Color(0.97, 0.98, 1.0))
	dust_material = _tinted(Color(0.68, 0.6, 0.48))
	haze_material = _tinted(Color(0.5, 0.42, 0.34))

## A copy of the world's smoke material with its colour changed; the shared shader (smoke.gdshader) is left as it is, so no older render changes.
func _tinted(col: Color) -> ShaderMaterial:
	var m := (b.mats.smoke as ShaderMaterial).duplicate() as ShaderMaterial
	m.set_shader_parameter("smoke_col", col)
	return m

## A cool, thin, quick white puff for steam (the shared smoke is grey and slow): a short lifetime and a pale ramp.
static func steam(smoke: GPUParticles3D, lift: float, amount: int) -> void:
	M7SignalRig.thicken_smoke(smoke, lift, amount, 2.4)
	var pm := (smoke.process_material as ParticleProcessMaterial).duplicate() as ParticleProcessMaterial
	var ramp := Gradient.new()
	ramp.set_color(0, Color(0.96, 0.97, 1.0, 0.0))
	ramp.set_color(1, Color(0.96, 0.97, 1.0, 0.0))
	ramp.add_point(0.12, Color(0.96, 0.97, 1.0, 0.8))
	ramp.add_point(0.6, Color(0.94, 0.95, 0.98, 0.4))
	var tex := GradientTexture1D.new()
	tex.gradient = ramp
	pm.color_ramp = tex
	pm.scale_min = 0.8
	pm.scale_max = 1.3
	smoke.process_material = pm
	(smoke.draw_pass_1 as QuadMesh).size = Vector2(0.13, 0.13)

## Coal and factory smoke: the shared column's shape but near-black, so an industrial chimney reads as one from a distance (docs/MVP/39 §8.1, the COAL_SMOKE tone).
static func soot(smoke: GPUParticles3D, lift: float, amount: int, lifetime: float) -> void:
	M7SignalRig.thicken_smoke(smoke, lift, amount, lifetime)
	var pm := (smoke.process_material as ParticleProcessMaterial).duplicate() as ParticleProcessMaterial
	var ramp := Gradient.new()
	ramp.set_color(0, Color(0.1, 0.1, 0.1, 0.0))
	ramp.set_color(1, Color(0.2, 0.2, 0.21, 0.0))
	ramp.add_point(0.1, Color(0.08, 0.08, 0.08, 0.95))
	ramp.add_point(0.55, Color(0.16, 0.16, 0.17, 0.7))
	var tex := GradientTexture1D.new()
	tex.gradient = ramp
	pm.color_ramp = tex
	smoke.process_material = pm

## The haze that hangs near industry (docs/MVP/41 §9): a few big, slow, low-alpha brown-grey clouds spread over the works' ground, thicker with the town's pollution reading (0 to 100).
static func haze(smoke: GPUParticles3D, amount: int, strength: float) -> void:
	M7SignalRig.thicken_smoke(smoke, 0.012, amount, 16.0)
	var pm := (smoke.process_material as ParticleProcessMaterial).duplicate() as ParticleProcessMaterial
	var a := clampf(0.16 + strength * 0.0036, 0.16, 0.42)
	var ramp := Gradient.new()
	ramp.set_color(0, Color(0.5, 0.42, 0.34, 0.0))
	ramp.set_color(1, Color(0.5, 0.42, 0.34, 0.0))
	ramp.add_point(0.25, Color(0.5, 0.42, 0.34, a))
	ramp.add_point(0.75, Color(0.46, 0.4, 0.34, a * 0.8))
	var tex := GradientTexture1D.new()
	tex.gradient = ramp
	pm.color_ramp = tex
	pm.emission_shape = ParticleProcessMaterial.EMISSION_SHAPE_BOX
	pm.emission_box_extents = Vector3(0.9, 0.04, 0.9)
	pm.scale_min = 2.6
	pm.scale_max = 4.2
	smoke.process_material = pm
	(smoke.draw_pass_1 as QuadMesh).size = Vector2(0.75, 0.75)
	smoke.visibility_aabb = AABB(Vector3(-2, -0.5, -2), Vector3(4, 3, 4))

func _clear() -> void:
	if holder != null:
		holder.queue_free()
	holder = Node3D.new()
	holder.name = "DiscoveryWorks"
	parent.add_child(holder)
	wheels.clear()
	beams.clear()
	barges.clear()
	coaches.clear()
	trains.clear()
	flames.clear()
	columns.clear()

## Rebuilds the moving parts for a list of works. `works` entries: {kind, pos: Vector3, yaw: float, scale: float, state: String}.
func sync(works: Array) -> void:
	var sig := hash(works)             # every field of every work, so any change rebuilds
	if sig == signature:
		return
	signature = sig
	_clear()
	if not works.is_empty():
		b.kit.ensure_discovery()
		for w0 in works:
			if String(w0.kind) in INDUSTRY_KINDS:
				b.kit.ensure_industry()   # only an Industry match feeds these kinds, so no earlier chapter builds the Industry meshes
				break
	for w in works:
		var working := String(w.state) == "work"
		var rot := M7WorldBuilder.rot_y(float(w.get("yaw", 0.0)))
		var scale := float(w.get("scale", 1.0))
		var pos: Vector3 = w.pos
		match String(w.kind):
			"coal_mine":
				if working:
					var wheel := MeshInstance3D.new()
					wheel.mesh = b.kit.get_mesh("coal_mine_wheel")
					wheel.material_override = b.mats.prop
					wheel.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
					holder.add_child(wheel)
					wheels.append({"node": wheel, "pos": pos, "rot": rot, "scale": scale, "hub": Power.WHEEL_HUB, "spin": 1.0})
					_column(pos + rot * (Power.MINE_SMOKE * scale), 0.05, 6, 4.0, false, scale, false)
			"atmospheric_engine":
				if working:
					var beam := MeshInstance3D.new()
					beam.mesh = b.kit.get_mesh("atmospheric_engine_beam")
					beam.material_override = b.mats.prop
					beam.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
					holder.add_child(beam)
					beams.append({"node": beam, "pos": pos, "rot": rot, "scale": scale, "pivot": Power.BEAM_PIVOT, "phase": float(absi(String(w.get("seed", 0)).hash()) % 100) / 100.0})
					_column(pos + rot * (Power.ENGINE_SMOKE * scale), 0.07, 14, 5.0, false, scale)
					_column(pos + rot * (Power.ENGINE_VALVE * scale), 0.05, 8, 3.0, true, scale)
			"factory":
				if working:
					_column(pos + rot * (Power.FACTORY_SMOKE * scale), 0.09, 24, 6.5, false, scale)
			"bastion_fort":
				# a fort under fire: the dust of fresh hits over the back bastion while it is cracked or breached (a ruin has stopped being fired at)
				if String(w.state) == "cracked" or String(w.state) == "breach":
					_column(pos + rot * (Vector3(0.0, 0.05, -0.33) * scale), 0.03, 7, 2.4, false, scale, true, dust_material)
			"coke_oven":
				if working:
					_column(pos + rot * (Power.COKE_SMOKE * scale), 0.08, 18, 6.0, false, scale)
			"watt_engine":
				if working:
					var fly := MeshInstance3D.new()
					fly.mesh = b.kit.get_mesh("watt_flywheel")
					fly.material_override = b.mats.prop
					fly.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
					holder.add_child(fly)
					wheels.append({"node": fly, "pos": pos, "rot": rot, "scale": scale, "hub": Works.FLYWHEEL_HUB, "spin": 1.6, "axis": Vector3.RIGHT})
					_column(pos + rot * (Works.WATT_SMOKE * scale), 0.07, 16, 5.5, false, scale)
			"puddling_mill":
				if working:
					_column(pos + rot * (Works.MILL_SMOKE * scale), 0.09, 24, 6.0, false, scale)
			"bessemer_converter":
				if working:
					var flame := MeshInstance3D.new()
					flame.mesh = b.kit.get_mesh("converter_flame")
					flame.material_override = b.mats.prop
					holder.add_child(flame)
					flames.append({"node": flame, "pos": pos, "rot": rot, "scale": scale, "seed": float(absi(String(w.get("seed", 0)).hash()) % 100) / 100.0})
					_column(pos + rot * ((Works.CONVERTER_SMOKE + Vector3(0.0, 0.06, 0.02)) * scale), 0.1, 22, 5.0, false, scale)
			"generator_house":
				if working:
					_column(pos + rot * (Works.GENERATOR_SMOKE * scale), 0.06, 12, 5.0, false, scale)
			"gasworks":
				if working:
					_column(pos + rot * (Works.GAS_SMOKE * scale), 0.06, 12, 5.5, false, scale)
			"waterworks":
				if working:
					_column(pos + rot * (Works.PUMP_SMOKE * scale), 0.05, 8, 4.0, true, scale)
			"haze":
				# the strength is the town's pollution reading; none below 8 (a clean town has no haze)
				var strength := float(w.get("strength", 0))
				if strength >= 8.0 and columns.size() < MAX_COLUMNS:
					var hz: GPUParticles3D = smoke_factory.call()
					haze(hz, 5 + int(strength / 12.0), strength)
					(hz.draw_pass_1 as QuadMesh).material = haze_material
					hz.position = pos + Vector3(0.0, 0.2, 0.0)
					holder.add_child(hz)
					columns.append({"smoke": hz})
			"train":
				var tpts: Array = w.path
				if tpts.size() >= 2:
					var tlen := 0.0
					for i in tpts.size() - 1:
						tlen += (tpts[i + 1] as Vector3).distance_to(tpts[i] as Vector3)
					if tlen > 0.3:
						var nodes: Array = []
						for mesh_name in ["locomotive", "wagon_coal", "wagon_goods", "wagon_coal"]:
							var vehicle := MeshInstance3D.new()
							vehicle.mesh = b.kit.get_mesh(mesh_name)
							vehicle.material_override = b.mats.prop
							vehicle.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
							holder.add_child(vehicle)
							nodes.append(vehicle)
						var tsmoke: GPUParticles3D = null
						if String(w.state) == "work" and columns.size() < MAX_COLUMNS:
							tsmoke = smoke_factory.call()
							soot(tsmoke, 0.06, 14, 3.0)
							(tsmoke.draw_pass_1 as QuadMesh).material = soot_material
							holder.add_child(tsmoke)
							columns.append({"smoke": tsmoke})
						# a standing train (idle, or halted before a cut) waits at `rest` (a distance along the line); a running one shuttles end to end
						trains.append({"nodes": nodes, "smoke": tsmoke, "path": tpts, "length": tlen, "moving": String(w.state) == "work", "rest": float(w.get("rest", tlen)),
							"phase": float(absi(String(w.get("seed", 0)).hash()) % 100) / 100.0})
			"coach":
				var cpts: Array = w.path
				if working and cpts.size() >= 2:
					var clen := 0.0
					for i in cpts.size() - 1:
						clen += (cpts[i + 1] as Vector3).distance_to(cpts[i] as Vector3)
					if clen > 0.01:
						# a one-instance MultiMesh, so the body takes the owner's colour from the instance's custom data like every other prop (a plain MeshInstance3D has none)
						var cmm := MultiMesh.new()
						cmm.transform_format = MultiMesh.TRANSFORM_3D
						cmm.use_custom_data = true
						cmm.mesh = b.kit.get_mesh("coach")
						cmm.instance_count = 1
						cmm.set_instance_custom_data(0, w.get("tint", Color(1, 1, 1, 0.5)))
						var coach := MultiMeshInstance3D.new()
						coach.multimesh = cmm
						coach.material_override = b.mats.prop
						coach.extra_cull_margin = 2.5
						coach.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
						holder.add_child(coach)
						coaches.append({"node": coach, "path": cpts, "length": clen, "phase": float(absi(String(w.get("seed", 0)).hash()) % 100) / 100.0})
			"barge":
				var pts: Array = w.path
				if working and pts.size() >= 2:
					var length := 0.0
					for i in pts.size() - 1:
						length += (pts[i + 1] as Vector3).distance_to(pts[i] as Vector3)
					if length > 0.01:
						var barge := MeshInstance3D.new()
						barge.mesh = b.kit.get_mesh("barge_coal")
						barge.material_override = b.mats.prop
						barge.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
						holder.add_child(barge)
						var man := MeshInstance3D.new()
						man.mesh = b.kit.get_mesh("person_bargeman")
						man.material_override = b.mats.prop
						holder.add_child(man)
						barges.append({"node": barge, "man": man, "path": pts, "length": length, "phase": float(absi(String(w.get("seed", 0)).hash()) % 100) / 100.0})

func _column(at: Vector3, lift: float, amount: int, lifetime: float, is_steam: bool, scale: float, dark: bool = true, material: ShaderMaterial = null) -> void:
	if columns.size() >= MAX_COLUMNS:
		return
	var smoke: GPUParticles3D = smoke_factory.call()
	if is_steam:
		steam(smoke, lift * scale, amount)
		(smoke.draw_pass_1 as QuadMesh).material = steam_material
	elif dark:
		soot(smoke, lift * scale, amount, lifetime)
		(smoke.draw_pass_1 as QuadMesh).material = material if material != null else soot_material
		if material == dust_material:
			(smoke.draw_pass_1 as QuadMesh).size = Vector2(0.1, 0.1)       # dust is a small cloud, not a column
	else:
		M7SignalRig.thicken_smoke(smoke, lift * scale, amount, lifetime)
	smoke.position = at
	holder.add_child(smoke)
	columns.append({"smoke": smoke})

## Where a point `distance` along a polyline is, and which way the line runs there.
static func _along(pts: Array, distance: float) -> Array:
	var left := distance
	for i in pts.size() - 1:
		var a: Vector3 = pts[i]
		var c: Vector3 = pts[i + 1]
		var seg := a.distance_to(c)
		if left <= seg or i == pts.size() - 2:
			var t := clampf(left / maxf(seg, 0.0001), 0.0, 1.0)
			return [a.lerp(c, t), (c - a).normalized()]
		left -= seg
	return [pts[0], Vector3.RIGHT]

## Turns the wheels and rocks the beams for `seconds` of render time (the render tick * 0.1 in a match, the wall clock in the gallery).
func update(seconds: float) -> void:
	for wh in wheels:
		var rot: Basis = wh.rot
		var s: float = wh.scale
		var angle := seconds * WHEEL_SPEED * float(wh.spin)
		(wh.node as MeshInstance3D).transform = Transform3D(rot * Basis.from_scale(Vector3.ONE * s) * Basis(wh.get("axis", Vector3.BACK), angle), (wh.pos as Vector3) + rot * ((wh.hub as Vector3) * s))
	for bg in barges:
		var u := fposmod(seconds * BARGE_SPEED / float(bg.length) + float(bg.phase), 2.0)
		var forward := u <= 1.0
		var frac := u if forward else 2.0 - u
		var at: Array = _along(bg.path, frac * float(bg.length))
		var dir: Vector3 = at[1] if forward else -(at[1] as Vector3)
		var yaw := atan2(dir.x, dir.z)
		var pos2: Vector3 = at[0]
		(bg.node as MeshInstance3D).transform = Transform3D(Basis(Vector3.UP, yaw), pos2)
		(bg.man as MeshInstance3D).transform = Transform3D(Basis(Vector3.UP, yaw), pos2 + Basis(Vector3.UP, yaw) * Vector3(0.0, 0.03, -0.07))
	for ch in coaches:
		var cu := fposmod(seconds * COACH_SPEED / float(ch.length) + float(ch.phase), 2.0)
		var cfwd := cu <= 1.0
		var cfrac := cu if cfwd else 2.0 - cu
		var cat: Array = _along(ch.path, cfrac * float(ch.length))
		var cdir: Vector3 = cat[1] if cfwd else -(cat[1] as Vector3)
		(ch.node as MultiMeshInstance3D).multimesh.set_instance_transform(0, Transform3D(Basis(Vector3.UP, atan2(cdir.x, cdir.z)) * Basis.from_scale(Vector3.ONE * COACH_SCALE), cat[0]))
	for tr in trains:
		var dist: float = float(tr.rest)
		var forward := true
		if tr.moving:
			var tu := fposmod(seconds * TRAIN_SPEED / float(tr.length) + float(tr.phase), 2.0)
			forward = tu <= 1.0
			dist = (tu if forward else 2.0 - tu) * float(tr.length)
		var sgn := 1.0 if forward else -1.0
		var head: Array = _along(tr.path, dist)
		var hdir: Vector3 = head[1] if forward else -(head[1] as Vector3)
		var tn: Array = tr.nodes
		(tn[0] as MeshInstance3D).transform = Transform3D(Basis(Vector3.UP, atan2(hdir.x, hdir.z)), head[0])
		for k in TRAIN_OFFSETS.size():
			var wd := clampf(dist - sgn * float(TRAIN_OFFSETS[k]), 0.0, float(tr.length))
			var wa: Array = _along(tr.path, wd)
			var wdir: Vector3 = wa[1] if forward else -(wa[1] as Vector3)
			(tn[k + 1] as MeshInstance3D).transform = Transform3D(Basis(Vector3.UP, atan2(wdir.x, wdir.z)), wa[0])
		if tr.smoke != null:
			(tr.smoke as GPUParticles3D).position = (head[0] as Vector3) + Basis(Vector3.UP, atan2(hdir.x, hdir.z)) * Land.LOCO_SMOKE
	for fl in flames:
		var fs: float = fl.scale
		var ph: float = float(fl.seed) * TAU
		# two beats and a fast shimmer, so the plume gutters rather than pulses
		var tall := 1.0 + 0.28 * sin(seconds * 9.0 + ph) + 0.16 * sin(seconds * 23.0 + ph * 2.3) + 0.1 * sin(seconds * 4.1 + ph * 0.7)
		var wide := 1.0 - 0.12 * sin(seconds * 9.0 + ph) + 0.08 * sin(seconds * 17.0 + ph)
		var rot3: Basis = fl.rot
		(fl.node as MeshInstance3D).transform = Transform3D(rot3 * Basis.from_scale(Vector3(wide, tall, wide) * fs), (fl.pos as Vector3) + rot3 * (Works.CONVERTER_SMOKE * fs))
	for bm in beams:
		var rot2: Basis = bm.rot
		var s2: float = bm.scale
		var angle2 := BEAM_SWING * sin(TAU * (seconds / BEAM_PERIOD + float(bm.phase)))
		(bm.node as MeshInstance3D).transform = Transform3D(rot2 * Basis.from_scale(Vector3.ONE * s2) * Basis(Vector3.BACK, angle2), (bm.pos as Vector3) + rot2 * ((bm.pivot as Vector3) * s2))
