using BaseLib.Extensions;
using BaseLib.Utils;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Manosaba.Characters.HasumiLeia.Powers;

public sealed class DefensiveStanceReductionPower : PathCustomPowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props, Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        _ = amount; _ = dealer; _ = cardSource; _ = cardPlay;
        if (target != Owner || Amount <= 0m || !props.IsPoweredAttack_())
            return 1m;
        return (decimal)Math.Pow(0.8d, (double)Amount);
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, MegaCrit.Sts2.Core.Entities.Players.Player player)
    {
        if (player == Owner.Player)
            await MegaCrit.Sts2.Core.Commands.PowerCmd.Remove(this);
    }
}
