## Modern (E8) sea: the steel-hulled freighter (SEA-15), docs/MVP/47 §1.
##
## Same units as the rest of the kit (1.0 = one tile column, an adult is ~0.1 tall). Ships lie along Z with the bow toward +Z like the rest of the fleet, TAG_CIV faces take the owner's
## colour (the gunwale stripe, a band on the funnel). It rides the sea lanes in place of the Industry steamship once the realm holds SEA-15 (a look bit like SEA-14's `LookSteam`, set by the
## sim, wired with the frame), so it is a lane token and not a harbor work.
##
##   steel_freighter   a long steel hull (black above a red boot, a pale band at the rail), a white superstructure aft with a lit bridge, a tall funnel with a civ band, four cargo hatches
##                     along the deck and two deck cranes between them, a forecastle with a short mast and an anchor (0.62 long); smoke at `FREIGHTER_SMOKE`
extends RefCounted

const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")
const IndSea := preload("res://Renderer/LowPoly3D/Scripts/art_ind_sea.gd")   # the iron hull and funnel builders are shared
const PLAIN := M7MeshBuilder.TAG_PLAIN
const EMISSIVE := M7MeshBuilder.TAG_EMISSIVE
const HATCH := Color("#5d6e7c")
const HATCH_DARK := Color("#46545f")
const CRANE := Color("#c9a23a")
const GLASS_DARK := Color("#26323d")
const BRIDGE_LIT := Color("#cfa24a")
const LENGTH := 0.62
const DEPTH := 0.065
const FREIGHTER_SMOKE := Vector3(0.0, 0.215, -0.22)   # the funnel top, in the ship's own frame

static func build(kit) -> void:
	kit.meshes["steel_freighter"] = _freighter(kit)

static func _freighter(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3800)
	b.tag = PLAIN
	IndSea._iron_hull(b, LENGTH, 0.105, DEPTH, 1.25, true)
	var half := LENGTH * 0.5
	# the superstructure aft: three tiers of white deckhouse, the top one the lit bridge with a wing on each side
	b.box(Vector3(0, DEPTH + 0.03, -0.22), Vector3(0.09, 0.06, 0.1), P.REACTOR_WHITE, P.CONCRETE_LIGHT)
	b.box(Vector3(0, DEPTH + 0.075, -0.22), Vector3(0.082, 0.03, 0.09), P.REACTOR_WHITE, P.CONCRETE_LIGHT)
	b.box(Vector3(0, DEPTH + 0.105, -0.215), Vector3(0.098, 0.03, 0.07), P.REACTOR_WHITE, P.CONCRETE_LIGHT)
	b.box(Vector3(0, DEPTH + 0.12, -0.215), Vector3(0.1, 0.004, 0.074), P.CONCRETE_DARK)
	b.tag = EMISSIVE
	b.box(Vector3(0, DEPTH + 0.108, -0.1795), Vector3(0.086, 0.014, 0.003), BRIDGE_LIT.darkened(0.2))
	b.tag = PLAIN
	for sx in [-1.0, 1.0]:
		var x: float = sx
		for k in 3:
			b.box(Vector3(x * 0.0415, DEPTH + 0.03 + 0.045 * (k / 2), -0.245 + 0.03 * (k % 2) + 0.01 * k), Vector3(0.002, 0.012, 0.014), GLASS_DARK)
	# the funnel behind the bridge: tall, a civ band and a dark top
	IndSea._funnel(b, Vector3(0, DEPTH + 0.12, -0.25), 0.02, FREIGHTER_SMOKE.y - DEPTH - 0.12)
	# four cargo hatches along the deck, each a low coaming with a pale cover, and a crane between each pair on a king post
	for k in 4:
		var hz := 0.18 - 0.1 * k + (0.0 if k < 2 else -0.0)
		b.box(Vector3(0, DEPTH + 0.008, hz), Vector3(0.07, 0.016, 0.07), HATCH_DARK, HATCH)
		b.box(Vector3(0, DEPTH + 0.0185, hz), Vector3(0.062, 0.003, 0.062), HATCH)
		for r in 3:
			b.box(Vector3(0, DEPTH + 0.021, hz - 0.022 + 0.022 * r), Vector3(0.06, 0.0015, 0.003), HATCH_DARK)
	for k in 2:
		var cz := 0.13 - 0.2 * k
		for sx in [-1.0, 1.0]:
			var x2: float = sx
			b.pole(Vector3(x2 * 0.036, DEPTH, cz), Vector3(x2 * 0.036, DEPTH + 0.07, cz), 0.0035, CRANE, 4)
			b.pole(Vector3(x2 * 0.036, DEPTH + 0.07, cz), Vector3(x2 * 0.012, DEPTH + 0.062, cz + 0.07), 0.0022, CRANE, 4)
	# the forecastle: a raised bow deck with a short mast, a light, and the anchor chain
	b.box(Vector3(0, DEPTH + 0.01, half - 0.06), Vector3(0.07, 0.02, 0.07), P.CONCRETE, P.CONCRETE_LIGHT)
	b.pole(Vector3(0, DEPTH + 0.02, half - 0.06), Vector3(0, DEPTH + 0.1, half - 0.06), 0.0035, IndSea.CAST_LIGHT, 4)
	b.box(Vector3(0, DEPTH + 0.06, half - 0.06), Vector3(0.03, 0.003, 0.003), IndSea.CAST_LIGHT)
	b.blob(Vector3(0.0, DEPTH + 0.012, half - 0.012), Vector3(0.008, 0.007, 0.007), 5, 2, IndSea.CAST, 0.0)
	return b.commit()
