# WP-E5-12 fresh natural Fief cohort — 2026-11-27 r1

## Registration

This block replaced the consumed 2026-11-16 whole-match block. It was used by the 80-match natural cohort on source-equivalent candidate `2fce6aa`, so its seed outcomes are now consumed and it cannot serve as acceptance evidence for the fitted 7,900 EraBase pack. That run cleared the 256/320 completion floor but had a 20.2-minute KEY-5→KEY-6 median. The fresh fitted-candidate block is [r2](../m12-e5-12-natural-seeds-2026-11-27-r2/README.md).

- Seed generation: `random.Random(20261127).sample(range(47_000_000, 48_000_000), 80)`, sorted for execution.
- Manifest: [`m12-e5-12-natural-seeds-2026-11-27-r1.txt`](../m12-e5-12-natural-seeds-2026-11-27-r1.txt)
- Manifest SHA-256: `c69840b655fa6127ccf1565cabaecb774db7e4b0834913cc353152d814670af9`
- WP-E5-12 runner SHA-256: `0cbcd4288c031c8c408225ca1e63fed957207a739375f65d15d43b16cf29b562`
- Provenance helper SHA-256: `496f1064b4b02f3e28c8aaff33140a8b2e13d7f8e1a785a68a8cd32f0138a10a`
- Runner fixture SHA-256: `f7ce61a473def91e31dcf55f6cfaa49a5fa6e0878fda8e09148e6b33613a90b1`
- Collision audit: [seed-collision-audit.json](seed-collision-audit.json) records that all 80 exact seed tokens were absent from 5,398 seed manifests, run metadata, preflight records, and named seed ledgers scanned under `/Users/ejuchheim/Projects/CivSim` and `/private/tmp` on 2026-11-27. The 47M block also does not overlap the registered WP-E5-7 46M calibration/holdout block.
- Exposure policy: natural Fief, 130 simulated minutes, no geography/progress/outcome screening, and no `--grant-e5`.

## Acceptance protocol

Run the guarded `run_wp_e5_12_whole_match.py` once after the final source, numeric pack, adjacent Release Harness/Sim, runner, and manifest are frozen. The current WP-E5-12 runner and observer set are described in [the protocol preflight](../m12-e5-12-whole-match-preflight-2026-11-16/README.md); its manifest pin was updated for this registration. Use a new absent output root. Preserve every match, raw log, replay, replay-index verification, censor status, and pre/post provenance record.

This cohort was the combined natural whole-match measurement for compatible F-T1, F-T2, F-T5, F-T6, F-T7, F-T8, SEA-10, arms-production-lag, and WP-E5-7 denominator traces. Its observer used unpaired GOV-11 rows; final paired GOV-11 measurement is included in the new r2 cohort. Controlled F-T3 and matched-state F-T4 remain separate protocols.

The pre-registered WP-E5-12 gates remain: all 80 matches/320 seats accounted for; at least 256/320 seats complete KEY-6; and the median own KEY-5-to-KEY-6 interval among seats completing both lies in 22.5–27.5 minutes. Report censor classes, match endings, and all replay/provenance failures. This whole-match cohort does not substitute for the separate human B5-12 comprehension study.

## Candidate anchor

The registration was prepared against the corrected runtime represented by `b075e1747c86153b03096db9b46f391040183726`, source aggregate `299b39031074567c110817f38fdb3180fa2d54c3f5662acdcf1240ecbf7207a6`, and numeric pack SHA-256 `ef8602092c1adda628a2862f1fc84fba4a40e6f2ab292b95fb40fa988aecbc90`. Before execution, pin the exact committed final freeze (including the full tree and current binaries/tools) in the runner metadata; abort if the runtime source aggregate or pack differs.
