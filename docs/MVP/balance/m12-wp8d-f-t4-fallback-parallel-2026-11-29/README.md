# F-T4 fallback execution repartition — 2026-11-29

This is an execution-only repartition of the eight fixed-order fallback seeds already registered in the F-T4 coverage extension. The seed and focus-seat list, both arms, 180-minute horizon, frozen numeric tolerances, and no-imputation rule are unchanged.

Two fallback pairs (`52281266`, `52394570`) completed in the original shard and are reused from its pinned output. The other six pairs are listed in `seeds-focus.tsv` and run with four workers. The original shard had just started the `agr11` arm for seed `52483324` when this continuation was registered; that partial arm is excluded and both arms for `52483324` are rerun here. Completed records from the previous shard remain eligible only when the runner metadata and per-arm raw hashes verify.

No seed was selected or dropped based on geography, outcome, or horizon coverage. The only excluded rows are duplicate original seeds already represented in the first 72-pair analysis and the explicitly interrupted partial arm.

Preregistration: `registration.json` (manifest SHA-256 `42c3b438c69334a9275ad2932eeb47e1594302c8936c27e3ad3916d102f27481`; launcher SHA-256 `eb40cba5557ec1cd10b29cf33cd7b013b72cc9fd92c1c3dbb10ca627905d243b`).
