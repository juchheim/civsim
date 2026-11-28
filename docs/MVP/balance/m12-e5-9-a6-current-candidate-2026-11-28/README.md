# WP-E5-9 A6 exploit validation (2026-11-28)

**Status: pass for the searched policy set.** The current candidate was screened over 10,009 distinct exploit policies at a one-minute horizon. All 16 finalists were then validated at 64 minutes over three fresh mirrored seed pairs apiece. The highest observed finalist win rate was 33.33%, below the 55% acceptance ceiling. This result applies to the frozen search space and finalists, not to every possible policy.

## Frozen inputs

- Candidate HEAD: `f6dddba647e2490fa15dab868f7c86c3de0202f5`
- Candidate tree: `2cfb67a922146d1375eb7dd3e9ce09cbd520f7f8`
- `content/src/game` aggregate SHA-256: `571a4581ab02c190dd28884ba8d3f6e3bd34df2357fd03fe40ebc6f30392cfb6`
- Numeric pack SHA-256: `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`
- Release Harness SHA-256: `be17d2cb342f072096f90500dcd4e06b3fca9c755e076acdb626e26dba4768f3`
- Adjacent Sim SHA-256: `c4e6b1d63a109d1ce29432e43e7bee0458f22db4518a5e56e9a45d56d1c0f249`
- Screen seed: `2811289902`; validation seeds: `2811289903`–`2811289905`; general search seed: `2811289901`.
- Raw screen/search log SHA-256: `9faf42a1cba907e7b30435242324b6405f3b3f1b7fbcadc83756e833b602c3b3`
- Finalist validation SHA-256: `0be60421d6a749ffeb60d7142cee54ced4fdeceb0b9302221f419ac3f88634f2`

The full raw output and finalist-by-finalist mirrored scores are preserved in `raw-search.log` and `finalist-validation.txt`.
