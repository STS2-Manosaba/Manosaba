using System.Runtime.CompilerServices;
using HarmonyLib;
using manosaba.Characters.HasumiLeia;
using manosaba.Characters.HasumiLeia.Relics;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;

namespace Manosaba.Patches;

/// <summary>Rapier level 3+ removes only Leia's hand cap; other players retain the normal cap.</summary>
[HarmonyPatch(typeof(CardPile), nameof(CardPile.Get))]
public static class Patch_CardPile_Get_RapierHandLimit
{
    private static readonly ConditionalWeakTable<CardPile, object> UnlimitedHands = new();

    private static void Postfix(PileType type, Player player, CardPile __result)
    {
        if (type != PileType.Hand || player.Character is not HasumiLeia)
            return;

        Rapier? rapier = player.Relics.OfType<Rapier>().FirstOrDefault();
        if (rapier?.RelicLevel >= 3)
            UnlimitedHands.GetValue(__result, _ => new object());
    }

    internal static bool IsUnlimited(CardPile? pile) => pile != null && UnlimitedHands.TryGetValue(pile, out _);
}

[HarmonyPatch(typeof(CardPile), nameof(CardPile.MaxCardsInHand), MethodType.Getter)]
public static class Patch_CardPile_MaxCardsInHand_Rapier
{
    private static void Postfix(CardPile __instance, ref int __result)
    {
        if (Patch_CardPile_Get_RapierHandLimit.IsUnlimited(__instance))
            __result = int.MaxValue;
    }
}
