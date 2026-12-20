## What moves in the Modern age's works: smoke over the power stations and the refinery's heater, the pumpjack's rocking beam, the refinery flare's flicker, and the cars and
## trucks that stream along a highway, docs/MVP/47 §4.1, §4.2, §5.2 and §7.
##
## The still pieces are the meshes of the Modern art modules, laid out with the town; this rig adds their moving parts (smoke, pumpjacks, air traffic, city glow, mast pulses, radar sweep and rocket launch).
## It is given a list of works, each {kind, pos, yaw, scale, state, seed} (state: work or idle), highway routes with vehicle counts, and operational air routes. It animates only the works whose state is `work`: an idle works stands still and gives no smoke, flame or
## traffic (docs/MVP/47 rule 2). Everything is a pure function of the time handed to `update`, so pause, speed and loading all work and nothing is stored.
##
## ModernFrame supplies the viewer-owned operational highway and airfield links in a live match; the Modern gallery feeds it a demo list (LowPoly3DView.show_modern_gallery) and drives it
## from the wall clock so the motion can be photographed on a paused match.
##
## Budgets (docs/MVP/47 §10): at most one smoke column per working works and MAX_COLUMNS in the whole scene; vehicles are two MultiMeshes per highway (cars and trucks), at most
## MAX_VEHICLES in the whole scene, and beyond the cap the later highways thin out rather than pop.
class_name M7ModernRig
extends RefCounted

const MAX_COLUMNS := 40
const MAX_VEHICLES := 96
const MAX_AIRCRAFT := 8             # aircraft in flight in the whole scene (docs/MVP/47 §10)
const AIRCRAFT_SCALE := 1.5         # the token is 0.17 long; this makes it a small airliner over a hex
const AIRCRAFT_SPEED := 0.55        # world units per second along a route's ground track
const VEHICLE_SCALE := 1.7          # the car mesh is 0.07 long; this makes it a road vehicle beside a hex, in a 0.15-wide highway's lane
const CAR_SPEED := 0.45             # world units per second along a highway
const TRUCK_SPEED := 0.32
const DECK_HEIGHT := 0.007          # the highway deck's top, where wheels stand
const Power := preload("res://Renderer/LowPoly3D/Scripts/art_mod_power.gd")
const Oil := preload("res://Renderer/LowPoly3D/Scripts/art_mod_oil.gd")
const Land := preload("res://Renderer/LowPoly3D/Scripts/art_mod_land.gd")
const City := preload("res://Renderer/LowPoly3D/Scripts/art_mod_city.gd")
const Works := preload("res://Renderer/LowPoly3D/Scripts/art_mod_works.gd")
const War := preload("res://Renderer/LowPoly3D/Scripts/art_mod_war.gd")
const LAUNCH_HOLD := 3.0            # seconds of a launch from ignition (1.5) to lift-off: the rocket stands in its flame and a cloud builds at the pad
const LAUNCH_END := 11.5            # seconds into a launch when the rocket has left the screen
const RADAR_PERIOD := 5.0           # seconds per turn of a radar's dish
const MAST_BLINK_PERIOD := 1.2      # seconds per blink of the mast's warning lamp
const MAST_PULSE_PERIOD := 2.6      # seconds per radio pulse ring, a second ring half a period behind
const GRID_PULSE_SPEED := 0.65      # world units per second along a powered line
const GRID_PULSE_SIDE := 0.04       # offset from the span axis onto one of the upper wires
const GRID_PULSE_HEIGHT := 0.262    # upper wire above the pylon base (the wire sags slightly between pylons)
const GLOW_SIZE := 1.05             # a city glow's billboard size at strength 100
const Discovery := preload("res://Renderer/LowPoly3D/Scripts/discovery_rig.gd")   # its smoke recipes (soot, steam) are shared
const MODERN_KINDS := ["power_coal", "power_oil", "oil_well", "refinery", "assembly_hall", "fertilizer_works", "aluminium_works", "arc_furnace", "broadcast_mast", "reactor", "enrichment_works_own", "radar", "launch", "glow", "traffic", "air", "grid_pulse"]

var b                              # the M7WorldBuilder
var parent: Node3D
var smoke_factory: Callable
var holder: Node3D
var beams: Array = []              # {node, pos, rot, scale, phase}: a pumpjack's walking beam rocking about its pivot
var flames: Array = []             # {node, pos, rot, scale, seed}: the refinery's flare, flickering in height and width
var roads: Array = []              # {cars, trucks, path, length, items}: instanced vehicles on a highway; items = [{truck, index, speed, phase, dir}]
var launches: Array = []           # {rocket, flame, ground, trail, pos, rot, scale, t0, loop}: the owner's rocket on its pad, lighting, rising and gone (docs/MVP/47 §4.8, P2)
var dishes: Array = []             # {node, pos, rot, scale, phase}: a working radar's dish turning about its pivot
var masts: Array = []              # {lamp, rings, pos, rot, scale, phase}: a working broadcast mast's blinking lamp and its two radio pulse rings
var glows: Array = []              # {node}: a city's night glow, a soft additive billboard over a lit town; visible only at night
var grid_pulses: Array = []        # {node, path, length, phase}: a light travelling on a powered grid wire; visible only at night
var flights: Array = []            # {node, path, length, alt, items}: instanced aircraft shuttling over an air route; items = [{index, phase, speed}]
var columns: Array = []            # {smoke}
var vehicles := 0                  # vehicles instanced so far this sync, against MAX_VEHICLES
var aircraft := 0                  # aircraft instanced so far this sync, against MAX_AIRCRAFT
var soot_material: ShaderMaterial  # the shared smoke shader set near-black (it ignores a particle's own colour)
var steam_material: ShaderMaterial # and white
var launch_clock := -1.0           # a capture holds every launch at this time (>= 0)
var night := false                 # the dev night look (and the KEY-8 and KEY-9 Moments) is on: city glows show
var glow_texture: GradientTexture2D # the soft radial falloff every glow shares
var grid_pulse_material: StandardMaterial3D
var grid_pulse_mesh: SphereMesh
var nav_light_mesh: SphereMesh
var nav_red_material: StandardMaterial3D
var nav_green_material: StandardMaterial3D
var demo := false                  # the gallery drives the rig from the wall clock, the game from the render tick
var signature := -1

func _init(builder, parent_node: Node3D, smoke_maker: Callable) -> void:
	b = builder
	parent = parent_node
	smoke_factory = smoke_maker
	soot_material = _tinted(Color(0.2, 0.19, 0.19))
	steam_material = _tinted(Color(0.97, 0.98, 1.0))

## A copy of the world's smoke material with its colour changed; the shared shader (smoke.gdshader) is left as it is, so no older render changes.
func _tinted(col: Color) -> ShaderMaterial:
	var m := (b.mats.smoke as ShaderMaterial).duplicate() as ShaderMaterial
	m.set_shader_parameter("smoke_col", col)
	return m

func _clear() -> void:
	if holder != null:
		holder.queue_free()
	holder = Node3D.new()
	holder.name = "ModernWorks"
	parent.add_child(holder)
	beams.clear()
	flames.clear()
	masts.clear()
	dishes.clear()
	launches.clear()
	glows.clear()
	grid_pulses.clear()
	roads.clear()
	flights.clear()
	columns.clear()
	vehicles = 0
	aircraft = 0

## Rebuilds the moving parts for a list of works. `works` entries: {kind, pos: Vector3, yaw: float, scale: float, state: String, seed: String}; a highway also carries path, cars, trucks, tint.
func sync(works: Array) -> void:
	var sig := hash(works)             # every field of every work, so any change rebuilds
	if sig == signature:
		return
	signature = sig
	_clear()
	if not works.is_empty():
		b.kit.ensure_modern()
	for w in works:
		# Some view-only cues (for example, the city's night glow) have no operational state.
		var working := str(w.get("state", "")) == "work"
		var rot := M7WorldBuilder.rot_y(float(w.get("yaw", 0.0)))
		var scale := float(w.get("scale", 1.0))
		var pos: Vector3 = w.get("pos", Vector3.ZERO)
		var phase := float(absi(str(w.get("seed", "")).hash()) % 100) / 100.0
		match str(w.get("kind", "")):
			"power_generic":
				if working:
					_column(pos + rot * (Power.STATION_SMOKE * scale), 0.08, 14, 5.0, false, scale)
			"power_coal":
				if working:
					_column(pos + rot * (Power.STATION_SMOKE * scale), 0.1, 26, 6.5, true, scale)
					_column(pos + rot * (Power.STATION_SMOKE_B * scale), 0.1, 22, 6.0, true, scale)
			"power_oil":
				if working:
					_column(pos + rot * (Power.STATION_SMOKE * scale), 0.08, 14, 5.0, false, scale)
			"oil_well":
				if working:
					var beam := MeshInstance3D.new()
					beam.mesh = b.kit.get_mesh("pumpjack_beam")
					beam.material_override = b.mats.prop
					beam.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
					holder.add_child(beam)
					beams.append({"node": beam, "pos": pos, "rot": rot, "scale": scale, "phase": phase})
			"refinery":
				if working:
					var flame := MeshInstance3D.new()
					flame.mesh = b.kit.get_mesh("refinery_flame")
					flame.material_override = b.mats.prop
					holder.add_child(flame)
					flames.append({"node": flame, "pos": pos, "rot": rot, "scale": scale, "seed": phase})
					_column(pos + rot * (Oil.REFINERY_SMOKE * scale), 0.06, 10, 4.5, false, scale)
			"assembly_hall":
				if working:
					_column(pos + rot * (City.ASSEMBLY_SMOKE * scale), 0.06, 10, 4.0, false, scale, true)
			"fertilizer_works":
				if working:
					_column(pos + rot * (Works.FERT_VENT * scale), 0.05, 8, 4.0, false, scale, true)
			"aluminium_works":
				if working:
					_column(pos + rot * (Works.ALU_SMOKE * scale), 0.07, 12, 5.0, false, scale)
			"arc_furnace":
				if working:
					_column(pos + rot * (Works.ARC_SMOKE * scale), 0.08, 20, 5.5, true, scale)
			"broadcast_mast":
				if working:
					_add_mast(pos, rot, scale, phase)
			"reactor":
				if working:
					# two plumes of white steam over the cooling towers (the second tower stands 0.12 right and 0.03 forward of the first, a little shorter)
					_column(pos + rot * (Power.REACTOR_STEAM * scale), 0.07, 14, 5.0, false, scale, true)
					_column(pos + rot * ((Power.REACTOR_STEAM + Vector3(0.12, -0.022, 0.03)) * scale), 0.06, 10, 4.5, false, scale, true)
			"enrichment_works_own":
				if working:
					_column(pos + rot * (Works.ENRICH_VENT * scale), 0.04, 6, 3.5, false, scale, true)
			"radar":
				if working:
					var dish := MeshInstance3D.new()
					dish.mesh = b.kit.get_mesh("radar_dish")
					dish.material_override = b.mats.prop
					dish.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
					holder.add_child(dish)
					dishes.append({"node": dish, "pos": pos, "rot": rot, "scale": scale, "phase": phase})
			"launch":
				_add_launch(pos, rot, scale, float(w.get("t0", 0.0)), float(w.get("loop", 0.0)))
			"glow":
				_add_glow(pos, float(w.get("strength", 60)))
			"grid_pulse":
				_add_grid_pulse(w, working, phase)
			"traffic":
				_add_road(w, working)
			"air":
				_add_flight(w, working)

## Cars and trucks on a highway: one MultiMesh each, a vehicle to a lane going one way or the other, every one's place a pure function of the clock.
func _add_road(w: Dictionary, working: bool) -> void:
	var pts: Array = w.get("path", [])
	if not working or pts.size() < 2:
		return
	var length := 0.0
	for i in pts.size() - 1:
		length += (pts[i + 1] as Vector3).distance_to(pts[i] as Vector3)
	if length < 0.3:
		return
	var want_cars := int(w.get("cars", 0))
	var want_trucks := int(w.get("trucks", 0))
	var room := maxi(0, MAX_VEHICLES - vehicles)
	want_cars = mini(want_cars, room)
	want_trucks = mini(want_trucks, room - want_cars)
	if want_cars + want_trucks <= 0:
		return
	vehicles += want_cars + want_trucks
	var tint: Color = w.get("tint", Color(1, 1, 1, 0.5))
	var seed_phase := float(absi(String(w.get("seed", 0)).hash()) % 100) / 100.0
	var items: Array = []
	var cars_mm := _vehicle_mm("mod_car", want_cars, tint)
	var trucks_mm := _vehicle_mm("mod_truck", want_trucks, tint)
	for i in want_cars:
		items.append({"truck": false, "index": i, "speed": CAR_SPEED * (0.9 + 0.2 * fposmod(seed_phase * 7.0 + float(i) * 0.37, 1.0)), "phase": fposmod(seed_phase + float(i) * 0.382, 1.0), "dir": 1.0 if i % 2 == 0 else -1.0})
	for i in want_trucks:
		items.append({"truck": true, "index": i, "speed": TRUCK_SPEED * (0.9 + 0.2 * fposmod(seed_phase * 5.0 + float(i) * 0.53, 1.0)), "phase": fposmod(seed_phase + 0.19 + float(i) * 0.5, 1.0), "dir": 1.0 if i % 2 == 1 else -1.0})
	roads.append({"cars": cars_mm, "trucks": trucks_mm, "path": pts, "length": length, "items": items})

## A working broadcast mast: a red warning lamp on its cap that blinks, and two thin rings that spread out from the cap and thin away, half a period apart.
func _add_mast(pos: Vector3, rot: Basis, scale: float, phase: float) -> void:
	var lamp := MeshInstance3D.new()
	lamp.mesh = b.kit.get_mesh("mast_lamp")
	lamp.material_override = b.mats.prop
	holder.add_child(lamp)
	var rings: Array = []
	for k in 2:
		var ring := MeshInstance3D.new()
		ring.mesh = b.kit.get_mesh("mast_ring")
		ring.material_override = b.mats.prop
		holder.add_child(ring)
		rings.append(ring)
	masts.append({"lamp": lamp, "rings": rings, "pos": pos, "rot": rot, "scale": scale, "phase": phase})

## The owner's rocket launch: a rocket standing on the pad (the pad drawn is `launch_pad_launched`, without its own rocket), an exhaust flame under it, a cloud at the pad's base and a trail behind it.
func _add_launch(pos: Vector3, rot: Basis, scale: float, t0: float, loop: float) -> void:
	var rocket := MeshInstance3D.new()
	rocket.mesh = b.kit.get_mesh("mod_rocket")
	rocket.material_override = b.mats.prop
	rocket.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
	holder.add_child(rocket)
	var flame := MeshInstance3D.new()
	flame.mesh = b.kit.get_mesh("rocket_flame")
	flame.material_override = b.mats.prop
	flame.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	holder.add_child(flame)
	var ground: GPUParticles3D = null
	var trail: GPUParticles3D = null
	if columns.size() + 2 <= MAX_COLUMNS:
		ground = smoke_factory.call()
		Discovery.steam(ground, 0.04 * scale, 40)
		(ground.draw_pass_1 as QuadMesh).material = steam_material
		(ground.draw_pass_1 as QuadMesh).size = Vector2(0.4, 0.4)
		ground.emitting = false
		ground.position = pos + rot * (Vector3(0.0, 0.03, 0.0) * scale)
		holder.add_child(ground)
		trail = smoke_factory.call()
		Discovery.steam(trail, 0.01, 30)
		(trail.draw_pass_1 as QuadMesh).material = steam_material
		trail.emitting = false
		holder.add_child(trail)
		columns.append({"smoke": ground})
		columns.append({"smoke": trail})
	launches.append({"rocket": rocket, "flame": flame, "ground": ground, "trail": trail, "pos": pos, "rot": rot, "scale": scale, "t0": t0, "loop": loop})

## A city's night glow: one soft warm billboard over a lit town (a skyscraper, a suburb, a lit grid link); it exists always and shows only while the night look is on.
func _add_glow(pos: Vector3, strength: float) -> void:
	if glow_texture == null:
		var gradient := Gradient.new()
		gradient.set_color(0, Color(1.0, 0.78, 0.45, 0.6))
		gradient.set_color(1, Color(1.0, 0.7, 0.35, 0.0))
		gradient.add_point(0.4, Color(1.0, 0.74, 0.4, 0.2))   # a long soft tail, so the glow washes the sky over a town without hiding it
		glow_texture = GradientTexture2D.new()
		glow_texture.gradient = gradient
		glow_texture.fill = GradientTexture2D.FILL_RADIAL
		glow_texture.fill_from = Vector2(0.5, 0.5)
		glow_texture.fill_to = Vector2(1.0, 0.5)
		glow_texture.width = 128
		glow_texture.height = 128
	var quad := QuadMesh.new()
	var size := GLOW_SIZE * clampf(strength / 100.0, 0.2, 1.4)
	quad.size = Vector2(size, size)
	var mat := StandardMaterial3D.new()
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mat.blend_mode = BaseMaterial3D.BLEND_MODE_ADD
	mat.billboard_mode = BaseMaterial3D.BILLBOARD_ENABLED
	mat.albedo_texture = glow_texture
	mat.albedo_color = Color(1, 1, 1, clampf(0.2 + strength / 300.0, 0.2, 0.55))
	mat.disable_receive_shadows = true
	mat.no_depth_test = false
	quad.material = mat
	var node := MeshInstance3D.new()
	node.mesh = quad
	node.position = pos + Vector3(0.0, 0.42, 0.0)
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.visible = night
	holder.add_child(node)
	glows.append({"node": node})

## Turns the glows on and off with the night look (the view calls this from set_dev_night).
func set_night(on: bool) -> void:
	night = on
	for g in glows:
		(g.node as MeshInstance3D).visible = on
	for pulse in grid_pulses:
		(pulse.node as MeshInstance3D).visible = on
	for flight in flights:
		(flight.nav_red as MultiMeshInstance3D).visible = on
		(flight.nav_green as MultiMeshInstance3D).visible = on

## One small emissive bead follows the merged pylon span's upper wire. The data path is added only for a viewer-owned link with positive delivered grid coverage.
func _add_grid_pulse(w: Dictionary, working: bool, phase: float) -> void:
	var pts: Array = w.get("path", [])
	if not working or pts.size() < 2:
		return
	var length := 0.0
	for i in pts.size() - 1:
		length += (pts[i + 1] as Vector3).distance_to(pts[i] as Vector3)
	if length < 0.3:
		return
	if grid_pulse_material == null:
		grid_pulse_material = StandardMaterial3D.new()
		grid_pulse_material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		grid_pulse_material.emission_enabled = true
		grid_pulse_material.albedo_color = Color("#9af4ff")
		grid_pulse_material.emission = Color("#46dfff")
		grid_pulse_material.emission_energy_multiplier = 1.8
		grid_pulse_material.disable_receive_shadows = true
	if grid_pulse_mesh == null:
		grid_pulse_mesh = SphereMesh.new()
		grid_pulse_mesh.radius = 0.018
		grid_pulse_mesh.height = 0.036
		grid_pulse_mesh.radial_segments = 8
		grid_pulse_mesh.rings = 4
		grid_pulse_mesh.material = grid_pulse_material
	var node := MeshInstance3D.new()
	node.mesh = grid_pulse_mesh
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.visible = night
	holder.add_child(node)
	grid_pulses.append({"node": node, "path": pts, "length": length, "phase": phase})

## Aircraft over an air route: one MultiMesh, each aircraft shuttling end to end on the route's ground track, climbing from one airfield and descending into the other along a sine arc.
func _add_flight(w: Dictionary, working: bool) -> void:
	var pts: Array = w.get("path", [])
	if not working or pts.size() < 2:
		return
	var length := 0.0
	for i in pts.size() - 1:
		length += (pts[i + 1] as Vector3).distance_to(pts[i] as Vector3)
	if length < 0.8:
		return
	var want := mini(int(w.get("planes", 1)), MAX_AIRCRAFT - aircraft)
	if want <= 0:
		return
	aircraft += want
	var tint: Color = w.get("tint", Color(1, 1, 1, 0.5))
	var seed_phase := float(absi(String(w.get("seed", 0)).hash()) % 100) / 100.0
	var node := _vehicle_mm("mod_aircraft", want, tint)
	var nav_red := _nav_light_mm(want, Color("#ff4a55"), true)
	var nav_green := _nav_light_mm(want, Color("#45f2a0"), false)
	var items: Array = []
	for i in want:
		items.append({"index": i, "phase": fposmod(seed_phase + float(i) * 0.5, 2.0), "speed": AIRCRAFT_SPEED * (0.92 + 0.16 * fposmod(seed_phase * 3.0 + float(i) * 0.41, 1.0))})
	flights.append({"node": node, "nav_red": nav_red, "nav_green": nav_green, "path": pts, "length": length, "alt": clampf(length * 0.14, 0.12, 0.7), "items": items})

## Navigation lamps share one small emissive MultiMesh per colour and route; they are hidden in daylight and follow the corresponding aircraft instances.
func _nav_light_mm(count: int, color: Color, red: bool) -> MultiMeshInstance3D:
	if nav_light_mesh == null:
		nav_light_mesh = SphereMesh.new()
		nav_light_mesh.radius = 0.008
		nav_light_mesh.height = 0.016
		nav_light_mesh.radial_segments = 8
		nav_light_mesh.rings = 4
	var material := nav_red_material if red else nav_green_material
	if material == null:
		material = StandardMaterial3D.new()
		material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		material.emission_enabled = true
		material.albedo_color = color
		material.emission = color
		material.emission_energy_multiplier = 2.2
		material.disable_receive_shadows = true
		if red:
			nav_red_material = material
		else:
			nav_green_material = material
	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.mesh = nav_light_mesh
	mm.instance_count = count
	var node := MultiMeshInstance3D.new()
	node.multimesh = mm
	node.material_override = material
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.visible = night
	holder.add_child(node)
	return node

## A MultiMesh instance of one vehicle mesh, `count` instances, each carrying the owner's colour as its custom data like every other prop; null for a count of zero.
func _vehicle_mm(mesh_name: String, count: int, tint: Color) -> MultiMeshInstance3D:
	if count <= 0:
		return null
	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.use_custom_data = true
	mm.mesh = b.kit.get_mesh(mesh_name)
	mm.instance_count = count
	for i in count:
		mm.set_instance_custom_data(i, tint)
	var node := MultiMeshInstance3D.new()
	node.multimesh = mm
	node.material_override = b.mats.prop
	node.extra_cull_margin = 2.5
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
	holder.add_child(node)
	return node

func _column(at: Vector3, lift: float, amount: int, lifetime: float, dark: bool, scale: float, steam: bool = false) -> void:
	if columns.size() >= MAX_COLUMNS:
		return
	var smoke: GPUParticles3D = smoke_factory.call()
	if steam:
		Discovery.steam(smoke, lift * scale, amount)
		(smoke.draw_pass_1 as QuadMesh).material = steam_material
	elif dark:
		Discovery.soot(smoke, lift * scale, amount, lifetime)
		(smoke.draw_pass_1 as QuadMesh).material = soot_material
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

## Rocks the beams, flickers the flares and moves the vehicles for `seconds` of render time (the render tick * 0.1 in a match, the wall clock in the gallery).
func update(seconds: float) -> void:
	for bm in beams:
		var rot: Basis = bm.rot
		var s: float = bm.scale
		# a pumpjack nods slowly; the stroke is a little slower going up than coming down
		var cycle := fposmod(seconds / 3.4 + float(bm.phase), 1.0)
		var swing := Oil.PUMPJACK_SWING * (sin(TAU * cycle) + 0.18 * sin(TAU * cycle * 2.0))
		(bm.node as MeshInstance3D).transform = Transform3D(rot * Basis.from_scale(Vector3.ONE * s) * Basis(Vector3.RIGHT, swing), (bm.pos as Vector3) + rot * (Oil.PUMPJACK_PIVOT * s))
	for ln in launches:
		var lt: float = (seconds if launch_clock < 0.0 else launch_clock) - float(ln.t0)
		if float(ln.loop) > 0.0:
			lt = fposmod(lt, float(ln.loop))
		var lrot: Basis = ln.rot
		var lsc: float = ln.scale
		var base: Vector3 = (ln.pos as Vector3) + lrot * (Vector3(0.0, 0.013, 0.0) * lsc)
		var rocket := ln.rocket as MeshInstance3D
		var flame := ln.flame as MeshInstance3D
		var up := maxf(lt - LAUNCH_HOLD, 0.0)
		# the climb accelerates, and the rocket leans over a little as it goes (a gravity turn); it is gone once out of the screen
		var height := 0.02 * pow(up, 2.6)
		var lean := clampf(up * 0.07, 0.0, 0.5)
		var shown := lt >= 0.0 and lt < LAUNCH_END
		rocket.visible = shown
		var at := base + lrot * (Vector3(sin(lean) * height * 0.3, height, 0.0) * lsc)
		rocket.transform = Transform3D(lrot * Basis(Vector3.BACK, -lean) * Basis.from_scale(Vector3.ONE * lsc), at)
		# the flame lights at 1.5 s, flickers on the pad, and grows to full as the rocket rises
		var ignite := lt >= 1.5 and shown
		flame.visible = ignite
		if ignite:
			var power := clampf((lt - 1.5) / 1.5, 0.0, 1.0) * (0.55 + 0.45 * clampf(up / 1.5, 0.0, 1.0))
			var flick := 1.0 + 0.2 * sin(seconds * 24.0) + 0.1 * sin(seconds * 41.0)
			flame.transform = Transform3D(lrot * Basis(Vector3.BACK, -lean) * Basis.from_scale(Vector3(1.0 + 0.4 * power, power * flick, 1.0 + 0.4 * power) * lsc), at + lrot * (Basis(Vector3.BACK, -lean) * Vector3(0.0, 0.06 * lsc, 0.0)))
		if ln.ground != null:
			(ln.ground as GPUParticles3D).emitting = ignite and lt < 9.0
			(ln.trail as GPUParticles3D).emitting = shown and up > 0.0
			(ln.trail as GPUParticles3D).position = at
	for dh in dishes:
		var drot: Basis = dh.rot
		var dsc: float = dh.scale
		var turn := TAU * fposmod(seconds / RADAR_PERIOD + float(dh.phase), 1.0)
		(dh.node as MeshInstance3D).transform = Transform3D(drot * Basis.from_scale(Vector3.ONE * dsc) * Basis(Vector3.UP, turn), (dh.pos as Vector3) + drot * (War.RADAR_HUB * dsc))
	for ms in masts:
		var mrot: Basis = ms.rot
		var msc: float = ms.scale
		var top: Vector3 = (ms.pos as Vector3) + mrot * (City.MAST_TOP * msc)
		# the lamp blinks on for the first third of each period
		(ms.lamp as MeshInstance3D).visible = fposmod(seconds / MAST_BLINK_PERIOD + float(ms.phase), 1.0) < 0.34
		(ms.lamp as MeshInstance3D).transform = Transform3D(mrot * Basis.from_scale(Vector3.ONE * msc), top + Vector3(0.0, 0.012 * msc, 0.0))
		for k in 2:
			var u := fposmod(seconds / MAST_PULSE_PERIOD + float(ms.phase) + 0.5 * k, 1.0)
			var ring: MeshInstance3D = ms.rings[k]
			# the ring spreads from the cap to about four times its first size, then is gone until its next turn
			ring.visible = u < 0.85
			ring.transform = Transform3D(mrot * Basis.from_scale(Vector3(1.0, 1.0, 1.0) * msc * lerpf(0.3, 3.2, u)), top)
	for fl in flames:
		var fs: float = fl.scale
		var ph: float = float(fl.seed) * TAU
		# two beats and a fast shimmer, so the flare gutters rather than pulses (as the converter's flame does)
		var tall := 1.0 + 0.3 * sin(seconds * 8.0 + ph) + 0.18 * sin(seconds * 21.0 + ph * 2.3) + 0.1 * sin(seconds * 3.7 + ph * 0.7)
		var wide := 1.0 - 0.14 * sin(seconds * 8.0 + ph) + 0.08 * sin(seconds * 15.0 + ph)
		var rot3: Basis = fl.rot
		(fl.node as MeshInstance3D).transform = Transform3D(rot3 * Basis.from_scale(Vector3(wide, tall, wide) * fs), (fl.pos as Vector3) + rot3 * (Oil.FLARE_POINT * fs))
	for pulse in grid_pulses:
		var distance := fposmod(seconds * GRID_PULSE_SPEED + float(pulse.phase) * float(pulse.length), float(pulse.length))
		var at: Array = _along(pulse.path, distance)
		var direction: Vector3 = at[1]
		var side := direction.cross(Vector3.UP).normalized()
		var shimmer := 0.004 * sin(seconds * 7.0 + float(pulse.phase) * TAU)
		(pulse.node as MeshInstance3D).position = (at[0] as Vector3) + side * GRID_PULSE_SIDE + Vector3(0.0, GRID_PULSE_HEIGHT + shimmer, 0.0)
	for fl2 in flights:
		for it in fl2.items:
			# out and back: u runs 0 to 2, the second half the return leg; the height is one sine arc over each leg
			var u := fposmod(seconds * float(it.speed) / float(fl2.length) + float(it.phase), 2.0)
			var forward := u <= 1.0
			var frac := u if forward else 2.0 - u
			var at: Array = _along(fl2.path, frac * float(fl2.length))
			var dir: Vector3 = at[1] if forward else -(at[1] as Vector3)
			var alt: float = fl2.alt
			var height := alt * sin(PI * frac)
			# the climb angle follows the arc's slope along the ground track (nose up on the way up, down on the way down)
			var slope := alt * PI * cos(PI * frac) / float(fl2.length) * (1.0 if forward else -1.0)
			var basis := Basis(Vector3.UP, atan2(dir.x, dir.z)) * Basis(Vector3.RIGHT, -atan(slope)) * Basis.from_scale(Vector3.ONE * AIRCRAFT_SCALE)
			var plane_pos := (at[0] as Vector3) + Vector3(0.0, height + 0.01, 0.0)
			fl2.node.multimesh.set_instance_transform(int(it.index), Transform3D(basis, plane_pos))
			var light_scale := Basis.from_scale(Vector3.ONE * AIRCRAFT_SCALE)
			fl2.nav_red.multimesh.set_instance_transform(int(it.index), Transform3D(light_scale, plane_pos + basis * Vector3(-0.078, 0.024, -0.018)))
			fl2.nav_green.multimesh.set_instance_transform(int(it.index), Transform3D(light_scale, plane_pos + basis * Vector3(0.078, 0.024, -0.018)))
	for rd in roads:
		for it in rd.items:
			var u := fposmod(seconds * float(it.speed) / float(rd.length) + float(it.phase), 1.0)
			var forward: bool = float(it.dir) > 0.0
			var dist := (u if forward else 1.0 - u) * float(rd.length)
			var at: Array = _along(rd.path, dist)
			var dir: Vector3 = at[1] if forward else -(at[1] as Vector3)
			# drive on the right of the direction of travel, so the two ways pass each other in their own lanes
			var side := dir.cross(Vector3.UP).normalized()
			var p: Vector3 = (at[0] as Vector3) + side * Land.LANE_OFFSET + Vector3(0.0, DECK_HEIGHT, 0.0)
			var basis := Basis(Vector3.UP, atan2(dir.x, dir.z)) * Basis.from_scale(Vector3.ONE * VEHICLE_SCALE)
			var node: MultiMeshInstance3D = rd.trucks if it.truck else rd.cars
			node.multimesh.set_instance_transform(int(it.index), Transform3D(basis, p))

## The first live aircraft's current position, for a close-up renderer capture; zero when no operational route is present.
func aircraft_focus() -> Vector3:
	for flight in flights:
		if flight.items.is_empty():
			continue
		var index := int(flight.items[0].index)
		return (flight.node as MultiMeshInstance3D).multimesh.get_instance_transform(index).origin
	return Vector3.ZERO
