## Modern (E8) air: the airfield (TRN-15) and the aircraft that crosses the map on an air route, docs/MVP/47 §4.6.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). The airfield is a whole-hex work (docs/MVP/31a): a long runway, a tower, a hangar, a windsock and a parked
## aircraft, facing +Z toward the village (the runway runs along X). Colours are fixed (TAG_PLAIN) except the tower cab, the runway lights and the windows, which are TAG_EMISSIVE, so an
## idle airfield is the same mesh with the light taken out. The aircraft token faces +Z and is moved along an arc by the Modern rig (modern_rig.gd), instanced, never one node each.
##
##   airfield / airfield_idle   a runway of asphalt with a dashed centre line and threshold bars, a taxiway to an apron, a control tower (a cab of glass on a concrete shaft), an arched hangar
##                              with a lit door, a windsock on a pole and a parked aircraft; working: the tower cab, the hangar door and a row of runway edge lights lit
##   mod_aircraft               a swept-wing airliner, nose +Z: a white fuselage with a dark cockpit glass band, two engine pods, a tail fin and tailplane carrying the owner's colour; about 0.17 long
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
