using BaseLib.Utils;
using manosaba.Characters.KurobeNanoka;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace Manosaba.Characters.KurobeNanoka.Cards;

[Pool(typeof(KurobeNanokaCardPool))]
public sealed class ShowThem : PathCustomCardModel
{
    protected override bool HasEnergyCostX => true;

    private const int energyCost = 0;
    private const CardType type = CardType.Skill;
    private const CardRarity rarity = CardRarity.Rare;
    private const TargetType targetType = TargetType.Self;
    private const bool shouldShowInCardLibrary = true;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromCard<NanokaExtremeDash>(IsUpgraded)];

    public ShowThem()
        : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        int x = ResolveEnergyXValue();
        if (x <= 0)
            return;

        List<CardPileAddResult> results = [];
        for (int i = 0; i < x; i++)
        {
            CardModel dash = CombatState.CreateCard<NanokaExtremeDash>(Owner);
            if (IsUpgraded)
            {
                CardCmd.Upgrade(dash);
            }

            results.Add(await CardPileCmd.AddGeneratedCardToCombat(
                dash,
                PileType.Draw,
                Owner,
                CardPilePosition.Random));
        }

        CardCmd.PreviewCardPileAdd(results);
    }
}
