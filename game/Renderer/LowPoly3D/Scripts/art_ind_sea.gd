## Industry (E7) harbor and sea works: the steamship (SEA-14), the ironclad (SEA-17), the coaling station (SEA-18), the cable station (COM-19), the coastal battery
## (DEF-11) and the Great Exhibition Hall (BLD-17), docs/MVP/46 §7.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). Ships lie along Z with the bow toward +Z like the rest of the fleet, TAG_CIV faces take the
## owner's colour (a band on the funnel, the gunwale stripe). Shore works face +Z, toward the village or the water as the placement turns them.
##
##   steamship          a black iron hull with a white band, a tall funnel (a civ band, a black top), two masts with fore-and-aft sails, a bridge and a deckhouse (0.5 long)
##   ironclad           a low iron hull, a sloped armoured casemate with gun ports, one funnel behind it, a stub mast, a ram at the waterline (0.5 long)
##   coaling_station    a quay-side coal bunker in a stone wall holding a big heap, a gantry with a chute toward the water, a timber shed and barrows
##   cable_station      a small brick house under slate with an aerial mast, a cable reel on a stand and the cable running out to the water
##   coastal_battery    an earth bank faced with a stone parapet, three embrasures with iron guns, a magazine door, a flagpole
##   great_exhibition_hall_1..4   the Wonder (BLD-17), a glass-and-iron nave with a taller transept: stage 1 the plinth and column stubs with girders stacked; 2 the columns
##                      and girders up in a scaffold; 3 the roof ribs closed, half the glass in; 4 the whole nave glazed, flags flying
extends RefCounted

const Sea := preload("res://Renderer/LowPoly3D/Scripts/art_disc_sea.gd")

const HULL := Color("#2f3338")
const HULL_LIGHT := Color("#4a4f57")
const BOOT := Color("#7a2f28")
const BAND := Color("#e6e1d2")
const DECK := Color("#a98f62")
const FUNNEL := Color("#2b2d31")
const CANVAS := Color("#f0e8d4")
const ROPE := Color("#b9a68a")
const TIMBER := Color("#6b5038")
const TIMBER_LIGHT := Color("#8a6a48")
const TIMBER_DARK := Color("#4a3726")
const STONE := Color("#8f8a80")
const STONE_LIGHT := Color("#b3ad9f")
const STONE_DARK := Color("#6c675f")
const BRICK := Color("#9a4a34")
const BRICK_LIGHT := Color("#b45c42")
const BRICK_DARK := Color("#74382a")
const SLATE := Color("#4f5560")
const SLATE_LIGHT := Color("#6a717d")
const CAST := Color("#4d5057")
const CAST_LIGHT := Color("#72777f")
const COAL := Color("#26262b")
const COAL_LIGHT := Color("#3d3d44")
const EARTH := Color("#6f6a45")
const EARTH_LIGHT := Color("#837c52")
const GLASS_LIT := Color("#e8a64a")
const GLASS_DARK := Color("#26323d")
const GLASS_PALE := Color("#a9cfd8")
const IRON_WHITE := Color("#dfe2e5")
const IRON_WHITE_DARK := Color("#b4b9be")
const BRASS := Color("#c9973c")
const PLAIN := M7MeshBuilder.TAG_PLAIN
const CIV := M7MeshBuilder.TAG_CIV
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE

const STEAM_SMOKE := Vector3(0.0, 0.2, -0.05)   # the steamship's funnel top, in its own frame

static func build(kit) -> void:
	kit.meshes["steamship"] = _steamship(kit)
	kit.meshes["ironclad"] = _ironclad(kit)
	kit.meshes["coaling_station"] = _coaling(kit)
	kit.meshes["cable_station"] = _cable(kit)
	kit.meshes["coastal_battery"] = _battery(kit)
	for st in range(1, 5):
		kit.meshes["great_exhibition_hall_%d" % st] = _hall(kit, st)

# ------------------------------------------------------------------ iron hulls

## An iron hull lying along Z: black above a red boot, a pale band at the rail, the deck laid flat. Half-breadth follows the wooden fleet's `_hw` so a steamship sits
## naturally beside a galleon.
static func _iron_hull(b: M7MeshBuilder, length: float, beam: float, depth: float, bow: float, band: bool) -> void:
	var half := length * 0.5
	var n := 14
	for i in n:
		var u0 := float(i) / n
		var u1 := float(i + 1) / n
		var z0 := lerpf(-half, half, u0)
		var z1 := lerpf(-half, half, u1)
		var h0 := Sea._hw(u0, beam, bow)
		var h1 := Sea._hw(u1, beam, bow)
		var s0 := Sea._sheer(u0, depth, 0.22)
		var s1 := Sea._sheer(u1, depth, 0.22)
		var inside := Vector3(0, depth * 0.5, (z0 + z1) * 0.5)
		for sx in [-1.0, 1.0]:
			var x: float = sx
			var k0 := Vector3(0, 0.004, z0)
			var k1 := Vector3(0, 0.004, z1)
			var c0 := Vector3(x * h0 * 0.62, depth * 0.34, z0)
			var c1 := Vector3(x * h1 * 0.62, depth * 0.34, z1)
			var g0 := Vector3(x * h0, depth + s0, z0)
			var g1 := Vector3(x * h1, depth + s1, z1)
			b.quad(k0, k1, c1, c0, BOOT, inside)
			b.quad(c0, c1, g1, g0, HULL, inside)
			if band:
				b.quad(g0 + Vector3(0, -0.012, 0), g1 + Vector3(0, -0.012, 0), g1 + Vector3(0, -0.004, 0), g0 + Vector3(0, -0.004, 0), BAND, inside)
		var d0 := h0 * 0.96
		var d1 := h1 * 0.96
		b.quad(Vector3(-d0, depth * 0.9 + s0, z0), Vector3(d0, depth * 0.9 + s0, z0), Vector3(d1, depth * 0.9 + s1, z1), Vector3(-d1, depth * 0.9 + s1, z1), DECK, Vector3(0, -1, 0))
		b.tag = CIV
		for sx in [-1.0, 1.0]:
			var x2: float = sx
			b.pole(Vector3(x2 * h0, depth + s0 + 0.003, z0), Vector3(x2 * h1, depth + s1 + 0.003, z1), 0.004, Color.WHITE)
		b.tag = PLAIN
	# the transom and a straight stem
	var hs := Sea._hw(0.0, beam, bow)
	b.quad(Vector3(-hs * 0.62, depth * 0.34, -half), Vector3(hs * 0.62, depth * 0.34, -half), Vector3(hs, depth + Sea._sheer(0.0, depth, 0.22), -half),
		Vector3(-hs, depth + Sea._sheer(0.0, depth, 0.22), -half), HULL, Vector3(0, depth * 0.5, 0.0))
	b.pole(Vector3(0, 0.004, half - 0.002), Vector3(0, depth + Sea._sheer(1.0, depth, 0.22) + 0.006, half + 0.012), 0.0052, HULL_LIGHT, 4)

static func _funnel(b: M7MeshBuilder, p: Vector3, r: float, h: float) -> void:
	b.prism(p, r * 1.15, r, h, 8, FUNNEL, FUNNEL, PI / 8.0, 0.0, true)
	b.tag = CIV
	b.prism(p + Vector3(0, h * 0.62, 0), r * 1.02, r * 1.0, h * 0.14, 8, Color.WHITE, Color.WHITE, PI / 8.0)
	b.tag = PLAIN
	b.prism(p + Vector3(0, h * 0.86, 0), r * 0.96, r * 1.06, h * 0.14, 8, COAL, COAL, PI / 8.0)

static func _steamship(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2301)
	b.tag = PLAIN
	var length := 0.5
	var beam := 0.1
	var depth := 0.06
	_iron_hull(b, length, beam, depth, 1.3, true)
	var half := length * 0.5
	# a deckhouse amidships under the funnel, a bridge with a lamp in front of it, a skylight aft
	b.box(Vector3(0, depth + 0.02, -0.05), Vector3(0.07, 0.04, 0.12), BAND, Color("#f3f0e6"))
	b.box(Vector3(0, depth + 0.044, -0.05), Vector3(0.076, 0.006, 0.126), TIMBER_LIGHT)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		for k in 3:
			b.box(Vector3(x * 0.0355, depth + 0.024, -0.095 + 0.045 * k), Vector3(0.002, 0.014, 0.018), GLASS_DARK)
	b.box(Vector3(0, depth + 0.036, 0.075), Vector3(0.06, 0.03, 0.04), BAND, Color("#f3f0e6"))
	b.box(Vector3(0, depth + 0.054, 0.075), Vector3(0.066, 0.006, 0.046), TIMBER_LIGHT)
	b.tag = EMISSIVE
	b.box(Vector3(0, depth + 0.06, 0.098), Vector3(0.008, 0.01, 0.008), Color("#ffd27a"))
	b.tag = PLAIN
	b.box(Vector3(0, depth + 0.014, -0.17), Vector3(0.04, 0.02, 0.05), TIMBER_DARK, TIMBER)
	# the funnel, tall and raked a little aft, and the steam pipe beside it
	_funnel(b, Vector3(0, depth + 0.044, -0.05), 0.019, 0.16)
	b.pole(Vector3(0.03, depth + 0.044, -0.03), Vector3(0.03, depth + 0.12, -0.03), 0.0032, CAST_LIGHT, 5)
	# two masts with fore-and-aft sails: a main with a gaff sail, a fore with a staysail
	var fore := Vector3(0, depth, 0.17)
	var main := Vector3(0, depth, -0.19)
	Sea._mast(b, fore, 0.2, 0.0038)
	Sea._mast(b, main, 0.22, 0.0038)
	var below := Vector3(0, depth + 0.06, 0)
	b.tri(Vector3(0, depth + 0.03, -0.205), Vector3(0, depth + 0.03, -0.275), Vector3(0, depth + 0.2, -0.19), CANVAS, below + Vector3(1, 0, 0))
	b.tri(Vector3(0, depth + 0.03, 0.185), Vector3(0, depth + 0.03, 0.255), Vector3(0, depth + 0.16, 0.172), CANVAS, below + Vector3(1, 0, 0))
	b.pole(Vector3(0, depth + 0.2, -0.19), Vector3(0, depth + 0.07, half - 0.02), 0.001, ROPE, 3)
	b.pole(Vector3(0, depth + 0.2, 0.17), Vector3(0, depth + 0.045, half + 0.01), 0.001, ROPE, 3)
	# lifeboats on davits each side, an anchor at the bow
	for sx in [-1.0, 1.0]:
		var x2: float = sx
		b.blob(Vector3(x2 * 0.05, depth + 0.046, -0.12), Vector3(0.012, 0.007, 0.034), 6, 2, BAND, 0.0, TIMBER)
	b.blob(Vector3(0.0, depth + 0.012, half - 0.04), Vector3(0.01, 0.008, 0.008), 5, 2, CAST, 0.0)
	return b.commit()

static func _ironclad(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2302)
	b.tag = PLAIN
	var length := 0.5
	var beam := 0.115
	var depth := 0.034   # low freeboard: the iron-armoured hull rides almost awash
	_iron_hull(b, length, beam, depth, 1.1, false)
	# a ram under the bow
	b.pole(Vector3(0, 0.012, length * 0.5 - 0.04), Vector3(0, 0.008, length * 0.5 + 0.045), 0.0072, CAST_LIGHT, 5)
	# the armoured casemate: a sloped box with gun ports on each side and the front, a flat roof with a hatch and a conning tower
	var cz := 0.02
	var cl := 0.2
	var cw := 0.085
	var ch := 0.052
	var base := depth + 0.004
	var top_w := cw * 0.78
	var top_l := cl * 0.82
	var up := base + ch
	var inside := Vector3(0, base + ch * 0.4, cz)
	b.quad(Vector3(-cw * 0.5, base, cz + cl * 0.5), Vector3(cw * 0.5, base, cz + cl * 0.5), Vector3(top_w * 0.5, up, cz + top_l * 0.5), Vector3(-top_w * 0.5, up, cz + top_l * 0.5), HULL_LIGHT, inside)
	b.quad(Vector3(-cw * 0.5, base, cz - cl * 0.5), Vector3(cw * 0.5, base, cz - cl * 0.5), Vector3(top_w * 0.5, up, cz - top_l * 0.5), Vector3(-top_w * 0.5, up, cz - top_l * 0.5), HULL, inside)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.quad(Vector3(x * cw * 0.5, base, cz - cl * 0.5), Vector3(x * cw * 0.5, base, cz + cl * 0.5), Vector3(x * top_w * 0.5, up, cz + top_l * 0.5), Vector3(x * top_w * 0.5, up, cz - top_l * 0.5),
			HULL_LIGHT if x > 0 else HULL, inside)
		for k in 3:
			var z := cz - cl * 0.3 + cl * 0.3 * k
			b.box(Vector3(x * (cw * 0.5 - 0.0045), base + ch * 0.45, z), Vector3(0.006, 0.012, 0.016), Color("#17171a"))
			b.pole(Vector3(x * (cw * 0.5 - 0.002), base + ch * 0.45, z), Vector3(x * (cw * 0.5 + 0.014), base + ch * 0.45, z), 0.0034, CAST_LIGHT, 5)
	b.box(Vector3(0, up + 0.003, cz), Vector3(top_w, 0.006, top_l), HULL_LIGHT, CAST)
	b.box(Vector3(0, up + 0.016, cz + 0.045), Vector3(0.026, 0.026, 0.026), HULL, HULL_LIGHT)   # conning tower
	b.box(Vector3(0, up + 0.032, cz + 0.045), Vector3(0.03, 0.005, 0.03), CAST)
	b.box(Vector3(0, up + 0.017, cz + 0.0585), Vector3(0.018, 0.005, 0.002), Color("#17171a"))
	b.box(Vector3(0, up + 0.011, cz - 0.03), Vector3(0.03, 0.012, 0.03), CAST, CAST_LIGHT)   # a hatch
	# the funnel behind the casemate and a single stub mast with a fighting top and a pennant
	_funnel(b, Vector3(0, up, cz - 0.075), 0.017, 0.13)
	Sea._mast(b, Vector3(0, up, cz + 0.07), 0.12, 0.0034)
	b.box(Vector3(0, up + 0.09, cz + 0.07), Vector3(0.02, 0.006, 0.02), CAST)
	b.tag = CIV
	b.box(Vector3(0.011, up + 0.115, cz + 0.07), Vector3(0.022, 0.012, 0.003), Color.WHITE)
	b.tag = PLAIN
	return b.commit()

# ------------------------------------------------------------------ shore works

static func _coaling(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2303)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.4, 0.008, 0.26), STONE_DARK, STONE)
	# a stone-walled bunker holding a big heap of coal
	b.box(Vector3(-0.07, 0.03, 0.0), Vector3(0.2, 0.044, 0.15), STONE, STONE_LIGHT)
	b.blob(Vector3(-0.07, 0.056, 0.0), Vector3(0.1, 0.05, 0.07), 8, 3, COAL, 0.2, COAL_LIGHT)
	for k in 6:
		var a := float(k) * 1.1
		b.blob(Vector3(-0.07 + cos(a) * 0.06, 0.07 + 0.01 * (k % 2), sin(a) * 0.045), Vector3(0.012, 0.01, 0.011), 4, 2, COAL_LIGHT, 0.2, COAL)
	# the gantry: two timber legs straddling the bunker's front, a beam and a bucket on a chain, a chute running out toward the water (+Z)
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.pole(Vector3(0.06 + x * 0.055, 0.008, 0.09), Vector3(0.06 + x * 0.055, 0.17, 0.09), 0.0055, TIMBER, 4)
	b.pole(Vector3(0.0, 0.17, 0.09), Vector3(0.12, 0.17, 0.09), 0.0055, TIMBER_DARK, 4)
	b.pole(Vector3(0.06, 0.17, 0.09), Vector3(0.06, 0.11, 0.09), 0.0012, CAST, 3)
	b.prism(Vector3(0.06, 0.08, 0.09), 0.013, 0.018, 0.03, 7, CAST, COAL, 0.0, 0.0, true)
	b.pole(Vector3(0.06, 0.07, 0.1), Vector3(0.06, 0.03, 0.2), 0.011, TIMBER_LIGHT, 4)
	# a timber shed at the left with a lean-to roof, a barrow and a few sacks
	b.box(Vector3(0.14, 0.03, -0.07), Vector3(0.08, 0.05, 0.06), TIMBER, TIMBER_LIGHT)
	b.box(Vector3(0.14, 0.06, -0.07), Vector3(0.092, 0.006, 0.072), SLATE, SLATE_LIGHT)
	b.box(Vector3(0.14, 0.022, -0.038), Vector3(0.016, 0.034, 0.003), TIMBER_DARK)
	b.box(Vector3(-0.15, 0.016, 0.11), Vector3(0.026, 0.012, 0.016), TIMBER_DARK, TIMBER)
	b.blob(Vector3(-0.15, 0.026, 0.11), Vector3(0.011, 0.006, 0.008), 5, 2, COAL, 0.1, COAL_LIGHT)
	b.pole(Vector3(-0.165, 0.012, 0.13), Vector3(-0.19, 0.03, 0.15), 0.0022, TIMBER, 3)
	return b.commit()

static func _cable(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2304)
	b.tag = PLAIN
	b.box(Vector3(0, 0.004, 0), Vector3(0.3, 0.008, 0.22), STONE_DARK, STONE)
	# the station house: brick, a slate roof, lit windows, a door, an aerial mast on the ridge
	b.box(Vector3(-0.04, 0.008 + 0.034, 0.0), Vector3(0.14, 0.068, 0.09), BRICK, BRICK_LIGHT)
	Power_gable(b, Vector3(-0.04, 0.008 + 0.068, 0.0), 0.14, 0.09, 0.034)
	for x in [-0.07, -0.01]:
		b.tag = EMISSIVE
		b.box(Vector3(x, 0.008 + 0.038, 0.0465), Vector3(0.02, 0.026, 0.003), GLASS_LIT)
		b.tag = PLAIN
		b.box(Vector3(x, 0.008 + 0.0535, 0.048), Vector3(0.026, 0.004, 0.004), STONE_LIGHT)
	b.box(Vector3(-0.04, 0.008 + 0.018, 0.0465), Vector3(0.02, 0.032, 0.003), TIMBER_DARK)
	b.pole(Vector3(-0.04, 0.008 + 0.1, 0.0), Vector3(-0.04, 0.008 + 0.2, 0.0), 0.0028, CAST, 4)
	b.box(Vector3(-0.04, 0.008 + 0.18, 0.0), Vector3(0.05, 0.003, 0.003), CAST_LIGHT)
	# the cable: a reel on a trestle at the right, and the cable running from it across the apron toward the water
	b.pole(Vector3(0.1, 0.008, -0.035), Vector3(0.1, 0.04, 0.0), 0.0035, TIMBER, 4)
	b.pole(Vector3(0.1, 0.008, 0.035), Vector3(0.1, 0.04, 0.0), 0.0035, TIMBER, 4)
	b.pole(Vector3(0.088, 0.04, 0.0), Vector3(0.112, 0.04, 0.0), 0.024, COAL, 10)
	b.pole(Vector3(0.088, 0.04, 0.0), Vector3(0.112, 0.04, 0.0), 0.0075, TIMBER_DARK, 6)
	b.pole(Vector3(0.1, 0.016, 0.02), Vector3(0.1, 0.012, 0.11), 0.0035, COAL_LIGHT, 4)
	b.pole(Vector3(0.1, 0.012, 0.11), Vector3(0.06, 0.01, 0.2), 0.0035, COAL_LIGHT, 4)
	return b.commit()

## A small gable with its ridge along X (the Industry works' own gable lives in art_ind_works.gd; this one is private so the two files stay independent).
static func Power_gable(b: M7MeshBuilder, c: Vector3, w: float, d: float, h: float) -> void:
	var x0 := c.x - w * 0.5 - 0.006
	var x1 := c.x + w * 0.5 + 0.006
	var zf := c.z + d * 0.5 + 0.008
	var zb := c.z - d * 0.5 - 0.008
	var below := Vector3(c.x, c.y - 0.5, c.z)
	b.quad(Vector3(x0, c.y, zf), Vector3(x1, c.y, zf), Vector3(x1, c.y + h, c.z), Vector3(x0, c.y + h, c.z), SLATE, below)
	b.quad(Vector3(x0, c.y, zb), Vector3(x1, c.y, zb), Vector3(x1, c.y + h, c.z), Vector3(x0, c.y + h, c.z), SLATE_LIGHT, below)
	b.tri(Vector3(x0 + 0.006, c.y, zf - 0.008), Vector3(x0 + 0.006, c.y, zb + 0.008), Vector3(x0 + 0.006, c.y + h, c.z), BRICK_DARK, Vector3(c.x, c.y + h * 0.4, c.z))
	b.tri(Vector3(x1 - 0.006, c.y, zf - 0.008), Vector3(x1 - 0.006, c.y, zb + 0.008), Vector3(x1 - 0.006, c.y + h, c.z), BRICK_DARK, Vector3(c.x, c.y + h * 0.4, c.z))

static func _battery(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2305)
	b.tag = PLAIN
	# an earth bank, long and low, with a stone-faced parapet on the seaward side (+Z) and three embrasures with iron guns on traversing carriages
	b.blob(Vector3(0, 0.03, -0.04), Vector3(0.24, 0.045, 0.1), 10, 3, EARTH, 0.12, EARTH_LIGHT)
	b.box(Vector3(0, 0.03, 0.05), Vector3(0.36, 0.05, 0.03), STONE, STONE_LIGHT)
	for k in 3:
		var x := -0.11 + 0.11 * k
		b.box(Vector3(x, 0.034, 0.0655), Vector3(0.036, 0.022, 0.006), Color("#17171a"))
		b.box(Vector3(x, 0.034, 0.0), Vector3(0.05, 0.012, 0.06), TIMBER_DARK, TIMBER)   # the carriage
		b.pole(Vector3(x, 0.046, -0.01), Vector3(x, 0.046, 0.085), 0.0085, CAST, 7)
		b.blob(Vector3(x, 0.046, -0.015), Vector3(0.011, 0.011, 0.011), 5, 2, CAST_LIGHT, 0.0)
	# the powder magazine door at the back and a flagpole with the owner's colour
	b.box(Vector3(0.13, 0.026, -0.1), Vector3(0.06, 0.04, 0.04), STONE_DARK, STONE)
	b.box(Vector3(0.13, 0.02, -0.0795), Vector3(0.022, 0.028, 0.003), Color("#17171a"))
	b.pole(Vector3(-0.15, 0.04, -0.06), Vector3(-0.15, 0.22, -0.06), 0.0024, TIMBER, 4)
	b.tag = CIV
	b.box(Vector3(-0.128, 0.206, -0.06), Vector3(0.04, 0.026, 0.002), Color.WHITE)
	b.tag = PLAIN
	b.box(Vector3(0.0, 0.004, 0.0), Vector3(0.42, 0.008, 0.26), Color("#6f6a45").darkened(0.1))
	return b.commit()

# ------------------------------------------------------------------ the Great Exhibition Hall

## One barrel-vaulted bay running along X (`along_x`) or Z, centred at `c` on the plinth: ribs every `step`, glass between them for the first `glaze` of the span (0 to 1), the
## rest open iron. `wall` is the vertical wall height under the vault and `rise` the vault's height above it; `half` its half-width across, `len` its length.
static func _vault(b: M7MeshBuilder, c: Vector3, along_x: bool, len: float, half: float, wall: float, rise: float, ribs: int, glaze: float, up: float) -> void:
	var n := 8
	for r in ribs:
		var t := float(r) / (ribs - 1) - 0.5
		var along := t * len
		var prev := Vector3.ZERO
		for k in range(n + 1):
			var a := PI * float(k) / n
			var across := -cos(a) * half
			var y := c.y + (wall + sin(a) * rise) * up
			var p := c + (Vector3(along, y - c.y, across) if along_x else Vector3(across, y - c.y, along))
			if k > 0:
				b.pole(prev, p, 0.0034, IRON_WHITE, 4)
			prev = p
		# the column under each end of the rib
		for sx in [-1.0, 1.0]:
			var s: float = sx
			var foot := c + (Vector3(along, 0.0, s * half) if along_x else Vector3(s * half, 0.0, along))
			b.pole(foot, foot + Vector3(0, wall * up, 0), 0.0042, IRON_WHITE_DARK, 4)
	# the glass between the ribs
	var glazed_ribs := int(floor(float(ribs - 1) * glaze))
	for r in glazed_ribs:
		var t0 := float(r) / (ribs - 1) - 0.5
		var t1 := float(r + 1) / (ribs - 1) - 0.5
		for k in n:
			var a0 := PI * float(k) / n
			var a1 := PI * float(k + 1) / n
			var pts := []
			for tt in [t0, t1]:
				for aa in [a0, a1]:
					var across := -cos(aa) * half
					var y := (wall + sin(aa) * rise) * up
					pts.append(c + (Vector3(tt * len, y, across) if along_x else Vector3(across, y, tt * len)))
			b.quad(pts[0], pts[2], pts[3], pts[1], GLASS_PALE, c + Vector3(0, -1.0, 0))
	# the wall glazing under the vault, a band at mid height on each long side
	if glaze > 0.0:
		for sx in [-1.0, 1.0]:
			var s2: float = sx
			var a := c + (Vector3(-len * 0.5, wall * 0.1 * up, s2 * half) if along_x else Vector3(s2 * half, wall * 0.1 * up, -len * 0.5))
			var e := c + (Vector3(-len * 0.5 + len * glaze, wall * 0.1 * up, s2 * half) if along_x else Vector3(s2 * half, wall * 0.1 * up, -len * 0.5 + len * glaze))
			var hv := Vector3(0, wall * 0.85 * up, 0)
			b.quad(a, e, e + hv, a + hv, GLASS_PALE, c + (Vector3(0, wall * 0.4, 0)))

static func _hall(kit, stage: int) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(2310 + stage)
	b.tag = PLAIN
	# the plot: a gravel forecourt over the whole hex footprint, as the Palace has
	b.box(Vector3(0, 0.003, 0.0), Vector3(1.0, 0.006, 0.84), Color("#a29a86"))
	var plinth := Vector3(0, 0.014, -0.08)
	b.box(plinth, Vector3(0.84, 0.016, 0.3), STONE_DARK, STONE)
	var c := Vector3(0, 0.022, -0.08)
	if stage == 1:
		# column stubs in two rows and girders stacked beside them, a gin and a mason-like gang's hut
		for k in 9:
			var x := -0.38 + 0.095 * k
			for sz in [-0.11, 0.11]:
				var z: float = sz
				b.pole(Vector3(x, 0.022, -0.08 + z), Vector3(x, 0.022 + 0.03 + 0.004 * (k % 3), -0.08 + z), 0.0046, IRON_WHITE_DARK, 4)
		for k in 4:
			b.pole(Vector3(-0.32, 0.016 + 0.007 * k, 0.12 + 0.012 * k), Vector3(-0.1, 0.016 + 0.007 * k, 0.12 + 0.012 * k), 0.0042, IRON_WHITE, 4)
		b.box(Vector3(0.36, 0.022, 0.14), Vector3(0.1, 0.044, 0.07), TIMBER, TIMBER_LIGHT)
		b.box(Vector3(0.36, 0.047, 0.14), Vector3(0.11, 0.006, 0.08), SLATE, SLATE_LIGHT)
		return b.commit()
	# stages 2 to 4: the nave (long along X) rises, the transept (across Z) crosses it at the middle
	var ribs_n := 9
	var up := 0.6 if stage == 2 else 1.0
	var glaze := 0.0 if stage == 2 else (0.5 if stage == 3 else 1.0)
	_vault(b, c, true, 0.78, 0.12, 0.05, 0.09, ribs_n, glaze, up)
	_vault(b, c + Vector3(0, 0.0, 0.0), false, 0.34, 0.07, 0.07, 0.12, 5, glaze, up)
	if stage == 2:
		# a scaffold of timber poles and putlogs against the nave's front, a gin on the forecourt
		for k in 8:
			var x := -0.34 + 0.097 * k
			b.pole(Vector3(x, 0.0, 0.07), Vector3(x, 0.12, 0.07), 0.003, TIMBER, 4)
		for y in [0.04, 0.08]:
			b.pole(Vector3(-0.34, y, 0.07), Vector3(0.34, y, 0.07), 0.003, TIMBER_LIGHT, 4)
		b.pole(Vector3(0.32, 0.0, 0.2), Vector3(0.32, 0.17, 0.2), 0.004, TIMBER, 4)
		b.pole(Vector3(0.32, 0.17, 0.2), Vector3(0.22, 0.17, 0.12), 0.003, TIMBER_DARK, 4)
		return b.commit()
	# the entrance: a glazed fan end on the transept's front with a big arched doorway, pavilions at the nave's ends
	var front := Vector3(0, 0.022, -0.08 + 0.17)
	b.box(front + Vector3(0, 0.03, 0.0), Vector3(0.14, 0.06, 0.012), IRON_WHITE_DARK, IRON_WHITE)
	b.blob(front + Vector3(0, 0.063, 0.0), Vector3(0.07, 0.05, 0.007), 10, 3, GLASS_PALE if stage == 4 else IRON_WHITE, 0.0)
	b.box(front + Vector3(0, 0.022, 0.008), Vector3(0.05, 0.044, 0.004), Color("#2b2d31"))
	for sx in [-1.0, 1.0]:
		var x2: float = sx
		var pav := Vector3(x2 * 0.41, 0.022, -0.08)
		b.box(pav + Vector3(0, 0.03, 0.0), Vector3(0.05, 0.06, 0.1), IRON_WHITE_DARK, IRON_WHITE)
		b.prism(pav + Vector3(0, 0.06, 0.0), 0.062, 0.0, 0.04, 4, SLATE, SLATE_LIGHT, PI / 4.0)
	if stage == 4:
		# flags on the ridge, a glow behind the glass (the hall is lit)
		for k in 5:
			var x3 := -0.3 + 0.15 * k
			b.pole(Vector3(x3, 0.022 + 0.14, -0.08), Vector3(x3, 0.022 + 0.19, -0.08), 0.0022, TIMBER, 4)
			b.tag = CIV if k % 2 == 0 else PLAIN
			b.box(Vector3(x3 + 0.014, 0.022 + 0.18, -0.08), Vector3(0.028, 0.016, 0.002), Color.WHITE if k % 2 == 0 else BRASS)
			b.tag = PLAIN
		b.tag = EMISSIVE
		b.box(Vector3(0.0, 0.022 + 0.02, -0.08 + 0.128), Vector3(0.5, 0.012, 0.004), GLASS_LIT)
		b.tag = PLAIN
	return b.commit()
