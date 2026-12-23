using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// Cards of another character in our hands (study 12/23, parameters xc_*): vanilla characters' cards (Colorful Philosophers, Kaleidoscope,
/// Prismatic Gem, Splash) and other Manosaba characters' cards (Kaleidoscope, Prismatic Gem, MindShard, MindExpansion).
/// Two questions: does the card work at all for this player (stars, orbs, Osty, bullets, Kotodama ... = Usable), and what does it do
/// that its variables do not say (Adjust). Own cards, common cards and colorless / event cards are never touched.
/// </summary>
static class XcRules
{
    static readonly string[] Mods = { "HasumiLeia", "HikamiMeruru", "HoshoMago", "JogasakiNoah", "KurobeNanoka", "NatsumeAnan", "NikaidoHiro",
        "SaekiMiria", "SakurabaEma", "SawatariCoco", "ShitoAlisa", "TachibanaSherry", "TonoHanna" };
    static readonly string[] Vanilla = { "Ironclad", "Silent", "Defect", "Regent", "Necrobinder" };
    /// <summary>Parameter prefix of each character's own rules.</summary>
    public static readonly Dictionary<string, string> Prefix = new()
    {
        ["HasumiLeia"] = "leia", ["HoshoMago"] = "mago", ["KurobeNanoka"] = "nano", ["NikaidoHiro"] = "hiro", ["SaekiMiria"] = "miria",
        ["SakurabaEma"] = "ema", ["SawatariCoco"] = "coco", ["ShitoAlisa"] = "alisa", ["TachibanaSherry"] = "sherry", ["TonoHanna"] = "hanna",
    };

    static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, string?> native = new();
    /// <summary>The character whose card pool the card belongs to; null = common / colorless / event / status / curse / token.</summary>
    public static string? Native(CardModel c) => native.GetOrAdd(c.GetType(), _ =>
    {
        string pool = "";
        try { pool = c.Pool.GetType().Name; } catch { }
        foreach (var v in Vanilla) if (pool == v + "CardPool") return v;
        foreach (var m in Mods) if (pool == m + "CardPool") return m;
        return null;
    });
    static string CharOf(Player? p) => p?.Character?.GetType().Name ?? "";
    public static string? Foreign(CardModel c, Player? p) => p != null && Native(c) is { } n && n != CharOf(p) ? n : null;
    public static bool IsVanilla(string? ch) => ch != null && Array.IndexOf(Vanilla, ch) >= 0;

    static int Amt(Creature c, string n) => c.Powers.FirstOrDefault(pw => pw.GetType().Name == n)?.Amount ?? 0;
    static bool Relic(Player p, params string[] names) => p.Relics.Any(r => names.Contains(r.GetType().Name));
    static double Base(CardModel c, string k) => c.DynamicVars.TryGetValue(k, out var v) ? (double)v.BaseValue : 0;
    static string N(CardModel c) => c.GetType().Name;

    // ───────────── variables that are not what their name says ─────────────

    /// <summary>xc_vars: read every Var of these cards through Fix (set with the policy, like the calc_fix flags).</summary>
    public static bool Vars;
    /// <summary>card -> variables that are a threshold, a cost change, a later / conditional gain or a generation count.</summary>
    static readonly Dictionary<string, string[]> Ignore = new()
    {
        ["DanseMacabre"] = ["Energy"], ["BansheesCry"] = ["Energy"], ["Melancholy"] = ["Energy"], ["Orbit"] = ["Energy"], ["HeavenlyDrill"] = ["Energy"],
        ["RightHandHand"] = ["Energy"], ["Sunder"] = ["Energy"], ["Demesne"] = ["Energy", "Cards"], ["Pyre"] = ["Energy"], ["Friendship"] = ["Energy"],
        ["Transfigure"] = ["Energy"], ["DrumOfBattle"] = ["Energy"],
        ["Hegemony"] = ["Energy"], ["ChargeBattery"] = ["Energy"], ["RefineBlade"] = ["Energy"], ["Invoke"] = ["Energy"], ["Convergence"] = ["Energy"],
        ["Scavenge"] = ["Energy"], ["Delay"] = ["Energy"], ["Sidestep"] = ["Energy"],
        ["Cacophony"] = ["Cards", "Damage"], ["MakeItSo"] = ["Cards"], ["Charge"] = ["Cards"], ["DrainPower"] = ["Cards"], ["PaleBlueDot"] = ["Cards", "CardPlay"],
        ["Reave"] = ["Cards"], ["GraveWarden"] = ["Cards"], ["CaptureSpirit"] = ["Cards"], ["GlimpseBeyond"] = ["Cards"], ["Seance"] = ["Cards"],
        ["BladeDance"] = ["Cards"], ["BladeOfInk"] = ["Cards"], ["CloakAndDagger"] = ["Cards"], ["UpMySleeve"] = ["Cards"], ["BladeSymphony"] = ["Cards"],
        ["HiddenDaggers"] = ["Cards"], ["BundleOfJoy"] = ["Cards"], ["SpectrumShift"] = ["Cards"], ["CallOfTheVoid"] = ["Cards"],
        ["ForegoneConclusion"] = ["Cards"], ["GuidingStar"] = ["Cards"], ["Glow"] = ["Cards"], ["Haunt"] = ["HpLoss"], ["Rupture"] = ["StrengthPower"],
    };
    /// <summary>Energy that arrives next turn (value kept as a flat bonus, not this turn's budget).</summary>
    static readonly HashSet<string> NextEnergy = new() { "Hegemony", "ChargeBattery", "RefineBlade", "Invoke", "Convergence", "Scavenge", "Delay", "Sidestep" };
    static readonly Dictionary<string, double> EnergyPerTurn = new() { ["Demesne"] = 1.4, ["Pyre"] = 1, ["Friendship"] = 1, ["Orbit"] = 0.7 };

    /// <summary>Corrected amount of a vanilla character's card variable, or null = as it stands.</summary>
    public static double? Fix(CardModel c, string key)
    {
        string n = N(c);
        if (n == "Friendship" && key == "StrengthPower" && IsVanilla(Native(c))) return -Base(c, key);   // loses Strength
        return Ignore.TryGetValue(n, out var ks) && Array.IndexOf(ks, key) >= 0 && IsVanilla(Native(c)) ? 0 : null;
    }

    // ───────────── does the card work for this player? ─────────────

    /// <summary>Character-locked cards (IsPlayable asks for the character).</summary>
    static readonly HashSet<string> Locked = new() { "FanService", "SearchAnalyzeSolve", "HighSense", "WitchIslandTreasureMap" };
    static readonly HashSet<string> OrbPayoff = new() { "Defragment", "BiasedCognition", "Hotfix", "Synchronize", "Capacitor", "Loop", "Dualcast", "MultiCast",
        "Quadcast", "Coolant", "Thunder", "Hailstorm", "TeslaCoil", "Barrage", "Voltaic", "Modded" };
    /// <summary>Orb channelled and copies (-1 = one per enemy, -2 = one per energy; "LFD" = one of each).</summary>
    static readonly Dictionary<string, (string orb, int n)> Channel = new()
    {
        ["BallLightning"] = ("L", 1), ["ColdSnap"] = ("F", 1), ["Coolheaded"] = ("F", 1), ["Darkness"] = ("D", 1), ["Fusion"] = ("P", 1), ["Glacier"] = ("F", 2),
        ["Glasswork"] = ("G", 1), ["IceLance"] = ("F", 3), ["MeteorStrike"] = ("P", 3), ["Null"] = ("D", 1), ["Rainbow"] = ("LFD", 1), ["Refract"] = ("G", 2),
        ["ShadowShield"] = ("D", 1), ["Zap"] = ("L", 1), ["Chaos"] = ("R", 1), ["ConsumingShadow"] = ("D", 2), ["Chill"] = ("F", -1), ["Tempest"] = ("L", -2),
    };
    static readonly HashSet<string> OrbSource = new(Channel.Keys) { "Spinner", "LightningRod", "Storm", "TrashToTreasure", "Hibernate" };
    static readonly HashSet<string> OstyCards = new() { "Unleash", "Fetch", "Flatten", "Poke", "HighFive", "Protector", "Rattle", "RightHandHand", "Snap", "Squeeze",
        "SicEm", "Sacrifice", "Calcify", "BoneShards" };
    static readonly HashSet<string> OstySource = new() { "Afterlife", "Bodyguard", "Cleanse", "Dirge", "LegionOfBone", "NecroMastery", "PullAggro", "Reanimate", "Spur", "Invoke" };
    static readonly HashSet<string> ShivPayoff = new() { "Accuracy", "PhantomBlades", "KnifeTrap" };
    static readonly HashSet<string> ShivSource = new() { "BladeDance", "BladeOfInk", "BladeSymphony", "CloakAndDagger", "FanOfKnives", "HiddenDaggers", "InfiniteBlades", "LeadingStrike", "StormOfSteel", "UpMySleeve" };
    static readonly HashSet<string> PoisonPayoff = new() { "Accelerant", "BubbleBubble", "Mirage" };
    static readonly HashSet<string> SoulPayoff = new() { "Haunt", "DevourLife" };
    static readonly HashSet<string> SoulSource = new() { "CaptureSpirit", "Dirge", "GlimpseBeyond", "GraveWarden", "Reave", "Seance", "Severance" };
    static readonly HashSet<string> BladePayoff = new() { "Parry", "SwordSage" };
    static readonly HashSet<string> StarPayoff = new() { "BlackHole", "ChildOfTheStars", "Radiate" };
    static readonly HashSet<string> StatusPayoff = new() { "Iteration", "Smokestack", "TrashToTreasure", "FlakCannon" };
    static readonly HashSet<string> LiveOnly = new() { "InfiniteMirror", "ShowerStream", "SimultaneousViewing" };

    static double StarGain(CardModel c) => N(c) switch
    {
        "Genesis" => 2 * Base(c, "StarsPerTurn"), "HiddenCache" => Base(c, "Stars") + Base(c, "StarNextTurnPower"),
        "Radiate" or "KnockoutBlow" or "RoyalGamble" => 0, _ => Base(c, "Stars"),
    };
    public static int StarCost(CardModel c)
    {
        if (c.HasStarCostX) return 1;
        if (c.CombatState == null) return Math.Max(0, c.CanonicalStarCost);
        try { return Math.Max(0, c.GetStarCostWithModifiers()); } catch { return 0; }
    }
    static bool Poisons(CardModel k) => k.TargetType != TargetType.Self && Base(k, "PoisonPower") > 0 && N(k) != "BubbleBubble"
        || N(k) is "NoxiousFumes" or "Envenom" or "CorrosiveWave";

    /// <summary>
    /// 1 = works, 0 = cannot be played or does nothing for this player with these other cards, between = works only when something else is drawn first.
    /// others = the deck (picking) or the combat piles (playing), without the card itself.
    /// </summary>
    public static double Usable(CardModel c, Player player, IReadOnlyList<CardModel> others)
    {
        if (Foreign(c, player) is not { } from) return 1;
        string n = N(c), me = CharOf(player);
        double Src(Func<CardModel, bool> f) => others.Count(f) is > 0 and var k ? Math.Min(1, 0.3 + 0.25 * k) : 0;
        if (Locked.Contains(n)) return 0;
        switch (from)
        {
            case "Regent":
            {
                int cost = StarCost(c);
                bool relic = Relic(player, "DivineRight", "DivineDestiny", "LunarPastry");
                double income = others.Sum(StarGain);
                // stars are kept between turns: one deck cycle's gain has to pay for the card
                if (cost > 0) return Math.Min(1, ((relic ? 3 : 0) + income + (player.PlayerCombatState?.Stars ?? 0)) / cost) * (relic ? 1 : 0.8);
                if (StarPayoff.Contains(n)) return relic || income > 0 ? 0.6 : 0;
                if (BladePayoff.Contains(n)) return Src(k => Base(k, "Forge") > 0 || N(k) == "Furnace");
                break;
            }
            case "Defect":
            {
                bool orbs = me == "JogasakiNoah" || player.BaseOrbSlotCount > 0 || player.PlayerCombatState?.OrbQueue.Orbs.Count > 0;
                if (OrbPayoff.Contains(n) && !orbs)
                {
                    double s = Src(k => OrbSource.Contains(N(k)));
                    return n == "Modded" ? Math.Max(0.5, s) : s;
                }
                if (StatusPayoff.Contains(n)) return n == "FlakCannon" ? 0.3 : 0.2;
                break;
            }
            case "Necrobinder":
                if (OstyCards.Contains(n) && !Relic(player, "BoundPhylactery", "PhylacteryUnbound") && player.IsOstyMissing)
                    return Src(k => OstySource.Contains(N(k)));
                if (SoulPayoff.Contains(n)) return Src(k => SoulSource.Contains(N(k)));
                if (n is "Shroud" or "TimesUp") return Src(k => Base(k, "DoomPower") > 0 && k.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies);
                break;
            case "Silent":
                if (ShivPayoff.Contains(n)) return Src(k => ShivSource.Contains(N(k)));
                if (PoisonPayoff.Contains(n)) return Src(Poisons);
                break;
            case "Ironclad":
                if (n == "Tank" && player.RunState.Players.Count <= 1) return 0;   // solo: only the double damage taken
                break;
            case "KurobeNanoka":
                if (!Relic(player, "MagicalGun") && (c.DynamicVars.ContainsKey("BulletCost") || n == "Reload"
                    || c.DynamicVars.ContainsKey("AccuratePower") && Base(c, "Damage") + Base(c, "Block") <= 0)) return 0;
                break;
            case "NatsumeAnan":
                if (Relic(player, "Clipboard")) break;
                double kc = Base(c, "KotodamaCost");
                if (kc > 0 || n is "Urusai" or "BookOfGreatOldOnes") return Math.Min(1, others.Sum(k => Base(k, "KotodamaGain")) / Math.Max(1, kc)) * 0.8;
                break;
            case "SawatariCoco":
                if (LiveOnly.Contains(n)) return Amt(player.Creature, "LiveStreamModePower") > 0 ? 1 : Src(CocoRules.LiveGiver);
                if (n == "EscapeWitchIsland") return Src(k => N(k) == "Prison");
                if (n == "FoundYou") return Src(k => Policy.MajokaGain(k) >= 10);
                break;
            case "ShitoAlisa":
                if (n is "LoveFlame" or "MagicianRed")
                    return Math.Min(1, (Amt(player.Creature, "FireballSwarmPower") + others.Sum(k => N(k) is "BurnCap" or "Flaming" or "SweepUp" ? 1 : Base(k, "FireballSwarmPower"))) / (n == "LoveFlame" ? 2 : 4));
                break;
            case "NikaidoHiro":
                if (n is "EmaDogBite" or "EmaDogAttack") return Src(k => Base(k, "Summon") > 0 && Native(k) == "NikaidoHiro");
                if (n == "MusouKen") return Src(Policy.IsStanceCard);
                if (n == "WitchesSabbath") return Src(k => Policy.MajokaGain(k) >= 10);
                break;
            case "HikamiMeruru":
                if (n == "AddFirewood" && !Relic(player, "WitchesCauldron")) return 0;
                break;
        }
        return 1;
    }

    static List<CardModel> Piles(PlayerCombatState pcs, CardModel c) =>
        pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();

    /// <summary>xc_use: deck-aware pick value. A card that does nothing for us is a dead draw whatever its text score says.</summary>
    public static double PickAdjust(CardModel c, Player player, double q)
    {
        double u = Usable(c, player, player.Deck.Cards.Where(k => k != c).ToList());
        return u >= 1 || q <= 0 ? q : q * u;
    }

    /// <summary>xc_select: an option of a choose-a-card screen that cannot be played now, or does nothing.</summary>
    public static bool DeadNow(CardModel c, Player player)
    {
        if (Foreign(c, player) is not { } from || player.PlayerCombatState is not { } pcs) return false;
        if (StarCost(c) > pcs.Stars) return true;
        if (from == "Necrobinder" && OstyCards.Contains(N(c)) && N(c) != "Calcify" && player.IsOstyMissing) return true;
        return !Policy.ConditionMet(c) || Usable(c, player, Piles(pcs, c)) <= 0;
    }

    // ───────────── what the card does now ─────────────

    /// <summary>
    /// xc_play: corrects one candidate that belongs to another character. false = do not play it (it does nothing).
    /// powerVal = the generic lasting-power value already in other.
    /// </summary>
    public static bool Adjust(Policy p, CardModel c, Player player, PlayerCombatState pcs, List<Creature> enemies, int energy, double rem, double powerVal, int majoka,
        ref double dmg, ref double aoeDmg, ref double block, ref double other, ref int prio)
    {
        if (Foreign(c, player) is not { } from) return true;
        string n = N(c);
        var me = player.Creature;
        double wd = p["w_damage"] / 10.0, later = Math.Clamp(rem - 1, 0, 6), hpw = p["w_hp_taken"], mul = RelicRules.MajokaMultiplier(majoka);
        // X costs paid with stars / Kotodama we do not have: legal to play, does nothing
        if (IsVanilla(from) && c.HasStarCostX && pcs.Stars <= 0) return false;
        if (n == "Urusai" && Policy.KotodamaOf(player) <= 0) return false;
        // payoff cards whose other half is not in the deck: no lasting value, no reason to spend the energy
        if (c.Type == CardType.Power || OrbPayoff.Contains(n) || OstyCards.Contains(n) || PoisonPayoff.Contains(n) || ShivPayoff.Contains(n))
        {
            double u = Usable(c, player, Piles(pcs, c));
            if (u <= 0) return false;
            if (u < 1 && c.Type == CardType.Power) other -= (1 - u) * powerVal;
        }
        if (!IsVanilla(from)) return true;
        if (NextEnergy.Contains(n)) other += p["w_energy"] * Base(c, "Energy") * (rem > 1.5 ? 1 : 0.2);
        if (EnergyPerTurn.TryGetValue(n, out double ept)) other += p["w_energy"] * ept * later;
        if (from == "Necrobinder")
        {
            // Osty: his attacks do nothing while he is missing; a summon is HP that takes the hits first
            if (OstyCards.Contains(n) && n != "Calcify")
            {
                if (player.IsOstyMissing) return false;
                if (Base(c, "OstyDamage") is > 0 and var od)
                {
                    double d = (od + Amt(me, "CalcifyPower")) * Math.Max(1, Policy.Hits(c));
                    if (c.TargetType == TargetType.AllEnemies) { aoeDmg = d; dmg = 0; } else dmg = d;
                }
            }
            if (Base(c, "Summon") is > 0 and var sm && n is not ("NecroMastery" or "Invoke" or "Dirge")) { block += 0.8 * sm; prio = Math.Min(prio, 2); }
            if (SoulSource.Contains(n) && n != "Dirge") other += 0.35 * Math.Max(1, n == "Severance" ? 3 : Base(c, "Cards")) * Math.Min(1, later / 2);   // Soul: 0 cost, draw 2
        }
        if (from == "Defect" && Channel.TryGetValue(n, out var ch))
        {
            double blockAdd = 0, other0 = 0, all = 0, rnd = 0;
            int count = ch.n > 0 ? ch.n : ch.n == -1 ? enemies.Count : energy;
            var orbs = ch.orb == "LFD" ? new List<string> { "L", "F", "D" } : Enumerable.Repeat(ch.orb, count).ToList();
            int cap = Math.Max(1, pcs.OrbQueue.Capacity);
            double focus = Amt(me, "FocusPower");
            var q = pcs.OrbQueue.Orbs.Select(o => (kind: o.GetType().Name[..1], pas: (double)o.PassiveVal, ev: (double)o.EvokeVal)).ToList();
            foreach (var k in orbs)
            {
                if (q.Count >= cap)
                {
                    var o = q[0]; q.RemoveAt(0);
                    if (o.kind == "F") blockAdd += o.ev;
                    else if (o.kind == "P") other0 += p["w_energy"] * 2;
                    else if (o.kind == "G") all += o.ev;
                    else rnd += o.ev;
                }
                q.Add(k switch { "L" => ("L", 3 + focus, 8 + focus), "F" => ("F", 2 + focus, 5 + focus), "D" => ("D", 6 + focus, 6.0), "P" => ("P", 1.0, 2.0), "G" => ("G", 4 + focus, 8 + 2 * focus), _ => ("L", 2.5, 6.0) });
            }
            // the orbs this card leaves behind: passive at the end of this turn and of about two more, then the evoke
            double keep = Math.Min(later, 2);
            foreach (var o in q.Skip(Math.Max(0, q.Count - orbs.Count)))
            {
                if (o.kind == "F") { blockAdd += o.pas; other0 += hpw * 0.7 * o.pas * keep; }
                else if (o.kind == "L") { rnd += o.pas; other0 += wd * (o.pas * keep + (later > 0 ? 0.5 * o.ev : 0)); }
                else if (o.kind == "D") other0 += wd * 6 * keep;
                else if (o.kind == "P") other0 += p["w_energy"] * keep;
                else if (o.kind == "G") { all += o.pas; other0 += wd * enemies.Count * o.pas * 0.5 * keep; }
            }
            // the measured averages of these cards already hold part of the evokes: replace what is not on the card itself
            if (Base(c, "Damage") + Base(c, "CalculatedDamage") <= 0) dmg = aoeDmg = 0;
            if (Base(c, "Block") <= 0) block = 0;
            block += blockAdd; other += other0; aoeDmg += all;
            if (enemies.Count == 1) dmg += rnd; else other += wd * 0.9 * rnd;
        }
        if (n == "LightningRod") other += wd * 9 * Math.Min(1, later);
        if (n == "Spinner") other += wd * enemies.Count * 6 * later - powerVal;
        if (from == "Silent" && ShivSource.Contains(n) && n is not ("FanOfKnives" or "InfiniteBlades"))
        {
            // Shivs cost 0: their damage is this turn's damage
            double cnt = n == "StormOfSteel" ? Math.Max(0, pcs.Hand.Cards.Count - 1) : n == "HiddenDaggers" ? 2 : Math.Max(Base(c, "Shivs"), Base(c, "Cards"));
            dmg = (n == "LeadingStrike" ? Policy.AttackDamage(c) : 0) + cnt * (4 + Amt(me, "AccuracyPower") + Amt(me, "StrengthPower")) * mul;
        }
        if (Base(c, "Forge") is > 0 and var fg)
        {
            // Sovereign Blade (2 energy, 10 damage + everything forged, kept in hand): played about every third turn left
            bool have = Piles(pcs, c).Any(k => N(k) == "SovereignBlade");
            double plays = Math.Clamp(rem / 3, 0.3, 2);
            other -= p["w_var_other"] * fg;
            other += wd * mul * 0.8 * plays * (fg + (have ? 0 : 10)) - (have ? 0 : p["w_energy"] * 1.2 * plays);
        }
        return true;
    }
}
