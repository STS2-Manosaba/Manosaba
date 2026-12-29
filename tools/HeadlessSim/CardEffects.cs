using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// 出牌實測效果：每次打出卡牌後量測「敵人損失的 HP＋格檔、自己獲得的格檔、抽牌數、獲得能量、自己損失的 HP」，
/// 依（角色, 卡, 是否升級）累積平均。mod 機制（人偶、證據、召喚…）的效果不一定寫在標準變數裡，
/// 規劃出牌時若變數讀不到，就改用這裡學到的實測值。
/// 資料存在 output/effects/*.json（每個程序一個檔，載入時加總）。
/// </summary>
static class CardEffects
{
    public sealed class Stat
    {
        public int N { get; set; }
        public double Dmg { get; set; }
        public double Hit { get; set; }   // 受傷的敵人數
        public double Block { get; set; }
        public double Draw { get; set; }
        public double Energy { get; set; }
        public double HpLoss { get; set; }
        public void Add(Stat o) { N += o.N; Dmg += o.Dmg; Hit += o.Hit; Block += o.Block; Draw += o.Draw; Energy += o.Energy; HpLoss += o.HpLoss; }
    }

    static readonly Dictionary<string, Stat> Known = new();
    static readonly Dictionary<string, Stat> Session = new();
    public static bool Enabled = true;
    public static int MinSamples = 3;
    /// <summary>學習模式：樣本不足的卡給探索加成，讓 bot 願意試打。</summary>
    public static bool Learning;
    public static double ExploreBonus = 1.0;

    static string Key(CardModel c) => $"{CardValues.Character}|{c.GetType().Name}{(c.IsUpgraded ? "+" : "")}";

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    public static void Load(string dir)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.GetFiles(dir, "*.json"))
        {
            try
            {
                var d = JsonSerializer.Deserialize<Dictionary<string, Stat>>(File.ReadAllText(f));
                if (d == null) continue;
                foreach (var kv in d)
                {
                    if (!Known.TryGetValue(kv.Key, out var s)) Known[kv.Key] = s = new Stat();
                    s.Add(kv.Value);
                }
            }
            catch { }
        }
        Console.WriteLine($"    card effects: {Known.Count} cards, {Known.Values.Sum(s => s.N)} plays from {dir}");
    }
#endif

    /// <summary>載入合併後的單一 JSON（遊戲內自動戰鬥以內嵌資源 card_effects.json 使用，與模擬器同一份實測值）。</summary>
    public static void LoadJson(string json)
    {
        var d = JsonSerializer.Deserialize<Dictionary<string, Stat>>(json);
        if (d == null) return;
        foreach (var kv in d)
        {
            if (!Known.TryGetValue(kv.Key, out var s)) Known[kv.Key] = s = new Stat();
            s.Add(kv.Value);
        }
    }

#if !MANOSABA_MOD   // simulator-only file I/O; kept out of the mod DLL (Workshop rule 5)
    /// <summary>--learn-only: record these card classes only.</summary>
    public static HashSet<string>? LearnOnly;

    public static void Save(string dir)
    {
        if (LearnOnly != null)
            foreach (var k in Session.Keys.Where(k => !LearnOnly.Contains(k.Split('|')[1].TrimEnd('+'))).ToList()) Session.Remove(k);
        if (Session.Count == 0) return;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"fx_{Environment.ProcessId}_{Guid.NewGuid():N}.json"), JsonSerializer.Serialize(Session));
    }
#endif

    /// <summary>出牌前的快照。</summary>
    public sealed record Snap(Dictionary<Creature, int> Enemy, int Block, int Hand, int Energy, int Hp);

    public static Snap Before(Player player, ICombatState combat, CardModel card)
    {
        var pcs = player.PlayerCombatState!;
        int cost = card.EnergyCost.CostsX ? pcs.Energy : Math.Max(0, card.EnergyCost.GetResolved());
        return new Snap(combat.Enemies.ToDictionary(e => e, e => e.IsAlive ? e.CurrentHp + e.Block : 0),
            player.Creature.Block, pcs.Hand.Cards.Count - 1, pcs.Energy - cost, player.Creature.CurrentHp);
    }

    public static void After(Player player, ICombatState combat, CardModel card, Snap s)
    {
        var pcs = player.PlayerCombatState;
        if (pcs == null) return;
        double dmg = 0; int hit = 0;
        foreach (var (e, before) in s.Enemy)
        {
            int now = e.IsAlive ? e.CurrentHp + e.Block : 0;
            if (before > now) { dmg += before - now; hit++; }
        }
        var st = new Stat
        {
            N = 1, Dmg = dmg, Hit = hit,
            Block = Math.Max(0, player.Creature.Block - s.Block),
            Draw = Math.Max(0, pcs.Hand.Cards.Count - s.Hand),
            Energy = Math.Max(0, pcs.Energy - s.Energy),
            HpLoss = Math.Max(0, s.Hp - player.Creature.CurrentHp),
        };
        var k = Key(card);
        if (!Session.TryGetValue(k, out var a)) Session[k] = a = new Stat();
        a.Add(st);
        // Known 只在啟動時載入，不即時更新：讓戰鬥搜尋的試打與正式打的判斷一致（可重現）

    }

    /// <summary>xc_fx: a card of another character without measurements of ours -> what the other guests measured, else its own character.</summary>
    public static bool Guests;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Stat?> guestStats = new();
    static Stat? GuestStat(CardModel c)
    {
        if (CardValues.Character is not { } me || XcRules.Native(c) is not { } nat || nat == me) return null;
        string nm = c.GetType().Name + (c.IsUpgraded ? "+" : "");
        return guestStats.GetOrAdd(me + "|" + nm, _ =>
        {
            var sum = new Stat();
            foreach (var kv in Known)
                if (kv.Key.EndsWith("|" + nm) && !kv.Key.StartsWith(nat + "|")) sum.Add(kv.Value);
            if (sum.N >= MinSamples) return sum;
            return Known.TryGetValue(nat + "|" + nm, out var own) && own.N >= MinSamples ? own : null;
        });
    }

    /// <summary>學到的平均效果（樣本不足回傳 null）。</summary>
    public static (double dmg, double hits, double block, double draw, double energy, double hpLoss)? Get(CardModel c)
    {
        if (!Enabled) return null;
        if (!Known.TryGetValue(Key(c), out var s) || s.N < MinSamples)
        {
            if (!Guests || GuestStat(c) is not { } gs) return null;
            s = gs;
        }
        return (s.Dmg / s.N, s.Hit / s.N, s.Block / s.N, s.Draw / s.N, s.Energy / s.N, s.HpLoss / s.N);
    }
}
