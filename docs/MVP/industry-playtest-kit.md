# Industry hand playtest: launch and checklist

Status: 2026-12-02 (updated). For the owner to play; nothing here changes the game. Industry (E7) became the default chapter on 2026-12-03 (D1), so a plain launch plays it; the script below still names it explicitly. Everything is on `main` (3e54708 or later) and in the worktree `/Users/ejuchheim/Projects/CivSim/civsim-e7-art`.

## Launch

One script rebuilds the content pack and the game and starts Godot in Industry mode:

```bash
/Users/ejuchheim/Projects/CivSim/civsim-e7-art/playtest/industry-playtest.sh          # a realistic realm: the AI plays you to minute 135, then it is yours
/Users/ejuchheim/Projects/CivSim/civsim-e7-art/playtest/industry-playtest.sh look     # the map art only: every Industry work forced onto your towns (a fake realm)
/Users/ejuchheim/Projects/CivSim/civsim-e7-art/playtest/industry-playtest.sh web      # the research web and text only (a start-sized realm)
```

`SEED=` repeats a world (default 20261019; the sample used 20261100 to 20261139), `MINUTE=` sets the hand-over minute, `SKIP_BUILD=1` skips the rebuild. The script's header says the rest.

**Getting to the age without playing two hours.** KEY-7 (the Industrial Revolution) falls near **minute 137** for the stock AI now (it was 124 before the Discovery refit), so realm mode hands you the civilization at minute 135: a grown realm in the last stretch of Discovery that researches KEY-7 itself. Expect **8 to 10 minutes of waiting** with a blank window (a Debug build); the console prints a line starting `autoplay:` when the hand-over happens. `--start-minute` alone does not work: without `--autoplay-start` nobody plays your civilization during the skip. Saves and replays of either are for inspection, not for play.

Research auto-fill (the toggle at the bottom left) will happily finish KEY-8 for you and end the match; switch it off if you want to stay in the age.

**Dev aids** (Debug only): `look` mode uses `--dev-ind-works` (the biggest town gets every Industry work, linked by rail and wire to your other towns, pollution 70; `=strike` cuts the line and idles the works) and `--dev-ind-coast` (the harbor, ironclad, coaling and cable stations and the coastal battery go to a town that really stands on a coast). They change only what is drawn, never the simulation.

## What to look at

Tick each as you go; note anything surprising even if it is not on the list. The age is about **33 minutes** from KEY-7 to KEY-8 (Electrification, which ends the match for you).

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

**G. The map art (new since the first kit)**
Drawn now: the works of the age (Watt engine, puddling mill, Bessemer converter with a flickering flame, generator house, gasworks, pump house, polytechnic, museum, terrace blocks, the sewer outfall), railway lines with a train shuttling and a cut line with a flag, telegraph poles, gas lamps, brown-grey haze near industry, chimney smoke on every working works, steamships with funnel smoke, the ironclad, coaling and cable stations and coastal battery at a harbor, the Great Exhibition Hall in four stages, the idle factory with figures and placards outside during a strike, and the night look of the KEY-8 Moment. A rival's works smoke and glow when you see their town (their strikes, pollution and lines stay private). Still missing: the fished-out bank marker, a rival's rail, a coal-camp train, and the Chronicle as newsprint. Tell me what reads wrong, looks like a ghost (item 17), or is too faint or too loud (the haze is the likeliest).

**G2. Sickness cues (new, from your playtest)**
A sick town now shows a stain in the colour of its sickness, a small sign for why it began (a crowd, an arrow, a cart), and a line from the town that gave it to the town that took it; the **Health** button in the Layers rail greys the land and keeps the whole three-year trail. The toast names the source and has a "Show both" button. Tell me whether you can now say, for one outbreak, where it came from and where it could go. `--dev-outbreak` (Debug) fakes a chain if none turns up.

**H. Feel and speed**
16. Frame rate at normal and regional zoom in a late-game city; hitching when a season turns (the sim runs about 2.8 ms a tick alone; the editor build now optimizes the sim, which took the season-end step from 1.2-2.5 s to about 0.3-0.5 s, see `balance/m14-wp14-playtest-fixes.md`).
17. Anything that looks like a ghost: a machine drawn that the sim does not hold.

**I. Comprehension (B7-13)**
18. Without help, can you explain **one coal or rail bottleneck** and **one price of industry** (smoke, strike or disease)? This is the gate: five of eight uncoached players should.

## What to send back

For each item: **ok**, **wrong** (what you saw and what you expected), or **missing**. A screenshot of anything wrong helps most. If something crashes, the Godot console output (the terminal you launched from) is the useful part. Three decisions I need from you after playing: **(1)** accept the age's pace (about 33 minutes for the stock AI, base 72,000) or move it; **(2)** accept epidemics at 8% of deaths (the doc said 3%) or deepen vaccination and germ theory; **(3)** approve the Industry map art as drawn, or name what to change first (the order of 'what hurts most').
