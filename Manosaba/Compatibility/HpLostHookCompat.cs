using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using System.Reflection;

namespace Manosaba.Compatibility;

/// <summary>
/// Version-neutral replacement for overriding <c>AbstractModel.ModifyHpLostBeforeOsty</c>.
/// Main (1118) signature: (target, amount, props, dealer, cardSource).
/// Beta (1211+) adds a trailing <c>DamagePreviewTiming timing</c>; previews call the hook too.
/// Implementers must not override the game method; <see cref="Patch_HpLostHookCompat"/> forwards to them.
/// </summary>
internal interface IHpLostBeforeOstyModifier
{
    /// <param name="isPreview">True when the game is only previewing damage (beta 1211+); skip side effects.</param>
    decimal ModifyHpLostBeforeOstyCompat(Creature target, decimal amount, ValueProp props, Creature? dealer, CardModel? cardSource, bool isPreview);
}

/// <summary>Same as <see cref="IHpLostBeforeOstyModifier"/> for <c>ModifyHpLostAfterOsty</c>.</summary>
internal interface IHpLostAfterOstyModifier
{
    decimal ModifyHpLostAfterOstyCompat(Creature target, decimal amount, ValueProp props, Creature? dealer, CardModel? cardSource, bool isPreview);
}

[HarmonyPatch]
internal static class Patch_HpLostHookCompat
{
    // Postfix on the base virtual: it only runs for models that do not override it, i.e. our implementers.
    // Each version has exactly one overload, so lookup by name works on main and beta.
    [HarmonyPatch]
    private static class BeforeOsty
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(AbstractModel), "ModifyHpLostBeforeOsty");

        private static void Postfix(AbstractModel __instance, object[] __args, ref decimal __result)
        {
            if (__instance is IHpLostBeforeOstyModifier m)
                __result = m.ModifyHpLostBeforeOstyCompat((Creature)__args[0], __result, (ValueProp)__args[2], (Creature?)__args[3], (CardModel?)__args[4], IsPreview(__args));
        }
    }

    [HarmonyPatch]
    private static class AfterOsty
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(AbstractModel), "ModifyHpLostAfterOsty");

        private static void Postfix(AbstractModel __instance, object[] __args, ref decimal __result)
        {
            if (__instance is IHpLostAfterOstyModifier m)
                __result = m.ModifyHpLostAfterOstyCompat((Creature)__args[0], __result, (ValueProp)__args[2], (Creature?)__args[3], (CardModel?)__args[4], IsPreview(__args));
        }
    }

    // Beta passes DamagePreviewTiming as the 6th argument; None (0) means real damage.
    private static bool IsPreview(object[] args) =>
        args.Length > 5 && args[5] is Enum timing && Convert.ToInt32(timing) != 0;
}
