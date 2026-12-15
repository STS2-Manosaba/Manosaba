using BaseLib.Utils;
using manosaba.Characters.HasumiLeia;
using Manosaba.Characters.HasumiLeia.Powers;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;

namespace Manosaba.Characters.HasumiLeia.Cards;

[Pool(typeof(TokenCardPool))]
public sealed class TheIdolOfTheStage : PathCustomCardModel
{
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<TheIdolOfTheStagePower>()];

    public TheIdolOfTheStage() : base(3, CardType.Power, CardRarity.Ancient, TargetType.Self, false) { }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        TheIdolOfTheStagePower? power = await CommonActions.Apply<TheIdolOfTheStagePower>(choiceContext, Owner.Creature, this, 1m, silent: true);
        if (IsUpgraded)
            power?.Upgrade();
        await PlayerCmd.GainEnergy(IsUpgraded ? 3m : 2m, Owner);
    }
}
