# Leia Comprehensive Balance Update — Validation

Date: 2026-12-17 (Asia/Tokyo)

## Implemented

- Spear production changes: Trace On draw-pile generation, Gate of Babylon's temporary free Forge Spear, upgraded Portable Fletching bonus, and Spear Mastery's free Forge Spears plus post-generation draw.
- Sword and utility changes: Tour Live, Energy Sword separate hits, I Am Reborn next-turn Energy, Leia-only Extreme Dash Strength, Guard Break ordering, Linear temporary cost reduction, Defensive Stance, and Clusterphobia.
- Rapier level 3+ hand-cap removal is scoped to Leia's hand pile; other players retain the normal cap.
- Attract Attention is marked multiplayer-only.
- English, Japanese, Simplified Chinese, Traditional Chinese, and Korean entries were audited for the changed effects. The focused card references are in `CARD_REFERENCE.md` and `CARD_REFERENCE.json`.
- HeadlessSim's Energy Sword estimate and Projection generated-pile metadata were updated.

## Validation

- Gameplay build: PASS, 0 errors, 20 existing warnings.
- HeadlessSim/Autopilot build: PASS, 0 errors, 6 existing warnings, using the installed STS2 game-data assemblies.
- Localization JSON parse: PASS, 65 files.
- `git diff --check`: PASS.
- No balance simulations, learned-rating regeneration, gauntlets, or full adventure benchmarks were run.

## Notes

- The repository did not contain a pre-existing CARD_REFERENCE generator or reference file. The supplied focused references document the final changed-card contract from the successful build; they are not rating exports.
- Runtime multiplayer and hand-over-10 functional testing still requires launching the game. The Rapier patch uses the game's `CardPile.MaxCardsInHand` getter and maps only Leia's Hand pile when Rapier level is at least 3.
- Existing warnings are unrelated nullability, unreachable-code, and unused-field warnings in the gameplay/HeadlessSim codebase.

## Corrective implementation validation

| Requirement | Result | Evidence / limitation |
| --- | --- | --- |
| Defensive Stance has zero activation reduction and later Sword Technique multiplicative stacks | PASS | Separate activation/reduction powers; source inspection and gameplay build passed. Full Godot combat sequence not run. |
| Clusterphobia is a Power and resolves after draw/spear assembly | PASS | Card type and late hook updated; source inspection and build passed. Full turn-order runtime test not run. |
| Portable Fletching Station is Unique and upgrades all newly acquired Simple Spears | PASS | Pile-change hook covers non-crafting and bonus acquisition; source inspection and build passed. All acquisition routes not runtime-tested. |
| Spear Mastery cost and stackable post-generation draw | PASS | Existing stack-based implementation reviewed; build passed. Multi-stack combat test not run. |
| Rapier level 3+ hand cap is Leia-only | PASS | Null-safe hand-cap patch and scope checks; no errors in headless smoke run. Multiplayer and >10-card Godot UI not tested. |
| Fast Forge hand gate, exact three-card selection, combat-only replacement, draw 2/3 | PASS | Focused headless run completed 1/1 with zero gameplay errors after replacing failing native transform path with combat remove/add. Interactive selection UI not tested. |
| AI contextual evaluation additions | PASS | HeadlessSim built; Fast Forge card smoke completed. Exact in-combat history remains approximated from available discard/exhaust state. |
| Five-language semantic localization audit | PASS | Changed Leia/relevant shared card, power, relic, and token entries reviewed; all localization JSON parsed successfully. Rendered UI review not run. |
| Gameplay build | PASS | `dotnet build --no-restore`: 0 errors; existing warnings remain. |
| HeadlessSim build | PASS | 0 errors; existing warnings remain. |
| Focused runtime smoke | PASS | Fast Forge: 1/1 run, errors 0. BaseLib emitted known headless warnings and one unrelated optional patch failure. |
| Multiplayer ownership/isolation, hand-over-10 UI, all requested combat edge cases | NOT TESTED | Requires launching the Godot game with interactive multiplayer scenarios. |
| Large simulations, rating regeneration, balance analysis | NOT RUN | Explicitly excluded by the request. |

## Final mechanical, AI, and localization corrections

| Requirement | Result | Evidence / limitation |
| --- | --- | --- |
| Fast Forge removes all selected cards before replacements | PASS | Batch removal now completes before any Arrow, Ribbon, or Broom is added, preventing intermediate spear assembly from consuming a selected card. |
| Fast Forge preserves the permanent deck | PASS | Uses `RemoveFromCombat` and `AddGeneratedCardToCombat`; the permanent deck is not modified. |
| Rapier level 3+ hand expansion | NOT TESTED | The scoped patch remains in place; drawing/generation beyond 10 and multiplayer hand limits require interactive Godot testing. |
| Energy Sword uses EnergySwordHistory | PASS | Policy resolves the same combat-scoped history API at runtime and values base/scaling hits separately. |
| Stardust Mirage top-five technique density and three-hit payoff | PASS | Policy uses `min(5, draw-pile size)` and draw-pile Sword Technique density, including upgraded damage and owner Strength. |
| Defensive Stance incoming-damage estimate | PASS | Policy uses affordable subsequent Sword Techniques and current incoming attack damage. |
| Spear production/payoff evaluators | PASS | Direct branches added for Forge Spear, Projection, Advanced Projection, Unlimited Spear Work, and Smart Spear; Spear Mastery uses Forge-play count rather than successful craft count. |
| Portable Fletching Station incremental value | PASS | Policy values the expected 50% upgraded-Spear generation separately. |
| Fast Forge opportunity cost and spear payoff | PASS | Selection quality loss, immediate spear payoff, and follow-up draw are included; the incorrect Spear Mastery damage multiplier was removed. |
| Extreme Dash Strength valuation | PASS | Temporary Strength follow-up value is estimated independently of Game of Survival. |
| Gate, Look UFO, Guard Break, and Clusterphobia contextual evaluation | PASS | Exhausted spear upgrades, affordable target attacks, conditional Block refund, and multi-hit Strength utilization are represented without adding generic damage twice. |
| `zhs` localization convention | PASS | Documented as intentional Traditional Chinese/Taiwanese vocabulary; no directory or language identifier changes made. |
| Outstanding localization corrections | PASS | Portable Fletching, Fast Forge, Clusterphobia timing/duration, and Traditional Chinese Clusterphobia Power entries updated. |
| Target localization key coverage | PASS | Required card and Power keys present in `eng`, `jpn`, `zhs`, `zht`, and `kor`; all localization JSON parses successfully. |
| Deterministic fixtures | PASS | FastForge, EnergySword, and StardustMirage each completed 1/1 with 0 gameplay errors. |
