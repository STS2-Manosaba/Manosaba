using System.Reflection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Rngs;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

/// <summary>Thrown to stop a fight replay at the search point (or when a replay no longer matches the real line).</summary>
sealed class PimcPause : Exception { }

/// <summary>
/// Card-play search for elite/boss fights (sim only; idea from AlphaDefect's PIMC search, arXiv 2611.31076).
/// The sim cannot clone a combat, so a decision point is reached by restoring the room save and replaying the fight's
/// earlier decisions (the sim is deterministic per seed; every decision's state fingerprint is checked).
/// At a decision the bot's top distinct cards are each played in the same resampled worlds (draw pile order and
/// combat RNG streams reseeded: no hidden information), the bot finishes the fight greedily, and the greedy card
/// is replaced only when another card's paired advantage is above Se standard errors.
/// </summary>
static class Pimc
{
    public static bool Enabled;
    /// <summary>boss | big (elite + boss) | all (also hallway fights)</summary>
    public static string Rooms = "big";
    public static int K = 4, N1 = 4, N2 = 8;
    public static double Se = 2.0, MinGain = 0.5;
    public static string? LogPath;
    /// <summary>--pimc-cap N: search only where a card takes part that was compared fewer than N times in this process (starter cards never count);
    /// for judging the play of every single card instead of winning fights.</summary>
    public static int Cap;
    static readonly Dictionary<string, int> Seen = new();
    public static readonly List<string> LogRows = new();

    // ---- per-replay state ----
    /// <summary>0 off, 1 real line (pause at Script.Count), 2 rollout (branch at Script.Count, then greedy)</summary>
    public static int Mode;
    public static List<int> Script = new();
    /// <summary>State fingerprint of each decision of the real line.</summary>
    public static List<string> Fps = new();
    public static int Decision, BranchRank, SampleSeed;
    /// <summary>Gauntlet rollout result (set by GauntletOneCore in rollout mode).</summary>
    public static double? LastUtility;
    public static bool Invalid;
    public static List<int> PauseRanks = new();
    public static List<string> PauseNames = new();
    public static string PauseInfo = "", PauseFeat = "";

    // ---- stats ----
    public static int Searched, Switched, Fallbacks, Rollouts, InvalidRollouts, Fights;

    public static bool RoomOk(MapPointType t) => Rooms switch
    {
        "boss" => t == MapPointType.Boss,
        "all" => t is MapPointType.Boss or MapPointType.Elite or MapPointType.Monster,
        _ => t is MapPointType.Boss or MapPointType.Elite,
    };

    /// <summary>Called for every card decision of a single-player fight (pick = the bot's own choice).</summary>
    public static (CardModel card, Creature? target)? OnDecision(Policy policy, Player player, ICombatState combat, int turn,
        ISet<CardModel> tried, (CardModel card, Creature? target) pick)
    {
        if (Mode == 0) return pick;
        int d = Decision++;
        if (d > Script.Count) return pick;   // rollout tail: the bot plays on
        string fp = Fingerprint(player, combat, turn);
        if (d < Script.Count)
        {
            if (d < Fps.Count && Fps[d] != fp) { Invalid = true; throw new PimcPause(); }
            return Rank(policy, player, combat, turn, tried, pick, Script[d]) ?? Fail();
        }
        if (Mode == 1)
        {
            // search point of the real line: list the distinct candidates, then stop the replay
            Fps.Add(fp);
            PauseRanks.Clear(); PauseNames.Clear();
            var dc = policy.DistillCandidates(player, combat, turn, tried, K);
            if (dc.Count == 0 || !ReferenceEquals(dc[0].Pick.card, pick.card)) { Invalid = true; throw new PimcPause(); }   // ChooseCard must be repeatable
            if (Cap > 0)
            {
                bool Fresh(CardModel c) => c.Rarity is not (CardRarity.Basic or CardRarity.Status or CardRarity.Curse) && Seen.GetValueOrDefault(c.GetType().Name) < Cap;
                bool first = Fresh(dc[0].Pick.card);
                var keep = dc.Where((x, i) => i == 0 || Fresh(x.Pick.card) || first && i <= 2).Take(4).ToList();
                if (!keep.Any(x => Fresh(x.Pick.card)) || keep.Count < 2) { PauseRanks.Clear(); Script.Add(0); return pick; }
                foreach (var n in keep.Select(x => x.Pick.card.GetType().Name).Distinct()) Seen[n] = Seen.GetValueOrDefault(n) + 1;
                dc = keep;
            }
            var cand = new List<string>();
            foreach (var x in dc) { PauseRanks.Add(x.Rank); PauseNames.Add(x.Key); cand.Add($"{x.Pick.card.Type}:{x.Cost}"); }
            // distillation features of each candidate vs the bot's first choice (same function the in-game re-ranker uses)
            PauseFeat = string.Join(";", dc.Select(x => string.Join(" ", Policy.DistillFeatures(player, combat, turn, dc[0], x)
                .Select(v => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)))));
            // state features for distillation analysis (pimc_feat.py); "T.. HP .." prefix kept for older scripts
            var foes = combat.Enemies.Where(e => e.IsAlive).ToList();
            PauseInfo = $"T{turn} HP {player.Creature.CurrentHp} E {player.PlayerCombatState?.Energy} MaxHp {player.Creature.MaxHp} Blk {player.Creature.Block} " +
                        $"In {Policy.IncomingDamage(player, combat)} Foes {foes.Count} FoeHp {foes.Sum(e => e.CurrentHp + e.Block)} " +
                        $"Draw {player.PlayerCombatState?.DrawPile.Cards.Count} Pots {player.Potions.Count()} Cand {string.Join("/", cand)} " +
                        $"hand {string.Join("/", player.PlayerCombatState?.Hand.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "")) ?? [])}";
            throw new PimcPause();
        }
        // rollout branch point: same state as the real line, then resample the hidden information
        if (d < Fps.Count && Fps[d] != fp) { Invalid = true; throw new PimcPause(); }
        Resample(player, combat, SampleSeed);
        return Rank(policy, player, combat, turn, tried, pick, BranchRank) ?? Fail();
    }

    static (CardModel card, Creature? target)? Fail() { Invalid = true; throw new PimcPause(); }

    /// <summary>The bot's r-th ranked card: its choice after excluding its first r choices (same as --cfx).</summary>
    static (CardModel card, Creature? target)? Rank(Policy policy, Player player, ICombatState combat, int turn,
        ISet<CardModel> tried, (CardModel card, Creature? target) pick, int r)
    {
        if (r == 0) return pick;
        var ex = new HashSet<CardModel>(tried);
        (CardModel card, Creature? target)? alt = pick;
        for (int i = 0; i < r && alt != null; i++) { ex.Add(alt.Value.card); alt = policy.ChooseCard(player, combat, turn, ex); }
        return alt;
    }

    static string Key((CardModel card, Creature? target) p, ICombatState combat)
    {
        int ti = p.target == null ? -1 : combat.Enemies.ToList().IndexOf(p.target);
        return p.card.GetType().Name + (p.card.IsUpgraded ? "+" : "") + (ti >= 0 ? "@" + ti : "");
    }

    static string Fingerprint(Player player, ICombatState combat, int turn)
    {
        var pcs = player.PlayerCombatState;
        return $"{turn}|{player.Creature.CurrentHp}|{player.Creature.Block}|{pcs?.Energy}|" +
               string.Join(",", pcs?.Hand.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "")) ?? []) +
               $"|{pcs?.DrawPile.Cards.Count}|{pcs?.DiscardPile.Cards.Count}|" +
               string.Join(",", combat.Enemies.Select(e => $"{e.CurrentHp}+{e.Block}")) + "|" + player.Potions.Count();
    }

    static readonly FieldInfo? CardsField = typeof(CardPile).GetField("_cards", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly RunRngType[] CombatStreams =
    {
        RunRngType.Shuffle, RunRngType.MonsterAi, RunRngType.CombatCardGeneration, RunRngType.CombatPotionGeneration,
        RunRngType.CombatCardSelection, RunRngType.CombatEnergyCosts, RunRngType.CombatTargets, RunRngType.CombatOrbs,
    };

    /// <summary>New draw pile order and new combat RNG streams: the hidden information of this sample.</summary>
    static void Resample(Player player, ICombatState combat, int seed)
    {
        var rnd = new System.Random(seed);
        if (player.PlayerCombatState?.DrawPile is { } pile && CardsField?.GetValue(pile) is List<CardModel> cards)
            for (int i = cards.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); (cards[i], cards[j]) = (cards[j], cards[i]); }
        var rngs = player.RunState.Rng;
        foreach (var t in CombatStreams)
            rngs.MockRng(t, (ulong)(uint)rnd.Next() << 16 ^ (ulong)(uint)rnd.Next());
    }

    /// <summary>Rollout result in HP units: HP left + 5 per potion kept; a death is far worse, less so the closer it came.</summary>
    public static double Utility(Player pl, double enemyLeft) =>
        pl.Creature.IsDead ? -100 - 50 * enemyLeft : pl.Creature.CurrentHp + 5 * pl.Potions.Count();

    /// <summary>Paired mean and standard error of a - b over samples where both rollouts were valid.</summary>
    public static (double mean, double se, int n) Paired(List<double?> a, List<double?> b)
    {
        var d = a.Zip(b).Where(p => p.First.HasValue && p.Second.HasValue).Select(p => p.First!.Value - p.Second!.Value).ToList();
        if (d.Count == 0) return (0, double.PositiveInfinity, 0);
        double m = d.Average();
        double sd = d.Count > 1 ? Math.Sqrt(d.Sum(x => (x - m) * (x - m)) / (d.Count - 1)) : double.PositiveInfinity;
        return (m, sd / Math.Sqrt(d.Count), d.Count);
    }
}
