using BaseLib.Utils;
using MegaCrit.Sts2.Core.Combat;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Extensions;
using manosaba.Characters.SakurabaEma;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using manosaba.Characters.SakurabaEma.Combat;

namespace manosaba.Characters.SakurabaEma.Cards;

[Pool(typeof(SakurabaEmaCardPool))]
public sealed class Question : EmaTrialCard
{
    protected override IEnumerable<DynamicVar> CanonicalVars =>
    [
        new CardsVar(1),
    ];

    protected override IEnumerable<IHoverTip> TrialExtraHoverTips => [HoverTipFactory.FromKeyword(ManosabaKeywords.Testimony), WitchEncyclopediaState.HoverTip];

    public Question() : base(0, CardType.Skill, CardRarity.Common, TargetType.Self, true)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        _ = cardPlay;
        if (CombatState == null)
        {
            return;
        }

        await EmaTrialPresentation.Play(this);
        await CardPileCmd.Draw(choiceContext, DynamicVars.Cards.BaseValue, Owner);

        if (CombatManager.Instance.IsOverOrEnding || CombatState is not { } combat) return;
        var players = combat.Players.Where(p => p.Creature.IsAlive).OrderBy(p => p.NetId).ToArray();
        CardModel canonical = TestimonyCardHelper.RollQuestion(Owner, players);
        foreach (var player in players)
        {
            if (CombatManager.Instance.IsOverOrEnding) break;
            if (!player.Creature.IsAlive) continue;
            CardModel testimony = combat.CreateCard(canonical, player);
            if (IsUpgraded) CardCmd.Upgrade(testimony);
            CardCmd.PreviewCardPileAdd(await EmaCardGeneration.Add(testimony, PileType.Hand, player));
        }
    }

    protected override void OnUpgrade() => DynamicVars.Cards.UpgradeValueBy(1);
}
