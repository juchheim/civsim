# M14 WP-E7-3: the Industry audit (2026-11-28)

**Status:** read-only, on branch `codex/e7-industry` (worktree `civsim-e7`). Two harness commands, no worldgen change, no simulation change. Design: [41 §3.4, §10, §13](../41-industry-age.md). Raw output: [static audit](m14-wp3-e7-geography-output.txt) (2,000 worlds, 8,000 starts, digest `da104216...`), [live probe](m14-wp3-e7-probe-output.txt) (8 matches, 150 simulated minutes each).

## What was run

| Command | What it reads |
|---|---|
| `civsim-harness e7-audit --first 1 --seeds 2000` | Coal and iron reachable from each start, rail geometry, offshore banks. Static: each start is a lone settlement at its start tile. |
| `civsim-harness e7-probe --pack civsim.pack --seed N --seeds 2 --minutes 150` (seeds 1 to 8) | A whole Industry-mode match with the stock AI (the same four archetypes and Warlord rivals as `discovery-match`). Per season: the largest civilization's share of habitable land, the Dominion clock, coal in the ground, the season of KEY-4 to KEY-7. |

The probe is Industry mode, so the new Dominion clock runs. E7 rows are still draft, so nobody researches past KEY-7: the probe measures the world as the Discovery systems and the E7 era rows shape it, before any E7 system exists.

## Findings

### 1. Coal is plentiful today and tight for a heavy industrial age (N-T2)

- **Every world has exactly 24 coal tiles** (6,000 litres each: 144,000 L), and every start has coal on its own continent (nearest median 8 hex, 99.8% within 25).
- A start can reach, uncontested within the E7 reach of 50, **a median of 6 tiles = 36,000 L** (p10 24,000; max 72,000). **0.2% of starts (14 of 8,000) have none.**
- Seasons of cover against the 128-season age, by the burn of one civilization (litres a season): short at **50: 0.8%; 100: 2.5%; 200: 12.5%; 400: 94.9%; 800: 100%**. The median start sustains about **280 L a season** for the whole age.
- **What burns today** (live probe, E6 systems only): the ground is untouched until about minute 115 to 125 (KEY-6 and KEY-7 time), then **about 31,000 L (21,700 to 42,700) leaves the ground in the 30 minutes from minute 120 to 150, about 260 L a season for all four civilizations together, so about 65 a season each.** Over 150 minutes 15% to 30% of the world's coal is already mined.
- **Reading:** coal is not binding at today's burn. It becomes binding if the E7 systems (Watt engines, mills, rails, steamships, gasworks, cement) lift one civilization's burn above about 280 L a season on average. The E7 oracles must hold a typical civilization under that, or the age needs a second coal source (trade, a rival's seam) or more reserve per tile. Coal-poor starts (the 12.5% under 200 L) must still reach KEY-8, since research never consumes goods; they simply cannot use industry fully. The world total, 144,000 L, also bounds all four civilizations together to about 1,100 L a season over 128 seasons.

### 2. Iron and rail geometry are not the problem

- Iron: every world has 64 iron tiles (18,000 L each); **no start lacks uncontested iron within 50** (median 16 tiles), nearest median 5 hex.
- Rail: the nearest own-continent coal is **a median 8 land steps away (p90 15, max 35)**; 70% of starts have it within 10 steps and 98% within 20. Every start has a land path to its coal. The other start of its pair is **21 to 27 steps away (median 23), always on land**. A line is a short build, not an expedition.

### 3. Offshore banks exist everywhere

- Every world has about 8,300 bank tiles (water with no fish of its own). **No start lacks a bank within 24 hex**; a median start has 340 within 24 and about 1,200 within 36. A bank regrows 4.8 a year to a 7.2 cap, so overfishing needs a stock depleting faster than that; the geography will not stop trawlers, the fishing rule must (a live question for WP-E7-6).

### 4. Dominion is far from natural play (A3, D12)

Eight 150-minute matches, stock AI:

| | Result |
|---|---|
| First KEY-7 | minute **116 to 128, mean 122** (so E7 begins at about minute 122; with the planned 32 minutes it ends at about 154) |
| Largest land share | peaks **30% to 38%, mean 32.8%**, at minute 122 to 143 (the map is full by minute 120: 121 to 130 settlements) |
| First reaching 25% / 33% / 40% / 50% | 25%: all eight (minute 70 to 97); 33%: three; **40%: none; 50%: none** |
| First qualifying (50% and twice the runner-up) | **never**, in any of the eight; no Dominion clock ever started |

The runner-up is usually within a quarter of the leader (30% against 25%), so even the half-of-the-world clause is distant, and the 2x clause needs a conquest. **Dominion is reachable only through deliberate war, as doc 01 §7.2 intends, and the stock AI never gets near it.** Two consequences: the AI "Dominion endgame" of [14](../14-ai-opponents.md) (WP-E7-11) is what would ever produce a rival's win, and the 40% warning will fire rarely in natural play (X-T10, the frequency gate, will read it).

### 5. Era rows already leak into Discovery after KEY-7 (code reading)

`PoliticsSystem` reads the claim radius (`_eraRadius`), the claim multiplier (`_eraClaimMult`) and the reach (`_eraReach`) by `_research.Era(civ)` with the index capped at the last row, and `LivingEconomySource` reads reach the same way (`LivingEconomySource.cs:516`). So **a civilization that has completed KEY-7 already plays on the E7 row: reach 50, claim radius 7, claim multiplier 1.56**, in a Discovery match too (rivals keep playing after the human's KEY-7 ends it; headless matches never end). The Industry chapter formalises what already happens. The mortality, fertility and winter columns of the era table are **not read** by any simulation code (a search of `src` for the column names finds only the registry loaders), so E7 changes none of them yet. The economy's `MaxEra` is capped at 3 and its content fingerprint stops at the registry ceiling of the mode.

### 6. Not measured

The static audit uses lone starts. The probe shows 120 to 130 settlements by minute 120 and a full map, so contested coal in the live game is a smaller share than the static "uncontested within 50" suggests; the live probe's world burn (260 L a season) is the better anchor.

## What this changes in doc 41

- D13 (era base 110,000) is unaffected. The probe's KEY-7 mean of minute 122 matches [43 §7.3](../43-information-age.md), which put E7 from about minute 130; **E7 starts about 8 minutes earlier than that table**.
- Risk "coal may run out" becomes a **budget**: about 280 L a season for a median start, about 1,100 a season for the world.
- Dominion is first reachable **late E7 at the earliest and only by conquest**; on today's stock AI, never.
