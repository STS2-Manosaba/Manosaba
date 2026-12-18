# Leia Release Validation — Restarted Run

Date: 2026-12-18 (Asia/Tokyo)

## Scope

Leia-only validation. No Nanoka or Miria benchmark was run. No branch switch, reset, commit, rating regeneration, balance analysis, or gameplay edit was performed for this validation request.

## Repository identity

- Branch: `dev/zac2`
- HEAD: `e48f9a7a1d3e329624fa09d3613d2127e824ce86`
- `pre`: `6f8a559179cc9b3088660251c0ad36e3187c7fe0`
- The worktree was already dirty; all existing changes were preserved.
- The complete source review was exported first as `Manosaba_Release_Source_Review.zip`.

## Restart and runtime verification

No Slay the Spire 2, Godot, HeadlessSim, or dotnet game process was running when restart validation began, so there was no process to close gracefully. The validation was restarted using the isolated rebuilt HeadlessSim environment and the previously working Z: game installation:

- Game runtime: `Z:\SteamLibrary\steamapps\common\Slay the Spire 2\data_sts2_windows_x86_64`
- BaseLib: `Z:\SteamLibrary\steamapps\workshop\content\2868840\3737335127\BaseLib`
- Gameplay assembly: isolated build of the current `Manosaba.csproj`
- HeadlessSim: isolated build of `tools/HeadlessSim`
- BaseLib loaded: 3.4.10.0
- Manosaba loaded from the isolated current-build mod directory

Builds completed successfully. The loader reported 287 BaseLib patch classes and 180 Manosaba patch classes. One existing patch-load failure was quarantined: `Patch_NetHost_DropMessagesToAi` failed during method patching. Existing asset-cache warnings and duplicate/ambiguous patch warnings are retained in the raw log.

## 500-adventure run

Command shape:

```text
dotnet <isolated HeadlessSim.dll> run HasumiLeia --runs 500 --seed 12000 --asc 10 --search 0 --policy <isolated output>\policy.json --json tools\HeadlessSim\output\release_candidate_restart_20261218\HasumiLeia_500_A10.json
```

Observed summary: 67/500 wins, average floor 37.4, average bosses 1.60, simulator errors 0, card-ID repairs 0, event failures 0, event fixes 306, crafts 0.

The raw JSON contains 500 records and all 500 records report `errors=0`. The log also preserves runtime-level collection-modification traces from the Aeonglass/WitchIsland path; these did not become failed run records and are quarantined as harness/runtime technical noise rather than counted as Leia gameplay failures.

## Focused paired runs

These were 30-run A10 card-insertion comparisons, not deterministic unit tests of every mechanic:

| Card | Baseline | Card run | Difference | Status |
|---|---:|---:|---:|---|
| IAmReborn | 2/30 wins, score 50.42 | 6/30 wins, score 60.07 | +9.66 | PASS: run completed; effect-level assertions not covered |
| DefensiveStance | 2/30 wins, score 50.42 | 5/30 wins, score 56.19 | +5.77 | PASS: run completed; effect-level assertions not covered |
| PortableFletchingStation | 2/30 wins, score 50.18 | 2/30 wins, score 47.82 | -2.37 | PASS: run completed; effect-level assertions not covered |

## Requirement status

- Current gameplay assembly loaded: PASS.
- 500 Leia A10 adventures completed: PASS.
- No Nanoka/Miria benchmark: PASS.
- IAmReborn paired validation run: PASS; exact Exhaust counts, upgraded reward inheritance, temporary zero-cost cards, and audiovisual playback: NOT TESTED.
- DefensiveStance paired validation run: PASS; exact multiplicative stacking and next-turn reset: NOT TESTED.
- PortableFletchingStation paired validation run: PASS; exact multi-stack chance, upgraded spear behavior, and nonrecursive generation: NOT TESTED.
- Multiplayer ownership/synchronization: NOT TESTED.
- Rapier hand size above 10: NOT TESTED.
- Clusterphobia preview and gameplay: NOT TESTED.
- Rendered localization and placeholder validation: NOT TESTED in a live Godot UI; source/resource inclusion is covered by the source review and published-resource records.
- IAmReborn music and audiovisual references: NOT TESTED in a live client.

## Known technical limitations

The loader reported the existing `Patch_NetHost_DropMessagesToAi` patch failure. The raw benchmark log also contains existing Aeonglass/WitchIsland collection-modification traces and asset-cache warnings. These are preserved and quarantined; no speculative source change was made to address them.

## Artifact hashes

- `Manosaba_Release_Source_Review.zip`: `AA9102E696F190A2286E27CD5B981594B9F5C440F97DEF7E0432E981FB11A840`
- `HasumiLeia_500_A10.json`: `7EA9491F01C4B2133B1677002D33675C52931E736C931FE591151E487027467C`
- `HasumiLeia_500_A10.log`: `0112317DF1D8D5516C707CFD90C21FEF11B9F33968A8E3AF4142C91CD12124AB`
- `IAmReborn_30_A10.log`: `3B8867F6AA9EEF26BA2407B9B9FBF5FF2DFA17F188CAA78F53225177A8B6FD42`
- `DefensiveStance_30_A10.log`: `CE90F4FB647624B27F136CAEE7D77F4ECA874244F16A04A9441CD0814BD5F65D`
- `PortableFletchingStation_30_A10.log`: `8DC7BDE05B6E599DABB13EA04F660D27F792A09E104284AC8CEB8E80E15F4478`

Raw files and this report are included in `Leia_Release_Validation.zip`.
