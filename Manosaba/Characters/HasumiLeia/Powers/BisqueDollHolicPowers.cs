using System.Runtime.CompilerServices;
using Manosaba.Characters.HasumiLeia.Cards;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.ValueProps;

namespace Manosaba.Characters.HasumiLeia.Powers;

internal sealed class BisqueProgress
{
    public int Exhausted;
    public bool FinalFormGranted;
    public int LastRound = -1;
    public HashSet<CardModel> CountedExhaustions { get; } = [];
}

internal static class BisqueDollHolicState
{
    private static readonly ConditionalWeakTable<ICombatState, Dictionary<ulong, BisqueProgress>> States = [];

    internal static BisqueProgress Get(ICombatState combatState, ulong playerId)
    {
        Dictionary<ulong, BisqueProgress> states = States.GetOrCreateValue(combatState);
        return states.TryGetValue(playerId, out BisqueProgress? state) ? state : states[playerId] = new();
    }

    internal static bool RecordExhaust(Player owner, CardModel card)
    {
        if (owner.Creature.CombatState is not { } combatState)
            return false;
        BisqueProgress progress = Get(combatState, owner.NetId);
        if (!progress.CountedExhaustions.Add(card))
            return false;
        progress.Exhausted++;
        return true;
    }

    internal static bool TryClaimFinalForm(ICombatState combatState, Player owner)
    {
        BisqueProgress progress = Get(combatState, owner.NetId);
        if (progress.FinalFormGranted || progress.Exhausted < 7)
            return false;
        progress.FinalFormGranted = true;
        return true;
    }
}

public class BisqueDollHolicPower : PathCustomPowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    protected override IEnumerable<DynamicVar> CanonicalVars => [new DynamicVar("Progress", 0m)];

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> creatures, ICombatState combatState)
    {
        if (side != CombatSide.Player || Owner.Player is not { } owner)
            return;
        BisqueProgress progress = BisqueDollHolicState.Get(combatState, owner.NetId);
        if (progress.LastRound == combatState.RoundNumber)
            return;
        progress.LastRound = combatState.RoundNumber;
        if (Owner.GetPower<BisqueDollHolicPower>() != this)
            return;

        int stacks = (int)Amount;
        if (stacks > 0)
            await BisqueDollHolic.ResolveForms(owner, stacks);
    }

    internal void RefreshProgress(ICombatState combatState, Player owner)
    {
        DynamicVars["Progress"].BaseValue = BisqueDollHolicState.Get(combatState, owner.NetId).Exhausted;
        InvokeDisplayAmountChanged();
    }
}

public sealed class TheIdolOfTheStagePower : PathCustomPowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    protected override IEnumerable<DynamicVar> CanonicalVars => [new BlockVar(5m, ValueProp.Move)];

    public override async Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        _ = applier;
        _ = cardSource;
        await Task.CompletedTask;
    }

    internal async Task OnCardExhausted(PlayerChoiceContext context)
    {
        Flash();
        for (int i = 0; i < (int)Amount; i++)
            await CreatureCmd.GainBlock(Owner, DynamicVars.Block, null);
        if (Owner.CombatState?.RoundNumber != _lastEnergyRound)
        {
            _lastEnergyRound = Owner.CombatState?.RoundNumber ?? _lastEnergyRound;
            _energyTriggeredStacks = 0;
        }

        if (Amount > _energyTriggeredStacks)
        {
            await PlayerCmd.GainEnergy(Amount - _energyTriggeredStacks, Owner.Player!);
            _energyTriggeredStacks = Amount;
        }
    }

    private int _lastEnergyRound = -1;
    private decimal _energyTriggeredStacks;

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> creatures, ICombatState combatState)
    {
        if (side == CombatSide.Player)
            _energyTriggeredStacks = 0;
        return Task.CompletedTask;
    }

    public void Upgrade()
    {
        DynamicVars.Block.UpgradeValueBy(2m);
        InvokeDisplayAmountChanged();
    }

    public override Task AfterCombatEnd(CombatRoom room) => PowerCmd.Remove(this);
}
