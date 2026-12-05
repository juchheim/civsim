## Modern (E8) city and voice: the skyscraper block (BLD-15), the suburb (TER-13), the assembly hall (MEC-12), the laboratory (LRN-12), the hospital (MED-13/14), the studio (ART-12/13)
## and the broadcast mast (COM-14/15), docs/MVP/47 §4.5, §4.7 and §4.9.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). Works face +Z, toward the village. The skyscraper block rises inside the central district, the suburb replaces
## the Industry terrace block at the town edge, the assembly hall replaces the Discovery factory and the laboratory the Industry polytechnic (docs/MVP/47 §3). Colours are fixed (TAG_PLAIN)
## except window and lamp light, which is TAG_EMISSIVE, so an idle works is the same mesh with the light taken out. Nothing here moves; smoke and the mast's pulse are the rig's job.
##
##   sky_block_1 / _2 / _3        a plaza with one, two or three glass-and-concrete towers of different heights (the sim's count of towers): a blue curtain wall with lit panes, a setback crown
##                                and a mast; the panes glow (they are emissive), so the block reads at night with no state of its own
##   suburb_block                 a green plot with six detached houses (gables, garages, driveways), a curved street, two trees and a mailbox row; a housing-cap step, so the sim's count sets how many stand
##   assembly_hall / _idle        a long low hall with a sawtooth roof glazed toward +Z, a conveyor gantry to a loading dock with two bay doors, a slim vent stack (`ASSEMBLY_SMOKE`); working: roof
##                                lights and bay doors lit
##   laboratory / _idle           a tall glass-fronted slab on a lower wing, a rooftop array of a dish and two antennas and a plant box; working: the front panes lit
##   hospital                     a pale block and a lower wing with rows of windows, a red cross on the front, a canopy over an ambulance bay (one state: it is a building, not a work)
##   intelligence_office / _idle  a nondescript grey office block with narrow windows, a rooftop forest of antennas and a dish, a flagpole and a barrier gate (WAR-19); working: a few windows lit late
##   studio / _idle               a windowless shed with a marquee over the door, a billboard on the roof and a short mast; working: the marquee and the billboard lit
##   broadcast_mast / _idle       a tall lattice mast banded red and white near the top with two dishes and a dark lamp cap; the rig adds the blinking lamp (`mast_lamp`) and the radiating pulse rings
##                                (`mast_ring`) while it is working
##   mast_lamp                    the red aircraft-warning lamp alone, centred at the origin and emissive, blinked by the rig at `MAST_TOP`
##   mast_ring                    a thin flat ring in the horizontal plane (radius 0.05), emissive pale red, scaled up and in again by the rig as a broadcast pulse
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE

const STEEL := Color("#6b7380")
const STEEL_DARK := Color("#454b55")
const STACK_RED := Color("#b8473a")
const HOUSE_WALLS := [Color("#e8e2d2"), Color("#d8c9a8"), Color("#c3d0d8"), Color("#e6cfc0"), Color("#cfdcc4"), Color("#dcd6e0")]
const HOUSE_ROOFS := [Color("#6b4a3a"), Color("#4f5560"), Color("#8a4a38"), Color("#5a5048")]
const LAWN := Color("#8fb868")
const LAWN_DARK := Color("#7aa456")
const DRIVE := Color("#b8b4aa")
const TRUNK := Color("#5a4228")
const LEAF := Color("#4f8a46")
const HOSPITAL_RED := Color("#d03a32")
const MARQUEE := Color("#ffd27a")
const BILLBOARD := Color("#e8e0c8")
const LAMP_RED := Color("#ff4a3a")

const ASSEMBLY_SMOKE := Vector3(0.18, 0.16, -0.08)      # the hall's vent stack top
const MAST_TOP := Vector3(0.0, 0.52, 0.0)                # the broadcast mast's lamp (the rig puts a pulse ring here)

static func build(kit) -> void:
	for n in [1, 2, 3]:
		kit.meshes["sky_block_%d" % n] = _sky_block(kit, n)
	kit.meshes["suburb_block"] = _suburb(kit)
	kit.meshes["assembly_hall"] = _assembly(kit, true)
	kit.meshes["assembly_hall_idle"] = _assembly(kit, false)
	kit.meshes["laboratory"] = _lab(kit, true)
	kit.meshes["laboratory_idle"] = _lab(kit, false)
	kit.meshes["hospital"] = _hospital(kit)
	kit.meshes["intelligence_office"] = _office(kit, true)
	kit.meshes["intelligence_office_idle"] = _office(kit, false)
	kit.meshes["studio"] = _studio(kit, true)
	kit.meshes["studio_idle"] = _studio(kit, false)
	kit.meshes["broadcast_mast"] = _mast(kit, true)
	kit.meshes["broadcast_mast_idle"] = _mast(kit, false)
	kit.meshes["mast_lamp"] = _mast_lamp(kit)
	kit.meshes["mast_ring"] = _mast_ring(kit)

# ------------------------------------------------------------------ helpers

## A flat pane (two triangles) set a hair off a face: centre c, the face's outward axis `n` (a unit axis), half-width hw along the face's horizontal, half-height hh.
static func _pane(b: M7MeshBuilder, c: Vector3, n: Vector3, hw: float, hh: float, col: Color) -> void:
	var across := Vector3(n.z, 0.0, -n.x) if absf(n.y) < 0.5 else Vector3.RIGHT
	var up := Vector3.UP
	var o := c + n * 0.0009
	b.quad(o - across * hw - up * hh, o + across * hw - up * hh, o + across * hw + up * hh, o - across * hw + up * hh, col, c - n)

## A tower of w by d by h standing on y0 at (cx, cz): a blue curtain wall with lit panes on its four faces, a setback crown, a rooftop box and a mast.
static func _tower(b: M7MeshBuilder, cx: float, cz: float, w: float, d: float, h: float, y0: float) -> void:
	b.box(Vector3(cx, y0 + h * 0.5, cz), Vector3(w, h, d), P.GLASS_BLUE, P.CONCRETE_DARK)
	# vertical concrete mullions at the corners so the glass block has an edge
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			var x: float = sx
			var z: float = sz
			b.box(Vector3(cx + x * (w * 0.5), y0 + h * 0.5, cz + z * (d * 0.5)), Vector3(0.006, h, 0.006), P.CONCRETE)
	# the crown: a setback box and a rooftop plant box, and a slim mast
	b.box(Vector3(cx, y0 + h + 0.012, cz), Vector3(w * 0.72, 0.024, d * 0.72), P.CONCRETE, P.CONCRETE_LIGHT)
	b.box(Vector3(cx - w * 0.15, y0 + h + 0.03, cz + d * 0.1), Vector3(w * 0.26, 0.012, d * 0.26), P.CONCRETE_DARK)
	b.pole(Vector3(cx + w * 0.12, y0 + h + 0.024, cz - d * 0.1), Vector3(cx + w * 0.12, y0 + h + 0.1, cz - d * 0.1), 0.0025, STEEL, 4)
	# lit panes: a scatter of warm windows (about a third) in two columns on each floor, on all four faces
	b.tag = EMISSIVE
	var floors := int(h / 0.032)
	for f in floors:
		var y := y0 + 0.02 + 0.032 * f
		for col in 2:
			var off := (-0.25 + 0.5 * col) * w
			var offd := (-0.25 + 0.5 * col) * d
			if b.rnd() < 0.34:
				_pane(b, Vector3(cx + off, y, cz + d * 0.5), Vector3(0, 0, 1), w * 0.17, 0.0085, P.GLASS_LIT)
			if b.rnd() < 0.34:
				_pane(b, Vector3(cx + off, y, cz - d * 0.5), Vector3(0, 0, -1), w * 0.17, 0.0085, P.GLASS_LIT)
			if b.rnd() < 0.34:
				_pane(b, Vector3(cx + w * 0.5, y, cz + offd), Vector3(1, 0, 0), d * 0.17, 0.0085, P.GLASS_LIT)
			if b.rnd() < 0.34:
				_pane(b, Vector3(cx - w * 0.5, y, cz + offd), Vector3(-1, 0, 0), d * 0.17, 0.0085, P.GLASS_LIT)
	b.tag = PLAIN

# ------------------------------------------------------------------ skyscrapers and suburb

static func _sky_block(kit, count: int) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3500 + count)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.44, 0.008, 0.4), P.CONCRETE_DARK, P.CONCRETE)
	# a small paved plaza at the front with two trees in planters and a low pavilion
	b.box(Vector3(0.0, 0.0095, 0.155), Vector3(0.3, 0.003, 0.07), P.CONCRETE_LIGHT)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.box(Vector3(x * 0.12, 0.016, 0.16), Vector3(0.026, 0.016, 0.026), P.CONCRETE_DARK, P.CONCRETE)
		b.blob(Vector3(x * 0.12, 0.04, 0.16), Vector3(0.022, 0.026, 0.022), 5, 3, LEAF, 0.2)
	match count:
		1:
			_tower(b, 0.0, -0.02, 0.15, 0.15, 0.5, 0.008)
		2:
			_tower(b, -0.08, -0.05, 0.14, 0.14, 0.5, 0.008)
			_tower(b, 0.1, 0.03, 0.12, 0.12, 0.36, 0.008)
		_:
			_tower(b, -0.1, -0.07, 0.13, 0.13, 0.52, 0.008)
			_tower(b, 0.1, -0.02, 0.12, 0.12, 0.38, 0.008)
			_tower(b, -0.01, 0.08, 0.1, 0.1, 0.27, 0.008)
	return b.commit()

## A pitched roof over a w by d footing, ridge along X: two sloped quads and two gable-end triangles.
static func _gable(b: M7MeshBuilder, c: Vector3, w: float, d: float, h: float, roof: Color, wall: Color) -> void:
	var a := Vector3(c.x - w * 0.5, c.y, c.z - d * 0.5)
	var bb := Vector3(c.x + w * 0.5, c.y, c.z - d * 0.5)
	var cc := Vector3(c.x + w * 0.5, c.y, c.z + d * 0.5)
	var dd := Vector3(c.x - w * 0.5, c.y, c.z + d * 0.5)
	var r0 := Vector3(c.x - w * 0.5, c.y + h, c.z)
	var r1 := Vector3(c.x + w * 0.5, c.y + h, c.z)
	b.quad(a, bb, r1, r0, roof, c + Vector3(0, -1, 0))
	b.quad(dd, cc, r1, r0, roof.darkened(0.08), c + Vector3(0, -1, 0))
	b.tri(a, dd, r0, wall, c + Vector3(1, 0, 0))
	b.tri(bb, cc, r1, wall, c + Vector3(-1, 0, 0))

static func _suburb(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3510)
	b.tag = PLAIN
	b.box(Vector3(0, 0.003, 0), Vector3(0.56, 0.006, 0.46), LAWN_DARK, LAWN)
	# the street: a gently curved asphalt strip across the plot from the left to the right, with a pale kerb either side
	var segs := 8
	for i in segs:
		var t0 := -1.0 + 2.0 * i / segs
		var t1 := -1.0 + 2.0 * (i + 1) / segs
		var z0 := 0.02 + 0.05 * sin(t0 * 1.6)
		var z1 := 0.02 + 0.05 * sin(t1 * 1.6)
		b.quad(Vector3(t0 * 0.28, 0.0068, z0 - 0.03), Vector3(t1 * 0.28, 0.0068, z1 - 0.03), Vector3(t1 * 0.28, 0.0068, z1 + 0.03), Vector3(t0 * 0.28, 0.0068, z0 + 0.03), P.ASPHALT, Vector3(0, -1, 0))
		b.quad(Vector3(t0 * 0.28, 0.0072, z0 - 0.0015), Vector3(t1 * 0.28, 0.0072, z1 - 0.0015), Vector3(t1 * 0.28, 0.0072, z1 + 0.0015), Vector3(t0 * 0.28, 0.0072, z0 + 0.0015), P.ASPHALT_LINE, Vector3(0, -1, 0))
	# six houses, three on each side of the street, each with a garage, a driveway and a gable roof
	var k := 0
	for side in [-1.0, 1.0]:
		var sd: float = side
		for col in 3:
			var x := -0.18 + 0.18 * col
			var zs := 0.02 + 0.05 * sin(x / 0.28 * 1.6)
			var z: float = zs + sd * 0.12
			var wall: Color = HOUSE_WALLS[k % HOUSE_WALLS.size()]
			var roof: Color = HOUSE_ROOFS[(k + 1) % HOUSE_ROOFS.size()]
			var face := -sd   # the front door faces the street
			b.box(Vector3(x, 0.006 + 0.014, z), Vector3(0.08, 0.028, 0.06), wall, wall)
			_gable(b, Vector3(x, 0.034, z), 0.086, 0.066, 0.026, roof, wall)
			b.box(Vector3(x + 0.052, 0.006 + 0.01, z), Vector3(0.026, 0.02, 0.05), wall.darkened(0.06), wall)
			b.box(Vector3(x + 0.052, 0.0268, z), Vector3(0.03, 0.004, 0.054), roof.darkened(0.1))
			# a door and two windows on the street face, a driveway to the kerb
			b.box(Vector3(x - 0.012, 0.016, z + face * 0.0305), Vector3(0.012, 0.018, 0.002), TRUNK)
			b.box(Vector3(x + 0.016, 0.0185, z + face * 0.0305), Vector3(0.014, 0.012, 0.002), P.GLASS_BLUE)
			b.box(Vector3(x + 0.052, 0.0072, z + face * 0.045), Vector3(0.024, 0.0014, 0.04), DRIVE)
			# a tree in the back yard
			b.prism(Vector3(x - 0.02, 0.006, z - face * 0.07), 0.003, 0.0025, 0.016, 4, TRUNK, TRUNK)
			b.blob(Vector3(x - 0.02, 0.03, z - face * 0.07), Vector3(0.016, 0.018, 0.016), 5, 3, LEAF, 0.2)
			k += 1
	return b.commit()

# ------------------------------------------------------------------ assembly hall

static func _assembly(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3520 if working else 3521)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.6, 0.008, 0.34), P.CONCRETE_DARK, P.CONCRETE)
	# the hall: long and low, pale concrete walls with a continuous ribbon of windows along the front
	b.box(Vector3(-0.03, 0.008 + 0.035, 0.0), Vector3(0.44, 0.07, 0.2), P.CONCRETE_LIGHT, P.CONCRETE)
	for k in 8:
		var wx := -0.22 + 0.056 * k
		var col: Color = P.GLASS_BLUE.darkened(0.45)
		if working:
			b.tag = EMISSIVE
			col = P.GLASS_LIT.darkened(0.45)
		b.box(Vector3(wx, 0.008 + 0.04, 0.1015), Vector3(0.034, 0.016, 0.003), col)
		b.tag = PLAIN
	# the sawtooth roof: four teeth stacked along Z, each rising to a vertical glazed face toward +Z
	var teeth := 4
	var d := 0.2 / teeth
	var y0 := 0.008 + 0.07
	for t in teeth:
		var z0 := -0.1 + d * t
		var x0 := -0.25
		var x1 := 0.19
		b.quad(Vector3(x0, y0, z0), Vector3(x1, y0, z0), Vector3(x1, y0 + 0.032, z0 + d), Vector3(x0, y0 + 0.032, z0 + d), P.CONCRETE_DARK, Vector3(0, y0 - 1.0, z0))
		var glass: Color = P.GLASS_BLUE.darkened(0.4)
		if working:
			b.tag = EMISSIVE
			glass = P.GLASS_LIT.darkened(0.55)   # a big glazed area: a dim amber, or the whole roof blooms white
		b.quad(Vector3(x0, y0, z0 + d), Vector3(x1, y0, z0 + d), Vector3(x1, y0 + 0.032, z0 + d), Vector3(x0, y0 + 0.032, z0 + d), glass, Vector3(0, y0, z0))
		b.tag = PLAIN
		b.tri(Vector3(x0, y0, z0), Vector3(x0, y0, z0 + d), Vector3(x0, y0 + 0.032, z0 + d), P.CONCRETE, Vector3(x0 + 1.0, y0, z0))
		b.tri(Vector3(x1, y0, z0), Vector3(x1, y0, z0 + d), Vector3(x1, y0 + 0.032, z0 + d), P.CONCRETE, Vector3(x1 - 1.0, y0, z0))
	# the loading dock on the right: a low block with two bay doors facing the front, and a canopy
	b.box(Vector3(0.24, 0.008 + 0.025, 0.04), Vector3(0.1, 0.05, 0.14), P.CONCRETE_LIGHT, P.CONCRETE)
	for k in 2:
		var bx := 0.215 + 0.05 * k
		var door: Color = STEEL_DARK
		if working:
			b.tag = EMISSIVE
			door = P.GLASS_LIT.darkened(0.5)
		b.box(Vector3(bx, 0.008 + 0.02, 0.1115), Vector3(0.034, 0.034, 0.003), door)
		b.tag = PLAIN
	b.box(Vector3(0.24, 0.008 + 0.054, 0.1), Vector3(0.11, 0.004, 0.05), P.CONCRETE_DARK)
	# a conveyor gantry climbing from the dock to the hall's roof, and a slim vent stack at the back
	b.pole(Vector3(0.19, 0.06, 0.0), Vector3(0.12, 0.1, -0.02), 0.004, STEEL, 4)
	b.pole(Vector3(0.2, 0.06, 0.012), Vector3(0.13, 0.1, -0.008), 0.004, STEEL_DARK, 4)
	b.prism(Vector3(ASSEMBLY_SMOKE.x, 0.078, ASSEMBLY_SMOKE.z), 0.011, 0.008, ASSEMBLY_SMOKE.y - 0.078, 6, STEEL, STEEL_DARK)
	# a row of finished vehicles parked on the left: four small coloured blocks (body colours chosen, since a work's mesh has no owner tint)
	for k in 4:
		var cars := [Color("#c9473a"), Color("#3f6fa8"), Color("#d8cc6a"), Color("#e8e4d8")]
		b.box(Vector3(-0.24 + 0.034 * k, 0.012, 0.135), Vector3(0.024, 0.012, 0.044), cars[k])
		b.box(Vector3(-0.24 + 0.034 * k, 0.0205, 0.134), Vector3(0.02, 0.007, 0.024), P.GLASS_BLUE.darkened(0.4))
	return b.commit()

# ------------------------------------------------------------------ laboratory and hospital

static func _lab(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3530 if working else 3531)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.42, 0.008, 0.3), P.CONCRETE_DARK, P.CONCRETE)
	# the slab: tall, glass-fronted, on a lower wing to the right; mullions between panes
	b.box(Vector3(-0.06, 0.008 + 0.12, -0.02), Vector3(0.2, 0.24, 0.12), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(0.1, 0.008 + 0.04, 0.0), Vector3(0.16, 0.08, 0.14), P.CONCRETE, P.CONCRETE_LIGHT)
	var rows := 6
	for r in rows:
		for c in 4:
			var px := -0.06 - 0.075 + 0.05 * c
			var py := 0.008 + 0.025 + 0.037 * r
			var col: Color = P.GLASS_BLUE.darkened(0.3)
			if working and ((r + c) % 3 != 0):
				b.tag = EMISSIVE
				col = P.GLASS_LIT
			b.box(Vector3(px + 0.0125, py, 0.0415), Vector3(0.036, 0.026, 0.003), col)
			b.tag = PLAIN
	for c in 5:
		b.box(Vector3(-0.145 + 0.05 * c, 0.008 + 0.12, 0.0425), Vector3(0.004, 0.24, 0.002), P.CONCRETE)
	# the wing's windows, a low ribbon
	for c in 3:
		var col2: Color = P.GLASS_BLUE.darkened(0.3)
		if working:
			b.tag = EMISSIVE
			col2 = P.GLASS_LIT
		b.box(Vector3(0.055 + 0.045 * c, 0.008 + 0.045, 0.0715), Vector3(0.03, 0.02, 0.003), col2)
		b.tag = PLAIN
	# the roof: a dish on a mast, two antennas and a plant box
	b.pole(Vector3(-0.1, 0.248, -0.02), Vector3(-0.1, 0.285, -0.02), 0.003, STEEL, 4)
	b.prism(Vector3(-0.1, 0.285, -0.02), 0.022, 0.006, 0.012, 8, P.ALUMINIUM, P.ALUMINIUM_DARK)
	b.pole(Vector3(-0.02, 0.248, -0.04), Vector3(-0.02, 0.3, -0.04), 0.002, STEEL, 4)
	b.pole(Vector3(-0.005, 0.248, -0.04), Vector3(-0.005, 0.285, -0.04), 0.002, STEEL, 4)
	b.box(Vector3(-0.06, 0.256, 0.0), Vector3(0.06, 0.016, 0.04), P.CONCRETE_DARK)
	# a small garden court at the front: two benches' worth of paving and a tree
	b.box(Vector3(-0.04, 0.0095, 0.1), Vector3(0.18, 0.003, 0.07), P.CONCRETE_LIGHT)
	b.blob(Vector3(0.1, 0.04, 0.11), Vector3(0.026, 0.03, 0.026), 5, 3, LEAF, 0.2)
	b.prism(Vector3(0.1, 0.008, 0.11), 0.004, 0.003, 0.02, 4, TRUNK, TRUNK)
	return b.commit()

static func _hospital(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3540)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.44, 0.008, 0.32), P.CONCRETE_DARK, P.CONCRETE)
	# the main block (four storeys) and a lower wing, both white with rows of pale windows
	b.box(Vector3(-0.07, 0.008 + 0.075, -0.02), Vector3(0.22, 0.15, 0.12), P.REACTOR_WHITE, P.CONCRETE_LIGHT)
	b.box(Vector3(0.1, 0.008 + 0.035, 0.0), Vector3(0.14, 0.07, 0.12), P.REACTOR_WHITE, P.CONCRETE_LIGHT)
	for r in 4:
		for c in 5:
			b.box(Vector3(-0.15 + 0.04 * c, 0.008 + 0.02 + 0.034 * r, 0.0415), Vector3(0.022, 0.016, 0.003), P.GLASS_BLUE)
	for c in 3:
		for r in 2:
			b.box(Vector3(0.07 + 0.04 * c, 0.008 + 0.02 + 0.03 * r, 0.0615), Vector3(0.022, 0.014, 0.003), P.GLASS_BLUE)
	# the cross: a red plus on the front of the main block above the entrance
	b.box(Vector3(-0.07, 0.008 + 0.128, 0.0415), Vector3(0.012, 0.04, 0.003), HOSPITAL_RED)
	b.box(Vector3(-0.07, 0.008 + 0.128, 0.0415), Vector3(0.04, 0.012, 0.003), HOSPITAL_RED)
	# the entrance canopy and the ambulance bay on the wing's front: a low roof on two posts, and a dark bay
	b.box(Vector3(0.1, 0.008 + 0.034, 0.1), Vector3(0.14, 0.004, 0.07), P.CONCRETE)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.pole(Vector3(0.1 + x * 0.065, 0.008, 0.125), Vector3(0.1 + x * 0.065, 0.04, 0.125), 0.003, P.CONCRETE_DARK, 4)
	b.box(Vector3(0.1, 0.008 + 0.014, 0.0615), Vector3(0.05, 0.026, 0.003), STEEL_DARK)
	# the roof: a helipad disc with an H, on a low plinth, beside a plant box
	b.prism(Vector3(-0.1, 0.008 + 0.15, -0.02), 0.04, 0.04, 0.004, 12, P.CONCRETE_DARK, P.CONCRETE)
	b.box(Vector3(-0.1, 0.008 + 0.1545, -0.02), Vector3(0.006, 0.0008, 0.03), P.ASPHALT_LINE)
	b.box(Vector3(-0.1, 0.008 + 0.1545, -0.02), Vector3(0.026, 0.0008, 0.006), P.ASPHALT_LINE)
	b.box(Vector3(0.0, 0.008 + 0.158, -0.02), Vector3(0.05, 0.016, 0.05), P.CONCRETE_DARK)
	return b.commit()

# ------------------------------------------------------------------ studio and mast

static func _studio(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3550 if working else 3551)
	b.tag = PLAIN
	b.box(Vector3(0, 0.003, 0), Vector3(0.3, 0.006, 0.22), P.CONCRETE_DARK, P.CONCRETE)
	# a windowless shed with a flat roof, and a darker band along its top
	b.box(Vector3(0, 0.006 + 0.03, 0.0), Vector3(0.22, 0.06, 0.12), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(0, 0.006 + 0.058, 0.0), Vector3(0.224, 0.008, 0.124), P.CONCRETE_DARK)
	# the marquee over the door at the front: a canopy with a lit board, and a door beneath
	b.box(Vector3(0.0, 0.006 + 0.032, 0.08), Vector3(0.1, 0.004, 0.04), P.CONCRETE_DARK)
	var board: Color = MARQUEE if working else STEEL_DARK
	if working:
		b.tag = EMISSIVE
	b.box(Vector3(0.0, 0.006 + 0.044, 0.0615), Vector3(0.09, 0.016, 0.003), board)
	b.tag = PLAIN
	b.box(Vector3(0.0, 0.006 + 0.014, 0.0615), Vector3(0.03, 0.026, 0.003), STEEL_DARK)
	# the billboard on the roof: a frame on two legs with a board, lit when working
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.pole(Vector3(x * 0.05 - 0.02, 0.064, -0.01), Vector3(x * 0.05 - 0.02, 0.1, -0.01), 0.003, STEEL, 4)
	var face: Color = BILLBOARD if working else BILLBOARD.darkened(0.35)
	if working:
		b.tag = EMISSIVE
	b.box(Vector3(-0.02, 0.11, -0.005), Vector3(0.14, 0.04, 0.004), face)
	b.tag = PLAIN
	# a short mast on the roof's right, with a small dish
	b.pole(Vector3(0.08, 0.064, -0.03), Vector3(0.08, 0.16, -0.03), 0.003, STEEL, 4)
	b.prism(Vector3(0.08, 0.13, -0.03), 0.014, 0.004, 0.008, 8, P.ALUMINIUM, P.ALUMINIUM_DARK)
	# two kerbside lamps and a pair of parked broadcast vans
	b.box(Vector3(-0.1, 0.012, 0.1), Vector3(0.028, 0.014, 0.05), P.CONCRETE_LIGHT)
	b.box(Vector3(-0.1, 0.021, 0.1), Vector3(0.022, 0.006, 0.026), P.GLASS_BLUE.darkened(0.4))
	b.box(Vector3(-0.06, 0.012, 0.1), Vector3(0.028, 0.014, 0.05), P.CONCRETE_LIGHT)
	b.pole(Vector3(-0.06, 0.02, 0.1), Vector3(-0.06, 0.04, 0.1), 0.0018, STEEL, 4)
	return b.commit()

static func _mast(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3560 if working else 3561)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.16, 0.008, 0.16), P.CONCRETE_DARK, P.CONCRETE)
	b.box(Vector3(0.05, 0.016, 0.05), Vector3(0.05, 0.016, 0.04), P.CONCRETE_LIGHT)   # the transmitter hut at the foot
	# a four-legged lattice mast: legs leaning in, a cross brace every 0.08, banded red and white from 0.36 up
	var foot := 0.04
	var top := 0.01
	var height := MAST_TOP.y
	for sx in [-1.0, 1.0]:
		for sz in [-1.0, 1.0]:
			var x: float = sx
			var z: float = sz
			b.pole(Vector3(x * foot, 0.008, z * foot), Vector3(x * top, height, z * top), 0.003, STEEL, 4)
	for k in 6:
		var y := 0.04 + 0.08 * k
		var f := lerpf(foot, top, (y - 0.008) / (height - 0.008))
		var band := STACK_RED if y > 0.36 and k % 2 == 0 else STEEL_DARK
		b.box(Vector3(0, y, f), Vector3(f * 2.0, 0.003, 0.003), band)
		b.box(Vector3(0, y, -f), Vector3(f * 2.0, 0.003, 0.003), band)
		b.box(Vector3(f, y, 0), Vector3(0.003, 0.003, f * 2.0), band)
		b.box(Vector3(-f, y, 0), Vector3(0.003, 0.003, f * 2.0), band)
	# two dishes near the top on the front, and a pole above the last brace with the lamp on it
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.prism(Vector3(x * 0.022, 0.4, 0.02), 0.016, 0.005, 0.01, 8, P.ALUMINIUM, P.ALUMINIUM_DARK)
	b.pole(Vector3(0, height - 0.02, 0), Vector3(0, height + 0.005, 0), 0.0025, STEEL, 4)
	# the lamp cap: dark; the rig puts the lit, blinking lamp on it while the mast is working
	b.blob(Vector3(0, height + 0.012, 0), Vector3(0.007, 0.007, 0.007), 5, 3, STEEL_DARK, 0.0)
	return b.commit()

static func _mast_lamp(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3562)
	b.tag = EMISSIVE
	b.blob(Vector3.ZERO, Vector3(0.0085, 0.0085, 0.0085), 5, 3, LAMP_RED, 0.0)
	return b.commit()

static func _mast_ring(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3563)
	b.tag = EMISSIVE
	var sides := 18
	var r0 := 0.047
	var r1 := 0.05
	for i in sides:
		var a0 := TAU * i / sides
		var a1 := TAU * (i + 1) / sides
		b.quad(Vector3(cos(a0) * r0, 0, sin(a0) * r0), Vector3(cos(a1) * r0, 0, sin(a1) * r0), Vector3(cos(a1) * r1, 0, sin(a1) * r1), Vector3(cos(a0) * r1, 0, sin(a0) * r1), LAMP_RED.lightened(0.35), Vector3(0, -1, 0))
		b.quad(Vector3(cos(a0) * r0, 0, sin(a0) * r0), Vector3(cos(a1) * r0, 0, sin(a1) * r0), Vector3(cos(a1) * r1, 0, sin(a1) * r1), Vector3(cos(a0) * r1, 0, sin(a0) * r1), LAMP_RED.lightened(0.35), Vector3(0, 1, 0))
	return b.commit()

# ------------------------------------------------------------------ intelligence office

static func _office(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3570 if working else 3571)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.36, 0.008, 0.28), P.CONCRETE_DARK, P.CONCRETE)
	# a plain three-storey block in dark grey concrete, windows narrow and few
	b.box(Vector3(-0.02, 0.008 + 0.06, -0.02), Vector3(0.24, 0.12, 0.13), Color("#8a919a"), Color("#a0a7b0"))
	for r in 3:
		for c in 5:
			var col: Color = P.GLASS_BLUE.darkened(0.55)
			# a few windows lit late: the same four panes each night
			if working and ((r * 5 + c) % 4 == 1):
				b.tag = EMISSIVE
				col = P.GLASS_LIT.darkened(0.3)
			b.box(Vector3(-0.1 + 0.05 * c, 0.008 + 0.025 + 0.036 * r, 0.0465), Vector3(0.012, 0.022, 0.003), col)
			b.tag = PLAIN
	# the roof: a plant box, a dish on a short mast, and a cluster of thin antennas of different heights
	b.box(Vector3(0.06, 0.008 + 0.128, -0.04), Vector3(0.08, 0.016, 0.05), P.CONCRETE_DARK)
	b.pole(Vector3(-0.08, 0.128, -0.03), Vector3(-0.08, 0.17, -0.03), 0.003, STEEL, 4)
	b.prism(Vector3(-0.08, 0.17, -0.03), 0.02, 0.005, 0.01, 8, P.ALUMINIUM, P.ALUMINIUM_DARK)
	for k in 5:
		b.pole(Vector3(-0.0 + 0.016 * k, 0.128, 0.0), Vector3(0.0 + 0.016 * k, 0.15 + 0.014 * (k % 3), 0.0), 0.0016, STEEL, 3)
	# a flagpole and a barrier gate at the front, with a guard booth
	b.pole(Vector3(0.14, 0.008, 0.1), Vector3(0.14, 0.15, 0.1), 0.0025, STEEL, 4)
	b.box(Vector3(0.158, 0.13, 0.1), Vector3(0.03, 0.02, 0.002), Color("#3a4a6a"))
	b.box(Vector3(-0.1, 0.008 + 0.014, 0.115), Vector3(0.04, 0.028, 0.03), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(-0.04, 0.02, 0.115), Vector3(0.08, 0.004, 0.004), Color("#c0392b"))
	return b.commit()
