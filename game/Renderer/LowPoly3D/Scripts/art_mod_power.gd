## Modern (E8) power: the power station (NRG-09), the pylon line and substation (the grid), and the dam with its reservoir (NRG-11), docs/MVP/47 §4.1, §4.3 and §5.1.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). Works face +Z, toward the village; the station is an outer work (docs/MVP/31a) that replaces the
## Industry generator house (docs/MVP/47 §3). Colours are fixed (TAG_PLAIN) except window and lamp light, which is TAG_EMISSIVE, so an idle works is the same mesh with the light taken out.
## Smoke and steam are the rig's job (modern_rig.gd), from the points below, in each mesh's own frame.
##
##   power_station_coal / _idle   a long concrete turbine hall with a row of tall windows, a taller boiler house behind it, two banded stacks (`STATION_SMOKE` on the first), a coal heap with a conveyor
##                                gantry, and a switchyard at the front-left: a gantry over three transformer boxes; working: windows lit
##   power_station_oil / _idle    the same hall and switchyard, one banded stack, and two round fuel tanks with a pipe run instead of the heap and conveyor
##   pylon_span                   a lattice pylon with two crossarms and three insulators on each, and the six wires sagging to where the next pylon stands `PYLON_SPAN` along +Z
##   substation                   a small fenced yard at the town edge: two transformer boxes, a gantry and the line's last pylon head
##   dam / dam_dry                a curved concrete wall across a gorge with a crest road, three spillway gates and a powerhouse at its foot; `dam`: white water pours over the gates, `dam_dry`: shut
##   reactor / reactor_idle      a white containment dome on a squat base with a turbine hall, a tall vent stack and two hyperbolic cooling towers (`REACTOR_STEAM` over the first), inside a security fence with
##                                a gate; working: the hall's windows lit and the rig's steam over the towers; idle: dark and still
##   reactor_melted              the same site after a meltdown (docs/MVP/47 §4.4): the dome greyed and cracked open at the top, the hall dark, a few embers glowing in the breach, no towers' steam
##   reservoir_water              a flat blue lake on the drowned tiles, a 16-sided plate with a pale shallow rim (about 0.56 by 0.44), its centre 0.5 behind the dam wall
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE

const STACK_RED := Color("#b8473a")
const COAL := Color("#26262b")
const COAL_DARK := Color("#17171a")
const STEEL := Color("#6b7380")
const STEEL_DARK := Color("#454b55")
const TANK := Color("#c9ced4")
const INSULATOR := Color("#8fd0c4")
const WIRE := Color("#2c2f35")
const WATER := Color("#5a93bd")
const WATER_DARK := Color("#3a76a6")
const FOAM := Color("#eef4f8")
const ROCK := Color("#7a766c")
const ROCK_DARK := Color("#5a564e")
const FENCE := Color("#8a9097")

# where smoke leaves the station and the pylon line's geometry, in each mesh's own frame (the single source a rig and the placement read)
const STATION_SMOKE := Vector3(0.115, 0.335, -0.06)     # the first stack's top (coal and oil)
const STATION_SMOKE_B := Vector3(0.175, 0.335, -0.06)   # the second stack (coal only)
const PYLON_SPAN := 0.9                                  # a pylon's distance to the next along +Z
const PYLON_TOP := 0.3                                   # the height of the pylon's top crossarm
const REACTOR_STEAM := Vector3(0.17, 0.27, -0.09)       # the first cooling tower's mouth (the second stands beside it)
const DAM_SPILL := Vector3(0.0, 0.2, 0.0)                # the middle of the spillway gates' crest (where the white water starts)

static func build(kit) -> void:
	kit.meshes["power_station_coal"] = _station(kit, true, true)
	kit.meshes["power_station_coal_idle"] = _station(kit, true, false)
	kit.meshes["power_station_oil"] = _station(kit, false, true)
	kit.meshes["power_station_oil_idle"] = _station(kit, false, false)
	kit.meshes["power_station_generic"] = _station_generic(kit, true)
	kit.meshes["power_station_generic_idle"] = _station_generic(kit, false)
	kit.meshes["pylon_span"] = _pylon_span(kit)
	kit.meshes["substation"] = _substation(kit)
	kit.meshes["dam"] = _dam(kit, true)
	kit.meshes["dam_dry"] = _dam(kit, false)
	kit.meshes["reservoir_water"] = _reservoir(kit)
	kit.meshes["reactor"] = _reactor(kit, 0)
	kit.meshes["reactor_idle"] = _reactor(kit, 1)
	kit.meshes["reactor_melted"] = _reactor(kit, 2)

## A stack banded red and white, from y0 up h tall, r at the foot.
static func _banded_stack(b: M7MeshBuilder, x: float, z: float, y0: float, h: float, r: float) -> void:
	var bands := 5
	for k in bands:
		var f0 := float(k) / bands
		var f1 := float(k + 1) / bands
		var col := STACK_RED if k % 2 == 0 else P.CONCRETE_LIGHT
		b.prism(Vector3(x, y0 + h * f0, z), lerpf(r, r * 0.62, f0), lerpf(r, r * 0.62, f1), h / bands, 8, col, col)
	b.prism(Vector3(x, y0 + h, z), r * 0.66, r * 0.58, 0.006, 8, STEEL_DARK, STEEL_DARK)

## A row of tall windows along a hall's front (+Z) face, lit when working.
static func _windows(b: M7MeshBuilder, x0: float, x1: float, y: float, z: float, count: int, lit: bool) -> void:
	for k in count:
		var x := lerpf(x0, x1, (float(k) + 0.5) / count)
		if lit:
			b.tag = EMISSIVE
			b.box(Vector3(x, y, z), Vector3(0.016, 0.044, 0.003), P.GLASS_LIT)
			b.tag = PLAIN
		else:
			b.box(Vector3(x, y, z), Vector3(0.016, 0.044, 0.003), P.GLASS_BLUE.darkened(0.45))

## The switchyard: a gantry (two posts, a crossbar, insulators) over three transformer boxes on a concrete pad.
static func _switchyard(b: M7MeshBuilder, x: float, z: float) -> void:
	b.box(Vector3(x, 0.004, z), Vector3(0.16, 0.008, 0.1), P.CONCRETE_DARK, P.CONCRETE)
	for sx in [-1.0, 1.0]:
		var px: float = sx
		b.pole(Vector3(x + px * 0.06, 0.008, z - 0.02), Vector3(x + px * 0.06, 0.12, z - 0.02), 0.004, STEEL, 4)
	b.box(Vector3(x, 0.12, z - 0.02), Vector3(0.13, 0.005, 0.005), STEEL)
	for k in 3:
		var tx := x - 0.045 + 0.045 * k
		b.box(Vector3(tx, 0.026, z + 0.012), Vector3(0.034, 0.036, 0.03), STEEL_DARK, STEEL)
		b.pole(Vector3(tx, 0.044, z + 0.012), Vector3(tx, 0.06, z + 0.012), 0.0035, INSULATOR, 4)
		b.pole(Vector3(tx, 0.118, z - 0.02), Vector3(tx, 0.098, z - 0.02), 0.0025, INSULATOR, 4)

static func _station(kit, coal: bool, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3200 + (0 if coal else 20) + (0 if working else 1))
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.52, 0.008, 0.3), P.CONCRETE_DARK, P.CONCRETE)
	# the turbine hall: long and low, pale concrete with a flat roof and a ridge of skylights
	b.box(Vector3(-0.06, 0.008 + 0.045, 0.02), Vector3(0.3, 0.09, 0.14), P.CONCRETE, P.CONCRETE_LIGHT)
	b.box(Vector3(-0.06, 0.008 + 0.094, 0.02), Vector3(0.28, 0.008, 0.02), P.CONCRETE_DARK)
	_windows(b, -0.19, 0.07, 0.008 + 0.05, 0.0915, 5, working)
	# the boiler house behind it, taller, with a stepped roof and a dark louvre
	b.box(Vector3(0.1, 0.008 + 0.08, -0.06), Vector3(0.16, 0.16, 0.14), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(0.1, 0.008 + 0.164, -0.06), Vector3(0.12, 0.012, 0.1), P.CONCRETE_DARK)
	b.box(Vector3(0.1, 0.008 + 0.1, 0.0112), Vector3(0.1, 0.05, 0.003), P.CONCRETE_DARK)
	if coal:
		_banded_stack(b, STATION_SMOKE.x, STATION_SMOKE.z, 0.172, STATION_SMOKE.y - 0.172, 0.019)
		_banded_stack(b, STATION_SMOKE_B.x, STATION_SMOKE_B.z, 0.172, STATION_SMOKE_B.y - 0.172, 0.019)
		# the coal heap on the right and a conveyor gantry climbing to the boiler house
		b.blob(Vector3(0.21, 0.02, 0.07), Vector3(0.05, 0.03, 0.045), 7, 3, COAL, 0.2, COAL_DARK)
		b.pole(Vector3(0.2, 0.03, 0.06), Vector3(0.15, 0.13, 0.0), 0.0045, STEEL, 4)
		b.pole(Vector3(0.21, 0.03, 0.06), Vector3(0.16, 0.13, 0.0), 0.0045, STEEL_DARK, 4)
	else:
		_banded_stack(b, STATION_SMOKE.x, STATION_SMOKE.z, 0.172, STATION_SMOKE.y - 0.172, 0.019)
		# two round fuel tanks and the pipe run to the boiler house
		for k in 2:
			var tx := 0.15 + 0.1 * k
			b.prism(Vector3(tx, 0.008, 0.08), 0.042, 0.042, 0.05, 10, TANK, P.CONCRETE_LIGHT)
			b.prism(Vector3(tx, 0.058, 0.08), 0.043, 0.0, 0.012, 10, P.CONCRETE_DARK, P.CONCRETE_DARK)
		b.pole(Vector3(0.15, 0.03, 0.04), Vector3(0.13, 0.03, -0.01), 0.004, STEEL_DARK, 4)
		b.pole(Vector3(0.15, 0.04, 0.04), Vector3(0.13, 0.04, -0.01), 0.004, STEEL, 4)
	_switchyard(b, -0.19, 0.115)
	# a blow-off valve with a short riser at the hall's end, and a small control hut by the gate
	b.pole(Vector3(-0.2, 0.098, 0.0), Vector3(-0.2, 0.14, 0.0), 0.004, STEEL_DARK, 5)
	b.box(Vector3(-0.02, 0.008 + 0.016, 0.125), Vector3(0.05, 0.032, 0.036), P.CONCRETE_LIGHT, P.CONCRETE)
	return b.commit()

## A neutral silhouette for visible rival stations; it carries no coal heap or fuel tanks.
static func _station_generic(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3250 + (1 if working else 0))
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.52, 0.008, 0.3), P.CONCRETE_DARK, P.CONCRETE)
	b.box(Vector3(-0.06, 0.053, 0.02), Vector3(0.3, 0.09, 0.14), P.CONCRETE, P.CONCRETE_LIGHT)
	b.box(Vector3(-0.06, 0.102, 0.02), Vector3(0.28, 0.008, 0.02), P.CONCRETE_DARK)
	_windows(b, -0.19, 0.07, 0.058, 0.0915, 5, working)
	b.box(Vector3(0.1, 0.088, -0.06), Vector3(0.16, 0.16, 0.14), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(0.1, 0.172, -0.06), Vector3(0.12, 0.012, 0.1), P.CONCRETE_DARK)
	b.box(Vector3(0.1, 0.108, 0.0112), Vector3(0.1, 0.05, 0.003), P.CONCRETE_DARK)
	_switchyard(b, -0.19, 0.115)
	b.pole(Vector3(-0.2, 0.098, 0.0), Vector3(-0.2, 0.14, 0.0), 0.004, STEEL_DARK, 5)
	b.box(Vector3(-0.02, 0.024, 0.125), Vector3(0.05, 0.032, 0.036), P.CONCRETE_LIGHT, P.CONCRETE)
	return b.commit()

# ------------------------------------------------------------------ the grid

static func _pylon_span(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3230)
	b.tag = PLAIN
	# four legs leaning in to a waist, then a slim mast; lattice braces between them at three heights
	var foot := 0.03
	var waist := 0.011
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			var x: float = sx
			var z: float = sz
			b.pole(Vector3(x * foot, 0.0, z * foot), Vector3(x * waist, 0.19, z * waist), 0.0028, STEEL, 4)
	for h in [0.05, 0.11, 0.17]:
		var f := lerpf(foot, waist, h / 0.19)
		b.box(Vector3(0, h, f), Vector3(f * 2.0, 0.0028, 0.0028), STEEL_DARK)
		b.box(Vector3(0, h, -f), Vector3(f * 2.0, 0.0028, 0.0028), STEEL_DARK)
		b.box(Vector3(f, h, 0), Vector3(0.0028, 0.0028, f * 2.0), STEEL_DARK)
		b.box(Vector3(-f, h, 0), Vector3(0.0028, 0.0028, f * 2.0), STEEL_DARK)
	b.pole(Vector3(0, 0.19, 0), Vector3(0, PYLON_TOP, 0), 0.0034, STEEL, 4)
	# two crossarms, the upper one shorter; an insulator hanging from each end and the middle of the lower one
	var arms := [[0.24, 0.058], [PYLON_TOP - 0.012, 0.04]]
	for arm in arms:
		var y: float = arm[0]
		var half: float = arm[1]
		b.box(Vector3(0, y, 0), Vector3(half * 2.0, 0.004, 0.004), STEEL)
		for x in [-half, 0.0, half] if y < 0.28 else [-half, half]:
			b.pole(Vector3(x, y - 0.003, 0), Vector3(x, y - 0.016, 0), 0.0022, INSULATOR, 4)
			# the wire runs to the next pylon, sagging a little over the span (three straight runs)
			var y0 := y - 0.017
			b.pole(Vector3(x, y0, 0), Vector3(x, y0 - 0.014, PYLON_SPAN * 0.33), 0.0007, WIRE, 3)
			b.pole(Vector3(x, y0 - 0.014, PYLON_SPAN * 0.33), Vector3(x, y0 - 0.014, PYLON_SPAN * 0.67), 0.0007, WIRE, 3)
			b.pole(Vector3(x, y0 - 0.014, PYLON_SPAN * 0.67), Vector3(x, y0, PYLON_SPAN), 0.0007, WIRE, 3)
	return b.commit()

static func _substation(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3231)
	b.tag = PLAIN
	b.box(Vector3(0, 0.003, 0), Vector3(0.2, 0.006, 0.14), P.CONCRETE_DARK, P.CONCRETE)
	for k in 2:
		var tx := -0.04 + 0.08 * k
		b.box(Vector3(tx, 0.024, 0.01), Vector3(0.04, 0.036, 0.034), STEEL_DARK, STEEL)
		b.pole(Vector3(tx, 0.042, 0.01), Vector3(tx, 0.056, 0.01), 0.0035, INSULATOR, 4)
	for sx in [-1.0, 1.0]:
		var px: float = sx
		b.pole(Vector3(px * 0.06, 0.006, -0.04), Vector3(px * 0.06, 0.1, -0.04), 0.0035, STEEL, 4)
	b.box(Vector3(0, 0.1, -0.04), Vector3(0.12, 0.004, 0.004), STEEL)
	# the chain-link fence: posts at the corners and every third, a rail along the top and bottom of each side
	for p in [Vector2(-0.1, 0.07), Vector2(-0.034, 0.07), Vector2(0.034, 0.07), Vector2(0.1, 0.07), Vector2(0.1, 0.0), Vector2(0.1, -0.07), Vector2(0.034, -0.07), Vector2(-0.034, -0.07), Vector2(-0.1, -0.07), Vector2(-0.1, 0.0)]:
		b.pole(Vector3(p.x, 0.006, p.y), Vector3(p.x, 0.034, p.y), 0.0018, FENCE, 4)
	for z in [0.07, -0.07]:
		b.box(Vector3(0, 0.032, z), Vector3(0.2, 0.002, 0.002), FENCE)
		b.box(Vector3(0, 0.012, z), Vector3(0.2, 0.002, 0.002), FENCE)
	for x in [0.1, -0.1]:
		b.box(Vector3(x, 0.032, 0), Vector3(0.002, 0.002, 0.14), FENCE)
		b.box(Vector3(x, 0.012, 0), Vector3(0.002, 0.002, 0.14), FENCE)
	return b.commit()

# ------------------------------------------------------------------ dam and reservoir

## The dam wall's centre line: x runs across the gorge, and the wall bows 0.07 upstream (toward -Z) in the middle.
static func _arc_z(t: float) -> float:
	return -0.07 * (1.0 - t * t)

static func _dam(kit, running: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3240 if running else 3241)
	b.tag = PLAIN
	var half := 0.36
	var h := 0.2
	var th := 0.045
	var segs := 10
	# the gorge sides: rock shoulders at both ends, rising above the crest
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.blob(Vector3(x * (half + 0.07), 0.07, -0.01), Vector3(0.11, 0.12, 0.17), 7, 3, ROCK, 0.18, ROCK_DARK)
	# the curved wall: a crest, the upstream and downstream faces, built as a strip of quads
	for i in segs:
		var t0 := -1.0 + 2.0 * i / segs
		var t1 := -1.0 + 2.0 * (i + 1) / segs
		var u0 := Vector3(t0 * half, 0.0, _arc_z(t0))
		var u1 := Vector3(t1 * half, 0.0, _arc_z(t1))
		var d0 := u0 + Vector3(0, 0, th)
		var d1 := u1 + Vector3(0, 0, th)
		var up := Vector3(0, h, 0)
		b.quad(u0 + up, u1 + up, d1 + up, d0 + up, P.CONCRETE_LIGHT, u0)                # the crest
		b.quad(u0, u1, u1 + up, u0 + up, P.CONCRETE_DARK, Vector3(0, 0.1, 0.4))             # the upstream face
		b.quad(d0, d1, d1 + up, d0 + up, P.CONCRETE, Vector3(0, 0.1, -0.4))                 # the downstream face
	# a crest road with a low parapet on the downstream edge
	for i in segs:
		var t0 := -1.0 + 2.0 * i / segs
		var t1 := -1.0 + 2.0 * (i + 1) / segs
		b.quad(Vector3(t0 * half, h + 0.002, _arc_z(t0) + th - 0.004), Vector3(t1 * half, h + 0.002, _arc_z(t1) + th - 0.004), Vector3(t1 * half, h + 0.012, _arc_z(t1) + th - 0.004),
			Vector3(t0 * half, h + 0.012, _arc_z(t0) + th - 0.004), P.CONCRETE, Vector3(0, 0, -1))
	# three spillway gates set into the crest in the middle, each a steel leaf between two piers
	for k in [-1, 0, 1]:
		var gx: float = float(k) * 0.085
		var gz := _arc_z(gx / half) + th * 0.5
		b.box(Vector3(gx - 0.0425, h + 0.03, gz), Vector3(0.008, 0.06, 0.05), P.CONCRETE_LIGHT)
		b.box(Vector3(gx + 0.0425, h + 0.03, gz), Vector3(0.008, 0.06, 0.05), P.CONCRETE_LIGHT)
		if running:
			b.box(Vector3(gx, h - 0.01, gz), Vector3(0.07, 0.03, 0.01), STEEL_DARK)
		else:
			b.box(Vector3(gx, h + 0.012, gz), Vector3(0.07, 0.05, 0.01), STEEL_DARK, STEEL)
	b.box(Vector3(0, h + 0.058, _arc_z(0.0) + th * 0.5), Vector3(0.28, 0.006, 0.05), P.CONCRETE_DARK)
	if running:
		# white water pouring over the three open gates and fanning out at the foot
		for k in [-1, 0, 1]:
			var wx: float = float(k) * 0.085
			var wz := _arc_z(wx / half) + th + 0.004
			b.quad(Vector3(wx - 0.028, h - 0.012, wz), Vector3(wx + 0.028, h - 0.012, wz), Vector3(wx + 0.034, 0.012, wz + 0.05), Vector3(wx - 0.034, 0.012, wz + 0.05), FOAM, Vector3(0, 0.1, -0.5))
			b.blob(Vector3(wx, 0.01, wz + 0.07), Vector3(0.05, 0.012, 0.035), 6, 2, FOAM, 0.15)
	# the powerhouse at the foot of the downstream face: a long low hall with a lit row of windows, and the pylon head leaving it
	b.box(Vector3(0.22, 0.03, 0.11), Vector3(0.22, 0.06, 0.07), P.CONCRETE, P.CONCRETE_LIGHT)
	b.box(Vector3(0.22, 0.063, 0.11), Vector3(0.23, 0.006, 0.075), P.CONCRETE_DARK)
	for k in 4:
		var wx2 := 0.15 + 0.047 * k
		if running:
			b.tag = EMISSIVE
			b.box(Vector3(wx2, 0.034, 0.1465), Vector3(0.022, 0.026, 0.003), P.GLASS_LIT)
			b.tag = PLAIN
		else:
			b.box(Vector3(wx2, 0.034, 0.1465), Vector3(0.022, 0.026, 0.003), P.GLASS_BLUE.darkened(0.45))
	b.pole(Vector3(0.34, 0.0, 0.11), Vector3(0.34, 0.14, 0.11), 0.003, STEEL, 4)
	b.box(Vector3(0.34, 0.14, 0.11), Vector3(0.05, 0.004, 0.004), STEEL)
	return b.commit()

static func _reservoir(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3242)
	b.tag = PLAIN
	# a lake with a pale shallow rim: a deep inner fan and a ring of shallows, the whole outline wobbling a little
	var c := Vector3(0, 0.012, -0.5)
	var sides := 16
	for i in sides:
		var a0 := TAU * i / sides
		var a1 := TAU * (i + 1) / sides
		var w0 := 1.0 + 0.1 * sin(a0 * 3.0 + 1.0)
		var w1 := 1.0 + 0.1 * sin(a1 * 3.0 + 1.0)
		var o0 := Vector3(cos(a0) * 0.56 * w0, 0, sin(a0) * 0.44 * w0)
		var o1 := Vector3(cos(a1) * 0.56 * w1, 0, sin(a1) * 0.44 * w1)
		var i0 := o0 * 0.78
		var i1 := o1 * 0.78
		b.tri(c, c + i1, c + i0, WATER_DARK, c + Vector3(0, -1, 0))
		b.quad(c + i0, c + i1, c + o1, c + o0, WATER, c + Vector3(0, -1, 0))
	return b.commit()

# ------------------------------------------------------------------ reactor

## A hyperbolic cooling tower: a stack of rings narrowing to a waist and flaring a little at the mouth.
static func _cooling_tower(b: M7MeshBuilder, x: float, z: float, h: float, r_foot: float, col: Color) -> void:
	var rings := 6
	var radii := [1.0, 0.86, 0.76, 0.74, 0.8, 0.88]
	var next := [0.86, 0.76, 0.74, 0.8, 0.88, 0.92]
	for k in rings:
		var y0 := 0.008 + h * float(k) / rings
		b.prism(Vector3(x, y0, z), r_foot * float(radii[k]), r_foot * float(next[k]), h / rings, 10, col, col)

## state 0 working, 1 idle, 2 melted down.
static func _reactor(kit, state: int) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3250 + state)
	b.tag = PLAIN
	var working := state == 0
	var melted := state == 2
	b.box(Vector3(0, 0.004, 0), Vector3(0.6, 0.008, 0.46), P.CONCRETE_DARK, P.CONCRETE)
	# the containment: a cylinder base and a dome built from a few narrowing rings, white (greyed and cracked after a meltdown)
	var wall: Color = P.REACTOR_WHITE if not melted else Color("#8a8a86")
	b.prism(Vector3(-0.1, 0.008, 0.0), 0.095, 0.095, 0.075, 14, wall, wall)
	var rings := [[0.095, 0.083, 0.02], [0.083, 0.062, 0.02], [0.062, 0.036, 0.018], [0.036, 0.0, 0.016]]
	var y := 0.083
	for r in rings:
		var r0: float = r[0]
		var r1: float = r[1]
		var hh: float = r[2]
		b.prism(Vector3(-0.1, y, 0.0), r0, r1, hh, 14, wall, wall)
		y += hh
	if melted:
		# a ragged breach at the crown with embers glowing, and soot streaks down the dome
		b.box(Vector3(-0.1, 0.152, 0.0), Vector3(0.05, 0.03, 0.04), Color("#23221f"))
		b.tag = EMISSIVE
		b.box(Vector3(-0.1, 0.148, 0.012), Vector3(0.024, 0.008, 0.014), Color("#ff6a2a"))
		b.box(Vector3(-0.112, 0.15, -0.01), Vector3(0.012, 0.006, 0.01), Color("#ff9a3a"))
		b.tag = PLAIN
		for k in 3:
			b.box(Vector3(-0.1 + 0.03 * (k - 1), 0.12, 0.085), Vector3(0.008, 0.07, 0.003), Color("#3a3834"))
	# the turbine hall: low and wide beside the dome, with a row of windows
	b.box(Vector3(0.04, 0.008 + 0.035, 0.1), Vector3(0.2, 0.07, 0.12), P.CONCRETE, P.CONCRETE_LIGHT)
	for k in 5:
		var col: Color = P.GLASS_BLUE.darkened(0.45)
		if working:
			b.tag = EMISSIVE
			col = P.GLASS_LIT.darkened(0.2)
		b.box(Vector3(-0.04 + 0.04 * k, 0.008 + 0.04, 0.1615), Vector3(0.024, 0.026, 0.003), col)
		b.tag = PLAIN
	# the vent stack: tall and slim, banded, beside the hall
	b.prism(Vector3(0.17, 0.008, 0.12), 0.012, 0.009, 0.2, 8, P.CONCRETE_LIGHT, STEEL_DARK)
	# two cooling towers at the back right
	_cooling_tower(b, REACTOR_STEAM.x, REACTOR_STEAM.z, REACTOR_STEAM.y - 0.008, 0.07, P.CONCRETE_LIGHT)
	_cooling_tower(b, REACTOR_STEAM.x + 0.12, REACTOR_STEAM.z + 0.03, REACTOR_STEAM.y - 0.03, 0.06, P.CONCRETE_LIGHT)
	# the security fence: a rectangle of posts with two rails, a gate at the front, a guard hut beside it
	var fx := 0.29
	var fz := 0.21
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			var x: float = sx
			var z: float = sz
			b.pole(Vector3(x * fx, 0.008, z * fz), Vector3(x * fx, 0.04, z * fz), 0.002, STEEL, 4)
	for z in [-fz, fz]:
		b.box(Vector3(0, 0.034, z), Vector3(fx * 2.0, 0.002, 0.002), STEEL)
		b.box(Vector3(0, 0.016, z), Vector3(fx * 2.0, 0.002, 0.002), STEEL)
	for x in [-fx, fx]:
		b.box(Vector3(x, 0.034, 0), Vector3(0.002, 0.002, fz * 2.0), STEEL)
		b.box(Vector3(x, 0.016, 0), Vector3(0.002, 0.002, fz * 2.0), STEEL)
	b.box(Vector3(0.2, 0.008 + 0.014, fz - 0.02), Vector3(0.04, 0.028, 0.03), P.CONCRETE_LIGHT, P.CONCRETE)
	return b.commit()
