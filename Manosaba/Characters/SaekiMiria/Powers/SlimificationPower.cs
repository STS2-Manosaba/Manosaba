using BaseLib.Utils;
using Manosaba.Compatibility;
using Manosaba.Extensions;
using Manosaba.Characters.Common.Powers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Manosaba.Characters.SaekiMiria.Powers;

public sealed class SlimificationPower : PathCustomPowerModel, IHpLostBeforeOstyModifier
{
    private const string RegenGainVar = "RegenGain";
    private int _pendingHpLossTriggers;

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;
    public override int DisplayAmount => Amount;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<HealingPower>()];
    protected override IEnumerable<DynamicVar> CanonicalVars => [new DynamicVar(RegenGainVar, 1m)];

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        SyncVars();
        return Task.CompletedTask;
    }

    public override Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power, decimal amount, Creature? applier, CardModel? cardSource)
    {
        _ = amount;
        _ = applier;
        _ = cardSource;

        if (ReferenceEquals(power, this))
        {
            SyncVars();
        }

        return Task.CompletedTask;
    }

    public override async Task AfterDamageReceived(
        PlayerChoiceContext choiceContext,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature? dealer,
        CardModel? cardSource)
    {
        _ = dealer;

        if (target != Owner)
            return;

        if (_pendingHpLossTriggers <= 0)
            return;

        _pendingHpLossTriggers--;
        await CommonActions.Apply<HealingPower>(choiceContext, Owner, cardSource, Amount);
    }

    public decimal ModifyHpLostBeforeOstyCompat(
        Creature target,
        decimal amount,
        ValueProp props,
        Creature? dealer,
        CardModel? cardSource,
        bool isPreview)
    {
        _ = props;
        _ = dealer;
        _ = cardSource;

        // Queue only in the pass that applies the damage: previews and beta's VFX pass (1211+) must not queue triggers.
        if (!isPreview && target == Owner && amount > 0m && DamageHitGate.IsLive(target))
        {
            _pendingHpLossTriggers++;
        }

        return amount;
    }

    private void SyncVars()
    {
        if (DynamicVars.TryGetValue(RegenGainVar, out DynamicVar? regenGain))
        {
            regenGain.BaseValue = Amount;
        }
    }
}
