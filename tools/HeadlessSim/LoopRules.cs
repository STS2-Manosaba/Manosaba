using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>Which card keeps a card loop going; null = leave the choice to the normal plan. The normal plan still picks the target.</summary>
static class LoopRules
{
    static int Stance(CardModel c) => c.GetType().Name switch { "StrikeTen" => 3, "StrikeJin" => 2, "StrikeChi" => 1, _ => 0 };
    static bool Has(Creature c, string p) => c.Powers.Any(x => x.GetType().Name == p);
    static double Draw(CardModel c) => Policy.LoopDraw(c);

    /// <summary>
    /// Hiro: Flux gives 1 Energy whenever the stance changes, so StrikeTen / StrikeJin / StrikeChi (1 Energy, draw 1 / 2 / 1) are free
    /// as long as each one differs from the current stance: alternate them, never two of the same stance in a row, and put Flux down first.
    /// </summary>
    public static CardModel? Hiro(Policy p, Player player, ICombatState combat, ISet<CardModel> tried)
    {
        if (player.PlayerCombatState is not { } pcs) return null;
        var me = player.Creature;
        var hand = pcs.Hand.Cards.Where(c => !tried.Contains(c) && c.CanPlay(out _, out _)).ToList();
        int E = pcs.Energy, now = Has(me, "HighStancePower") ? 3 : Has(me, "MidStancePower") ? 2 : Has(me, "LowStancePower") ? 1 : 0;
        int Cost(CardModel c) => Math.Max(0, c.EnergyCost.GetResolved());
        bool Free(CardModel c) => Cost(c) == 0 && !c.EnergyCost.CostsX;
        if (!Has(me, "FluxPower"))
        {
            var flux = hand.FirstOrDefault(c => c.GetType().Name == "Flux");
            if (flux == null) return null;
            var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
            var strikes = all.Where(c => Stance(c) > 0).ToList();
            int circ = all.Count(c => c.Type != CardType.Power && !c.Keywords.Contains(CardKeyword.Exhaust) && !c.Keywords.Contains(CardKeyword.Ethereal));
            if (strikes.Select(Stance).Distinct().Count() < 2 || circ > strikes.Count * p["hiro_loop_n"]) return null;
            int left = E - Cost(flux);
            // the loop starts at once, or this turn can be spent on setting it up
            bool starts = left >= 1 && hand.Any(c => Stance(c) > 0 && Stance(c) != now);
            double hit = Math.Max(0, Policy.IncomingDamage(player, combat) - me.Block);
            return starts || hit < p["hiro_loop_hp"] * me.CurrentHp ? flux : null;
        }
        if (E < 1) return null;
        var st = hand.Where(c => Stance(c) > 0 && Cost(c) <= E).ToList();
        if (st.Count == 0) return null;
        bool room = pcs.Hand.Cards.Count <= 10;
        // free draws first
        if (room && hand.Where(c => Free(c) && Stance(c) == 0 && Draw(c) > 0).OrderByDescending(Draw).FirstOrDefault() is { } fd) return fd;
        bool Follow(CardModel c) => st.Any(k => k != c && Stance(k) != Stance(c));
        double hitNow = Policy.IncomingDamage(player, combat) - me.Block;
        double Score(CardModel c) => Draw(c) + (Follow(c) ? 2 : 0) + 0.3 * st.Count(k => Stance(k) == Stance(c)) + 0.01 * Policy.LoopVar(c, "Damage")
            + (hitNow > 0 ? 0.04 * Math.Min(hitNow, Policy.LoopVar(c, "Block")) : 0);
        var sw = st.Where(c => Stance(c) != now || Free(c)).OrderByDescending(Score).FirstOrDefault();
        if (sw != null)
        {
            // Majoka and other free cards go in while the next strike is already in the hand
            if (Follow(sw) && hand.FirstOrDefault(c => c.GetType().Name.StartsWith("Trauma") && Free(c)) is { } tr) return tr;
            return sw;
        }
        // only strikes of the current stance: pay one Energy for the draw if one is left for the next switch
        return E >= 2 ? st.OrderByDescending(Score).First() : null;
    }

    /// <summary>
    /// Any character: 0-cost cards that draw (upgraded SleepingPill, WorldVanquisher, TrustingLeap...) in a deck that fits the hand.
    /// Setup: draw first, then the paid draw cards. Once the draw pile is empty a draw brings back what lies in the discard pile, so a
    /// 0-cost payoff is played only while the next draw card still fetches everything (discarded cards below its draw) - this never strands.
    /// </summary>
    public static CardModel? Engine(Policy p, Player player, ICombatState combat, ISet<CardModel> tried)
    {
        if (player.PlayerCombatState is not { } pcs || Has(player.Creature, "NoDrawPower") || Has(player.Creature, "SlothPower")
            || player.Relics.Any(r => r.GetType().Name is "Fiddle" or "VelvetChoker")) return null;
        var me = player.Creature;
        int Cost(CardModel c) => Math.Max(0, c.EnergyCost.GetResolved());
        bool Free(CardModel c) => !c.EnergyCost.CostsX && Cost(c) == 0;
        bool Leaves(CardModel c) => c.Type == CardType.Power || c.Keywords.Contains(CardKeyword.Exhaust) || c.Keywords.Contains(CardKeyword.Ethereal);
        bool Eng(CardModel c) => Free(c) && !Leaves(c) && Draw(c) > 0;
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
        var eng = all.Where(Eng).ToList();
        if (eng.Count < 2 || all.Count(c => !Leaves(c)) > p["loop_engine_n"]) return null;
        var hand = pcs.Hand.Cards.Where(c => !tried.Contains(c) && c.CanPlay(out _, out _)).ToList();
        var mine = hand.Where(Eng).OrderByDescending(Draw).ToList();
        bool wv = p.WvLeft(player) > 0;
        if (pcs.DrawPile.Cards.Count > 0)
        {
            // paid draw cards first: what is played now lies in the discard pile when the draw pile runs out, and the loop then needs its free cards in the hand
            if (p["loop_engine_d"] >= 2 && hand.Where(c => !c.EnergyCost.CostsX && Cost(c) > 0 && c.Type == CardType.Skill && Draw(c) >= 2 && !Leaves(c)
                && pcs.Hand.Cards.Count - 1 + Draw(c) <= 10).OrderByDescending(c => Draw(c) / Cost(c)).FirstOrDefault() is { } paid) return paid;
            if (hand.Where(c => Free(c) && Draw(c) > 0).OrderByDescending(Draw).FirstOrDefault() is { } fd) return fd;
            return pcs.Hand.Cards.Count < 10 ? hand.Where(c => !c.EnergyCost.CostsX && c.Type == CardType.Skill && Draw(c) >= 2 && Cost(c) <= 1 && !Leaves(c)).OrderByDescending(Draw).FirstOrDefault() : null;
        }
        if (mine.Count == 0) return null;
        int disc = pcs.DiscardPile.Cards.Count;
        bool engBack = pcs.DiscardPile.Cards.Any(Eng);
        bool slam = hand.Any(c => c.GetType().Name == "BodySlam" && Free(c)) || all.Any(c => c.GetType().Name == "BodySlam" && Free(c));
        double need = combat.Enemies.Where(e => e.IsAlive).Sum(e => e.CurrentHp + e.Block), hit = Policy.IncomingDamage(player, combat) - me.Block;
        double Pay(CardModel c)
        {
            if (!Free(c) || Draw(c) > 0 || Leaves(c)) return 0;
            double doom = Policy.LoopVar(c, "DoomPower"), mk = Policy.MajokaGain(c);
            if (doom > 0 && me.Powers.Where(x => x.GetType().Name == "DoomPower").Sum(x => x.Amount) + doom >= me.CurrentHp - 1) return 0;
            if (wv && mk > 0) return 100 + mk;
            if (Policy.LoopVar(c, "PoisonPower") > 0) return 0;
            if (c.GetType().Name == "BodySlam") return Math.Min(need, me.Block);
            if (c.Type == CardType.Attack) return Math.Max(Policy.LoopVar(c, "Damage"), 1) * Policy.MajokaMultiplier(me);
            double b = Policy.LoopVar(c, "Block");
            if (b > 0) return slam && me.Block < need ? 2 * b : hit > 0 ? Math.Min(hit, b) : 0;
            return mk > 0 ? 0.3 * mk : 0;
        }
        var pay = hand.Where(c => Pay(c) > 0).OrderByDescending(Pay).FirstOrDefault();
        // the next draw card fetches the whole discard pile and one more, and an engine card stays in reach
        if (pay != null && mine.Any(e => Draw(e) > disc && (mine.Count > 1 || engBack))) return pay;
        var next = mine.Where(e => Draw(e) >= disc && (mine.Count > 1 || engBack)).OrderBy(Draw).FirstOrDefault() ?? (disc > 0 ? mine[0] : null);
        if (next == null) return null;
        // nothing to fetch and nothing to play: only Regen (or a relic that counts skills) makes another round worth it
        return next;
    }
}
