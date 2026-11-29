# F-T3 fresh current-candidate closeout — 2026-11-29

**Result: PASS for the registered 50-seed closeout cohort.** The first 40-seed fresh cohort had 35 eligible passing pairs and five pairs censored by the preregistered fuel-demand minimum. A pre-registered, unfiltered 10-seed extension produced ten more eligible passing pairs. Across the combined cohort there are **45 valid passing matched pairs, five censored pairs, zero failures, zero run errors, and zero pin drift**. Censored pairs are retained and excluded; none are imputed or called passes. This exceeds the preregistered minimum of 40 valid pairs.

## Frozen rule and candidate

- Candidate HEAD: `745634018c260a3c120d15d1154f54a655af40e4` (tree `4b4024c002a7708c16b122dc6cf47beab65dec48`).
- F-T3 harness/Sim/pack hashes: `6460e1bccdc25caf8fe790f4a8cfcffa7dc0858b7529f7058eab61ba983e9182`, `7963c29269e759e17d8c6f1e989644955ac1302bdd26b3de18429e4ff0c316de`, and `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`.
- The acceptance rule remains unchanged: every mature rolling 12-season treatment window must have metal-chain/civilian work share `<=15%`; the fuel shortfall limit remains `<=5%`; fewer than 12 charcoal-demand seasons is censored; furnace-attributed clearing and material-balance residuals remain disallowed.
- Completion rule registered before extension execution: at least 40 valid matched pairs, with all censored rows retained and every eligible pair passing all unchanged gates. The exact registration and ten-seed manifest are in [`registration.json`](registration.json) and [`manifest.json`](manifest.json).

## Results

- Original fresh cohort: 35/40 eligible pass; 5 censored; no failures, run errors, or pin drift. Manifest SHA-256: `0b6dfd0bd7baba49f4507344588554ef8c624f4dd59f4f9b786295a8e5dea8eb`. Analysis SHA-256: `9076aab39b78bf01257b102297aa32001df1416ba179af23cc6bf62d9fd0362d`.
- Unscreened extension: 10/10 pass; zero censored; no failures, run errors, or pin drift. Manifest SHA-256: `7da27e15b75eae61196bf96445935d9d5205c227ac64c77dd85036c097acea2e`. Extension runner SHA-256: `f03e463cbff866d38dd2a2b9ffcdd366d18a41b3a47636a51cf4176fcabccff3`. Analysis SHA-256: `48c88e61a61b7bf0cdbcd2522155aa367db9e59861eed75f37c00b089c5e3886`.
- Combined: **45 eligible passing pairs / 50 attempted**; **5 censored**; **0 failed pairs**.
- Highest measured work share among eligible treatment windows: **10.92%**, seed `37462023`, seasons `3–14`. All eligible windows are at or below 15%.
- All eligible pairs pass the fuel shortfall limit. Furnace-attributed forest clear crossings are zero, and treatment/control wood-balance residuals reconcile to zero.
- The original censored seeds are `37055710`, `37082255`, `37321176`, `37644193`, and `37973676`. The ten extension seeds were sampled before execution from the separate 38,000,000–38,999,999 frame without geography, exposure, progress, or outcome screening; exact-token audit found no collision in 1,081 scanned evidence files.

The extension is a closeout sample, not a gameplay change. The candidate source, thresholds, fixture, fuel minimum, and analysis rules were not modified. The `evidence/` directory preserves every raw arm log, manifest, registration, and analysis file from both cohorts.
