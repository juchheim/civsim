## Modern (E8) roads and vehicles: the highway (TRN-14), and the car and truck that stream along it (TRN-13), docs/MVP/47 §4.5 and §5.2.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). The highway pieces lie along +Z and are laid end to end along a road's centre line (the same line the
## Iron road and the railway take, docs/MVP/47 D5); the vehicles face +Z and are moved along the same line by the Modern rig (modern_rig.gd), instanced, not one node each.
## Colours are fixed (TAG_PLAIN) except the vehicles' paint, which takes the owner's colour (TAG_CIV), and their lamps, which are TAG_EMISSIVE so they glow at night.
##
##   highway_seg      0.2 of highway: a wide asphalt deck with pale shoulders, pale edge lines and a dashed centre line (laid every 0.2 so the pieces run together)
##   mod_car          a low saloon: a body in the owner's colour, a dark glass cabin, four wheels, two headlamps; about 0.07 long
##   mod_truck        a cab in the owner's colour pulling a pale box trailer on a dark chassis, six wheels, two headlamps; about 0.14 long
##   mod_tractor      a farm tractor (AGR-14): a body and hood in the owner's colour, big rear wheels and small front ones, an open cab frame with a roof, an exhaust stack; about 0.07 long
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE
const CIV := M7MeshBuilder.TAG_CIV

const SEG_LEN := 0.2           # one highway piece's length along +Z (as a rail segment's)
const DECK_WIDTH := 0.15       # the whole road, shoulders included
const LANE_OFFSET := 0.032     # how far from the centre line a vehicle drives (to its own side)
const TYRE := Color("#1e2024")
const GLASS_DARK := Color("#26323d")
const CHASSIS := Color("#33363c")
const LAMP := Color("#fff2c4")

static func build(kit) -> void:
	kit.meshes["highway_seg"] = _highway_seg(kit)
	kit.meshes["mod_car"] = _car(kit)
	kit.meshes["mod_truck"] = _truck(kit)
	kit.meshes["mod_tractor"] = _tractor(kit)

static func _highway_seg(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3400)
	b.tag = PLAIN
	# the deck, a hair wider than a tile column of road, and the shoulders on either side
	b.box(Vector3(0, 0.0035, 0), Vector3(DECK_WIDTH - 0.02, 0.007, SEG_LEN + 0.004), P.ASPHALT, P.ASPHALT)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.box(Vector3(x * (DECK_WIDTH * 0.5 - 0.01), 0.0028, 0), Vector3(0.02, 0.0056, SEG_LEN + 0.004), P.CONCRETE_DARK, P.CONCRETE)
		b.box(Vector3(x * (DECK_WIDTH * 0.5 - 0.021), 0.0073, 0), Vector3(0.0028, 0.0006, SEG_LEN + 0.004), P.ASPHALT_LINE)
	# the centre line: two dashes a piece, offset so a joint falls in a gap
	for z in [-0.05, 0.05]:
		b.box(Vector3(0, 0.0073, z), Vector3(0.0032, 0.0006, 0.055), P.ASPHALT_LINE)
	return b.commit()

static func _wheel(b: M7MeshBuilder, x: float, y: float, z: float, r: float) -> void:
	b.box(Vector3(x, y, z), Vector3(0.0045, r * 2.0, r * 2.0), TYRE)

static func _car(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3401)
	b.tag = CIV
	b.box(Vector3(0, 0.0095, 0), Vector3(0.032, 0.0095, 0.07), Color.WHITE, Color.WHITE)
	b.box(Vector3(0, 0.0185, -0.004), Vector3(0.026, 0.0085, 0.036), Color.WHITE, Color.WHITE)
	b.tag = PLAIN
	b.box(Vector3(0, 0.0192, 0.0155), Vector3(0.0245, 0.0072, 0.002), GLASS_DARK)        # windscreen
	b.box(Vector3(0, 0.0192, -0.0235), Vector3(0.0245, 0.0072, 0.002), GLASS_DARK)       # rear screen
	for sx in [-1.0, 1.0]:
		var x: float = sx
		_wheel(b, x * 0.0175, 0.0055, 0.022, 0.0055)
		_wheel(b, x * 0.0175, 0.0055, -0.022, 0.0055)
	b.tag = EMISSIVE
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.box(Vector3(x * 0.011, 0.0105, 0.0356), Vector3(0.007, 0.004, 0.0015), LAMP)
	b.tag = PLAIN
	return b.commit()

static func _truck(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3402)
	# the cab in the owner's colour, at the front (+Z), with a dark windscreen
	b.tag = CIV
	b.box(Vector3(0, 0.0185, 0.052), Vector3(0.034, 0.024, 0.032), Color.WHITE, Color.WHITE)
	b.tag = PLAIN
	b.box(Vector3(0, 0.0215, 0.0685), Vector3(0.028, 0.012, 0.002), GLASS_DARK)
	# the chassis and the pale box trailer
	b.box(Vector3(0, 0.0075, -0.005), Vector3(0.03, 0.006, 0.12), CHASSIS)
	b.box(Vector3(0, 0.0225, -0.027), Vector3(0.036, 0.03, 0.076), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(0, 0.0225, -0.0655), Vector3(0.0365, 0.0305, 0.002), P.CONCRETE_DARK)   # the trailer's rear door
	for sx in [-1.0, 1.0]:
		var x: float = sx
		_wheel(b, x * 0.0185, 0.0055, 0.05, 0.0055)
		_wheel(b, x * 0.0185, 0.0055, -0.03, 0.0055)
		_wheel(b, x * 0.0185, 0.0055, -0.045, 0.0055)
	b.tag = EMISSIVE
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.box(Vector3(x * 0.012, 0.0115, 0.0685), Vector3(0.007, 0.004, 0.0015), LAMP)
	b.tag = PLAIN
	return b.commit()

static func _tractor(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3403)
	# the body and the long hood in the owner's colour (a tractor is its owner's most visible machine on a field)
	b.tag = CIV
	b.box(Vector3(0, 0.0215, -0.006), Vector3(0.028, 0.018, 0.034), Color.WHITE, Color.WHITE)
	b.box(Vector3(0, 0.0235, 0.026), Vector3(0.022, 0.016, 0.034), Color.WHITE, Color.WHITE)
	b.tag = PLAIN
	b.box(Vector3(0, 0.0165, 0.045), Vector3(0.024, 0.008, 0.004), CHASSIS)         # the grille bar
	# the open cab: four posts and a flat roof, a dark seat and a small steering wheel
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.pole(Vector3(x * 0.012, 0.03, -0.018), Vector3(x * 0.012, 0.056, -0.018), 0.0012, CHASSIS, 4)
		b.pole(Vector3(x * 0.012, 0.03, 0.002), Vector3(x * 0.012, 0.056, 0.002), 0.0012, CHASSIS, 4)
	b.box(Vector3(0, 0.0565, -0.008), Vector3(0.03, 0.002, 0.026), P.CONCRETE_DARK)
	b.box(Vector3(0, 0.034, -0.014), Vector3(0.014, 0.006, 0.01), GLASS_DARK)
	# the exhaust stack on the hood, and the big rear and small front wheels
	b.pole(Vector3(0.006, 0.031, 0.034), Vector3(0.006, 0.054, 0.034), 0.0018, CHASSIS, 4)
	for sx in [-1.0, 1.0]:
		var x2: float = sx
		b.box(Vector3(x2 * 0.0215, 0.0145, -0.012), Vector3(0.008, 0.029, 0.029), TYRE)
		b.box(Vector3(x2 * 0.0215, 0.0145, -0.012), Vector3(0.009, 0.012, 0.012), P.ALUMINIUM_DARK)
		b.box(Vector3(x2 * 0.0155, 0.0085, 0.036), Vector3(0.006, 0.017, 0.017), TYRE)
	b.tag = EMISSIVE
	for sx in [-1.0, 1.0]:
		var x3: float = sx
		b.box(Vector3(x3 * 0.008, 0.021, 0.0445), Vector3(0.006, 0.004, 0.0015), LAMP)
	b.tag = PLAIN
	return b.commit()
