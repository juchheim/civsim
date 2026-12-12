## Modern (E8) marks: the nine era type signs, docs/MVP/47 §2. Slice 0 builds only these (the Charter badges, bloc pennant, halo tile and gauge glyphs of §5 arrive in slice 3).
##
## Each Modern structure carries one small glyph so a mixed skyline stays legible at zoom, as the Discovery structures do (docs/MVP/39 §2). They are flat plates standing in the XY plane
## facing +Z, about 0.06 across, set over a building at overview zoom. Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). Colours are fixed (TAG_PLAIN).
## View-only cues placed by the live Modern layout: the sign follows a revealed work, never hidden stocks or operation state.
##
##   mod_sign_bolt      a lightning bolt: power (station, grid line, dam)
##   mod_sign_drop      an oil drop: oil (well, refinery, tank farm, pit)
##   mod_sign_tower     a stepped tower with windows: skyscraper block and suburb
##   mod_sign_wing      a swept-wing aircraft seen from above: airfield
##   mod_sign_wave      a mast with two arcs either side: broadcast (mast and studio)
##   mod_sign_atom      a nucleus with an orbit and two electrons: reactor and enrichment works
##   mod_sign_arrow     an upward arrow: launch pad (Orbital Launch)
##   mod_sign_flask     a conical flask: laboratory
##   mod_sign_cross     a plain cross: hospital
##
## Slice 3 adds the three Charter badges, the bloc pennant and the soft-claim halo tile, docs/MVP/47 §5.3 and §5.7:
##   badge_concord       a deep teal plate with a gold rim, two interlocked gold rings and an olive sprig below them: the Charter of blocs and law (GOV-17), public and permanent
##   badge_ascendancy    a deep red plate with a gold rim, an upright gold shield crossed by a lightning bar: the Charter of power and deterrence
##   badge_renown        a royal-purple plate with a gold rim, two laurel branches round a lens with a wave across it: the Charter of culture and science
##   bloc_pennant        a short pole with a swallow-tailed pennant in the owner's colour and a small white ring on it: a member town of a pact (DIP-16)
##   halo_tile           a dotted hexagonal outline lying flat (y = 0.012) in the owner's colour: the faint soft-claim halo of one rival tile (docs/MVP/47 §5.3); instanced, never a fill
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN

const SIZE := 0.03        # the plate's radius
const FACE_Z := 0.0046    # the glyph stands this far in front of the plate's face

## The mesh names the gallery shows, in order.
const BADGES := ["badge_concord", "badge_ascendancy", "badge_renown"]
const GOLD := Color("#d8b24a")
const GOLD_DARK := Color("#a98a30")
const TEAL := Color("#1f5a5c")
const CRIMSON := Color("#8a2a28")
const PURPLE := Color("#4a2c6a")
const OLIVE := Color("#6a8a3a")
const SIGNS := ["mod_sign_bolt", "mod_sign_drop", "mod_sign_tower", "mod_sign_wing", "mod_sign_wave", "mod_sign_atom", "mod_sign_arrow", "mod_sign_flask", "mod_sign_cross"]

static func build(kit) -> void:
	kit.meshes["mod_sign_bolt"] = _sign(kit, 3101, _bolt)
	kit.meshes["mod_sign_drop"] = _sign(kit, 3102, _drop)
	kit.meshes["mod_sign_tower"] = _sign(kit, 3103, _tower)
	kit.meshes["mod_sign_wing"] = _sign(kit, 3104, _wing)
	kit.meshes["mod_sign_wave"] = _sign(kit, 3105, _wave)
	kit.meshes["mod_sign_atom"] = _sign(kit, 3106, _atom)
	kit.meshes["mod_sign_arrow"] = _sign(kit, 3107, _arrow)
	kit.meshes["mod_sign_flask"] = _sign(kit, 3108, _flask)
	kit.meshes["mod_sign_cross"] = _sign(kit, 3109, _cross)
	kit.meshes["badge_concord"] = _badge(kit, 3120, TEAL, _concord)
	kit.meshes["badge_ascendancy"] = _badge(kit, 3121, CRIMSON, _ascendancy)
	kit.meshes["badge_renown"] = _badge(kit, 3122, PURPLE, _renown)
	kit.meshes["bloc_pennant"] = _pennant(kit)
	kit.meshes["halo_tile"] = _halo(kit)

## A dark round plate with the named glyph raised on its face.
static func _sign(kit, seed: int, glyph: Callable) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(seed)
	b.tag = PLAIN
	_disc(b, Vector3.ZERO, SIZE, P.SIGN_PLATE)
	glyph.call(b)
	return b.commit()

## A flat disc plate (a short 12-sided cylinder standing along Z) of radius r at p, front face toward +Z.
static func _disc(b: M7MeshBuilder, p: Vector3, r: float, col: Color, depth: float = 0.004) -> void:
	for i in 12:
		var a0 := TAU * i / 12.0
		var a1 := TAU * (i + 1) / 12.0
		var o0 := Vector3(cos(a0), sin(a0), 0) * r
		var o1 := Vector3(cos(a1), sin(a1), 0) * r
		var dz := Vector3(0, 0, depth)
		b.tri(p + dz, p + o0 + dz, p + o1 + dz, col, p + Vector3(0, 0, -1.0))
		b.tri(p, p + o0, p + o1, col.darkened(0.25), p + Vector3(0, 0, 1.0))
		b.quad(p + o0, p + o1, p + o1 + dz, p + o0 + dz, col.darkened(0.15), p)

## A flat glyph triangle on the plate's face (front toward +Z).
static func _t(b: M7MeshBuilder, a: Vector2, c: Vector2, d: Vector2, col: Color = P.SIGN_FACE) -> void:
	b.tri(Vector3(a.x, a.y, FACE_Z), Vector3(c.x, c.y, FACE_Z), Vector3(d.x, d.y, FACE_Z), col, Vector3(0, 0, -1.0))

## A flat glyph quad on the plate's face, corners in order.
static func _q(b: M7MeshBuilder, a: Vector2, c: Vector2, d: Vector2, e: Vector2, col: Color = P.SIGN_FACE) -> void:
	_t(b, a, c, d, col)
	_t(b, a, d, e, col)

## An axis-aligned glyph bar on the plate's face: centre (x, y), size (w, h).
static func _bar(b: M7MeshBuilder, x: float, y: float, w: float, h: float, col: Color = P.SIGN_FACE) -> void:
	b.box(Vector3(x, y, FACE_Z + 0.001), Vector3(w, h, 0.002), col)

static func _bolt(b: M7MeshBuilder) -> void:
	# two stacked slanted wedges meeting at a waist: the classic zigzag
	_q(b, Vector2(-0.002, 0.026), Vector2(0.014, 0.026), Vector2(0.004, 0.002), Vector2(-0.012, 0.002), P.GLASS_LIT)
	_q(b, Vector2(-0.014, 0.004), Vector2(0.012, 0.004), Vector2(0.0, -0.026), Vector2(-0.004, -0.026), P.GLASS_LIT)
	_t(b, Vector2(-0.014, 0.004), Vector2(0.012, 0.004), Vector2(0.0, -0.026), P.GLASS_LIT)

static func _drop(b: M7MeshBuilder) -> void:
	# a point above a round belly (a clean 12-sided fan), with a small flare-coloured highlight
	var c := Vector2(0.0, -0.005)
	for i in 12:
		var a0 := TAU * i / 12.0
		var a1 := TAU * (i + 1) / 12.0
		_t(b, c, c + Vector2(cos(a0), sin(a0)) * 0.0125, c + Vector2(cos(a1), sin(a1)) * 0.0125)
	_t(b, Vector2(0.0, 0.022), Vector2(-0.0118, -0.0005), Vector2(0.0118, -0.0005))
	b.blob(Vector3(-0.0042, -0.0045, FACE_Z + 0.0015), Vector3(0.0032, 0.0042, 0.001), 4, 2, P.FLARE, 0.0)

static func _tower(b: M7MeshBuilder) -> void:
	# three setbacks, tall in the middle, with two windows lit in the plate colour
	_bar(b, 0.0, -0.002, 0.012, 0.044)
	_bar(b, -0.0105, -0.011, 0.009, 0.026)
	_bar(b, 0.0105, -0.011, 0.009, 0.026)
	_bar(b, 0.0, 0.0215, 0.002, 0.007)
	b.box(Vector3(0.0, 0.01, FACE_Z + 0.0022), Vector3(0.004, 0.005, 0.001), P.SIGN_PLATE)
	b.box(Vector3(0.0, -0.002, FACE_Z + 0.0022), Vector3(0.004, 0.005, 0.001), P.SIGN_PLATE)

static func _wing(b: M7MeshBuilder) -> void:
	# an aircraft from above, nose up: a fuselage, swept wings, a tailplane
	_bar(b, 0.0, 0.0, 0.006, 0.05)
	_t(b, Vector2(0.0, 0.008), Vector2(-0.0255, -0.012), Vector2(0.0, -0.005))
	_t(b, Vector2(0.0, 0.008), Vector2(0.0255, -0.012), Vector2(0.0, -0.005))
	_t(b, Vector2(0.0, -0.016), Vector2(-0.011, -0.025), Vector2(0.0, -0.022))
	_t(b, Vector2(0.0, -0.016), Vector2(0.011, -0.025), Vector2(0.0, -0.022))
	b.blob(Vector3(0.0, 0.025, FACE_Z), Vector3(0.0032, 0.004, 0.002), 5, 2, P.SIGN_FACE, 0.0)

static func _wave(b: M7MeshBuilder) -> void:
	# a slim mast with a ball on top and two arcs of radio waves either side of it
	var top := Vector2(0.0, 0.012)
	_bar(b, 0.0, -0.007, 0.004, 0.034)
	b.blob(Vector3(top.x, top.y, FACE_Z), Vector3(0.0045, 0.0045, 0.002), 5, 2, P.SIGN_FACE, 0.0)
	for s in [-1.0, 1.0]:
		for k in 2:
			var r0 := 0.0105 + 0.0085 * k
			var r1 := r0 + 0.0034
			for j in 4:
				# the arc runs 50 degrees either side of the horizontal, four short segments
				var a0 := deg_to_rad(-50.0 + 25.0 * j)
				var a1 := deg_to_rad(-50.0 + 25.0 * (j + 1))
				var d0 := Vector2(s * cos(a0), sin(a0))
				var d1 := Vector2(s * cos(a1), sin(a1))
				_q(b, top + d0 * r0, top + d1 * r0, top + d1 * r1, top + d0 * r1)

static func _atom(b: M7MeshBuilder) -> void:
	# a nucleus in a thin orbit with two electrons on it
	b.blob(Vector3(0.0, 0.0, FACE_Z), Vector3(0.0056, 0.0056, 0.002), 6, 2, P.FLARE, 0.0)
	for i in 14:
		var a0 := TAU * i / 14.0
		var a1 := TAU * (i + 1) / 14.0
		var o0 := Vector2(cos(a0) * 0.022, sin(a0) * 0.0105)
		var o1 := Vector2(cos(a1) * 0.022, sin(a1) * 0.0105)
		var n0 := o0 * 1.14
		var n1 := o1 * 1.14
		# the orbit is tilted a quarter turn by swapping axes on every second pass
		_q(b, o0, o1, n1, n0)
		_q(b, Vector2(o0.y, o0.x), Vector2(o1.y, o1.x), Vector2(n1.y, n1.x), Vector2(n0.y, n0.x))
	b.blob(Vector3(0.0192, 0.0, FACE_Z + 0.001), Vector3(0.0031, 0.0031, 0.002), 4, 2, P.SIGN_FACE, 0.0)
	b.blob(Vector3(-0.0095, 0.0098, FACE_Z + 0.001), Vector3(0.0031, 0.0031, 0.002), 4, 2, P.SIGN_FACE, 0.0)

static func _arrow(b: M7MeshBuilder) -> void:
	_t(b, Vector2(0.0, 0.027), Vector2(-0.0155, 0.004), Vector2(0.0155, 0.004))
	_bar(b, 0.0, -0.012, 0.0085, 0.02)
	_t(b, Vector2(-0.0045, -0.022), Vector2(-0.0135, -0.027), Vector2(-0.0045, -0.014))
	_t(b, Vector2(0.0045, -0.022), Vector2(0.0135, -0.027), Vector2(0.0045, -0.014))

static func _flask(b: M7MeshBuilder) -> void:
	# a narrow neck with a lip, a wide conical body, and a liquid line in blue
	_bar(b, 0.0, 0.016, 0.009, 0.014)
	_bar(b, 0.0, 0.0245, 0.015, 0.0028)
	_q(b, Vector2(-0.0045, 0.009), Vector2(0.0045, 0.009), Vector2(0.0185, -0.0235), Vector2(-0.0185, -0.0235))
	_q(b, Vector2(-0.0135, -0.0095), Vector2(0.0135, -0.0095), Vector2(0.0172, -0.021), Vector2(-0.0172, -0.021), P.GLASS_BLUE)

static func _cross(b: M7MeshBuilder) -> void:
	_bar(b, 0.0, 0.0, 0.0105, 0.044)
	_bar(b, 0.0, 0.0, 0.044, 0.0105)

# ------------------------------------------------------------------ Charter badges, bloc pennant, halo tile

## A flat annulus on the plate's face: centre c, radii r0 to r1, drawn as short quads round the circle.
static func _ringq(b: M7MeshBuilder, c: Vector2, r0: float, r1: float, col: Color, a_from: float = 0.0, a_to: float = TAU, segs: int = 16) -> void:
	for i in segs:
		var t0 := lerpf(a_from, a_to, float(i) / segs)
		var t1 := lerpf(a_from, a_to, float(i + 1) / segs)
		_q(b, c + Vector2(cos(t0), sin(t0)) * r0, c + Vector2(cos(t1), sin(t1)) * r0, c + Vector2(cos(t1), sin(t1)) * r1, c + Vector2(cos(t0), sin(t0)) * r1, col)

## A badge: a coloured plate with a gold rim, then the glyph. Slightly bigger than a sign's plate so it reads over a name plate.
static func _badge(kit, seed: int, plate: Color, glyph: Callable) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(seed)
	b.tag = PLAIN
	_disc(b, Vector3.ZERO, SIZE * 1.15, plate)
	_ringq(b, Vector2.ZERO, SIZE * 1.0, SIZE * 1.12, GOLD, 0.0, TAU, 18)
	glyph.call(b)
	return b.commit()

static func _concord(b: M7MeshBuilder) -> void:
	# two interlocked rings, side by side and overlapping, above a small olive sprig
	_ringq(b, Vector2(-0.0085, 0.006), 0.0105, 0.0148, GOLD)
	_ringq(b, Vector2(0.0085, 0.006), 0.0105, 0.0148, GOLD_DARK)
	# the olive sprig: a short curved stem with three leaves each side
	_ringq(b, Vector2(0.0, -0.002), 0.0215, 0.0235, OLIVE, deg_to_rad(230.0), deg_to_rad(310.0), 8)
	for k in 3:
		var a := deg_to_rad(245.0 + 25.0 * k)
		var p := Vector2(cos(a), sin(a)) * 0.0225 + Vector2(0.0, -0.002)
		_t(b, p, p + Vector2(-0.006, -0.002), p + Vector2(-0.003, 0.004), OLIVE)
		_t(b, p, p + Vector2(0.006, -0.002), p + Vector2(0.003, 0.004), OLIVE)

static func _ascendancy(b: M7MeshBuilder) -> void:
	# an upright shield: a flat top and straight sides tapering to a point, in gold, with a red lightning bar across it
	_q(b, Vector2(-0.016, 0.022), Vector2(0.016, 0.022), Vector2(0.016, 0.0), Vector2(-0.016, 0.0), GOLD)
	_t(b, Vector2(-0.016, 0.0), Vector2(0.016, 0.0), Vector2(0.0, -0.026), GOLD)
	_t(b, Vector2(-0.0105, 0.0185), Vector2(0.0105, 0.0185), Vector2(0.0, -0.016), GOLD_DARK.darkened(0.15))
	_q(b, Vector2(-0.002, 0.02), Vector2(0.01, 0.02), Vector2(0.003, 0.002), Vector2(-0.009, 0.002), Color("#e8e0c0"))
	_q(b, Vector2(-0.01, 0.004), Vector2(0.008, 0.004), Vector2(0.0, -0.016), Vector2(-0.003, -0.016), Color("#e8e0c0"))

static func _renown(b: M7MeshBuilder) -> void:
	# a lens (an eye of two arcs) with a wave across its middle, between two laurel branches
	_ringq(b, Vector2(0.0, 0.0), 0.0125, 0.0155, GOLD, 0.0, TAU, 14)
	b.blob(Vector3(0, 0.0, FACE_Z + 0.0005), Vector3(0.0085, 0.0085, 0.001), 6, 2, Color("#9fd8ff"), 0.0)
	for k in 3:
		_q(b, Vector2(-0.022 + 0.0146 * k, 0.001), Vector2(-0.016 + 0.0146 * k, 0.005), Vector2(-0.01 + 0.0146 * k, 0.001), Vector2(-0.016 + 0.0146 * k, -0.003), Color("#1f2430"))
	# two laurel branches: a ring of small leaves along each arc below the lens
	for sx in [-1.0, 1.0]:
		var side: float = sx
		for k in 6:
			var a := deg_to_rad(200.0 + 20.0 * k) if side < 0.0 else deg_to_rad(340.0 - 20.0 * k)
			var p := Vector2(cos(a), sin(a)) * 0.0235
			var tip := p + Vector2(cos(a + side * 1.0), sin(a + side * 1.0)) * 0.007
			_t(b, p, tip, p + Vector2(0.0, 0.004), GOLD)

## A pennant on a short pole: swallow-tailed, in the owner's colour (TAG_CIV), a small white ring on the cloth; stands about 0.1 tall.
static func _pennant(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3130)
	b.tag = PLAIN
	b.prism(Vector3.ZERO, 0.007, 0.006, 0.01, 6, P.SIGN_PLATE, P.SIGN_PLATE)
	b.pole(Vector3(0, 0.008, 0), Vector3(0, 0.1, 0), 0.0022, P.CONCRETE_DARK, 5)
	b.tag = M7MeshBuilder.TAG_CIV
	var top := Vector3(0, 0.095, 0)
	var low := Vector3(0, 0.062, 0)
	var tip := Vector3(0.06, 0.0785, 0)
	var notch := Vector3(0.045, 0.0785, 0)
	for z in [-1.0, 1.0]:
		var away := Vector3(0, 0, z)
		b.tri(top, tip + Vector3(0, 0.017, 0), notch, Color.WHITE, -away)
		b.tri(low, tip - Vector3(0, 0.017, 0), notch, Color.WHITE, -away)
		b.quad(top, notch, low, low, Color.WHITE, -away)
	b.tag = PLAIN
	b.prism(Vector3(0.016, 0.0785, 0.001), 0.0085, 0.0085, 0.001, 10, P.SIGN_FACE, P.SIGN_FACE)
	return b.commit()

## The soft-claim halo of one tile: a dotted pointy-topped hexagon lying flat, three dots to a side, in the owner's colour (TAG_CIV).
static func _halo(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3131)
	b.tag = M7MeshBuilder.TAG_CIV
	var radius := 0.52
	for k in 6:
		var a0 := deg_to_rad(30.0 + 60.0 * k)
		var a1 := deg_to_rad(30.0 + 60.0 * (k + 1))
		var v0 := Vector3(cos(a0), 0, sin(a0)) * radius
		var v1 := Vector3(cos(a1), 0, sin(a1)) * radius
		for j in 3:
			var p := v0.lerp(v1, float(j) / 3.0) + Vector3(0, 0.012, 0)
			for i in 6:
				var t0 := TAU * i / 6.0
				var t1 := TAU * (i + 1) / 6.0
				b.tri(p, p + Vector3(cos(t1), 0, sin(t1)) * 0.025, p + Vector3(cos(t0), 0, sin(t0)) * 0.025, Color.WHITE, p + Vector3(0, -1, 0))
	return b.commit()
