using HarmonyLib;
using Manosaba.Characters.Common.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using System.Reflection;

namespace Manosaba.Patches;

/// <summary>
/// Central bypass for <see cref="IIgnoreEnemyDamageCap"/> cards instead of patching each cap power.
/// v0.107+: strip <see cref="ModifyDamageHookType.Cap"/> in <see cref="Hook.ModifyDamage"/>,
/// and skip AfterOsty in <see cref="Hook.ModifyHpLost"/> (Slippery / Intangible osty path).
/// </summary>
[HarmonyPatch]
internal static class Patch_Hook_IgnoreEnemyDamageCap
{
    private const ModifyDamageHookType CapFlag = (ModifyDamageHookType)8;

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
    private static class ModifyDamage
    {
        [HarmonyPrefix]
        private static void StripDamageCap(Creature? target, CardModel? cardSource, ref ModifyDamageHookType modifyDamageHookType)
        {
            if (!ShouldBypass(cardSource, target))
            {
                return;
            }

            if (modifyDamageHookType.HasFlag(CapFlag))
            {
                modifyDamageHookType &= ~CapFlag;
            }
        }
    }

    // HpLossHookPhase values differ between versions (main: AfterOsty = 2; beta inserted BeforeWuppy, so 2 = BeforeOsty
    // and AfterOsty = 4). A compile-time constant would skip the wrong phase on the other version: resolve it by name.
    private static readonly HpLossHookPhase AfterOstyPhase =
        Enum.TryParse(typeof(HpLossHookPhase), "AfterOsty", out object? phase) ? (HpLossHookPhase)phase! : default;

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyHpLost))]
    private static class ModifyHpLost
    {
        [HarmonyPrefix]
        private static bool SkipAfterOstyHpLostCaps(
            Creature target,
            decimal amount,
            CardModel? cardSource,
            HpLossHookPhase phases,
            ref IEnumerable<AbstractModel> modifiers,
            ref decimal __result)
        {
            if (AfterOstyPhase == default || !phases.HasFlag(AfterOstyPhase) || !ShouldBypass(cardSource, target))
            {
                return true;
            }

            // Skipping the original leaves its out parameter unassigned; callers AddRange / Contains it.
            modifiers = [];
            __result = amount;
            return false;
        }
    }

    /// <summary>
    /// beta v0.115: Hard to Kill limits the HP loss (BeforeOsty) and no longer the damage, so stripping the cap does not reach it. That step
    /// cannot be skipped as a whole: Hardened Shell, a limit per turn and not per hit, works there too. The release has no such method.
    /// </summary>
    [HarmonyPatch]
    private static class HardToKillHpLost
    {
        private static MethodBase? Target => AccessTools.DeclaredMethod(typeof(HardToKillPower), "ModifyHpLostBeforeOstyLate");

        private static bool Prepare() => Target != null;

        private static MethodBase TargetMethod() => Target!;

        [HarmonyPrefix]
        private static bool KeepAmount(Creature target, decimal amount, CardModel? cardSource, ref decimal __result)
        {
            if (!ShouldBypass(cardSource, target))
            {
                return true;
            }

            __result = amount;
            return false;
        }
    }

    private static bool ShouldBypass(CardModel? cardSource, Creature? target) =>
        cardSource is IIgnoreEnemyDamageCap && target is { IsEnemy: true };
}
