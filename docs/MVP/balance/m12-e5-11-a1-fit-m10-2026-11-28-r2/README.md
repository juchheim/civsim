# Fitted-candidate M10 final validation seeds — 2026-11-28 r2

This fresh block is reserved for one final M10 validation on the frozen 7,900 EraBase candidate after balance tuning. It replaces r1 for final acceptance because r1 was already consumed by a pre-tuning candidate run.

- Seeds: `1803141515`–`1803141554`, 40 worlds / 80 mirrored matches.
- M10 horizon: 64 simulated minutes.
- Manifest: [`seeds.txt`](seeds.txt), SHA-256 `0b57b6b3ebef4fecdab634a7c3681d104cb379f69fd6d8becbd0a2890be4a7af`.
- Collision audit: [`seed-collision-audit.json`](seed-collision-audit.json); exact numeric tokens scanned before selection across `/private/tmp` and the active workspace. No collision was found.
- Acceptance interpretation: A1 passes this E5 release at a harness-reported share of at least the owner-approved 74%. Preserve the reported A1 rate and the original nominal 80% target. All other M10 gates remain independent and unchanged.

Run once after the final candidate freeze, using the pinned Release Harness and numeric E5 pack:

```sh
dotnet <pinned-Harness.dll> ai \
  --pack <pinned-numeric-e5.pack> \
  --mode fief \
  --check-m10 \
  --seeds 40 \
  --first-seed 1803141515 \
  --minutes 64
```

Preserve exact command, raw output, terminal exit code, start/end times, source/pack/binary pins, and before/after provenance. This is a new block disjoint from r1 and the 2fce6aa M10 run.


## Completed exact-candidate run — 2026-11-28

Candidate `07eee0922a4cba624d0c77ea63a8202bc0ef6718`; source aggregate `e9a5eccac91ce0b75afcf459932c14f575338917715d2fe77408b51b7e2b1823`; numeric pack SHA-256 `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`; Release Harness SHA-256 `ff4574639bbdb2918963bb06b40a039f93dea4146adc66e9fb5a067b267ff464`; Sim SHA-256 `f53d0acc86d01bf188e3a24dd68d6ad11f4659b646466f9e197a833e871c1f58`. The run started `2026-11-28T12:55:34Z`, finished `2026-11-28T15:30:49Z`, and exited 1.

- **A1: 82% over 80 mirrored matches — PASS.** This exceeds both the original 80% target and the owner's approved 74% floor.
- A2 Grower 79%, Builder 89%, Wanderer 80%; A3 survival 100% and win 74%; A4 29%; all A5 archetypes below 30%; all A7 checks — **PASS**. The integrated AI core passed.
- **B29 — FAIL:** 154/154 scored forecasts were within 15% (median error 2.6%), but one sampled seat had no forecast at capture (155 seats sampled, 1 missing). No KEY-4 horizon censoring. Preserve this as a failure.
- **B31: 45% over 80 matches — PASS.** B27, B28, and B30 measurable checks also passed.
- The command reports the M10 measurable gates as FAIL because of B29 and says full B26–B30 remains INCOMPLETE. A6 exploit search and A8 fog-fairness remain separate gates; this run does not close them.

Raw output: [`raw-output.txt`](raw-output.txt), SHA-256 `810cf2a0b62c4652ffd74a9ec5f696c113957206c0500bdac0b44928d41d8426`. Run metadata: [`run_metadata.json`](run_metadata.json), SHA-256 `2a777e9c974fc21bf13f7b9a80a4de0dd30b181e53606d151ac9a32df6a8fe98`.


## Release integration and strict validation — 2026-11-28

The full Release test suite passed **1,725/1,725** after refreshing `tests/golden/content-pack.txt` to match the current numeric E5 pack. This was the only mismatch in the initial run: two golden assertions compared the same current 427,161-byte pack against an older 427,132-byte golden. The refreshed golden records SHA-256 `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`; the test suite then passed without failures. The full output is [`release-test-r2.log`](release-test-r2.log), SHA-256 `635451b65a119363d584bf53e16358664c3486be79fe5104c50f79caf695be48`; metadata is [`release-test-r2-metadata.json`](release-test-r2-metadata.json).

Strict content validation also passed: **509 projects + 10 keystones, 0 errors, 0 warnings** (156 draft and 363 numeric rows). See [`strict-validation.log`](strict-validation.log), SHA-256 `17af56d8919fea222cc1e1db2672f7b82e8e23cca50944cbfd5c44ba3d7293d6`, and [`strict-validation-metadata.json`](strict-validation-metadata.json).
