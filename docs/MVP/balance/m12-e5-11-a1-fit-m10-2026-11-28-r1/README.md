# Fitted-candidate M10 validation seeds — 2026-11-28 r1 (consumed)

This 40-world / 80-mirrored-match block was originally registered for fitted EraBase validation, but it was consumed on 2026-11-27 by candidate `6df3df6d8af0ce2258169ee0dcccd40ec19d837d`. Do not treat it as fresh or held-out evidence for the final candidate.

The completed A1–A5/A7 portion reported A1 **82%/80 PASS**, A2 grower 72%, builder 79%, wanderer 84%, A3 survival 100% and win 70%, A4 **45% FAIL**, and A5 Builder **31.9% FAIL**. The full campaign was interrupted at B31; metadata records exit code `-2`, so this is not a completed M10 acceptance result. Preserved evidence is bundled here: [raw output](raw-output.txt) (SHA-256 `0907c7b3ea24533f36ebc92f8f4fb79219f01ed824fafdef5b81b52c947169ed`) and [run metadata](run_metadata.json) (SHA-256 `adff99b5f0709f3e38df460556698d8e13199ad2b65dd4f60fa51a1b97c44cce`). Candidate `6df3df6d8af0ce2258169ee0dcccd40ec19d837d`; source aggregate `18e5b907d2ff71f00df32850fa19a11ad6c63cd99d178f948378b5e214af455e`; numeric pack SHA-256 `9f39b624e8dd382662c1c51ccf56db6919cf20274a054984aa4c4a13dc1e8b85`.

The block was also not used by the earlier `2fce6aa` 6,400-cost M10 run. It is superseded for final validation by the fresh r2 block in [`../m12-e5-11-a1-fit-m10-2026-11-28-r2/README.md`](../m12-e5-11-a1-fit-m10-2026-11-28-r2/README.md).

The correct harness entry point is `ai --check-m10`, not `politics --check-m10`. The latter runs a different suite. The r2 preregistration contains the exact command shape.
