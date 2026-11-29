# F-T4 acceptance closeout — 2026-11-29

**Result: pass** against the frozen, population-weighted tolerances in [`m12-wp8d-f-t4-acceptance-tolerances-2026-11-28.md`](../m12-wp8d-f-t4-acceptance-tolerances-2026-11-28.md).

The treatment is AGR-11 and the control is the same natural-start world without AGR-11. Both arms use the same focus seat and frozen candidate. The assembled holdout has 88 distinct matched worlds: the original 80-world roster plus eight preregistered unfiltered coverage-extension seeds. Missing or censored observations are excluded, never imputed.

## Acceptance results

| Offset | Complete pairs | Population mean ratio | FoodCap mean ratio | Sustainable-capacity mean ratio | Decision |
|---|---:|---:|---:|---:|---|
| +12 seasons | 87 | 1.0197 | 1.0979 | 1.1038 | Pass: means, bootstrap lower bounds, and weighted P5–P95 bands meet the frozen rule |
| +240 seasons | 87 | 0.9984 | 0.9994 (reported) | 0.9983 | Pass: population and sustainable capacity remain within ±5%, including 95% bootstrap intervals |
| +320 seasons / match horizon | 79 | 1.0003 | 1.0042 (reported) | 1.0012 | Pass: population and sustainable capacity remain within ±5%, including 95% bootstrap intervals |

At +12, the capacity bootstrap 95% interval is 1.0992–1.1076 and its weighted P5–P95 band is 1.0705–1.1265. FoodCap's interval is 1.0934–1.1016 and its weighted P5–P95 band is 1.0697–1.1219. Population's mean is within the frozen 0.95–1.10 range.

At +240, the population interval is 0.9919–1.0049 and capacity interval is 0.9952–1.0015. At +320, they are 0.9928–1.0076 and 0.9979–1.0045. All 19 individual checks in `analysis.json` pass.

## Cohort and provenance

The 88-world set contains the 72 initially complete original-roster pairs, eight registered original-roster fallback pairs, and eight preregistered coverage-extension pairs. The two previously completed fallback worlds were retained; six more were completed in the registered parallel continuation. One interrupted partial treatment arm was excluded, and the entire matched pair was rerun. There are no duplicate included arms, no invalid runner rows, and no imputed values.

The 176 included arm records were checked against their raw-log byte counts and SHA-256 hashes, runner-metadata hashes, completion status, and frozen candidate provenance before accepting the aggregate. The source audit is in [`source-integrity.json`](source-integrity.json), and the exact 88-seat analysis input is in [`seats-88.tsv`](seats-88.tsv). The combined raw trace is intentionally retained outside this repository; its path, byte count, and SHA-256 are recorded in the source audit.

Frozen candidate pins:

- Commit: `745634018c260a3c120d15d1154f54a655af40e4`
- Source aggregate: `311630afbf6552319d27835d7a2feec145f842c780e5869fdfa0e70920d4d0b8`
- Numeric pack: `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`
- Harness: `6460e1bccdc25caf8fe790f4a8cfcffa7dc0858b7529f7058eab61ba983e9182`
- Simulation assembly: `7963c29269e759e17d8c6f1e989644955ac1302bdd26b3de18429e4ff0c316de`
- F-T4 runner: `b16be3327a297bd468539f2bbffd5bf9bcfb2713ab9caf64c1155557fcc1d31c`

Analysis uses the committed [`analyze_fief_ft4_acceptance.py`](../tools/analyze_fief_ft4_acceptance.py), the frozen tolerances, 10,000 paired-seed bootstrap draws, and seed `20261114`. The analysis JSON records all values and per-check decisions. This closes F-T4 for the frozen candidate; it does not promote catalog values or enable the Fief selector.
