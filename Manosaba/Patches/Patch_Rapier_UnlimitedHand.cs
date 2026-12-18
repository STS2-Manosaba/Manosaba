using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using manosaba.Characters.HasumiLeia;
using manosaba.Characters.HasumiLeia.Relics;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;

namespace Manosaba.Patches;

/// <summary>
/// Rapier level 3+ removes only Leia's hand cap; other players keep the normal cap.
/// CardPile.MaxCardsInHand is a static constant getter (likely inlined), so instead of
/// patching it, the callers that enforce the cap are transpiled to ask
/// <see cref="RapierHandLimit.For"/> with the player they are working on.
/// </summary>
public static class RapierHandLimit
{
    public const int Unlimited = 999;

    public static bool IsUnlimited(Player? player) =>
        player?.Character is HasumiLeia && player.Relics.OfType<Rapier>().Any(r => r.RelicLevel >= 3);

    public static int For(Player? player) => IsUnlimited(player) ? Unlimited : CardPile.MaxCardsInHand;

    public static int ForCard(CardModel? card) => For(card?.Owner);
}

[HarmonyPatch]
public static class Patch_Rapier_UnlimitedHand
{
    private static readonly MethodInfo MaxGetter =
        AccessTools.PropertyGetter(typeof(CardPile), nameof(CardPile.MaxCardsInHand));

    private static IEnumerable<MethodBase> TargetMethods()
    {
        MethodBase?[] targets =
        [
            AsyncBody(AccessTools.Method(typeof(CardPileCmd), "DrawInternal")),
            AsyncBody(AccessTools.Method(typeof(CardPileCmd), nameof(CardPileCmd.Add),
                [typeof(IEnumerable<CardModel>), typeof(CardPile), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool), typeof(bool)])),
            AccessTools.Method(typeof(CardPileCmd), "CheckIfDrawIsPossibleAndShowThoughtBubbleIfNot"),
            AsyncBody(AccessTools.Method(typeof(CombatManager), "SetupPlayerTurn")),
        ];
        foreach (MethodBase? t in targets)
        {
            if (t != null) yield return t;
            else Log.Warn("[RapierHandLimit] a hand-cap caller was not found; Rapier skips it.");
        }
    }

    private static MethodBase? AsyncBody(MethodInfo? m) => m == null ? null : AccessTools.AsyncMoveNext(m);

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        // How to load the player (or a card whose owner is the player) at the call site.
        List<CodeInstruction> load = [];
        MethodInfo helper;
        if (original.IsStatic && original.GetParameters().FirstOrDefault()?.ParameterType == typeof(Player))
        {
            load.Add(new CodeInstruction(OpCodes.Ldarg_0));
            helper = AccessTools.Method(typeof(RapierHandLimit), nameof(RapierHandLimit.For));
        }
        else
        {
            Type sm = original.DeclaringType!;
            FieldInfo? player = AccessTools.GetDeclaredFields(sm).FirstOrDefault(f => f.FieldType == typeof(Player));
            FieldInfo? card = player == null
                ? AccessTools.GetDeclaredFields(sm).FirstOrDefault(f => f.FieldType == typeof(CardModel) && f.Name.Contains("card"))
                : null;
            if (player == null && card == null)
            {
                Log.Warn($"[RapierHandLimit] no player/card field in {sm.FullName}; left unpatched.");
                foreach (CodeInstruction i in instructions) yield return i;
                yield break;
            }
            load.Add(new CodeInstruction(OpCodes.Ldarg_0));
            load.Add(new CodeInstruction(OpCodes.Ldfld, (object?)player ?? card));
            helper = player != null
                ? AccessTools.Method(typeof(RapierHandLimit), nameof(RapierHandLimit.For))
                : AccessTools.Method(typeof(RapierHandLimit), nameof(RapierHandLimit.ForCard));
        }

        int replaced = 0;
        foreach (CodeInstruction i in instructions)
        {
            if (i.Calls(MaxGetter))
            {
                CodeInstruction first = load[0].Clone();
                first.labels.AddRange(i.labels);
                first.blocks.AddRange(i.blocks);
                yield return first;
                foreach (CodeInstruction extra in load.Skip(1)) yield return extra.Clone();
                yield return new CodeInstruction(OpCodes.Call, helper);
                replaced++;
                continue;
            }
            yield return i;
        }
        if (replaced == 0) Log.Warn($"[RapierHandLimit] no hand-cap read in {original.DeclaringType?.FullName}.{original.Name}.");
    }
}
