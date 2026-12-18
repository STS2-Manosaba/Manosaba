using Manosaba.Characters.Common.Cards;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.HoverTips;

namespace Manosaba.Characters.HasumiLeia.Powers;

public sealed class SpearMasteryPower : PathCustomPowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromCard<ForgeSpear>()];

    public override async Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        _ = applier;
        _ = cardSource;
        ApplyFreeCostToExistingSpears();
        await Task.CompletedTask;
    }

    public override Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel? source)
    {
        _ = oldPileType;
        _ = source;
        if (card.Owner == Owner.Player && card is ForgeSpear)
            SetFree(card);
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay cardPlay)
    {
        if (cardPlay.Card.Owner == Owner.Player && cardPlay.Card is ForgeSpear)
            await CardPileCmd.Draw(context, Amount, Owner.Player!);
    }

    private void ApplyFreeCostToExistingSpears()
    {
        if (Owner.Player is not { } player)
            return;

        foreach (PileType pileType in new[] { PileType.Hand, PileType.Draw, PileType.Discard, PileType.Exhaust })
        {
            foreach (CardModel card in pileType.GetPile(player).Cards)
            {
                if (card is ForgeSpear)
                    SetFree(card);
            }
        }
    }

    private static void SetFree(CardModel card)
    {
        int cost = card.EnergyCost.GetResolved();
        if (cost > 0)
            card.EnergyCost.UpgradeBy(-cost);
    }
}
