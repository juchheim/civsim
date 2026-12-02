## Industry (E7) lines and vehicles: the railway (TRN-12) with its locomotive and wagons, the telegraph line (COM-12) and the gas lamp, docs/MVP/46 §6.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). The track pieces and the telegraph span lie along +Z and are laid end to end along
## a road's centre line by `M7WorldBuilder._industry_lines`; the locomotive and wagons face +Z and are moved along the same line by the Industry rig (discovery_rig.gd).
##
##   rail_seg       0.2 of track: a ballast bed, four sleepers and two rails (laid every 0.2 so the pieces run together)
##   rail_cut       a cut line: two torn rail ends tilted up from a scatter of ballast, crossed sticks and a red flag on a pole
##   locomotive     a boiler on a frame, funnel chimney, brass dome, cab, three pairs of wheels, a cowcatcher, and the tender with its coal (smoke at `LOCO_SMOKE`)
##   wagon_coal     an open wagon heaped with coal
##   wagon_goods    a slatted box wagon under a pitched roof
##   tel_span       a pole with a crossarm and two insulators, and the two wires sagging to where the next pole stands 0.5 along +Z
##   gas_lamp       a black post with a bracket and a lantern (emissive glass, so it glows at night)
extends RefCounted

const BALLAST := Color("#6d6a64")
const BALLAST_DARK := Color("#55524d")
const TIMBER_DARK := Color("#4a3726")
const RAIL := Color("#7c8088")
const RAIL_DARK := Color("#4d5057")
const IRON := Color("#2c2f35")
const IRON_LIGHT := Color("#444851")
const BRASS := Color("#c9973c")
const LOCO_RED := Color("#8a2f28")
const COAL := Color("#26262b")
const COAL_LIGHT := Color("#3d3d44")
const WAGON_TIMBER := Color("#7a5a3a")
const WAGON_TIMBER_DARK := Color("#5a4129")
const SLATE := Color("#4f5560")
const INSULATOR := Color("#8fd0c4")
const LAMP := Color("#ffd27a")
const FLAG := Color("#a8322a")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE

const RAIL_LEN := 0.2
const LOCO_SMOKE := Vector3(0.0, 0.115, 0.055)   # the funnel's top, in the locomotive's own frame
const WAGON_GAP := 0.135                          # distance between one vehicle's centre and the next along the line
const SPAN := 0.5                                 # a telegraph pole's distance to the next

static func build(kit) -> void:
	kit.meshes["rail_seg"] = _rail_seg(kit)
	kit.meshes["rail_cut"] = _rail_cut(kit)
	kit.meshes["locomotive"] = _locomotive(kit)
	kit.meshes["wagon_coal"] = _wagon(kit, true)
	kit.meshes["wagon_goods"] = _wagon(kit, false)
	kit.meshes["tel_span"] = _tel_span(kit)
	kit.meshes["gas_lamp"] = _gas_lamp(kit)

static func _wheel(b: M7MeshBuilder, p: Vector3, r: float, col: Color) -> void:
	# a short fat disc standing on its edge, axle along X
	b.pole(p + Vector3(-0.004, 0, 0), p + Vector3(0.004, 0, 0), r, col, 8)

static func _rail_seg(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2201)
	b.tag = PLAIN
	b.box(Vector3(0, 0.003, 0), Vector3(0.07, 0.006, RAIL_LEN + 0.004), BALLAST, BALLAST_DARK)
	for k in 4:
		b.box(Vector3(0, 0.0085, -0.075 + 0.05 * k), Vector3(0.078, 0.005, 0.014), TIMBER_DARK)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.box(Vector3(x * 0.022, 0.0135, 0), Vector3(0.004, 0.006, RAIL_LEN + 0.004), RAIL, RAIL_DARK)
	return b.commit()

static func _rail_cut(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2202)
	b.tag = PLAIN
	b.blob(Vector3(0.0, 0.004, 0.0), Vector3(0.05, 0.006, 0.06), 7, 2, BALLAST, 0.25, BALLAST_DARK)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.pole(Vector3(x * 0.022, 0.012, -0.05), Vector3(x * 0.03, 0.045, -0.075), 0.0034, RAIL, 4)
		b.pole(Vector3(x * 0.022, 0.012, 0.05), Vector3(x * 0.016, 0.034, 0.078), 0.0034, RAIL, 4)
	b.box(Vector3(0.0, 0.005, 0.0), Vector3(0.078, 0.005, 0.014), TIMBER_DARK)
	b.pole(Vector3(0.05, 0.0, 0.0), Vector3(0.05, 0.12, 0.0), 0.0032, WAGON_TIMBER_DARK, 4)
	b.box(Vector3(0.068, 0.108, 0.0), Vector3(0.036, 0.024, 0.002), FLAG)
	b.pole(Vector3(-0.045, 0.0, 0.0), Vector3(-0.025, 0.06, 0.0), 0.0028, WAGON_TIMBER_DARK, 4)
	b.pole(Vector3(-0.025, 0.0, 0.0), Vector3(-0.045, 0.06, 0.0), 0.0028, WAGON_TIMBER_DARK, 4)
	return b.commit()

static func _locomotive(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2203)
	b.tag = PLAIN
	# the frame and the six wheels under it
	b.box(Vector3(0, 0.026, -0.005), Vector3(0.046, 0.012, 0.17), IRON, IRON_LIGHT)
	for z in [-0.045, 0.005, 0.055]:
		var wz: float = z
		for sx in [-1.0, 1.0]:
			var x: float = sx
			_wheel(b, Vector3(x * 0.027, 0.02, wz), 0.02, IRON_LIGHT)
		b.pole(Vector3(-0.027, 0.02, wz), Vector3(0.027, 0.02, wz), 0.003, IRON, 4)
	b.pole(Vector3(0.03, 0.022, -0.045), Vector3(0.03, 0.022, 0.055), 0.0028, BRASS, 4)
	b.pole(Vector3(-0.03, 0.022, -0.045), Vector3(-0.03, 0.022, 0.055), 0.0028, BRASS, 4)
	# the boiler: a horizontal drum, a smokebox cap in front, a brass band and a dome
	b.pole(Vector3(0, 0.05, -0.04), Vector3(0, 0.05, 0.085), 0.026, IRON, 8)
	b.pole(Vector3(0, 0.05, 0.085), Vector3(0, 0.05, 0.092), 0.022, IRON_LIGHT, 8)
	b.pole(Vector3(0, 0.05, 0.02), Vector3(0, 0.05, 0.026), 0.0275, BRASS, 8)
	b.blob(Vector3(0, 0.077, 0.0), Vector3(0.011, 0.012, 0.011), 6, 3, BRASS, 0.0)
	# the funnel chimney, flared at the top, and a safety-valve spire
	b.prism(Vector3(0, 0.07, 0.06), 0.009, 0.007, 0.03, 6, IRON, IRON)
	b.prism(Vector3(0, 0.1, 0.06), 0.007, 0.0125, 0.016, 6, IRON_LIGHT, IRON)
	b.pole(Vector3(0, 0.075, 0.0), Vector3(0, 0.09, 0.0), 0.0014, BRASS, 3)
	# the cab at the back: a box with a window each side and a flat roof overhanging
	b.box(Vector3(0, 0.062, -0.07), Vector3(0.052, 0.06, 0.05), LOCO_RED, LOCO_RED.lightened(0.1))
	b.box(Vector3(0, 0.095, -0.07), Vector3(0.062, 0.006, 0.062), IRON_LIGHT)
	for sx in [-1.0, 1.0]:
		var x2: float = sx
		b.box(Vector3(x2 * 0.0265, 0.068, -0.07), Vector3(0.002, 0.022, 0.02), Color("#26323d"))
	# the cowcatcher: a wedge in front of the frame
	b.tri(Vector3(-0.024, 0.03, 0.085), Vector3(0.024, 0.03, 0.085), Vector3(0.0, 0.012, 0.118), IRON_LIGHT, Vector3(0, 0.1, 0.0))
	b.tri(Vector3(-0.024, 0.03, 0.085), Vector3(0.0, 0.012, 0.118), Vector3(-0.002, 0.03, 0.085), IRON, Vector3(0.1, 0.0, 0.0))
	# the tender behind with its coal, coupled by a bar
	b.box(Vector3(0, 0.036, -0.145), Vector3(0.05, 0.036, 0.075), IRON, IRON_LIGHT)
	b.blob(Vector3(0, 0.058, -0.145), Vector3(0.022, 0.014, 0.03), 6, 3, COAL, 0.2, COAL_LIGHT)
	for sx in [-1.0, 1.0]:
		var x3: float = sx
		_wheel(b, Vector3(x3 * 0.027, 0.02, -0.16), 0.02, IRON_LIGHT)
		_wheel(b, Vector3(x3 * 0.027, 0.02, -0.13), 0.02, IRON_LIGHT)
	b.pole(Vector3(0, 0.03, -0.1), Vector3(0, 0.03, -0.108), 0.003, IRON_LIGHT, 4)
	return b.commit()

static func _wagon(kit, coal: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2204 if coal else 2205)
	b.tag = PLAIN
	b.box(Vector3(0, 0.026, 0), Vector3(0.046, 0.01, 0.11), IRON, IRON_LIGHT)
	for z in [-0.035, 0.035]:
		var wz: float = z
		for sx in [-1.0, 1.0]:
			var x: float = sx
			_wheel(b, Vector3(x * 0.027, 0.02, wz), 0.02, IRON_LIGHT)
		b.pole(Vector3(-0.027, 0.02, wz), Vector3(0.027, 0.02, wz), 0.003, IRON, 4)
	if coal:
		# an open box of planks, heaped with coal above the rim
		b.box(Vector3(0, 0.05, 0), Vector3(0.05, 0.034, 0.105), WAGON_TIMBER, WAGON_TIMBER_DARK)
		b.blob(Vector3(0, 0.07, 0), Vector3(0.022, 0.014, 0.046), 6, 3, COAL, 0.22, COAL_LIGHT)
	else:
		# a slatted box wagon: slats along each side, a pitched roof and a door
		b.box(Vector3(0, 0.055, 0), Vector3(0.05, 0.044, 0.105), WAGON_TIMBER, WAGON_TIMBER_DARK)
		for k in 3:
			b.box(Vector3(0, 0.04 + 0.015 * k, 0), Vector3(0.0525, 0.003, 0.108), WAGON_TIMBER_DARK)
		b.box(Vector3(0.0255, 0.055, 0), Vector3(0.002, 0.03, 0.03), IRON_LIGHT)
		b.box(Vector3(-0.0255, 0.055, 0), Vector3(0.002, 0.03, 0.03), IRON_LIGHT)
		var below := Vector3(0, 0.03, 0)
		b.quad(Vector3(-0.03, 0.077, -0.056), Vector3(0.0, 0.092, -0.056), Vector3(0.0, 0.092, 0.056), Vector3(-0.03, 0.077, 0.056), SLATE, below)
		b.quad(Vector3(0.03, 0.077, -0.056), Vector3(0.03, 0.077, 0.056), Vector3(0.0, 0.092, 0.056), Vector3(0.0, 0.092, -0.056), SLATE.lightened(0.1), below)
	return b.commit()

static func _tel_span(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2206)
	b.tag = PLAIN
	b.pole(Vector3(0, 0, 0), Vector3(0, 0.2, 0), 0.0042, WAGON_TIMBER_DARK, 4)
	b.box(Vector3(0, 0.188, 0), Vector3(0.05, 0.004, 0.004), TIMBER_DARK)
	b.pole(Vector3(0, 0.07, 0), Vector3(0.012, 0.0, 0.0), 0.0022, TIMBER_DARK, 3)   # a short brace at the foot
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.pole(Vector3(x * 0.022, 0.19, 0), Vector3(x * 0.022, 0.2, 0), 0.0016, INSULATOR, 4)
		# the wire runs to the next pole, sagging a little in the middle (three straight runs)
		b.pole(Vector3(x * 0.022, 0.2, 0), Vector3(x * 0.022, 0.192, SPAN * 0.5), 0.0007, IRON, 3)
		b.pole(Vector3(x * 0.022, 0.192, SPAN * 0.5), Vector3(x * 0.022, 0.2, SPAN), 0.0007, IRON, 3)
	return b.commit()

static func _gas_lamp(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2207)
	b.tag = PLAIN
	b.prism(Vector3(0, 0, 0), 0.006, 0.004, 0.02, 6, IRON_LIGHT, IRON_LIGHT)
	b.pole(Vector3(0, 0.02, 0), Vector3(0, 0.105, 0), 0.0026, IRON, 5)
	b.pole(Vector3(0, 0.098, 0), Vector3(0.012, 0.112, 0), 0.0016, IRON, 4)
	b.prism(Vector3(0.012, 0.108, 0), 0.0062, 0.0075, 0.016, 4, IRON, IRON, PI / 4.0)
	b.tag = EMISSIVE
	b.prism(Vector3(0.012, 0.1085, 0), 0.0052, 0.0065, 0.0135, 4, LAMP, LAMP, PI / 4.0)
	b.tag = PLAIN
	b.prism(Vector3(0.012, 0.1245, 0), 0.0085, 0.0, 0.009, 4, IRON, IRON, PI / 4.0)
	return b.commit()
