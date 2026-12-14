using BaseLib.Utils;
using MegaCrit.Sts2.Core.Models.CardPools;
using manosaba.Characters.SakurabaEma.Cards;
using manosaba.Characters.SakurabaEma.Powers;
using Manosaba.Characters.Common.Powers;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;

namespace Manosaba.Characters.Common.Cards;

[Pool(typeof(TokenCardPool))]
public sealed class CulpritVerdict : EmaTrialCard
{
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;
    public override int MaxUpgradeLevel => 0;
    protected override IEnumerable<IHoverTip> TrialExtraHoverTips =>
        [HoverTipFactory.FromPower<GuiltPower>(), HoverTipFactory.FromPower<TrueCulpritPower>()];

    public CulpritVerdict() : base(0, CardType.Power, CardRarity.Token, TargetType.None, true) { }

    internal static IReadOnlyList<Creature> FindCulprits(ICombatState combat)
    {
        var creatures = combat.Creatures.Where(creature => creature.IsAlive).ToList();
        if (creatures.Count == 0)
            return [];

        int highestGuilt = creatures.Max(creature => creature.GetPowerAmount<GuiltPower>());
        // Zero is also a tied maximum; take a snapshot so application cannot change the winners.
        return creatures.Where(creature => creature.GetPowerAmount<GuiltPower>() == highestGuilt).ToList();
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (CombatState is not { } combat)
            return;

        foreach (Creature creature in FindCulprits(combat))
            await CommonActions.Apply<TrueCulpritPower>(choiceContext, creature, this, 1m);
    }
}
