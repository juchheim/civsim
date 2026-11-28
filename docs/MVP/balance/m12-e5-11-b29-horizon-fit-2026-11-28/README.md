# B29 long-horizon forecast closeout — 2026-11-28

## Change

The B29-only report forecast horizon increased from 180 to 360 seasons. A forensic capture isolated the previous missing estimate to seed `1803141553`, civ 2: at KEY-3, the normal 72-season forecast and the 180-season report forecast both returned no KEY-4 ETA while 11/21 breadth projects and three direct prerequisites remained. Extending the report horizon produced an ETA for this seat.

This is a report-only rollout used by the B29 harness. It does not feed the planner, Spark's selected plan, or game state.

## Fresh acceptance

- Candidate source commit: `25908a8` (`Extend B29 long-horizon report forecast`)
- Command: `dotnet run --project src/CivSim.Harness -c Release -- ai --pack civsim.pack --check-b29 --seeds 8 --first-seed 1803141555 --minutes 64 --observation-minutes 100`
- Fresh seed block: `1803141555–1803141562`; 64-minute capture and 100-minute observation
- Result: **B29 PASS** — 31/31 forecasts within 15%, median relative error 2.8%, 31 seats sampled, zero missing forecasts, zero horizon-censored forecasts.
- Exit code: `0`
- Pack SHA-256: `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`
- `ResearchSpark.cs` SHA-256: `72c95e05d262f3f1e8d10654ad6973d0e10a6a7eb7dd445ce1c55467ca4630`
- Harness DLL SHA-256: `bf89dccc67067ecbc962463693b23fc7de8f7bdb32360f5aa087c1e9335489f9`
- Sim DLL SHA-256: `eb7c144c6f275525bb01bf6d11671ecd0e997b351b34213b9aaf78eab9c31422`
- Raw output SHA-256: `6d1e355da689aeacf21f4fda35f01432542e862e2244d75dcecfb025ef6ceedd`

The Release test suite was rerun after the source change: **1,725 passed, 0 failed, 0 skipped** (3m25s). Its captured log is `release-tests.log`, SHA-256 `fccf8c11ca3e273090c1c3962a0d4106abc0680b9c284be872a4e25524253b36`.

The prior 40-seed M10 run remains preserved as historical evidence. A1 scored 82%, passing both the original 80% threshold and the owner's approved 74% threshold. The standalone B29 follow-up closes B29 for this candidate; it is not a rerun of all M10 gates.
