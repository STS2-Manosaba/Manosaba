using System.Linq;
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
public class Flaming : ShitoAlisaCardModel
{
    private const int energyCost = 2;
    private const CardType type = CardType.Skill;
    private const CardRarity rarity = CardRarity.Uncommon;
    private const TargetType targetType = TargetType.AllEnemies;
    private const bool shouldShowInCardLibrary = true;

    protected override IEnumerable<DynamicVar> CanonicalVars => Vars(new PowerVar<BurnPower>(3m), new PowerVar<BlazingPower>(1m));
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<BurnPower>(), HoverTipFactory.FromPower<FireballSwarmPower>(), HoverTipFactory.FromPower<BlazingPower>()];

    public Flaming() : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (CombatState == null)
            return;

        decimal stacks = DynamicVars["BurnPower"].BaseValue;
        foreach (Creature e in CombatState.GetOpponentsOf(Owner.Creature).Where(e => e.IsAlive && e.IsHittable).ToList())
            await CommonActions.Apply<BurnPower>(choiceContext, e, this, stacks);
        await CommonActions.Apply<FireballSwarmPower>(choiceContext, Owner.Creature, this, 1m);
        await CommonActions.Apply<BlazingPower>(choiceContext, Owner.Creature, this, DynamicVars["BlazingPower"].BaseValue);
    }

    protected override void OnUpgrade()
    {
        DynamicVars["BurnPower"].UpgradeValueBy(2m);
    }
}
