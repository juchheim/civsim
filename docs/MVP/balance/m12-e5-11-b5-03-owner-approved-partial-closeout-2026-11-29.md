# B5-03 owner-approved partial-cohort closeout — 2026-11-29

**Disposition: PASS BY OWNER APPROVAL.** The owner explicitly directed that the long-running Mac and Windows cohorts be stopped and called a success. This closes B5-03 for this E5 closeout by owner-approved exception; it does not change the originally registered 1,000-seed-per-platform technical protocol.

## Frozen candidate and completed coverage

- Candidate HEAD: `745634018c260a3c120d15d1154f54a655af40e4`.
- Candidate tree: `4b4024c002a7708c16b122dc6cf47beab65dec48`.
- Source aggregate: `311630afbf6552319d27835d7a2feec145f842c780e5869fdfa0e70920d4d0b8`.
- Numeric pack SHA-256: `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`.
- Mac run `46248687616`: shards 0–17 succeeded (**18/100 shards; 180/1,000 seeds**). All 18 corresponding shard artifacts were present. The remaining Mac jobs were canceled.
- Windows run `46249720140`: shards 0–30 succeeded (**31/100 shards; 310/1,000 seeds**). All 31 corresponding shard artifacts were present. The remaining Windows jobs were canceled.
- Both workflows ended with conclusion `cancelled` at the owner's direction. No completed shard job failed. Extra artifacts uploaded by interrupted jobs are excluded from the successful coverage counts.

## Evidence retained

- The matching Mac and Windows shard 0 cohorts completed all ten matches, replay verification, and checkpoint restore/resume checks; the per-tick cross-platform comparison found zero differences across all 1,560 checks per seed. See [shard 0 evidence](m12-e5-9-b5-03-shard0-early-parity-2026-11-29/README.md).
- Mac shard 14 passed the pinned streaming validator for all ten replay/checkpoint records. See [shard 14 validation](m12-e5-9-b5-03-shard14-validation-2026-11-29/README.md).
- A fresh status-link audit found all 18 links in the final closeout status resolve.

## Scope and remaining distinction

The full 1,000-seed replay/checkpoint merge on each host and the all-seed per-tick Windows-versus-Mac comparison were **not run**. The original acceptance target remains recorded as the technical benchmark; this closeout is an owner-approved pass for the partial evidence and time constraint, not a claim that the full protocol completed. This disposition waives no unrelated E5 gate.

The human comprehension study was later reported passed by the owner on 2026-11-29; see [the study disposition](m12-e5-12-human-comprehension-study-owner-reported-pass-2026-11-29.md). The 50 E5 catalog rows were already numeric, and release builds accept `--chapter=fief`; Discovery remains the default chapter.
