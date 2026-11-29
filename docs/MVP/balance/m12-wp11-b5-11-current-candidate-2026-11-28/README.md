# B5-11 performance cohort — current closeout candidate

**Result:** both 20-seed cohorts meet the measured tick-time and GC-pause limits. The late-Fief renderer check completed on the frozen candidate and confirms a substantial view-budget excess (9,428 rendered figures at Z2, 20.6 average FPS, 9.53 ms render tick). B5-11 remains open until that excess is addressed.

## Frozen inputs and evidence

- Candidate: `745634018c260a3c120d15d1154f54a655af40e4`; tree `4b4024c002a7708c16b122dc6cf47beab65dec48`.
- Source aggregate: `311630afbf6552319d27835d7a2feec145f842c780e5869fdfa0e70920d4d0b8`.
- Numeric pack: `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`.
- Release Harness / Sim hashes: `29620c18b76b0aab3c870d42410d4c98832ea733155803415131e11db31c8bdb` / `0819c4b3317fee413b301077ff36f6d968dec4eec171963f22f83d46a9881092`.
- Host: GitHub Actions `macos-15.8.2-arm64`, Apple M1 virtual runner. Cohorts ran sequentially on the same host; each measured 1,500,000 ticks with zero censored seeds.
- [Workflow run and full raw CSV artifact](https://github.com/juchheim/civsim/actions/runs/46174696660); artifact ID `15286657942` (73,224,222 bytes), uploaded 2026-11-29 UTC.
- The frozen manifest SHA-256 values are `f787766662b46319f7f0807eacd27592aa8c2af4163f366d52ddec07a3e3a786` (natural) and `b5d541d0f820ff3fc3979d2ff5158c15b9bc24ac61fa7e11af4196eec1f006b6` (E5-granted).
- The cohort summary, host record, and full per-seed wrapper metadata are preserved alongside this report. Hashes: summary `c901421227a2eacf24732f000bc363ce3df571e6e428fdb242b3cb11a415fcc3`; host `071d1b1d27fa89af5b8033ddb3f00311356a0ea2971909635835cf9d112d5271`; natural metadata `3c6a71156e818c28b4194b214cef36afe402ec8898a6216d7aa6826879d23bd6`; E5-granted metadata `f40e57efa799cf560d830d159d1b8fc52c5960de88f41553050efe043d881975`.

## Results

| Cohort | Seeds | Pooled mean tick | GC pause per tick | Figure samples | Nearest-rank p95 figures | Tick / GC limits |
|---|---:|---:|---:|---:|---:|---|
| Natural | 20/20 | 2.1738 ms | 0.01415 ms | 11,884 | 9,212 | Pass / Pass |
| E5-granted | 20/20 | 2.4407 ms | 0.01875 ms | 11,621 | 8,797 | Pass / Pass |

The respective tick limits are 4 ms and GC limits are 16 ms per measured tick. The 600-figure value is explicitly diagnostic, not part of the workflow's automated pass calculation; however, [the performance acceptance protocol](../m12-wp11-performance.md) keeps B5-11 open until an observed p95 view-budget excess is addressed.

## Next validation

The natural cohort's maximum observed view had 10,935 figures at seed `31220586`, civilization 1, season 519. The late-Fief renderer benchmark was run in an isolated Godot worktree with that seed, viewer 1, start minute 130, zoom Z2, and a 15-second sample. The result and shutdown diagnostics are recorded in [`renderer-benchmark-2026-11-29.txt`](renderer-benchmark-2026-11-29.txt). The sample confirms the view-budget excess and leaves B5-11 open for a view-only rendering optimization and remeasurement. The 600-figure value remains a diagnostic rather than an automated threshold.
