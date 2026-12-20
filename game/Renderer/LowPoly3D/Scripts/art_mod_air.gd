## Modern (E8) air: the airfield (TRN-15) and the aircraft that crosses the map on an air route, docs/MVP/47 §4.6.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). The airfield is a whole-hex work (docs/MVP/31a): a long runway, a tower, a hangar, a windsock and a parked
## aircraft, facing +Z toward the village (the runway runs along X). Colours are fixed (TAG_PLAIN) except the tower cab, the runway lights and the windows, which are TAG_EMISSIVE, so an
## idle airfield is the same mesh with the light taken out. The aircraft token faces +Z and is moved along an arc by the Modern rig (modern_rig.gd), instanced, never one node each.
##
##   airfield / airfield_idle   a runway of asphalt with a dashed centre line and threshold bars, a taxiway to an apron, a control tower (a cab of glass on a concrete shaft), an arched hangar
##                              with a lit door, a windsock on a pole and a parked aircraft; working: the tower cab, the hangar door and a row of runway edge lights lit
##   mod_aircraft               a swept-wing airliner, nose +Z: a white fuselage with a dark cockpit glass band, two engine pods, a tail fin and tailplane carrying the owner's colour; the rig adds red/green wingtip navigation lamps at night; about 0.17 long
##
## Slice 3 adds the Orbital Launch Wonder (WAY-15) in four stages and the rocket, docs/MVP/47 §4.8:
##   launch_pad_1..4   a whole-hex Wonder on its own far hex: 1 a levelled concrete pad with a blast trench and stacked girders and pipe under a crane; 2 the gantry tower rises with two white
##                     propellant spheres and a control bunker; 3 the rocket arrives lying on its transporter beside the finished gantry; 4 the rocket stands upright on the pad against the gantry
##                     with its umbilical arm, flags at the gate and searchlights
##   launch_pad_launched  slice 4: the finished pad with the rocket gone (docs/MVP/47 §4.8, P2): the same gantry, spheres, flags and lights, the blast trench scorched black and the pad stained; the pad the
##                     owner sees while the rig flies its rocket (a rival's launch is never drawn, D9)
##   rocket_flame      the rocket's exhaust alone, base at the origin pointing down -Y, 0.4 long (a bright core in a hot orange cone), scaled by the rig; it rides under the rocket
##   mod_rocket        the rocket alone, upright, base at the origin, about 0.5 tall (a white body with a red band, a nose cone, four fins and an engine bell): the stage-4 rocket, and the owner's own
##                     launch (docs/MVP/47 D9: a rival's launch is never drawn)
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE
const CIV := M7MeshBuilder.TAG_CIV

const STEEL := Color("#6b7380")
const STEEL_DARK := Color("#454b55")
const SOCK_ORANGE := Color("#e8742a")
const GLASS_DARK := Color("#26323d")
const LIGHT := Color("#fff2c4")
const RUNWAY_LEN := 0.86                    # the runway's length along X
const AIRCRAFT_LEN := 0.17                  # the aircraft token's length (the rig scales it)

static func build(kit) -> void:
	kit.meshes["airfield"] = _airfield(kit, true)
	kit.meshes["airfield_idle"] = _airfield(kit, false)
	kit.meshes["mod_aircraft"] = _aircraft(kit, false)
	kit.meshes["mod_aircraft_parked"] = _aircraft(kit, true)
	kit.meshes["mod_rocket"] = _rocket_mesh(kit)
	for st in range(1, 5):
		kit.meshes["launch_pad_%d" % st] = _pad(kit, st)
	kit.meshes["launch_pad_launched"] = _pad(kit, 5)
	kit.meshes["rocket_flame"] = _rocket_flame(kit)

## The airliner at the origin, nose toward +Z, wheels at y = 0 (a parked one has its gear down and its fin in plain white; a token's tail takes the owner's colour).
static func _aircraft_body(b: M7MeshBuilder, parked: bool) -> void:
	var h := 0.02          # the fuselage's centre height above the ground
	var save := b.xf       # the caller may have placed the whole aircraft (a parked one on the apron)
	# the fuselage: a long narrow prism along Z with a tapered nose and tail
	b.xf = save * Transform3D(Basis(Vector3.RIGHT, PI * 0.5), Vector3(0, h, -AIRCRAFT_LEN * 0.5 + 0.012))
	b.prism(Vector3.ZERO, 0.013, 0.013, AIRCRAFT_LEN - 0.04, 8, P.ALUMINIUM, P.ALUMINIUM)
	b.xf = save
	# the nose cone and the tapering tail cone
	b.blob(Vector3(0, h, AIRCRAFT_LEN * 0.5 - 0.022), Vector3(0.013, 0.013, 0.03), 8, 3, P.ALUMINIUM, 0.0)
	b.blob(Vector3(0, h + 0.002, -AIRCRAFT_LEN * 0.5 + 0.01), Vector3(0.011, 0.011, 0.034), 8, 3, P.ALUMINIUM, 0.0)
	# the cockpit glass band just behind the nose, and a row of cabin windows down each side
	b.box(Vector3(0, h + 0.006, AIRCRAFT_LEN * 0.5 - 0.034), Vector3(0.02, 0.006, 0.014), GLASS_DARK)
	for k in 8:
		for sx in [-1.0, 1.0]:
			var x: float = sx
			b.box(Vector3(x * 0.0128, h + 0.003, -0.05 + 0.014 * k), Vector3(0.0012, 0.004, 0.006), GLASS_DARK)
	# the swept wings: a long triangle each side, rooted mid-fuselage, tips swept back, with an engine pod under each
	for sx in [-1.0, 1.0]:
		var x: float = sx
		var root_f := Vector3(x * 0.011, h - 0.004, 0.012)
		var root_b := Vector3(x * 0.011, h - 0.004, -0.022)
		var tip := Vector3(x * 0.085, h + 0.004, -0.032)
		b.tri(root_f, root_b, tip, P.ALUMINIUM_DARK, Vector3(x * 0.04, h - 1.0, -0.01))
		b.tri(root_f, root_b, tip, P.ALUMINIUM, Vector3(x * 0.04, h + 1.0, -0.01))
		b.prism(Vector3(x * 0.04, h - 0.017, 0.0), 0.007, 0.006, 0.026, 6, P.ALUMINIUM_DARK, P.ALUMINIUM_DARK, 0.0)
		# the tailplane: a smaller swept triangle at the rear
		b.tri(Vector3(x * 0.008, h + 0.002, -0.062), Vector3(x * 0.008, h + 0.002, -0.078), Vector3(x * 0.034, h + 0.004, -0.083), P.ALUMINIUM, Vector3(x * 0.02, h - 1.0, -0.07))
		b.tri(Vector3(x * 0.008, h + 0.002, -0.062), Vector3(x * 0.008, h + 0.002, -0.078), Vector3(x * 0.034, h + 0.004, -0.083), P.ALUMINIUM_DARK, Vector3(x * 0.02, h + 1.0, -0.07))
	# the tail fin: a vertical triangle, the owner's colour on a token and plain white on a parked one
	b.tag = PLAIN if parked else CIV
	var fin: Color = P.REACTOR_WHITE if parked else Color.WHITE
	b.tri(Vector3(0.0, h + 0.008, -0.058), Vector3(0.0, h + 0.008, -0.088), Vector3(0.0, h + 0.05, -0.088), fin, Vector3(1, h, -0.07))
	b.tri(Vector3(0.0, h + 0.008, -0.058), Vector3(0.0, h + 0.008, -0.088), Vector3(0.0, h + 0.05, -0.088), fin, Vector3(-1, h, -0.07))
	b.tag = PLAIN
	if parked:
		# the gear down: a nose wheel and two main wheels on short struts
		b.pole(Vector3(0, h - 0.008, 0.06), Vector3(0, 0.004, 0.06), 0.0016, STEEL, 3)
		b.box(Vector3(0, 0.004, 0.06), Vector3(0.006, 0.008, 0.008), STEEL_DARK)
		for sx in [-1.0, 1.0]:
			var x: float = sx
			b.pole(Vector3(x * 0.02, h - 0.01, -0.01), Vector3(x * 0.02, 0.004, -0.01), 0.002, STEEL, 3)
			b.box(Vector3(x * 0.02, 0.004, -0.01), Vector3(0.008, 0.008, 0.012), STEEL_DARK)

static func _aircraft(kit, parked: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3601 if parked else 3600)
	b.tag = PLAIN
	_aircraft_body(b, parked)
	return b.commit()

## A hangar: a box with a barrel roof (five straight facets), a big door on the +Z end lit when working.
static func _hangar(b: M7MeshBuilder, x: float, z: float, working: bool) -> void:
	var w := 0.16     # along X
	var d := 0.11     # along Z (the door's end faces +Z)
	var wall := 0.034
	var rise := 0.03
	b.box(Vector3(x, 0.008 + wall * 0.5, z), Vector3(w, wall, d), P.CONCRETE_LIGHT, P.CONCRETE)
	# the barrel roof across the width: facets from the left wall up over the crown and down to the right wall
	var xs := [-0.5, -0.25, 0.0, 0.25, 0.5]
	var hs := [0.0, 0.7, 1.0, 0.7, 0.0]
	for i in 4:
		var x0: float = x + w * float(xs[i])
		var x1: float = x + w * float(xs[i + 1])
		var y0: float = 0.008 + wall + rise * float(hs[i])
		var y1: float = 0.008 + wall + rise * float(hs[i + 1])
		b.quad(Vector3(x0, y0, z - d * 0.5), Vector3(x1, y1, z - d * 0.5), Vector3(x1, y1, z + d * 0.5), Vector3(x0, y0, z + d * 0.5), P.CONCRETE_DARK, Vector3(x, 0.0, z))
		b.tri(Vector3(x0, y0, z + d * 0.5), Vector3(x1, y1, z + d * 0.5), Vector3(x, 0.008 + wall, z + d * 0.5), P.CONCRETE_LIGHT, Vector3(x, 0.01, z))
		b.tri(Vector3(x0, y0, z - d * 0.5), Vector3(x1, y1, z - d * 0.5), Vector3(x, 0.008 + wall, z - d * 0.5), P.CONCRETE_LIGHT, Vector3(x, 0.01, z))
	var door: Color = STEEL_DARK
	if working:
		b.tag = EMISSIVE
		door = P.GLASS_LIT.darkened(0.15)
	b.box(Vector3(x, 0.008 + 0.02, z + d * 0.5 + 0.0015), Vector3(w * 0.7, 0.04, 0.003), door)
	b.tag = PLAIN

static func _airfield(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3610 if working else 3611)
	b.tag = PLAIN
	# the airfield's grass apron and the runway across it, a hair raised, with edge kerbs
	b.box(Vector3(0, 0.003, 0), Vector3(RUNWAY_LEN + 0.06, 0.006, 0.4), Color("#8fb868"), Color("#9cc274"))
	b.box(Vector3(0, 0.0075, -0.08), Vector3(RUNWAY_LEN, 0.003, 0.1), P.ASPHALT, P.ASPHALT)
	# the dashed centre line and the two threshold bar sets
	for k in 10:
		b.box(Vector3(-0.36 + 0.08 * k, 0.0092, -0.08), Vector3(0.04, 0.0006, 0.005), P.ASPHALT_LINE)
	for end in [-1.0, 1.0]:
		var e: float = end
		for k in 4:
			b.box(Vector3(e * (RUNWAY_LEN * 0.5 - 0.03), 0.0092, -0.08 - 0.03 + 0.02 * k), Vector3(0.036, 0.0006, 0.007), P.ASPHALT_LINE)
	# runway edge lights: a row of small lamps along the near edge, lit when working
	for k in 12:
		var lx := -0.4 + 0.073 * k
		var lcol: Color = P.ASPHALT_LINE
		if working:
			b.tag = EMISSIVE
			lcol = LIGHT
		b.box(Vector3(lx, 0.011, -0.027), Vector3(0.006, 0.006, 0.006), lcol)
		b.tag = PLAIN
	# the taxiway: a short link from the runway to the apron in front of the hangar and tower
	b.box(Vector3(-0.1, 0.0075, 0.0), Vector3(0.05, 0.003, 0.09), P.ASPHALT, P.ASPHALT)
	b.box(Vector3(0.0, 0.0075, 0.075), Vector3(0.4, 0.003, 0.07), P.CONCRETE_DARK, P.CONCRETE)
	# the hangar on the left and the control tower on the right of the apron
	_hangar(b, -0.2, 0.085, working)
	b.box(Vector3(0.18, 0.008 + 0.04, 0.09), Vector3(0.05, 0.08, 0.05), P.CONCRETE, P.CONCRETE_LIGHT)
	b.box(Vector3(0.18, 0.008 + 0.095, 0.09), Vector3(0.09, 0.03, 0.09), P.CONCRETE_DARK, P.CONCRETE)
	var cab: Color = GLASS_DARK
	if working:
		b.tag = EMISSIVE
		cab = P.GLASS_LIT
	b.box(Vector3(0.18, 0.008 + 0.095, 0.09), Vector3(0.088, 0.024, 0.088), cab)
	b.tag = PLAIN
	b.box(Vector3(0.18, 0.008 + 0.115, 0.09), Vector3(0.1, 0.006, 0.1), P.CONCRETE_DARK, P.CONCRETE)
	b.pole(Vector3(0.18, 0.131, 0.09), Vector3(0.18, 0.17, 0.09), 0.0025, STEEL, 4)
	# a windsock on a pole at the runway's end: an orange and white banded cone streaming along the wind
	b.pole(Vector3(0.36, 0.008, 0.035), Vector3(0.36, 0.08, 0.035), 0.0028, STEEL, 4)
	for k in 3:
		var colb: Color = SOCK_ORANGE if k % 2 == 0 else P.REACTOR_WHITE
		var r0 := lerpf(0.009, 0.005, float(k) / 3.0)
		var r1 := lerpf(0.009, 0.005, float(k + 1) / 3.0)
		b.xf = Transform3D(Basis(Vector3.BACK, -PI * 0.5), Vector3(0.362 + 0.014 * k, 0.074, 0.035))
		b.prism(Vector3.ZERO, r0, r1, 0.014, 6, colb, colb)
		b.xf = Transform3D.IDENTITY
	# one aircraft parked on the apron, nose along the runway: the parked token, built in place
	b.xf = Transform3D(Basis(Vector3.UP, PI * 0.5) * Basis.from_scale(Vector3.ONE * 0.78), Vector3(-0.02, 0.0095, 0.075))
	_aircraft_body(b, true)
	b.xf = Transform3D.IDENTITY
	return b.commit()

# ------------------------------------------------------------------ the launch pad

const ROCKET_BODY := Color("#eef1f3")
const ROCKET_BAND := Color("#c0392b")
const ROCKET_DARK := Color("#454b55")
const SPHERE := Color("#e8ecef")
const FLAG_RED := Color("#b8473a")
const CRANE_YELLOW := Color("#e0b02a")
const GIRDER := Color("#8a6a48")
const ROCKET_HEIGHT := 0.5

## The rocket standing on y = base.y at (base.x, base.z): a body, a red band, a nose cone, four fins and an engine bell. `h` is its overall height.
static func _rocket(b: M7MeshBuilder, base: Vector3, h: float) -> void:
	var r := h * 0.07
	b.prism(base + Vector3(0, h * 0.06, 0), r * 0.7, r * 0.55, h * 0.05, 8, ROCKET_DARK, ROCKET_DARK)                  # the engine bell
	b.prism(base + Vector3(0, h * 0.1, 0), r, r, h * 0.62, 8, ROCKET_BODY, ROCKET_BODY)                               # the body
	b.prism(base + Vector3(0, h * 0.4, 0), r * 1.01, r * 1.01, h * 0.06, 8, ROCKET_BAND, ROCKET_BAND)                  # the red band
	b.prism(base + Vector3(0, h * 0.72, 0), r, 0.0, h * 0.28, 8, ROCKET_BODY, ROCKET_BODY)                             # the nose cone
	b.prism(base + Vector3(0, h * 0.72, 0), r * 1.0, r * 0.15, h * 0.06, 8, ROCKET_BAND, ROCKET_BAND)
	for k in 4:
		var a := PI * 0.5 * k + PI * 0.25
		var d := Vector3(cos(a), 0, sin(a))
		b.tri(base + d * r + Vector3(0, h * 0.1, 0), base + d * r * 2.4 + Vector3(0, h * 0.08, 0), base + d * r + Vector3(0, h * 0.28, 0), ROCKET_DARK, base + Vector3(0, h * 0.2, 0) - d.rotated(Vector3.UP, 1.5708))
		b.tri(base + d * r + Vector3(0, h * 0.1, 0), base + d * r * 2.4 + Vector3(0, h * 0.08, 0), base + d * r + Vector3(0, h * 0.28, 0), ROCKET_DARK, base + Vector3(0, h * 0.2, 0) + d.rotated(Vector3.UP, 1.5708))

static func _rocket_mesh(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3620)
	b.tag = PLAIN
	_rocket(b, Vector3.ZERO, ROCKET_HEIGHT)
	return b.commit()

## A lattice gantry tower standing at (x, z): four leaning legs, braces every 0.08, and two service arms toward +Z at the top.
static func _gantry(b: M7MeshBuilder, x: float, z: float, h: float) -> void:
	var foot := 0.05
	var top := 0.035
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			var lx: float = sx
			var lz: float = sz
			b.pole(Vector3(x + lx * foot, 0.01, z + lz * foot), Vector3(x + lx * top, h, z + lz * top), 0.004, Color("#c0392b"), 4)
	var levels := int(h / 0.08)
	for k in range(1, levels + 1):
		var y := 0.01 + 0.08 * k
		var f := lerpf(foot, top, y / h)
		b.box(Vector3(x, y, z + f), Vector3(f * 2.0, 0.004, 0.004), Color("#a83a2c"))
		b.box(Vector3(x, y, z - f), Vector3(f * 2.0, 0.004, 0.004), Color("#a83a2c"))
		b.box(Vector3(x + f, y, z), Vector3(0.004, 0.004, f * 2.0), Color("#a83a2c"))
		b.box(Vector3(x - f, y, z), Vector3(0.004, 0.004, f * 2.0), Color("#a83a2c"))
	# two service arms reaching out from the top toward the rocket's side, and a lightning mast above
	b.box(Vector3(x, h - 0.02, z + 0.065), Vector3(0.012, 0.01, 0.07), ROCKET_DARK)
	b.box(Vector3(x, h - 0.12, z + 0.065), Vector3(0.012, 0.01, 0.07), ROCKET_DARK)
	b.pole(Vector3(x, h, z), Vector3(x, h + 0.06, z), 0.0025, P.ALUMINIUM_DARK, 4)

static func _pad(kit, stage: int) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3630 + stage)
	b.tag = PLAIN
	# the pad: a wide concrete slab with an apron, and the blast trench cut across its middle (dark, with a flame deflector ramp)
	b.box(Vector3(0, 0.006, 0), Vector3(0.9, 0.012, 0.82), P.CONCRETE_DARK, P.CONCRETE)
	b.box(Vector3(0, 0.0125, 0.0), Vector3(0.24, 0.002, 0.8), P.CONCRETE_LIGHT)
	b.box(Vector3(0.0, 0.0145, -0.02), Vector3(0.1, 0.003, 0.3), Color("#2a2a2e"))
	b.quad(Vector3(-0.05, 0.0145, 0.13), Vector3(0.05, 0.0145, 0.13), Vector3(0.05, 0.03, 0.08), Vector3(-0.05, 0.03, 0.08), Color("#3a3a40"), Vector3(0, 0, -1))
	if stage == 1:
		# the works at the start: stacked girders and pipe under a mobile crane, a cement mixer, two huts
		for k in 4:
			b.pole(Vector3(-0.3, 0.02 + 0.012 * k, -0.2), Vector3(-0.1, 0.02 + 0.012 * k, -0.2), 0.005, GIRDER, 4)
			b.pole(Vector3(0.1, 0.02 + 0.012 * k, 0.25), Vector3(0.32, 0.02 + 0.012 * k, 0.25), 0.006, Color("#8a9097"), 6)
		b.box(Vector3(-0.28, 0.03, 0.18), Vector3(0.1, 0.03, 0.05), CRANE_YELLOW)
		b.pole(Vector3(-0.28, 0.045, 0.18), Vector3(-0.2, 0.16, 0.12), 0.004, CRANE_YELLOW, 4)
		b.box(Vector3(0.3, 0.025, -0.22), Vector3(0.1, 0.034, 0.06), P.CONCRETE_LIGHT)
		b.box(Vector3(0.18, 0.02, -0.28), Vector3(0.05, 0.024, 0.04), Color("#8a7a5a"))
	if stage >= 2:
		_gantry(b, -0.1, -0.1, 0.46)
		# two propellant spheres on legs at the back right, a pipe running to the pad, and a low control bunker banked with earth at the left front
		for k in 2:
			var sx := 0.22 + 0.15 * k
			b.blob(Vector3(sx, 0.09, -0.26), Vector3(0.06, 0.06, 0.06), 8, 4, SPHERE, 0.0)
			for a in [0.0, 1.5708, 3.1416, 4.7124]:
				b.pole(Vector3(sx + cos(a) * 0.04, 0.012, -0.26 + sin(a) * 0.04), Vector3(sx + cos(a) * 0.03, 0.06, -0.26 + sin(a) * 0.03), 0.003, P.ALUMINIUM_DARK, 4)
		b.pole(Vector3(0.22, 0.04, -0.26), Vector3(0.02, 0.025, -0.1), 0.004, P.ALUMINIUM_DARK, 6)
		b.blob(Vector3(-0.3, 0.03, 0.12), Vector3(0.12, 0.05, 0.08), 7, 3, Color("#6f6a45"), 0.1, Color("#5a5638"))
		b.box(Vector3(-0.3, 0.025, 0.19), Vector3(0.05, 0.03, 0.01), ROCKET_DARK)
	if stage == 3:
		# the rocket arrives lying on its transporter: a long flat trailer on eight wheels, the rocket on it along Z, nose forward
		b.box(Vector3(0.12, 0.022, 0.05), Vector3(0.05, 0.01, 0.55), ROCKET_DARK)
		for k in 4:
			for sx in [-1.0, 1.0]:
				var x: float = sx
				b.box(Vector3(0.12 + x * 0.03, 0.012, -0.15 + 0.1 * k), Vector3(0.008, 0.022, 0.022), Color("#1e2024"))
		var save := b.xf
		b.xf = save * Transform3D(Basis(Vector3.RIGHT, PI * 0.5), Vector3(0.12, 0.062, -0.2))
		_rocket(b, Vector3.ZERO, ROCKET_HEIGHT)
		b.xf = save
	if stage >= 4:
		# the rocket upright on the pad, steadied by the gantry's arms, with a long umbilical hose from the upper arm
		if stage == 4:
			_rocket(b, Vector3(0.0, 0.013, 0.0), ROCKET_HEIGHT)
			b.pole(Vector3(-0.1, 0.44, -0.035), Vector3(-0.012, 0.42, -0.012), 0.0025, Color("#3a3a40"), 4)
		else:
			# launched: the umbilical hangs slack from the arm, the pad is scorched and the trench stained black
			b.pole(Vector3(-0.1, 0.44, -0.035), Vector3(-0.07, 0.3, -0.05), 0.0025, Color("#3a3a40"), 4)
			b.blob(Vector3(0.0, 0.0135, 0.0), Vector3(0.16, 0.001, 0.14), 8, 2, Color("#1d1a17"), 0.15)
			b.blob(Vector3(0.0, 0.0135, 0.14), Vector3(0.07, 0.001, 0.09), 7, 2, Color("#2c2620"), 0.2)
		# the gate flags: two poles at the front with red pennants, and two searchlights on posts
		for sx in [-1.0, 1.0]:
			var x2: float = sx
			b.pole(Vector3(x2 * 0.34, 0.012, 0.38), Vector3(x2 * 0.34, 0.15, 0.38), 0.0025, P.ALUMINIUM_DARK, 4)
			b.box(Vector3(x2 * 0.34 + 0.02, 0.13, 0.38), Vector3(0.04, 0.02, 0.002), FLAG_RED)
			b.pole(Vector3(x2 * 0.2, 0.012, 0.3), Vector3(x2 * 0.2, 0.05, 0.3), 0.003, P.ALUMINIUM_DARK, 4)
			b.tag = EMISSIVE
			b.prism(Vector3(x2 * 0.2, 0.05, 0.3), 0.01, 0.008, 0.01, 6, Color("#fff2c4").darkened(0.2), Color("#fff2c4").darkened(0.2))
			b.tag = PLAIN
	return b.commit()

## The rocket's exhaust: a core of white-yellow inside a cone of orange, a few stepped puffs below it; base (the nozzle) at the origin, flame hanging along -Y.
static func _rocket_flame(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3640)
	b.tag = EMISSIVE
	var hot := Color("#fff0b8")
	var warm := Color("#ff9a3a")
	var red := Color("#e0522a")
	b.prism(Vector3(0, -0.2, 0), 0.0, 0.026, 0.2, 8, warm, warm)
	b.prism(Vector3(0, -0.14, 0), 0.0, 0.015, 0.14, 8, hot, hot)
	b.prism(Vector3(0, -0.34, 0), 0.0, 0.016, 0.14, 8, red, red)
	b.blob(Vector3(0, -0.01, 0), Vector3(0.03, 0.02, 0.03), 8, 3, hot, 0.0)
	return b.commit()
