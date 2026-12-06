using System.Linq;
using BaseLib.Utils;
using manosaba.Extensions;
using Manosaba.Characters.Common.Powers;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Manosaba.Characters.ShitoAlisa.Powers;

/// <summary>
/// Blazing (Amount = X): whenever Fireball Swarm absorbs damage, each consumed stack applies X Burn
/// to the attacker and lowers Final Countdown by 1. Every <see cref="BlastEvery"/> retaliations
/// trigger Blast: X * <see cref="BlastEvery"/> damage to all enemies.
/// </summary>
public sealed class BlazingPower : PathCustomPowerModel
{
    public const int BlastEvery = 3;

    private sealed class Data
    {
        public readonly List<(Creature? dealer, int orbs)> Pending = new();
        public int Retaliations;
    }

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    protected override IEnumerable<DynamicVar> CanonicalVars =>
    [
        new DynamicVar("BlastEvery", BlastEvery),
        new DynamicVar("Remaining", BlastEvery),
        new DynamicVar("BlastDamage", 0m),
    ];

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        [HoverTipFactory.FromPower<FireballSwarmPower>(), HoverTipFactory.FromPower<BurnPower>()];

    protected override object InitInternalData() => new Data();

    /// <summary>Called synchronously by Fireball Swarm when it absorbs damage.</summary>
    public static void NoteAbsorbed(Creature owner, Creature? dealer, int orbs)
    {
        if (owner.GetPower<BlazingPower>() is { } power && orbs > 0)
            power.GetInternalData<Data>().Pending.Add((dealer, orbs));
    }

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        SyncVars();
        return Task.CompletedTask;
    }

    public override Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power, decimal amount, Creature? applier, CardModel? cardSource)
    {
        if (power == this)
            SyncVars();
        return Task.CompletedTask;
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target, DamageResult result, ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (target == Owner)
            await Resolve(choiceContext);
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side, IEnumerable<Creature> participants)
    {
        await Resolve(choiceContext);   // safety net if a hit did not report AfterDamageReceived
    }

    private async Task Resolve(PlayerChoiceContext choiceContext)
    {
        Data data = GetInternalData<Data>();
        if (data.Pending.Count == 0)
            return;
        var pending = data.Pending.ToList();
        data.Pending.Clear();
        foreach (var (dealer, orbs) in pending)
        {
            for (int i = 0; i < orbs; i++)
            {
                if (CombatManager.Instance?.IsOverOrEnding == true || !Owner.IsAlive)
                    return;
                Flash();
                if (dealer != null && dealer != Owner && dealer.IsAlive && dealer.Side != Owner.Side)
                    await CommonActions.Apply<BurnPower>(choiceContext, dealer, null, Amount);
                await FinalCountdownPower.ReduceFromBlazing(Owner);
                data.Retaliations++;
                if (data.Retaliations % BlastEvery == 0)
                    await Blast(choiceContext);
                SyncVars();
            }
        }
    }

    private async Task Blast(PlayerChoiceContext choiceContext)
    {
        if (CombatState == null)
            return;
        decimal dmg = Amount * BlastEvery;
        foreach (Creature e in CombatState.GetOpponentsOf(Owner).Where(e => e.IsAlive && e.IsHittable).ToList())
            await CreatureCmd.Damage(choiceContext, e, dmg, ValueProp.Unpowered, Owner, null, null);
    }

    private void SyncVars()
    {
        Data data = GetInternalData<Data>();
        DynamicVars["Remaining"].BaseValue = BlastEvery - data.Retaliations % BlastEvery;
        DynamicVars["BlastDamage"].BaseValue = Amount * BlastEvery;
    }
}
