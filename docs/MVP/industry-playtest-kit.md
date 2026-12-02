# Industry hand playtest: launch and checklist

Status: 2026-11-29. For the owner to play; nothing here changes the game. Industry (E7) is **not** the default chapter yet (D1: the base game switches only after your playtest); you select it on the command line.

## Launch

From `/Users/ejuchheim/Projects/CivSim/civsim-e7` (branch `codex/e7-industry`; everything is uncommitted in that worktree, so use that folder, not the main checkout):

```bash
export DOTNET_ROOT=/opt/homebrew/opt/dotnet/libexec
dotnet run --project src/CivSim.Cli -c Release -- build-pack --out civsim.pack      # the pack already has the 56 E7 rows numeric
dotnet build game/CivSim.Game.csproj -c Debug
/Applications/Godot_mono.app/Contents/MacOS/Godot --path game -- --chapter=industry --seed=20261019
```

(A first launch in this worktree needs the assets imported once: `Godot --headless --path game --import`; it has already been done here. A headless boot in Industry mode ran clean.)

**Getting to the age without playing two hours.** KEY-7 (the Industrial Revolution) falls near minute 124 for the stock AI, so there are two ways in; saves and replays of either are for inspection, not for play:

- **A realistic realm (recommended):** `--autoplay-start --start-minute=125` lets the stock AI play your civilization for 125 simulated minutes and then hands it to you (about **7 to 8 minutes of waiting** in a Debug build, with a blank window), so you land in a grown civilization at the door of E7 and research KEY-7 yourself: `... -- --chapter=industry --seed=20261019 --autoplay-start --start-minute=125`. At minute 120 on that seed the realm has 22 settlements and 329 projects done (era 6); the console prints a line starting `autoplay:` when the hand-over happens. **`--start-minute` alone does not work:** without `--autoplay-start` nobody plays your civilization during the skip, and you open on an empty realm.
- **Only the research web:** `--research-era=7` hands you every earlier project at once, as in the Discovery kit. You get the age's research and cards but a start-sized realm with no coal works, so use it only to read the web and the text.

`--seed=` repeats the world (a normal launch gets a fresh one). Other seeds the sample used: 20261100 to 20261139.

**Dev aids** (Debug only) from earlier ages still exist (`--dev-disc-works` puts an engine, coke oven and factory with coal on your biggest town); none was added for E7.

## What to look at

Tick each as you go; note anything surprising even if it is not on the list. The age is about **32 minutes** from KEY-7 to KEY-8 (Electrification, which ends the match for you).

**A. Getting in and out**
1. The top bar says **Industry mode**, and KEY-8 / Electrification is named only here. Is the road to it clear (the People sheet's "age of industry" shows N of 20 discoveries)?
2. KEY-7 to KEY-8: does it feel like about half an hour? Where did you stall, and why?
3. A rival finishing KEY-8 starts no clock; your own KEY-8 ends the match. Does the end screen read right?

**B. Coal, steam and the mills**
4. Do you understand where coal comes from and where it goes (engines, coke, mills, trains, steamships)? Could you explain one coal bottleneck you met?
5. Watt engine, puddling mill, converter, steam sawmill, generator house: each shows a working / queued / blocked reason in the town card?

**C. Rails, wire and sea**
6. A railway needs rails (made at a rolling mill), a bridge over a river, and coal each season; it can be cut by a foreign tile. Does the card say which of those is missing?
7. Telegraph lines and cable stations: do they visibly relieve Overreach? Coaling stations and steamships: does a steam route show?

**D. The price of industry**
8. **Smoke** (the "smoke N" figure on a town), **strikes** (a Chronicle line, "The mill hands of X walked out", and a toast that names what to do), **firedamp** and **bust years** (toast and line): do you see each coming and know what answers it (Labor Movement, Factory Acts, smoke abatement, sewers and waterworks, safety lamps)?
9. Strike reasons on the card ("mostly from hunger / the smoke / crowding"): useful or noise?
10. Housing: terrace blocks lift the cap and bring crowding fever until you have clean water. Clear?

**E. Mind and state**
11. Schools need a teacher, a polytechnic two, a museum a scholar: does an **empty** institute look empty, and does the card say it has no effect?
12. The Great Exhibition Hall (a Wonder: master mason, plate glass, iron): do you ever get to build it? (Plate glass for it is 10.)
13. DIP-10 balance of power: when you lead in Legacy do the others cool toward you, and does anything tell you why?

**F. War and the sea**
14. After WAR-14 your levy fires rifles; do they look and count right in the arms panel? A coastal battery stops galleon blockades; four ironclads open it.
15. FOD-11 canned food widens how far a siege can be supplied.

**G. Not drawn yet (known gaps; tell me which hurt most)**
Rail lines and trains, steamships with funnels, telegraph poles, brown-grey haze near industry, gaslight dots at night, the idle factory with figures outside, the fished-out bank marker and the KEY-8 night-lights Moment are **not on the map yet**; the data is in the frame and cards, and the art is a separate job. The Chronicle is plain text, not newsprint.

**H. Feel and speed**
16. Frame rate at normal and regional zoom in a late-game city; hitching when a season turns (the sim runs about 2.8 ms a tick alone; the editor build now optimizes the sim, which took the season-end step from 1.2-2.5 s to about 0.3-0.5 s, see `balance/m14-wp14-playtest-fixes.md`).
17. Anything that looks like a ghost: a machine drawn that the sim does not hold.

**I. Comprehension (B7-13)**
18. Without help, can you explain **one coal or rail bottleneck** and **one price of industry** (smoke, strike or disease)? This is the gate: five of eight uncoached players should.

## What to send back

For each item: **ok**, **wrong** (what you saw and what you expected), or **missing**. A screenshot of anything wrong helps most. If something crashes, the Godot console output (the terminal you launched from) is the useful part. Three decisions I need from you after playing: **(1)** accept the age's pace (stock AI mean 31 to 34 minutes) or move it; **(2)** accept epidemics at 8% of deaths (the doc said 3%) or deepen vaccination and germ theory; **(3)** whether to refit E6 (it now runs about 16 minutes against the 25 it was fitted to).
