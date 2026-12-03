## Modern (E8) figures: the researcher (LRN-12), who staffs the laboratory, and the plant operator (docs/MVP/47 §4.12), who staffs the power station, refinery, hall and works.
##
## They follow the people kit in art_disc_people.gd (the same proportions, legs, torso and head helpers, the owner's colour across the shoulders so the owner reads from above, facing +Z) and carry
## the thing that says their job at overview zoom, not just in a close-up. The suit and overall variants of the whole population (docs/MVP/47 slice 4) are not here.
##
##   person_researcher   a long white lab coat over dark trousers, round glasses, a pen in the breast pocket and a clipboard held at the chest: the people a staffed laboratory shows
##   person_operator     blue overalls with an orange hi-vis vest and two silver stripes, a yellow hard hat and ear defenders, a handheld radio at the belt: the people at a power station, a refinery
##                       or an assembly line
extends RefCounted

const People := preload("res://Renderer/LowPoly3D/Scripts/art_disc_people.gd")   # the legs, torso, head and hand helpers are shared
const PLAIN := M7MeshBuilder.TAG_PLAIN
const COAT := Color("#f1f2f0")
const COAT_SHADE := Color("#d4d6d4")
const TROUSER := Color("#3a3f4a")
const SHOE := Color("#26282c")
const GLASSES := Color("#2a2a2e")
const BOARD := Color("#8a6a48")
const PAPER := Color("#f4f0e0")
const PEN := Color("#3f6fa8")
const OVERALL := Color("#3b5a86")
const OVERALL_DARK := Color("#2c4568")
const VEST := Color("#f07a1e")
const STRIPE := Color("#d6dadd")
const HARD_HAT := Color("#f2c21c")
const MUFFS := Color("#3a3d44")
const RADIO := Color("#2c2c30")

static func build(kit) -> void:
	kit.meshes["person_researcher"] = _researcher(kit)
	kit.meshes["person_operator"] = _operator(kit)

static func _researcher(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3900)
	People._legs(b, TROUSER, SHOE)
	People._torso(b, COAT, COAT)
	# the coat's skirts: a long white panel over the trousers to the knee, with a darker lapel line and a breast pocket with a pen
	b.prism(Vector3(0, 0.002, 0), 0.0215, 0.0185, 0.046, 7, COAT, COAT)
	b.box(Vector3(0, 0.03, 0.0185), Vector3(0.002, 0.04, 0.003), COAT_SHADE)
	b.box(Vector3(-0.008, 0.044, 0.0185), Vector3(0.008, 0.008, 0.003), COAT_SHADE)
	b.pole(Vector3(-0.008, 0.044, 0.0195), Vector3(-0.008, 0.052, 0.0195), 0.0008, PEN, 3)
	People._hand(b, Vector3(-0.0245, 0.028, 0.0065))
	People._hand(b, Vector3(0.0265, 0.03, 0.0115))
	People._head(b, People.SKIN, Color("#4a3426"))
	# round glasses on the face
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.prism(Vector3(x * 0.0052, 0.0715, 0.0125), 0.0036, 0.0036, 0.0008, 6, GLASSES, GLASSES)
	# a clipboard held at the chest in the right hand: a board with a sheet and a clip
	var hand := Vector3(0.0265, 0.03, 0.0115)
	b.box(hand + Vector3(-0.004, 0.012, 0.007), Vector3(0.016, 0.022, 0.002), BOARD)
	b.box(hand + Vector3(-0.004, 0.0125, 0.0082), Vector3(0.013, 0.018, 0.0008), PAPER)
	b.box(hand + Vector3(-0.004, 0.023, 0.0085), Vector3(0.006, 0.003, 0.0014), People.STEEL)
	return b.commit()

static func _operator(kit) -> ArrayMesh:
	var b: M7MeshBuilder = kit._b(3901)
	People._legs(b, OVERALL, SHOE)
	People._torso(b, OVERALL, OVERALL_DARK, Color("#2a2a2e"))
	# the hi-vis vest over the chest, open at the front with two silver stripes across it
	b.prism(Vector3(0, 0.026, 0), 0.0195, 0.017, 0.03, 7, VEST, VEST)
	for y in [0.034, 0.044]:
		b.box(Vector3(0, y, 0.0175), Vector3(0.03, 0.003, 0.0035), STRIPE)
	People._hand(b, Vector3(-0.0245, 0.028, 0.0065))
	People._hand(b, Vector3(0.0265, 0.03, 0.0115))
	People._head(b, People.SKIN, Color("#2b201a"))
	# a yellow hard hat with a short brim, over a pair of ear defenders (a band and a cup each side)
	b.blob(Vector3(0, 0.0775, 0), Vector3(0.0145, 0.0095, 0.0145), 7, 3, HARD_HAT, 0.0)
	b.box(Vector3(0, 0.0725, 0.0128), Vector3(0.018, 0.0025, 0.006), HARD_HAT.darkened(0.08))
	for sx in [-1.0, 1.0]:
		var x: float = sx
		b.box(Vector3(x * 0.0138, 0.069, 0.0), Vector3(0.0044, 0.0075, 0.0085), MUFFS)
	# a handheld radio at the right hand, aerial up
	var hand := Vector3(0.0265, 0.03, 0.0115)
	b.box(hand + Vector3(0.001, 0.004, 0.003), Vector3(0.006, 0.012, 0.004), RADIO)
	b.pole(hand + Vector3(0.001, 0.01, 0.003), hand + Vector3(0.002, 0.02, 0.003), 0.0007, RADIO, 3)
	return b.commit()
