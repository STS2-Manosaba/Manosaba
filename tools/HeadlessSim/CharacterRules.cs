using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Combat;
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

/// <summary>
/// Sakuraba Ema rules (study 12/22). Every rule has its own Policy switch (ema_*, default 0) and acts only when the player is Ema.
/// Mod types are read by reflection (the simulator does not reference the mod at compile time).
/// Uses only what the player sees: own piles as a composition (never the draw order), powers, relics and enemy intents.
/// </summary>
static class EmaRules
{
    static readonly string[] Switches =
    {
        "ema_magic", "ema_magic_chase", "ema_end_turn", "ema_trial", "ema_powered", "ema_strangle", "ema_verdict", "ema_guiltq",
        "ema_evidence", "ema_burn", "ema_good", "ema_doom", "ema_present",
    };

    public static bool On(Policy p, Player player) =>
        player.Character?.GetType().Name == "SakurabaEma" && Switches.Any(k => p[k] > 0);

    // ---------- state ----------
    static int Amt(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, string n) => c.Powers.FirstOrDefault(pw => pw.GetType().Name == n)?.Amount ?? 0;
    static double Base(CardModel c, string k) => c.DynamicVars.TryGetValue(k, out var v) ? (double)v.BaseValue : 0;
    static int RelicInt(Player p, string relic, string prop) =>
        p.Relics.FirstOrDefault(r => r.GetType().Name == relic) is { } r && r.GetType().GetProperty(prop)?.GetValue(r) is int n ? n : 0;
    /// <summary>YouDidWell stacks: 6 / 8 / 10 / 12 / 13 change what the Magic does.</summary>
    static int Praise(Player p) => RelicInt(p, "YouDidWell", "Stacks");

    static readonly Dictionary<string, Type?> Types = new();
    static Type? T(string name)
    {
        if (Types.TryGetValue(name, out var t)) return t;
        t = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => { try { return a.GetTypes().FirstOrDefault(x => x.Name == name); } catch (System.Reflection.ReflectionTypeLoadException e) { return e.Types.FirstOrDefault(x => x?.Name == name); } catch { return null; } })
            .FirstOrDefault(x => x != null);
        return Types[name] = t;
    }
    static readonly System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    static object? Call(string type, string method, params object[] args)
    {
        try { return T(type)?.GetMethod(method, Any, args.Select(a => a is CardModel ? typeof(CardModel) : a is Player ? typeof(Player) : a.GetType()).ToArray())?.Invoke(null, args); }
        catch { return null; }
    }
    static int Progress(CardModel c) => Call("EmaTrialCard", "Progress", c) is int n ? n : 0;
    static bool Ready(CardModel c) => Call("EmaTrialCard", "ProgressReady", c) is true;
    static int EvidenceCount(Player p) => Call("WitchEncyclopediaState", "CardCount", p) is int n ? n : 0;

    /// <summary>Interrogation (field power) is on: Guilt adds damage to Trial attacks.</summary>
    static bool Interrogation(ICombatState combat)
    {
        try
        {
            var m = T("FieldPowerState")?.GetMethods(Any).FirstOrDefault(x => x.Name == "Get" && !x.IsGenericMethod && x.GetParameters().Length == 1);
            return m?.Invoke(null, new object[] { combat }) is System.Collections.IEnumerable list
                && list.Cast<object>().Any(o => o.GetType().Name == "InterrogationStartPower");
        }
        catch { return false; }
    }

    static CardKeyword? _trial;
    static bool IsTrial(CardModel c)
    {
        _trial ??= T("ManosabaKeywords")?.GetField("Trial", Any)?.GetValue(null) is CardKeyword k ? k : (CardKeyword)(-1);
        return (int)_trial.Value != -1 && c.Keywords.Contains(_trial.Value);
    }
    static bool IsTrialCardClass(CardModel c)
    {
        for (var t = c.GetType().BaseType; t != null; t = t.BaseType) if (t.Name == "EmaTrialCard") return true;
        return false;
    }
    /// <summary>Trial attacks are Unpowered (no Strength, Majoka, Vigor, Vulnerable) until LawDevil.</summary>
    public static bool Unpowered(CardModel c) =>
        c.Type == CardType.Attack && IsTrialCardClass(c) && c.Owner?.Creature is { } o && Amt(o, "LawDevilPower") <= 0;

    static double MajokaMult(double stacks)
    {
        if (stacks <= 0) return 1;
        double s = Math.Pow(stacks, 1.8365), k = Math.Pow(166.6, 1.8365);
        return 1 + 3 * s / (s + k);
    }
    static double PoweredMult(Player p) => MajokaMult(Policy.MajokaOf(p)) * (Amt(p.Creature, "WeakPower") > 0 ? 0.75 : 1);

    /// <summary>Majoka the card really gives (the Leg Ring / YouDidWell multiplier is applied when it is received).</summary>
    static double MajokaGain(CardModel c, Player p)
    {
        double g = Policy.Var(c, "MajokaPower");
        if (g <= 0 || c.TargetType != TargetType.Self && c.GetType().Name != "FallIntoOldWell") return 0;
        if (c.GetType().Name is "PsychicPhotograph" or "EveryoneShouldJustDie") return c.GetType().Name == "PsychicPhotograph" ? g : 0;
        int m = Amt(p.Creature, "LegRingMajokaPower");
        return m > 0 ? Math.Max(1, Math.Floor(g * m / 100.0)) : g;
    }

    static IEnumerable<CardModel> Piles(Player p) =>
        p.PlayerCombatState is { } s ? s.Hand.Cards.Concat(s.DrawPile.Cards).Concat(s.DiscardPile.Cards) : Enumerable.Empty<CardModel>();

    /// <summary>Damage per turn: from turn 3 on what this fight has really dealt so far. PerTurnDamage reads only printed attack damage and is about
    /// half of what Ema deals (Guilt, evidence, Living Pages, Burn), which made fights look twice as long as they are.</summary>
    static double Rate(Player p)
    {
        double est = 1.8 * Policy.PerTurnDamage(p.PlayerCombatState!);
        if (p.Creature.CombatState is not { } cs) return est;
        double now = cs.Enemies.Where(e => e.IsAlive).Sum(e => e.CurrentHp);
        double start = StartHp.GetValue(cs, _ => new System.Runtime.CompilerServices.StrongBox<double>(now)).Value;
        if (cs.RoundNumber < 3) return est;
        double dealt = Math.Max(0, start - now);
        return Math.Max(10, (dealt + est) / cs.RoundNumber);
    }
    /// <summary>Total enemy HP when this combat was first looked at (dead enemies leave the list).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, System.Runtime.CompilerServices.StrongBox<double>> StartHp = new();
    static double Turns(Player p, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies) =>
        Math.Clamp(enemies.Sum(e => e.CurrentHp + e.Block) / Rate(p), 1, 12);

    /// <summary>Turns until the Magic can be cast (Majoka 100 and the Magic in hand), from the piles as a composition: about 6.5 cards seen per turn.</summary>
    static double TurnsToCast(Player p)
    {
        var pcs = p.PlayerCombatState!;
        double cycle = Math.Max(1, Piles(p).Count() / 6.5);
        double need = 100 - Policy.MajokaOf(p) - pcs.Hand.Cards.Sum(k => MajokaGain(k, p));
        double all = Piles(p).Sum(k => MajokaGain(k, p));
        if (need > 0 && all <= 0) return 99;
        bool held = pcs.Hand.Cards.Any(k => k.GetType().Name == "MagicToKillTheWitch");
        return need <= 0 ? held ? 0 : cycle / 2 : Math.Ceiling(need / all) * cycle * 0.8 + cycle * 0.4;
    }

    // ---------- order ----------
    /// <summary>Cards that end the turn when played now: play them after everything else in the plan.</summary>
    public static bool EndsTurn(Policy p, CardModel c, Player player)
    {
        if (p["ema_end_turn"] <= 0 && p["ema_magic"] <= 0) return false;
        string n = c.GetType().Name;
        return n == "PsychicPhotograph" || n == "MagicToKillTheWitch" && Policy.MajokaOf(player) >= 100;
    }

    // ---------- candidates ----------
    /// <summary>Correct one candidate's estimated damage / block / value / order. false = do not play it now.</summary>
    public static bool Adjust(Policy p, CardModel c, Player player, ICombatState combat, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies,
        int turn, int energy, int cost, int hits, ref double dmg, ref double block, ref double other, ref int prio, ref bool aoe)
    {
        string n = c.GetType().Name;
        var me = player.Creature;
        double w10 = p["w_damage"] / 10.0;

        if (p["ema_trial"] > 0 && c.Type == CardType.Attack && IsTrialCardClass(c)) dmg = TrialDamage(c, player);
        if (p["ema_powered"] > 0)
        {
            if (c.Type == CardType.Attack && dmg > 0 && !Unpowered(c) && !IsTrialCardClass(c))
            {
                int h = Math.Max(1, hits);
                double flat = Amt(me, "StrengthPower") + (Amt(me, "TrueCulpritPower") > 0 ? 2 + (Interrogation(combat) ? Amt(me, "GuiltPower") : 0) : 0);
                dmg = Math.Max(0, dmg / h + flat) * h * PoweredMult(player);
            }
            // Fever puts Weak on Ema herself: its var was read as Weak on an enemy
            if (n == "Fever") other -= 2 * p["w_weak"] * Policy.Var(c, "WeakPower");
        }

        if (p["ema_burn"] > 0)
        {
            double ticks = Math.Clamp(Turns(player, enemies) - 1, 0, 7), burn = 0;
            if (n == "WhatIsEmasMagic") { burn = 10; dmg = 20 * PoweredMult(player); aoe = false; }   // FireBreathingMagic: 20 damage and 10 Burn
            else if (c.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies) burn = Policy.Var(c, "BurnPower");
            if (burn > 0 && enemies.Count > 0)
            {
                int k = c.TargetType == TargetType.AllEnemies ? enemies.Count : 1;
                double perFoe = Math.Min(burn * ticks, 0.7 * enemies.Max(e => e.CurrentHp));
                other += k * w10 * perFoe - (n == "WhatIsEmasMagic" ? 0 : k * p["w_dot"] * burn);
            }
        }

        if (p["ema_present"] > 0 && Presents(n) is var np && np > 0)
        {
            // InformationNetwork: 6 damage per stack each time evidence is presented
            double net = 6.0 * Amt(me, "InformationNetworkPower");
            other += p["ema_present"] * w10 * (PresentValue(p, player, combat).OrderByDescending(v => v).Take(np).Sum(v => Math.Max(0, v) + net));
        }

        if (p["ema_strangle"] > 0 && n == "Strangle") prio = -1;

        if (p["ema_verdict"] > 0 && n == "CulpritVerdict")
        {
            // tied highest Guilt (0 included) gives every tied creature the buff: enemies then hit 4 harder per hit
            if (Amt(me, "GuiltPower") <= enemies.Select(e => Amt(e, "GuiltPower")).DefaultIfEmpty(0).Max()) return false;
            double t = Turns(player, enemies);
            int hitsIn = enemies.Sum(e => Policy.ThreatOf(e, player) > 0 ? Policy.Growth(e).hits : 0);
            other = 0.65 * (t - 1) - p["w_hp_taken"] * 2 * hitsIn;   // +1 energy, +2 attack / block each later turn; +2 damage taken per hit
            dmg = block = 0; prio = 8;
        }

        if (p["ema_guiltq"] > 0 && n == "GuiltQuestion") prio = 9;

        if (p["ema_magic_chase"] > 0 && MajokaGain(c, player) is var mg && mg > 0 && Policy.MajokaOf(player) is var mk && mk < 100
            && Amt(me, "SpecialMagicPower") <= 0 && Piles(player).Any(k => k.GetType().Name == "MagicToKillTheWitch"))
            other += p["ema_magic_chase"] * Math.Min(mg, 100 - mk) / 100.0 * Math.Clamp((Turns(player, enemies) - 1) / 3.0, 0, 1);

        if (p["ema_magic"] > 0 && n == "MagicToKillTheWitch")
        {
            double weakNow = 0.25 * enemies.Where(e => Amt(e, "WeakPower") <= 0).Sum(e => Policy.ThreatOf(e, player));
            if (Policy.MajokaOf(player) >= 100 && Amt(me, "SpecialMagicPower") <= 0)
            {
                if (MagicValue(p, player, enemies) is not { } v) return false;
                dmg = 0; block = weakNow; other = v; prio = 9;
            }
            else
            {
                // below 100 it is a one-energy Weak that leaves the fight: keep it while Majoka can still get there
                if (TurnsToCast(player) + 1.5 < Turns(player, enemies)) return false;
                dmg = 0; block = weakNow; other = 0;
            }
        }
        return true;
    }

    /// <summary>
    /// The race the Magic starts at Majoka 100. Each turn adds 2 Die cards (0 cost, damage + Doom on every enemy) and one block card.
    /// At 13 YouDidWell stacks every card of the combat becomes Die+ and is played automatically: no other block for the rest of the fight.
    /// Doom kills at the end of the enemy turn (after its attack). Compared with going on normally. null = do not cast.
    /// </summary>
    static double? MagicValue(Policy p, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies)
    {
        const int N = 13;
        var me = player.Creature; var pcs = player.PlayerCombatState!;
        int level = Praise(player);
        bool all = level >= 13;
        double str = Amt(me, "StrengthPower"), mult = PoweredMult(player);
        double atk = Math.Max(0, (level >= 10 ? 5 : 3) + str) * mult, doom = level >= 10 ? 13 : 10;
        var fut = enemies.Select(e => Policy.FutureAttacks(e, player, N)).ToArray();
        var weakF = enemies.Select(e => Amt(e, "WeakPower") > 0 ? 1.0 : 0.75).ToArray();
        var deck = Piles(player).Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
        double avgCost = deck.Count == 0 ? 1 : Math.Max(0.5, deck.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())));
        double played = Math.Min(6, pcs.MaxEnergy / avgCost);
        double perBlock = deck.Count == 0 ? 0 : played * deck.Sum(k => Policy.Var(k, "Block")) / deck.Count;
        double perDmg = Rate(player);
        int bound = Math.Max(Amt(me, "ChainsOfBindingPower"), enemies.Any(x => x.Monster?.GetType().Name == "Queen") ? 3 : 0);

        (double loss, int turns) Race(bool cast)
        {
            var hp = enemies.Select(e => (double)e.CurrentHp).ToArray();
            var dm = enemies.Select(e => (double)Amt(e, "DoomPower")).ToArray();
            var burn = enemies.Select(e => (double)Amt(e, "BurnPower")).ToArray();
            int avail = pcs.Hand.Cards.Count + pcs.DrawPile.Cards.Count + pcs.DiscardPile.Cards.Count - 1;
            double loss = 0;
            for (int t = 1; t < N; t++)
            {
                double single = 0, blk = 0;
                if (cast)
                {
                    int cards = 2;
                    if (all) { int d = Math.Min(avail, 6); avail -= d; cards += Math.Max(1, d - Math.Max(0, bound - 1)); blk = 8; }
                    else { single = perDmg * 0.8; blk = perBlock * 0.8 + 5; }
                    for (int i = 0; i < hp.Length; i++) if (hp[i] > 0) { hp[i] -= cards * atk; dm[i] += cards * doom; }
                }
                else { single = perDmg; blk = perBlock; }
                foreach (int i in Enumerable.Range(0, hp.Length).Where(i => hp[i] > 0).OrderBy(i => hp[i]))
                {
                    double use = Math.Min(single, hp[i]); hp[i] -= use; single -= use;
                }
                for (int i = 0; i < hp.Length; i++) hp[i] -= burn[i];
                double inc = 0;
                for (int i = 0; i < hp.Length; i++)
                    if (hp[i] > 0) inc += fut[i][t] * (cast && t < 5 ? weakF[i] : 1);
                loss += Math.Max(0, inc - blk);
                for (int i = 0; i < hp.Length; i++) if (hp[i] <= dm[i]) hp[i] = 0;
                if (hp.All(h => h <= 0)) return (loss, t);
            }
            return (loss, N);
        }
        var (lm, tm) = Race(true);
        var (ln, tn) = Race(false);
        double cur = me.CurrentHp;
        bool deadM = lm * p["ema_magic_margin"] >= cur, deadN = ln >= cur;
        double v = p["w_hp_taken"] * (Math.Min(ln, cur) - Math.Min(lm, cur)) + 0.3 * (tn - tm);
        if (deadM && !deadN) v = -1;
        else if (!deadM && deadN) v += 15;
        if (Policy.Trace) Console.WriteLine($"      [ema-magic] stacks {level} hp {cur} cast: loss {lm:F0} in {tm} turns | normal: loss {ln:F0} in {tn} -> {v:F1}");
        return v > 0 ? v * p["ema_magic"] : null;
    }

    /// <summary>Damage of a Trial attack without Guilt (Guilt is added per set: it halves after each attack).</summary>
    static double TrialDamage(CardModel c, Player player)
    {
        double b = Base(c, "Damage"); int h = 1;
        bool ready = Ready(c);
        var me = player.Creature;
        switch (c.GetType().Name)
        {
            case "Rebuttal": if (ready) b += EvidenceCount(player) * Base(c, "DamagePerCard"); break;
            case "Sophistry": if (ready && Amt(me, "SusPower") > 0) h = 2; break;
            case "ExhaustiveMethod": if (ready) b += Progress(c) * Base(c, "DamagePerProgress"); break;
            case "Counterargument": if (ready) b += Amt(me, "ArgumentPower") * Base(c, "BonusDamage"); break;
            case "AccUhEartsIndictment" or "AccUhEartsRevelation": h = TrialHits(c, player); break;
            case "WitchHammer":
            {
                int extra = TrialHits(c, player) - 1;
                if (extra > 0) return Powered(c, b, player) + extra * Powered(c, Base(c, "ExtraDamage"), player);
                break;
            }
        }
        return h * Powered(c, b, player);
    }

    static double Powered(CardModel c, double b, Player player) => Unpowered(c) ? b
        : Math.Max(0, b + Amt(player.Creature, "StrengthPower")) * PoweredMult(player);

    static int TrialHits(CardModel c, Player player)
    {
        if (!Ready(c)) return 1;
        switch (c.GetType().Name)
        {
            case "Sophistry": return Amt(player.Creature, "SusPower") > 0 ? 2 : 1;
            case "AccUhEartsIndictment" or "AccUhEartsRevelation":
                return (int)Math.Min(Math.Max(1, Base(c, "MaxHits")), 1 + EvidenceCount(player));
            case "WitchHammer":
                return 1 + (player.Creature.CombatState?.Enemies.Where(e => e.IsAlive)
                    .Select(e => new[] { "BurnPower", "MajokaPower", "VulnerablePower", "WeakPower", "BleedPower" }.Count(k => Amt(e, k) > 0)).DefaultIfEmpty(0).Max() ?? 0);
        }
        return 1;
    }

    // ---------- whole plan ----------
    /// <summary>Damage that depends on the set: Guilt per hit of each Trial attack (halved after each), Vigor on one powered attack, Strangle ticks.</summary>
    public static double SetDamage(Policy p, List<CardModel> set, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies)
    {
        double d = 0;
        var me = player.Creature;
        if (p["ema_trial"] > 0 && Amt(me, "GuiltPower") is var g && g > 0 && me.CombatState is { } combat)
        {
            var hits = set.Where(k => k.Type == CardType.Attack && IsTrial(k)).Select(k => TrialHits(k, player)).OrderByDescending(h => h).ToList();
            if (hits.Count > 0 && Interrogation(combat))
            {
                int perStack = RelicInt(player, "LegRing", "RelicLevel") >= 5 ? 2 : 1;
                foreach (int h in hits) { d += (double)h * g * perStack; g /= 2; if (g <= 0) break; }
            }
        }
        if (p["ema_powered"] > 0 && Amt(me, "VigorPower") is var vig && vig > 0)
        {
            int h = set.Where(k => k.Type == CardType.Attack && !Unpowered(k)).Select(k => Math.Max(1, Policy.Hits(k))).DefaultIfEmpty(0).Max();
            d += vig * h * PoweredMult(player);
        }
        if (p["ema_strangle"] > 0)
        {
            int left = set.Count;
            d += left * enemies.Select(e => Amt(e, "StranglePower")).DefaultIfEmpty(0).Max();
            foreach (var s in set.Where(k => k.GetType().Name == "Strangle")) { d += Policy.Var(s, "StranglePower") * left; left--; }
        }
        return d;
    }

    static bool MagicPending(Player p) =>
        Amt(p.Creature, "SpecialMagicPower") <= 0 && Piles(p).Any(k => k.GetType().Name == "MagicToKillTheWitch");

    /// <summary>Do not exhaust / discard the Magic or its Majoka cards while the Magic can still be cast this fight.</summary>
    public static bool Keep(Policy p, CardModel c, Player player) =>
        p["ema_magic"] > 0 && On(p, player) && player.PlayerCombatState != null && MagicPending(player)
        && (c.GetType().Name == "MagicToKillTheWitch" || Policy.MajokaOf(player) < 100 && MajokaGain(c, player) > 0);

    /// <summary>Best card to take back into the hand for the Magic; null = no Magic reason to choose.</summary>
    public static CardModel? Fetch(Policy p, List<CardModel> list, Player player)
    {
        if (p["ema_magic"] <= 0 || !On(p, player) || player.PlayerCombatState == null || !MagicPending(player)) return null;
        if (Policy.MajokaOf(player) >= 100) return list.FirstOrDefault(k => k.GetType().Name == "MagicToKillTheWitch");
        return list.Where(k => MajokaGain(k, player) > 0).OrderByDescending(k => MajokaGain(k, player)).FirstOrDefault();
    }

    /// <summary>YouDidWell 11+: 3 turns in a row (2 at 13 stacks) without HP loss give +1 energy and 5 block each turn for the fight.</summary>
    public static double GoodTurn(Policy p, Player player) =>
        p["ema_good"] > 0 && Praise(player) >= 11 && Amt(player.Creature, "GoodChildEmaPower") <= 0 ? p["ema_good"] : 0;

    /// <summary>
    /// Majoka 100 is what turns the Magic (in every deck from 5 YouDidWell stacks on) into the end of the fight. The starting Trauma alone needs
    /// 2-3 draws of one card; PsychicPhotograph reaches it alone, Fever+ with one Trauma+.
    /// </summary>
    public static double PickBonus(CardModel c, Player player)
    {
        if (player.Character?.GetType().Name != "SakurabaEma" || c.GetType().Name is not ("Fever" or "PsychicPhotograph")) return 0;
        int have = player.Deck.Cards.Count(k => k.GetType().Name is "Fever" or "PsychicPhotograph");
        return have == 0 ? 1 : have == 1 ? 0.5 : 0;
    }

    // ---------- evidence ----------
    public static bool IsEncyclopedia(CardModel c)
    {
        for (var t = c.GetType().BaseType; t != null; t = t.BaseType) if (t.Name == "EncyclopediaCard") return true;
        return false;
    }

    static int Presents(string n) => n switch
    {
        "PresentEvidence" or "Rebuttal" or "EvidenceStrike" or "Counterargument" or "AccUhEartsIndictment" or "AccUhEartsRevelation" or "WitchHammer" or "SentKy" => 1,
        "EnoughRedTape" => 3,
        _ => 0,
    };

    /// <summary>Values of the evidence that can still be presented this turn (one entry per remaining use).</summary>
    static List<double> PresentValue(Policy p, Player player, ICombatState combat)
    {
        var res = new List<double>();
        if (Call("WitchEncyclopediaState", "Get", player) is not { } st
            || st.GetType().GetProperty("Pile")?.GetValue(st) is not CardPile pile) return res;
        foreach (var c in pile.Cards)
        {
            int uses = Call("WitchEncyclopediaState", "RemainingUses", c) is int u ? u : 1;
            double v = uses > 0 ? EvidenceValue(p, c, player, combat) : 0;
            for (int i = 0; i < uses; i++) res.Add(v);
        }
        return res;
    }

    /// <summary>Value of presenting this evidence now, in points of damage (block that is needed counts 1.5, an unblocked HP 2.5).</summary>
    public static double EvidenceValue(Policy p, CardModel c, Player player, ICombatState combat)
    {
        var me = player.Creature; var pcs = player.PlayerCombatState!;
        var enemies = combat.Enemies.Where(e => e.IsAlive).ToList();
        if (enemies.Count == 0) return 0;
        double turns = Math.Min(8, Turns(player, enemies)), later = turns - 1;
        double unmet = Math.Max(0, Policy.IncomingDamage(player, combat) - me.Block);
        var hand = pcs.Hand.Cards.Where(k => k.Type is not (CardType.Status or CardType.Curse) && k.CanPlay(out _, out _)).ToList();
        double handCost = hand.Sum(k => k.EnergyCost.CostsX ? pcs.Energy : Math.Max(0, k.EnergyCost.GetResolved()));
        double spare = pcs.Energy - handCost;
        double draw = spare >= 1 ? 6 : pcs.Energy >= 1 ? 3 : 1.5;                      // a drawn card needs energy to matter
        double mult = PoweredMult(player), str = Amt(me, "StrengthPower");
        var powered = hand.Where(k => k.Type == CardType.Attack && !Unpowered(k) && !k.EnergyCost.CostsX && k.EnergyCost.GetResolved() <= pcs.Energy).ToList();
        int hitsNow = powered.Sum(k => Math.Max(1, Policy.Hits(k))), bestHits = powered.Select(k => Math.Max(1, Policy.Hits(k))).DefaultIfEmpty(0).Max();
        int trialNow = hand.Count(k => k.Type == CardType.Attack && IsTrial(k));
        var deck = Piles(player).Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
        double n = Math.Max(1, deck.Count);
        double poweredPerTurn = 6 * deck.Where(k => k.Type == CardType.Attack && !Unpowered(k)).Sum(k => Math.Max(1, Policy.Hits(k))) / n;
        double blockPerTurn = 6 * deck.Count(k => Policy.Var(k, "Block") > 0 && !IsTrialCardClass(k)) / n;
        double guiltPer = Interrogation(combat) ? RelicInt(player, "LegRing", "RelicLevel") >= 5 ? 2 : 1 : 0;
        double V(string k) => Base(c, k);
        double Dmg(double b, int h = 1) => h * Math.Max(0, b + str + (bestHits == 0 || h > 1 ? Amt(me, "VigorPower") : 0)) * mult;
        double Blk(double b) => 1.5 * Math.Min(b + Amt(me, "DexterityPower"), unmet) + 0.1 * Math.Max(0, b - unmet);
        double Guilt(double g) => trialNow > 0 ? g * guiltPer * 1.5 : 0.7 * g * guiltPer;
        double bigThreat = enemies.Select(e => (double)Policy.ThreatOf(e, player)).DefaultIfEmpty(0).Max();
        double Ticks(double burn) => burn * later;
        switch (c.GetType().Name)
        {
            case "HirosPen": return draw * V("Cards") + V("VigorPower") * mult * (bestHits > 0 ? bestHits : 0.8);
            case "ScorchedMarks": return Ticks(V("BurnPower"));
            case "RedPaintedAlisaDoll": return Ticks(V("BurnPower")) * enemies.Count;
            case "BrokenPunishmentRoomPadlock": return V("StrengthPower") * mult * (hitsNow + poweredPerTurn * later * 0.7);
            case "DismantledBroom": return V("DexterityPower") * 1.2 * blockPerTurn * later;
            case "LargerDoor": return Blk(V("PlatingPower")) + 1.2 * Math.Min(later, V("PlatingPower") - 1) * Math.Max(0, V("PlatingPower") - 1);
            case "FruitBasketEvidence": return me.CurrentHp < me.MaxHp ? 2.2 * V("RegenPower") * (V("RegenPower") + 1) / 2 : 0.2;
            case "BrokenCrossbowEvidence": return Dmg(V("Damage")) + V("FleetingStrengthPower") * hitsNow * mult;
            case "NoahsButterflyDrawing": return Blk(V("Block")) + (unmet > V("Block") ? V("FleetingDexterityPower") * hand.Count(k => Policy.Var(k, "Block") > 0) : 0);
            case "BloodstainedHairRibbon": return Dmg(V("Damage"));
            case "CocoStreamArchive": return Dmg(V("Damage")) * enemies.Count;
            case "StoreroomBulletMarks": return Dmg(V("Damage")) + Blk(V("Block"));
            case "BrokenElectricChair": return Dmg(V("Damage"), 5);
            case "TortureShowInvitation": return Blk(V("Block")) - (Amt(me, "SusPower") >= 10 ? 10 : 0);
            case "ChippedKnife": return Piles(player).Any(k => k.GetType().Name == "ValentineGift") || Amt(me, "SakurabaEmeowPower") > 0 ? V("BleedPower") : 0.2 * V("BleedPower");
            case "PunishmentRoomKey": return Guilt(V("GuiltPower"));
            case "WardenStatue": return Amt(enemies.OrderByDescending(e => Policy.ThreatOf(e, player)).First(), "WeakPower") > 0 ? 1 : 1.5 * 0.25 * Math.Min(bigThreat, unmet) / enemies.Count + 1;
            case "RedPaintOnStoneFloor": return enemies.All(e => Amt(e, "VulnerablePower") > 0) ? 1 : 0.5 * powered.Sum(k => Policy.AttackDamage(k) * Math.Max(1, Policy.Hits(k))) * mult / enemies.Count;
            case "WitchIslandPrisonBlueprint": return (c.IsUpgraded ? 6 : 4) * hitsNow * mult;
            case "GuardRecording": return pcs.Hand.Cards.Any(k => k.Type is CardType.Status or CardType.Curse) ? 4 : pcs.Hand.Cards.Count == 0 ? 0 : -2;
            case "ShatteredGlass": return draw + 1.5;
            case "MeltedBottleCap" or "WhiteSprayCanEvidence": return draw * V("Cards");
            case "ApprenticeWitchFiles": return draw * V("Cards") * 0.9 + 1;
            case "Note169231": return draw * V("Cards") * 0.9 + 1;
            case "VentEvidence":
            {
                // back to hand: the Magic at Majoka 100, or another Majoka card on the way there
                bool chase = p["ema_magic"] > 0 && MagicPending(player) && pcs.DiscardPile.Cards.Any(k => Policy.MajokaOf(player) >= 100
                    ? k.GetType().Name == "MagicToKillTheWitch" && pcs.Energy >= k.EnergyCost.GetResolved() : MajokaGain(k, player) > 0);
                return pcs.DiscardPile.Cards.Count == 0 ? 0 : chase ? 15 : draw * 1.6;
            }
            case "ControlPanelEvidence": return 3;
            case "BloodstainedSafe": return 0.3;
        }
        // testimonies: draw 1 and Guilt 1
        return draw * V("Cards") + Guilt(V("GuiltPower"));
    }
}
