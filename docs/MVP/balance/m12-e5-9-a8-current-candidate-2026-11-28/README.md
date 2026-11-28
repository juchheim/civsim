# WP-E5-9 A8 whole-match hidden-information fairness (2026-11-28)

**Status: pass.** The corrected whole-match fairness test ran eight fresh, preregistered 64-minute seeds against the frozen current candidate. Its validator reports 2,303 invariant rows, zero hidden-information composite failures, zero strict failures, zero null failures, and zero visible-control misses. The paired whole-match test passed, and the runner found no source, pack, binary, manifest, or tool-pin changes during execution.

The guarded runner was `run_fief_a8_acceptance.py`; the source/test assembly was rebuilt twice before execution and reproduced identical hashes. The run itself took 486.767 seconds. Full row data, summary, seed manifest digest, pins, build and test logs, metadata, and validation output are preserved alongside this note.

## Frozen inputs

- Candidate HEAD: `f6dddba647e2490fa15dab868f7c86c3de0202f5`
- Candidate tree: `2cfb67a922146d1375eb7dd3e9ce09cbd520f7f8`
- `content/src/game` aggregate SHA-256: `571a4581ab02c190dd28884ba8d3f6e3bd34df2357fd03fe40ebc6f30392cfb6`
- Numeric pack SHA-256: `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`
- Release test assembly SHA-256: `0d428f57a8b2f1d7bfb5db6eeb4920ee7fa29db177c692465c9d42af539e2e75`
- Release Harness SHA-256: `8cfb08a360970843044cd9c615e309b357a2b39948bdee90fcf4abff046f625a`
- Adjacent Sim SHA-256: `c29466ee8929d9958f86923c83d53103ab0842b4df3b698c91a60402fcfa9c28`
- Seed manifest SHA-256: `7a96a5f86d318099252d85b44181ffcebfc46a1ea86892f074f627bd6d26b1f9`
- A8 runner SHA-256: `9315432889dba189cbe162848011ae7be8c5521d7f964419dd3c2ed08d462bdc`
- Result validator SHA-256: `cc3204ed9de950f17a49c2824883f08acf8b73131ff0f222c1413698c06f52e6`
- Source hash helper SHA-256: `7cb7fa0d6a47885364d6f968fc07f1431cff85957148beace52650520f49c916`

The run compared eight disjoint seeds against both previously recorded A8 seed blocks. “Pass” is scoped to this frozen candidate and the registered coverage scenarios; it is not a universal proof of fairness for every possible game state.
