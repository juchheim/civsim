## Modern (E8) oil: the oil well (MIN-13) and the refinery (NRG-10, CHM-13), docs/MVP/47 §4.2.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). The well stands on the seen oil tile (the seep of art_deposits.gd stays under it); the refinery is
## an outer work (docs/MVP/31a). Colours are fixed (TAG_PLAIN) except the process lights and the flare, which are TAG_EMISSIVE, so an idle works is the same mesh with the light taken out.
## What moves is the rig's job (modern_rig.gd): the pumpjack's walking beam rocks about `PUMPJACK_PIVOT`, and the flare flickers at `FLARE_POINT`.
##
##   pumpjack_beam                the walking beam alone, pivot at the origin (axis along X): a horsehead at +Z with a bridle cable, a tail with a counterweight at -Z; turned by the rig
##   oil_well                     a concrete base, a samson post (an A-frame) with the pivot at its apex, a motor shed with a crank and arm, the wellhead (a pipe and a valve tree), a small
##                                round tank and a stain of oil on the ground; no beam (the rig fits `pumpjack_beam`); the pump works only while the sim has a working well
##   oil_well_idle                the same with the beam parked level on the pivot, the stain unchanged
##   refinery / refinery_idle     a concrete pad with three slim fractionating columns on ladders and platforms, a fired heater with a thin stack (`REFINERY_SMOKE`), a pipe rack, a tank farm of
##                                three round roofed tanks, and the tall flare stack with its tip at `FLARE_POINT`; working: process windows and the heater's door lit
##   refinery_flame               the flare's flame alone (base at the origin), scaled in height and width by the rig
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE

const STEEL := Color("#6b7380")
const STEEL_DARK := Color("#454b55")
const WELL_GREEN := Color("#3f6b52")
const WELL_RED := Color("#a8402f")
const OIL_STAIN := Color("#2b2119")
const TANK := Color("#c9ced4")
const TANK_RED := Color("#a0463a")
const PIPE := Color("#8a9097")

const PUMPJACK_PIVOT := Vector3(0.0, 0.115, 0.0)         # where the walking beam turns, in the well's own frame
const PUMPJACK_SWING := 0.2                              # radians either side of level (the rig reads it)
const REFINERY_SMOKE := Vector3(0.11, 0.19, -0.04)       # the heater's stack top
const FLARE_POINT := Vector3(-0.2, 0.42, -0.1)           # the flare stack's tip (the flame stands on it)

static func build(kit) -> void:
	kit.meshes["pumpjack_beam"] = _beam_mesh(kit)
	kit.meshes["oil_well"] = _well(kit, true)
	kit.meshes["oil_well_idle"] = _well(kit, false)
	kit.meshes["refinery"] = _refinery(kit, true)
	kit.meshes["refinery_idle"] = _refinery(kit, false)
	kit.meshes["refinery_flame"] = _flame(kit)

## The walking beam, built around the origin: along Z (the horsehead toward +Z), rocking about the X axis.
static func _beam(b: M7MeshBuilder) -> void:
	b.box(Vector3(0, 0, 0.005), Vector3(0.022, 0.012, 0.26), WELL_GREEN, WELL_GREEN.lightened(0.1))
	# the horsehead: a curved block at the front end, a cable hanging from it
	b.box(Vector3(0, 0.002, 0.132), Vector3(0.02, 0.034, 0.014), WELL_RED, WELL_RED.lightened(0.1))
	b.box(Vector3(0, -0.01, 0.142), Vector3(0.02, 0.026, 0.006), WELL_RED)
	b.pole(Vector3(0, -0.02, 0.143), Vector3(0, -0.098, 0.143), 0.0014, STEEL_DARK, 3)
	# the tail: a counterweight box hung from the far end
	b.box(Vector3(0, -0.03, -0.12), Vector3(0.03, 0.05, 0.026), P.CONCRETE_DARK, STEEL)

static func _beam_mesh(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3300)
	b.tag = PLAIN
	_beam(b)
	return b.commit()

static func _well(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3301 if working else 3302)
	b.tag = PLAIN
	# the stain: a dark pool on the ground, bigger than the rig, and a scatter of dark patches
	b.blob(Vector3(0.0, 0.002, 0.03), Vector3(0.11, 0.003, 0.09), 8, 2, OIL_STAIN, 0.2)
	b.blob(Vector3(-0.11, 0.002, 0.07), Vector3(0.03, 0.002, 0.022), 6, 2, OIL_STAIN, 0.2)
	b.blob(Vector3(0.1, 0.002, -0.05), Vector3(0.024, 0.002, 0.02), 6, 2, OIL_STAIN, 0.2)
	# the concrete base and the samson post: two legs meeting at the pivot, braced
	b.box(Vector3(0, 0.006, 0), Vector3(0.12, 0.012, 0.3), P.CONCRETE_DARK, P.CONCRETE)
	for sz in [-1.0, 1.0]:
		var z: float = sz
		b.pole(Vector3(0.0, 0.012, z * 0.045), Vector3(PUMPJACK_PIVOT.x, PUMPJACK_PIVOT.y - 0.012, 0.0), 0.0045, WELL_GREEN, 4)
	b.box(Vector3(0, 0.07, 0.0), Vector3(0.03, 0.004, 0.06), WELL_GREEN)
	# the motor shed at the tail end, with the crank and the pitman arm up to the beam's tail
	b.box(Vector3(0, 0.03, -0.12), Vector3(0.07, 0.036, 0.06), WELL_RED, WELL_RED.lightened(0.1))
	b.prism(Vector3(0.03, 0.04, -0.075), 0.022, 0.022, 0.008, 8, STEEL_DARK, STEEL, 0.0, 0.0, true)
	b.pole(Vector3(0.034, 0.05, -0.07), Vector3(0.034, 0.1, -0.115), 0.0022, STEEL, 4)
	# the wellhead under the horsehead: a casing pipe, a valve tree, a flow line to the tank
	b.pole(Vector3(0, 0.012, 0.143), Vector3(0, 0.05, 0.143), 0.006, STEEL_DARK, 6)
	b.box(Vector3(0, 0.05, 0.143), Vector3(0.02, 0.012, 0.012), WELL_RED)
	b.pole(Vector3(0, 0.03, 0.143), Vector3(0.07, 0.016, 0.16), 0.0028, PIPE, 4)
	b.prism(Vector3(0.09, 0.0, 0.17), 0.028, 0.028, 0.044, 10, TANK, P.CONCRETE_LIGHT)
	b.prism(Vector3(0.09, 0.044, 0.17), 0.029, 0.0, 0.01, 10, TANK_RED, TANK_RED)
	if not working:
		# parked: the beam sits level on the pivot
		b.xf = Transform3D(Basis.IDENTITY, PUMPJACK_PIVOT)
		_beam(b)
		b.xf = Transform3D.IDENTITY
	return b.commit()

# ------------------------------------------------------------------ refinery

## A fractionating column: a slim tall cylinder with platform rings and a ladder up its front, and a cap.
static func _column(b: M7MeshBuilder, x: float, z: float, h: float, r: float) -> void:
	b.prism(Vector3(x, 0.008, z), r, r, h, 8, TANK, P.CONCRETE_LIGHT)
	b.prism(Vector3(x, 0.008 + h, z), r, r * 0.4, 0.016, 8, STEEL_DARK, STEEL_DARK)
	for lvl in [0.3, 0.55, 0.8]:
		b.prism(Vector3(x, 0.008 + h * lvl, z), r * 1.35, r * 1.35, 0.004, 8, STEEL, STEEL)
	b.pole(Vector3(x + r + 0.003, 0.008, z + r * 0.4), Vector3(x + r + 0.003, 0.008 + h, z + r * 0.4), 0.0016, STEEL_DARK, 3)

static func _refinery(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3310 if working else 3311)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.56, 0.008, 0.34), P.CONCRETE_DARK, P.CONCRETE)
	# the process block: three columns, graded in height, in a row at the back
	_column(b, -0.07, -0.07, 0.26, 0.026)
	_column(b, -0.01, -0.07, 0.2, 0.022)
	_column(b, 0.045, -0.07, 0.16, 0.019)
	# a fired heater at the right: a squat box with a door and a slim stack
	b.box(Vector3(0.11, 0.008 + 0.035, -0.04), Vector3(0.07, 0.07, 0.06), P.CONCRETE_LIGHT, P.CONCRETE)
	if working:
		b.tag = EMISSIVE
		b.box(Vector3(0.11, 0.008 + 0.025, -0.0095), Vector3(0.026, 0.026, 0.003), P.FLARE)
		b.tag = PLAIN
	else:
		b.box(Vector3(0.11, 0.008 + 0.025, -0.0095), Vector3(0.026, 0.026, 0.003), STEEL_DARK)
	b.prism(Vector3(REFINERY_SMOKE.x, 0.078, REFINERY_SMOKE.z), 0.011, 0.008, REFINERY_SMOKE.y - 0.078, 6, STEEL, STEEL_DARK)
	# the pipe rack: three parallel runs on posts across the front of the columns, with bends up into them
	for k in 3:
		b.pole(Vector3(-0.1, 0.03 + 0.007 * k, -0.01), Vector3(0.13, 0.03 + 0.007 * k, -0.01), 0.0024, PIPE if k % 2 == 0 else STEEL, 4)
	for px in [-0.09, -0.03, 0.03, 0.09, 0.13]:
		b.pole(Vector3(px, 0.008, -0.01), Vector3(px, 0.044, -0.01), 0.002, STEEL_DARK, 4)
	# the tank farm along the front: three round tanks with domed roofs, one banded red
	for k in 3:
		var tx := -0.16 + 0.1 * k
		var col := TANK_RED if k == 1 else TANK
		b.prism(Vector3(tx, 0.008, 0.095), 0.04, 0.04, 0.055, 10, col, P.CONCRETE_LIGHT)
		b.prism(Vector3(tx, 0.063, 0.095), 0.041, 0.0, 0.012, 10, P.CONCRETE_DARK, P.CONCRETE_DARK)
	# a control hut with lit windows at the right-hand front corner
	b.box(Vector3(0.2, 0.008 + 0.018, 0.1), Vector3(0.06, 0.036, 0.05), P.CONCRETE_LIGHT, P.CONCRETE)
	for k in 2:
		var wx := 0.185 + 0.03 * k
		if working:
			b.tag = EMISSIVE
			b.box(Vector3(wx, 0.008 + 0.022, 0.1255), Vector3(0.016, 0.014, 0.003), P.GLASS_LIT)
			b.tag = PLAIN
		else:
			b.box(Vector3(wx, 0.008 + 0.022, 0.1255), Vector3(0.016, 0.014, 0.003), P.GLASS_BLUE.darkened(0.45))
	# the flare stack at the back left: a tall slim stack on a braced base with a small ladder, its tip at FLARE_POINT
	b.pole(Vector3(FLARE_POINT.x, 0.008, FLARE_POINT.z), Vector3(FLARE_POINT.x, FLARE_POINT.y, FLARE_POINT.z), 0.006, STEEL, 6)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.pole(Vector3(FLARE_POINT.x + x * 0.04, 0.008, FLARE_POINT.z + 0.02), Vector3(FLARE_POINT.x, 0.12, FLARE_POINT.z), 0.0018, STEEL_DARK, 3)
	b.prism(Vector3(FLARE_POINT.x, FLARE_POINT.y - 0.012, FLARE_POINT.z), 0.008, 0.011, 0.012, 6, STEEL_DARK, STEEL_DARK)
	return b.commit()

## The flare's flame: a teardrop of orange with a white-yellow core, base at the origin, about 0.07 tall; the rig scales it.
static func _flame(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3312)
	b.tag = EMISSIVE
	b.blob(Vector3(0, 0.03, 0), Vector3(0.016, 0.034, 0.016), 6, 3, P.FLARE, 0.18, P.FLARE_HOT)
	b.blob(Vector3(0.002, 0.052, 0), Vector3(0.008, 0.02, 0.008), 5, 3, P.FLARE_HOT, 0.12)
	return b.commit()
