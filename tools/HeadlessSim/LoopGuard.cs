using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// Card loops within one turn (user 12/24): a thin deck that redraws itself, or EgoSearch that copies itself.
/// loop_replay: a card that was played and came back to the hand may be played again (before: once per turn and card).
/// loop_guard: when the last plays changed nothing that matters, the cards of the loop are set aside for this turn, so the
/// attacks and Block left in the hand are still played instead of the turn ending at the play limit.
/// loop_cap: play limit of a turn whose plays keep making progress.
/// One instance per turn; shared by the simulator, the autopilot and the AI teammate.
/// </summary>
sealed class LoopGuard
{
    const int Window = 10, BaseCap = 40;
    readonly Policy policy;
    readonly Player player;
    readonly ICombatState combat;
    readonly HashSet<CardModel> tried;
    readonly HashSet<Type> aside = new();
    readonly List<(Type type, State after)> log = new();
    int asks;
    bool closed;
    public int Plays => log.Count;
    public int Stops { get; private set; }

    readonly record struct State(double Enemy, double Block, double Mul, double Strength, int Energy);

    public LoopGuard(Policy policy, Player player, ICombatState combat, HashSet<CardModel> tried)
        => (this.policy, this.player, this.combat, this.tried) = (policy, player, combat, tried);

    State Now()
    {
        var me = player.Creature;
        var pcs = player.PlayerCombatState;
        return new(combat.Enemies.Where(e => e.IsAlive).Sum(e => (double)(e.CurrentHp + e.Block)),
            Math.Min(me.Block, Policy.IncomingDamage(player, combat)),
            Policy.MajokaMultiplier(me), Policy.OwnerStrengthOf(me), pcs?.Energy ?? 0);
    }

    /// <summary>Call before each choice. False = the play limit of this turn is reached.</summary>
    public bool Next()
    {
        double cap = policy["loop_guard"] > 0 ? Math.Max(BaseCap, policy["loop_cap"]) : BaseCap;
        if (++asks > cap) return false;
        if (policy["loop_guard"] <= 0) return true;
        if (log.Count >= policy["loop_from"] && log.Count > Window)
        {
            var old = log[^(Window + 1)].after;
            var now = log[^1].after;
            bool progress = now.Enemy < old.Enemy - 0.5 || now.Block > old.Block + 0.5 || now.Mul >= old.Mul + policy["loop_mul"]
                            || now.Strength > old.Strength || now.Energy > old.Energy;
            // the last plays of the turn belong to what is left in the hand, unless the loop itself is killing the enemies
            bool closing = asks >= cap - 15 && !closed && now.Enemy >= old.Enemy - 0.5;
            closed |= closing;
            if (!progress || closing)
            {
                var last = log.TakeLast(Window).GroupBy(x => x.type).ToList();
                var engine = last.Where(g => g.Count() >= 3).Select(g => g.Key).ToList();
                foreach (var t in engine.Count > 0 ? engine : last.Select(g => g.Key).ToList()) aside.Add(t);
                Stops++;
                if (Policy.Trace) Console.WriteLine($"      [loop] no progress after {log.Count} plays, set aside [{string.Join(", ", aside.Select(t => t.Name))}]");
                log.Add((typeof(LoopGuard), now));   // new window for what is left
                for (int i = 0; i < Window; i++) log.Add((typeof(LoopGuard), now with { Enemy = double.MaxValue }));
            }
        }
        if (aside.Count > 0 && player.PlayerCombatState is { } pcs)
            foreach (var c in pcs.Hand.Cards) if (aside.Contains(c.GetType())) tried.Add(c);
        return true;
    }

    /// <summary>Call after a card was played and all actions finished; played = the game accepted the play.</summary>
    public void Played(CardModel card, bool played)
    {
        var now = Now();
        // a play that fizzled leaves the card in the hand and nothing changed: never offer it again
        bool fizzled = !played || player.PlayerCombatState?.Hand.Cards.Contains(card) == true && log.Count > 0 && log[^1].after == now;
        if (!fizzled && policy["loop_replay"] > 0 && !aside.Contains(card.GetType())) tried.Remove(card);
        log.Add((card.GetType(), now));
    }
}
