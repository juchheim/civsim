# WP-E5-12 natural whole-match closeout — 2026-11-29

**Cohort complete: 80 valid distinct 130-minute natural-start matches.** All accepted match rows are pinned to closeout candidate `745634018c260a3c120d15d1154f54a655af40e4`, tree `4b4024c002a7708c16b122dc6cf47beab65dec48`, source aggregate `311630afbf6552319d27835d7a2feec145f842c780e5869fdfa0e70920d4d0b8`, and numeric pack `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`. Every accepted replay index verified all 1,560 per-50-tick checksums (124,800 checks total), and replay/index hashes were verified against the preserved files.

The original 80-seed roster had one deterministic world-generation failure (`1700736327`: no oil seep away from an oil deposit). That outcome was excluded, not imputed. The preregistered replacement `1701024543` completed and replay-verified. Thus 79 original seeds plus one registered replacement form the 80 accepted outcomes. The first attempt for seed `1700355837` did not have a stable completed status and was excluded; its registered recovery attempt is the one counted.

## Results

- KEY-6 reached by **298/320 seats (93.1%)**.
- For seats that reached KEY-5, median KEY-5→KEY-6 time was **23.9 minutes** (range 16.1–32.8; n=298).
- All 80 accepted matches ran the full 130 minutes; none ended early.
- All accepted matches used natural starts (`grantE5=false`).

The accepted seed-level replay, trace, and outcome hashes are in [`accepted-outcomes.json`](accepted-outcomes.json). Raw observer logs total 18,310,443,971 bytes and remain in the recorded local evidence roots because preserving them in Git would add 18 GB. Human comprehension testing remains a separate gate and is not claimed here.
