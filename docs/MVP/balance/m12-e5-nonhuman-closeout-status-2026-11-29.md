# E5 technical closeout status — 2026-11-29

This is an interim status record for the frozen closeout candidate `745634018c260a3c120d15d1154f54a655af40e4`. Its numeric pack is `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`. The source and pack remain frozen while acceptance runs are active.

## Completed or underway

| Gate | Current status | Evidence / remaining work |
|---|---|---|
| M10 A6 exploit search | Pass for searched policy set | The 2026-11-28 search screened 10,009 policies and validated 16 finalists over three mirrored pairs each; the best was 33.33% against a 55% ceiling. It used candidate `f6dddba647e2490fa15dab868f7c86c3de0202f5` and the same numeric pack. A tracked-file diff confirms no `content/`, `src/`, or `game/` changes between that source and the frozen closeout candidate. The exact commit/build hashes differ, so this is source-equivalent evidence rather than an exact-HEAD rerun. See [A6 evidence](m12-e5-9-a6-current-candidate-2026-11-28/README.md). |
| M10 A8 hidden-information fairness | Pass for registered coverage | The 2026-11-28 run validated 2,303 observer rows over eight 64-minute matches, with zero composite, strict, null, or visible-control failures. It used the same tracked gameplay files and numeric pack as the frozen closeout candidate; the exact commit/build hashes differ as described for A6. See [A8 evidence](m12-e5-9-a8-current-candidate-2026-11-28/README.md). |
| B5-03 determinism / Windows parity | Running / queued | GitHub-hosted macOS shards are progressing; at the latest check, 28 were complete, 5 in progress, and 67 queued. All 100 `windows-2025` shards were queued because the matrix schedules all macOS jobs first. The canonical workflow has merge and cross-platform comparison stages, so the gate remains open until both indexes merge and match. |
| B5-11 performance | Numeric cohorts pass; renderer pending | The 20-seed natural and E5-granted cohorts pass mean tick and GC limits. The view-figure p95s exceed the 600 diagnostic, so the late-Fief renderer benchmark and disposition remain open. See [performance evidence](m12-wp11-b5-11-current-candidate-2026-11-28/README.md). |
| F-T1 / WP-E5-12 natural holdout | Running | The frozen 80-match cohort has 46 valid completed matches, 3 running, and 31 not started across the original run and registered recovery. Interim F-T1 is 175/184 seats at KEY-6; the completed-seat median interval remains 23.9 minutes. This is not final until all 80 matches and replay indexes are validated. |
| F-T3 | Fresh run incomplete | The fresh 40-pair current-candidate run recorded all 80 arm/seed rows with stable pins. Thirty-five pairs pass. Five are censored by the preregistered fuel-demand minimum (<12 demand seasons); one of these also has no mature control window. Every measured treatment window passes the ≤15% work-share gate, with maximum 13.2%; fuel censoring keeps the cohort incomplete. |
| F-T4 | Running | The preregistered 80-world matched holdout uses the already-set 2026-11-28 acceptance tolerances: at least 72 complete pairs; +12-season population-weighted mean FoodCap and sustainable-capacity ratios 1.05–1.15 with 95% lower bounds at least 1.05; weighted P5–P95 bands 1.02–1.20; +12 population ratio 0.95–1.10; and +240-season and horizon population/capacity ratios with confidence bounds within 0.95–1.05. Latest valid-pair count is 37/80, with 7 pairs in progress. See [the frozen tolerance rule](m12-wp8d-f-t4-acceptance-tolerances-2026-11-28.md). |
| F-T5 siege | Open | Historical natural matches had no siege exposure. WP-E5-12 traces are being collected, but a qualifying siege exposure/relief result is still needed; no-exposure matches do not pass the gate. |
| WP-E5-12 whole-match holdout | Running | The same 80-match natural cohort is being completed with the required whole-match traces and replay indexes. It is not yet eligible for final analysis. |
| Human comprehension study | Not run | Requires eight real, uncoached participants and cannot be completed by simulation. |

## Promotion and selector

No E5 catalog row is promoted on this interim status. Final promotion/selector exposure stays gated until the technical closeout and required human study are complete. The candidate remains available for the previously authorized draft playtest path; that is not a promotion or sign-off.
