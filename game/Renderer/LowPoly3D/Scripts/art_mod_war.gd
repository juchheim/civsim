## Modern (E8) war: the tank (WAR-15), the bomber (TRN-15, WAR-15), the trench line (DEF-12), the radar mast (DEF-13) and the pieces of a nuclear strike (WAR-16): the crater, the flash and the
## launch trail, docs/MVP/47 §4.11, §4.12 and §5.5.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). Vehicles face +Z; the trench lies along +Z and is laid end to end along a front line; the radar's dish is its own mesh,
## turned by the rig. The strike pieces are drawn only from a strike the simulation resolved (docs/MVP/47 rule 6); none is ever placed as a decoration. Colours are fixed (TAG_PLAIN) except the owner's
## colour on a vehicle's turret or tail (TAG_CIV) and the lights and the flash (TAG_EMISSIVE).
##
##   mod_tank          a low hull on tracks with road wheels, a turret in the owner's colour with a long gun, an olive-drab body; about 0.12 long (the rig groups them on a mechanized levy)
##   mod_bomber        a heavy four-engined bomber: a dark olive fuselage, long straight-tapered wings with four engine pods, a tall tail in the owner's colour, nose glazing; about 0.2 long
##   trench_seg        0.2 of front-line trench along +Z, zig-zagging: a dark trench floor between two raised earth parapets with sandbags along the top, and a coil of barbed wire in front
##   radar_mast / _idle  a short lattice tower with a platform, a hut and a fence, the dish pivot at `RADAR_HUB`; working: the hut's window lit (the dish turns in the rig)
##   radar_dish        the rotating antenna alone: a wide curved reflector on a short arm, pivot at the origin (about Y), turned by the rig
##   crater            a ring of heaped, scorched earth round a dark bowl and a scatter of charred rubble; about 0.3 across, the town's centre after a strike (the sim removes what stood within a tile)
##   strike_flash      a white-yellow ball (emissive), radius 0.1, scaled up and away by the rig for the flash of an impact
##   launch_trail      a thin bright streak with a hot head (emissive), 0.3 long along +Z, carried along the flight's arc by the rig: a bomber's run or a rocket's climb
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE
const CIV := M7MeshBuilder.TAG_CIV

const OLIVE := Color("#5b6350")
const OLIVE_DARK := Color("#434a3a")
const OLIVE_LIGHT := Color("#737c63")
const TRACK := Color("#25272a")
const STEEL := Color("#6b7380")
const STEEL_DARK := Color("#454b55")
const EARTH := Color("#7a6648")
const EARTH_DARK := Color("#4a3e2c")
const SANDBAG := Color("#b8a888")
const WIRE := Color("#6a6a6e")
const SCORCH := Color("#2c2620")
const CHAR := Color("#1d1a17")
const EMBER := Color("#ff6a2a")
const TRAIL_HOT := Color("#fff0b8")
const TRAIL_WARM := Color("#ff9a3a")
const GLASS_DARK := Color("#26323d")
const RADAR_HUB := Vector3(0.0, 0.2, 0.0)        # where the dish turns, in the mast's own frame

static func build(kit) -> void:
	kit.meshes["mod_tank"] = _tank(kit)
	kit.meshes["mod_bomber"] = _bomber(kit)
	kit.meshes["trench_seg"] = _trench(kit)
	kit.meshes["radar_mast"] = _radar(kit, true)
	kit.meshes["radar_mast_idle"] = _radar(kit, false)
	kit.meshes["radar_dish"] = _dish(kit)
	kit.meshes["crater"] = _crater(kit)
	kit.meshes["strike_flash"] = _flash(kit)
	kit.meshes["launch_trail"] = _trail(kit)

static func _tank(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3800 + 50)
	b.tag = PLAIN
	# the tracks: a long dark block each side with rounded ends (a smaller box at each end), road wheels along them
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.box(Vector3(x * 0.034, 0.011, 0.0), Vector3(0.016, 0.022, 0.11), TRACK)
		b.box(Vector3(x * 0.034, 0.015, 0.0), Vector3(0.0165, 0.004, 0.116), STEEL_DARK)
		for k in 5:
			b.box(Vector3(x * 0.0425, 0.011, -0.04 + 0.02 * k), Vector3(0.002, 0.014, 0.014), STEEL)
	# the hull: a low sloped body in olive drab with a glacis plate at the front, and an engine deck at the back
	b.box(Vector3(0, 0.022, -0.005), Vector3(0.06, 0.016, 0.1), OLIVE, OLIVE_LIGHT)
	b.quad(Vector3(-0.03, 0.022, 0.045), Vector3(0.03, 0.022, 0.045), Vector3(0.026, 0.03, 0.056), Vector3(-0.026, 0.03, 0.056), OLIVE_DARK, Vector3(0, -1, 0.2))
	b.box(Vector3(0, 0.032, -0.036), Vector3(0.05, 0.004, 0.026), OLIVE_DARK)
	# the turret in the owner's colour, set a little forward, with a long gun and a small commander's hatch
	b.tag = CIV
	b.prism(Vector3(0, 0.03, 0.006), 0.026, 0.02, 0.016, 8, Color.WHITE, Color.WHITE)
	b.tag = PLAIN
	b.pole(Vector3(0, 0.04, 0.03), Vector3(0, 0.041, 0.098), 0.0036, STEEL_DARK, 5)
	b.prism(Vector3(-0.008, 0.046, -0.002), 0.007, 0.006, 0.006, 6, OLIVE_DARK, OLIVE_DARK)
	return b.commit()

static func _bomber(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3851)
	b.tag = PLAIN
	var h := 0.024
	var len := 0.2
	# the fuselage: dark olive, long and slim, with a glazed nose
	var save := b.xf
	b.xf = save * Transform3D(Basis(Vector3.RIGHT, PI * 0.5), Vector3(0, h, -len * 0.5 + 0.01))
	b.prism(Vector3.ZERO, 0.016, 0.016, len - 0.05, 8, OLIVE_DARK, OLIVE_DARK)
	b.xf = save
	b.blob(Vector3(0, h, len * 0.5 - 0.03), Vector3(0.016, 0.016, 0.034), 8, 3, OLIVE_DARK, 0.0)
	b.blob(Vector3(0, h + 0.002, -len * 0.5 + 0.012), Vector3(0.013, 0.013, 0.04), 8, 3, OLIVE_DARK, 0.0)
	b.box(Vector3(0, h + 0.008, len * 0.5 - 0.04), Vector3(0.018, 0.008, 0.02), GLASS_DARK)
	# the wings: long and straight with a slight taper, rooted mid-fuselage, four engine pods with propeller-less intakes along them
	for sx in [-1.0, 1.0]:
		var x: float = sx
		var rf := Vector3(x * 0.014, h, 0.02)
		var rb := Vector3(x * 0.014, h, -0.03)
		var tf := Vector3(x * 0.112, h + 0.005, -0.012)
		var tb := Vector3(x * 0.112, h + 0.005, -0.04)
		b.quad(rf, rb, tb, tf, OLIVE, Vector3(x * 0.06, h - 1.0, -0.01))
		b.quad(rf, rb, tb, tf, OLIVE_LIGHT, Vector3(x * 0.06, h + 1.0, -0.01))
		for k in 2:
			var ex := x * (0.04 + 0.034 * k)
			b.prism(Vector3(ex, h - 0.012, 0.0 - 0.004 * k), 0.008, 0.007, 0.034, 6, OLIVE_DARK, STEEL_DARK)
		# the tailplane: a smaller swept triangle each side of the tail
		b.tri(Vector3(x * 0.01, h + 0.002, -0.08), Vector3(x * 0.01, h + 0.002, -0.096), Vector3(x * 0.042, h + 0.003, -0.098), OLIVE, Vector3(x * 0.02, h - 1.0, -0.09))
		b.tri(Vector3(x * 0.01, h + 0.002, -0.08), Vector3(x * 0.01, h + 0.002, -0.096), Vector3(x * 0.042, h + 0.003, -0.098), OLIVE_LIGHT, Vector3(x * 0.02, h + 1.0, -0.09))
	# a tall single tail fin in the owner's colour
	b.tag = CIV
	b.tri(Vector3(0.0, h + 0.01, -0.07), Vector3(0.0, h + 0.01, -0.1), Vector3(0.0, h + 0.056, -0.1), Color.WHITE, Vector3(1, h, -0.08))
	b.tri(Vector3(0.0, h + 0.01, -0.07), Vector3(0.0, h + 0.01, -0.1), Vector3(0.0, h + 0.056, -0.1), Color.WHITE, Vector3(-1, h, -0.08))
	b.tag = PLAIN
	return b.commit()

static func _trench(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3852)
	b.tag = PLAIN
	# the trench line: three straight runs of 0.07 with a zig-zag offset between them, a dark floor between two raised parapets
	var pts := [Vector2(-0.018, -0.1), Vector2(0.018, -0.033), Vector2(-0.018, 0.033), Vector2(0.018, 0.1)]
	for i in 3:
		var a: Vector2 = pts[i]
		var c: Vector2 = pts[i + 1]
		var dir := (c - a).normalized()
		var side := Vector2(-dir.y, dir.x)
		var hw := 0.016
		# the floor, a dark strip
		b.quad(Vector3(a.x + side.x * hw, 0.003, a.y + side.y * hw), Vector3(c.x + side.x * hw, 0.003, c.y + side.y * hw), Vector3(c.x - side.x * hw, 0.003, c.y - side.y * hw), Vector3(a.x - side.x * hw, 0.003, a.y - side.y * hw), EARTH_DARK, Vector3(a.x, -1.0, a.y))
		# the two parapets: raised earth strips, with sandbags along the front one
		for s in [-1.0, 1.0]:
			var sd: float = s
			var inner := hw
			var outer := hw + 0.018
			var p00 := Vector3(a.x + side.x * inner * sd, 0.0, a.y + side.y * inner * sd)
			var p01 := Vector3(c.x + side.x * inner * sd, 0.0, c.y + side.y * inner * sd)
			var p10 := Vector3(a.x + side.x * outer * sd, 0.0, a.y + side.y * outer * sd)
			var p11 := Vector3(c.x + side.x * outer * sd, 0.0, c.y + side.y * outer * sd)
			var up := Vector3(0, 0.012, 0)
			b.quad(p00 + up, p01 + up, p11 + up, p10 + up, EARTH, Vector3(a.x, -1.0, a.y))
			b.quad(p00, p01, p01 + up, p00 + up, EARTH_DARK, Vector3(a.x, 0.0, a.y))
			b.quad(p10, p11, p11 + up, p10 + up, EARTH_DARK, Vector3((a.x + c.x) * 0.5, 0.006, (a.y + c.y) * 0.5) - Vector3(side.x, 0, side.y) * sd * 0.5)
		for k in 4:
			var t := (float(k) + 0.5) / 4.0
			var mid := a.lerp(c, t)
			b.box(Vector3(mid.x + side.x * (hw + 0.012), 0.016, mid.y + side.y * (hw + 0.012)), Vector3(0.012, 0.008, 0.012), SANDBAG)
	# a coil of barbed wire in front of the line: three thin rings on end, and a few posts
	for k in 3:
		var z := -0.06 + 0.06 * k
		b.prism(Vector3(0.05, 0.004, z), 0.007, 0.007, 0.004, 8, WIRE, WIRE)
		b.pole(Vector3(0.05, 0.002, z - 0.012), Vector3(0.05, 0.016, z - 0.012), 0.0016, EARTH_DARK, 3)
	return b.commit()

static func _radar(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3853 if working else 3854)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.22, 0.008, 0.18), P.CONCRETE_DARK, P.CONCRETE)
	# a short lattice tower: four legs leaning in, braces, a platform at the top for the dish
	var foot := 0.036
	var top := 0.022
	var height := RADAR_HUB.y - 0.01
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			var x: float = sx
			var z: float = sz
			b.pole(Vector3(x * foot, 0.008, z * foot), Vector3(x * top, height, z * top), 0.003, STEEL, 4)
	for k in 3:
		var y := 0.04 + 0.05 * k
		var f := lerpf(foot, top, y / height)
		b.box(Vector3(0, y, f), Vector3(f * 2.0, 0.003, 0.003), STEEL_DARK)
		b.box(Vector3(0, y, -f), Vector3(f * 2.0, 0.003, 0.003), STEEL_DARK)
		b.box(Vector3(f, y, 0), Vector3(0.003, 0.003, f * 2.0), STEEL_DARK)
		b.box(Vector3(-f, y, 0), Vector3(0.003, 0.003, f * 2.0), STEEL_DARK)
	b.box(Vector3(0, height, 0), Vector3(0.06, 0.006, 0.06), STEEL_DARK)
	b.pole(Vector3(0, height, 0), Vector3(0, RADAR_HUB.y, 0), 0.004, STEEL, 5)
	# the equipment hut with a lit window when working, a mesh fence round the base with a gate
	b.box(Vector3(0.07, 0.008 + 0.014, 0.03), Vector3(0.05, 0.028, 0.04), P.CONCRETE_LIGHT, P.CONCRETE)
	var win: Color = P.GLASS_BLUE.darkened(0.5)
	if working:
		b.tag = EMISSIVE
		win = P.GLASS_LIT.darkened(0.2)
	b.box(Vector3(0.07, 0.008 + 0.016, 0.0515), Vector3(0.014, 0.012, 0.003), win)
	b.tag = PLAIN
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			var x2: float = sx
			var z2: float = sz
			b.pole(Vector3(x2 * 0.1, 0.008, z2 * 0.08), Vector3(x2 * 0.1, 0.026, z2 * 0.08), 0.0016, STEEL, 4)
	for z in [-0.08, 0.08]:
		b.box(Vector3(0, 0.022, z), Vector3(0.2, 0.0016, 0.0016), STEEL)
	for x in [-0.1, 0.1]:
		b.box(Vector3(x, 0.022, 0), Vector3(0.0016, 0.0016, 0.16), STEEL)
	return b.commit()

static func _dish(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3855)
	b.tag = PLAIN
	# a wide curved reflector (three facets: a flat middle and two angled wings) on a short vertical feed arm, its face toward +Z at rest
	b.box(Vector3(0, 0.014, 0.004), Vector3(0.05, 0.026, 0.003), P.ALUMINIUM)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.quad(Vector3(x * 0.025, 0.001, 0.004), Vector3(x * 0.047, 0.001, 0.012), Vector3(x * 0.047, 0.027, 0.012), Vector3(x * 0.025, 0.027, 0.004), P.ALUMINIUM_DARK, Vector3(x * 0.04, 0.014, -0.5))
	b.pole(Vector3(0, 0.0, -0.002), Vector3(0, 0.014, 0.0), 0.004, STEEL_DARK, 5)
	b.pole(Vector3(0, 0.026, 0.004), Vector3(0, 0.026, 0.032), 0.0016, STEEL, 4)
	b.box(Vector3(0, 0.026, 0.034), Vector3(0.008, 0.006, 0.006), STEEL_DARK)
	return b.commit()

static func _crater(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3856)
	b.tag = PLAIN
	var sides := 14
	# a heaped, scorched rim, then a dark bowl: the rim ring is raised, the floor is a fan lower than the ground
	for i in sides:
		var a0 := TAU * i / sides
		var a1 := TAU * (i + 1) / sides
		var w0 := 1.0 + 0.14 * sin(a0 * 3.0 + 0.6)
		var w1 := 1.0 + 0.14 * sin(a1 * 3.0 + 0.6)
		var o0 := Vector3(cos(a0) * 0.2 * w0, 0.002, sin(a0) * 0.17 * w0)
		var o1 := Vector3(cos(a1) * 0.2 * w1, 0.002, sin(a1) * 0.17 * w1)
		var r0 := Vector3(cos(a0) * 0.135 * w0, 0.018, sin(a0) * 0.115 * w0)
		var r1 := Vector3(cos(a1) * 0.135 * w1, 0.018, sin(a1) * 0.115 * w1)
		var f0 := Vector3(cos(a0) * 0.085 * w0, 0.004, sin(a0) * 0.07 * w0)
		var f1 := Vector3(cos(a1) * 0.085 * w1, 0.004, sin(a1) * 0.07 * w1)
		var c := Vector3(0, 0.001, 0)
		b.quad(o0, o1, r1, r0, SCORCH, Vector3(0, -1.0, 0))                 # the outer slope of the rim, scorched earth
		b.quad(r0, r1, f1, f0, EARTH_DARK, Vector3(0, 1.0, 0))               # the inner slope, running down into the bowl
		b.tri(c, f1, f0, CHAR, Vector3(0, -1.0, 0))                          # the dark floor
	for k in 7:
		var a := float(k) * 0.9
		b.blob(Vector3(cos(a) * 0.17, 0.012, sin(a) * 0.14), Vector3(0.012, 0.01, 0.012), 4, 2, CHAR if k % 2 == 0 else EARTH_DARK, 0.3)
	return b.commit()

static func _flash(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3857)
	b.tag = EMISSIVE
	b.blob(Vector3.ZERO, Vector3(0.1, 0.1, 0.1), 10, 5, TRAIL_HOT, 0.0, TRAIL_WARM)
	return b.commit()

static func _trail(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3858)
	b.tag = EMISSIVE
	# a bright head and a tapering tail along -Z, so the streak points where it came from: head at the origin, tail 0.3 behind it
	b.blob(Vector3.ZERO, Vector3(0.012, 0.012, 0.02), 6, 3, TRAIL_HOT, 0.0)
	for k in 6:
		var f := float(k) / 6.0
		b.blob(Vector3(0, 0, -0.03 - 0.045 * k), Vector3(0.009 * (1.0 - f * 0.7), 0.009 * (1.0 - f * 0.7), 0.026), 5, 2, TRAIL_WARM.lerp(Color("#c0392b"), f), 0.0)
	return b.commit()
