using System;
using Godot;
using HarmonyLib;
using Manosaba.Characters.TonoHanna.Visuals;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Manosaba.Patches;

/// <summary>
/// Debuff application calls <see cref="NCreature.AnimShake"/>, which resets <see cref="NCreatureVisuals.Position"/>
/// to <see cref="Vector2.Zero"/> and wipes Hanna's soar lift offset. For creatures whose height is controlled by
/// <see cref="HannaSoarLiftVisual"/>, shake only sideways so the shake never overrides rising or landing.
/// </summary>
[HarmonyPatch(typeof(NCreature), nameof(NCreature.AnimShake))]
internal static class Patch_NCreature_AnimShake_HannaSoarLift
{
    private static readonly AccessTools.FieldRef<NCreature, Tween?> ShakeTweenRef =
        AccessTools.FieldRefAccess<NCreature, Tween?>("_shakeTween");

    [HarmonyPrefix]
    private static bool Prefix(NCreature __instance)
    {
        if (!HannaSoarLiftVisual.ControlsHeightOf(__instance))
            return true;

        NCreatureVisuals visuals = __instance.Visuals;
        Tween? shakeTween = ShakeTweenRef(__instance);
        if (!__instance.IsInsideTree() || (shakeTween != null && shakeTween.IsRunning()) || visuals.IsPlayingHurtAnimation())
            return false;

        Tween newTween = __instance.CreateTween();
        ShakeTweenRef(__instance) = newTween;
        newTween.TweenMethod(
                Callable.From((float t) =>
                {
                    visuals.Position = new Vector2(
                        10f * Mathf.Sin(t * 4f) * Mathf.Sin(t / 2f),
                        visuals.Position.Y);
                }),
                0f,
                (float)Math.PI * 2f,
                1.0)
            .SetEase(Tween.EaseType.Out)
            .SetTrans(Tween.TransitionType.Cubic);
        return false;
    }

    /// <summary>Stops a running shake and centers the art again, leaving its height alone.</summary>
    internal static void StopShake(NCreature node)
    {
        Tween? shakeTween = ShakeTweenRef(node);
        if (shakeTween == null || !shakeTween.IsRunning())
            return;

        shakeTween.Kill();
        node.Visuals.Position = new Vector2(0f, node.Visuals.Position.Y);
    }
}
