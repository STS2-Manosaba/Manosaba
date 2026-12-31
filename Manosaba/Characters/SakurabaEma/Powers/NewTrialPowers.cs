using Manosaba.Compatibility;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using Manosaba.Characters.Common.Powers;

namespace manosaba.Characters.SakurabaEma.Powers;

public sealed class RetrialExtraTurnPower : PathCustomPowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool ShouldTakeExtraTurn(Player player) => player == Owner.Player && Amount > 0;
    public override async Task AfterTakingExtraTurn(Player player)
    {
        if (player == Owner.Player)
            await PowerCmd.Decrement(this);
    }
}

public sealed class ScabbardPower : PathCustomPowerModel, IHpLostAfterOstyModifier
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    protected override IEnumerable<DynamicVar> CanonicalVars =>
        [new DynamicVar("DamageCap", 10m), new DynamicVar("ImpulseCap", 5m)];
    internal decimal ImpulseCap => DynamicVars["ImpulseCap"].BaseValue;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<MurderousImpulsePower>()];
    public override decimal ModifyDamageCap(Creature? target, ValueProp props, Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)
    {
        return IsTeammateHit(target, dealer, cardSource) ? DynamicVars["DamageCap"].BaseValue : decimal.MaxValue;
    }

    public decimal ModifyHpLostAfterOstyCompat(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, bool isPreview)
    {
        return IsTeammateHit(target, dealer, cardSource) ? Math.Min(amount, Math.Max(0, Owner.CurrentHp - 1)) : amount;
    }

    private bool IsTeammateHit(Creature? target, Creature? dealer, CardModel? cardSource)
    {
        var attacker = dealer?.Player ?? cardSource?.Owner;
        return target == Owner && attacker != null && attacker != Owner.Player && attacker.Creature.Side == Owner.Side;
    }
}
