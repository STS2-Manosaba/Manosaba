using HarmonyLib;
using manosaba.Characters.TachibanaSherry;
using MegaCrit.Sts2.Core.Commands.Builders;

/// <summary>
/// Sherry fights with her fists: attacks that do not choose their own hit VFX get the vanilla blunt impact,
/// so the punch animation visibly lands on the enemy. Visual only; does not change damage or targeting.
/// </summary>
[HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.Execute))]
public static class Patch_AttackCommand_Execute_SherryDefaultHitFx
{
    private const string DefaultHitVfx = "vfx/vfx_attack_blunt";

    private static void Prefix(AttackCommand __instance)
    {
        if (__instance.HitVfx != null || __instance.Attacker?.Player?.Character is not TachibanaSherry)
        {
            return;
        }

        __instance.WithHitFx(DefaultHitVfx, __instance.HitSfx, __instance.TmpHitSfx);
    }
}
