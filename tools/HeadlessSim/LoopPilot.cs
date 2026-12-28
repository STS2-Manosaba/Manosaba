using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

/// <summary>
/// loop_pilot (BRIEF7): plays a card loop that wins the fight this turn. The turn plan looks at the hand only, so it spends the
/// energy of the loop on whatever is best now. Here the rest of the turn is played out many times on a small model of the cards
/// (cost, draw, energy, damage, orbs, clues, Strength, Majoka), with the draw pile shuffled (its order is hidden information);
/// the first card whose playouts most often kill everything (or reach WorldVanquisher's Majoka) is played. When no first card
/// gets there often enough the normal plan decides.
/// </summary>
static class LoopPilot
{
    sealed class Spec
    {
        public CardModel? Card; public string Name = "";
        public int Cost, Draw, En, Hits = 1, OrbNeed, Orb, Bullet, Lock, Free, Self, ExhHand, Later = -1;
        public double Dmg, Slope = 1, Blk, Str, RewStr, Clue, Burn, Maj, Regen, OrbDmg;
        public bool Aoe, Leaves, Junk, Swap;
        public Spec With(int cost) { var s = (Spec)MemberwiseClone(); s.Cost = cost; return s; }
    }
    struct Foe
    {
        public double Hp, Blk, Burn;
        public readonly bool Up => Hp > 0 && Hp > Burn;   // Burn goes past Block at the start of the enemy turn, before it acts
        public readonly double Left => Math.Max(0, Hp - Burn) + Blk;
        public void Hit(double d) { double b = Math.Min(Blk, d); Blk -= b; Hp -= d - b; }
    }

    sealed class S
    {
        public List<int> Hand = new(), Draw = new(), Disc = new();
        public Foe[] Foes = Array.Empty<Foe>();
        public int En, Plays, Bullets, Wither, Withers;
        public double Str, Orb, Blk, Clue, ClueTurn, Maj, Hp, Regen, FairyCr, InvCr, Reward, BurnCr, Hang;
        public bool San;
        public S Copy() { var s = (S)MemberwiseClone(); s.Hand = new(Hand); s.Draw = new(Draw); s.Disc = new(Disc); s.Foes = (Foe[])Foes.Clone(); return s; }
        public bool Dead() { foreach (var f in Foes) if (f.Up) return false; return true; }
        /// <summary>The living foe with the least HP left (Burn counted), -1 = none.</summary>
        public int Weakest() { int b = -1; for (int i = 0; i < Foes.Length; i++) if (Foes[i].Up && (b < 0 || Foes[i].Left < Foes[b].Left)) b = i; return b; }
    }

    /// <summary>Numbers of the fight shared by the playouts.</summary>
    sealed class Ctx
    {
        public List<Spec> Specs = new(); public int[] LockSpec = new int[4];
        public double Incoming, Thorns, OrbMaj, Disaster, WvNeed, Maj0, Str0, Orb0, Hang0, WitherHit; public int Junk = -1; public int BurnProcs = 1, Fairy;
        public bool Wv, Forms;   // Forms: a boss that stands up again (Test Subject), so this kill does not end the fight
    }

    static int Amt(Creature c, string n) => c.Powers.FirstOrDefault(p => p.GetType().Name == n)?.Amount ?? 0;

    /// <summary>Cards whose Cards number is not a draw of this turn.</summary>
    static readonly HashSet<string> NotDraw = new()
        { "IceCube", "ForgeSpear", "TrialStart", "Prepare", "NanokaSearch", "SlayTheSpireIi", "MiriaPuppet", "SmokeOutEvidence", "FortuneTelling", "Suicide", "DyingMessage" };
    static readonly HashSet<string> LaterEnergy = new() { "NanokaSearch", "PicnicTime", "Prepare", "EnvironmentExplore", "LittleFairy", "MysteriousJungler", "Camping", "DyingMessage" };
    /// <summary>Effects the model cannot play out: never part of a playout.</summary>
    static readonly HashSet<string> Unknown = new() { "BerserkerSoul", "RestrictionRelease", "DarkSight", "FinalCountdown", "LetHeartBurn", "DirtyEhe", "EnvironmentExplore", "WarningShot", "DeckShot", "EmergencyBlock" };
    static readonly HashSet<string> EnergyCards = new() { "TrustingLeap", "LoveFlame", "GeniusIdea", "NovelCreation", "Suspicion", "BrokenCrossbow" };

    static double Base(CardModel c, string k) => c.DynamicVars.TryGetValue(k, out var v) ? (double)v.BaseValue : 0;
    static int DrawOf(CardModel c) => c.GetType().Name is var n && (NotDraw.Contains(n) || Policy.IsGenCount(c)) ? 0 : (int)Base(c, "Cards");

    /// <summary>One hit on the target through the game's modifiers, and what +1 base damage (Strength) adds.</summary>
    static (double hit, double slope) Damage(CardModel c, Player pl, Creature? t)
    {
        double raw = 0; var props = ValueProp.Move;
        if (c.DynamicVars.TryGetValue("CalculatedDamage", out var cv) && cv is CalculatedDamageVar cd) { try { raw = (double)cd.Calculate(t); } catch { } props = cd.Props; }
        else if (c.DynamicVars.TryGetValue("Damage", out var dv)) { raw = (double)dv.BaseValue; if (dv is DamageVar d) props = d.Props; }
        if (raw <= 0) return (0, 0);
        try
        {
            double H(double b) => (double)Hook.ModifyDamage(pl.RunState, c.CombatState!, t, pl.Creature, (decimal)b, props, c, null, ModifyDamageHookType.All, CardPreviewMode.None, out _);
            double b0 = Math.Max(0, H(raw));
            return (b0, Math.Max(0, (H(raw + 10) - b0) / 10));
        }
        catch { return (raw, 1); }
    }

    static Spec Read(CardModel c, Player pl, Creature target)
    {
        string n = c.GetType().Name; var me = pl.Creature;
        var s = new Spec { Card = c, Name = n, Cost = Math.Max(0, c.EnergyCost.GetResolved()) };
        s.Leaves = c.Type == CardType.Power || c.Keywords.Contains(CardKeyword.Exhaust);
        if (c.Type is CardType.Status or CardType.Curse or CardType.Quest || c.EnergyCost.CostsX || c.Keywords.Contains(CardKeyword.Unplayable) || Unknown.Contains(n)
            || !Policy.ConditionMet(c) && n is not ("LoveFlame" or "MagicianRed") && Base(c, "BulletCost") <= 0) { s.Junk = true; return s; }
        s.Draw = DrawOf(c);
        if (n == "HallucinationMagic") s.Draw = Policy.MajokaOf(pl) >= 10 ? 1 : 0;
        s.En = LaterEnergy.Contains(n) ? 0 : (int)Base(c, "Energy");
        s.Maj = n is "ScaldingTouch" or "WorldVanquisher" ? 0 : n == "GiveItATry" ? Math.Max(0, 100 - Policy.MajokaOf(pl)) : Base(c, "MajokaPower");
        if (c.TargetType == TargetType.Self) { s.Str = Base(c, "StrengthPower"); s.Regen = Base(c, "RegenPower"); }
        s.Aoe = c.TargetType == TargetType.AllEnemies;
        if (c.Type == CardType.Attack)
        {
            (s.Dmg, s.Slope) = Damage(c, pl, target);
            s.Hits = Math.Max(1, Policy.Hits(c));
        }
        double blk = Base(c, "Block");
        if (blk > 0)
            try { s.Blk = (double)Hook.ModifyBlock(c.CombatState!, me, (decimal)blk, ValueProp.Move, c, null, out _); } catch { s.Blk = blk; }
        s.Clue = Base(c, "CluePower"); s.Orb = (int)Base(c, "FireballSwarmPower"); s.Bullet = (int)Base(c, "BulletCost");
        s.Burn = c.TargetType == TargetType.Self ? 0 : Base(c, "BurnPower");
        switch (n)
        {
            case "TrustingLeap": case "Surrender": s.Str = -2; break;
            case "LeftPunch": case "RightPunch": s.Str = Base(c, "StrengthPower"); break;
            case "SanFindsClue": s.Str = 1; s.Free = 1; s.Cost = 3; break;
            case "RokuBraveFace": s.Free = 2; s.Cost = 6; break;
            case "KyuMiraclePartners": s.Free = 3; s.Cost = 9; break;
            case "Ignite": case "Achuba": s.Str = 1; break;
            case "SuperPunch": s.Str = Policy.MajokaOf(pl) >= 100 ? 5 : 0; break;
            case "MasterKey": s.Lock = c.IsUpgraded ? 3 : 2; s.RewStr = 1; break;
            case "BigInvestigation": case "DontRush": case "IceCube": s.RewStr = 2; break;
            case "WhatDoYouMean": s.RewStr = 2; s.ExhHand = 1; break;
            case "Cotton": s.ExhHand = 1; break;
            case "UnsteadyLegs": case "GoodMorningSherry": s.Self = 2; break;
            case "Suicide": s.Self = 3; s.Dmg = 0; break;
            case "SixSeven": s.Clue = 0; s.Blk = 0; break;
            case "TruthIsOnlyOne": s.Blk = s.Clue + Amt(me, "CluePower"); break;
            case "SweepUp": case "BurnCap": case "Flaming": s.Orb = 1; break;
            case "LoveFlame": s.OrbNeed = 2; s.Orb = -2; break;
            case "MagicianRed": s.OrbNeed = 4; s.Orb = -4; break;
            case "FireOnFire": if (Amt(target, "BurnPower") <= 0) s.Burn = 0; break;
            case "YouAreWeakEma": s.OrbDmg = Base(c, "ExtraDamage") * s.Slope; break;
            case "Reload": s.Swap = true; break;
        }
        // Accurate is spent by the first shot: count the plain hit
        if (s.Bullet > 0 && s.Dmg > 0 && Amt(me, "AccuratePower") is var acc && acc > 0 && Amt(me, "CampingPower") <= 0) { double f = 1 + acc / 100.0; s.Dmg /= f; s.Slope /= f; }
        return s;
    }

    static int CostOf(Spec c, S s) => c.Free switch
    {
        1 => Math.Max(0, 3 - (int)s.ClueTurn), 2 => s.San ? 0 : c.Cost, 3 => s.Reward > 0 ? 0 : c.Cost, _ => c.Cost
    };
    static bool Can(Spec c, S s) => !c.Junk && CostOf(c, s) <= s.En && s.Orb >= c.OrbNeed && s.Bullets >= c.Bullet;

    static void GainStr(Ctx x, S s, double d)
    {
        s.Str += d;
        if (d <= 0) return;
        if (s.Reward > 0) s.Blk += 1;
        if (x.Fairy > 0) { s.FairyCr += d; while (s.FairyCr >= 5) { s.FairyCr -= 5; s.En += x.Fairy; } }
    }

    static void Hit(Ctx x, S s, double d, bool aoe, int hits, bool attack)
    {
        if (d <= 0) return;
        for (int h = 0; h < hits; h++)
        {
            if (attack) s.Hp -= x.Thorns;
            if (aoe) { for (int i = 0; i < s.Foes.Length; i++) s.Foes[i].Hit(d); continue; }
            int b = s.Weakest();
            if (b < 0) return;
            s.Foes[b].Hit(d);
        }
    }

    static void DrawN(S s, int n, Random r)
    {
        while (n-- > 0 && s.Hand.Count < 10)
        {
            if (s.Draw.Count == 0) { if (s.Disc.Count == 0) return; (s.Draw, s.Disc) = (s.Disc, s.Draw); }
            int i = r.Next(s.Draw.Count), k = s.Draw[i];
            s.Draw[i] = s.Draw[^1]; s.Draw.RemoveAt(s.Draw.Count - 1); s.Hand.Add(k);
        }
    }

    static void Play(Ctx x, S s, int k, Random r)
    {
        var c = x.Specs[k];
        s.En -= CostOf(c, s); s.Hand.Remove(k); s.Plays++; s.Bullets -= c.Bullet;
        if (c.Dmg > 0)
        {
            double mul = s.Maj > x.Maj0 ? Mul(s.Maj) / Mul(x.Maj0) : 1;
            int hits = c.Name == "DoublePunch" ? (int)Math.Clamp(x.Str0 + s.Str + 1, 1, 5) : c.Hits;
            // HangingKill doubles itself on the target: 1x, 2x, 4x, 8x ...
            if (c.Name == "HangingKill") { mul *= Math.Max(1, s.Hang) / Math.Max(1, x.Hang0); s.Hang = Math.Min(999, s.Hang + Math.Max(2, s.Hang)); }
            Hit(x, s, (c.Dmg + c.Slope * s.Str + c.OrbDmg * (s.Orb - x.Orb0)) * mul, c.Aoe, hits, true);
        }
        if (c.Burn > 0)
        {
            int n = 0;
            if (c.Aoe) { for (int i = 0; i < s.Foes.Length; i++) if (s.Foes[i].Hp > 0) { s.Foes[i].Burn += c.Burn * x.BurnProcs; n++; } }
            else if (s.Weakest() is var b && b >= 0) { s.Foes[b].Burn += c.Burn * x.BurnProcs; n = 1; }
            if (x.Disaster > 0) { s.BurnCr += c.Burn * n; while (s.BurnCr >= 5) { s.BurnCr -= 5; Hit(x, s, x.Disaster, false, 1, false); } }
        }
        s.Hp -= c.Self; s.Blk += c.Blk; s.Regen += c.Regen; s.Maj += c.Maj; s.En += c.En;
        if (c.Orb != 0) { if (c.Orb > 0) s.Maj += c.Orb * x.OrbMaj; s.Orb = Math.Min(12, s.Orb + c.Orb); }
        if (c.Str != 0) GainStr(x, s, c.Str);
        if (c.RewStr > 0 && s.Reward > 0) GainStr(x, s, c.RewStr);
        if (c.Name == "SanFindsClue") s.San = true;
        if (c.Lock > 0) s.Hand.Add(x.LockSpec[c.Lock]);
        if (c.ExhHand > 0 && s.Hand.Count > 0)
        {
            int w = 0; double wv = double.MaxValue;
            for (int i = 0; i < s.Hand.Count; i++) if (Worth(x.Specs[s.Hand[i]]) is var v && v < wv) { wv = v; w = i; }
            s.Hand.RemoveAt(w);
        }
        if (c.Swap) { int n = s.Hand.Count; s.Disc.AddRange(s.Hand); s.Hand.Clear(); DrawN(s, n, r); }
        if (c.Draw > 0) DrawN(s, c.Draw, r);
        if (c.Clue > 0)
        {
            double old = s.Clue; s.Clue += c.Clue; s.ClueTurn += c.Clue;
            for (int t = (int)(s.Clue / 5) - (int)(old / 5); t > 0; t--)
            {
                GainStr(x, s, 1);
                if (++s.InvCr >= 5) { s.InvCr -= 5; Hit(x, s, s.Clue, false, 1, false); s.Clue = 0; s.Reward += 2; }
            }
        }
        // Aeonglass: every 6th card puts an unplayable Wither into the hand, which hits at the end of the turn
        if (x.Junk >= 0 && --s.Wither <= 0) { s.Wither = 6; s.Withers++; if (s.Hand.Count < 10) s.Hand.Add(x.Junk); else s.Disc.Add(x.Junk); }
        if (!c.Leaves) s.Disc.Add(c.Later >= 0 ? c.Later : k);
    }

    static double Mul(double m) => RelicRules.MajokaMultiplier(m);
    /// <summary>What a loop loses when this card is exhausted from the hand.</summary>
    static double Worth(Spec q) => q.Junk ? 0
        : 1 + 6 * (q.Draw + q.Lock) + 6 * q.En + q.Dmg * q.Hits / 5 + (q.Free > 0 ? 5 : 0) + Math.Max(0, q.Str) * 2 + q.Blk / 5 + (q.Cost == 0 ? 2 : 0) + Math.Max(0, q.Orb) + q.Burn / 4 + q.Maj / 4;

    /// <summary>The playout's own choice: free payoffs, then draw while there is room, energy when something needs it, paid payoffs with energy to spare.</summary>
    static int Next(Ctx x, S s, int style)
    {
        int best = -1, need = 0, hand = s.Hand.Count; double bv = 0; bool drawHand = false;
        foreach (int k in s.Hand)
        {
            var c = x.Specs[k]; if (c.Junk) continue;
            int cost = CostOf(c, s);
            if (cost <= 3 && cost > need) need = cost;
            if (c.Lock + c.Draw > 0) drawHand = true;
        }
        bool dry = s.Draw.Count + s.Disc.Count == 0;
        foreach (int k in s.Hand)
        {
            var c = x.Specs[k]; if (!Can(c, s)) continue;
            int cost = CostOf(c, s), dr = c.Draw + c.Lock; double v;
            if (c.En > 0 && dr == 0) v = s.En < Math.Max(1, need) ? 90 : hand >= 9 ? 45 : 3;
            else if (dr > 0)
            {
                int room = 10 - hand + (c.Lock > 0 ? 0 : 1);
                int pile = s.Draw.Count + s.Disc.Count;
                // style 3: thin loop (WorldVanquisher, SleepingPill, Trauma): draw first while every draw finds a card, so the next draw card comes back; payoffs refill the pile
                if (style == 3 && room >= dr && c.Lock == 0 && pile >= dr) v = (cost == 0 ? 120 : 97) + dr;
                else v = (cost == 0 ? 80 : 60) + dr - 12 * Math.Max(0, Math.Min(dr, 3) - room) - (dry ? 70 : 0) + c.Dmg / 20;
            }
            else
            {
                double gain = c.Dmg * c.Hits * (c.Aoe ? s.Foes.Length : 1) + c.Burn + 4 * Math.Max(0, c.Str + (s.Reward > 0 ? c.RewStr : 0)) + 3 * c.Clue
                    + (c.Orb > 0 ? 5 * c.Orb : 0) + Math.Min(c.Blk, Math.Max(0, x.Incoming - s.Blk)) + (c.Maj > 0 ? (x.Wv ? 3 : 0.5) * c.Maj : 0) + c.Regen + 4 * c.ExhHand;
                if (gain <= 0) continue;
                // style 2 (Alisa): the loop only trades energy for orbs and back, so attacks that cost energy wait for the Majoka it builds up
                if (style == 2 && cost > 0 && c.Dmg > 0) v = s.Maj < x.Maj0 + 300 && s.Plays < 70 ? 0.5 : 110 + gain / cost / 100;
                // style 4 (Alisa): with LoveFlame+ an orb is worth the energy it cost, so BurnCap / EmberSpark are free
                else if (style == 4 && cost > 0 && c.Orb >= cost) v = 75 + Math.Min(9, gain / cost / 4);
                else v = cost == 0 ? 95 + gain / 100 : (style == 1 && s.En - cost < 2 && c.Orb < 1 && c.Str <= 0 ? 1 : s.En - cost >= 1 || !drawHand ? 50 : 20) + Math.Min(9, gain / cost / 4);
            }
            if (v > bv) { bv = v; best = k; }
        }
        return best;
    }

    static readonly bool Debug = Environment.GetEnvironmentVariable("SIM_PILOT") == "1";
    [ThreadStatic] static System.Text.StringBuilder? log;
    static double Rollout(Ctx x, S s, Random r, int cap, int style, out bool win, out double left)
    {
        win = false; left = 0;
        while (true)
        {
            if (s.Hp <= 0) { left = 1e6; return -1000; }
            if (s.Dead() || x.Wv && s.Maj >= x.WvNeed) 
            {
                // Strength spent on energy is missing in the next form
                win = !x.Forms || s.Str > -2 || x.Wv && s.Maj >= x.WvNeed;
                return 1000 - s.Plays - (x.Forms ? 15 * Math.Max(0, -s.Str) : 0);
            }
            if (s.Plays >= cap) break;
            int k = Next(x, s, style);
            if (k < 0) break;
            Play(x, s, k, r);
            log?.Append($" {x.Specs[k].Name}(E{s.En} o{s.Orb} m{s.Maj} h{s.Hand.Count} p{s.Draw.Count}+{s.Disc.Count})");
        }
        foreach (var f in s.Foes) if (f.Up) left += f.Left;
        double inc = x.Incoming + s.Withers * x.WitherHit;
        if (inc - s.Blk >= s.Hp) left += 1e6;
        return Math.Max(-900, -left + 1.5 * Math.Min(s.Blk - inc, 0) - 4 * Math.Max(0, -s.Str));
    }

    sealed class Turn { public int No = -1; public bool On; public double Hp; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, Turn> turns = new();

    /// <summary>Enough loop cards in the piles to be worth the playouts.</summary>
    static bool Gate(PlayerCombatState pcs, List<CardModel> piles, out bool wv)
    {
        int en = 0, dr = 0, free = 0; wv = false;
        foreach (var c in piles)
        {
            string n = c.GetType().Name;
            if (n == "WorldVanquisher") wv = true;
            if (EnergyCards.Contains(n)) en++;
            if (n == "MasterKey" || DrawOf(c) > 0) { dr++; if (Math.Max(0, c.EnergyCost.GetResolved()) == 0) free++; }
        }
        return piles.Count <= 40 && dr >= 2 && (en > 0 || wv || free >= 2);
    }

    public static (CardModel card, Creature? target)? Pick(Policy p, Player pl, ICombatState combat, int turn, ISet<CardModel> tried)
    {
        if (pl.PlayerCombatState is not { } pcs || pl.RunState.Players.Count > 1 && p["mp_loop_pilot"] <= 0) return null;
        if (!Gate(pcs, pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList(), out bool wv)) return null;
        var foes = combat.Enemies.Where(e => e.IsAlive && e.IsHittable).ToList();
        if (foes.Count == 0) return null;
        var me = pl.Creature;
        // a limit on cards or draws this turn: no loop
        if (me.Powers.Any(q => q.Amount > 0 && q.GetType().Name is "NoDrawPower" or "RingingPower" or "SlothPower" or "SmoggyPower" or "TenderPower" or "StranglePower")) return null;
        PowerModel? Pw(string n) => me.Powers.FirstOrDefault(q => q.GetType().Name == n);
        int procs = 1 + Amt(me, "ThisIsFinePower");
        var target = foes.OrderBy(e => (double)e.CurrentHp + e.Block - procs * Amt(e, "BurnPower")).First();
        var x = new Ctx
        {
            Incoming = Policy.IncomingDamage(pl, combat), Thorns = foes.Max(e => Amt(e, "ThornsPower")), Wv = wv, WvNeed = 250, Maj0 = Policy.MajokaOf(pl),
            Str0 = Amt(me, "StrengthPower"), Orb0 = Amt(me, "FireballSwarmPower"), BurnProcs = procs, Fairy = Amt(me, "LittleFairyPower"),
            OrbMaj = pl.Relics.FirstOrDefault(q => q.GetType().Name == "LegIrons") is { } irons && RelicRules.Level(irons) >= 2 ? 5 : 0,
            Disaster = Pw("DisasterGirlPower") is { } dg && dg.DynamicVars.TryGetValue("Damage", out var dgv) ? (double)dgv.BaseValue : 0,
        };
        x.Hang0 = Amt(target, "HangingKillPower"); x.Forms = foes.Any(e => Amt(e, "AdaptablePower") > 0);
        var s0 = new S
        {
            En = pcs.Energy, Orb = x.Orb0, Hang = x.Hang0, Blk = me.Block, Clue = Amt(me, "CluePower"), ClueTurn = Amt(me, "CluesGainedThisTurnPower"), Maj = x.Maj0, Hp = me.CurrentHp,
            Reward = Amt(me, "SherryDetectiveRewardPower"), San = Amt(me, "PlayedSanThisTurnPower") > 0,
            InvCr = Pw("InvestigationMomentPower")?.DisplayAmount ?? 0, FairyCr = Pw("LittleFairyPower")?.DisplayAmount ?? 0, BurnCr = Pw("DisasterGirlPower")?.DisplayAmount ?? 0,
            Bullets = pl.Relics.FirstOrDefault(q => q.GetType().Name == "MagicalGun")?.DisplayAmount ?? 0,
            Foes = foes.Select(e => new Foe { Hp = e.CurrentHp, Blk = e.Block, Burn = procs * Amt(e, "BurnPower") }).ToArray(),
        };
        if (s0.Dead()) return null;
        void Add(IEnumerable<CardModel> q, List<int> to) { foreach (var c in q) 
            {
                var q0 = Read(c, pl, target); x.Specs.Add(q0); to.Add(x.Specs.Count - 1);
                // a cost cut for one play (potion, 0 this turn) is gone when the card comes back
                int full = Math.Max(0, c.EnergyCost.GetWithModifiers(CostModifiers.None));
                if (!q0.Junk && !q0.Leaves && q0.Free == 0 && c.EnergyCost.HasLocalModifiers && full > q0.Cost)
                { var q1 = q0.With(full); x.Specs.Add(q1); q0.Later = x.Specs.Count - 1; }
            }
        }
        Add(pcs.Hand.Cards, s0.Hand); Add(pcs.DrawPile.Cards, s0.Draw); Add(pcs.DiscardPile.Cards, s0.Disc);
        for (int d = 2; d <= 3; d++) { x.LockSpec[d] = x.Specs.Count; x.Specs.Add(new Spec { Name = "BrokenLock", Draw = d, Leaves = true }); }

        if (combat.Enemies.SelectMany(e => e.Powers).FirstOrDefault(q => q.GetType().Name == "WitheringPresencePower") is { } wp)
        {
            x.Junk = x.Specs.Count; x.Specs.Add(new Spec { Name = "Wither", Junk = true });
            s0.Wither = Math.Max(1, wp.DisplayAmount); x.WitherHit = 6;
        }
        var st = turns.GetOrCreateValue(combat);
        if (st.No != turn) { st.No = turn; st.On = false; st.Hp = foes.Sum(e => (double)e.CurrentHp + e.Block); }
        int runs = (int)p["loop_pilot_n"], cap = (int)p["loop_pilot_cap"];
        (int k, double v, double w, double left, double plays)? best = null;
        var seen = new HashSet<string>();
        int[] styles = x.Specs.Any(q => q.Name == "LoveFlame") ? new[] { 0, 1, 2, 3, 4 } : new[] { 0, 1, 3 };
        foreach (int k in s0.Hand)
        {
            var c = x.Specs[k];
            if (c.Card is not { } card || tried.Contains(card) || !Can(c, s0) || !card.CanPlay(out _, out _) || !seen.Add(c.Name + card.IsUpgraded + c.Cost)) continue;
            foreach (int style in styles)
            {
                double v = 0, lf = 0, pn = 0; int w = 0;
                for (int i = 0; i < runs; i++)
                {
                    var r = new Random(1000 + i * 7919); var s = s0.Copy();
                    Play(x, s, k, r);
                    if (Debug && i == 0) log = new($"      [roll {style}] {c.Name}");
                    v += Rollout(x, s, r, cap, style, out bool win, out double left);
                    if (win) w++; else lf += left;
                    pn += s.Plays;
                    if (log != null) { Console.WriteLine($"{log} => win {win} left {left:F0}"); log = null; }
                }
                v /= runs;
                if (best == null || v > best.Value.v) best = (k, v, (double)w / runs, lf / runs, pn / runs);
            }
        }
        if (Policy.Trace && best is { } t0) Console.WriteLine($"      [pilot?] {x.Specs[t0.k].Name} win {t0.w:F2} v {t0.v:F0} left {t0.left / Math.Max(1, st.Hp):F2} plays {t0.plays:F0}");
        // loop_pilot_part: no kill this turn, but the loop takes this share of all enemy HP and leaves us alive
        // (a real loop only: a big hand spent on damage is the normal plan's decision, it knows setup, block and relics better)
        bool part = best is { } bp && p["loop_pilot_part"] > 0 && (st.On || bp.plays >= 20) && bp.left <= (1 - p["loop_pilot_part"]) * st.Hp;
        if (best is not { } b || !st.On && b.plays < p["loop_pilot_min"] || !part && b.w < (st.On ? p["loop_pilot_keep"] : p["loop_pilot"])) { st.On = false; return null; }
        st.On = true;
        var bc = x.Specs[b.k].Card!;
        return (bc, bc.TargetType == TargetType.AnyEnemy ? target : null);
    }
}
