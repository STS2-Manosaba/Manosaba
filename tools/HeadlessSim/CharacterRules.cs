using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// 角色專屬規則：補上「打出當下量不到」的延遲效果價值（mod 機制）。
/// 每條規則依原始碼的實際機制撰寫；只影響 bot 的估值，不改變遊戲。
/// </summary>
static class CharacterRules
{
    /// <summary>
    /// 預設關閉（--rules 開啟）。驗證（種子 2000、搜尋 5、Meruru 30 局）：無規則 19.33 分／第一幕過關 8；
    /// 全開 12.67／3；只關 PotionSelect 14.93／4；只關 AddFirewood 14.43／4。手寫加分讓 bot 用這些牌取代攻擊／格檔，反而變弱。
    /// </summary>
    public static bool Enabled;
    /// <summary>逐條驗證用：SIM_RULE_SKIP=卡名,卡名 關閉指定規則。</summary>
    static readonly HashSet<string> Skip = (Environment.GetEnvironmentVariable("SIM_RULE_SKIP") ?? "").Split(',').ToHashSet();

    /// <summary>此角色是否應積極使用藥水（藥水本身就是引擎的一部分）。</summary>
    public static bool PotionEngine(Player player) =>
        Enabled && PotionEngineOn && CardValues.Character == "HikamiMeruru";

    /// <summary>驗證：開啟後 Meruru 分數下降（藥水提早用完、Boss／菁英時沒藥水），預設關閉；積極用藥交給搜尋的變體 4 決定。</summary>
    public static bool PotionEngineOn = Environment.GetEnvironmentVariable("SIM_POTION_ENGINE") == "1";

    /// <summary>出牌時額外加到 other 的價值，以及等效的格檔／傷害（無法從變數或實測得到時）。</summary>
    public static (double other, double block, double dmg) PlayBonus(CardModel c, Player player)
    {
        if (!Enabled) return (0, 0, 0);
        var name = c.GetType().Name;
        if (Skip.Contains(name)) return (0, 0, 0);
        switch (CardValues.Character)
        {
            case "HikamiMeruru":
                // 魔女釜：火力 = 使用／丟棄藥水時產生觸媒的機率（戰鬥開始 20，上限 100）
                if (name == "AddFirewood") return (player.Potions.Any() || HasInDeck(player, "PotionSelect") ? 1.0 : 0.4, 0, 0);
                // 選藥：連續兩次自動使用下級藥水（格檔／回復／力量）
                if (name == "PotionSelect") return (1.0, c.IsUpgraded ? 15 : 10, 0);
                break;
        }
        return (0, 0, 0);
    }

    static bool HasInDeck(Player p, string cls) => p.Deck.Cards.Any(k => k.GetType().Name == cls);
}


/// <summary>
/// Noah 祖瑪（ZumaPower）與縫隙調色（PaletteGap）：玩家要指定插入的縫隙，bot 原本永遠插在最後。
/// 規則依 JogasakiNoah/Powers/ZumaPower.cs、Cards/PaletteGap.cs、Cards/OrbGapChannelHelper.cs：
/// 縫隙調色凝聚 Repeat 顆同色球（紅 40%／藍 40%／黃 20%，選位置後才決定顏色）；欄位滿時先激發最前面一顆、插入位置前移一格；
/// 每顆球凝聚後若有 3 顆以上相鄰同類顏料球就一起激發，連鎖倍率 ×2／×4／×8，每激發 1 顆抽 1 張。
/// </summary>
static class NoahRules
{
    static readonly (string orb, double p)[] Colors = { ("RedPaintOrb", 0.4), ("BluePaintOrb", 0.4), ("YellowPaintOrb", 0.2) };
    static readonly HashSet<string> Paint = new() { "RedPaintOrb", "BluePaintOrb", "YellowPaintOrb", "OrangePaintOrb", "GreenPaintOrb", "PurplePaintOrb" };

    /// <summary>赤血操術卡（JogasakiNoah/Cards/BloodManipulationCards.cs）：產生血球佔顏料球格。</summary>
    static readonly HashSet<string> Blood = new() { "PiercingBlood", "SuperNova", "Sekirinyakudou", "Kesseiseki", "Sekibaku", "Karibarai", "Hyakuren", "BloodDraw", "Ketsujin", "Shiou" };

    static int Count(IEnumerable<CardModel> cards, Func<string, bool> f) => cards.Count(k => f(k.GetType().Name));

    /// <summary>
    /// 體系衝突（選卡）：色彩化（放空，八色齊全勝利）與祖瑪（只凝聚紅藍黃、三色消除）、赤血操術（血球佔格）互相牴觸。
    /// 牌組已有其中一方時，另一方扣分；同體系不加分（由評分本身反映）。
    /// </summary>
    public static double PickConflict(CardModel c, Player? player)
    {
        if (player == null) return 0;
        string n = c.GetType().Name;
        var deck = player.Deck.Cards;
        bool spaceOut = Count(deck, k => k == "SpaceOut") > 0;
        bool zuma = Count(deck, k => k == "Zuma") > 0;
        int blood = Count(deck, Blood.Contains);
        if (n == "SpaceOut") return (zuma ? -1.0 : 0) - 0.15 * blood;
        if (n == "Zuma") return spaceOut ? -1.0 : 0;
        if (Blood.Contains(n)) return spaceOut ? -0.3 : 0;
        return 0;
    }

    /// <summary>體系衝突（出牌）：色彩化生效中不打祖瑪；祖瑪生效中放空的勝利條件幾乎不可能 → 降低價值。</summary>
    public static double PlayConflict(CardModel c, Player player)
    {
        string n = c.GetType().Name;
        bool spaceOutOn = player.Creature.Powers.Any(pw => pw.GetType().Name == "SpaceOutPower");
        if (n == "Zuma" && spaceOutOn) return -3;
        if (n == "SpaceOut" && HasZuma(player)) return -2;
        return 0;
    }

    /// <summary>放空生效時，激發顏料球的牌（OrbEvokeType Front/All）會減少顏色種類；已湊滿 8 色（回合結束即勝利）時幾乎不打。回傳損失（≥0）。</summary>
    public static double SpaceOutEvokeLoss(CardModel c, Player player)
    {
        if (c.OrbEvokeType == MegaCrit.Sts2.Core.Entities.Cards.OrbEvokeType.None) return 0;
        if (!player.Creature.Powers.Any(pw => pw.GetType().Name == "SpaceOutPower")) return 0;
        var orbs = player.PlayerCombatState?.OrbQueue?.Orbs.Select(o => o.GetType().Name).ToList();
        if (orbs == null || orbs.Count == 0) return 0;
        static int Distinct(IEnumerable<string> q) => q.Where(o => o.EndsWith("PaintOrb")).Distinct().Count();
        int before = Distinct(orbs);
        int after = c.OrbEvokeType == MegaCrit.Sts2.Core.Entities.Cards.OrbEvokeType.All ? 0 : Distinct(orbs.Skip(1));
        return (before >= 8 && after < 8 ? 20 : 0) + 1.5 * (before - after);
    }

    public static bool HasZuma(Player player) => player.Creature.Powers.Any(pw => pw.GetType().Name == "ZumaPower" && pw.Amount > 0);

    /// <summary>插入後的期望激發價值（激發顆數 × 連鎖倍率），以及相鄰同色對數（為下次湊三顆鋪路）。</summary>
    static double Simulate(List<string> orbs, int capacity, int index, string color, int repeat, bool zuma, bool spaceOut = false)
    {
        var q = new List<string>(orbs);
        double value = 0;
        for (int r = 0; r < repeat; r++)
        {
            if (q.Count >= capacity && q.Count > 0)
            {
                q.RemoveAt(0);
                if (index > 0) index--;
            }
            int at = Math.Clamp(index, 0, q.Count);
            q.Insert(at, color);
            index = at + 1;
            if (!zuma) continue;
            int combo = 1;
            for (int guard = 0; guard < 24; guard++)
            {
                int start = -1, len = 0;
                for (int i = 0; i < q.Count;)
                {
                    int j = i + 1;
                    while (j < q.Count && q[j] == q[i]) j++;
                    if (Paint.Contains(q[i]) && j - i >= 3) { start = i; len = j - i; break; }
                    i = j;
                }
                if (start < 0) break;
                value += len * (combo <= 1 ? 2 : combo == 2 ? 4 : 8);
                q.RemoveRange(start, len);
                if (index > start) index = Math.Max(start, index - len);
                combo++;
            }
        }
        // 鋪路：相鄰同色顏料球對數（下一張縫隙調色更容易湊成三顆）
        double pairs = 0;
        for (int i = 0; i + 1 < q.Count; i++) if (q[i] == q[i + 1] && Paint.Contains(q[i])) pairs++;
        // 色彩化（SpaceOutPower）：回合結束時八種顏料球齊全即勝利 → 保留越多種顏色越好，齊全時極高
        if (spaceOut)
        {
            int distinct = q.Where(o => o.EndsWith("PaintOrb")).Distinct().Count();
            value += distinct >= 8 ? 100 : 1.5 * distinct;
        }
        return value + 0.3 * pairs;
    }

    /// <summary>對每個縫隙（0..球數）計算各顏色機率加權的期望值，回傳最佳縫隙與其期望值。</summary>
    public static (int index, double value) BestGap(Player player, int repeat)
    {
        var queue = player.PlayerCombatState?.OrbQueue;
        if (queue == null) return (0, 0);
        var orbs = queue.Orbs.Select(o => o.GetType().Name).ToList();
        int cap = Math.Max(1, queue.Capacity);
        bool zuma = HasZuma(player);
        bool spaceOut = player.Creature.Powers.Any(pw => pw.GetType().Name == "SpaceOutPower");
        int best = orbs.Count; double bestV = double.NegativeInfinity;
        for (int i = 0; i <= orbs.Count; i++)
        {
            double v = Colors.Sum(c => c.p * Simulate(orbs, cap, i, c.orb, repeat, zuma, spaceOut));
            if (v > bestV + 1e-9) { bestV = v; best = i; }
        }
        return (best, Math.Max(0, bestV));
    }

    static System.Reflection.PropertyInfo? _pending;

    /// <summary>打出縫隙調色前設定插入位置（與玩家指定縫隙相同的 PendingInsertIndex），模擬器與遊戲內共用。</summary>
    public static void BeforePlay(CardModel card, Player player)
    {
        if (card.GetType().Name != "PaletteGap") return;
        var queue = player.PlayerCombatState?.OrbQueue;
        if (queue == null || queue.Capacity <= 1) return;   // 欄位 ≤ 1 時遊戲不使用縫隙
        int repeat = card.DynamicVars.TryGetValue("Repeat", out var rv) ? (int)rv.BaseValue : 1;
        var (index, _) = BestGap(player, Math.Max(1, repeat));
        _pending ??= card.GetType().GetProperty("PendingInsertIndex", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        _pending?.SetValue(card, (int?)index);
        if (Policy.Trace) Console.WriteLine($"      [zuma] gap {index} of {queue.Orbs.Count} orbs [{string.Join(",", queue.Orbs.Select(o => o.GetType().Name.Replace("PaintOrb", "")))}]");
    }
}


/// <summary>
/// 角色技能（戰鬥中的技能按鈕，不是卡牌）：Ema 壞結局?、Coco 粉絲福利、Sherry 難道說？、Hanna High Sense。
/// 原本 bot 從不使用：按鈕的 CanActivate 需要戰鬥畫面（模擬器沒有），遊戲內 bot 也不會按。
/// 技能免費、靠回合冷卻（Power.IsReady），所以冷卻好就在出牌前發動；後續的選牌由 BotSelector 決定。
/// 直接排入與按鈕相同的 GameAction（ActionQueueSynchronizer.RequestEnqueue）。型別以反射取得，模擬器編譯時不需參考 mod。
/// </summary>
static class CharacterSkills
{
    static readonly Dictionary<string, string> PowerToAction = new()
    {
        ["BadEndSkillPower"] = "BadEndSkillGameAction",
        ["FanServiceSkillPower"] = "FanServiceSkillGameAction",
        ["CouldItBeThatSkillPower"] = "CouldItBeThatSkillGameAction",
        ["HighSensePower"] = "HighSenseSkillGameAction",
    };
    static readonly Dictionary<string, Type?> ActionTypes = new();

    static Type? FindType(string name)
    {
        if (ActionTypes.TryGetValue(name, out var t)) return t;
        t = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => { try { return a.GetTypes().FirstOrDefault(x => x.Name == name); } catch { return null; } })
            .FirstOrDefault(x => x != null);
        ActionTypes[name] = t;
        return t;
    }

    /// <summary>打出後獲得技能按鈕的能力牌 → 對應的技能能力。</summary>
    static readonly Dictionary<string, string> CardToPower = new()
    {
        ["FanService"] = "FanServiceSkillPower",
        ["WitchIslandTreasureMap"] = "BadEndSkillPower",
        ["SearchAnalyzeSolve"] = "CouldItBeThatSkillPower",
        ["HighSense"] = "HighSensePower",
    };

    /// <summary>這張牌會給予尚未擁有的技能（打出後每隔數回合可免費發動，打出當下量不到）。</summary>
    public static bool GrantsNewSkill(CardModel c, Player player) =>
        CardToPower.TryGetValue(c.GetType().Name, out var pw) && !player.Creature.Powers.Any(p => p.GetType().Name == pw);

    /// <summary>冷卻好的技能（第一個）；沒有則 null。</summary>
    public static (PowerModel power, string action)? Ready(Player player)
    {
        foreach (var pw in player.Creature.Powers)
        {
            if (!PowerToAction.TryGetValue(pw.GetType().Name, out var action)) continue;
            if (pw.GetType().GetProperty("IsReady")?.GetValue(pw) is true) return (pw, action);
        }
        return null;
    }

    /// <summary>排入技能動作；回傳是否成功排入。呼叫端之後等待 ActionExecutor 執行完畢。</summary>
    public static bool TryUse(Player player)
    {
        if (MakeAction(player) is not { } act) return false;
        MegaCrit.Sts2.Core.Runs.RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(act);
        if (Policy.Trace) Console.WriteLine($"      [skill] {act.GetType().Name}");
        return true;
    }

    /// <summary>The ready skill's game action without enqueuing it (AI teammates enqueue it under their own id).</summary>
    public static MegaCrit.Sts2.Core.GameActions.GameAction? MakeAction(Player player)
    {
        if (Ready(player) is not { } r) return null;
        var type = FindType(r.action);
        if (type == null) return null;
        return Activator.CreateInstance(type, player) as MegaCrit.Sts2.Core.GameActions.GameAction;
    }
}
