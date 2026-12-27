using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

/// <summary>
/// What players of a party agree on with each other (simulator only: the bots of a party share one mind, as players who talk do).
/// Switched on by mp_... keys of the policy; every rule was tested on its own in full runs of two characters.
/// </summary>
static class PartyRules
{
    static string Name(Player p) => p.Character.GetType().Name;
    static bool Has(Creature c, string power) => c.Powers.Any(p => p.GetType().Name == power);

    /// <summary>Damage one play of an attack does to this enemy now (all hits, with every modifier of both sides); 0 = no attack or unknown.</summary>
    public static double Hit(CardModel c, Creature e)
    {
        if (c.Type != CardType.Attack || c.CombatState == null) return 0;
        decimal b = 0; var props = ValueProp.Move;
        if (c.DynamicVars.TryGetValue("Damage", out var dv)) { b = dv.BaseValue; if (dv is DamageVar d) props = d.Props; }
        if (c.DynamicVars.TryGetValue("CalculatedDamage", out var cv)) { b = Math.Max(b, (decimal)Policy.Var(c, "CalculatedDamage")); if (cv is CalculatedDamageVar d) props = d.Props; }
        if (b <= 0) return 0;
        try
        {
            return (double)MegaCrit.Sts2.Core.Hooks.Hook.ModifyDamage(c.Owner.RunState, c.CombatState, e, c.Owner.Creature, b, props, c, null,
                MegaCrit.Sts2.Core.Hooks.ModifyDamageHookType.All, CardPreviewMode.None, out _) * Policy.Hits(c);
        }
        catch { return 0; }
    }

    /// <summary>Damage the attacks in this player's hand can do to one enemy with the energy left.</summary>
    static double Potential(Player p, Creature e)
    {
        if (p.PlayerCombatState is not { } ps) return 0;
        int energy = ps.Energy; double sum = 0;
        foreach (var (c, cost, dmg) in ps.Hand.Cards.Where(k => k.CanPlay(out _, out _) && !k.EnergyCost.CostsX).Select(k => (k, cost: Math.Max(0, k.EnergyCost.GetResolved()), dmg: Hit(k, e)))
                     .Where(x => x.dmg > 0).OrderByDescending(x => x.dmg / (x.cost + .3)))
            if (cost <= energy) { energy -= cost; sum += dmg; }
        return sum;
    }

    // ───────────── mp_ema_kill: Ema's relic You Did Well grows by 1 for every kill of her own (at most 13), not for kills of her teammates ─────────────

    static bool WantsKills(Player p) => Name(p) == "SakurabaEma" && !p.Creature.IsDead
        && p.Relics.FirstOrDefault(r => r.GetType().Name == "YouDidWell") is { } y && y.GetType().GetProperty("Stacks")?.GetValue(y) is int n && n < 13;

    /// <summary>The order of the turn: the player who wants the kills acts last, on enemies the others have weakened.</summary>
    public static IEnumerable<Player> Order(IEnumerable<Player> alive, Policy policy) =>
        alive.OrderBy(p => (policy["mp_ema_kill"] > 0 && WantsKills(p) ? 10 : 0) - (policy["mp_team"] > 0 ? Gives(p) : 0));

    /// <summary>Has a card in hand that helps the others only while they still have cards to play.</summary>
    static int Gives(Player p) => p.PlayerCombatState is { } ps && ps.Hand.Cards.Any(k => k.CanPlay(out _, out _) && GiveFirst.Contains(k.GetType().Name)) ? 1 : 0;
    static readonly HashSet<string> GiveFirst = new() { "BorrowedKnife", "DuoCombination", "DriftApart", "SnsExchange", "JointInvestigation", "NovelCreation", "Brainwash", "LifelongFriend", "FlyingBroom", "InformationSharing", "FaceInCourt", "MovieInvitation" };

    // ───────────── mp_heal: Hiro takes the lethal hit of the last weak enemy and comes back nearly full (Policy.HealStall); nobody kills it before ─────────────

    /// <summary>True when this play of a teammate would end the wait for Hiro's revive.</summary>
    static bool SpoilsHeal(Policy hiroPolicy, Player me, ICombatState combat, CardModel card, Creature? target, List<Player> party, int turn)
    {
        if (party.FirstOrDefault(p => Name(p) == "NikaidoHiro" && !p.Creature.IsDead) is not { } hiro || hiro == me) return false;
        hiroPolicy.HealStall(hiro, combat, turn);
        double keep = Policy.HealKeep(combat);
        if (keep <= 0) return false;
        var alive = combat.Enemies.Where(e => e.IsAlive).ToList();
        var hit = target != null ? alive.Where(e => e == target).ToList() : card.TargetType == TargetType.AllEnemies ? alive : new();
        // one enemy: it keeps its reserve. Several: the last one must not die together with the others.
        if (alive.Count == 1) return hit.Count == 1 && Hit(card, alive[0]) > alive[0].CurrentHp + alive[0].Block - keep;
        return hit.Count == alive.Count && alive.All(e => Hit(card, e) >= e.CurrentHp + e.Block);
    }

    /// <summary>Plays a player gives up for a teammate.</summary>
    public static bool Avoid(Policy policy, Player me, ICombatState combat, CardModel card, Creature? target, List<Player>? party, int turn, Func<Player, Policy?> policyOf)
    {
        if (party == null) return false;
        if (LeaveKill(policy, me, combat, card, target, party)) return true;
        return policy["mp_heal"] > 0 && card.Type == CardType.Attack && party.FirstOrDefault(p => Name(p) == "NikaidoHiro") is { } h && policyOf(h) is { } hp
            && SpoilsHeal(hp, me, combat, card, target, party, turn);
    }

    /// <summary>True when this play would kill an enemy that the teammate who wants the kill can finish this turn.</summary>
    public static bool LeaveKill(Policy policy, Player me, ICombatState combat, CardModel card, Creature? target, List<Player>? party)
    {
        if (policy["mp_ema_kill"] <= 0 || party == null || WantsKills(me) || card.Type != CardType.Attack) return false;
        var ema = party.FirstOrDefault(p => p != me && WantsKills(p) && p.PlayerCombatState?.Phase == PlayerTurnPhase.Play);
        if (ema == null) return false;
        double reserved = 0;   // enemies already low enough for her: she has one hand for all of them
        foreach (var e in combat.Enemies.Where(e => e.IsAlive && !Has(e, "MinionPower")).OrderBy(e => e.CurrentHp + e.Block))
        {
            double hp = e.CurrentHp + e.Block, can = Potential(ema, e) / policy["mp_ema_margin"];
            if (reserved + hp > can) break;
            reserved += hp;
            if ((e == target || target == null && card.TargetType == TargetType.AllEnemies) && Hit(card, e) >= hp) return true;
        }
        return false;
    }

    // ───────────── mp_team: effects on teammates ─────────────

    static double Pw(Creature c, string power) => c.Powers.Where(p => p.GetType().Name == power).Sum(p => (double)p.Amount);
    static bool Playing(Player p) => p.PlayerCombatState?.Phase == PlayerTurnPhase.Play && !p.Creature.IsDead;
    static double Need(Player p, ICombatState combat) => Math.Max(0, Policy.IncomingDamage(p, combat) - p.Creature.Block);
    static double Share(Player p) => p.Creature.CurrentHp / (double)Math.Max(1, p.Creature.MaxHp);
    const double Card = 0.5, Energy = 1.1;     // one more card / energy for a teammate who still plays, in the units of Policy.PlayValue

    static int AttackHits(Creature e)
    {
        try { return e.Monster?.NextMove.Intents.Sum(i => i.GetType().Name.Contains("Attack") ? i.GetType().GetProperty("Repeats")?.GetValue(i) is int n && n > 0 ? n : 1 : 0) ?? 0; }
        catch { return 1; }
    }
    static readonly Dictionary<Type, System.Reflection.MethodInfo?> ready = new();
    /// <summary>Ema's trial cards: the trial has gone far enough for the second effect.</summary>
    static bool Ready(CardModel c)
    {
        if (!ready.TryGetValue(c.GetType(), out var m))
        {
            var t = c.GetType(); while (t != null && t.Name != "EmaTrialCard") t = t.BaseType;
            ready[c.GetType()] = m = t?.GetMethod("ProgressReady");
        }
        try { return m?.Invoke(null, new object[] { c }) is true; } catch { return false; }
    }

    /// <summary>Policy.TeamHook: v is what the card is worth to its owner alone.</summary>
    public static double TeamValue(Policy policy, CardModel c, Player me, ICombatState combat, double v, ref Creature? target)
    {
        var mates = combat.Players.Where(p => p != me && !p.Creature.IsDead).ToList();
        if (mates.Count == 0) return v;
        double w = policy["mp_team"], block = policy["w_block"] / 10, heal = policy["w_heal"], dmg = policy["w_damage"] / 10;
        double V(string k) => Policy.Var(c, k);
        double Blk(Player p, double b) => block * Math.Min(b, Need(p, combat));
        double Later(Player p, double cards, double energy) => Playing(p) ? cards * Card + energy * Energy : 0;
        Player Best(Func<Player, double> f) => mates.OrderByDescending(f).ThenBy(Share).First();
        double BestAttack(Player p) => !Playing(p) ? 0 : p.PlayerCombatState!.Hand.Cards.Where(k => k.Type == CardType.Attack && k.CanPlay(out _, out _))
            .Select(k => combat.Enemies.Where(e => e.IsAlive).Select(e => Hit(k, e)).DefaultIfEmpty(0).Max()).DefaultIfEmpty(0).Max();
        bool Is(Player p, string n) => Name(p) == n;
        double add = 0; Player t;
        switch (c.GetType().Name)
        {
            // everyone
            case "Aspiration": { double b = me.Creature.Block + V("Block"); add = mates.Sum(p => Blk(p, b)); break; }
            case "CybercatHeadwear": { double b = V("CalculatedBlock") + V("Block"); add = mates.Sum(p => Blk(p, b)); break; }
            case "GrandHeal": add = mates.Sum(p => heal * Math.Min(V("Heal"), p.Creature.MaxHp - p.Creature.CurrentHp)); break;
            case "SkyIsland" or "LiquidManipulation" or "Clairvoyance": add = policy["w_power"] * 0.6 * mates.Count; break;
            case "DrugDealer": add = 1.5 * mates.Count; break;
            case "JointInvestigation": add = mates.Sum(p => Later(p, 4, 0)); break;
            case "SnsExchange": add = mates.Sum(p => Later(p, V("Cards"), 0)); break;
            case "Brainwash": add = 6 * mates.Count; break;
            // one teammate
            case "BorrowedKnife":
                t = Best(p => Later(p, V("Cards"), V("Energy")) + 0.02 * BestAttack(p)); target = t.Creature;
                if (!Playing(t)) return -1000;                                  // their turn is over: nothing comes of it
                add = Later(t, V("Cards"), V("Energy")); break;
            case "Persuasion": t = Best(p => p.Relics.Count); target = t.Creature; add = Card + Energy; break;
            case "PerformanceDress" or "MiriaProtect":
                t = Best(p => Blk(p, V("Block")) + (Need(p, combat) >= p.Creature.CurrentHp ? 5 : 0)); target = t.Creature;
                add = Blk(t, V("Block")) + (Need(t, combat) >= t.Creature.CurrentHp && Need(t, combat) - V("Block") < t.Creature.CurrentHp ? policy["w_kill"] : 0) - (Need(t, combat) <= 0 ? 1 : 0); break;
            case "QuickHeal" or "AngelsDice":
            {
                double F(Player p) => Blk(p, V("Block")) + heal * Math.Min(V("Heal"), p.Creature.MaxHp - p.Creature.CurrentHp) + (Need(p, combat) >= p.Creature.CurrentHp ? 3 : 0);
                t = Best(F); if (F(t) > F(me) + .05) { target = t.Creature; add = F(t) - F(me); } break;
            }
            case "DuoCombination":
                t = Best(p => dmg * BestAttack(p) + Blk(p, V("Block")) + (Is(p, "NikaidoHiro") && Playing(p) ? .8 : 0)); target = t.Creature;
                add = dmg * BestAttack(t) + Blk(t, V("Block")) + (Is(t, "NikaidoHiro") && Playing(t) ? .8 : 0); break;
            case "DriftApart":
                t = Best(p => p.PlayerCombatState?.AllCards.Count(k => k.Type == CardType.Attack) ?? 0); target = t.Creature; add = policy["w_str"] * V("StrengthPower"); break;
            case "FlyingBroom":     // half damage from attacks for one turn, for both
                t = Best(p => Need(p, combat) + (Is(p, "TachibanaSherry") ? 4 : 0)); target = t.Creature;
                add = block * 0.5 * Need(t, combat) + (Is(t, "TachibanaSherry") ? 1.5 : 0) - (Need(t, combat) + Need(me, combat) <= 4 ? 2 : 0); break;
            case "FallGuy":
                t = Best(p => p.Creature.Powers.Count(x => x.TypeForCurrentAmount == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff)); target = t.Creature;
                add = 0.5 * t.Creature.Powers.Count(x => x.TypeForCurrentAmount == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff) * (Share(me) - Share(t) + .2); break;
            case "Fairness":        // moves HP from the healthier to the other: only when that one is in danger
            {
                t = Best(p => Math.Abs(p.Creature.CurrentHp - me.Creature.CurrentHp)); target = t.Creature;
                var low = t.Creature.CurrentHp < me.Creature.CurrentHp ? t : me; double diff = Math.Abs(t.Creature.CurrentHp - me.Creature.CurrentHp) / 2.0;
                if (diff < 6 || Share(low) > .45) return -1000;
                add = 0.06 * diff + (Need(low, combat) >= low.Creature.CurrentHp ? 4 : 0); break;
            }
            case "BorrowYourBody":  // takes the teammate's Strength for this turn: after they have attacked
            {
                t = Best(p => Playing(p) && BestAttack(p) > 0 ? -1 : Pw(p.Creature, "StrengthPower")); target = t.Creature;
                double str = Pw(t.Creature, "StrengthPower"); int att = me.PlayerCombatState!.Hand.Cards.Count(k => k != c && k.Type == CardType.Attack && k.CanPlay(out _, out _));
                if (str <= 0 || att == 0 || Playing(t) && BestAttack(t) > 0) return -1000;
                add = dmg * str * Math.Min(att, 3); break;
            }
            case "LifeConsultation":
            {
                double h = 2 * Pw(me.Creature, "HealingPower"); t = Best(p => Math.Min(h, p.Creature.MaxHp - p.Creature.CurrentHp)); target = t.Creature;
                double got = Math.Min(h, t.Creature.MaxHp - t.Creature.CurrentHp); if (got < 4) return -1000; add = heal * got; break;
            }
            case "MindSharing":
            {
                var all = mates.Append(me).ToList(); var names = all.SelectMany(p => p.Creature.Powers).Where(x => x.TypeForCurrentAmount == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Buff).Select(x => x.GetType().Name).Distinct().ToList();
                add = 0.7 * names.Sum(n => all.Count(p => Pw(p.Creature, n) == 0)); break;
            }
            case "Incitement":      // another player: 10 Majoka and 1 energy; ourselves: 2 cards
                t = Best(p => Later(p, 0, 1) + (Is(p, "NikaidoHiro") ? .5 : 0));
                if (Playing(t) && t.PlayerCombatState!.Energy == 0 && t.PlayerCombatState.Hand.Cards.Any()) { target = t.Creature; add = .3; } else target = me.Creature; break;
            case "DoubleSuicide":   // both take 3 more per hit until the end of the enemy turn, then heal 15% of max HP
            {
                double Hits3(Player p) => 3.0 * combat.Enemies.Where(e => e.IsAlive).Sum(e => AttackHits(e));
                double pct = V("DoubleSuicidePower") / 100;
                double Gain(Player p) => heal * Math.Min(pct * p.Creature.MaxHp, p.Creature.MaxHp - p.Creature.CurrentHp + Need(p, combat) + Hits3(p)) - block * Hits3(p);
                t = Best(p => Gain(p)); target = t.Creature;
                foreach (var p in new[] { me, t }) if (Need(p, combat) + Hits3(p) >= p.Creature.CurrentHp) return -1000;
                add = Gain(me) + Gain(t); if (add <= 0) return -1000; break;
            }
            case "StandOut":        // the next hit on the others lands here, all of it halved this turn
            {
                double mine = Need(me, combat), theirs = mates.Sum(p => Need(p, combat));
                double after = Math.Max(0, 0.5 * (mine + theirs) - V("Block"));
                if (after >= me.Creature.CurrentHp) return -1000;
                add = block * (theirs - Math.Max(0, after - Math.Max(0, mine - V("Block")))) + (mates.Any(p => Need(p, combat) >= p.Creature.CurrentHp) ? policy["w_kill"] : 0); break;
            }
            case "TheStar":         // covers one player and throws the damage back
            {
                t = Best(p => Need(p, combat)); double n = Need(t, combat), after = Need(me, combat) + n - V("Block");
                if (n <= 0 || after >= 0.6 * me.Creature.CurrentHp || n < t.Creature.CurrentHp && Share(me) < Share(t) - .1) { target = me.Creature; break; }
                target = t.Creature; add = block * n * 0.6 + dmg * n * 0.5 + (n >= t.Creature.CurrentHp ? policy["w_kill"] : 0); break;
            }
            case "AttractAttention":    // for the whole fight: the others take half, the owner half as much again
                add = 3 * (Share(me) - mates.Average(Share)) - 0.7; break;
            case "Scabbard":
                if (!mates.Any(p => Pw(p.Creature, "MurderousImpulsePower") > 0)) return -1000; add = 1.5; break;
            case "PrisonForTwo": t = Best(p => Name(p) is "NikaidoHiro" or "KurobeNanoka" or "SaekiMiria" ? 1 : 0); target = t.Creature; add = .5; break;
            case "MovieInvitation": t = Best(p => Later(p, 1, 0)); target = t.Creature; add = Card; break;
            case "TheCenter": add = Math.Min(2, 0.35 * mates.Sum(p => p.PlayerCombatState?.AllCards.Count(k => k.TargetType is TargetType.AnyAlly or TargetType.AnyPlayer) ?? 0)) - .5; break;
            case "TrialStart": add = .3 * mates.Count; break;
            case "Agreement":
            {
                double B(Player p) => V("Block") + (Ready(c) ? 3 * Pw(p.Creature, "ArgumentPower") : 0);
                t = Best(p => Blk(p, B(p)) + Blk(me, B(p))); target = t.Creature; add = Blk(t, B(t)) + Blk(me, B(t)) - Blk(me, V("Block")); break;
            }
            case "InformationSharing": t = Best(p => Blk(p, V("Block")) + Later(p, 1, 0)); target = t.Creature; add = Blk(t, V("Block")) + Later(t, Ready(c) ? 2 : 1, 0); break;
            case "FaceInCourt": t = Best(p => Later(p, 1, 0)); target = t.Creature; add = Later(t, 1.5, 0); break;
            case "SuspiciousIWasntInvited":
            {
                if (!Ready(c)) { target = me.Creature; break; }
                double B(Player p) => 3 * (Pw(p.Creature, "SusPower") + 1);
                var u = mates.Append(me).OrderByDescending(p => Blk(me, B(p)) + (p == me ? 0 : Blk(p, B(p)))).First();
                target = u.Creature; add = u == me ? 0 : Blk(u, B(u)) + Math.Max(0, Blk(me, B(u)) - Blk(me, B(me))); break;
            }
            // a named character in the party
            case "NovelCreation": add = mates.Any(p => Is(p, "JogasakiNoah")) ? Card * 1.5 : 0; break;
            case "BestFriendsGroup": add = 1.2 * mates.Count(p => Name(p) is "TachibanaSherry" or "TonoHanna" or "HikamiMeruru"); break;
            case "NanokaIsARobot": add = mates.Any(p => Is(p, "KurobeNanoka")) ? .8 : 0; break;
            case "Flop": add = mates.Any(p => Is(p, "NikaidoHiro")) ? .6 : 0; break;
            case "HorsebackRiding": add = mates.Where(p => Is(p, "TonoHanna")).Sum(p => block * 0.5 * Need(p, combat)); break;
        }
        return v + w * add;
    }
}
