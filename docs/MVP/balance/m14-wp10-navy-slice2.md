# M14 WP-E7-10 slice 2: coastal batteries, ironclads and the blockade rule (2026-11-29)

**Status:** simulation and tests, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). Second slice of system G ([41 §5.7](../41-industry-age.md)).

## What was built

| Piece | Detail |
|---|---|
| Coastal battery (DEF-11) | `IronStructure.CoastalBattery` (appended), one to a harbor Town, labor 40, 20 block and 8 iron (the registry's cast iron). **Garrisoned** when four supplied soldiers are in post (`GarrisonedBattery`); an empty battery stops nothing. |
| Ironclad (SEA-17) | `IronStructure.Ironclad` (appended): laid down at a harbor Town (one a harbor), labor 90, 12 timber, 24 iron plate, and **10 steel plate** paid from the store on completion (`NeedsSteelPlate` while short); crewed by **eight** supplied soldiers, who leave the defense pool while it holds a station (as the galleon's six do). A crewed ironclad holds a station like a galley (`CrewedGalley`), and is the ship lost first when a station ship is lost. The planner wants steel plate at a port of 120 or more. |
| The blockade rule | A harbor with a **garrisoned** battery refuses a blockade (`BlockadeRefusal`: "coastal battery"), the oracle's "immune to unarmored fleets". It opens only to a fleet of **four crewed ironclads** (`BatteryBreachFleet`, summed over the blockader's harbors), one of them the station ship at the origin harbor. A standing blockade of a harbor that gets a manned battery lapses at the next season unless the fleet is there. |
| Why four | Oracle Part 2b: at a shore-gun strength of about 7 (the rifled gun, 2.3 times the draft 3.0) a 4-gun battery needs about **14 galleons** (more than a realm builds) but **4 to 6 ironclads**. The sim plays no naval battle, so the fleet size is the rule rather than a roll; four is the low end of the oracle's answer. |
| Guard test | The spec table is indexed by the enum, and an out-of-order insert had silently turned the ironclad into a battery during this slice; `Every_structure_kind_has_its_spec_in_the_same_place` now checks every Industry kind. |

## Tests (`IndustryNavyTests`, 5)

Gates (project, harbor, crew, steel plate, one to a harbor, Discovery closed); an empty battery stops nothing and a manned one refuses a galleon blockade; three ironclads do not breach and four do, the ship on station leaves the defense pool by eight, an ironclad blockades an open harbor like a galley; a battery that goes up lifts a galleon blockade; the spec/enum parity.

## Findings and omissions

- **No fleet battle:** the oracle's win-half-the-time table is a hypothesis, not a roll in the sim; real naval combat would need more than the one-ship blockade model.
- **Coastal bombardment** of a landing or a convoy by the battery is not modelled; the row's text is the blockade immunity only.
- **AI use:** nobody orders an ironclad or a battery yet; the Civ Mind learns them in WP-E7-11 (the Strategist's fleet and defense rules).
- **Left in WP-E7-10:** slice 3: FOD-11's canned army supply x2, rail x5 and the telegraph for armies, and the breech-artillery row if the oracle gets one.
