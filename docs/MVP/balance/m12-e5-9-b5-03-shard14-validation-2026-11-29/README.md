# B5-03 Mac shard 14 supplementary validation

This is an early validation record for one completed shard in the exact-candidate B5-03 Mac cohort. It does not replace the full 1,000-seed determinism and Windows-parity acceptance run.

- Source run: `46248687616`; artifact: `b5-03-macos-15-14`.
- Candidate HEAD: `745634018c260a3c120d15d1154f54a655af40e4`; frozen source aggregate: `311630afbf6552319d27835d7a2feec145f842c780e5869fdfa0e70920d4d0b8`.
- Seeds `40000140–40000149`: 10/10 replay entries verified, each with 78,000 ticks and 1,560 per-tick checksums. The pinned streaming shard validator also verified the shard's checkpoint artifacts and metadata.
- Validator command: `python3 docs/MVP/balance/tools/b5_03_stream_validate_shard.py` with the exact frozen candidate, freeze artifact, and downloaded shard artifact.
- Summary SHA-256 (compressed): `864519f61d89dccf367280f31a5807ef7fa6718badd605942bd92e3843bac730`.

The complete streaming merge must independently validate every shard, aggregate all seeds for each platform, and compare the full per-tick indexes before B5-03 can pass.
