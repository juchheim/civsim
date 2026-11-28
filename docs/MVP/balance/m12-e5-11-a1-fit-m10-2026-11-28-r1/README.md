# Fitted-candidate M10 validation seeds — 2026-11-28 r1

This preregistered block checks whether the 7,900 fitted E5 EraBase candidate retains the user-approved A1 floor and the other M10 outcomes. It is not reused from the 2fce6aa 6,400-cost M10 run.

- Seeds: `1761865513`–`1761865552`, 40 worlds / 80 mirrored matches.
- M10 horizon: 64 simulated minutes.
- Manifest: [`seeds.txt`](seeds.txt), SHA-256 `fafd033c67863bfd412c5337ad2b65fac403bf2fef89c5db2a64f37559d81382`.
- Collision audit: [`seed-collision-audit.json`](seed-collision-audit.json); scanned 21,561 small text/metadata files under `/private/tmp` and the active workspace, with no exact seed-token collision.
- Candidate: fitted 7,900 EraBase pack; run only after the candidate's committed freeze.
- Acceptance interpretation: A1 is passing for this E5 release if the harness-reported share is at least the owner-approved 74%; retain and report the raw nominal 80% result. All other M10 gates remain independent and unchanged.

Run the full `politics --check-m10` command with `--seed 1761865513 --seeds 40 --minutes 64`; preserve raw output, exit code, start/end times, source/pack/binary pins, and exact command.
