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
    readonly HashSet<CardModel> mixed = new(), seen = new();
    int replays, mixBan;
    bool mixing, holding;
    int holdBan;
    Type? EgoType;
    /// <summary>The engine of a loop is running this turn: cards came back and were played again.</summary>
    bool LoopOn => replays >= 4;
    bool closed, toWv;
    readonly HashSet<CardModel> held = new();
    State? stopAt;
    public int Plays => log.Count;
    public int Stops { get; private set; }

    readonly record struct State(double Enemy, double Block, double Mul, double Strength, int Energy, double WvLeft, double Regen, double Res, int Koto = 0);

    public LoopGuard(Policy policy, Player player, ICombatState combat, HashSet<CardModel> tried)
        => (this.policy, this.player, this.combat, this.tried) = (policy, player, combat, tried);

    bool HasBlockHit() => player.PlayerCombatState is { } s
        && s.Hand.Cards.Concat(s.DrawPile.Cards).Concat(s.DiscardPile.Cards).Any(k => k.GetType().Name == "BodySlam");

    State Now()
    {
        var me = player.Creature;
        var pcs = player.PlayerCombatState;
        return new(combat.Enemies.Where(e => e.IsAlive).Sum(e => (double)(e.CurrentHp + e.Block)),
            // Block beyond the enemy turn is worth it only with a card that hits for it (BodySlam)
            Math.Min(me.Block, Math.Max(Policy.IncomingDamage(player, combat), policy["loop_wv"] > 0 && HasBlockHit() ? combat.Enemies.Where(e => e.IsAlive).Sum(e => e.CurrentHp + e.Block) : 0)),
            Policy.MajokaMultiplier(me), Policy.OwnerStrengthOf(me), pcs?.Energy ?? 0,
            policy["loop_wv"] > 0 ? policy.WvLeft(player) : 0,
            policy["loop_wv"] > 0 ? Math.Min(Policy.RegenOf(me), Math.Sqrt(2.0 * (me.MaxHp - me.CurrentHp)) + 1) : 0,   // n Regen heals about n*n/2
            policy["loop_res"] > 0 ? Math.Min(80, me.Powers.Where(p => p.GetType().Name is "LiveStreamModePower" or "HidingPower").Sum(p => (double)p.Amount)) : 0,
            policy["loop_mix"] > 0 ? Math.Min(Policy.KotodamaOf(player), KotoNeed()) + (SwordNeed() is > 0 and var sn ? Math.Min(sn, SwordHits()) : 0) : 0);
    }

    /// <summary>loop_mix: Kotodama that Urusai (all of it, one hit each) needs to kill what is left; 0 without Urusai.</summary>
    int KotoNeed()
    {
        if (player.PlayerCombatState is not { } s || s.Hand.Cards.Concat(s.DrawPile.Cards).Concat(s.DiscardPile.Cards).FirstOrDefault(k => k.GetType().Name == "Urusai") is not { } u) return 0;
        double hit = ((double)u.DynamicVars["Damage"].BaseValue + Policy.OwnerStrengthOf(player.Creature)) * Policy.MajokaMultiplier(player.Creature);
        return (int)Math.Ceiling(combat.Enemies.Where(e => e.IsAlive).Sum(e => (double)(e.CurrentHp + e.Block)) / Math.Max(1, Math.Floor(hit)));
    }

    CardModel? InPiles(string name) => player.PlayerCombatState is { } s ? s.Hand.Cards.Concat(s.DrawPile.Cards).Concat(s.DiscardPile.Cards).FirstOrDefault(k => k.GetType().Name == name) : null;
    /// <summary>EnergySword: one more hit for each Power played this fight, and each EgoSearch is one. Hits needed to kill the largest enemy.</summary>
    int SwordNeed()
    {
        if (InPiles("EnergySword") is not { } u || InPiles("EgoSearch") == null || player.PlayerCombatState!.Energy < 1) return 0;
        double str = Policy.OwnerStrengthOf(player.Creature), mul = Policy.MajokaMultiplier(player.Creature);
        double hp = combat.Enemies.Where(e => e.IsAlive).Select(e => (double)(e.CurrentHp + e.Block)).DefaultIfEmpty(0).Max();
        double hit = Math.Max(1, Math.Floor(((double)u.DynamicVars["ExtraDamage"].BaseValue + str) * mul));
        return Math.Max(1, (int)Math.Ceiling((hp - ((double)u.DynamicVars["Damage"].BaseValue + str) * mul) / hit));
    }
    int SwordHits() => InPiles("EnergySword") is { } u ? Policy.EnergySwordPowerHits(u) : 0;

    /// <summary>loop_mix: a card that turns the loop into damage or Majoka but draws nothing itself.</summary>
    bool Payoff(CardModel c)
    {
        if (aside.Contains(c.GetType()) || tried.Contains(c) || !c.CanPlay(out _, out _) || c.EnergyCost.CostsX) return false;
        int e = player.PlayerCombatState!.Energy, cost = Math.Max(0, c.EnergyCost.GetResolved());
        if (c.GetType().Name == "Urusai") return KotoNeed() is > 0 and var n && Policy.KotodamaOf(player) >= n;
        if (c.GetType().Name == "EnergySword" && SwordNeed() is > 0 and var h) return SwordHits() >= h;
        // Majoka still grows with every EgoSearch: attacks hit harder at the end of the turn
        if (c.Type == CardType.Attack && cost > 0 && Policy.MajokaMultiplier(player.Creature) < 3.4 && player.PlayerCombatState.Hand.Cards.Any(k => k.GetType().Name == "EgoSearch" && !aside.Contains(k.GetType()))) return false;
        if (cost > 0 && e - cost < 1) return false;   // the engine pays 1 energy for its next draw
        if (c.DynamicVars.TryGetValue("KotodamaCost", out var k) && k.BaseValue > 0 && Policy.KotodamaOf(player) < k.BaseValue + 2) return false;
        return c.Type == CardType.Attack || Policy.MajokaGain(c) > 0 && !c.DynamicVars.ContainsKey("Cards") && c.GetType().Name != "EgoSearch";
    }

    /// <summary>EgoSearch deck with enough Majoka: the last energy belongs to the attack that ends the fight.</summary>
    bool KeepEnergy(CardModel c, PlayerCombatState s) => (Policy.MajokaMultiplier(player.Creature) >= 1.8 || InPiles("EnergySword") != null && s.Hand.Cards.Concat(s.DiscardPile.Cards).Count(k => k.GetType().Name == "EgoSearch") >= 4) && InPiles("EgoSearch") != null
        && s.Energy - Math.Max(0, c.EnergyCost.GetResolved()) < 1
        && s.Hand.Cards.Concat(s.DrawPile.Cards).Concat(s.DiscardPile.Cards).Any(k => k.Type == CardType.Attack && k.GetType().Name != "SimpleSpear");

    void Unmix()
    {
        foreach (var c in mixed) if (!aside.Contains(c.GetType())) tried.Remove(c);
        mixed.Clear();
        mixing = holding = false;
    }

    /// <summary>Only this one play: the payoff cards, everything else waits.</summary>
    bool Mix()
    {
        if (policy["loop_mix"] <= 0 || !LoopOn || closed || log.Count < mixBan || player.PlayerCombatState is not { } pcs || !pcs.Hand.Cards.Any(Payoff)) return false;
        foreach (var c in pcs.Hand.Cards.Where(c => !Payoff(c) && !tried.Contains(c)).ToList()) { tried.Add(c); mixed.Add(c); }
        return mixing = true;
    }

    /// <summary>No card was picked. True = that was a payoff-only choice: ask again with the whole hand.</summary>
    public bool NoPick()
    {
        if (!mixing && !holding) return false;
        if (holding) holdBan = log.Count + 1; else mixBan = log.Count + 4;
        Unmix();
        return true;
    }

    /// <summary>Call before each choice. False = the play limit of this turn is reached.</summary>
    public bool Next()
    {
        Unmix();
        double cap = policy["loop_guard"] > 0 ? Math.Max(BaseCap, policy["loop_cap"]) : BaseCap;
        if (++asks > (toWv ? Math.Max(cap, 200) : cap)) return false;
        // WorldVanquisher wins at the end of this turn: nothing left to do
        if (policy["loop_wv"] > 0 && policy["loop_guard"] > 0 && policy.WvReady(player)) return false;
        if (policy["loop_guard"] <= 0) return true;
        // loop_again: the rest of the hand did damage since the stop (its cards are in the discard pile again): the engine may draw them back
        if (policy["loop_again"] > 0 && aside.Count > 0 && Stops < 5 && stopAt is { } sa && Now() is var cur && (cur.Enemy < sa.Enemy - 0.5 || cur.WvLeft < sa.WvLeft - 4))
        {
            foreach (var c in player.PlayerCombatState!.Hand.Cards) if (aside.Contains(c.GetType())) tried.Remove(c);
            aside.Clear(); stopAt = null;
        }
        if (log.Count >= policy["loop_from"] && log.Count > Window)
        {
            var old = log[^(Window + 1)].after;
            var now = log[^1].after;
            bool progress = now.Enemy < old.Enemy - 0.5 || now.Block > old.Block + 0.5 || now.Mul >= old.Mul + policy["loop_mul"]
                            || now.Strength > old.Strength || now.Energy > old.Energy || now.WvLeft < old.WvLeft - 4 || now.Regen > old.Regen + 0.5 || now.Res > old.Res + 0.5 || now.Koto > old.Koto;
            toWv = now.WvLeft > 0 && now.WvLeft < old.WvLeft - 4;
            // the last plays of the turn belong to what is left in the hand, unless the loop itself is killing the enemies
            bool closing = asks >= cap - 15 && !closed && !toWv && now.Enemy >= old.Enemy - 0.5;
            closed |= closing;
            if (!progress && !closing && Mix()) return true;
            if (!progress || closing)
            {
                var last = log.TakeLast(Window).GroupBy(x => x.type).ToList();
                var engine = last.Where(g => g.Count() >= 3).Select(g => g.Key).ToList();
                foreach (var t in engine.Count > 0 ? engine : last.Select(g => g.Key).ToList()) aside.Add(t);
                Stops++; stopAt = now;
                if (Policy.Trace) Console.WriteLine($"      [loop] no progress after {log.Count} plays, set aside [{string.Join(", ", aside.Select(t => t.Name))}]");
                log.Add((typeof(LoopGuard), now));   // new window for what is left
                for (int i = 0; i < Window; i++) log.Add((typeof(LoopGuard), now with { Enemy = double.MaxValue }));
            }
        }
        if (policy["loop_keep"] > 0 && SwordNeed() is > 0 and var sw && player.PlayerCombatState is { } pe)
            foreach (var c in pe.Hand.Cards.ToList())
                if (c.GetType().Name == "EnergySword" && SwordHits() >= sw && c.CanPlay(out _, out _) && log.Count >= mixBan)
                {
                    foreach (var o in pe.Hand.Cards) if (o != c && tried.Add(o)) mixed.Add(o);
                    return mixing = true;
                }
                else if (c.GetType().Name == "EnergySword" && SwordHits() < sw && pe.Hand.Cards.Any(k => k.GetType().Name == "EgoSearch" && !aside.Contains(k.GetType())) && tried.Add(c)) mixed.Add(c);
        // without a payoff that grows, EgoSearch is done once the Majoka multiplier is close to its limit
        if (policy["loop_keep"] > 0 && Policy.MajokaMultiplier(player.Creature) >= 3.4 && SwordNeed() == 0 && InPiles("WorldVanquisher") == null) aside.Add(EgoType ??= InPiles("EgoSearch")?.GetType() ?? typeof(LoopGuard));
        if (policy["loop_thin"] > 0 && player.PlayerCombatState is { } pt && LoopThin.Engine(pt, policy["loop_gap"]))
        {
            foreach (var c in pt.Hand.Cards) if ((LoopThin.Wait(c, pt, policy["loop_thin"] >= 2) || policy["loop_keep"] > 0 && LoopThin.IsThin(c) && KeepEnergy(c, pt)) && tried.Add(c)) mixed.Add(c);
            // free draws and thinning before the cards that cost energy: what they draw may be better, and a card played now is drawn again
            if (policy["loop_first"] > 0 && !mixing && log.Count < 60 && pt.Hand.Cards.Any(c => LoopThin.FreeDraw(c) && !tried.Contains(c) && !aside.Contains(c.GetType()) && c.CanPlay(out _, out _)) && holdBan <= log.Count && !LoopOn)
            {
                foreach (var c in pt.Hand.Cards) if (!LoopThin.FreeDraw(c) && !LoopThin.IsThin(c) && c.Type != CardType.Power && tried.Add(c)) mixed.Add(c);
                holding = true;
            }
        }
        if (!mixing && player.PlayerCombatState is { } ps && ps.Hand.Cards.Count >= policy["loop_mix_hand"] && Mix()) return true;
        if (policy["loop_mix"] > 0 && LoopOn && !closed && aside.Count == 0 && KotoNeed() > Policy.KotodamaOf(player) && player.PlayerCombatState is { } pu)
            foreach (var c in pu.Hand.Cards) if (c.GetType().Name == "Urusai" && tried.Add(c)) mixed.Add(c);   // spends all Kotodama: the last card of the turn
        if (aside.Count > 0 && player.PlayerCombatState is { } pcs)
            foreach (var c in pcs.Hand.Cards) if (aside.Contains(c.GetType())) tried.Add(c);
        if (policy["loop_hold"] > 0) Hold();
        return true;
    }

    /// <summary>A 0-cost card that only draws.</summary>
    bool PureDraw(CardModel c) => c.Type is CardType.Skill or CardType.Attack && c.EnergyCost.GetResolved() <= 0 && !c.EnergyCost.CostsX && Policy.Var(c, "Cards") > 0
        && Policy.Var(c, "Damage") <= 0 && Policy.Var(c, "Block") <= 0 && Policy.Var(c, "Energy") <= 0
        && (Policy.Var(c, "RegenPower") <= 0 || player.Creature.CurrentHp >= player.Creature.MaxHp);

    /// <summary>
    /// loop_hold: the piles hold nothing that could be played (only other draw cards, or cards beyond the energy): a draw card that was already played this turn
    /// waits until the payoff cards of the hand are back in the discard pile. Uses the composition of the piles only, not the order.
    /// </summary>
    void Hold()
    {
        foreach (var c in held) tried.Remove(c);
        held.Clear();
        if (player.PlayerCombatState is not { } pcs || combat.Enemies.Any(e => e.IsAlive && e.Powers.Any(p => p.GetType().Name == "StranglePower"))) return;
        var draws = pcs.Hand.Cards.Where(c => !tried.Contains(c) && PureDraw(c) && log.Any(x => x.type == c.GetType())).ToList();
        if (draws.Count == 0) return;
        double energy = pcs.Energy + pcs.Hand.Cards.Where(c => c.EnergyCost.GetResolved() <= 0 && !tried.Contains(c)).Sum(c => Policy.Var(c, "Energy"));
        bool Useful(CardModel k) => k.Type is not (CardType.Status or CardType.Curse) && !k.Keywords.Contains(CardKeyword.Unplayable) && !PureDraw(k)
            && !aside.Contains(k.GetType()) && (k.EnergyCost.CostsX ? energy > 0 : k.EnergyCost.GetResolved() <= energy);
        if (pcs.DrawPile.Cards.Concat(pcs.DiscardPile.Cards).Any(Useful)) return;
        foreach (var c in draws) { held.Add(c); tried.Add(c); }
        if (Policy.Trace) Console.WriteLine($"      [loop] hold [{string.Join(", ", draws.Select(c => c.GetType().Name))}]");
    }

    /// <summary>Call after a card was played and all actions finished; played = the game accepted the play.</summary>
    public void Played(CardModel card, bool played)
    {
        var now = Now();
        // a play that fizzled leaves the card in the hand and nothing changed: never offer it again
        bool fizzled = !played || player.PlayerCombatState?.Hand.Cards.Contains(card) == true && log.Count > 0 && log[^1].after == now;
        held.Remove(card);
        if (!fizzled && policy["loop_replay"] > 0 && !aside.Contains(card.GetType())) tried.Remove(card);
        if (!seen.Add(card) || card.GetType().Name == "EgoSearch") replays++;
        log.Add((card.GetType(), now));
    }
}

/// <summary>
/// loop_thin: a deck with a loop engine (two free cards that draw and stay, or EgoSearch) is made thinner during the fight. The cards that
/// exhaust or remove cards from the hand (RapierTrick, FastForge, PaperMaking...) take the junk, never the engine or the last payoff, and wait when
/// there is no junk to take: RapierTrick has to exhaust a card, and an 8-card deck exhausted itself down to nothing.
/// </summary>
static class LoopThin
{
    static readonly HashSet<string> Forced = new() { "RapierTrick", "PaperMaking", "FastForge", "TrueGrit", "BurningPact" };

    static IEnumerable<CardModel> All(PlayerCombatState s) => s.Hand.Cards.Concat(s.DrawPile.Cards).Concat(s.DiscardPile.Cards);
    public static bool IsThin(CardModel c) => Forced.Contains(c.GetType().Name);
    static double V(CardModel c, string k) => c.DynamicVars.TryGetValue(k, out var v) ? (double)v.BaseValue : 0;
    static bool Junky(CardModel c) => c.GetType().Name != "FranticEscape" && c.Type is CardType.Status or CardType.Curse;
    public static bool FreeDraw(CardModel c) => c.GetType().Name == "EgoSearch"
        || !c.EnergyCost.CostsX && c.EnergyCost.GetResolved() <= 0 && V(c, "Cards") >= 1 && V(c, "KotodamaCost") <= 0;
    static bool Stays(CardModel c) => c.Type != CardType.Power && !c.Keywords.Contains(CardKeyword.Exhaust) && !c.Keywords.Contains(CardKeyword.Ethereal);

    /// <summary>Two free draw cards that stay in the cycle, or EgoSearch (makes two more of itself).</summary>
    public static bool Engine(PlayerCombatState s, double maxGap = 99) => (All(s).Any(c => c.GetType().Name == "EgoSearch") || All(s).Count(c => FreeDraw(c) && Stays(c)) >= 2)
        && (maxGap >= 99 || Gap(s) <= maxGap);

    /// <summary>
    /// Cards too many for the loop to start: it runs once the cards that only cost a draw fit in the hand of 5 beside one engine card plus the
    /// surplus draws of one pass, dead &lt;= 4 + sum(draws - 1). Each thinning play lowers it further.
    /// </summary>
    public static double Gap(PlayerCombatState s)
    {
        double g = -4;
        foreach (var c in All(s))
            if (c.Type != CardType.Power && (Stays(c) || Junky(c))) g += V(c, "Cards") >= 1 ? 1 - V(c, "Cards") : 1;
        return g;
    }

    /// <summary>What the card is worth to the thin deck: the lowest goes first.</summary>
    public static double Keep(CardModel c, PlayerCombatState s)
    {
        if (c.GetType().Name == "FranticEscape") return c.CombatState?.Enemies.Any(e => e.IsAlive && e.Powers.Any(p => p.GetType().Name == "SandpitPower")) == true ? 40 : -10;
        if (Junky(c)) return -10;
        string n = c.GetType().Name;
        if (n == "EnergySword" && Engine(s)) return 22;
        if (n == "SimpleSpear") return 30;
        if (n is "SSArrow" or "SSRibbon" or "SSBroom") return 6;
        if (n is "WorldVanquisher" or "EgoSearch") return 25;
        if (FreeDraw(c) && Stays(c)) return 20;
        if (Forced.Contains(n)) return All(s).Count(k => Junk(k, s)) > 2 ? 15 : 3;
        if (Policy.MajokaGain(c) > 0) return All(s).Any(k => k.GetType().Name == "WorldVanquisher") ? 18 : 2;
        if (c.Type == CardType.Power) return 5 + CardValues.Quality(c);   // leaves by itself once played
        if (V(c, "Cards") >= 1) return 4 + CardValues.Quality(c);
        if (c.Type == CardType.Attack && c.Rarity != CardRarity.Basic && !c.EnergyCost.CostsX && c.EnergyCost.GetResolved() <= 0) return 11;   // free this turn (BisqueDollHolic, Linear): play it, do not feed it
        double q = c.Rarity == CardRarity.Basic ? 0.2 + (c.IsUpgraded ? 0.2 : 0) : CardValues.Quality(c);
        // the best two attacks finish the fight
        if (c.Type == CardType.Attack && All(s).Where(k => k.Type == CardType.Attack && k != c).Count(k => CardValues.Quality(k) >= CardValues.Quality(c)) < 2) return 10 + q;
        return q;
    }

    static bool Junk(CardModel c, PlayerCombatState s) => Junky(c) || !FreeDraw(c) && !Forced.Contains(c.GetType().Name) && c.Type != CardType.Power && V(c, "Cards") < 1
        && Policy.MajokaGain(c) <= 0 && c.GetType().Name is not ("SimpleSpear" or "SSArrow" or "SSRibbon" or "SSBroom")
        && !(c.Type == CardType.Attack && All(s).Where(k => k.Type == CardType.Attack && k != c).Count(k => CardValues.Quality(k) >= CardValues.Quality(c)) < 2);

    /// <summary>The card would have to take an engine piece: do not play it now.</summary>
    public static bool Wait(CardModel c, PlayerCombatState s, bool strict = false)
    {
        if (!Forced.Contains(c.GetType().Name)) return false;
        // enough other cards in the piles: an ordinary one can go. Only a deck of engine pieces and finishers has to wait
        if (!strict) return s.Hand.Cards.Count(k => k != c && Keep(k, s) < 10) == 0 && (c.GetType().Name != "RapierTrick" || s.DrawPile.Cards.Concat(s.DrawPile.Cards.Count < 4 ? s.DiscardPile.Cards : Enumerable.Empty<CardModel>()).Count(k => Keep(k, s) < 10) < 3);
        int need = c.GetType().Name == "FastForge" ? 3 : 1;
        int hand = s.Hand.Cards.Count(k => k != c && Junk(k, s));
        if (hand >= need) return false;
        if (need > 1) return true;                              // chosen before it draws
        if (c.GetType().Name != "RapierTrick") return true;
        var pile = s.DrawPile.Cards.Count > 0 ? s.DrawPile.Cards : s.DiscardPile.Cards;
        return pile.Count == 0 || pile.Count(k => Junk(k, s)) * V(c, "Cards") / pile.Count < 1;
    }

    /// <summary>Exhaust / remove n cards from the hand of a thin deck.</summary>
    public static List<CardModel> Give(IEnumerable<CardModel> options, int n, PlayerCombatState s) => options.OrderBy(c => Keep(c, s)).Take(n).ToList();
}
