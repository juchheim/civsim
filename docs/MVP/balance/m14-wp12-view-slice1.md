# M14 WP-E7-12 slice 1: the Industry frame, Chronicle lines and the People card (2026-11-29)

**Status:** simulation view model, tests and a game card, on branch `codex/e7-industry` (worktree `civsim-e7`, uncommitted). First slice of the view and game package ([41 §9](../41-industry-age.md)); the map drawing and the art are the rest.

## What was built

| Piece | Detail |
|---|---|
| `IndustryFrame` | A new block on `MatchFrame` (`View/IndustryFrame.cs`, `FrameBuilder.Industry.cs`, `LivingEconomyModel.IndustryView.cs`), the Discovery block's pattern: inactive outside Industry; per settlement row, **own towns only** (a rival's town, and every town for a spectator, read zero): pollution 0 to 100, unrest 0 to 100 and **what presses hardest** (the factory's hands, smoke, crowding, hunger, a loose hold), strike flag and run, railway (none, idle, running, cut), telegraph and cable (none, unstaffed, working), gaslit City, sewer, terraces, pump house, polytechnic and museum (none, standing, working), and counts of Watt engines, mills, converters, generators and teachers at work. The civilization block: a bust year (TRD-12), the **Legacy leader** (DIP-10 leans against it; public), and the **fished-out offshore banks** of the viewer's fleets (HNT-13). KEY-8's N/20 is the frame's existing `CivBreadthDone` against `CivBreadthNeeded`, and the Dominion clock the existing `DominionFrame`. |
| Chronicle lines | Three new events, appended to the enums: a **strike began** (the town, its run), **firedamp killed miners** (the town, how many) and a **bust year began**. The economy notes them (`IndustryNote`, transient, never state), politics tells them as `PoliticsEvent`s (`IndustryStrike`, `IndustryFiredamp`, `IndustryBust`, appended at the end of the enum) at its next step, and the frame converts them for the owner's Chronicle only. Game text: "The mill hands of X walked out." and a toast saying why strikes come and what makes them rarer. |
| People card | `game/Scripts/Hud/Game.People.Industry.cs`: an "age of industry" section of the People sheet, the Discovery section's pattern: Electrification progress (N of 20 discoveries), bust and balance-of-power notes, fished-out banks, and for each town what it runs and suffers (strike with its reason, restlessness, smoke, line, wire, water, institutes). Hidden outside Industry. The game builds (`dotnet build game/CivSim.Game.csproj`). |

## Tests (`IndustryFrameTests`, 6)

Inactive in every older chapter and active in Industry; an own town's smoke, strike, line, wire and institute states; a rival's town and a spectator see nothing; the bust year and Legacy leader (public leader, own bust); a strike and a bust year reach their own Chronicle and never a rival's (a match run season by season with a strained factory town); the unrest reason (hunger, then smoke). The full suite is green and the goldens and `validate --strict` are unchanged.

## Not done (WP-E7-12 remainder)

- **The map:** rail lines with trains and smoke, steamships with funnels, telegraph poles, mill sheds and gasholders, slag heaps, terraces, the brown-grey haze, gaslight dots at night, the idle factory with figures outside, the fished-out marker and the KEY-8 night-lights Moment. These are Godot drawing and art (the P0 silhouette list of §9) and need the art job and a look at the running game; the frame carries every datum they need.
- **Cards for the rest of §9:** coal and burn by town, the power pip row and disease by cause exist partly in the Discovery card; a dedicated Industry power and health card, and the newsprint Chronicle typography, are art and layout work.
- **Mode selection and save** (`--chapter=industry`, `GameSaveMode`) were done in WP-E7-4.
