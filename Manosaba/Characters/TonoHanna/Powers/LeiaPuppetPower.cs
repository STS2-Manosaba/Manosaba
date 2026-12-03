using Manosaba.Characters.Common.Overrides;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;

namespace Manosaba.Characters.TonoHanna.Powers;

/// <summary>
/// 戰鬥結束時獲得金幣（Amount，與原版 RoyaltiesPower 相同）；
/// 並且每當擁有者打出一張人偶牌時，給予隨機敵人 <see cref="VulnerablePerPuppet"/> 層易傷（使用同步的戰鬥 RNG，多人一致）。
/// </summary>
public sealed class LeiaPuppetPower : PathCustomPowerModel
{
    public const int VulnerablePerPuppet = 2;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay cardPlay)
    {
        if (cardPlay.Card.Owner != Owner.Player || Owner.Player == null)
            return;

        if (!cardPlay.Card.Tags.Contains(ManosabaCardTags.Puppet))
            return;

        if (Owner.CombatState is not { } combat)
            return;

        List<Creature> targets = combat.HittableEnemies.ToList();
        if (targets.Count == 0)
            return;

        Creature target = targets[Owner.Player.RunState.Rng.CombatTargets.NextInt(targets.Count)];
        Flash();
        await PowerCmd.Apply<VulnerablePower>(context, target, VulnerablePerPuppet, Owner, null);
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        if (Owner.Player == null)
        {
            return Task.CompletedTask;
        }

        room.AddExtraReward(Owner.Player, new GoldReward(Amount, Owner.Player));
        return Task.CompletedTask;
    }
}
