using BaseLib.Utils;
using BaseLib.Abstracts;
using Manosaba.Characters.Common.Powers;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace manosaba.Characters.HasumiLeia.Relics;

// Temporary implementation name until the relic's final name and artwork are chosen.
[Pool(typeof(HasumiLeiaRelicPool))]
public sealed class TemporaryLeiaPerformanceRelic : PathCustomRelicModel
{
    private const decimal OffenseMajoka = 5m;
    private const decimal DefenseMajoka = 5m;
    private const decimal ExclusionMajoka = 3m;

    private readonly Dictionary<Creature, decimal> _directAttackDamage = [];
    private readonly Dictionary<Creature, decimal> _blockedDamage = [];
    private bool _soloEnemyAttackWentUnblocked;

    public override RelicRarity Rarity => RelicRarity.Starter;

    public override Task BeforeCombatStart()
    {
        ResetCombatState();
        return Task.CompletedTask;
    }

    public override Task AfterDamageGiven(
        PlayerChoiceContext context,
        Creature? dealer,
        DamageResult result,
        ValueProp props,
        Creature target,
        CardModel? cardSource)
    {
        _ = context;

        if (!IsMultiplayer || !IsDirectPlayerAttack(dealer, result, props, target, cardSource))
        {
            return Task.CompletedTask;
        }

        Creature attacker = dealer ?? cardSource!.Owner!.Creature;
        AddAmount(_directAttackDamage, attacker, result.TotalDamage);
        return Task.CompletedTask;
    }

    public override Task AfterDamageReceived(
        PlayerChoiceContext context,
        Creature target,
        DamageResult result,
        ValueProp props,
        Creature? dealer,
        CardModel? cardSource)
    {
        _ = context;
        _ = cardSource;

        if (!IsDirectEnemyAttack(dealer, result, props, target))
        {
            return Task.CompletedTask;
        }

        if (IsMultiplayer)
        {
            AddAmount(_blockedDamage, target, result.BlockedDamage);
        }
        else if (target == Owner.Creature && result.UnblockedDamage > 0m)
        {
            _soloEnemyAttackWentUnblocked = true;
        }

        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay cardPlay)
    {
        if (!IsMultiplayer || cardPlay.Card.TargetType != TargetType.AnyPlayer)
        {
            return;
        }

        Creature? source = cardPlay.Card.Owner?.Creature;
        Creature? target = cardPlay.Target;
        if (source == null || target == null || !source.IsPlayer || !target.IsPlayer
            || source == Owner.Creature || target == Owner.Creature)
        {
            return;
        }

        await GrantMajoka(context, ExclusionMajoka);
    }

    public override async Task AfterPotionUsed(PotionModel potion, Creature? target)
    {
        if (!IsMultiplayer || potion.TargetType != TargetType.AnyPlayer)
        {
            return;
        }

        Creature? source = potion.Owner?.Creature;
        if (source == null || target == null || !source.IsPlayer || !target.IsPlayer
            || source == Owner.Creature || target == Owner.Creature)
        {
            return;
        }

        await GrantMajoka(new ThrowingPlayerChoiceContext(), ExclusionMajoka);
    }

    public override async Task AfterSideTurnEnd(
        PlayerChoiceContext context,
        CombatSide side,
        IEnumerable<Creature> creatures)
    {
        _ = creatures;

        if (side == Owner.Creature.Side)
        {
            if (IsMultiplayer)
            {
                await EvaluateMultiplayerOffense(context);
            }

            _directAttackDamage.Clear();
            return;
        }

        if (IsMultiplayer)
        {
            await EvaluateMultiplayerDefense(context);
        }
        else if (_soloEnemyAttackWentUnblocked)
        {
            await GrantMajoka(context, DefenseMajoka);
        }

        _blockedDamage.Clear();
        _soloEnemyAttackWentUnblocked = false;
    }

    private async Task EvaluateMultiplayerOffense(PlayerChoiceContext context)
    {
        decimal leiaDamage = GetAmount(_directAttackDamage, Owner.Creature);
        decimal highestOtherDamage = _directAttackDamage
            .Where(pair => pair.Key != Owner.Creature && pair.Key.IsPlayer)
            .Select(pair => pair.Value)
            .DefaultIfEmpty(0m)
            .Max();

        if (highestOtherDamage > 0m && highestOtherDamage > leiaDamage)
        {
            await GrantMajoka(context, OffenseMajoka);
        }
    }

    private async Task EvaluateMultiplayerDefense(PlayerChoiceContext context)
    {
        decimal leiaBlockedDamage = GetAmount(_blockedDamage, Owner.Creature);
        decimal highestOtherBlockedDamage = _blockedDamage
            .Where(pair => pair.Key != Owner.Creature && pair.Key.IsPlayer)
            .Select(pair => pair.Value)
            .DefaultIfEmpty(0m)
            .Max();

        if (highestOtherBlockedDamage > 0m && highestOtherBlockedDamage > leiaBlockedDamage)
        {
            await GrantMajoka(context, DefenseMajoka);
        }
    }

    private async Task GrantMajoka(PlayerChoiceContext context, decimal amount)
    {
        Flash();
        await CommonActions.Apply<MajokaPower>(context, Owner.Creature, null, amount);
    }

    private bool IsMultiplayer => (Owner.Creature.CombatState?.Players.Count ?? 0) > 1;

    private static bool IsDirectPlayerAttack(
        Creature? dealer,
        DamageResult result,
        ValueProp props,
        Creature target,
        CardModel? cardSource)
    {
        Creature? attacker = dealer ?? cardSource?.Owner?.Creature;
        return attacker?.IsPlayer == true
            && target.IsPlayer == false
            && cardSource?.Type == CardType.Attack
            && props.HasFlag(ValueProp.Move)
            && !props.HasFlag(ValueProp.Unpowered)
            && result.TotalDamage > 0m;
    }

    private static bool IsDirectEnemyAttack(
        Creature? dealer,
        DamageResult result,
        ValueProp props,
        Creature target)
    {
        return dealer?.IsPlayer != true
            && target.IsPlayer
            && props.HasFlag(ValueProp.Move)
            && !props.HasFlag(ValueProp.Unpowered)
            && result.TotalDamage > 0m;
    }

    private static void AddAmount(Dictionary<Creature, decimal> amounts, Creature creature, decimal amount)
    {
        if (amount > 0m)
        {
            amounts[creature] = GetAmount(amounts, creature) + amount;
        }
    }

    private static decimal GetAmount(Dictionary<Creature, decimal> amounts, Creature creature) =>
        amounts.TryGetValue(creature, out decimal amount) ? amount : 0m;

    private void ResetCombatState()
    {
        _directAttackDamage.Clear();
        _blockedDamage.Clear();
        _soloEnemyAttackWentUnblocked = false;
    }
}
