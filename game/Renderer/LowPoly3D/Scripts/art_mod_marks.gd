## Modern (E8) marks: the nine era type signs, docs/MVP/47 §2. Slice 0 builds only these (the Charter badges, bloc pennant, halo tile and gauge glyphs of §5 arrive in slice 3).
##
## Each Modern structure carries one small glyph so a mixed skyline stays legible at zoom, as the Discovery structures do (docs/MVP/39 §2). They are flat plates standing in the XY plane
## facing +Z, about 0.06 across, set over a building at overview zoom. Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). Colours are fixed (TAG_PLAIN).
## Not wired to the simulation: a sign is drawn by the town's works placement (slice 1 onward), never on its own.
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
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const PLAIN := M7MeshBuilder.TAG_PLAIN

const SIZE := 0.03        # the plate's radius
const FACE_Z := 0.0046    # the glyph stands this far in front of the plate's face

## The mesh names the gallery shows, in order.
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
