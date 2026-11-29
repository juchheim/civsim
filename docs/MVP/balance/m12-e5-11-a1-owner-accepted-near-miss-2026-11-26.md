# A1 owner-accepted near miss — 2026-11-26

## Disposition

**Recorded outcome: PASS by explicit owner exception for E5 release acceptance.** The measured A1 result remains a failure against its nominal threshold: Warlord won **59/80 mirrored matches (73.75%)**, while the written threshold is **at least 64/80 (80%)**. This is an owner-approved exception, not a revised statistical result or a change to the general A1 threshold.

The owner directed that if Astra found no defensible solution, the 73% result should be accepted as passing because it is close to 80%. Astra reviewed the pinned candidate and prior experiments, found no evidence-backed low-risk change worth another tuning cycle, and recommended recording this as an exception while preserving the raw failure. A second independent Astra review on 2026-11-26 reached the same conclusion after recounting the match outcomes and inspecting the early-loss trace. No further A1 tuning run is justified without a gameplay change and a new independent cohort.

## Evidence

- Candidate commit: `c3aa4e063244748ffb1f951050ded4003ce8262a`
- Candidate source aggregate: `701d31e084c03e9320f0de57f61abca57c4fa566aa4fca98e6a3d9c5e3e92503`
- Numeric pack SHA-256: `564b9e77b065441fc25b6137c37e6fd71b8c349bf82638199df3beaae37c2ebe`
- Sim assembly SHA-256: `a85cc888b53ef7deb2dfe85fb49218eb62a03a0d51da620205db34ff224234bc`
- Run metadata: `/private/tmp/wp-e5-11-current-source-campaign-20261123/ai/m10-core-and-legend-20261123-01/run_metadata.json`; completed 2026-11-24 with unchanged before/after source pins.
- Raw gate output: `/private/tmp/wp-e5-11-current-source-campaign-20261123/ai/m10-core-and-legend-20261123-01/raw-output.txt` (SHA-256 `1b8d46937175ee0c2e1f0d494e7415741469a629a18f9fcbfd485f7fbfc468b5`).
- Detailed mirrored-match outcomes and losses: `/private/tmp/wp-e5-11-a1-full-baseline46-details.txt`.

The raw run records `A1: 74% over 80 matches FAIL`. Keep that output unchanged. The official E5 disposition is the owner-approved exception above.

## Astra's assessment

The 21 losses mostly reflect early growth and expansion: 20 have a Dominion deficit and 19 have a Thriving deficit. One difficult loss reaches no captured settlements, so it does not point to siege or arms as the common cause. The annual trace shows the deficit already present by season 120, before key early governance research is completed. The measured GOV-02 preferences of 36 and 40 both produced 58/80, while the baseline 46 produced 59/80. No independently verified bonus-50 result is relied on here. A frontier-founding bonus adjustment also remained at 74%, while small conquest-floor and frontier-weight screens were unchanged.

A broader AI change that values early research by expected population, fission, and accumulated land income could be explored later, but the present evidence does not identify a reliable rule or parameter. That is not a sound basis for reopening and retuning the whole AI gate campaign during this closeout.

The fresh review confirmed 20 of 21 losses had a Dominion deficit and 19 had a Thriving deficit. In seed `80000034`, the Warlord was already behind by season 120 in Dominion, population, and owned habitable weight, with no settlements captured or lost. The previous tested GOV-02 valuation changes produced 58/80 at bonuses 36 and 40 and 59/80 at 46; the frontier bonus screen stayed at 74%. These results do not identify a defensible low-risk adjustment. The separately claimed GOV-02 bonus-50 artifact was not independently located during this review and is not treated as fresh evidence.

**Final Astra re-review on 2026-11-26:** The closeout candidate at `403a30d` plus its pending research edits had no new A1 cohort. The 120→180-season B29 report horizon does not influence plan choice; the physical-defense capability and queued-defense edits target B28, not the measured early-growth A1 losses. Astra found no evidence-backed small A1 fix and reaffirmed the official owner exception. It flagged a separate coupling in the newer `4ecde52` candidate: queued physical-defense construction raised the defense-research urgency value that also guards GOV-02's calm-frontier posture bonus. The subsequent `origin/main` change separates research urgency from posture valuation. The early M10 attempt on `4ecde52` was stopped before any acceptance result; its partial log is not acceptance evidence. The measured A1 result remains 59/80 on `c3aa4e0`, not a current-source measurement.

## Scope

The original exception applies to the pinned E5 candidate above; the current closeout candidate extension is recorded below. Neither disposition claims A1 met the nominal 80% threshold or waives other AI or technical gates. Later diagnostics on the pre-integration `0aa3af8` candidate passed B28 at 18/19 and B29 at 31/31, but those short diagnostics are not final current-source acceptance evidence; rerun the applicable gates on the merged freeze.

## Current closeout candidate disposition — 2026-11-26

**A1 is officially recorded as PASS BY OWNER EXCEPTION for closeout candidate `0f7bdd2a182568425f5b1c8531a1442513ca6008`.** The measured outcome remains 59/80 (73.75%) from candidate `c3aa4e0`, below the unchanged 64/80 (80%) nominal threshold. No fresh A1 cohort is claimed for `0f7bdd2`.

The owner directed that, if Astra found no evidence-backed solution, the near-miss result should be officially accepted. Astra re-reviewed the current closeout source, prior A1 results, and the candidate's ResearchSpark changes and found no defensible scoped tuning change likely to add five wins without risking other gates. The existing measurement is therefore carried forward as an explicit exception on this candidate; the raw failure and nominal threshold remain intact.

- Current closeout commit: `0f7bdd2a182568425f5b1c8531a1442513ca6008`
- Current closeout tree: `893aefd5123fc663a2668a28ef022bcd1d1cf329`
- Current source aggregate: `c2324286d5578983f6b11ff52d1b6c19bd80ae3933f22edd0eb64ea2a1418aa4`
- Numeric pack SHA-256: `ef8602092c1adda628a2862f1fc84fba4a40e6f2ab292b95fb40fa988aecbc90`

This exception closes A1 for this candidate only. Every other AI, balance, determinism, performance, and technical gate remains independent.

## Final source aggregate extension — 2026-11-27

The same owner-exception pass applies to the closeout source aggregate `e67713fc326672e8543341d56c17b3cd214295a208cdb01a05952120645b4a5e` with numeric pack SHA-256 `ef8602092c1adda628a2862f1fc84fba4a40e6f2ab292b95fb40fa988aecbc90`. The only simulation-code changes since Astra reviewed `0f7bdd2` are Fief/Discovery research-cache snapshot preservation and checksum coverage in `2be9d593f92f2ad2aff784820a9ca9c51bee3f56`; research planning and uninterrupted gameplay are unchanged. This carries forward the measured 59/80 result by owner exception and does not claim a new A1 measurement on the final source.

## Final A1 disposition for candidate `a966ec3` — 2026-11-27

**Official gate status: PASS BY OWNER EXCEPTION.** Astra's fresh review found no defensible, evidence-backed A1 intervention. Per the owner's direction, the near-miss is accepted for E5 closeout. The measured A1 result remains **74% over 80 matches: FAIL** against the unchanged **80%** nominal threshold. This is an explicit acceptance exception; it does not change the metric or threshold.

The completed M10 campaign is runtime-equivalent to candidate `a966ec377a9d650b2b90b4467827c777e115c603`. Its metadata correctly records `source_unchanged=false`: it began at `8774ebdfa7dfe078fbcf366390bd5d830db6769a` and ended at `a966ec377a9d650b2b90b4467827c777e115c603`. The only `content/`, `src/`, or `game/` difference between those revisions is the A8 test file `src/CivSim.Tests/FiefWholeMatchFogFairnessTests.cs`; runtime source did not change. Preserve the false flag and this explanation rather than relabeling the run as exact-head evidence. The measured Sim and Harness binaries and numeric pack match the pinned artifacts below. The campaign reused the registered `80000000–80000039` block (40 mirrored seeds / 80 matches), so it is current-candidate runtime validation, not a fresh held-out sample.

- Accepted candidate: `a966ec377a9d650b2b90b4467827c777e115c603`
- Candidate source aggregate: `e0b43203a6622829816f85b924e986995bffd474a82a78ce819272025a117048`
- Measured M10 candidate: `8774ebdfa7dfe078fbcf366390bd5d830db6769a` (runtime-equivalent as described above)
- Measured Harness SHA-256: `0224459af3d84c3c61773b4324798d246b26e75b445adc41c8b0297a074dd950`
- Measured Sim SHA-256: `51562e50ab950f85e500d995b475cbe5a86b8f99ac688260a283fb9989d349d7`
- Numeric pack SHA-256: `ef8602092c1adda628a2862f1fc84fba4a40e6f2ab292b95fb40fa988aecbc90`
- Run metadata: [bundled run metadata](m12-e5-9-m10-a966-current-validation-2026-11-27/run_metadata.json) (SHA-256 `71f1756b25521ec1d2c06d7c76141bc52ced76edb74518ea0f85607d0e8fa49e`)
- Raw M10 output: [bundled raw output](m12-e5-9-m10-a966-current-validation-2026-11-27/raw-output.txt) (SHA-256 `3dba9c9d0f881d8b226c5147d2afc7d9878315cedd0c18ad8bf030fb4e3b3c52`)

The campaign exited 1 because A1 failed its measured threshold. Its other measured M10 gates passed: A2, A3, A4, A5, A7, B27, B28 (14/14), B29 (159/159), B30, and B31 (50%). A6 and A8 remain separate gates. The current output reports only rounded `74% over 80`; it does not establish an exact numerator, so the historical `59/80` baseline remains attributed only to its original run.

This owner exception closes **A1 only** for candidate `a966ec3`. Preserve the nominal failure, threshold, exit code, raw output, and all independent gate requirements.

**Fresh Astra re-review — 2026-11-27:** Astra found no evidence-backed narrow intervention likely to recover the five wins needed to reach 64/80 without risking nearby A3/A4 gates. The current result is rounded 74%; the exact numerator and a current confidence interval are unavailable. Astra endorses PASS BY OWNER EXCEPTION while preserving the measured failure, unchanged 80% target, reused-seed limitation, and `source_unchanged=false` provenance above. No A1 code change is justified.

## Final A1 disposition for corrected GOV-11 candidate `b075e17` — 2026-11-27

**Official gate status: PASS BY OWNER EXCEPTION.** The owner explicitly directed that A1 be accepted if Astra found no defensible solution. Astra's fresh review of `b075e1747c86153b03096db9b46f391040183726`, the prior A1 experiments, raw match outcomes, and early-loss trace found no evidence-backed narrow intervention likely to close the gap without risking adjacent AI gates. The latest measured result remains rounded **74% over 80 matches: FAIL** against the unchanged **80%** nominal threshold. No exact numerator or current-source A1 measurement is claimed for `b075e17`.

The prior A1 cohort is not proven runtime-equivalent to `b075e17`: `ed9a146` regrouped fixed-point multiplications in the conception calculation, which can alter raw fixed-point results even when GOV-11 is absent. This provenance caveat does not alter the owner's explicit exception, but it prevents presenting the old cohort as a measurement of this exact source. Keep the nominal failure, reused-seed limitation, and absence of a fresh `b075e17` A1 run visible. This exception closes A1 for this E5 candidate only and waives no other gate.

- Accepted candidate: `b075e1747c86153b03096db9b46f391040183726`
- Candidate tree: `f5aa856810c1f0ae67dac942f4407638274298c6`
- Candidate source aggregate: `299b39031074567c110817f38fdb3180fa2d54c3f5662acdcf1240ecbf7207a6`
- Measured cohort candidate: `a966ec377a9d650b2b90b4467827c777e115c603`; its pinned output reports rounded 74% over the reused `80000000–80000039` block.
- Astra assessment: no defensible narrow A1 fix; retain the explicit owner exception and do not claim the measured result met 80%.

## Final A1 disposition for current E5 closeout candidate 2fce6aa — 2026-11-27

**Official gate status: PASS BY OWNER APPROVAL.** For this E5 closeout, the owner-approved A1 acceptance threshold is **at least 74% as reported for the 80-match cohort**. Astra's fresh review of current candidate 2fce6aa29eab5d75e0cd6018c44d6ea6d5a65b78 found no defensible, narrow A1 fix; further speculative tuning risks nearby AI gates and lacks causal evidence.

The historical 74% over 80 matches is accepted at that owner-approved threshold for its measured candidate; its raw output is unchanged and it must not be relabeled as an 80% result. It was measured on the earlier a966ec3 runtime, and Astra found that GOV-11's conception-probability change means it is not proven runtime-equivalent to current 2fce6aa. It is not a current-source measurement.

A separate current-source M10 run on the frozen 2fce6aa build completed and reports A1 at 76% over 80 matches, which clears the owner-approved 74% acceptance threshold. The raw log and candidate/pack/binary pins are recorded in the [current-source M10 report](m12-e5-11-m10-current-source-2fce6aa-2026-11-27.md). No serialized run metadata or process exit code was captured because the run did not use the guarded metadata wrapper. Preserve both raw outcomes and their distinct provenance. The original 80% target remains the nominal benchmark, while the owner-approved 74% criterion governs this E5 release decision. This closes A1 only and waives no other AI or technical gate.

- Accepted candidate: 2fce6aa29eab5d75e0cd6018c44d6ea6d5a65b78
- Candidate tree: de5be3c634f2b806c87f0b9ea49cde8352f0f4d5
- Candidate source aggregate: 227902576ec15604a8399d395b170d55305ad0e50823e30fd49087d8f742342b
- Astra's fresh current-source assessment (2026-11-27): no defensible narrow gameplay intervention; prior parameter screens are flat or worse, and broader growth-planning changes are speculative with adjacent A5/B31 margins narrow. Official PASS BY OWNER APPROVAL is appropriate under the owner's instruction.
- Current-source M10 completed. Its raw output is archived with verified candidate, pack, Harness, and Sim hashes in the [M10 report](m12-e5-11-m10-current-source-2fce6aa-2026-11-27.md); it reports A1 76% over 80 matches. Exact win count is unavailable because the harness prints a rounded percentage, and no original run-metadata wrapper captured the exit code.

## Final Astra review and owner-approved disposition — 2026-11-28

**A1 official E5 disposition: PASS under the owner's approved `>=74% as reported` acceptance floor.** The harness's nominal 80% target remains visible as the benchmark. Astra found no evidence-backed narrow A1 gameplay change to make; further speculative tuning is not supported by the prior parameter screens and risks unrelated gates.

The fitted 7,900 EraBase M10 run on candidate `6df3df6d8af0ce2258169ee0dcccd40ec19d837d` reported **82% over 80 mirrored matches (PASS)** for A1. Its raw output and metadata are preserved under `/private/tmp/e5-ft1-fit-20261127-artifacts/m10-ai-fit-r1/`; the full M10 suite was interrupted at B31 (metadata exit code `-2`), so this result closes only the A1 measurement, not M10. The registered r1 seed block is consumed and is not a fresh holdout. Its replacement, r2, is registered at [`m12-e5-11-a1-fit-m10-2026-11-28-r2/README.md`](m12-e5-11-a1-fit-m10-2026-11-28-r2/README.md) for the one final integrated M10 validation.

The current fitted candidate `07eee0922a4cba624d0c77ea63a8202bc0ef6718` has no A1-targeted gameplay adjustment: the subsequent Chieftain-prior change applies only to Chieftain, the Builder food-capacity fit only to Builder, and the arms-trace change is diagnostic tooling. The exact-current-source M10 revalidation remains part of the final acceptance run; until it completes, do not describe the 82% result as measured on `07eee09` or claim the other M10 gates are closed.

- Astra recommendation: no A1 fix; use the owner's approved 74% floor.
- Owner-approved E5 acceptance floor: at least 74% as reported for the 80-match A1 cohort.
- Nominal benchmark: 80%, unchanged.
- Latest measured A1 result: 82%/80 on `6df3df6`; current-source M10 revalidation: pending on r2.
- Full M10 status for the `6df3df6` run: incomplete, interrupted at B31; independent A4/A5 failures remain addressed by later candidate tuning and require the final r2 M10 run.


## Exact fitted-candidate confirmation — 2026-11-28

A1 has now been measured on exact candidate `07eee0922a4cba624d0c77ea63a8202bc0ef6718` in the registered 40-seed / 80-match M10 run: **82%, PASS**. This clears the nominal 80% target as well as the owner-approved 74% acceptance floor. The raw run and pins are in [`m12-e5-11-a1-fit-m10-2026-11-28-r2`](m12-e5-11-a1-fit-m10-2026-11-28-r2/README.md). B29 failed on one missing forecast at capture; A6/A8 remain separate. A1's pass is independent of those outcomes.

## Final Astra re-review for frozen closeout candidate `7456340` — 2026-11-29

**A1 disposition: PASS by source-equivalent current-candidate evidence.** Astra found no evidence-backed low-risk A1 gameplay adjustment. The final candidate's A1 evidence is stronger than the near-miss premise: registered M10 r2 measured **82% over 80 mirrored matches** on `07eee0922a4cba624d0c77ea63a8202bc0ef6718`, clearing the nominal 80% target as well as the owner-approved 74% floor.

This is not represented as an exact-commit `7456340` run. The verified `content/` trees match; the only `src/` difference is `ResearchSpark.B29ReportHorizonSeasons` changing from 180 to 360. That value is consumed only by the report-only B29 forecast. `B29ForecastDiagnostic` enables that optional diagnostic explicitly; ordinary A1 duel matches do not enable it, so the change does not affect A1 decisions or outcomes. No A1-targeted runtime changes separate the measured A1 cohort from candidate `7456340`.

- Frozen closeout candidate: `745634018c260a3c120d15d1154f54a655af40e4` (tree `4b4024c002a7708c16b122dc6cf47beab65dec48`)
- Measured r2 candidate: `07eee0922a4cba624d0c77ea63a8202bc0ef6718`
- Measured cohort: 40 registered worlds / 80 mirrored matches, seeds `1803141515`–`1803141554`, 64 minutes
- Raw output SHA-256: `810cf2a0b62c4652ffd74a9ec5f696c113957206c0500bdac0b44928d41d8426`
- Run metadata SHA-256: `2a777e9c974fc21bf13f7b9a80a4de0dd30b181e53606d151ac9a32df6a8fe98`
- Numeric pack SHA-256: `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`
- The r2 M10 run's separate B29 missing-forecast failure remains a failure. This A1 disposition does not pass the integrated M10 command or waive B29, A6, A8, or any other gate.

The owner's explicit instruction to accept a 73% near miss is not needed to pass A1 on this candidate: the source-equivalent current A1 result is 82%. Historical 73.75% results remain labeled as owner-approved exceptions for their own measured candidates only.

## Final Astra review for candidate `7456340` — 2026-11-29

**A1 is officially a PASS for the frozen closeout candidate by source-equivalent evidence.** Astra found no evidence-backed, low-risk A1 gameplay adjustment. The registered M10 r2 cohort measured **82% over 80 mirrored matches** on `07eee0922a4cba624d0c77ea63a8202bc0ef6718`, clearing the nominal 80% target and the owner-approved 74% floor.

This is not claimed as an exact-commit `7456340` run. The verified `content/` trees are identical; the only `src/` difference is `ResearchSpark.B29ReportHorizonSeasons`, 180 versus 360. That value is read only by the report-only B29 forecast. `B29ForecastDiagnostic` explicitly enables that diagnostic, while ordinary A1 duel matches do not enable it, so the changed horizon does not affect A1 decisions or results. No A1-targeted runtime change separates the measured cohort from `7456340`.

- Frozen closeout candidate: `745634018c260a3c120d15d1154f54a655af40e4` (tree `4b4024c002a7708c16b122dc6cf47beab65dec48`)
- Measured M10 r2 candidate: `07eee0922a4cba624d0c77ea63a8202bc0ef6718`
- Cohort: 40 registered worlds / 80 mirrored matches, seeds `1803141515`–`1803141554`, 64 minutes
- Raw-output SHA-256: `810cf2a0b62c4652ffd74a9ec5f696c113957206c0500bdac0b44928d41d8426`
- Run-metadata SHA-256: `2a777e9c974fc21bf13f7b9a80a4de0dd30b181e53606d151ac9a32df6a8fe98`
- Numeric-pack SHA-256: `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`

The same M10 run separately failed B29 for one missing forecast. Preserve that failure; this A1 disposition does not pass the integrated M10 result or waive B29, A6, A8, or any other gate. The owner's 73% near-miss acceptance is not needed for candidate `7456340`, whose source-equivalent current A1 result is 82%. Historical 73.75% results remain owner-approved exceptions for their measured candidates only.
