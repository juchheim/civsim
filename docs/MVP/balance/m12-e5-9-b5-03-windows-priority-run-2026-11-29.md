# B5-03 Windows-priority cohort registration — 2026-11-29

This workflow runs the registered B5-03 Windows x64 cohort independently so Windows shards can start while the original macOS-first matrix completes. It uses the already-frozen `b5-03-frozen-inputs` artifact from source run `46171244129` and the exact candidate HEAD `745634018c260a3c120d15d1154f54a655af40e4`.

The seed manifest and protocol are unchanged: all 1,000 reviewed seeds, 130-minute natural Fief matches, replay verification, and checkpoint continuation at the existing cadence. The workflow only changes scheduling and artifact transport. It runs the same 100 ten-seed partitions on `windows-2025`, retaining artifacts under the standard `b5-03-windows-2025-{shard}` names so the streaming validator can combine them with macOS artifacts from the original run.

The original run remains active for macOS. After the Windows-priority shards and remaining macOS shards complete, validate all artifacts against the source freeze, merge the two host indexes, and compare every seed/tick checksum. No parity or determinism pass is claimed from this registration alone.
