# GOV-11 current-source holdout — candidate 2fce6aa

**Result: PASS under the preregistered Q32 conformance rule.** The full 80-seed natural holdout completed on candidate `2fce6aa`. Every replay verified, the source and binary pins stayed stable, and all 80 seeds had GOV-11 exposure.

## Frozen run

- Candidate: `2fce6aa29eab5d75e0cd6018c44d6ea6d5a65b78`; tree `de5be3c634f2b806c87f0b9ea49cde8352f0f4d5`.
- Source aggregate: `227902576ec15604a8399d395b170d55305ad0e50823e30fd49087d8f742342b`.
- Numeric pack SHA-256: `ef8602092c1adda628a2862f1fc84fba4a40e6f2ab292b95fb40fa988aecbc90`.
- Harness SHA-256: `650e2ac7775d8842b15c1383bd4f5e08174762a78e74afa1acdda71b68fa8cba`.
- Sim SHA-256: `52d0cbdc39886119652f4231c383c97dc01623926df99e00876fd043eda37416`.
- Holdout manifest: [registered 80-seed manifest](../m12-e5-7-gov11-growth-prereg-2026-11-27-r1/holdout-seeds.txt), SHA-256 `cf632b1d4f3def53ec6915ac0b1cfaf03a9f8ea98d788d7bb4a731698d890b72`.
- Run: 80/80 seeds, 130 simulated minutes each; completed `2026-11-28T00:08:08Z`; all match exits and replay-verification exits were zero. `sourceStable: true`.
- Full run metadata records each seed's raw-log/replay hashes and is archived as [run_metadata.json](run_metadata.json); SHA-256 `cbe322dae47fbef8ebd633b02280670fe101dc75628e632b5a2296f20bc8c9df`.
- The 80 raw logs and replays remain at `/private/tmp/e5-closeout-wp7-growth-2fce6aa-holdout-20261127-r1/`; the metadata preserves their individual hashes.

## Q32 acceptance

The registered acceptance interpretation applies the exact fixed-point multiplier `floor(11 × 2^32 / 10) = 4,724,464,025` to each paired control conception chance. All **8,912,220** opportunity rows matched the exact engine operation, with **zero mismatches**. There were **3,843,559** nonzero-control opportunities and **5,068,661** zero-control rows. All 80 independent seeds were exposed.

The geometric mean of per-seed treatment/control ratios is **1.0999999975866**; the seed-clustered 10,000-replicate 95% interval is **1.0999999975302–1.0999999976430**. It contains the geometric mean of the exact per-seed Q32 targets (also `1.0999999975866`) and lies within the preregistered 1.08–1.12 band. See the [row-level Q32 audit](q32-audit.json), [cluster analysis](q32-cluster-analysis.json), and [seed-cluster report](growth-analysis.json).

The literal-decimal analysis reports a failure because its interval does not include decimal `1.10`; the actual Q32 multiplier is slightly below that nonrepresentable decimal. Per the preregistration's precision clarification, this literal-decimal result is diagnostic, while exact Q32 row conformance and the interval containing the Q32 target govern acceptance. No gameplay value or observed-row selection changed.

## Closeout scope

This closes the GOV-11 growth-effect measure on the frozen `2fce6aa` pack and source. The subsequent F-T1 pacing fit raises E5 research costs, so rerun this acceptance check on the final fitted pack before claiming final-candidate coverage.
