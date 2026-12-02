# M14 WP-E7-6 slice 3: steamships, coaling stations and trawlers (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Third slice of system B ([41 §5.2](../41-industry-age.md)); continues [slice 2](m14-wp6-wire-slice2.md). Inert unless the match plays the Industry chapter; every E7 row is still `draft`. Numbers follow [e7_power_oracle Part D](m14-wp1-oracles.md) and are provisional.

## What was built

| Piece | Detail |
|---|---|
| Coaling point (SEA-14) | A steamship is a ship, not a structure, and voyages are not events in the economy, so the price of steam is a **coaling point**: a settlement of the civilization that has SEA-14, holds **at least 2 L of coal** in its bunker, and is either a **home harbor town** or has a **coaling station** (the way a colony joins steam range). Each coaling point **burns 2 L a season** for the ships based there; below that the point lapses until the bunker is refilled, and the planner wants 8 L on hand at a harbor or station once SEA-14 is learned. |
| Steam route | A sea route whose **both ends are coaling points** of one civilization sails **twice as fast** (the sailing-tile count halves, rounded up, inside the same composition as WAY-09, SEA-11 and TRD-10) and loses **half as many ships** (the sea-tile risk of a trip halves, for a daughter band, an expedition and the public risk reading alike). A route with an end outside steam range sails exactly as in Discovery. |
| Coaling station (SEA-18) | `IronStructure.CoalingStation`: one to a town, at a harbor or an overseas colony, wanted only at a **colony** (a home harbor is a coaling point on its own). |
| Trawlers (HNT-13) | A harbor town's fleet fishes the offshore banks **three times as fast as the E6 fleet** (x9 against the shore rate); a bank holds 7.2 and regrows 4.8 a year, so trawlers take it down faster than it recovers and a fished-out bank stops paying by the existing stock rule. |
| State | None new: the bunker is the coal stock, the station a structure count, the route read from them. Build text: `StationNotNeeded`. |

## Tests (`IndustrySeaTests`, 5)

Coaling points: a harbor with a season of coal; not without coal, a harbor, SEA-14 or in Discovery; a colony needs its station. The burn is exactly 2 L and nothing is burned below a season's worth. The station gate (SEA-18, harbor or colony, wanted only at a colony, one to a town, never in Discovery). In a real AI-played match, a route between two coaling towns is a steam route and halves a risk of 120 to 60 (and 0 stays 0), falls back to the old loss when one bunker empties, and Discovery has no steam route. Trawlers: fleet rate 3, trawlers 9, Discovery ignores HNT-13.

## Findings and omissions

- **The time halving is not run in a test:** it needs a real sea route between two of a civilization's towns, which the generated worlds rarely give within the first 80 seasons; the speed is a one-line change in the same composition as the other sea modifiers and shares the steam-route predicate the tests do exercise. The existing voyage, fleet and colony tests pass unchanged.
- **Burn per base per season, not per leg:** voyages are not events in the economy (they are rolled in politics from keys), so coal cannot be charged leg by leg without a new event ledger. The 2 L a season is the oracle's "a few legs a season at 2 L a leg" (e7_power_oracle Part D), so the budget the audit measured is the same.
- **The weather share of the risk is not split out:** the simulation has one risk per route, so the typed `voyage_weather_risk x0.5` halves the whole sea-tile risk of a steam route. If the live runs show steamships far too safe, the fit can split the base from the per-tile part.
- **No overfishing test of the stock over time:** depletion follows from the existing bank rule (a take is a stock reduction, regrowth is capped); the new thing is the x3 rate, which is tested. A visible "fished-out" marker is a view-layer item for WP-E7-12.
- **No crew:** a steamship needs no crew in the sim, as the E6 fleet and galleon already work.

## Not yet in WP-E7-6

Survey and cadastre (WAY-11, TER-12) and colonial administration (TER-16: colony sea strain -50%, a share of its staple sent home, independence odds rising with size unless cabled, reading `CableRunning`).
