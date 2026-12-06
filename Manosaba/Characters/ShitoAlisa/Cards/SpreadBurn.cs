using BaseLib.Utils;
using manosaba.Characters.ShitoAlisa;
using Manosaba.Characters.Common.Powers;
using Manosaba.Characters.ShitoAlisa.Powers;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;

namespace Manosaba.Characters.ShitoAlisa.Cards;

[Pool(typeof(ShitoAlisaCardPool))]
public class SpreadBurn : ShitoAlisaCardModel
{
    private const int energyCost = 2;
    private const CardType type = CardType.Skill;
    private const CardRarity rarity = CardRarity.Uncommon;
    private const TargetType targetType = TargetType.AnyEnemy;
    private const bool shouldShowInCardLibrary = true;

    protected override IEnumerable<DynamicVar> CanonicalVars => Vars(new DynamicVar("FireballGainPerSpread", 1m));
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<BurnPower>(), HoverTipFactory.FromPower<FireballSwarmPower>()];

    public SpreadBurn() : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (CombatState == null)
            return;
        ArgumentNullException.ThrowIfNull(cardPlay.Target);

        decimal sourceBurn = cardPlay.Target.GetPowerAmount<BurnPower>();
        if (sourceBurn <= 0m)
            return;

        int spreadCount = 0;
        foreach (Creature enemy in CombatState.GetOpponentsOf(Owner.Creature).ToList())
        {
            if (!enemy.IsAlive || !enemy.IsHittable || enemy == cardPlay.Target)
                continue;
            await CommonActions.Apply<BurnPower>(choiceContext, enemy, this, sourceBurn);
            spreadCount++;
        }
        if (spreadCount <= 0)
            return;
        decimal gainPerSpread = DynamicVars["FireballGainPerSpread"].BaseValue;
        await CommonActions.Apply<FireballSwarmPower>(choiceContext, Owner.Creature, this, gainPerSpread * spreadCount);
    }

    protected override void OnUpgrade()
    {
        DynamicVars["FireballGainPerSpread"].UpgradeValueBy(1m);
    }
}
