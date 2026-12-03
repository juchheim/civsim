## Modern (E8) props and small works: the roadside billboard and the cinema (ART-12/13), the satellite ground dish, the aquaculture pens (HNT-14) and the plywood and plastics yard props
## (WOD-12, CHM-13), docs/MVP/47 §1 (the P2 tier, slice 4).
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). They face +Z. Colours are fixed (TAG_PLAIN) except lit boards, marquee bulbs and lamps, which are TAG_EMISSIVE, so an
## idle one is the same mesh with the light taken out. None moves.
##
##   mod_billboard / _idle   a roadside hoarding on two steel legs with a catwalk and three lamps on a boom: a big board with a painted picture (a sun over hills in blocks of colour); lit when working
##   cinema / _idle          a pale block with a tall vertical blade sign, a deep marquee over the doors with a row of bulbs, and two lit poster cases; working: the blade, bulbs and cases lit
##   satellite_dish          a ground station: a big white dish on a mount aimed up at the sky, a feed on three struts, an equipment hut and a fence (the one sky-facing thing E8 draws; E9's uplinks join it)
##   fish_pens               three round floating pens in a row on the water, each a collar of floats with a net rising to it, joined by a walkway, with a feed hut on a raft; stands in shallow water at a harbor
##   yard_plywood            a plank-built yard of stacked plywood sheets on pallets, a crate of veneers and a forklift's tracks: lumber's modern face (WOD-12), set beside a sawmill
##   yard_plastics           a yard of coloured resin drums, bagged pellets on pallets and a stack of pipe lengths in three colours (CHM-13), set beside a refinery or a works
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE

const STEEL := Color("#6b7380")
const STEEL_DARK := Color("#454b55")
const BOARD_BACK := Color("#d9d2b8")
const SKY_BLUE := Color("#6fb1de")
const SUN := Color("#f2c438")
const HILL_A := Color("#4f9a52")
const HILL_B := Color("#37783f")
const BULB := Color("#ffe6a0")
const POSTER_A := Color("#c0392b")
const POSTER_B := Color("#3f6fa8")
const FLOAT := Color("#e8744a")
const FLOAT_DARK := Color("#b9532e")
const WALK := Color("#b89c68")
const PLY := Color("#c9a56a")
const PLY_DARK := Color("#a98a52")
const VENEER := Color("#d8c08a")
const PALLET := Color("#8a6a48")
const RESIN_A := Color("#3f6fa8")
const RESIN_B := Color("#d8a22a")
const RESIN_C := Color("#4f9a52")
const BAG := Color("#efe8d4")
const PIPE_A := Color("#2f6fb0")
const PIPE_B := Color("#d9b04a")
const PIPE_C := Color("#c9ced4")

static func build(kit) -> void:
	kit.meshes["mod_billboard"] = _billboard(kit, true)
	kit.meshes["mod_billboard_idle"] = _billboard(kit, false)
	kit.meshes["cinema"] = _cinema(kit, true)
	kit.meshes["cinema_idle"] = _cinema(kit, false)
	kit.meshes["satellite_dish"] = _dish(kit)
	kit.meshes["fish_pens"] = _pens(kit)
	kit.meshes["yard_plywood"] = _plywood(kit)
	kit.meshes["yard_plastics"] = _plastics(kit)

static func _billboard(kit, lit: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(4000 if lit else 4001)
	b.tag = PLAIN
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.pole(Vector3(x * 0.08, 0.0, 0.0), Vector3(x * 0.08, 0.15, 0.0), 0.005, STEEL, 5)
	# the frame and back of the board, a catwalk along its foot with a rail
	b.box(Vector3(0, 0.17, -0.004), Vector3(0.2, 0.1, 0.008), STEEL_DARK)
	b.box(Vector3(0, 0.116, 0.012), Vector3(0.2, 0.004, 0.03), STEEL)
	b.box(Vector3(0, 0.13, 0.026), Vector3(0.2, 0.002, 0.002), STEEL)
	# the picture, in blocks: a blue sky, a sun and two hills (dimmed when the lamps are off)
	var k := 1.0 if lit else 0.62
	if lit:
		b.tag = EMISSIVE
	b.box(Vector3(0, 0.172, 0.001), Vector3(0.188, 0.088, 0.003), SKY_BLUE.darkened(1.0 - k) if not lit else SKY_BLUE.darkened(0.25))
	b.box(Vector3(0.05, 0.19, 0.003), Vector3(0.03, 0.03, 0.002), SUN.darkened(1.0 - k) if not lit else SUN.darkened(0.15))
	b.box(Vector3(-0.04, 0.14, 0.003), Vector3(0.1, 0.02, 0.002), HILL_A.darkened(1.0 - k) if not lit else HILL_A.darkened(0.3))
	b.box(Vector3(0.03, 0.134, 0.0035), Vector3(0.11, 0.016, 0.002), HILL_B.darkened(1.0 - k) if not lit else HILL_B.darkened(0.3))
	b.tag = PLAIN
	# a boom over the top with three lamp heads shining down onto the board
	b.pole(Vector3(0, 0.222, 0.0), Vector3(0, 0.222, 0.05), 0.002, STEEL, 4)
	for i in 3:
		var lx := -0.06 + 0.06 * i
		b.pole(Vector3(lx, 0.222, 0.0), Vector3(lx, 0.222, 0.05), 0.0016, STEEL, 3)
		var col: Color = STEEL_DARK
		if lit:
			b.tag = EMISSIVE
			col = BULB.darkened(0.1)
		b.box(Vector3(lx, 0.22, 0.05), Vector3(0.016, 0.006, 0.01), col)
		b.tag = PLAIN
	return b.commit()

static func _cinema(kit, lit: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(4010 if lit else 4011)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.36, 0.008, 0.28), P.CONCRETE_DARK, P.CONCRETE)
	b.box(Vector3(0, 0.008 + 0.05, -0.02), Vector3(0.3, 0.1, 0.18), Color("#d8cdb4"), Color("#e6dcc6"))
	# the blade sign: a tall vertical board standing proud of the front corner with horizontal bands; lit when working
	b.box(Vector3(-0.15, 0.008 + 0.09, 0.075), Vector3(0.012, 0.18, 0.04), STEEL_DARK)
	var blade: Color = POSTER_A if lit else POSTER_A.darkened(0.55)
	if lit:
		b.tag = EMISSIVE
	for k in 6:
		b.box(Vector3(-0.15, 0.008 + 0.022 + 0.028 * k, 0.0955), Vector3(0.016, 0.02, 0.003), blade if k % 2 == 0 else (SUN.darkened(0.2) if lit else SUN.darkened(0.6)))
	b.tag = PLAIN
	# the marquee: a deep canopy over the doors with a bulb along its front edge and its two ends, and the doors under it
	b.box(Vector3(0.02, 0.008 + 0.046, 0.115), Vector3(0.22, 0.012, 0.06), P.CONCRETE_DARK, P.CONCRETE_LIGHT)
	for k in 12:
		var col: Color = BULB if lit else STEEL_DARK
		if lit:
			b.tag = EMISSIVE
		b.box(Vector3(-0.082 + 0.0149 * k, 0.008 + 0.042, 0.1465), Vector3(0.006, 0.006, 0.004), col)
		b.tag = PLAIN
	for k in 3:
		b.box(Vector3(-0.03 + 0.05 * k, 0.008 + 0.02, 0.0715), Vector3(0.03, 0.036, 0.003), STEEL_DARK)
	# two poster cases beside the doors, lit from inside when working
	for sx in [-1.0, 1.0]:
		var x: float = sx
		var pcol: Color = POSTER_B if x < 0.0 else POSTER_A
		if lit:
			b.tag = EMISSIVE
		else:
			pcol = pcol.darkened(0.5)
		b.box(Vector3(0.02 + x * 0.12, 0.008 + 0.036, 0.0715), Vector3(0.036, 0.05, 0.003), pcol)
		b.tag = PLAIN
	return b.commit()

static func _dish(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(4020)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.34, 0.008, 0.28), P.CONCRETE_DARK, P.CONCRETE)
	# the mount: a squat pedestal with a yoke, and the dish tipped back toward the sky (a cone of wide mouth and shallow depth, built with its axis tilted)
	b.prism(Vector3(-0.04, 0.008, 0.0), 0.03, 0.022, 0.07, 8, P.CONCRETE_LIGHT, P.CONCRETE_LIGHT)
	b.pole(Vector3(-0.04, 0.078, -0.02), Vector3(-0.04, 0.11, -0.02), 0.004, STEEL, 4)
	b.pole(Vector3(-0.04, 0.078, 0.02), Vector3(-0.04, 0.11, 0.02), 0.004, STEEL, 4)
	var save := b.xf
	b.xf = save * Transform3D(Basis(Vector3.RIGHT, deg_to_rad(-52.0)), Vector3(-0.04, 0.11, 0.0))
	b.prism(Vector3(0, -0.012, 0), 0.016, 0.1, 0.03, 16, P.REACTOR_WHITE, P.ALUMINIUM)
	b.prism(Vector3(0, 0.018, 0), 0.1, 0.098, 0.004, 16, P.ALUMINIUM_DARK, P.ALUMINIUM_DARK)
	# the feed: three struts rising from the dish's rim to a small horn at its focus
	for k in 3:
		var a := TAU * k / 3.0
		b.pole(Vector3(cos(a) * 0.098, 0.018, sin(a) * 0.098), Vector3(0.0, 0.1, 0.0), 0.0016, STEEL, 3)
	b.prism(Vector3(0, 0.1, 0), 0.008, 0.004, 0.012, 6, STEEL_DARK, STEEL_DARK)
	b.xf = save
	# the equipment hut with a lit window and a short fence at the front
	b.box(Vector3(0.1, 0.008 + 0.016, 0.06), Vector3(0.07, 0.032, 0.05), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(0.1, 0.008 + 0.018, 0.0855), Vector3(0.016, 0.014, 0.003), P.GLASS_BLUE.darkened(0.3))
	for k in 7:
		b.pole(Vector3(-0.15 + 0.05 * k, 0.008, 0.13), Vector3(-0.15 + 0.05 * k, 0.03, 0.13), 0.0016, STEEL, 4)
	b.box(Vector3(0, 0.026, 0.13), Vector3(0.3, 0.002, 0.002), STEEL)
	return b.commit()

static func _pens(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(4030)
	b.tag = PLAIN
	# three round pens in a row: a collar of floats (a ring of short boxes), an inner ring of net posts, and a pale net disc on the water
	for p in 3:
		var cx := -0.22 + 0.22 * p
		for i in 14:
			var a := TAU * i / 14.0
			b.box(Vector3(cx + cos(a) * 0.075, 0.012, sin(a) * 0.075), Vector3(0.026, 0.014, 0.012), FLOAT if i % 2 == 0 else FLOAT_DARK)
		for i in 7:
			var a2 := TAU * i / 7.0
			b.pole(Vector3(cx + cos(a2) * 0.07, 0.01, sin(a2) * 0.07), Vector3(cx + cos(a2) * 0.07, 0.034, sin(a2) * 0.07), 0.0016, STEEL, 3)
		b.prism(Vector3(cx, 0.006, 0), 0.068, 0.068, 0.002, 14, Color("#9ec7d8"), Color("#9ec7d8"))
	# the walkway joining them, along their front, on posts, and a feed hut on a raft at the right-hand end
	b.box(Vector3(0.0, 0.026, 0.1), Vector3(0.62, 0.006, 0.016), WALK)
	for k in 6:
		b.pole(Vector3(-0.28 + 0.112 * k, 0.0, 0.1), Vector3(-0.28 + 0.112 * k, 0.026, 0.1), 0.002, STEEL, 3)
	b.box(Vector3(0.3, 0.012, 0.1), Vector3(0.1, 0.014, 0.06), P.CONCRETE)
	b.box(Vector3(0.3, 0.032, 0.1), Vector3(0.07, 0.036, 0.04), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(0.3, 0.052, 0.1), Vector3(0.08, 0.006, 0.05), STEEL_DARK)
	return b.commit()

static func _plywood(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(4040)
	b.tag = PLAIN
	b.box(Vector3(0, 0.003, 0), Vector3(0.44, 0.006, 0.34), Color("#8a7a5a"), Color("#9a8a68"))
	# four pallets of plywood sheets stacked in thin layers with a slight lean between layers, and a crate of veneers
	for k in 4:
		var px := -0.14 + 0.095 * k
		b.box(Vector3(px, 0.012, -0.04), Vector3(0.08, 0.012, 0.11), PALLET)
		for l in 10:
			b.box(Vector3(px + 0.0015 * ((l * 3) % 5 - 2), 0.021 + 0.0042 * l, -0.04), Vector3(0.078, 0.0034, 0.108), PLY if l % 2 == 0 else PLY_DARK)
	b.box(Vector3(0.12, 0.022, 0.1), Vector3(0.1, 0.032, 0.07), VENEER, VENEER.lightened(0.05))
	b.box(Vector3(0.12, 0.04, 0.1), Vector3(0.104, 0.004, 0.074), PALLET)
	# two logs at the back waiting to be peeled, and a pair of dark forklift tracks across the yard floor
	for k in 2:
		b.pole(Vector3(-0.16, 0.012 + 0.016 * k, 0.12), Vector3(0.02, 0.012 + 0.016 * k, 0.12), 0.012, Color("#6b4a2e"), 6)
	for k in 2:
		b.box(Vector3(-0.1 + 0.18 * k, 0.0065, 0.04), Vector3(0.008, 0.001, 0.2), Color("#6a5a40"))
	return b.commit()

static func _plastics(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(4050)
	b.tag = PLAIN
	b.box(Vector3(0, 0.003, 0), Vector3(0.44, 0.006, 0.34), P.CONCRETE_DARK, P.CONCRETE)
	# resin drums in three colours, two rows, each with a darker lid
	var drum_cols := [RESIN_A, RESIN_B, RESIN_C]
	for r in 2:
		for c in 6:
			var col: Color = drum_cols[(c + r) % 3]
			b.prism(Vector3(-0.17 + 0.065 * c, 0.006, -0.08 + 0.07 * r), 0.022, 0.022, 0.044, 8, col, col.darkened(0.2))
	# pallets of bagged pellets: stacked pale sacks, three pallets with three layers
	for k in 3:
		var px := -0.12 + 0.1 * k
		b.box(Vector3(px, 0.012, 0.09), Vector3(0.08, 0.012, 0.06), PALLET)
		for l in 3:
			b.box(Vector3(px, 0.024 + 0.0128 * l, 0.09), Vector3(0.076, 0.011, 0.056), BAG, BAG.darkened(0.06))
	# pipe lengths racked on the right in three colours
	var pipe_cols := [PIPE_A, PIPE_B, PIPE_C]
	for k in 6:
		b.pole(Vector3(0.12, 0.012 + 0.012 * (k / 3), -0.1 + 0.022 * (k % 3) + 0.011 * (k / 3)), Vector3(0.2, 0.012 + 0.012 * (k / 3), -0.1 + 0.022 * (k % 3) + 0.011 * (k / 3)), 0.0075, pipe_cols[k % 3], 6)
	return b.commit()
