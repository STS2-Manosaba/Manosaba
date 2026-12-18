using BaseLib.Utils;
using Manosaba.Characters.Common.Overrides;
using manosaba.Characters.HasumiLeia;
using Manosaba.Extensions;
using Manosaba.Characters.Common.Cards;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace Manosaba.Characters.HasumiLeia.Cards;

[Pool(typeof(HasumiLeiaCardPool))]
public sealed class FastForge : PathCustomCardModel
{
    private static readonly LocString SelectionPrompt = new("cards", "MANOSABA-FAST_FORGE.selectionScreenPrompt");
    protected override IEnumerable<DynamicVar> CanonicalVars => [new CardsVar(2)];
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromCard<SSArrow>(),
        HoverTipFactory.FromCard<SSRibbon>(),
        HoverTipFactory.FromCard<SSBroom>(),
        HoverTipFactory.FromCard<SimpleSpear>(),
    ];

    protected override bool IsPlayable => base.IsPlayable && PileType.Hand.GetPile(Owner).Cards.Count >= 4;

    public FastForge() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self, true)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        List<CardModel> selected = (await CardSelectCmd.FromHand(
            choiceContext,
            Owner,
            new CardSelectorPrefs(SelectionPrompt, 3, 3),
            card => card != cardPlay.Card,
            this)).ToList();

        if (selected.Count != 3)
            return;

        // Remove the whole selected batch before adding any replacement. This
        // prevents the third generated component from assembling a spear while
        // another selected component is still present in the hand.
        foreach (CardModel card in selected)
            await CardPileCmd.RemoveFromCombat(card);

        await AddReplacement<SSArrow>();
        await AddReplacement<SSRibbon>();
        await AddReplacement<SSBroom>();
        await CardPileCmd.Draw(choiceContext, DynamicVars.Cards.BaseValue, Owner);
    }

    private async Task AddReplacement<T>() where T : CardModel
    {
        if (Owner.Creature.CombatState is not { } combatState)
            return;

        T replacement = combatState.CreateCard<T>(Owner);
        await CardPileCmd.AddGeneratedCardToCombat(replacement, PileType.Hand, Owner);
    }

    protected override void OnUpgrade() => DynamicVars.Cards.UpgradeValueBy(1m);
}
