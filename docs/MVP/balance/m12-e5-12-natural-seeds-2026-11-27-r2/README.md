# Fitted-candidate whole-match holdout — 2026-11-27 r2

## Registration

This is the fresh 80-world block for the 7,900 Faith & Fief EraBase candidate. The prior r1 block was consumed by the 6,400-base `2fce6aa` run and cannot serve as final fitted-candidate acceptance.

- Generation: `random.Random(20261127).sample(range(1_600_000_000, 1_600_100_000), 80)`, sorted for execution.
- Manifest: [`m12-e5-12-natural-seeds-2026-11-27-r2.txt`](../m12-e5-12-natural-seeds-2026-11-27-r2.txt)
- Manifest SHA-256: `1a3fa34d0dd8f08b7f96addd3d880e21d151ee2b6ba82794eb5b6636e46255a2`
- Collision audit: [`seed-collision-audit.json`](seed-collision-audit.json) checked all 80 exact seed tokens against 16,628 pre-existing seed manifests, run metadata, preregistrations, and ledgers under `/private/tmp` and the closeout documentation tree. No overlaps were found; the two copies of this new manifest were excluded from the collision scan.
- Exposure policy: natural Fief, 130 simulated minutes, no geography/progress/outcome screening, no `--grant-e5`.

## Combined final cohort

The guarded WP-E5-12 runner is pinned to this manifest and its observer set includes:

- `--fief-power-ledger` for F-T2.
- `--fief-health-trace` and `--fief-institution-trace` for F-T6/F-T7.
- `--fief-arms-lifecycle-trace` for weapon production, delivery, and equipment lag.
- `--fief-siege-trace` and `--fief-siege-strategist-trace` for F-T5/F-T8.
- `--fief-wp7-paired` for the paired GOV-11 growth measurement, allowing the same 80 worlds to validate WP-E5-7 and WP-E5-12.
- `--fief-territory-trace` and `--fief-sea10-trace` for territory and SEA-10 evidence.

Run once after the fitted source, numeric pack, adjacent Release Harness/Sim, and runner have been frozen. Use eight match workers on the 10-core host to shorten wall time; the wrapper records the worker count and still accounts for every seed, seat, replay, and provenance check. Do not overlap the separate B5-11 timing runs with this cohort.

The held-out F-T1 rules remain: at least 256/320 seats complete KEY-6 within the 130-minute horizon, and the median completed KEY-5→KEY-6 interval is 22.5–27.5 minutes. Report incomplete seats without imputing their intervals. The 80-world cohort does not satisfy the separate human B5-12 comprehension study.

## Evidence after execution

This registration is unopened. Record final source, pack, Harness/Sim, runner, helper, manifest, and output hashes in the run metadata. Any failure consumes this block; preserve it and register a new block before a rerun.
