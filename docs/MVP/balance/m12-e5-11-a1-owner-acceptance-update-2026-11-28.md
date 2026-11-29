# A1 owner acceptance update — 2026-11-28

## Decision

After Astra's fresh review found no evidence-backed A1 gameplay fix, the owner explicitly accepted an A1 result reported as **at least 74%** as passing for the E5 release. The report displays whole-number win percentages: the historical result of 59/80 = 73.75% rounds to 74% and is accepted under this owner instruction. This supersedes the earlier 73% wording in this update and matches the owner-approved 74% floor recorded in [the original Astra disposition](m12-e5-11-a1-astra-review-2026-11-28.md) and [the near-miss record](m12-e5-11-a1-owner-accepted-near-miss-2026-11-26.md).

The harness's nominal **80%** threshold is unchanged. Raw outcomes and nominal gate classifications remain as recorded; this is an owner-approved E5 acceptance criterion, not a statistical reclassification or a change to the harness. Apply the approved floor to the report's rounded whole-number percentage.

## Current E5 candidate disposition

**A1: PASS** on closeout candidate `745634018c260a3c120d15d1154f54a655af40e4`.

A fresh, pinned M10 cohort on `07eee0922a4cba624d0c77ea63a8202bc0ef6718` reported **82% over 80 mirrored matches — PASS**. The current closeout candidate's only `src/content/game` difference from that measured candidate is the B29 diagnostic forecast horizon, which is disabled in the ordinary A1 Warlord-versus-Council cohort. Astra reviewed the current closeout candidate and found no A1-relevant change or evidence-backed fix. The 82% result therefore supports A1 on this candidate and passes both the nominal 80% target and the owner's 74% acceptance floor. This is carried-forward gameplay-equivalent evidence, not a newly executed exact-HEAD A1 run.

The measured run is recorded in [the r2 M10 validation report](m12-e5-11-a1-fit-m10-2026-11-28-r2/README.md), with raw-output SHA-256 `810cf2a0b62c4652ffd74a9ec5f696c113957206c0500bdac0b44928d41d8426` and metadata SHA-256 `2a777e9c974fc21bf13f7b9a80a4de0dd30b181e53606d151ac9a32df6a8fe98`.

The historical `c3aa4e063244748ffb1f951050ded4003ce8262a` result remains **59/80 = 73.75%**, displayed as **74%** and classified by the harness as a nominal failure against 80%. Its recorded E5 owner-approved pass is valid under the owner's rounded-74% acceptance. Do not change the historical raw output or label it a nominal pass.

## Scope

This closes A1 only. A1 approval does not close any other M10, WP-E5, Windows parity, performance, balance, or human-study gate. The eight-participant comprehension study remains human testing.
