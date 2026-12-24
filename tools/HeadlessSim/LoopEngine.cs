using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// loop_engine: can the cards still in the cycle draw and pay for themselves this turn, and if so, play the engine first.
/// Per card: E = energy gained - cost, D = cards drawn, S = statuses it adds to the discard pile. The engine closes when
/// sum(D) >= number of engine cards + statuses, sum(E) >= 0, and the cards that cannot be played fit in the hand next to it.
/// </summary>
static class LoopEngine
{
    static int Amt(Creature c, string n) => c.Powers.FirstOrDefault(p => p.GetType().Name == n)?.Amount ?? 0;
    static readonly HashSet<string> Draws = new()
    {
        "SleepingPill", "WorldVanquisher", "YukiBackflip", "PiercingDeathSpear",
        "Suspicion", "MealWithReward", "Thrifty", "DreamsInjuredWings",
        "Question", "HirosPen", "NanokaIsARobot", "SearchSakurabaEma", "SuspiciousIWasntInvited",
        "MysteriousCatHeadwear", "MysteriousCatTop", "CybercatSkirt", "SimultaneousViewing",
    };
    static readonly HashSet<string> Present = new() { "PresentEvidence", "EvidenceStrike", "Rebuttal", "InformationSharing", "FaceInCourt", "WitchHammer" };

    public readonly record struct Net(double E, double D, double S);

    /// <summary>What one play does to energy and hand; null = the card leaves the cycle or cannot be played now.</summary>
    public static Net? Of(CardModel c, Player p, int fans, bool live)
    {
        if (c.Type is CardType.Status or CardType.Curse or CardType.Power || c.Keywords.Contains(CardKeyword.Unplayable) || c.Keywords.Contains(CardKeyword.Exhaust)
            || c.EnergyCost.CostsX) return null;   // Ethereal (Hex) cards still cycle within the turn
        string n = c.GetType().Name;
        double cost = Math.Max(0, c.EnergyCost.GetResolved()), d = 0, e = 0, s = 0;
        if (Draws.Contains(n)) d = Policy.Var(c, "Cards");
        if (Present.Contains(n)) d = 1;   // a testimony or the pen
        if (n == "EnoughRedTape") d = 3;   // three testimonies
        switch (n)
        {
            case "Suspicion": e = Policy.Var(c, "Energy"); s = 1; break;
            case "MealWithReward": s = 1; break;
            case "Flop": e = Policy.Var(c, "Energy"); break;
            case "MiriaPuppet": d = 1; break;
            case "PhoneLiveStream": d = c.IsUpgraded ? 1 : 0; break;
            case "MysteriousCatPants": d = fans * Policy.Var(c, "Cards"); e = fans; break;
            case "MysteriousCatShoes": e = live ? 1 : 0; break;
            case "EvidenceStrike": e = 1; break;   // the LivingPage pays it back from 3 Vulnerable on
            case "SimultaneousViewing": if (!live) d = 0; break;
        }
        int r = 0; try { r = c.BaseReplayCount; } catch { }
        return new Net(e * (1 + r) - cost, d * (1 + r), s * (1 + r));
    }

    public static bool IsEngine(Net n) => n.D >= 2 || n.E >= 0 && n.D >= 1 || n.E > 0;

    /// <summary>Largest set of engine cards that pays and draws for itself; empty = none. slack = cards drawn beyond the engine per cycle.</summary>
    public static (List<CardModel> set, double slack, double energy) Closed(IEnumerable<CardModel> cards, Player p, int fans, bool live)
    {
        var all = cards.Select(c => (c, n: Of(c, p, fans, live))).Where(x => x.n is { } n && IsEngine(n)).Select(x => (x.c, n: x.n!.Value)).ToList();
        // Thrifty: the only card that removes the statuses of the Hanna engine; costs 1, draws 1
        foreach (var t in cards.Where(c => c.GetType().Name == "Thrifty")) if (Of(t, p, fans, live) is { } tn && all.Any(x => x.n.S > 0)) all.Add((t, tn));
        double Score() => all.Sum(x => x.n.D - 1 - x.n.S);
        while (all.Count > 0 && all.Sum(x => x.n.E) < 0)
        {
            // drop what costs most per card drawn; a card that gives energy last
            var w = all.OrderBy(x => x.n.E + 0.6 * (x.n.D - 1 - x.n.S)).First();
            all.Remove(w);
        }
        double sl = Score();
        while (sl < 0)
        {
            // energy cards beyond the draw: drop the ones not needed
            var w = all.Where(x => x.n.D - 1 - x.n.S < 0 && all.Sum(y => y.n.E) - x.n.E >= 0).OrderBy(x => x.n.D).ToList();
            if (w.Count == 0) return (new(), 0, 0);
            all.Remove(w[0]); sl = Score();
        }
        // a card does not draw itself: at least two of them have to draw
        if (all.Count(x => x.n.D > 0) < 2) return (new(), 0, 0);
        return (all.Select(x => x.c).ToList(), sl, all.Sum(x => x.n.E));
    }

    static bool Dead(CardModel c) => c.Type is CardType.Status or CardType.Curse || c.Keywords.Contains(CardKeyword.Unplayable);

    public static (int fans, bool live) Coco(Player player, ICombatState combat) =>
        (combat.Enemies.Count(e => e.IsAlive && Amt(e, "FanPower") > 0), Amt(player.Creature, "LiveStreamModePower") > 0);

    static int Rest(List<CardModel> all, List<CardModel> set)
    {
        bool thrifty = set.Any(c => c.GetType().Name == "Thrifty");
        return all.Count(c => !set.Contains(c) && c.Type != CardType.Power && !(thrifty && c.Type == CardType.Status) && !c.Keywords.Contains(CardKeyword.Exhaust));
    }

    /// <summary>Next engine card to play before the normal plan; null = let the plan choose.</summary>
    public static (CardModel card, Creature? target)? First(Policy pol, Player player, ICombatState combat, int turn, ISet<CardModel> tried)
    {
        if (pol["loop_engine"] <= 0 || player.PlayerCombatState is not { } pcs) return null;
        string ch = player.Character?.GetType().Name ?? "";
        if (ch is not ("TonoHanna" or "SakurabaEma" or "SawatariCoco")) return null;
        var hand = pcs.Hand.Cards.ToList(); var piles = pcs.DrawPile.Cards.Concat(pcs.DiscardPile.Cards).ToList();
        var all = hand.Concat(piles).ToList();
        var (fans, live) = ch == "SawatariCoco" ? Coco(player, combat) : (0, false);
        var (set, slack, _) = Closed(all, player, fans, live);
        int rest = set.Count == 0 ? 99 : Rest(all, set);
        if (rest > pol["loop_dead"] + slack)
        {
            // hanna_meal: outside a loop MealWithReward / Suspicion are still draw for 0 energy, first in the turn
            if (pol["hanna_meal"] > 0 && ch == "TonoHanna" && piles.Any(c => !Dead(c)))
                foreach (var c in hand.Where(c => !tried.Contains(c) && c.CanPlay(out _, out _)))
                {
                    string nm = c.GetType().Name;
                    if (nm == "Suspicion" && hand.Count <= 10 || nm == "MealWithReward" && hand.Count - 1 + Policy.Var(c, "Cards") <= 10
                        && pcs.Energy + hand.Count(k => k != c && k.EnergyCost.GetResolved() <= 0 && !Dead(k)) >= 2) return (c, null);
                }
            return null;
        }
        // payoff cards of the hand go back into the cycle as soon as the energy left still pays for the engine
        int reserve = set.Any(c => Math.Max(0, c.EnergyCost.GetResolved()) > 0) ? 1 : 0;
        var pay = hand.Where(c => !set.Contains(c) && !tried.Contains(c) && c.Type is not (CardType.Status or CardType.Curse) && c.CanPlay(out _, out _)
            && (c.EnergyCost.GetResolved() <= 0 && !c.EnergyCost.CostsX || !c.EnergyCost.CostsX && c.EnergyCost.GetResolved() + reserve <= pcs.Energy)).ToHashSet();
        // ...but only as many as the surplus draw of a cycle brings back: the rest stays in the hand, out of the cycle
        bool canDraw = hand.Any(c => set.Contains(c) && !tried.Contains(c) && c.CanPlay(out _, out _) && Of(c, player, fans, live) is { D: > 0 });
        int cycling = piles.Count(c => !set.Contains(c) && !Dead(c) && c.Type != CardType.Power && !c.Keywords.Contains(CardKeyword.Exhaust));
        if (canDraw && piles.Any(c => !Dead(c)) && cycling >= Math.Max(1, slack - pol["loop_pay"])) pay.RemoveWhere(c => c.Type != CardType.Power && !c.Keywords.Contains(CardKeyword.Exhaust));
        if (canDraw && player.Creature.Block >= Policy.IncomingDamage(player, combat) && pay.Any(c => c.Type != CardType.Skill || Policy.Var(c, "Block") <= 0))
            pay.RemoveWhere(c => c.Type == CardType.Skill && Policy.Var(c, "Block") > 0 && c.GetType().Name != "NoahPuppet");
        if (pay.Count > 0)
        {
            var not = new HashSet<CardModel>(tried); foreach (var c in hand) if (!pay.Contains(c)) not.Add(c);
            if (pol.ChooseCard(player, combat, turn, not) is { } pk) return pk;
        }
        int useful = piles.Count(c => !Dead(c)), statuses = hand.Count(c => c.Type == CardType.Status), energy = pcs.Energy;
        (CardModel c, double v)? best = null;
        foreach (var c in hand)
        {
            if (tried.Contains(c) || !set.Contains(c) || !c.CanPlay(out _, out _) || Of(c, player, fans, live) is not { } n) continue;
            string nm = c.GetType().Name;
            if (nm is "EvidenceStrike" or "Rebuttal" or "PiercingDeathSpear" or "PresentEvidence" or "EnoughRedTape") continue;   // the plan picks the target / the evidence
            double v;
            if (n.D <= 0) v = n.E > 0 ? 5 : -1;   // pure energy: at once, it has to be in the discard pile to come back
            else
            {
                if (useful == 0) v = n.E > 0 && energy <= 1 ? 1 : -1;
                else if (hand.Count - 1 + Math.Min(n.D, piles.Count) > 10 && nm != "Thrifty") v = -1;
                else v = 1 + n.E + 0.5 * Math.Min(n.D, useful) - (n.D > useful + 1 ? 0.5 : 0);
                if (nm == "Thrifty") v = statuses >= 2 || statuses >= 1 && hand.Count >= 7 ? 6 : statuses >= 1 ? 0.2 : -1;
                if (nm == "SimultaneousViewing" && useful > 0) v += 2;
            }
            if (v > 0 && (best == null || v > best.Value.v)) best = (c, v);
        }
        if (best == null) return null;
        if (Policy.Trace) Console.WriteLine($"      [loopeng] {set.Count} cards, slack {slack:F0}, rest {rest}, useful {useful}");
        return (best.Value.c, null);
    }

    /// <summary>Is the whole cycle already a loop (nothing to gain from SlayTheSpireIi)?</summary>
    public static bool Looping(Policy pol, List<CardModel> all, Player player, ICombatState combat)
    {
        var (set, slack, _) = Closed(all, player, Math.Max(1, Coco(player, combat).fans), true);
        return set.Count > 0 && Rest(all, set) <= pol["loop_dead"] + slack;
    }

    /// <summary>SlayTheSpireIi: the cards to keep when n of them can form a closed engine with something to loop for; null = no loop.</summary>
    public static List<CardModel>? Keep(Policy pol, List<CardModel> all, int n, Player player, ICombatState combat)
    {
        var cand = all.Select(c => (c, n: Of(c, player, 1, true))).Where(x => x.n is { } k && (IsEngine(k) || k.D >= 1)).Select(x => (x.c, n: x.n!.Value))
            .OrderByDescending(x => x.n.E + 0.6 * (x.n.D - 1)).Take(13).ToList();
        List<(CardModel c, Net n)>? best = null; double bv = 0;
        for (int m = 1; m < 1 << cand.Count; m++)
        {
            int k = System.Numerics.BitOperations.PopCount((uint)m);
            if (k < 2 || k > n - 1) continue;
            var q = cand.Where((_, i) => (m >> i & 1) != 0).ToList();
            double e = q.Sum(x => x.n.E), d = q.Sum(x => x.n.D - 1);
            if (e < 0 || d < 0 || q.Count(x => x.n.D > 0) < 2) continue;
            double v = 10 + 1.5 * Math.Min(3, d) + 1.5 * Math.Min(3, e) - 0.5 * k;
            if (v > bv) { bv = v; best = q; }
        }
        if (best == null) return null;
        var keep = best.Select(x => x.c).ToList();
        if (pol["coco_spire_strict"] > 0)
        {
            // the kept cards need a finisher and Block of their own: without them the rest of the fight has neither
            foreach (var pick in new[] { all.FirstOrDefault(c => c.GetType().Name == "PunkCatTop" && !keep.Contains(c)),
                keep.Any(c => Policy.Var(c, "Block") + Policy.Var(c, "CalculatedBlock") > 0) ? null
                    : all.Where(c => !keep.Contains(c) && c.Type == CardType.Skill && !c.Keywords.Contains(CardKeyword.Exhaust)).OrderByDescending(c => Policy.Var(c, "Block") + Policy.Var(c, "CalculatedBlock")).FirstOrDefault(c => Policy.Var(c, "Block") + Policy.Var(c, "CalculatedBlock") > 0) })
                if (pick != null && keep.Count < n) keep.Add(pick);
            if (!keep.Any(c => c.GetType().Name == "PunkCatTop") || !keep.Any(c => Policy.Var(c, "Block") + Policy.Var(c, "CalculatedBlock") > 0)) return null;
        }
        foreach (var c in pol.SpireRank(all.Where(c => !keep.Contains(c)).ToList(), player, combat)) { if (keep.Count >= n) break; keep.Add(c); }
        return keep.Count == n ? keep : null;
    }
}
