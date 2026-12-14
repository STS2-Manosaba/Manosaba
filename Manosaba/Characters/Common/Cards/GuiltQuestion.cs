using BaseLib.Utils;
using MegaCrit.Sts2.Core.Models.CardPools;
using manosaba.Characters.SakurabaEma.Combat;
using manosaba.Characters.SakurabaEma.Cards;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;

namespace Manosaba.Characters.Common.Cards;

[Pool(typeof(TokenCardPool))]
public sealed class GuiltQuestion : EmaTrialCard
{
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;
    public override int MaxUpgradeLevel => 0;
    public override IEnumerable<CardKeyword> CanonicalKeywords => [..base.CanonicalKeywords, CardKeyword.Exhaust];
    protected override IEnumerable<IHoverTip> TrialExtraHoverTips => [HoverTipFactory.FromCard<GuiltSuspicion>()];

    public GuiltQuestion() : base(0, CardType.Skill, CardRarity.Token, TargetType.AnyPlayer, true) { }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (cardPlay.Target?.Player is not { } teammate || CombatState is not { } combat)
            return;

        for (int i = 0; i < 2; i++)
            await EmaCardGeneration.Add(combat.CreateCard<GuiltSuspicion>(teammate), PileType.Hand, teammate);
    }
}
