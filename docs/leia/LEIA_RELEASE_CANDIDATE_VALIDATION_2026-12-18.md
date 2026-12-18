# Leia Release Candidate Validation — 2026-12-18

## Result

Release-candidate gameplay and publication checks were performed. The requested 500-adventure benchmark and targeted combat runs were **blocked before simulation startup** because the local HeadlessSim environment does not contain the required game assemblies (`sts2.dll`, `GodotSharp.dll`, and `0Harmony.dll`). No adventure result or combat telemetry was generated, so no gameplay pass is claimed.

No gameplay, AI policy, or rating files were modified by this validation.

## Commands

```text
dotnet build ..\tools\HeadlessSim\HeadlessSim.csproj -c Release -nologo
set MANOSABA_BIN=C:\Users\Zachary\source\repos\Manosaba\Manosaba\_mods_out\Manosaba
dotnet ..\tools\HeadlessSim\bin\CorrectedFullPool\HeadlessSim.dll run HasumiLeia --runs 500 --seed 12000 --asc 10 --search 0 --policy ..\tools\HeadlessSim\output\policy.json --json ..\tools\HeadlessSim\output\release_candidate_20261218\HasumiLeia_500_A10.json
```

The standalone simulator build failed because its configured game-data directory is absent. The prebuilt simulator then failed at startup with `FileNotFoundException: Could not load file or assembly 'sts2'`.

## Static checks

- Latest published DLL, manifest and PCK exist: PASS.
- IAmReborn source contains hand exhaustion, owner card-pool filtering, upgrade inheritance and temporary zero-cost generation: PASS.
- DefensiveStance source contains Power type, persistent activation and separate reduction hover: PASS.
- PortableFletchingStation source contains no Unique keyword and retains per-stack generation logic: PASS.
- Leia localization and referenced resources are present and valid JSON: PASS.
- 500 solo adventures: NOT RUN — simulator dependency blocker.
- 30 targeted IAmReborn encounters: NOT RUN — simulator dependency blocker.
- 30 targeted DefensiveStance encounters: NOT RUN — simulator dependency blocker.
- 30 targeted PortableFletchingStation encounters: NOT RUN — simulator dependency blocker.
- Clusterphobia rendered preview/gameplay: NOT RUN.
- Rapier hand size >10: NOT RUN.
- Multiplayer ownership/synchronization: NOT RUN.

## Artifact and configuration hashes

| File | SHA-256 |
|---|---|
| `_mods_out/Manosaba/Manosaba.dll` | `92CF12C7CA17AE311B32646CF9714D4D7F7EA42D65952BA3EDCFE29464E50D50` |
| `_mods_out/Manosaba/Manosaba.pck` | `3A2D34C16318D1B5FDD7A8C91D6A86A63BA3D1899877A416C59F6632AF1A9F30` |
| `tools/HeadlessSim/output/policy.json` | `690F08397C01A29B4B193C667E093EB45D8A0656068E467566C3514E92EEE4D6` |
| `tools/HeadlessSim/output/card_sim_values.json` | `DD95518E718D3D4AE09840791522EC0DE3E573B36CEE5ACDB4F31CCD4FD1CC85` |
| `tools/HeadlessSim/output/upgrade_gaps.json` | `469EAA52289CFBF145B27FAF715B74E45832EDA59CD76DE11A712D97820ED175` |
| `tools/HeadlessSim/output/play_bias.json` | `0F8038D169352C06F7948D9D265C12E7250A8ADBDC1CB12B203834BAE08D5148` |

## Blocking log

`tools/HeadlessSim/output/release_candidate_20261218/HasumiLeia_500_A10.log` preserves the simulator startup exception. This is an environment/simulator limitation, not evidence of a Leia gameplay defect.
