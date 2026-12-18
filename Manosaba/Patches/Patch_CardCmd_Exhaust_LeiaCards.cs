using HarmonyLib;
using Manosaba.Characters.HasumiLeia.Cards;
using Manosaba.Characters.HasumiLeia.Powers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using System.Threading.Tasks;

namespace Manosaba.Patches;

[HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Exhaust))]
public static class Patch_CardCmd_Exhaust_LeiaCards
{
    [HarmonyPostfix]
    private static Task<CardPileAddResult?> Postfix(
        Task<CardPileAddResult?> __result,
        PlayerChoiceContext choiceContext,
        CardModel card)
        => AfterExhaust(__result, choiceContext, card);

    private static async Task<CardPileAddResult?> AfterExhaust(
        Task<CardPileAddResult?> originalTask,
        PlayerChoiceContext choiceContext,
        CardModel card)
    {
        CardPileAddResult? result = await originalTask;
        if (result is null || !result.Value.success || result.Value.oldPile?.Type == PileType.Exhaust)
            return result;

        if (card.Owner is not { } owner || !PileType.Exhaust.GetPile(owner).Cards.Contains(card))
            return result;

        if (BisqueDollHolicState.RecordExhaust(owner))
        {
            BisqueDollHolic.RefreshProgress(owner);
            await BisqueDollHolic.TryGrantFinalForm(owner);
        }

        if (owner.Creature.GetPower<TheIdolOfTheStagePower>() is { } idol)
            await idol.OnCardExhausted(choiceContext);

        await GameOfSurvivalPower.TriggerForExhaust(choiceContext, owner, card);

        return result;
    }
}
