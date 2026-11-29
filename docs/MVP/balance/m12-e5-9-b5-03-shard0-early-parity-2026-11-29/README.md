# B5-03 early cross-host shard comparison — 2026-11-29

This is an early diagnostic from the exact-candidate B5-03 cohorts, not the full 1,000-seed acceptance result. Mac shard 0 and Windows shard 0 each completed seeds `40,000,000–40,000,009` on candidate `7456340`, with the frozen source aggregate and numeric pack.

Both shard manifests report ten successful matches, 1,560 per-tick checksums and 105 checkpoint restore/resume checks per seed. All replay verifications exited successfully. Using the shared `compare_replay_indexes.compare` comparison on the exact shard seed list, the two indexes have **zero differences across all per-tick checksums**.

The platform-specific run metadata and replay indexes are preserved here with their raw SHA-256 values in [`summary.json`](summary.json). Mac files are stored as JSON; Windows files are gzip-compressed to preserve the original CRLF bytes without Git line-ending conversion. Decompress each Windows `.json.gz` file and verify it against the recorded raw hash before analysis. The formal B5-03 gate remains open until all 1,000 seeds on each host are present, the registered full-manifest merger validates them, and the complete cross-host index comparison passes.
