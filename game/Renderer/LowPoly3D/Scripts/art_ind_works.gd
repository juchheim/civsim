## Industry (E7) works of the town's edge: the Watt engine (NRG-07), the puddling and rolling mill (MET-14), the Bessemer converter (MET-15), the generator house
## (NRG-08), the gasworks (FIR-13), the waterworks (MED-16), the polytechnic (LRN-15), the museum (ART-11) and the terrace block (BLD-18), docs/MVP/46 §4.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). Every one is an outer work (docs/MVP/31a) and faces +Z, toward the village.
## Colours are fixed (TAG_PLAIN) except fire, furnace glow and window light, which are TAG_EMISSIVE, so an idle works is the same mesh with the light taken out.
##
##   watt_flywheel                        the engine's flywheel alone (axle along X, hub at the origin), turned by the Industry rig
##   watt_engine / watt_engine_idle       a tall brick engine house with round-headed windows, the beam's arm through the back wall, a flywheel pit (the wheel is `watt_flywheel`, fitted at `FLYWHEEL_HUB`), a governor on
##                                        the roof, a boiler house, a tall octagonal chimney (`WATT_SMOKE`); working: windows and firebox lit
##   puddling_mill / puddling_mill_idle   a long shed with a row of furnace doors and three stacks (`MILL_SMOKE`), a rolling-mill annex with a roll stand and a rack of bars,
##                                        a slag heap; working: the doors glow white
##   converter_flame                      the flame alone (base at the origin), scaled in height by the Industry rig
##   bessemer_converter / _idle           a brick tower with two cast standards, the pear-shaped vessel tilted on its trunnions, a ladle gantry and a row of ingot moulds;
##                                        working: a white-orange flame stands out of the mouth; it is its own mesh, `converter_flame`, based at `CONVERTER_SMOKE` and flickered by the rig
##   generator_house / generator_house_idle  a brick hall with a lit lantern roof, the dynamo's belt through the wall, a stack, and a short pole line of crossarms and
##                                        insulators leaving it; working: windows and the lantern lit
##   gasworks / gasworks_idle             a round gasholder inside a frame of cast columns and a brick retort house with a stack (`GAS_SMOKE`), a coke heap, a tar tank;
##                                        working: the retort doors glow and the holder stands high
##   waterworks / waterworks_idle         a brick pump house with a slim chimney (`PUMP_SMOKE`) and a round brick water tower with an iron tank; working: lit and the
##                                        tank full
##   polytechnic / polytechnic_idle       a three-storey brick institute with stone dressings, a glazed workshop roof, a clock cupola and a banner; working: lit
##   museum / museum_idle                 a stone hall with a six-column portico and a pediment, a low dome behind and steps; working: lit
##   terrace_block                        a row of six narrow brick houses under one slate roof, stepped on the slope, two pots on every stack, doors alternating colour
##   sewer_outfall                        a stone headwall in a bank with a brick pipe mouth and an iron grating, murky water running out over a stone sill into a pool; faces +Z, the water side
##   strike_placard                       a pole with a board, held up by the hands outside an idle factory (docs/MVP/41 §9)
extends RefCounted

const BRICK := Color("#9a4a34")
const BRICK_LIGHT := Color("#b45c42")
const BRICK_DARK := Color("#74382a")
const STONE := Color("#8f8a80")
const STONE_LIGHT := Color("#b3ad9f")
const STONE_DARK := Color("#6c675f")
const TIMBER := Color("#6b5038")
const TIMBER_DARK := Color("#4a3726")
const TIMBER_LIGHT := Color("#8a6a48")
const SLATE := Color("#4f5560")
const SLATE_LIGHT := Color("#6a717d")
const CAST := Color("#4d5057")
const CAST_LIGHT := Color("#72777f")
const COAL := Color("#26262b")
const COAL_DARK := Color("#17171a")
const SLAG := Color("#4a4a4d")
const SLAG_LIGHT := Color("#68686c")
const GLASS_DARK := Color("#26323d")
const GLASS_LIT := Color("#e8a64a")
const FIRE := Color("#ff7a2e")
const WHITE_HOT := Color("#ffe6b0")
const WATER_TANK := Color("#3d4a55")
const BRASS := Color("#c9973c")
const BOARD := Color("#d9ccb0")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE

# where each works' smoke leaves it, in the mesh's own frame: the single source a rig reads, and the mesh code below builds its chimneys from
const WATT_SMOKE := Vector3(-0.12, 0.345, -0.05)
const MILL_SMOKE := Vector3(-0.04, 0.215, -0.075)
const CONVERTER_SMOKE := Vector3(0.012, 0.235, 0.0)
const GENERATOR_SMOKE := Vector3(0.06, 0.158, -0.085)
const FLYWHEEL_HUB := Vector3(0.115, 0.07, -0.01)   # where the engine house's flywheel turns (a rig fits `watt_flywheel` here)
const GAS_SMOKE := Vector3(0.115, 0.17, -0.02)
const PUMP_SMOKE := Vector3(-0.07, 0.26, -0.03)

static func build(kit) -> void:
	kit.meshes["watt_engine"] = _watt(kit, true)
	kit.meshes["watt_engine_idle"] = _watt(kit, false)
	kit.meshes["watt_flywheel"] = _flywheel(kit)
	kit.meshes["puddling_mill"] = _mill(kit, true)
	kit.meshes["puddling_mill_idle"] = _mill(kit, false)
	kit.meshes["converter_flame"] = _flame(kit)
	kit.meshes["bessemer_converter"] = _converter(kit, true)
	kit.meshes["bessemer_converter_idle"] = _converter(kit, false)
	kit.meshes["generator_house"] = _generator(kit, true)
	kit.meshes["generator_house_idle"] = _generator(kit, false)
	kit.meshes["gasworks"] = _gasworks(kit, true)
	kit.meshes["gasworks_idle"] = _gasworks(kit, false)
	kit.meshes["waterworks"] = _waterworks(kit, true)
	kit.meshes["waterworks_idle"] = _waterworks(kit, false)
	kit.meshes["polytechnic"] = _polytechnic(kit, true)
	kit.meshes["polytechnic_idle"] = _polytechnic(kit, false)
	kit.meshes["museum"] = _museum(kit, true)
	kit.meshes["museum_idle"] = _museum(kit, false)
	kit.meshes["terrace_block"] = _terrace_block(kit)
	kit.meshes["sewer_outfall"] = _outfall(kit)
	kit.meshes["strike_placard"] = _placard(kit)

# ------------------------------------------------------------------ shared helpers

## A gable roof, ridge along X at height h over a box w (X) by d (Z) standing on y, with a small overhang.
static func _gable(b: M7MeshBuilder, c: Vector3, w: float, d: float, h: float, col: Color, col_back: Color, col_end: Color) -> void:
	var x0 := c.x - w * 0.5 - 0.006
	var x1 := c.x + w * 0.5 + 0.006
	var zf := c.z + d * 0.5 + 0.008
	var zb := c.z - d * 0.5 - 0.008
	var below := Vector3(c.x, c.y - 0.5, c.z)
	b.quad(Vector3(x0, c.y, zf), Vector3(x1, c.y, zf), Vector3(x1, c.y + h, c.z), Vector3(x0, c.y + h, c.z), col, below)
	b.quad(Vector3(x0, c.y, zb), Vector3(x1, c.y, zb), Vector3(x1, c.y + h, c.z), Vector3(x0, c.y + h, c.z), col_back, below)
	b.tri(Vector3(x0 + 0.006, c.y, zf - 0.008), Vector3(x0 + 0.006, c.y, zb + 0.008), Vector3(x0 + 0.006, c.y + h, c.z), col_end, Vector3(c.x, c.y + h * 0.4, c.z))
	b.tri(Vector3(x1 - 0.006, c.y, zf - 0.008), Vector3(x1 - 0.006, c.y, zb + 0.008), Vector3(x1 - 0.006, c.y + h, c.z), col_end, Vector3(c.x, c.y + h * 0.4, c.z))

## A spoked wheel in the YZ plane (axle along X) at p: a rim of segments, spokes and a hub.
static func _spoked_x(b: M7MeshBuilder, p: Vector3, r: float, rim: float, col: Color) -> void:
	for i in 14:
		var a0 := TAU * i / 14.0
		var a1 := TAU * (i + 1) / 14.0
		b.pole(p + Vector3(0, sin(a0), cos(a0)) * r, p + Vector3(0, sin(a1), cos(a1)) * r, rim, col, 4)
	for i in 4:
		var a := PI * i / 4.0
		b.pole(p - Vector3(0, sin(a), cos(a)) * r, p + Vector3(0, sin(a), cos(a)) * r, rim * 0.55, col, 3)
	b.pole(p + Vector3(-0.012, 0, 0), p + Vector3(0.012, 0, 0), rim * 1.6, col, 6)

## A tall brick stack: a stone foot, a tapering shaft in bands and a corbelled cap, base centre p, `sides` faces (4 square, 8 octagonal), height h.
static func _stack(b: M7MeshBuilder, p: Vector3, r: float, h: float, sides: int) -> void:
	var rot := PI / sides
	b.prism(p, r * 1.25, r * 1.05, h * 0.1, sides, BRICK_DARK, BRICK_DARK, rot)
	b.prism(p + Vector3(0, h * 0.1, 0), r * 1.05, r * 0.72, h * 0.82, sides, BRICK, BRICK_DARK, rot)
	for k in 3:
		b.prism(p + Vector3(0, h * (0.28 + 0.2 * k), 0), r * (0.92 - 0.1 * k), r * (0.92 - 0.1 * k), h * 0.018, sides, BRICK_LIGHT, BRICK_LIGHT, rot)
	b.prism(p + Vector3(0, h * 0.92, 0), r * 0.7, r * 0.82, h * 0.08, sides, STONE_LIGHT, STONE, rot)

static func _window(b: M7MeshBuilder, p: Vector3, w: float, h: float, lit: bool, round_head: bool) -> void:
	var gl: Color = GLASS_LIT if lit else GLASS_DARK
	if lit:
		b.tag = EMISSIVE
	b.box(p, Vector3(w, h, 0.003), gl)
	if round_head:
		b.blob(p + Vector3(0, h * 0.5, 0), Vector3(w * 0.5, w * 0.35, 0.0015), 6, 2, gl, 0.0)
	b.tag = PLAIN
	b.box(p + Vector3(0, -h * 0.5 - 0.002, 0.0006), Vector3(w * 1.25, 0.004, 0.005), STONE_LIGHT)
	b.box(p + Vector3(0, h * 0.5 + (w * 0.35 if round_head else 0.0) + 0.0015, 0.0006), Vector3(w * 1.25, 0.004, 0.005), STONE_LIGHT)

# ------------------------------------------------------------------ Watt engine

static func _watt(kit, lit: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2101 if lit else 2102)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.34, 0.008, 0.2), STONE_DARK, STONE)
	# the engine house: tall, brick, round-headed windows in two bays, a slate roof, a stone string course
	b.box(Vector3(0.0, 0.008 + 0.06, 0.0), Vector3(0.18, 0.12, 0.12), BRICK, BRICK_LIGHT)
	b.box(Vector3(0.0, 0.008 + 0.122, 0.0), Vector3(0.19, 0.005, 0.13), STONE_LIGHT, STONE)
	for x in [-0.045, 0.045]:
		_window(b, Vector3(x, 0.008 + 0.062, 0.062), 0.03, 0.06, lit, true)
	b.box(Vector3(0.0, 0.008 + 0.012, 0.062), Vector3(0.036, 0.024, 0.004), COAL_DARK)
	_gable(b, Vector3(0.0, 0.008 + 0.125, 0.0), 0.18, 0.12, 0.05, SLATE, SLATE_LIGHT, BRICK_DARK)
	# the beam's arm leaving the back wall at the top, with its connecting rod down to the flywheel
	b.pole(Vector3(-0.07, 0.125, -0.065), Vector3(-0.07, 0.125, -0.13), 0.006, CAST, 5)
	b.pole(Vector3(-0.07, 0.125, -0.13), Vector3(0.0, 0.06, -0.11), 0.0035, CAST_LIGHT, 4)
	# the flywheel in its pit beside the house, a wide spoked wheel half sunk
	b.pole(Vector3(0.1, 0.07, -0.01), Vector3(0.0, 0.07, -0.01), 0.005, CAST, 5)
	b.box(Vector3(0.115, 0.008, -0.01), Vector3(0.05, 0.014, 0.16), STONE_DARK, STONE)
	# the governor: a spindle on the ridge with two brass balls
	b.pole(Vector3(0.0, 0.183, 0.0), Vector3(0.0, 0.215, 0.0), 0.0025, CAST, 4)
	b.blob(Vector3(-0.012, 0.2, 0.0), Vector3(0.006, 0.006, 0.006), 5, 2, BRASS, 0.0)
	b.blob(Vector3(0.012, 0.2, 0.0), Vector3(0.006, 0.006, 0.006), 5, 2, BRASS, 0.0)
	# the boiler house, a low lean-to at the back left, its firebox door and a coal heap
	b.box(Vector3(-0.115, 0.03, 0.01), Vector3(0.08, 0.044, 0.09), BRICK_DARK, BRICK)
	b.box(Vector3(-0.115, 0.054, 0.01), Vector3(0.088, 0.006, 0.098), SLATE, SLATE_LIGHT)
	if lit:
		b.tag = EMISSIVE
		b.box(Vector3(-0.115, 0.024, 0.0562), Vector3(0.02, 0.018, 0.003), FIRE)
		b.tag = PLAIN
	else:
		b.box(Vector3(-0.115, 0.024, 0.0562), Vector3(0.02, 0.018, 0.003), COAL_DARK)
	if lit:
		b.blob(Vector3(-0.075, 0.016, 0.085), Vector3(0.028, 0.016, 0.02), 6, 3, COAL, 0.2, COAL_DARK)
	# the tall octagonal chimney rising behind the boiler house
	_stack(b, Vector3(WATT_SMOKE.x, 0.008, WATT_SMOKE.z), 0.019, WATT_SMOKE.y - 0.008, 8)
	return b.commit()

## The engine's flywheel on its own, axle along X with the hub at the origin, so a rig can turn it (placed at `FLYWHEEL_HUB`).
static func _flywheel(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2103)
	b.tag = PLAIN
	_spoked_x(b, Vector3.ZERO, 0.065, 0.006, CAST_LIGHT)
	return b.commit()

# ------------------------------------------------------------------ puddling and rolling mill

static func _mill(kit, hot: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2111 if hot else 2112)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.44, 0.008, 0.22), STONE_DARK, STONE)
	# the long furnace shed, brick, a row of furnace doors on the front, a gable roof with a smoke louvre along the ridge
	b.box(Vector3(-0.05, 0.008 + 0.03, 0.0), Vector3(0.3, 0.06, 0.12), BRICK, BRICK_LIGHT)
	_gable(b, Vector3(-0.05, 0.008 + 0.06, 0.0), 0.3, 0.12, 0.04, SLATE, SLATE_LIGHT, BRICK_DARK)
	b.box(Vector3(-0.05, 0.008 + 0.101, 0.0), Vector3(0.26, 0.008, 0.02), TIMBER_DARK)
	for k in 5:
		var fx := -0.15 + 0.05 * k
		b.box(Vector3(fx, 0.008 + 0.022, 0.0615), Vector3(0.026, 0.032, 0.004), BRICK_DARK)
		b.box(Vector3(fx, 0.008 + 0.042, 0.062), Vector3(0.032, 0.005, 0.005), STONE_LIGHT)
		if hot:
			b.tag = EMISSIVE
			b.box(Vector3(fx, 0.008 + 0.02, 0.0642), Vector3(0.016, 0.016, 0.002), WHITE_HOT)
			b.tag = PLAIN
		else:
			b.box(Vector3(fx, 0.008 + 0.02, 0.0642), Vector3(0.016, 0.016, 0.002), COAL_DARK)
	# three stacks along the back, graded in height
	for k in 3:
		_stack(b, Vector3(-0.13 + 0.09 * k, 0.008, -0.075), 0.017, [0.19, 0.215, 0.19][k] - 0.008, 4)
	# the rolling-mill annex at the right: a lower shed open at the front, a roll stand of two rollers and a flywheel on a pit
	b.box(Vector3(0.16, 0.008 + 0.022, -0.01), Vector3(0.1, 0.044, 0.1), BRICK_DARK, BRICK)
	_gable(b, Vector3(0.16, 0.008 + 0.044, -0.01), 0.1, 0.1, 0.028, SLATE_LIGHT, SLATE, BRICK_DARK)
	b.box(Vector3(0.16, 0.008 + 0.018, 0.045), Vector3(0.07, 0.03, 0.004), COAL_DARK)
	b.pole(Vector3(0.135, 0.03, 0.045), Vector3(0.185, 0.03, 0.045), 0.006, CAST_LIGHT, 6)
	b.pole(Vector3(0.135, 0.045, 0.045), Vector3(0.185, 0.045, 0.045), 0.006, CAST_LIGHT, 6)
	_spoked_x(b, Vector3(0.215, 0.05, -0.01), 0.035, 0.004, CAST)
	# a rack of finished bars and rails laid in front of the annex, a bogie with a few more
	for k in 4:
		b.pole(Vector3(0.1, 0.012 + 0.006 * k, 0.1), Vector3(0.21, 0.012 + 0.006 * k, 0.1), 0.0034, CAST_LIGHT if k % 2 == 0 else CAST, 4)
	b.box(Vector3(0.155, 0.006, 0.1), Vector3(0.012, 0.012, 0.03), TIMBER_DARK)
	b.box(Vector3(0.12, 0.006, 0.1), Vector3(0.012, 0.012, 0.03), TIMBER_DARK)
	# the slag heap at the far left, grey and glassy, and a few puddling balls cooling by the doors
	b.blob(Vector3(-0.19, 0.02, 0.09), Vector3(0.05, 0.028, 0.04), 7, 3, SLAG, 0.22, COAL_DARK)
	for k in 5:
		var a := float(k) * 1.3
		b.blob(Vector3(-0.19 + cos(a) * 0.03, 0.036 + 0.004 * (k % 2), 0.09 + sin(a) * 0.022), Vector3(0.01, 0.007, 0.009), 4, 2, SLAG_LIGHT, 0.2, SLAG)
	for k in 3:
		b.blob(Vector3(-0.14 + 0.05 * k, 0.012, 0.085), Vector3(0.011, 0.01, 0.01), 5, 2, FIRE if hot and k != 1 else SLAG, 0.1, SLAG)
	return b.commit()

# ------------------------------------------------------------------ Bessemer converter

## The plume of white-orange flame that stands out of the converter's mouth, on its own so the rig can make it flicker: its base sits at the origin, which the rig places at `CONVERTER_SMOKE`.
static func _flame(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2123)
	b.tag = EMISSIVE
	b.blob(Vector3(0.0, 0.03, 0.012), Vector3(0.022, 0.055, 0.022), 6, 3, FIRE, 0.18, WHITE_HOT)
	b.blob(Vector3(0.002, 0.06, 0.014), Vector3(0.012, 0.035, 0.012), 5, 3, WHITE_HOT, 0.12)
	return b.commit()

static func _converter(kit, hot: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2121 if hot else 2122)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.36, 0.008, 0.22), STONE_DARK, STONE)
	# the brick pit the converter stands in, a platform on top, and two cast standards holding the trunnions
	b.box(Vector3(0.0, 0.008 + 0.04, 0.0), Vector3(0.2, 0.08, 0.13), BRICK, BRICK_LIGHT)
	b.box(Vector3(0.0, 0.008 + 0.082, 0.0), Vector3(0.22, 0.006, 0.15), STONE_LIGHT, STONE)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.box(Vector3(x * 0.055, 0.094 + 0.04, 0.0), Vector3(0.016, 0.08, 0.04), CAST, CAST_LIGHT)
	b.pole(Vector3(-0.07, 0.15, 0.0), Vector3(0.07, 0.15, 0.0), 0.006, CAST_LIGHT, 6)
	# the vessel: a pear tipped a little toward the village, its mouth narrowing, the cap on top
	b.pole(Vector3(0.0, 0.1, -0.012), Vector3(0.0, 0.18, 0.004), 0.037, BRICK_DARK, 8)
	b.pole(Vector3(0.0, 0.18, 0.004), Vector3(0.006, 0.228, 0.02), 0.022, CAST, 8)
	b.pole(Vector3(0.0, 0.1, -0.012), Vector3(0.0, 0.088, -0.014), 0.04, CAST, 8)
	for k in 3:
		b.pole(Vector3(-0.036, 0.11 + 0.025 * k, -0.01 + 0.005 * k), Vector3(0.036, 0.11 + 0.025 * k, -0.01 + 0.005 * k), 0.0028, CAST_LIGHT, 4)
	# the ladle gantry beside the pit: two uprights, a beam, a chain and a ladle, and a row of ingot moulds with ingots in them
	for z in [-0.08, 0.08]:
		var gz: float = z
		b.pole(Vector3(0.15, 0.008, gz), Vector3(0.15, 0.17, gz), 0.005, TIMBER, 4)
	b.pole(Vector3(0.15, 0.17, -0.08), Vector3(0.15, 0.17, 0.08), 0.005, TIMBER_DARK, 4)
	b.pole(Vector3(0.15, 0.17, 0.02), Vector3(0.15, 0.1, 0.02), 0.0012, CAST, 3)
	b.prism(Vector3(0.15, 0.065, 0.02), 0.014, 0.018, 0.035, 7, CAST, COAL_DARK, 0.0, 0.0, true)
	for k in 4:
		b.box(Vector3(-0.15, 0.015, -0.07 + 0.045 * k), Vector3(0.026, 0.024, 0.026), CAST, COAL_DARK)
		b.box(Vector3(-0.15, 0.029, -0.07 + 0.045 * k), Vector3(0.02, 0.006, 0.02), FIRE if hot else CAST_LIGHT)
	return b.commit()

# ------------------------------------------------------------------ generator house

static func _generator(kit, lit: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2131 if lit else 2132)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.38, 0.008, 0.2), STONE_DARK, STONE)
	# a brick hall with a stone plinth and round-headed windows in four bays, a pitched roof with a glazed lantern along the ridge
	b.box(Vector3(-0.03, 0.008 + 0.045, 0.0), Vector3(0.24, 0.09, 0.13), BRICK, BRICK_LIGHT)
	b.box(Vector3(-0.03, 0.008 + 0.006, 0.0), Vector3(0.248, 0.012, 0.138), STONE, STONE_DARK)
	for k in 4:
		_window(b, Vector3(-0.1 + 0.047 * k, 0.008 + 0.05, 0.0665), 0.024, 0.05, lit, true)
	_gable(b, Vector3(-0.03, 0.008 + 0.09, 0.0), 0.24, 0.13, 0.05, SLATE, SLATE_LIGHT, BRICK_DARK)
	b.box(Vector3(-0.03, 0.008 + 0.14, 0.0), Vector3(0.16, 0.022, 0.034), TIMBER_DARK)
	if lit:
		b.tag = EMISSIVE
	b.box(Vector3(-0.03, 0.008 + 0.14, 0.0178), Vector3(0.15, 0.016, 0.003), GLASS_LIT if lit else GLASS_DARK)
	b.tag = PLAIN
	b.box(Vector3(-0.03, 0.008 + 0.153, 0.0), Vector3(0.17, 0.005, 0.04), SLATE_LIGHT)
	# the engine's belt coming through the back wall: a drive wheel on a post and a leather belt up to the roof
	_spoked_x(b, Vector3(-0.17, 0.06, -0.03), 0.045, 0.004, CAST_LIGHT)
	b.pole(Vector3(-0.17, 0.0, -0.03), Vector3(-0.17, 0.06, -0.03), 0.004, CAST, 4)
	b.pole(Vector3(-0.17, 0.105, -0.03), Vector3(-0.12, 0.095, -0.03), 0.004, TIMBER_DARK, 4)
	# a short stack behind
	_stack(b, Vector3(0.06, 0.008, -0.085), 0.014, 0.15, 4)
	# the pole line leaving the hall to the right: three poles with crossarms, glass insulators and thin wires between them
	var px := [0.12, 0.2, 0.28]
	var pz := [0.0, 0.06, 0.13]
	for k in 3:
		var pp := Vector3(px[k], 0.008, pz[k])
		b.pole(pp, pp + Vector3(0, 0.16, 0), 0.0045, TIMBER, 4)
		b.box(pp + Vector3(0, 0.15, 0), Vector3(0.002, 0.004, 0.044), TIMBER_DARK)
		for dz in [-0.018, 0.018]:
			var z: float = dz
			b.pole(pp + Vector3(0, 0.152, z), pp + Vector3(0, 0.162, z), 0.0018, Color("#8fd0c4"), 4)
		if k < 2:
			for dz in [-0.018, 0.018]:
				var z2: float = dz
				b.pole(pp + Vector3(0, 0.162, z2), Vector3(px[k + 1], 0.17, pz[k + 1] + z2), 0.0008, COAL_DARK, 3)
	return b.commit()

# ------------------------------------------------------------------ gasworks

static func _gasworks(kit, live: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2141 if live else 2142)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.38, 0.008, 0.26), STONE_DARK, STONE)
	# the gasholder: a brick tank wall, the iron bell inside a guide frame of eight cast columns joined by two rings
	var gx := -0.07
	var gz := 0.0
	var rise := 0.075 if live else 0.02
	b.prism(Vector3(gx, 0.008, gz), 0.095, 0.095, 0.03, 14, BRICK_DARK, BRICK_DARK, 0.0, 0.0, true)
	b.prism(Vector3(gx, 0.038, gz), 0.088, 0.088, rise, 14, CAST, CAST_LIGHT, 0.0, 0.0, true)
	for k in 8:
		var a := TAU * k / 8.0
		var cx := gx + cos(a) * 0.1
		var cz := gz + sin(a) * 0.1
		b.pole(Vector3(cx, 0.008, cz), Vector3(cx, 0.17, cz), 0.0042, CAST_LIGHT, 4)
	for y in [0.09, 0.165]:
		for k in 8:
			var a0 := TAU * k / 8.0
			var a1 := TAU * (k + 1) / 8.0
			b.pole(Vector3(gx + cos(a0) * 0.1, y, gz + sin(a0) * 0.1), Vector3(gx + cos(a1) * 0.1, y, gz + sin(a1) * 0.1), 0.0028, CAST, 4)
	# the retort house at the right: a brick shed with arched doors in a row, a gable roof and a tall stack
	b.box(Vector3(0.115, 0.008 + 0.035, 0.0), Vector3(0.12, 0.07, 0.15), BRICK, BRICK_LIGHT)
	_gable(b, Vector3(0.115, 0.008 + 0.07, 0.0), 0.12, 0.15, 0.04, SLATE, SLATE_LIGHT, BRICK_DARK)
	for k in 3:
		var dx := 0.082 + 0.033 * k
		b.box(Vector3(dx, 0.008 + 0.022, 0.0765), Vector3(0.02, 0.034, 0.004), BRICK_DARK)
		b.blob(Vector3(dx, 0.008 + 0.039, 0.0765), Vector3(0.01, 0.008, 0.002), 5, 2, BRICK_DARK, 0.0)
		if live:
			b.tag = EMISSIVE
			b.box(Vector3(dx, 0.008 + 0.02, 0.0785), Vector3(0.012, 0.016, 0.002), FIRE)
			b.tag = PLAIN
		else:
			b.box(Vector3(dx, 0.008 + 0.02, 0.0785), Vector3(0.012, 0.016, 0.002), COAL_DARK)
	_stack(b, Vector3(GAS_SMOKE.x, 0.008, GAS_SMOKE.z), 0.014, GAS_SMOKE.y - 0.008, 4)
	# the coke heap in front of the retorts, a tar tank beside the holder and the pipe between them
	b.blob(Vector3(0.12, 0.014, 0.12), Vector3(0.035, 0.016, 0.026), 6, 3, SLAG, 0.2, COAL_DARK)
	b.prism(Vector3(0.0, 0.008, 0.115), 0.025, 0.025, 0.03, 8, CAST, CAST_LIGHT, 0.0, 0.0, true)
	b.pole(Vector3(0.02, 0.02, 0.09), Vector3(0.095, 0.03, 0.04), 0.0045, CAST_LIGHT, 4)
	return b.commit()

# ------------------------------------------------------------------ waterworks

static func _waterworks(kit, live: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2151 if live else 2152)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.32, 0.008, 0.2), STONE_DARK, STONE)
	# the pump house: brick, tall round-headed windows, a stone cornice, a hipped slate roof
	b.box(Vector3(-0.05, 0.008 + 0.04, 0.0), Vector3(0.16, 0.08, 0.12), BRICK, BRICK_LIGHT)
	b.box(Vector3(-0.05, 0.008 + 0.082, 0.0), Vector3(0.17, 0.005, 0.13), STONE_LIGHT, STONE)
	for x in [-0.085, -0.05, -0.015]:
		_window(b, Vector3(x, 0.008 + 0.042, 0.062), 0.022, 0.05, live, true)
	_gable(b, Vector3(-0.05, 0.008 + 0.085, 0.0), 0.16, 0.12, 0.04, SLATE, SLATE_LIGHT, BRICK_DARK)
	_stack(b, Vector3(PUMP_SMOKE.x, 0.008, PUMP_SMOKE.z), 0.012, PUMP_SMOKE.y - 0.008, 8)
	# the water tower: a round brick shaft, an iron tank on a stone ring, a conical roof, a stand pipe to the pump house
	var tx := 0.1
	b.prism(Vector3(tx, 0.008, 0.0), 0.04, 0.034, 0.17, 10, BRICK, BRICK_DARK, 0.0, 0.0, true)
	b.prism(Vector3(tx, 0.178, 0.0), 0.05, 0.05, 0.005, 10, STONE_LIGHT, STONE, 0.0, 0.0, true)
	b.prism(Vector3(tx, 0.183, 0.0), 0.046, 0.046, 0.05, 10, WATER_TANK if live else CAST, CAST_LIGHT, 0.0, 0.0, true)
	b.prism(Vector3(tx, 0.233, 0.0), 0.052, 0.0, 0.032, 10, SLATE, SLATE_LIGHT)
	for k in 6:
		var y := 0.04 + 0.028 * k
		b.box(Vector3(tx + 0.036, y, 0.0), Vector3(0.006, 0.014, 0.008), COAL_DARK)
	b.pole(Vector3(0.03, 0.02, 0.0), Vector3(tx - 0.036, 0.02, 0.0), 0.006, CAST, 6)
	if live:
		# the outfall at the foot of the tower: a thin stream into a stone basin
		b.pole(Vector3(tx + 0.04, 0.02, 0.0), Vector3(tx + 0.07, 0.014, 0.01), 0.004, Color("#6aa3c4"), 4)
		b.box(Vector3(tx + 0.08, 0.012, 0.012), Vector3(0.04, 0.012, 0.03), Color("#3a5a74"), Color("#4a7090"))
	return b.commit()

# ------------------------------------------------------------------ sewer outfall

## Where a town's sewer comes out (MED-12, `sewer_system`): the pipe through a stone headwall set into the bank, a grating across its mouth, and a murky stream over a stone sill into a pool.
## Faces +Z (the water side), the bank behind it at -Z. A town stands it where its ground runs down to the river (docs/MVP/46 §7b).
static func _outfall(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2171)
	b.tag = PLAIN
	var below := Vector3(0.0, -0.5, 0.0)
	# the bank: a low earth mound the headwall is set into, a stone apron at its foot
	b.blob(Vector3(0.0, 0.03, -0.075), Vector3(0.17, 0.052, 0.08), 8, 3, Color("#6a5a40"), 0.12, Color("#55482f"))
	b.box(Vector3(0.0, 0.004, 0.02), Vector3(0.22, 0.008, 0.16), STONE_DARK, STONE)
	# the headwall: dressed stone with a coping, wing walls splaying out to either side
	b.box(Vector3(0.0, 0.008 + 0.03, -0.05), Vector3(0.18, 0.06, 0.036), STONE, STONE_LIGHT)
	b.box(Vector3(0.0, 0.008 + 0.063, -0.05), Vector3(0.19, 0.008, 0.044), STONE_LIGHT, STONE)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.box(Vector3(x * 0.1, 0.008 + 0.02, -0.025), Vector3(0.018, 0.04, 0.07), STONE_DARK, STONE)
	# the pipe: a brick barrel standing out of the wall, a dark mouth, a stone ring round it
	b.pole(Vector3(0.0, 0.052, -0.055), Vector3(0.0, 0.052, 0.014), 0.03, BRICK, 10)
	b.pole(Vector3(0.0, 0.052, 0.012), Vector3(0.0, 0.052, 0.0145), 0.036, STONE_LIGHT, 10)
	b.pole(Vector3(0.0, 0.052, 0.0135), Vector3(0.0, 0.052, 0.0152), 0.025, COAL_DARK, 10)
	# the grating across the mouth: five iron bars and a cross rail
	for k in 5:
		var gx := -0.02 + 0.01 * k
		b.pole(Vector3(gx, 0.03, 0.019), Vector3(gx, 0.074, 0.019), 0.0016, CAST, 4)
	b.pole(Vector3(-0.026, 0.052, 0.019), Vector3(0.026, 0.052, 0.019), 0.0016, CAST, 4)
	# the stream: murky green-brown over the sill, widening into a pool; a paler thread down its middle
	var murk := Color("#6a6452")
	var murk_light := Color("#8d8570")
	b.box(Vector3(0.0, 0.008 + 0.004, 0.034), Vector3(0.07, 0.008, 0.016), STONE_LIGHT, STONE)
	b.quad(Vector3(-0.018, 0.0095, 0.03), Vector3(0.018, 0.0095, 0.03), Vector3(0.05, 0.0095, 0.115), Vector3(-0.05, 0.0095, 0.115), murk, below)
	b.quad(Vector3(-0.007, 0.0105, 0.03), Vector3(0.007, 0.0105, 0.03), Vector3(0.012, 0.0105, 0.1), Vector3(-0.012, 0.0105, 0.1), murk_light, below)
	b.blob(Vector3(0.0, 0.006, 0.125), Vector3(0.075, 0.004, 0.04), 9, 2, murk, 0.0, Color("#4f4a3c"))
	# stones in the pool and a stained patch on the wall under the pipe
	b.blob(Vector3(0.055, 0.012, 0.1), Vector3(0.016, 0.011, 0.014), 6, 3, STONE_DARK, 0.2)
	b.blob(Vector3(-0.06, 0.012, 0.13), Vector3(0.018, 0.012, 0.016), 6, 3, STONE, 0.2)
	b.quad(Vector3(-0.016, 0.0085, -0.031), Vector3(0.016, 0.0085, -0.031), Vector3(0.012, 0.022, -0.031), Vector3(-0.012, 0.022, -0.031), STONE_DARK, Vector3(0.0, 0.03, -0.5))
	return b.commit()

# ------------------------------------------------------------------ polytechnic

static func _polytechnic(kit, lit: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2161 if lit else 2162)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.32, 0.008, 0.2), STONE_DARK, STONE)
	# three storeys of brick with stone bands, a window grid, a central stone doorway with steps
	b.box(Vector3(0.0, 0.008 + 0.055, 0.0), Vector3(0.26, 0.11, 0.12), BRICK, BRICK_LIGHT)
	for y in [0.044, 0.082]:
		b.box(Vector3(0.0, 0.008 + y, 0.0), Vector3(0.268, 0.004, 0.128), STONE_LIGHT, STONE)
	for row in 3:
		for k in 5:
			if row == 0 and k == 2:
				continue
			_window(b, Vector3(-0.092 + 0.046 * k, 0.008 + 0.028 + 0.038 * row, 0.062), 0.02, 0.022, lit, false)
	b.box(Vector3(0.0, 0.008 + 0.022, 0.064), Vector3(0.03, 0.04, 0.004), TIMBER_DARK)
	b.box(Vector3(0.0, 0.008 + 0.046, 0.064), Vector3(0.042, 0.006, 0.01), STONE_LIGHT)
	for k in 3:
		b.box(Vector3(0.0, 0.008 + 0.004 + 0.004 * k, 0.07 + 0.012 * (2 - k)), Vector3(0.05, 0.004, 0.014), STONE_LIGHT, STONE)
	# a glazed workshop roof behind a parapet, a clock cupola on the ridge and a banner pole
	b.box(Vector3(0.0, 0.008 + 0.114, 0.0), Vector3(0.27, 0.008, 0.13), STONE, STONE_LIGHT)
	_gable(b, Vector3(0.0, 0.008 + 0.118, -0.01), 0.22, 0.1, 0.042, SLATE, SLATE_LIGHT, BRICK_DARK)
	if lit:
		b.tag = EMISSIVE
	b.box(Vector3(0.0, 0.008 + 0.13, 0.0415), Vector3(0.18, 0.016, 0.003), GLASS_LIT if lit else GLASS_DARK)
	b.tag = PLAIN
	b.box(Vector3(0.0, 0.008 + 0.168, -0.01), Vector3(0.036, 0.04, 0.036), STONE_LIGHT, STONE)
	b.prism(Vector3(0.0, 0.008 + 0.208, -0.01), 0.026, 0.0, 0.03, 4, SLATE, SLATE_LIGHT, PI / 4.0)
	b.box(Vector3(0.0, 0.008 + 0.17, 0.0092), Vector3(0.022, 0.022, 0.002), BOARD)
	b.pole(Vector3(0.1, 0.008 + 0.118, 0.04), Vector3(0.1, 0.008 + 0.2, 0.04), 0.0022, TIMBER_DARK, 4)
	b.box(Vector3(0.112, 0.008 + 0.19, 0.04), Vector3(0.024, 0.014, 0.002), BRASS)
	return b.commit()

# ------------------------------------------------------------------ museum

static func _museum(kit, lit: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2171 if lit else 2172)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.32, 0.008, 0.22), STONE_DARK, STONE)
	# a pale stone hall: wide, low, with tall windows in the wings and a six-column portico on a stepped base
	b.box(Vector3(0.0, 0.008 + 0.045, -0.01), Vector3(0.26, 0.09, 0.12), STONE_LIGHT, Color("#cfc9ba"))
	b.box(Vector3(0.0, 0.008 + 0.093, -0.01), Vector3(0.27, 0.006, 0.13), STONE, STONE_LIGHT)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		for k in 2:
			_window(b, Vector3(x * (0.085 + 0.034 * k), 0.008 + 0.05, 0.0515), 0.02, 0.05, lit, false)
	for k in 4:
		b.box(Vector3(0.0, 0.008 + 0.004 + 0.004 * k, 0.07 + 0.01 * (3 - k)), Vector3(0.16, 0.004, 0.02), STONE_LIGHT, Color("#cfc9ba"))
	for k in 6:
		var cx := -0.065 + 0.026 * k
		b.prism(Vector3(cx, 0.024, 0.088), 0.007, 0.0062, 0.07, 8, Color("#e0dac8"), STONE_LIGHT, 0.0, 0.0, true)
	b.box(Vector3(0.0, 0.098, 0.088), Vector3(0.18, 0.008, 0.03), STONE_LIGHT, STONE)
	# the pediment over the portico and a low dome behind the ridge
	var below := Vector3(0.0, 0.06, 0.088)
	b.tri(Vector3(-0.09, 0.102, 0.103), Vector3(0.09, 0.102, 0.103), Vector3(0.0, 0.14, 0.103), Color("#d8d2c2"), below)
	b.tri(Vector3(-0.09, 0.102, 0.073), Vector3(0.0, 0.14, 0.073), Vector3(0.09, 0.102, 0.073), STONE, below)
	b.quad(Vector3(-0.09, 0.102, 0.103), Vector3(0.0, 0.14, 0.103), Vector3(0.0, 0.14, 0.073), Vector3(-0.09, 0.102, 0.073), SLATE, below)
	b.quad(Vector3(0.09, 0.102, 0.103), Vector3(0.09, 0.102, 0.073), Vector3(0.0, 0.14, 0.073), Vector3(0.0, 0.14, 0.103), SLATE_LIGHT, below)
	b.blob(Vector3(0.0, 0.1, -0.02), Vector3(0.06, 0.05, 0.06), 10, 4, Color("#9aa7a8"), 0.0, STONE)
	b.prism(Vector3(0.0, 0.147, -0.02), 0.012, 0.0, 0.02, 6, STONE_LIGHT, STONE_LIGHT)
	if lit:
		b.tag = EMISSIVE
		b.box(Vector3(0.0, 0.008 + 0.022, 0.0615), Vector3(0.03, 0.03, 0.002), GLASS_LIT)
		b.tag = PLAIN
	return b.commit()

# ------------------------------------------------------------------ terrace block

static func _terrace_block(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2181)
	b.tag = PLAIN
	b.box(Vector3(0, 0.003, 0), Vector3(0.34, 0.006, 0.12), STONE_DARK, STONE)
	# six narrow brick houses in one row: each its own door and window, a slate roof in one run, two chimney pots on a stack at each party wall
	var hw := 0.052
	for k in 6:
		var x := -0.13 + hw * k
		var brick: Color = BRICK if k % 2 == 0 else BRICK_LIGHT
		b.box(Vector3(x, 0.006 + 0.03, 0.0), Vector3(hw - 0.002, 0.06, 0.08), brick, BRICK_LIGHT)
		b.box(Vector3(x - 0.012, 0.006 + 0.016, 0.0415), Vector3(0.014, 0.028, 0.003), TIMBER_DARK if k % 2 == 0 else Color("#2f5a46"))
		b.box(Vector3(x + 0.012, 0.006 + 0.034, 0.0415), Vector3(0.014, 0.02, 0.003), GLASS_DARK)
		b.box(Vector3(x + 0.012, 0.006 + 0.048, 0.0415), Vector3(0.014, 0.012, 0.003), GLASS_DARK)
		b.box(Vector3(x, 0.006 + 0.0615, 0.0), Vector3(hw + 0.002, 0.004, 0.088), STONE, STONE_LIGHT)
	_gable(b, Vector3(0.0, 0.006 + 0.062, 0.0), 0.31, 0.08, 0.03, SLATE, SLATE_LIGHT, BRICK_DARK)
	for k in 7:
		var sx := -0.156 + hw * k
		b.box(Vector3(sx, 0.006 + 0.088, 0.0), Vector3(0.012, 0.032, 0.014), BRICK_DARK, BRICK)
		for dz in [-0.004, 0.004]:
			var z: float = dz
			b.prism(Vector3(sx, 0.006 + 0.104, z), 0.0036, 0.0032, 0.014, 5, Color("#a85a38"), Color("#a85a38"))
	return b.commit()

# ------------------------------------------------------------------ strike placard

static func _placard(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2191)
	b.tag = PLAIN
	b.pole(Vector3(0, 0.0, 0), Vector3(0, 0.15, 0), 0.0035, TIMBER, 4)
	b.box(Vector3(0, 0.138, 0.003), Vector3(0.06, 0.04, 0.003), BOARD)
	b.box(Vector3(0, 0.138, 0.0048), Vector3(0.04, 0.005, 0.0015), Color("#8a2f28"))
	b.box(Vector3(0, 0.128, 0.0048), Vector3(0.03, 0.004, 0.0015), Color("#8a2f28"))
	return b.commit()
