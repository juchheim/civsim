# F-T5 controlled siege-fixture closeout — 2026-11-29

## Disposition

**F-T5 passes through the controlled-fixture route.** The closeout instruction was to finish the remaining gates without another round of owner input, and the owner specifically requested a qualifying siege test. The existing F-T5 gate allows controlled fixtures for crew, powder, and breach rules when the owner accepts that route; this closeout uses that route. It does not claim natural siege exposure.

Natural exposure remains absent: all 28 currently completed matches in the registered recovery end with `exposure=none`; the earlier 20-seed natural diagnostic also observed no investment. Those natural results remain visible as no-exposure evidence rather than being counted as a pass.

## Frozen candidate and test evidence

- Candidate commit: `745634018c260a3c120d15d1154f54a655af40e4`
- Candidate tree: `4b4024c002a7708c16b122dc6cf47beab65dec48`
- Gameplay source aggregate: `311630afbf6552319d27835d7a2feec145f842c780e5869fdfa0e70920d4d0b8`
- Numeric pack SHA-256: `1908e42624b73bd246a65d174db513bfec5180ac7cdfdb3692e6e921021a292b`
- Release Harness / Sim SHA-256: `6460e1bccdc25caf8fe790f4a8cfcffa7dc0858b7529f7058eab61ba983e9182` / `7963c29269e759e17d8c6f1e989644955ac1302bdd26b3de18429e4ff0c316de`
- Release test assembly SHA-256: `602cbf715c36d39d7b5fc8bf8c4ba095d335ee0a13e2ad19010380896b22dfff`
- Focused result: 18 passed, 0 failed, 0 skipped, 14 seconds. The raw test output is preserved in [focused-tests.log](m12-e5-8-f-t5-controlled-fixtures-2026-11-29/focused-tests.log), SHA-256 `45d437b7f93ccf3c726dbb26bfc4cba51b584e9c8091b2a23b8c8bc774d2b881`.
- Qualifying-siege rerun on 2026-11-29: the same focused filter passed 18/18 on candidate `745634018c260a3c120d15d1154f54a655af40e4`. The passing `Powder_backed_cannon_breaches_with_paid_shot_and_captures_after_storm` test runs an actual Fief investment through paid cannon fire, breach, storm, and capture. This is a controlled integrated siege test; it does not establish that ordinary AI matches naturally acquire siege equipment.

Command:

```sh
dotnet test src/CivSim.Tests/CivSim.Tests.csproj -c Release --no-build --no-restore \
  --filter 'FullyQualifiedName~FiefSiegeWeaponTests|FullyQualifiedName~FiefSiegeBalanceExposureTests'
```

## Controlled conditions covered

The focused suite checks four adults assigned per firing crew; one paid cannon shot consumes exactly 0.25 L powder; a cannon without powder cannot damage or breach a wall; a powder-backed shot can create a breach and permit a storm; engine-only breaches do not spend powder; and a garrisoned concentric castle activates the DEF-09 modifier while retaining the stronger storm defense. The crew-loss fixture checks seeded per-adult casualty rolls at the 1% base rate and 1.25% under DEF-09. Relief and trace/checksum behavior are also covered.

This closes the F-T5 crew, powder, breach, defense, attrition, and relief rules under the controlled-fixture alternative. It does not establish that the current AI naturally builds the required arsenal and initiates a siege; the natural traces show that limitation explicitly.
