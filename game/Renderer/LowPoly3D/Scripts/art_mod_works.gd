## Modern (E8) heavy and food works: the open pit (MIN-14), the fertilizer works (CHM-12), the cold store (FOD-12), the aluminium works (MET-16) and the electric arc furnace (FIR-14), docs/MVP/47 §4.9.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). Every one is an outer work (docs/MVP/31a) facing +Z, toward the village; the pit stands on the mined tile.
## Colours are fixed (TAG_PLAIN) except furnace and window light, which is TAG_EMISSIVE, so an idle works is the same mesh with the light taken out. Smoke and steam are the rig's job, from the points below.
##
##   open_pit / _idle            a terraced crater: a raised spoil rim, three earth-coloured benches stepping down to a dark floor, a haul ramp, a crusher and conveyor on the rim; working: a yellow
##                               haul truck stands on the ramp; idle: no truck and a pool of water on the floor
##   fertilizer_works / _idle    three white storage silos with cone roofs, a tall reactor column with a pale vent (`FERT_VENT`), a pipe bank, a bagging shed with stacked white sacks; working: shed lit
##   cold_store / _idle          a windowless pale-blue block with a loading dock and a strip curtain door, a row of rooftop condenser fans, and a snowflake sign; working: the sign and the dock lit
##   aluminium_works / _idle     a long ribbed pot-room shed with a bright ridge vent, a rectifier yard of three big transformers with busbars, two stacks (`ALU_SMOKE`), stacked ingots; working: the ridge
##                               and the shed's end glow orange
##   arc_furnace / _idle         a round furnace shell on legs with three graphite electrodes through its lid, a gantry crane over it, a scrap heap and a ladle, a dust stack (`ARC_SMOKE`); working: the
##                               lid and the furnace door glow
##
## Slice 3 adds the enrichment works (WAR-16) and the emission-control scrubber (NRG-17):
##   enrichment_works / _idle        a long plain hall with two ventilation stacks and a fenced yard: all a rival ever sees of one (docs/MVP/47 §4.10): it looks like a power works, with no sign of what it makes
##   enrichment_works_own / _own_idle  the same hall as the owner sees it: a closed hangar door at the end and a covered warhead trailer in the yard; `_own` is working (vents breathe, a lit door), `_own_idle` dark
##   emission_scrubber               a squat green-grey scrubber tower with a pipe elbow and a vapour cap, stood beside a stack (placed by the wiring where NRG-17 holds), a bolt-on, not a work
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE

const STEEL := Color("#6b7380")
const STEEL_DARK := Color("#454b55")
const EARTH_A := Color("#8f6f4c")
const EARTH_B := Color("#a8855c")
const EARTH_C := Color("#6e5438")
const EARTH_DARK := Color("#3e3226")
const ORE_GREY := Color("#5a5650")
const PUDDLE := Color("#4f86ad")
const TRUCK_YELLOW := Color("#e0b02a")
const SILO := Color("#e8ecef")
const SACK := Color("#efe8d4")
const COLD_BLUE := Color("#c2d4e0")
const COLD_BLUE_DARK := Color("#8fa8ba")
const SIGN_ICE := Color("#9fd8ff")
const HOT := Color("#ff8a2a")
const HOT_WHITE := Color("#ffe6b0")
const SCRAP := Color("#5a4a40")
const SCRAP_DARK := Color("#3a2f28")
const INGOT := Color("#cfd6dd")

const FERT_VENT := Vector3(-0.17, 0.3, -0.07)      # the reactor column's pale vent
const ALU_SMOKE := Vector3(0.2, 0.26, -0.09)       # the first stack's top (the other stands beside it)
const ENRICH_VENT := Vector3(0.12, 0.2, -0.05)     # the first ventilation stack's top (the second stands beside it)
const ARC_SMOKE := Vector3(0.15, 0.3, -0.02)        # the dust stack's top

static func build(kit) -> void:
	kit.meshes["open_pit"] = _pit(kit, true)
	kit.meshes["open_pit_idle"] = _pit(kit, false)
	kit.meshes["fertilizer_works"] = _fertilizer(kit, true)
	kit.meshes["fertilizer_works_idle"] = _fertilizer(kit, false)
	kit.meshes["cold_store"] = _cold(kit, true)
	kit.meshes["cold_store_idle"] = _cold(kit, false)
	kit.meshes["aluminium_works"] = _aluminium(kit, true)
	kit.meshes["aluminium_works_idle"] = _aluminium(kit, false)
	kit.meshes["arc_furnace"] = _arc(kit, true)
	kit.meshes["arc_furnace_idle"] = _arc(kit, false)
	kit.meshes["enrichment_works"] = _enrich(kit, true, false)
	kit.meshes["enrichment_works_idle"] = _enrich(kit, false, false)
	kit.meshes["enrichment_works_own"] = _enrich(kit, true, true)
	kit.meshes["enrichment_works_own_idle"] = _enrich(kit, false, true)
	kit.meshes["emission_scrubber"] = _scrubber(kit)

# ------------------------------------------------------------------ open pit

## A flat annulus (a ring of quads) at height y between radii r0 and r1, up-facing, centred at (cx, cz) and slightly squashed in Z.
static func _ring(b: M7MeshBuilder, cx: float, cz: float, r0: float, r1: float, y: float, col: Color, sides: int = 14, squash: float = 0.82) -> void:
	for i in sides:
		var a0 := TAU * i / sides
		var a1 := TAU * (i + 1) / sides
		var p00 := Vector3(cx + cos(a0) * r0, y, cz + sin(a0) * r0 * squash)
		var p01 := Vector3(cx + cos(a1) * r0, y, cz + sin(a1) * r0 * squash)
		var p10 := Vector3(cx + cos(a0) * r1, y, cz + sin(a0) * r1 * squash)
		var p11 := Vector3(cx + cos(a1) * r1, y, cz + sin(a1) * r1 * squash)
		b.quad(p00, p01, p11, p10, col, Vector3(cx, y - 1.0, cz))

## The wall between two terraces: a ring of quads at radius r from height y0 up to y1. It faces toward the pit's centre (a bench's riser seen from inside the pit), or away from it for the spoil rim's outer slope.
static func _wall(b: M7MeshBuilder, cx: float, cz: float, r: float, y0: float, y1: float, col: Color, sides: int = 14, squash: float = 0.82, outward: bool = false) -> void:
	for i in sides:
		var a0 := TAU * i / sides
		var a1 := TAU * (i + 1) / sides
		var p00 := Vector3(cx + cos(a0) * r, y0, cz + sin(a0) * r * squash)
		var p01 := Vector3(cx + cos(a1) * r, y0, cz + sin(a1) * r * squash)
		var am := (a0 + a1) * 0.5
		# the normal is turned away from the hint: a point beyond the wall for an inward face, the pit's centre for an outward one
		var hint := Vector3(cx, (y0 + y1) * 0.5, cz) if outward else Vector3(cx + cos(am) * r * 3.0, (y0 + y1) * 0.5, cz + sin(am) * r * squash * 3.0)
		b.quad(p00, p01, Vector3(p01.x, y1, p01.z), Vector3(p00.x, y1, p00.z), col, hint)

static func _pit(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3700 if working else 3701)
	b.tag = PLAIN
	b.box(Vector3(0, 0.003, 0), Vector3(0.74, 0.006, 0.6), EARTH_DARK, Color("#7a6648"))
	# the rim of spoil: a raised ring sloping up from the ground, then three benches stepping down to the floor
	var cx := 0.0
	var cz := 0.0
	_ring(b, cx, cz, 0.3, 0.35, 0.006, EARTH_C)
	_ring(b, cx, cz, 0.25, 0.3, 0.04, EARTH_A)
	_wall(b, cx, cz, 0.3, 0.006, 0.04, EARTH_C.darkened(0.1), 14, 0.82, true)
	_wall(b, cx, cz, 0.25, 0.03, 0.04, EARTH_C)
	_ring(b, cx, cz, 0.18, 0.25, 0.03, EARTH_B)
	_wall(b, cx, cz, 0.18, 0.02, 0.03, EARTH_C)
	_ring(b, cx, cz, 0.11, 0.18, 0.02, EARTH_A)
	_wall(b, cx, cz, 0.11, 0.011, 0.02, EARTH_C)
	# the floor: dark ore, or a pool of water when the pit stands idle
	_ring(b, cx, cz, 0.0, 0.11, 0.011, ORE_GREY if working else PUDDLE, 12)
	# the haul ramp: a pale dirt strip cutting down the front benches from the rim to the floor
	for k in 4:
		var f0 := float(k) / 4.0
		var f1 := float(k + 1) / 4.0
		var y0 := lerpf(0.04, 0.013, f0)
		var y1 := lerpf(0.04, 0.013, f1)
		var z0 := lerpf(0.255, 0.07, f0)
		var z1 := lerpf(0.255, 0.07, f1)
		b.quad(Vector3(0.07, y0 + 0.001, z0 * 0.82), Vector3(0.13, y0 + 0.001, z0 * 0.82), Vector3(0.13, y1 + 0.001, z1 * 0.82), Vector3(0.07, y1 + 0.001, z1 * 0.82), Color("#b9a27a"), Vector3(0.1, y0 - 1.0, z0))
	# a crusher and a conveyor on the rim at the back: a boxy hopper on legs, a belt rising to a stockpile
	b.box(Vector3(-0.2, 0.06, -0.24), Vector3(0.07, 0.04, 0.06), STEEL, STEEL)
	b.pole(Vector3(-0.23, 0.04, -0.22), Vector3(-0.23, 0.02, -0.26), 0.003, STEEL_DARK, 4)
	b.pole(Vector3(-0.17, 0.04, -0.22), Vector3(-0.17, 0.02, -0.26), 0.003, STEEL_DARK, 4)
	b.pole(Vector3(-0.17, 0.06, -0.24), Vector3(-0.06, 0.12, -0.3), 0.005, STEEL_DARK, 4)
	b.blob(Vector3(-0.04, 0.03, -0.3), Vector3(0.05, 0.03, 0.04), 6, 3, ORE_GREY, 0.2, EARTH_DARK)
	if working:
		# the haul truck on the ramp: a big yellow dump truck, bed raised a little at the back
		b.box(Vector3(0.1, 0.03, 0.14), Vector3(0.05, 0.016, 0.07), TRUCK_YELLOW, TRUCK_YELLOW.lightened(0.1))
		b.box(Vector3(0.1, 0.04, 0.115), Vector3(0.054, 0.016, 0.034), TRUCK_YELLOW.darkened(0.1))
		b.box(Vector3(0.1, 0.036, 0.186), Vector3(0.044, 0.016, 0.02), STEEL_DARK)
		for sx in [-1.0, 1.0]:
			var x: float = sx
			b.box(Vector3(0.1 + x * 0.027, 0.022, 0.12), Vector3(0.008, 0.016, 0.016), STEEL_DARK)
			b.box(Vector3(0.1 + x * 0.027, 0.022, 0.16), Vector3(0.008, 0.016, 0.016), STEEL_DARK)
	return b.commit()

# ------------------------------------------------------------------ fertilizer works

static func _fertilizer(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3710 if working else 3711)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.56, 0.008, 0.34), P.CONCRETE_DARK, P.CONCRETE)
	# three white storage silos in a row along the back, with cone roofs and a catwalk across the tops
	for k in 3:
		var sx := -0.1 + 0.1 * k
		b.prism(Vector3(sx, 0.008, -0.08), 0.034, 0.034, 0.16, 10, SILO, P.CONCRETE_LIGHT)
		b.prism(Vector3(sx, 0.168, -0.08), 0.036, 0.0, 0.026, 10, P.CONCRETE_DARK, P.CONCRETE_DARK)
	b.box(Vector3(0.0, 0.18, -0.08), Vector3(0.24, 0.004, 0.012), STEEL)
	# the reactor column at the left: tall and slim with platforms, a vent at the top that breathes pale vapour
	b.prism(Vector3(FERT_VENT.x, 0.008, FERT_VENT.z), 0.026, 0.024, FERT_VENT.y - 0.008 - 0.02, 8, P.CONCRETE_LIGHT, P.CONCRETE_LIGHT)
	b.prism(Vector3(FERT_VENT.x, FERT_VENT.y - 0.02, FERT_VENT.z), 0.024, 0.01, 0.02, 8, STEEL, STEEL_DARK)
	for lvl in [0.3, 0.6]:
		b.prism(Vector3(FERT_VENT.x, 0.008 + (FERT_VENT.y - 0.03) * lvl, FERT_VENT.z), 0.034, 0.034, 0.004, 8, STEEL, STEEL)
	# a pipe bank in front of the silos: three runs on posts, bending down into the bagging shed
	for k in 3:
		b.pole(Vector3(-0.15, 0.03 + 0.008 * k, 0.0), Vector3(0.13, 0.03 + 0.008 * k, 0.0), 0.0026, P.CONCRETE_LIGHT if k % 2 == 0 else STEEL, 4)
	for px in [-0.12, -0.04, 0.04, 0.12]:
		b.pole(Vector3(px, 0.008, 0.0), Vector3(px, 0.044, 0.0), 0.002, STEEL_DARK, 4)
	# the bagging shed at the right-hand front: a low hall with a lit door and stacks of white sacks beside it
	b.box(Vector3(0.14, 0.008 + 0.025, 0.08), Vector3(0.18, 0.05, 0.1), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(0.14, 0.008 + 0.054, 0.08), Vector3(0.19, 0.006, 0.11), P.CONCRETE_DARK)
	var door: Color = STEEL_DARK
	if working:
		b.tag = EMISSIVE
		door = P.GLASS_LIT.darkened(0.45)
	b.box(Vector3(0.14, 0.008 + 0.022, 0.1315), Vector3(0.06, 0.036, 0.003), door)
	b.tag = PLAIN
	for k in 5:
		b.box(Vector3(-0.1 + 0.032 * (k % 3), 0.014 + 0.012 * (k / 3), 0.11), Vector3(0.028, 0.01, 0.018), SACK, SACK.darkened(0.06))
	return b.commit()

# ------------------------------------------------------------------ cold store

static func _cold(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3720 if working else 3721)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.5, 0.008, 0.34), P.CONCRETE_DARK, P.CONCRETE)
	# the block: windowless, pale blue, with a darker plinth and a slightly raised parapet
	b.box(Vector3(-0.02, 0.008 + 0.05, -0.01), Vector3(0.38, 0.1, 0.22), COLD_BLUE, COLD_BLUE.lightened(0.1))
	b.box(Vector3(-0.02, 0.008 + 0.012, -0.01), Vector3(0.384, 0.024, 0.224), COLD_BLUE_DARK)
	b.box(Vector3(-0.02, 0.008 + 0.102, -0.01), Vector3(0.39, 0.008, 0.23), P.CONCRETE_LIGHT)
	# the loading dock on the front: a raised platform, two roll doors with strip curtains, a canopy
	b.box(Vector3(0.0, 0.008 + 0.01, 0.13), Vector3(0.3, 0.02, 0.05), P.CONCRETE)
	for k in 2:
		var dx := -0.08 + 0.16 * k
		b.box(Vector3(dx, 0.008 + 0.046, 0.1015), Vector3(0.07, 0.056, 0.003), STEEL_DARK)
		for s in 6:
			b.box(Vector3(dx - 0.03 + 0.012 * s, 0.008 + 0.046, 0.1035), Vector3(0.008, 0.052, 0.0012), P.CONCRETE_LIGHT if s % 2 == 0 else COLD_BLUE_DARK)
	b.box(Vector3(0.0, 0.008 + 0.082, 0.12), Vector3(0.28, 0.004, 0.04), P.CONCRETE_DARK)
	# the snowflake sign on the wall at the left, lit when working: a plate with six arms
	var sign_col: Color = SIGN_ICE if working else COLD_BLUE_DARK
	b.box(Vector3(-0.17, 0.008 + 0.07, 0.1015), Vector3(0.05, 0.05, 0.002), STEEL_DARK)
	if working:
		b.tag = EMISSIVE
	for k in 3:
		var a := PI * k / 3.0
		b.box(Vector3(-0.17, 0.008 + 0.07, 0.1035), Vector3(0.04 * absf(cos(a)) + 0.005, 0.04 * absf(sin(a)) + 0.005, 0.001), sign_col)
	b.tag = PLAIN
	# the rooftop condensers: a row of four boxes with a round fan grille each, and a pipe run
	for k in 4:
		var rx := -0.15 + 0.09 * k
		b.box(Vector3(rx, 0.008 + 0.124, -0.01), Vector3(0.07, 0.026, 0.1), P.CONCRETE, P.CONCRETE_LIGHT)
		b.prism(Vector3(rx, 0.008 + 0.137, -0.01), 0.026, 0.026, 0.002, 10, STEEL_DARK, STEEL)
	b.pole(Vector3(-0.19, 0.008 + 0.112, -0.06), Vector3(0.17, 0.008 + 0.112, -0.06), 0.003, STEEL, 4)
	return b.commit()

# ------------------------------------------------------------------ aluminium works

static func _aluminium(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3730 if working else 3731)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.64, 0.008, 0.36), P.CONCRETE_DARK, P.CONCRETE)
	# the pot-room: a long low shed with vertical ribs along the front and a raised ridge vent along the top
	b.box(Vector3(-0.08, 0.008 + 0.04, -0.02), Vector3(0.44, 0.08, 0.16), P.CONCRETE, P.CONCRETE_LIGHT)
	for k in 14:
		b.box(Vector3(-0.28 + 0.032 * k, 0.008 + 0.04, 0.0615), Vector3(0.006, 0.076, 0.003), P.CONCRETE_DARK)
	b.box(Vector3(-0.08, 0.008 + 0.088, -0.02), Vector3(0.4, 0.016, 0.06), P.CONCRETE_DARK)
	var ridge: Color = STEEL_DARK
	if working:
		b.tag = EMISSIVE
		ridge = HOT.darkened(0.2)
	b.box(Vector3(-0.08, 0.008 + 0.0985, -0.02), Vector3(0.38, 0.004, 0.034), ridge)
	# the shed's front windows: a low glowing ribbon high on the wall
	for k in 6:
		var col: Color = P.GLASS_BLUE.darkened(0.45)
		if working:
			col = HOT.darkened(0.45)
		b.box(Vector3(-0.25 + 0.034 * k * 2.0, 0.008 + 0.068, 0.0625), Vector3(0.032, 0.012, 0.003), col)
	b.tag = PLAIN
	# the rectifier yard on the right: three big transformers with busbars between them and two cooling fins
	for k in 3:
		var tx := 0.2 + 0.0 * k
		b.box(Vector3(tx, 0.008 + 0.028, -0.09 + 0.09 * k), Vector3(0.1, 0.056, 0.06), STEEL_DARK, STEEL)
		for f in 5:
			b.box(Vector3(tx + 0.056, 0.008 + 0.03, -0.09 + 0.09 * k - 0.02 + 0.01 * f), Vector3(0.008, 0.044, 0.003), STEEL)
		b.pole(Vector3(tx, 0.064, -0.09 + 0.09 * k), Vector3(tx, 0.08, -0.09 + 0.09 * k), 0.003, P.ALUMINIUM_DARK, 4)
	b.pole(Vector3(0.2, 0.086, -0.09), Vector3(0.2, 0.086, 0.09), 0.003, P.ALUMINIUM_DARK, 4)
	# two stacks behind the pot-room at the right-hand end
	b.prism(Vector3(ALU_SMOKE.x, 0.008, ALU_SMOKE.z), 0.017, 0.012, ALU_SMOKE.y - 0.008, 8, P.CONCRETE_LIGHT, STEEL_DARK)
	b.prism(Vector3(ALU_SMOKE.x - 0.05, 0.008, ALU_SMOKE.z), 0.013, 0.009, ALU_SMOKE.y - 0.04, 8, P.CONCRETE, STEEL_DARK)
	# the alumina silos at the left-hand front and stacked ingots beside the shed
	for k in 2:
		b.prism(Vector3(-0.27 + 0.05 * k, 0.008, 0.12), 0.022, 0.022, 0.07, 8, P.REACTOR_WHITE, P.CONCRETE_LIGHT)
		b.prism(Vector3(-0.27 + 0.05 * k, 0.078, 0.12), 0.023, 0.0, 0.016, 8, P.CONCRETE_DARK, P.CONCRETE_DARK)
	for k in 6:
		b.box(Vector3(-0.07 + 0.03 * (k % 3), 0.014 + 0.012 * (k / 3), 0.13), Vector3(0.026, 0.01, 0.014), INGOT, INGOT.lightened(0.08))
	return b.commit()

# ------------------------------------------------------------------ electric arc furnace

static func _arc(kit, working: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3740 if working else 3741)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.56, 0.008, 0.36), P.CONCRETE_DARK, P.CONCRETE)
	# the melt shop: a tall open-fronted shed over the furnace, a gantry crane across its mouth
	b.box(Vector3(-0.06, 0.008 + 0.09, -0.06), Vector3(0.3, 0.18, 0.12), P.CONCRETE, P.CONCRETE_LIGHT)
	b.box(Vector3(-0.06, 0.008 + 0.095, 0.0), Vector3(0.28, 0.14, 0.003), STEEL_DARK)
	# the furnace shell on legs: a squat cylinder with a domed lid, three graphite electrodes rising through it
	b.prism(Vector3(-0.06, 0.008 + 0.02, 0.02), 0.06, 0.06, 0.05, 12, STEEL, STEEL_DARK)
	b.prism(Vector3(-0.06, 0.008 + 0.07, 0.02), 0.06, 0.04, 0.016, 12, STEEL_DARK, STEEL)
	for k in 3:
		var a := TAU * k / 3.0
		b.pole(Vector3(-0.06 + cos(a) * 0.02, 0.008 + 0.086, 0.02 + sin(a) * 0.02), Vector3(-0.06 + cos(a) * 0.02, 0.008 + 0.17, 0.02 + sin(a) * 0.02), 0.0045, Color("#2a2a2e"), 5)
	if working:
		# the furnace glows: the open pour door at the front and the lid's gap
		b.tag = EMISSIVE
		b.box(Vector3(-0.06, 0.008 + 0.04, 0.0805), Vector3(0.05, 0.02, 0.003), HOT)
		b.box(Vector3(-0.06, 0.008 + 0.079, 0.02), Vector3(0.08, 0.004, 0.08), HOT.darkened(0.2))
		b.tag = PLAIN
	else:
		b.box(Vector3(-0.06, 0.008 + 0.04, 0.0805), Vector3(0.05, 0.02, 0.003), STEEL_DARK)
	# the overhead crane: two rails and a bridge with a hook, over the shed's mouth
	b.box(Vector3(-0.06, 0.008 + 0.185, -0.06), Vector3(0.3, 0.006, 0.004), STEEL)
	b.box(Vector3(-0.06, 0.008 + 0.18, -0.02), Vector3(0.3, 0.006, 0.004), STEEL)
	b.box(Vector3(-0.1, 0.008 + 0.182, -0.04), Vector3(0.012, 0.01, 0.044), STEEL_DARK)
	b.pole(Vector3(-0.1, 0.008 + 0.176, -0.04), Vector3(-0.1, 0.008 + 0.14, -0.04), 0.0015, STEEL, 3)
	# the scrap heap in front on the left, and a ladle on a stand on the right
	b.blob(Vector3(-0.2, 0.02, 0.1), Vector3(0.07, 0.034, 0.05), 7, 3, SCRAP, 0.35, SCRAP_DARK)
	for k in 4:
		b.box(Vector3(-0.23 + 0.02 * k, 0.04 + 0.004 * k, 0.1 + 0.006 * (k % 2)), Vector3(0.016, 0.006, 0.004), STEEL)
	b.prism(Vector3(0.06, 0.008, 0.1), 0.022, 0.026, 0.034, 8, STEEL_DARK, SCRAP_DARK)
	b.pole(Vector3(0.036, 0.008, 0.1), Vector3(0.036, 0.05, 0.1), 0.003, STEEL, 4)
	b.pole(Vector3(0.084, 0.008, 0.1), Vector3(0.084, 0.05, 0.1), 0.003, STEEL, 4)
	# the dust stack and its bag-house to the right: a slim stack on a box
	b.box(Vector3(0.15, 0.008 + 0.035, -0.06), Vector3(0.1, 0.07, 0.08), P.CONCRETE_LIGHT, P.CONCRETE)
	b.prism(Vector3(ARC_SMOKE.x, 0.078, ARC_SMOKE.z), 0.014, 0.01, ARC_SMOKE.y - 0.078, 8, STEEL, STEEL_DARK)
	return b.commit()

# ------------------------------------------------------------------ enrichment works and scrubber

static func _enrich(kit, working: bool, own: bool) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3750 + (0 if working else 1) + (2 if own else 0))
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.62, 0.008, 0.38), P.CONCRETE_DARK, P.CONCRETE)
	# the hall: long and plain, a flat roof, a few high slit windows; it could be any works
	b.box(Vector3(-0.04, 0.008 + 0.04, -0.03), Vector3(0.46, 0.08, 0.16), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(-0.04, 0.008 + 0.084, -0.03), Vector3(0.47, 0.008, 0.17), P.CONCRETE_DARK)
	for k in 7:
		var col: Color = P.GLASS_BLUE.darkened(0.45)
		if working and own:
			b.tag = EMISSIVE
			col = P.GLASS_LIT.darkened(0.4)
		b.box(Vector3(-0.24 + 0.065 * k, 0.008 + 0.062, 0.0515), Vector3(0.036, 0.008, 0.003), col)
		b.tag = PLAIN
	# two ventilation stacks on the roof's rear edge, short and thick
	b.prism(Vector3(ENRICH_VENT.x, 0.092, ENRICH_VENT.z), 0.013, 0.011, ENRICH_VENT.y - 0.092, 8, P.CONCRETE_LIGHT, STEEL_DARK)
	b.prism(Vector3(ENRICH_VENT.x - 0.07, 0.092, ENRICH_VENT.z), 0.013, 0.011, ENRICH_VENT.y - 0.092, 8, P.CONCRETE_LIGHT, STEEL_DARK)
	# the yard: a fence round the front with a gate, a guard hut, and a couple of plain crates
	for k in 9:
		b.pole(Vector3(-0.28 + 0.07 * k, 0.008, 0.17), Vector3(-0.28 + 0.07 * k, 0.034, 0.17), 0.0018, STEEL, 4)
	b.box(Vector3(0, 0.03, 0.17), Vector3(0.56, 0.002, 0.002), STEEL)
	b.box(Vector3(0, 0.014, 0.17), Vector3(0.56, 0.002, 0.002), STEEL)
	b.box(Vector3(0.24, 0.008 + 0.014, 0.14), Vector3(0.04, 0.028, 0.03), P.CONCRETE_LIGHT, P.CONCRETE)
	b.box(Vector3(-0.2, 0.014, 0.12), Vector3(0.03, 0.012, 0.022), Color("#8a7a5a"))
	if own:
		# the owner's view: a closed hangar door at the hall's right end (a dark plate with a red bar) and a covered warhead trailer parked in the yard
		b.box(Vector3(0.2, 0.008 + 0.036, 0.0515), Vector3(0.06, 0.07, 0.003), STEEL_DARK)
		b.box(Vector3(0.2, 0.008 + 0.036, 0.0535), Vector3(0.06, 0.006, 0.002), Color("#c0392b"))
		b.box(Vector3(0.0, 0.014, 0.13), Vector3(0.06, 0.012, 0.022), Color("#5b6350"), Color("#6a735c"))
		b.box(Vector3(0.0, 0.007, 0.13), Vector3(0.064, 0.004, 0.018), Color("#2a2a2e"))
		for sx in [-1.0, 1.0]:
			var x: float = sx
			b.box(Vector3(x * 0.026, 0.006, 0.145), Vector3(0.006, 0.01, 0.01), Color("#1e2024"))
	return b.commit()

static func _scrubber(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3760)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.14, 0.008, 0.14), P.CONCRETE_DARK, P.CONCRETE)
	# the tower: a squat green-grey cylinder with a darker band, a conical cap and a short vapour pipe
	b.prism(Vector3(0, 0.008, 0), 0.034, 0.034, 0.11, 10, Color("#7d9488"), Color("#9bb0a4"))
	b.prism(Vector3(0, 0.06, 0), 0.035, 0.035, 0.012, 10, Color("#4c6358"), Color("#4c6358"))
	b.prism(Vector3(0, 0.118, 0), 0.034, 0.012, 0.022, 10, Color("#4c6358"), Color("#4c6358"))
	b.pole(Vector3(0, 0.14, 0), Vector3(0, 0.17, 0), 0.006, STEEL, 6)
	# the duct from the stack: an elbow running in from the side
	b.pole(Vector3(-0.07, 0.04, 0.0), Vector3(-0.034, 0.04, 0.0), 0.009, STEEL, 6)
	b.pole(Vector3(-0.07, 0.04, 0.0), Vector3(-0.07, 0.008, 0.0), 0.009, STEEL, 6)
	return b.commit()
