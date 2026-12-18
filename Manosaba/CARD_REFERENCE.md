# Leia Balance Update Card Reference

Generated from the validated gameplay build on 2026-12-17. This reference preserves the existing unaffected-card coverage and records the corrective Leia changes; it is not a balance-rating export.

| Card / power | Base → upgraded | Key behavior |
| --- | --- | --- |
| Projection (Trace On) | 0 / 0 | Shuffles Forge Spear into Draw Pile; Exhaust is removed on upgrade. |
| Gate of Babylon | unchanged | Plays exhausted Simple Spears and adds a temporary 0-cost Forge Spear. |
| Portable Fletching Station | 50% chance | No Unique restriction. All obtained Simple Spears are upgraded; each successful craft makes one independent chance roll per active stack for an additional upgraded spear. |
| Spear Mastery | 1 / 0 | Forge Spears cost 0; draw 1 per stack after components generate. |
| Tour Live | 0 / 0 | Gain 1 Strength; retain Gold and Exhaust. |
| Energy Sword | 6 + 2 / 3 per Power | Separate base and Power-scaling hits. |
| I Am Reborn | 3 / 2 | Exhaust the hand; generate one random Common/Uncommon Sword Technique per successful Exhaust, upgraded with the card, at 0 cost this turn. |
| Extreme Dash (Leia) | unchanged | Gain 1 temporary Strength after damage. |
| Guard Break | unchanged | Remove Block, gain 1 Energy if any was removed, then attack. |
| Linear | unchanged | Generated Sword Technique costs 1 less this turn, minimum 0. |
| Defensive Stance | 2 / 1 | Power persists for combat; each Sword Technique adds temporary multiplicative 0.8 incoming-attack reduction until the next turn. |
| Clusterphobia | 1 / 0 | After start-of-turn draw and spear assembly, gain temporary Strength per Unplayable card per stack; it expires at turn end. |
| Fast Forge | 2 / 3 draw | If at least four cards are in hand, remove three selected other cards before adding Arrow, Ribbon, and Broom for this combat, then draw. |
| Rapier | level 3+ | Leia's hand cap is removed without changing other players' caps. |

The source of truth remains the corresponding C# card/power implementations and four-language localization files.
