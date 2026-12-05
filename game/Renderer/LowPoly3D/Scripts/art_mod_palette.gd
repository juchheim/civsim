## Modern (E8) palette, docs/MVP/47 §2. The colours the Modern families share, so a power station, a skyscraper and a launch pad read as one age.
##
## New entries only: the Modern art reuses the older kit's greys, glass and metals through the families' own constants. Every family file does
## `const P := preload("res://Renderer/LowPoly3D/Scripts/art_mod_palette.gd")` and reads `P.CONCRETE`, `P.GLASS_BLUE` and so on. Nothing here builds a mesh.
##
##   CONCRETE / CONCRETE_LIGHT / CONCRETE_DARK   cool pale grey for halls, dams, pads and towers (a blue cast, so it never reads as the warm Industry stone)
##   ASPHALT / ASPHALT_LINE                      near-black roads and runways, and the pale centre line painted on them
##   GLASS_BLUE / GLASS_LIT                      a skyscraper's curtain wall by day, and the same wall lit (TAG_EMISSIVE) at night
##   ALUMINIUM / ALUMINIUM_DARK                  bright cool metal: aircraft, rockets, pylons, masts
##   REACTOR_WHITE                               the dome of a reactor and the hospital's walls
##   FLARE / FLARE_HOT                           a refinery's flame (TAG_EMISSIVE), and its white-yellow core
##   STEAM_WHITE                                 cooling plumes and the pale vent of a fertilizer or enrichment works
##   FALLOUT / FALLOUT_DARK                      a dull ochre-grey stain over poisoned tiles, and the darker crater floor
##   SIGN_PLATE / SIGN_FACE                      the era type sign (docs/MVP/47 §2): a dark plate with a pale glyph on it
extends RefCounted

const CONCRETE := Color("#aab2bb")
const CONCRETE_LIGHT := Color("#c9d0d7")
const CONCRETE_DARK := Color("#7f8890")
const ASPHALT := Color("#2b2d31")
const ASPHALT_LINE := Color("#e2dfd2")
const GLASS_BLUE := Color("#4f7fa8")
const GLASS_LIT := Color("#f2d98a")
const ALUMINIUM := Color("#cfd6dd")
const ALUMINIUM_DARK := Color("#8a939c")
const REACTOR_WHITE := Color("#eef1f3")
const FLARE := Color("#ff8a2a")
const FLARE_HOT := Color("#fff0b8")
const STEAM_WHITE := Color("#e8ecef")
const FALLOUT := Color("#9a8c5c")
const FALLOUT_DARK := Color("#4d4630")
const SIGN_PLATE := Color("#23272e")
const SIGN_FACE := Color("#e9e4d2")
