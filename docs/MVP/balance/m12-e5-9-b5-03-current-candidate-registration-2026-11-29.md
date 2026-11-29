# B5-03 current-candidate cross-platform cohort registration — 2026-11-29

This registration starts the full B5-03 cohort against the exact closeout candidate `745634018c260a3c120d15d1154f54a655af40e4` (tree `4b4024c002a7708c16b122dc6cf47beab65dec48`). It uses the existing reviewed 1,000-seed manifest, SHA-256 `12f313f9878c568798b32e723f1aa1783b2dbb3039bfae60749f7a279d1d9895`, and the unchanged 130-minute natural-Fief replay/checkpoint protocol.

The exact candidate freeze job rebuilds Release binaries and the numeric pack, records all source/binary/tool pins, and fails closed if checkout or inputs differ. It then generates 200 matrix rows in alternating Windows/macOS order, 100 ten-seed shards per host. This lets both GitHub-hosted platforms begin from the same freeze instead of queueing the entire macOS set before Windows.

The earlier workflow run `46171244129` is not acceptance evidence for this candidate: its own freeze artifact records HEAD `0020cc1cd06f6a1b5779e06eda31ec343323a3a8`, not `7456340`. That run has been canceled and its shards will not be merged into this cohort. No determinism, checkpoint, or Windows parity pass is claimed until all 1,000 seeds have verified replays and checkpoints on both hosts and the per-tick checksum indexes compare exactly.
