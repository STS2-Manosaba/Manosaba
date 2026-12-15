using BaseLib.Utils;
using manosaba.Characters.HasumiLeia;
using Manosaba.Characters.Common.Powers;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace Manosaba.Characters.HasumiLeia.Cards;

[Pool(typeof(HasumiLeiaCardPool))]
public sealed class EgoSearch : PathCustomCardModel
{
    private const int energyCost = 0;
    private const CardType type = CardType.Power;
    private const CardRarity rarity = CardRarity.Uncommon;
    private const TargetType targetType = TargetType.Self;
    private const bool shouldShowInCardLibrary = true;
    private const int generatedCopies = 2;

    protected override IEnumerable<DynamicVar> CanonicalVars =>
    [
        new PowerVar<MajokaPower>(5m),
    ];

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromPower<MajokaPower>(),
    ];

    public EgoSearch()
        : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        await CardPileCmd.Draw(choiceContext, 1, Owner);
        await CommonActions.Apply<MajokaPower>(
            choiceContext,
            Owner.Creature,
            this,
            DynamicVars["MajokaPower"].BaseValue);

        if (CombatState is not { } combatState)
        {
            return;
        }

        List<CardPileAddResult> results = [];
        for (int i = 0; i < generatedCopies; i++)
        {
            CardModel copy = combatState.CreateCard<EgoSearch>(Owner);
            if (IsUpgraded)
            {
                CardCmd.Upgrade(copy);
            }

            results.Add(await CardPileCmd.AddGeneratedCardToCombat(
                copy,
                PileType.Discard,
                Owner));
        }

        CardCmd.PreviewCardPileAdd(results);
    }

    protected override void OnUpgrade()
    {
        DynamicVars["MajokaPower"].UpgradeValueBy(2m);
    }
}
