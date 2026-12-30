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
        "ema_evidence", "ema_burn", "ema_good", "ema_doom", "ema_present", "ema9_chase", "ema9_dig", "ema9_block", "ema9_friends", "ema9_fever",
    };

    public static bool On(Policy p, Player player) =>
        (player.Character?.GetType().Name == "SakurabaEma"
            || p["meruru_trial"] > 0 && player.Character?.GetType().Name == "HikamiMeruru" && MeruruRules.HasTrial(player)
            || p["noah_trial"] > 0 && player.Character?.GetType().Name == "JogasakiNoah" && MeruruRules.HasTrial(player))
        && Switches.Any(k => p[k] > 0);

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

    /// <summary>
    /// ema9_foe: the Magic plan (ema_magic) only at Aeonglass. Paired replays (cast at the first chance / never, 212 chances, chance to beat both
    /// last bosses): Aeonglass +0.18 (one body, 535 HP, no revive: Die+ and Doom end it in 2-3 turns, before its Strength and Withers grow), Queen
    /// -0.12 (Bound: one of three drawn cards can be played), Test Subject -0.30 / -0.14 in its first two forms (Doom is lost and Die+ are wasted while
    /// it stands up), 0 in its last; act 2 bosses 0. With 13 YouDidWell stacks the Magic at Majoka 100 is never cast anywhere else.
    /// </summary>
    static bool MagicFoe(Policy p, Player player) => p["ema9_foe"] <= 0
        || (player.Creature.CombatState?.Enemies.Any(e => e.IsAlive && e.Monster?.GetType().Name == "Aeonglass" && (p["ema9_hp"] <= 0 || e.CurrentHp + e.Block <= p["ema9_hp"])) ?? false);

    // ---------- order ----------
    /// <summary>Cards that end the turn when played now: play them after everything else in the plan.</summary>
    public static bool EndsTurn(Policy p, CardModel c, Player player)
    {
        if (p["ema_end_turn"] <= 0 && (p["ema_magic"] <= 0 || !MagicFoe(p, player))) return false;
        string n = c.GetType().Name;
        return n == "PsychicPhotograph" || n == "MagicToKillTheWitch" && Policy.MajokaOf(player) >= 100;
    }

    /// <summary>xc_cards: one of Ema's cards in another character's hand (no Magic, no evidence plan): Burn, CulpritVerdict, order.</summary>
    public static bool GuestAdjust(Policy p, CardModel c, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies,
        ref double dmg, ref double other, ref int prio)
    {
        if (p["ema_trial"] > 0 && c.Type == CardType.Attack && IsTrialCardClass(c)) dmg = TrialDamage(c, player);
        if (c.GetType().Name == "Fever") other -= 2 * p["w_weak"] * Policy.Var(c, "WeakPower");   // Weak on ourselves
        if (c.GetType().Name == "GuiltQuestion") prio = 9;
        return true;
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
                double perFoe = Math.Min(burn * ticks, 0.7 * enemies.Select(e => e.CurrentHp).DefaultIfEmpty(0).Max());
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

        // These two print a powered BlockVar but gain Unpowered block (no Dexterity, no Frail) until LawDevil;
        // SuspiciousIWasntInvited adds AllyBlock x Suspicion (its own stack included) once the interrogation progress is there.
        if (p["ema9_block"] > 0 && n is "SuspiciousIWasntInvited" or "NanokaIsARobot")
        {
            if (Amt(me, "LawDevilPower") <= 0) block = Base(c, "Block");
            if (n == "SuspiciousIWasntInvited" && Ready(c)) block += Base(c, "AllyBlock") * (Amt(me, "SusPower") + Base(c, "SusPower"));
        }
        // BestFriendsGroupPower: every Skill played gains its amount as block (after the card, so the first copy counts itself)
        if (p["ema9_friends"] > 0 && c.Type == CardType.Skill) block += Amt(me, "BestFriendsGroupPower");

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

        // ema9_chase: a Majoka card is worth its share of the Majoka still missing (the last step is worth the whole Magic). It goes first: a Magic
        // in hand can then still be paid this turn.
        if (p["ema9_chase"] > 0 && MajokaGain(c, player) is var mg2 && mg2 > 0 && Policy.MajokaOf(player) is var mk2 && mk2 < 100
            && MagicPending(player) && MagicFoe(p, player))
        {
            double late = Math.Clamp((Turns(player, enemies) - 1) / 3.0, 0, 1);
            if (late > 0) { other += p["ema9_chase"] * Math.Min(1, mg2 / (100.0 - mk2)) * late; prio = -2; }
        }
        // ema9_fever: Fever puts Weak on Ema for this turn (its var was read as Weak on an enemy): no credit for it, and it goes after the powered
        // attacks of the turn - unless it completes Majoka 100 with the Magic in hand, which then still has to be paid
        if (p["ema9_fever"] > 0 && n == "Fever")
        {
            other -= p["ema9_fever"] * p["w_weak"] * Policy.Var(c, "WeakPower");
            bool completes = MagicFoe(p, player) && p["ema9_chase"] > 0 && Policy.MajokaOf(player) + MajokaGain(c, player) >= 100
                && player.PlayerCombatState!.Hand.Cards.Any(k => k.GetType().Name == "MagicToKillTheWitch");
            prio = completes ? -2 : 6;
        }
        // ema9_dig: Majoka 100 (or enough in hand) and the Magic in the draw pile: drawing looks for it (composition only, no order)
        if (p["ema9_dig"] > 0 && MagicFoe(p, player) && Policy.Var(c, "Cards") is var dr && dr > 0 && Amt(me, "SpecialMagicPower") <= 0
            && player.PlayerCombatState is { } pd && pd.DrawPile.Cards.Any(k => k.GetType().Name == "MagicToKillTheWitch")
            && Policy.MajokaOf(player) + pd.Hand.Cards.Sum(k => MajokaGain(k, player)) >= 100)
            other += p["ema9_dig"] * Math.Min(1, dr / pd.DrawPile.Cards.Count) * Math.Clamp((Turns(player, enemies) - 1) / 3.0, 0, 1);

        if (p["ema_magic"] > 0 && !MagicFoe(p, player))
        {
            if (n == "MagicToKillTheWitch" && Praise(player) >= 13 && Policy.MajokaOf(player) >= 100) return false;
        }
        else if (p["ema_magic"] > 0 && n == "MagicToKillTheWitch")
        {
            double weakNow = 0.25 * enemies.Where(e => Amt(e, "WeakPower") <= 0).Sum(e => Policy.ThreatOf(e, player));
            if (Policy.MajokaOf(player) >= 100 && Amt(me, "SpecialMagicPower") <= 0)
            {
                if (p["ema_loop_magic"] > 0 && p.WvTurns(player) <= 3) return false;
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
        if (p["ema9_foe"] > 0 && level >= 13) v = 30;   // Aeonglass: measured, the first chance is the best one whatever its HP and ours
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
        p["ema_magic"] > 0 && On(p, player) && player.PlayerCombatState != null && MagicPending(player) && MagicFoe(p, player)
        && (c.GetType().Name == "MagicToKillTheWitch" || Policy.MajokaOf(player) < 100 && MajokaGain(c, player) > 0);

    /// <summary>Best card to take back into the hand for the Magic; null = no Magic reason to choose.</summary>
    public static CardModel? Fetch(Policy p, List<CardModel> list, Player player)
    {
        if (p["ema_magic"] <= 0 || !On(p, player) || player.PlayerCombatState == null || !MagicPending(player) || !MagicFoe(p, player)) return null;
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

    /// <summary>Aeonglass is one of the bosses still ahead of this act (the map shows both).</summary>
    static bool AeonAhead(Player player)
    {
        try
        {
            return player.RunState is MegaCrit.Sts2.Core.Runs.RunState { Act: { } act }
                && (act.BossEncounter?.GetType().Name == "AeonglassBoss" || act.HasSecondBoss && act.SecondBossEncounter?.GetType().Name == "AeonglassBoss");
        }
        catch { return false; }
    }

    /// <summary>
    /// ema9_aeo_pick / ema9_aeo_upg: with Aeonglass ahead, Majoka 100 in one or two passes through the deck is what gets the Magic cast there in time
    /// (Fever 36, Trauma 36, 54 upgraded; the deck of act 3 holds one Trauma). Fever / PsychicPhotograph at a reward, Trauma / Fever at a fire.
    /// </summary>
    public static double AeonBonus(Policy p, CardModel c, Player player, bool upgrade)
    {
        double w = p[upgrade ? "ema9_aeo_upg" : "ema9_aeo_pick"];
        if (w <= 0 || player.Character?.GetType().Name != "SakurabaEma") return 0;
        // act 2: the bosses of act 3 are not known yet, Aeonglass is one of the two in two runs of three
        if (!AeonAhead(player)) { if (player.RunState?.CurrentActIndex != 1) return 0; w *= p["ema9_aeo_early"]; if (w <= 0) return 0; }
        string n = c.GetType().Name;
        double have = player.Deck.Cards.Sum(k => k.GetType().Name switch
        {
            "Fever" or "TraumaSakurabaEma" or "TraumaTrueSakurabaEma" => k.IsUpgraded ? 54 : 36, "PsychicPhotograph" => 100, _ => 0,
        });
        if (have >= 100) return 0;
        if (upgrade) return c.IsUpgradable && n is "Fever" or "TraumaSakurabaEma" or "TraumaTrueSakurabaEma" ? w : 0;
        return n == "Fever" ? w : n == "PsychicPhotograph" ? 0.5 * w : 0;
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
                bool chase = p["ema_magic"] > 0 && MagicPending(player) && MagicFoe(p, player) && pcs.DiscardPile.Cards.Any(k => Policy.MajokaOf(player) >= 100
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

/// <summary>
/// Hikami Meruru rules (study 12/23), one Policy switch each (meruru_*, default 0). Uses only visible information:
/// enemy move patterns, own piles as a composition, own potions.
/// </summary>
static class MeruruRules
{
    static int Amt(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, string n) => c.Powers.FirstOrDefault(pw => pw.GetType().Name == n)?.Amount ?? 0;

    /// <summary>RawTellOwk in the deck: Trial cards and evidence come every turn once it is played.</summary>
    public static bool HasTrial(Player p) => p.Deck.Cards.Any(k => k.GetType().Name == "RawTellOwk");

    /// <summary>Total attack damage of the enemies in each of the next n enemy turns (index 0 = the attack shown now).</summary>
    static double[] Attacks(List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, Player player, int n)
    {
        var res = new double[n];
        foreach (var e in enemies)
        {
            var f = Policy.FutureAttacks(e, player, n);
            for (int i = 0; i < n; i++) res[i] += f[i];
        }
        return res;
    }

    /// <summary>Rough plan value of a held potion (what PrimalPotionPower destroys).</summary>
    static double PotWorth(PotionModel q) => q.GetType().Name switch
    {
        "PotionShapedRock" => 9, "GreaterFlexPotion" or "Tredecim" or "FairyInABottle" => 5, "Catalyst" => 1.2,
        "LesserFlexPotion" or "LesserPainKillerPotion" => 0.3, "LesserBlockPotion" => 0.5, "VulnerablePotion" => 0.7,
        var n => n.StartsWith("Greater") ? 2.2 : 1.1,
    };

    /// <summary>The generic value a Power card got in the plan (turns-left weight and half its quality), taken out before a real value goes in.</summary>
    static double Generic(Policy p, CardModel c, double turns) =>
        p["w_quality"] * CardValues.Quality(c) * 0.5 + CardValues.PlayBias(c) + p["w_power"] * Math.Clamp((turns - 1) / 3.0, 0, 1.5);

    /// <summary>Correct one candidate's value. false = do not play it now.</summary>
    public static bool Adjust(Policy p, CardModel c, Player player, ICombatState combat, PlayerCombatState pcs,
        List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, int energyLeft, ref double dmg, ref double other, ref int prio)
    {
        var me = player.Creature;
        double missing = me.MaxHp - me.CurrentHp;
        double turns = Policy.RemainingTurns(player, pcs, enemies);
        if (Policy.Mer2Active(combat))
        {
            if (Policy.MajokaGain(c) > 0) other += 4;
            if (c.GetType().Name == "AddFirewood") other += 1;
            if (c.GetType().Name == "PotionSelect" && player.HasOpenPotionSlots) other += 1.5;
            if (c.GetType().Name == "GrandHeal" && missing >= 12) other += 3;
        }
        if (p["meruru_seq"] > 0 && c.Type == CardType.Skill)
        {
            if (Policy.MajokaGain(c) > 0 && c.EnergyCost.GetResolved() <= 0) prio = Math.Min(prio, -1);
            if (c.GetType().Name == "Prepare") prio = Math.Max(prio, 8);
        }
        switch (c.GetType().Name)
        {
            // block is lost at the next turn start: a Defend on a turn without a hit is worth nothing (AddFirewood is)
            case "DefendHikamiMeruru" when p["mer8_fire"] > 0 && c.Enchantment == null && pcs.Hand.Cards.Any(k => k.GetType().Name == "AddFirewood") && Policy.IncomingDamage(player, combat) <= me.Block:
                other = Math.Min(other, 0.02);
                break;
            case "CollectPotions" when p["mer8_collect"] > 0:
            {
                int open = player.MaxPotionCount - player.Potions.Count();
                double made = Math.Min(open, Policy.Var(c, "Cards"));
                if (made <= 0) return false;
                other = p["mer8_collect"] * made * (0.55 + Policy.Firepower(player) / 100.0 * 1.0);
                break;
            }
            case "WitchesCauldron" when p["mer8_cauldron"] > 0:
            {
                int fire = Policy.Firepower(player);
                if (fire >= 100) return false;
                other = p["mer8_cauldron"] * 1.8 * (100 - fire) / 100.0 * Policy.PotionsToCome(player, combat);
                break;
            }
            case "PrimalPotionPower" when p["mer8_primal"] > 0:
            {
                double gain = player.Potions.Where(q => !q.IsQueued).Sum(q => 1.5 * p["w_damage"] - PotWorth(q));
                if (gain < 1.0 * c.EnergyCost.GetResolved()) return false;
                other = p["mer8_primal"] * gain;
                break;
            }
            // targets are random (TargetingRandomOpponents), the card type says AllEnemies: each enemy expects its share of the hits
            case "Electrocution" when p["meruru_elec"] > 0 && enemies.Count > 1:
                dmg /= enemies.Count;
                break;
            case "WitchLanguageMastery" when p["meruru_wlm"] > 0:
            {
                // every enemy loses the damage I am dealt, blocked or not: one full enemy round hits all of them back
                int n = (int)Math.Clamp(Math.Ceiling(turns), 1, 6);
                double sum = Attacks(enemies, player, n).Sum();
                double foes = enemies.Sum(e => Math.Min(e.CurrentHp + e.Block, sum));
                other += p["meruru_wlm"] * p["w_damage"] * foes / 10.0 - Generic(p, c, turns);
                break;
            }
            case "MeruruInfirmary" when p["meruru_infirm"] > 0:
            {
                // the stacks above the base 1 become one potion at my turn start and drop back to 1: a second copy adds nothing
                if (Amt(me, "MeruruInfirmaryPower") > 0 && player.RunState.Players.Count <= 1) return false;
                if (p["meruru_infirm"] < 2) break;
                int n = (int)Math.Clamp(Math.Ceiling(turns), 1, 8);
                var atk = Attacks(enemies, player, n);
                var deck = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
                double blk = 0.6 * 5 * deck.Sum(k => Policy.Var(k, "Block")) / Math.Max(1, deck.Count);
                double heal = 0;
                for (int i = 0; i < n - 1; i++)   // damage of the last enemy turn is never healed back
                {
                    double lost = Math.Max(0, atk[i] - blk);
                    heal += lost >= 24 ? 12 : lost >= 10 ? 5 : lost >= 2 ? 2 : 0;
                }
                other += p["w_hp_taken"] * 0.8 * heal - Generic(p, c, turns);
                break;
            }
            case "GrandHeal" when p["meruru_gheal"] > 0:
            {
                int status = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Count(k => k.Type == CardType.Status);
                double full = Policy.Var(c, "Heal"), heal = Math.Min(missing, full);
                bool last = Policy.FinishesWith(player, combat, energyLeft);
                // it leaves the fight when played: keep it for the turn its 20 HP fit
                if (heal < 0.7 * full && status < 4 && !(last && heal > 0)) return false;
                other += (p["w_hp_taken"] * 0.8 - p["w_heal"]) * heal + 0.25 * Math.Min(status, 8) - Generic(p, c, turns);
                break;
            }
            case "FutureOfPotions" when p["meruru_fop"] > 0:
                other += p["meruru_fop"] * p["w_hp_taken"] * 0.8 * Math.Min(missing, 0.2 * dmg);
                break;
        }
        return true;
    }

    /// <summary>
    /// Danger (this hit takes a third of the HP left): the whole rack used to be drunk. Leave out what does nothing now:
    /// this-turn Strength with too few attack hits the energy can pay for, heals that do not fit. Greater Flex (permanent) stays in.
    /// </summary>
    public static List<PotionModel> DangerDump(List<PotionModel> pots, Player player)
    {
        if (!player.HasOpenPotionSlots) return pots;
        int e = player.PlayerCombatState?.Energy ?? 0, hits = 0;
        foreach (var k in (player.PlayerCombatState?.Hand.Cards ?? Enumerable.Empty<CardModel>())
                     .Where(k => k.Type == CardType.Attack && k.CanPlay(out _, out _))
                     .OrderBy(k => k.EnergyCost.CostsX ? 9 : k.EnergyCost.GetResolved()).ToList())
        {
            if (k.EnergyCost.CostsX) { hits += Math.Max(0, e); e = 0; continue; }
            int cost = Math.Max(0, k.EnergyCost.GetResolved());
            if (cost > e) break;
            e -= cost; hits += Policy.Hits(k);
        }
        int missing = player.Creature.MaxHp - player.Creature.CurrentHp;
        return pots.Where(p =>
        {
            string n = p.GetType().Name;
            if (n is "FlexPotion" or "LesserFlexPotion") return hits * (n == "FlexPotion" ? 5 : 2) >= 8;
            double heal = Policy.PVar(p, "Heal");
            return !(heal > 0 && n.Contains("PainKiller") && missing < 0.6 * heal);
        }).ToList();
    }
}

/// <summary>
/// Tono Hanna rules (study 12/23). Every rule has its own Policy switch (hanna_*, default 0) and acts only when the player is Hanna.
/// Uses only what the player sees: own hand, powers, relics and the enemy intents.
/// </summary>
static class HannaRules
{
    static readonly string[] Switches = { "hanna_miria", "hanna_fan", "hanna_half", "hanna_trig", "hanna_sherry", "hanna_noah", "hanna_end", "hanna_leia", "hanna_anan", "hanna_sewing", "hanna_sky", "hanna_meruru", "hanna_engine", "hanna_true", "hanna_exh" };

    public static bool On(Policy p, Player player) =>
        player.Character?.GetType().Name == "TonoHanna" && Switches.Any(k => p[k] > 0);

    static int Amt(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, string n) => c.Powers.FirstOrDefault(pw => pw.GetType().Name == n)?.Amount ?? 0;
    static double Base(CardModel c, string k) => c.DynamicVars.TryGetValue(k, out var v) ? (double)v.BaseValue : 0;
    public static bool IsPuppet(CardModel c) => c.GetType().Name.EndsWith("Puppet") && c.GetType().Namespace?.Contains("TonoHanna") == true;

    // ---------- FeatherFan ----------
    static readonly string[] FlightPowers = { "SoarPower", "HannaPuppetPower", "FloatingPower", "SkyIslandPower" };
    static bool Flying(Player p) => FlightPowers.Any(n => Amt(p.Creature, n) > 0);
    static bool GivesFlight(CardModel c) => c.GetType().Name is "HannaPuppet" or "FlyingBroom" || c.DynamicVars.ContainsKey("FloatingPower")
        || c.GetType().Name == "SkyIsland" && Policy.Var(c, "SkyIslandPower") > 0;
    static bool FanUp(Player p) => p.Relics.FirstOrDefault(r => r.GetType().Name == "FeatherFan") is { } f && RelicRules.Level(f) >= 2;

    public static bool EndsTurn(Policy p, CardModel c) => p["hanna_end"] > 0 && c.GetType().Name == "GoodnightYoungLady";

    /// <summary>Per-card corrections before the set evaluation.</summary>
    public static bool Adjust(Policy p, CardModel c, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, double handAtk,
        ref double dmg, ref double block, ref double other, ref int prio, ref bool aoe, ref double trigAoe, ref int vuln)
    {
        string n = c.GetType().Name;
        var me = player.Creature;
        if (p["hanna_fan"] > 0 && FanUp(player) && !Flying(player) && GivesFlight(c))
        {
            // the flat bonus of RelicRules (half of the whole hand's damage) becomes x1.5 on the attacks really played after it
            if (n is "DreamsInjuredWings" or "FlyingBroom" or "HannaPuppet" or "SkyIsland" or "WaterWalk" or "WitchIslandCanFly")
                other -= p["w_damage"] * 0.5 * handAtk + 0.5;
            prio = Math.Min(prio, 1);
        }
        if (p["hanna_trig"] > 0 && IsPuppet(c))
        {
            // the measured averages of these cards hold the triggers of past fights: use this fight's own powers instead
            if (c.Type != CardType.Attack) { dmg = 0; aoe = false; }
            double ema = Amt(me, "EmaPuppetPower"), coco = Amt(me, "CocoPuppetPower");
            if (n is not ("NoahPuppet" or "AnAnPuppet")) block = 0;
            else if (n == "AnAnPuppet" && Amt(me, "NoahPuppetCollectionPower") > 0) block += 3;
            if (n == "NanokaPuppet" && Amt(me, "EmaPuppetCollectionPower") > 0) block += 0.2 * dmg;
            if (n == "EmaPuppet") ema += Base(c, "Damage");
            if (n == "CocoPuppet") coco += Base(c, "Block");
            trigAoe = ema > 0 ? ema + (n == "HiroPuppet" ? 2 : 0) : 0;
            block += coco;
            if (n is "EmaPuppet" or "CocoPuppet") prio = 0;
        }
        if (p["hanna_miria"] > 0 && n == "MiriaPuppet" && p["hanna_miria_prio"] >= 0) prio = (int)p["hanna_miria_prio"];
        if (p["hanna_sherry"] > 0)
        {
            bool pending = Amt(me, "SherryPuppetPower") > 0;
            if (n == "SherryPuppet") prio = 3;
            else if (c.Type == CardType.Attack && prio is 2 or 3
                && (pending || prio == 3 && player.PlayerCombatState?.Hand.Cards.Any(k => k.GetType().Name == "SherryPuppet") == true)) prio = 4;
        }
        if (p["hanna_meruru"] > 0 && n == "MeruruPuppet" && Amt(me, "EmaPuppetPower") <= 0
            && player.PlayerCombatState?.ExhaustPile.Cards.Any(k => k.Type is CardType.Attack or CardType.Skill or CardType.Power) != true) return false;
        if (p["hanna_sky"] > 0 && n == "SkyIsland")
        {
            int layers = (int)Math.Max(0, Policy.Var(c, "SkyIslandPower"));
            if (layers <= 0) return false;
            // the first layer is this turn (hanna_half / hanna_fan in the set evaluation), the others halve the next turns' hits
            double hit = Math.Max(10, enemies.Sum(e => Math.Max(Policy.ThreatOf(e, player), (double)Policy.NextThreat(e, player))));
            double turns = Math.Min(layers - 1, Math.Max(0, Policy.RemainingTurns(player, player.PlayerCombatState!, enemies) - 1));
            double atk = FanUp(player) ? p["w_damage"] * 0.5 * Policy.PerTurnDamage(player.PlayerCombatState!) / 10 : 0;
            other = turns * (0.5 * p["w_hp_taken"] * hit + atk);
            if (p["hanna_half"] <= 0 && Amt(me, "SkyIslandPower") <= 0) block += 0.5 * enemies.Sum(e => Policy.ThreatOf(e, player));
        }
        if (p["hanna_sewing"] > 0 && n == "Sewing") prio = player.PlayerCombatState?.Hand.Cards.Any(IsPuppet) == true ? 5 : 1;
        if (p["hanna_noah"] > 0 && n == "NoahPuppet")
        {
            prio = 5;
            if (Amt(me, "AnAnPuppetCollectionPower") > 0)
                block += 0.25 * enemies.Where(e => Amt(e, "WeakPower") <= 0 && Amt(e, "ArtifactPower") <= 0).Sum(e => Policy.ThreatOf(e, player));
        }
        // the Leia puppet's own play already triggers it; with several enemies the target is random -> not planned
        if (p["hanna_leia"] > 0 && IsPuppet(c) && c.Type != CardType.Attack && vuln == 0 && enemies.Count == 1
            && (n == "LeiaPuppet" || Amt(me, "LeiaPuppetPower") > 0) && Amt(enemies[0], "VulnerablePower") <= 0 && Amt(enemies[0], "ArtifactPower") <= 0)
        {
            vuln = 1;
            if (n != "MiriaPuppet") prio = Math.Min(prio, 1);
        }
        if (p["hanna_anan"] > 0 && n == "AnAnPuppet" && c.Keywords.Contains(CardKeyword.Exhaust)
            && Policy.EnemyReduction(c, enemies, player) < p["hanna_anan"]) return false;
        return true;
    }

    /// <summary>Within one priority: with a pending double play the biggest attack goes first.</summary>
    public static double OrderKey(Policy p, CardModel c, double dmg, IEnumerable<CardModel> set, Player player) =>
        p["hanna_sherry"] > 0 && c.Type == CardType.Attack && Doubles(set, player) ? dmg : 0;

    public static bool Doubles(IEnumerable<CardModel> set, Player player) =>
        Amt(player.Creature, "SherryPuppetPower") > 0 || set.Any(k => k.GetType().Name == "SherryPuppet");

    /// <summary>What the cards of one planned set do to each other.</summary>
    public static (double mult, double aoe, double block, double cut, double buffer) SetEffect(Policy p, List<CardModel> set, Player player)
    {
        double mult = 1, aoe = 0, block = 0, cut = 1, buffer = 0;
        var me = player.Creature;
        if (p["hanna_fan"] > 0 && FanUp(player) && !Flying(player) && set.Any(GivesFlight)) mult = 1.5;
        if (p["hanna_trig"] > 0)
        {
            int others = set.Count(IsPuppet) - 1;
            if (others > 0)
            {
                foreach (var k in set.Where(k => k.GetType().Name == "EmaPuppet")) aoe += others * Base(k, "Damage");
                foreach (var k in set.Where(k => k.GetType().Name == "CocoPuppet")) block += others * Base(k, "Block");
            }
        }
        if (p["hanna_half"] > 0)
        {
            if (Amt(me, "HannaPuppetPower") <= 0 && set.Any(k => k.GetType().Name == "HannaPuppet")) cut *= 0.5;
            if (Amt(me, "SkyIslandPower") <= 0 && set.Any(k => k.GetType().Name == "SkyIsland" && Policy.Var(k, "SkyIslandPower") > 0)) cut *= 0.5;
            if (Amt(me, "BufferPower") <= 0 && set.Any(k => k.GetType().Name == "WaterWalk")) buffer = 1;
        }
        return (mult, aoe, block, cut, buffer);
    }

    // ---------- values on later turns ----------
    /// <summary>Puppets played per later turn: share of the cards still in the fight, plus the MargoPuppet returns.</summary>
    static double PuppetsPerTurn(Player player)
    {
        var pcs = player.PlayerCombatState!;
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
        var live = all.Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
        if (live.Count == 0) return 0;
        double avgCost = Math.Max(0.5, live.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())));
        double played = Math.Min(5, pcs.MaxEnergy / avgCost);
        return played * all.Count(k => IsPuppet(k) && k.Type != CardType.Power) / all.Count + Math.Min(2, Amt(player.Creature, "MargoPuppetPower"));
    }

    /// <summary>hanna_exh: what losing each card of the hand costs for the rest of the fight (negative = good riddance).</summary>
    public static Dictionary<CardModel, double> ExhaustLoss(Policy p, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies)
    {
        var pcs = player.PlayerCombatState!;
        int n = pcs.Hand.Cards.Count + pcs.DrawPile.Cards.Count + pcs.DiscardPile.Cards.Count;
        double later = Math.Clamp(Policy.RemainingTurns(player, pcs, enemies) - 1, 0, 8);
        double again = Math.Min(1.5, 5.5 * later / Math.Max(5, n));    // times it would be drawn again
        return pcs.Hand.Cards.ToDictionary(c => c, c => again * (c.Type is CardType.Status or CardType.Curse ? -0.6
            : c.Rarity == CardRarity.Basic && c.GetType().Name != "Suspicion" ? (c.IsUpgraded ? 0.1 : -0.2)
            : 0.8 * Math.Max(0.3, CardValues.Quality(c))));
    }

    public static double ExhaustCost(Dictionary<CardModel, double> loss, HashSet<CardModel> set, int times, bool chosen)
    {
        var left = loss.Where(kv => !set.Contains(kv.Key)).Select(kv => kv.Value).ToList();
        if (left.Count == 0) return 0;
        if (chosen) return left.Min();
        return left.Average() * Math.Min(times, left.Count);
    }

    static readonly string[] Kinds = { "AlisaPuppet", "AnAnPuppet", "CocoPuppet", "EmaPuppet", "HannaPuppet", "HiroPuppet", "LeiaPuppet", "MargoPuppet", "MeruruPuppet", "MiriaPuppet", "NanokaPuppet", "NoahPuppet", "SherryPuppet" };

    /// <summary>hanna_true: what a puppet's first use unlocks for its partners and what its own condition gives now, minus the flat bonuses of RelicRules.PuppetBonus.</summary>
    public static double TrueLinks(Policy p, CardModel c, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, double remTurns)
    {
        var me = player.Creature;
        var pcs = player.PlayerCombatState!;
        string n = c.GetType().Name;
        bool Used(string k) => Amt(me, k + "CollectionPower") > 0;
        double v = -RelicRules.PuppetBonus(c, player, p), wd = p["w_damage"] / 10, hpW = p["w_hp_taken"], later = Math.Clamp(remTurns - 1, 0, 8);
        // hanna_engine takes this part out itself
        if (n is "CocoPuppet" or "EmaPuppet" && Amt(me, n + "Power") <= 0) v += p["puppet_engine"] * pcs.AllCards.Count(IsPuppet);
        var rest = pcs.DrawPile.Cards.Concat(pcs.DiscardPile.Cards).ToList();
        var live = rest.Concat(pcs.Hand.Cards).Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
        double avgCost = live.Count == 0 ? 1 : Math.Max(0.5, live.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())));
        double per = Math.Min(5, pcs.MaxEnergy / avgCost) * later / Math.Max(1, rest.Count + pcs.Hand.Cards.Count);   // plays of one card on the later turns
        double Plays(string k, bool once) => rest.Count(x => x.GetType().Name == k) * (once ? Math.Min(1, per) : per)
            + pcs.Hand.Cards.Count(x => x != c && x.GetType().Name == k) * (once ? 0.7 : 0.7 + 0.7 * per);
        double hit = Math.Max(8, enemies.Sum(e => Math.Max(Policy.ThreatOf(e, player), (double)Policy.NextThreat(e, player))));
        if (!Used(n))
        {
            v += n switch
            {
                "NoahPuppet" => Plays("AnAnPuppet", true) * hpW * 3,
                "AnAnPuppet" => Plays("NoahPuppet", false) * hpW * 0.2 * hit,
                "HannaPuppet" => Plays("SherryPuppet", false) * wd * 18,
                "SherryPuppet" => Plays("HannaPuppet", true) * p["w_str"] * 2,
                "EmaPuppet" => Plays("AlisaPuppet", false) * wd * 1.5 * later + Plays("NanokaPuppet", false) * hpW * 4
                    + rest.Concat(pcs.Hand.Cards).Count(k => k.GetType().Name == "HiroPuppet" && k.IsUpgraded) * per * hpW * 1.6,
                _ => 0,
            };
            // the 13 kinds win the fight: only when all of them are in this fight's cards
            if (Kinds.All(k => Used(k) || pcs.AllCards.Any(x => x.GetType().Name == k)))
                v += Kinds.Count(Used) >= 12 ? 200 : p["puppet_new"] * (1 + Kinds.Count(Used) / 6.0);
            v += Plays("IceStrike", false) * wd * 5;
        }
        if (n == "SherryPuppet" && Used("HannaPuppet")) v += wd * 18;      // a free Boulders in the hand
        if (n == "HannaPuppet" && Used("SherryPuppet")) v += p["w_str"] * 2;
        if (n == "HiroPuppet" && c.IsUpgraded && Used("EmaPuppet") && me.CurrentHp < me.MaxHp) v += hpW * 1.6;
        return v;
    }

    /// <summary>hanna_engine: difference to the flat value of the four puppet powers.</summary>
    public static double Engine(Policy p, CardModel c, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, double remTurns)
    {
        string n = c.GetType().Name;
        if (n is not ("EmaPuppet" or "CocoPuppet" or "MargoPuppet" or "LeiaPuppet") || enemies.Count == 0) return 0;
        var me = player.Creature;
        double later = Math.Clamp(remTurns - 1, 0, 8), per = PuppetsPerTurn(player), wd = p["w_damage"] / 10, hpW = p["w_hp_taken"];
        double flat = p["w_power"] * Math.Clamp((remTurns - 1) / 3.0, 0, 1.5);
        if (n is "EmaPuppet" or "CocoPuppet" && Amt(me, n + "Power") <= 0) flat += p["puppet_engine"] * player.PlayerCombatState!.AllCards.Count(IsPuppet);
        double hp = enemies.Sum(e => (double)e.CurrentHp), foes = Math.Max(1, enemies.Count * 0.7);
        double v = n switch
        {
            "EmaPuppet" => wd * Math.Min(0.7 * hp, Base(c, "Damage") * per * later * foes),
            "CocoPuppet" => hpW * 0.7 * Base(c, "Block") * per * later,
            "MargoPuppet" => later * (0.4 + wd * Amt(me, "EmaPuppetPower") * foes + 0.7 * hpW * Amt(me, "CocoPuppetPower")),
            _ => Amt(me, "LeiaPuppetPower") > 0 ? 0 : wd * 0.5 * Policy.PerTurnDamage(player.PlayerCombatState!) * later * Math.Min(1, 1.5 * per) / enemies.Count,
        };
        return v - flat;
    }

    // ---------- MiriaPuppet ----------
    public static bool PlayingMiria(Player player) =>
        player.Character?.GetType().Name == "TonoHanna" && player.PlayerCombatState?.PlayPile.Cards.LastOrDefault()?.GetType().Name == "MiriaPuppet";

    /// <summary>
    /// Attack / Skill / Power cards become a random puppet; Status and Curse cards become another random Status / Curse, so they are
    /// never given. The worst cards go: Strikes and Defends, then other basics, then cards below hanna_miria_cut quality.
    /// </summary>
    public static List<CardModel> TransformPick(Policy p, List<CardModel> list, int max, Player player, ICombatState combat)
    {
        int unmet = Math.Max(0, Policy.IncomingDamage(player, combat) - player.Creature.Block);
        double cut = p["hanna_miria_cut"];
        if (p["hanna_miria"] > 1)
        {
            var plan = p.PlannedCards(player, combat) ?? new HashSet<CardModel>();
            // the turn already wins or needs every block card: give only what stays in the hand
            bool tight = p.LastPlanValue >= 90 || unmet >= player.Creature.CurrentHp;
            double Give(CardModel c)
            {
                if (c.Type is not (CardType.Attack or CardType.Skill or CardType.Power)) return 99;
                bool now = plan.Contains(c);
                if (now && tight) return 99;
                double up = c.IsUpgraded ? 0.25 : 0;
                return c.GetType().Name switch
                {
                    "StrikeTonoHanna" => 0 + up,
                    "DefendTonoHanna" => (now && unmet > 0 ? 0.35 : 0.05) + up,
                    "TraumaTonoHanna" => 0.2 + up,
                    "Suspicion" => 99,
                    "Thrifty" => 0.55 + up + (now ? 0.3 : 0),
                    "ShyGlance" => (combat.Enemies.Count(e => e.IsAlive) > 1 ? 0.9 : 0.5) + up + (now ? 0.3 : 0),
                    _ => Math.Max(0.6, CardValues.Quality(c)) + (now ? 0.5 : 0) + (IsPuppet(c) ? 0.2 : 0),
                };
            }
            return list.Select(c => (c, k: Give(c))).Where(t => t.k < cut).OrderBy(t => t.k).Take(max).Select(t => t.c).ToList();
        }
        double Keep(CardModel c)
        {
            if (c.Type is not (CardType.Attack or CardType.Skill or CardType.Power)) return 99;
            double up = c.IsUpgraded ? 0.25 : 0;
            switch (c.GetType().Name)
            {
                case "StrikeTonoHanna": return 0 + up;
                case "DefendTonoHanna": return (unmet >= player.Creature.CurrentHp ? 99 : unmet > 0 ? 0.3 : 0.05) + up;
                case "TraumaTonoHanna": return 0.2 + up;
                case "ShyGlance": return 0.5 + up;
                case "Thrifty": return 0.55 + up;
                case "Suspicion": return 99;
            }
            return Math.Max(0.6, CardValues.Quality(c));
        }
        return list.Select(c => (c, k: Keep(c))).Where(t => t.k < cut).OrderBy(t => t.k).Take(max).Select(t => t.c).ToList();
    }
}


/// <summary>Kurobe Nanoka: guns spend MagicalGun bullets, Accurate boosts one gun attack, HallucinationMagic stacks the draw pile.</summary>
static class NanokaRules
{
    public static bool Is(Player p) => p.Character?.GetType().Name == "KurobeNanoka";
    static int Amt(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, string n) => c.Powers.FirstOrDefault(pw => pw.GetType().Name == n)?.Amount ?? 0;

    public static int Bullets(Player p) =>
        p.Relics.FirstOrDefault(r => r.GetType().Name == "MagicalGun") is { } g && g.DynamicVars.TryGetValue("Bullets", out var b) ? b.IntValue : 0;
    public static int BulletCost(CardModel c) => c.DynamicVars.TryGetValue("BulletCost", out var b) ? b.IntValue : 0;
    public static bool IsGunAttack(CardModel c) => c.Type == CardType.Attack && Policy.IsGun(c);
    /// <summary>Cards whose Accurate the plan adds to the next gun (the Dash has its own value in EngineValue).</summary>
    public static bool GivesAccurate(CardModel c) => c.Type == CardType.Skill && c.DynamicVars.ContainsKey("AccuratePower");

    /// <summary>Average damage of a gun attack of the deck without the Accurate held now.</summary>
    public static double GunBaseDamage(PlayerCombatState pcs, double accNow) =>
        pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(IsGunAttack)
            .Select(k => Policy.AttackDamage(k) * Policy.Hits(k)).DefaultIfEmpty(0).Average() / (1 + accNow / 100);

    /// <summary>Guard HP the Ribbon gives back after an enemy turn that hurts neither of us (it also brings a dead guard back); 0 before the first summon.</summary>
    public static double SafeTurnHeal(Player p, double guardHp)
    {
        if (p.Relics.FirstOrDefault(r => r.GetType().Name == "Ribbon") is not { } ribbon) return 0;
        if (ribbon.GetType().GetField("_hasSummonedThisCombat", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(ribbon) is not true) return 0;
        int lv = RelicRules.Level(ribbon);
        double max = p.PlayerCombatState?.Pets.FirstOrDefault(pt => pt.Monster?.GetType().Name == "Jailer" && pt.IsAlive) is { } g ? g.MaxHp
            : ribbon.DynamicVars.TryGetValue("Summon", out var sv) ? (double)sv.BaseValue : 0;
        double heal = 5 + 5 * Math.Clamp((lv - 1) / 4.0, 0, 1);
        return lv >= 5 ? heal : Math.Min(heal, Math.Max(0, max - guardHp));
    }

    /// <summary>HP of the Ribbon guard: alive, or the one the first unblocked hit of the combat summons.</summary>
    public static double GuardHp(Player p)
    {
        if (p.PlayerCombatState?.Pets.FirstOrDefault(pt => pt.Monster?.GetType().Name == "Jailer" && pt.IsAlive) is { } g) return g.CurrentHp;
        if (p.Relics.FirstOrDefault(r => r.GetType().Name == "Ribbon") is not { } ribbon) return 0;
        return ribbon.GetType().GetField("_hasSummonedThisCombat", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(ribbon) is false
            && ribbon.DynamicVars.TryGetValue("Summon", out var sv) ? (double)sv.BaseValue : 0;
    }

    /// <summary>Generic value a Power card got in the plan.</summary>
    static double Generic(Policy p, CardModel c, double turns) =>
        p["w_quality"] * CardValues.Quality(c) * 0.5 + CardValues.PlayBias(c) + p["w_power"] * Math.Clamp((turns - 1) / 3.0, 0, 1.5);

    /// <summary>Correct one candidate. false = do not play it now.</summary>
    public static bool Adjust(Policy p, CardModel c, Player player, ICombatState combat, PlayerCombatState pcs,
        List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, int energyLeft, ref double dmg, ref double aoeDmg, ref double block, ref double other, ref int prio,
        ref MegaCrit.Sts2.Core.Entities.Creatures.Creature? tgt)
    {
        if (p["nano_acc"] > 0 && GivesAccurate(c))
        {
            other -= p["w_var_other"] * Policy.Var(c, "AccuratePower");   // valued in the set evaluation instead
            prio = Math.Min(prio, 2);
        }
        // WardenCommand repeats Execution cards: Suicide's self damage too (it killed us at 5 HP: 3 x 2)
        if (p["nano_suicide"] > 0 && Policy.IsSelfDamage(c) && Policy.IsExecution(c) && Amt(player.Creature, "WardenCommandPower") is > 0 and var wc)
        {
            double self = Policy.Var(c, "Damage") * (1 + wc);
            double unmet = Math.Max(0, Policy.IncomingDamage(player, combat) - player.Creature.Block);
            if (self + unmet >= player.Creature.CurrentHp + GuardHp(player)) return false;
            other -= p["w_hp_taken"] * Policy.Var(c, "Damage") * wc;
        }
        // free Majoka raises the damage of every attack after it
        if (p["nano_seq"] > 0 && c.Type == CardType.Skill && c.EnergyCost.GetResolved() <= 0 && Policy.MajokaGain(c) > 0) prio = Math.Min(prio, -1);
        switch (c.GetType().Name)
        {
            case "EscapeRoute" when p["nano_escape"] > 0:
            {
                double next = enemies.Sum(e => (double)Policy.NextThreat(e, player));
                double b = block; block = 0;
                other += p["nano_escape"] * p["w_hp_taken"] * Math.Min(b, next);
                break;
            }
            case "Snipe" when p["nano_vars"] > 0:
                dmg = Policy.AttackDamage(c);   // CalculatedDamage already holds the first-turn extra
                break;
            case "BouncingShot" when p["nano_vars"] > 0 && enemies.Count > 1:
            {
                // every enemy is hit once, x0.8 per bounce: the smallest hit lands on all, the rest of the first one on its target
                double low = dmg * Math.Pow(0.8, enemies.Count - 1);
                aoeDmg = low; dmg -= low;
                break;
            }
            case "DeckShot" when p["nano_vars"] > 0:
                return false;                    // a bullet to exhaust three unseen cards of our own deck
            case "BestInfoMagic" when p["nano_vars"] > 0:
                other = Math.Min(other, 0.05);   // only shows a guess of the top card: free energy only
                break;
            case "Cooking" when p["nano_vars"] > 0:
            {
                var st = pcs.Hand.Cards.Where(k => k != c && k.Type == CardType.Status).ToList();
                other += st.Count * 0.6 + st.Where(k => k.HasTurnEndInHandEffect).Sum(k => Policy.Var(k, "Damage") + Policy.Var(k, "HpLoss")) * p["w_hp_taken"];
                if (st.Count > 0) prio = 0;      // each status becomes a 0-cost draw
                break;
            }
            case "Electrocution" when p["nano_elec"] > 0 && enemies.Count > 1:
                dmg /= enemies.Count;
                break;
            case "SurppressiveShooting" when p["nano_supp"] > 0 && enemies.Count > 0:
            {
                dmg *= 3;
                var foe = enemies.OrderByDescending(e => (double)Policy.ThreatOf(e, player)).First();
                tgt = foe;
                block += p["nano_supp"] * Math.Min((double)Policy.ThreatOf(foe, player), Math.Max(0, Policy.IncomingDamage(player, combat) - player.Creature.Block));
                break;
            }
            case "WitchLanguageMastery" when p["nano_wlm"] > 0:
            {
                double turns = Policy.RemainingTurns(player, pcs, enemies);
                int n = (int)Math.Clamp(Math.Ceiling(turns), 1, 6);
                double sum = enemies.Sum(e => Policy.FutureAttacks(e, player, n).Sum());
                other += p["nano_wlm"] * p["w_damage"] * enemies.Sum(e => Math.Min(e.CurrentHp + e.Block, sum)) / 10.0 - Generic(p, c, turns);
                break;
            }
            case "HallucinationMagic" when p["nano_hallu_val"] > 0:
            {
                int pool = pcs.DrawPile.Cards.Count + pcs.DiscardPile.Cards.Count;
                int n = (int)Math.Min(Policy.Var(c, "SelectableCardsVar"), pool);
                if (n <= 0) return false;   // below 10 Majoka it does nothing
                double turns = Policy.RemainingTurns(player, pcs, enemies);
                // one chosen card now (needs energy to be played), up to five chosen cards next turn instead of random ones
                other += p["nano_hallu_val"] * ((energyLeft > 0 ? 0.6 : 0.1) + 0.3 * Math.Min(5, n - 1) * Math.Clamp(turns - 1, 0, 1));
                prio = Math.Min(prio, 1);
                break;
            }
        }
        return true;
    }

    /// <summary>HallucinationMagic is the card being resolved (its grid holds the draw and discard piles).</summary>
    public static bool HalluCasting(Player p) => PileType.Play.GetPile(p).Cards.Any(k => k.GetType().Name == "HallucinationMagic");

    /// <summary>
    /// HallucinationMagic: selected cards go on top of the draw pile in this order and one is drawn at once. First the card that helps
    /// this turn's plan most, then a hand for next turn that its energy and bullets can pay, then the best of the rest.
    /// </summary>
    public static List<CardModel> HalluPick(Policy p, List<CardModel> list, int max, Player player, ICombatState combat)
    {
        var pcs = player.PlayerCombatState!;
        var res = new List<CardModel>();
        double Now(CardModel c)
        {
            if (c.Type is CardType.Status or CardType.Curse || !c.CanPlay(out _, out _)) return -1;
            double v = p.OptionPlanValue(c, player, combat, pcs.TurnNumber);
            return double.IsNaN(v) ? -1 : v - 0.5 * CardValues.Quality(c);
        }
        p.ChooseCard(player, combat, pcs.TurnNumber, new HashSet<CardModel>());
        double v0 = double.IsNaN(p.LastPlanValue) ? 0 : p.LastPlanValue;
        var now = list.Select(c => (c, v: Now(c))).OrderByDescending(t => t.v).First();
        res.Add(now.v > v0 + 0.3 ? now.c
            // nothing to gain this turn: draw the card least missed next turn
            : list.Where(c => !c.HasTurnEndInHandEffect).OrderBy(CardValues.Quality).FirstOrDefault() ?? now.c);
        var foes = combat.Enemies.Where(e => e.IsAlive).ToList();
        double threat = foes.Sum(e => (double)Policy.NextThreat(e, player));
        int energy = pcs.MaxEnergy, bullets = Math.Max(0, Bullets(player) - (now.v > v0 + 0.3 ? BulletCost(res[0]) : 0)) + (Amt(player.Creature, "MajokaPower") >= 100 ? 2 : 1);
        while (res.Count < Math.Min(max, 6))
        {
            CardModel? best = null; double bestV = 0.05;
            foreach (var c in list)
            {
                if (res.Contains(c) || c.Type is CardType.Status or CardType.Curse) continue;
                int cost = c.EnergyCost.CostsX ? Math.Max(1, energy) : Math.Max(0, c.EnergyCost.GetResolved());
                if (cost > energy || BulletCost(c) > bullets) continue;
                double v = 0.5 * CardValues.Quality(c) + p.PlayValue(c, player, combat, pcs.TurnNumber + 1, (int)threat, out _);
                v /= Math.Max(0.5, cost);
                if (v > bestV) { bestV = v; best = c; }
            }
            if (best == null) break;
            res.Add(best);
            energy -= best.EnergyCost.CostsX ? energy : Math.Max(0, best.EnergyCost.GetResolved());
            bullets -= BulletCost(best);
            threat = Math.Max(0, threat - Policy.Var(best, "Block"));
        }
        res.AddRange(list.Where(c => !res.Contains(c) && c.Type is not (CardType.Status or CardType.Curse) && CardValues.Quality(c) > 0)
            .OrderByDescending(CardValues.Quality).Take(Math.Max(0, max - res.Count)));
        return res;
    }
}


/// <summary>
/// Shito Alisa rules (study 12/23), switches alisa_* (default 0), only when the player is Alisa.
/// Burn never decays and ticks (Unblockable) at the start of the enemy turn, before its attack: N stacks now are N damage every turn left.
/// Uses only what the player sees: own piles as a composition, powers, relics and enemy intents.
/// </summary>
static class AlisaRules
{
    static readonly string[] Switches = { "alisa_burn", "alisa_swarm", "alisa_power", "alisa_red", "alisa_random" };
    public static bool On(Policy p, Player player) => player.Character?.GetType().Name == "ShitoAlisa" && Switches.Any(k => p[k] > 0);

    static int Amt(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, string n) => c.Powers.FirstOrDefault(pw => pw.GetType().Name == n)?.Amount ?? 0;
    static double V(CardModel c, string k) => c.DynamicVars.TryGetValue(k, out var v) ? (double)v.BaseValue : 0;
    static string N(CardModel c) => c.GetType().Name;

    public sealed class Ctx
    {
        public double[] Burn = [];          // Burn on each enemy now
        public bool[] Cap1 = [], Arti = [];
        public double Fine, Scorch, Touch, DgDmg, Majoka, Swarm;
        public int DgCredit, RelicLevel;
        public double T;                    // turns left, this one included
        public double DeckSwarm, DeckMajoka, Cycle, Atk;
        public double DeckBurn, DeckHits;   // Burn stacks / attack hits the deck gives per turn
    }

    /// <summary>What a set does besides the damage and block the planner already knows.</summary>
    public sealed class Fx
    {
        public double[] Pre = [], Tick2 = [], Burn = [];
        public double Fine, Scorch, Aoe, Single;
        public int Swarm, Stun = -1;
    }

    /// <summary>common_burn: the Burn model of this class for the cards of the other characters.</summary>
    public static Policy BurnPolicy(Policy p, double k) { var q = p.Clone(); q.P["alisa_burn"] = k; q.P["alisa_target"] = 1; return q; }
    public static bool PutsBurn(CardModel c) => c.TargetType is TargetType.AnyEnemy or TargetType.AllEnemies && V(c, "BurnPower") > 0;

    /// <summary>AlisaPuppet gives 3 more once the EmaPuppet was used (not in its variable).</summary>
    static double BurnOf(CardModel c) => Policy.Var(c, "BurnPower") + (N(c) == "AlisaPuppet" && c.Owner?.Creature is { } o && Amt(o, "EmaPuppetCollectionPower") > 0 ? 3 : 0);

    static double Tick(Ctx x, int i, double burn, double fine) => burn <= 0 ? 0 : (x.Cap1[i] ? 1 : burn) * Math.Min(burn, 1 + fine);

    /// <summary>Fireball Swarm gained (or spent, negative) by a card; BurnCap, Flaming and SweepUp have it only in code.</summary>
    static int SwarmGain(CardModel c) => N(c) switch
    {
        "BurnCap" or "Flaming" or "SweepUp" => 1,
        "LoveFlame" => -2,
        "MagicianRed" => -4,
        _ => c.TargetType is TargetType.Self or TargetType.AnyEnemy or TargetType.AllEnemies ? (int)V(c, "FireballSwarmPower") : 0,
    };

    public static Ctx Make(Policy p, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies)
    {
        var me = player.Creature;
        var x = new Ctx
        {
            Burn = enemies.Select(e => (double)Amt(e, "BurnPower")).ToArray(),
            Cap1 = enemies.Select(e => Amt(e, "IntangiblePower") > 0 || Amt(e, "SlipperyPower") > 0).ToArray(),
            Arti = enemies.Select(e => Amt(e, "ArtifactPower") > 0).ToArray(),
            Fine = Amt(me, "ThisIsFinePower"), Scorch = Amt(me, "ScorchingPower"), Touch = Amt(me, "ScaldingTouchPower"),
            Majoka = Policy.MajokaOf(player), Swarm = Amt(me, "FireballSwarmPower"),
            RelicLevel = player.Relics.FirstOrDefault(r => r.GetType().Name == "LegIrons") is { } legs ? RelicRules.Level(legs) : 0,
        };
        if (me.Powers.FirstOrDefault(pw => pw.GetType().Name == "DisasterGirlPower") is { } dg)
        {
            x.DgDmg = dg.DynamicVars.TryGetValue("Damage", out var dv) ? (double)dv.BaseValue : 7;
            x.DgCredit = dg.DisplayAmount;
        }
        var pcs = player.PlayerCombatState!;
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).ToList();
        if (all.Count > 0)
        {
            var live = all.Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
            double avgCost = live.Count == 0 ? 1 : Math.Max(0.5, live.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())));
            double played = Math.Min(5, pcs.MaxEnergy / avgCost) / all.Count;
            x.DeckBurn = played * all.Where(k => k.Type != CardType.Power).Sum(k => (N(k) == "FireTornado" ? 2 : V(k, "BurnPower"))
                * (k.TargetType == TargetType.AllEnemies ? enemies.Count : 1));
            x.DeckSwarm = played * all.Sum(k => (double)Math.Max(0, SwarmGain(k))) + x.Scorch;
            x.DeckMajoka = played * all.Sum(k => V(k, "MajokaPower")) + (x.RelicLevel >= 2 ? 5 * x.DeckSwarm : 0);
            x.Cycle = all.Count / 5.5;
            x.DeckHits = played * all.Where(k => k.Type == CardType.Attack).Sum(k => (double)Math.Max(1, Policy.Hits(k)));
        }
        // turns left: attacks + Burn that is there and grows
        double hp = enemies.Sum(e => (double)(e.CurrentHp + e.Block)), atk = x.Atk = Policy.PerTurnDamage(pcs);
        double tick = 0;
        for (int i = 0; i < enemies.Count; i++) tick += Tick(x, i, x.Burn[i], x.Fine);
        double grow = (x.DeckBurn + x.Scorch * enemies.Count) * (1 + x.Fine), sum = 0;
        int t = 0;
        while (t < 10 && sum < hp) { t++; sum += atk + tick + grow * t; }
        x.T = Math.Max(1, t);
        return x;
    }

    /// <summary>Correct one candidate; false = do not play it now.</summary>
    public static bool Adjust(Policy p, Ctx x, CardModel c, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, int turn,
        bool modeled, double artiShare, double remTurns, ref double dmg, ref double other, ref int prio,
        ref MegaCrit.Sts2.Core.Entities.Creatures.Creature? tgt)
    {
        string n = N(c);
        double wd = p["w_damage"] / 10.0, later = x.T - 1;
        if (p["alisa_burn"] > 0)
        {
            double flat = c.TargetType == TargetType.AnyEnemy ? Policy.Var(c, "BurnPower")
                : c.TargetType == TargetType.AllEnemies ? Policy.Var(c, "BurnPower") * enemies.Count : 0;
            if (flat > 0)
            {
                other -= p["w_dot"] * flat;     // priced by Plan / Later
                if (artiShare > 0) other += artiShare * Math.Max(0, p["w_dot"] * Policy.Var(c, "BurnPower") - 0.3);
            }
            if (n == "FireJudgementCourt") { dmg = 0; prio = 5; }   // its last Burn ticks count the Burn of the cards before it
            if (n == "FireOnFire") prio = 4;
            if (n == "FireJudgementCourt" && p["alisa_court"] > 0) other -= p["alisa_court"] * CourtLater(p, x, c, enemies);
            if (n == "SpreadBurn")
            {
                var src = enemies.OrderByDescending(e => Amt(e, "BurnPower")).FirstOrDefault();
                if (enemies.Count < 2 || src == null) return false;
                tgt = src; prio = 5;
            }
            if (p["alisa_target"] > 0 && n is "AlisaPuppet" or "Lighter" or "BurnCap" or "SnakeFire" or "FireOnFire" && enemies.Count > 1 && tgt != null)
            {
                double Worth(int i)
                {
                    if (n == "FireOnFire" && x.Burn[i] <= 0) return 0;
                    double b = x.Burn[i] + (x.Arti[i] ? 0 : n == "AlisaPuppet" ? BurnOf(c) : V(c, "BurnPower"));
                    double left = enemies[i].CurrentHp - Tick(x, i, b, x.Fine);
                    if (left <= 0) return enemies[i].CurrentHp <= Tick(x, i, x.Burn[i], x.Fine) ? 0
                        : n == "AlisaPuppet" ? enemies[i].CurrentHp + 10 * p["w_kill"] + Policy.ThreatOf(enemies[i], player)   // one card in a deck without Burn: a small kill now can be worth less than its ticks on the boss
                        : 1000 + enemies[i].CurrentHp;
                    return Math.Min(left, Sum(x, i, b, x.Fine, x.Scorch)) - Math.Min(left, Sum(x, i, x.Burn[i], x.Fine, x.Scorch));
                }
                if (Policy.Trace && n == "AlisaPuppet") Console.WriteLine($"      [burn] T {x.T:F1} worth {string.Join(" ", Enumerable.Range(0, enemies.Count).Select(i => $"{enemies[i].CurrentHp}:{Worth(i):F0}"))}");
                int cur = enemies.IndexOf(tgt), best = Enumerable.Range(0, enemies.Count).OrderByDescending(Worth).First();
                if (cur < 0 || Worth(best) > 1.15 * Worth(cur)) tgt = enemies[best];
            }
        }
        if (n == "Electrocution" && p["alisa_random"] > 0 && enemies.Count > 0) dmg /= enemies.Count;
        if (p["alisa_swarm"] > 0)
        {
            if (n == "YouAreWeakEma") prio = 5;        // after the cards that add Fireball Swarm
            if (SwarmGain(c) > 0 && prio > 3) prio = 3;
        }
        if (p["alisa_power"] > 0 && n is "Scorching" or "ThisIsFine" or "DisasterGirl" or "ScaldingTouch")
        {
            if (!modeled) other -= p["power_turns"] > 0 ? p["w_power"] * Math.Clamp((remTurns - 1) / 3.0, 0, 1.5) : p["w_power"] * Math.Max(0, 1 - p["power_decay"] * (turn - 1));
            // later turns only; what the Burn already there gains from ThisIsFine / Scorching stacks is in Later
            double perTurn = n switch
            {
                "Scorching" => Math.Min(V(c, "ScorchingPower"), Math.Max(0, Math.Max(0, 12 - x.Swarm) / Math.Max(1, later) + 3 - x.Scorch)) * p["fireball_cost"],   // Swarm stops at 12, about 3 are used per turn
                "ThisIsFine" => V(c, "ThisIsFinePower") * wd * x.DeckBurn * later / 2,
                "DisasterGirl" => V(c, "DisasterGirlDmg") * wd * x.DeckBurn / 5,
                _ => V(c, "ScaldingTouchPower") * wd * x.DeckHits * later / 2 * (1 + x.Fine),
            };
            other += p["alisa_power"] * perTurn * later;
        }
        return true;
    }

    /// <summary>Damage of the Burn on enemy i over the later turns (this turn's tick excluded).</summary>
    static double Sum(Ctx x, int i, double burn, double fine, double scorch)
    {
        double s = 0, d = 1;
        for (int t = 1; t < x.T; t++) { d *= 0.9; s += d * Tick(x, i, burn + scorch * t, fine); }
        return s;
    }

    /// <summary>FireJudgementCourt played one deck cycle later instead: damage value it would have then.</summary>
    static double CourtLater(Policy p, Ctx x, CardModel c, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies)
    {
        int m = enemies.Count;
        double k = Math.Max(1, Math.Round(x.Cycle));
        if (m == 0 || x.T <= k + 1) return 0;
        double times = Math.Floor(3 * Math.Min(1, (x.Majoka + x.DeckMajoka * k) / 100.0)), s = 0;
        for (int i = 0; i < m; i++)
        {
            double b = x.Burn[i] + (x.DeckBurn / m + x.Scorch) * k, avg = (x.Burn[i] + b) / 2 * (1 + x.Fine);
            double hp = enemies[i].CurrentHp + enemies[i].Block - k * (avg + x.Atk / m);
            if (hp <= 0) continue;
            double add = V(c, "BurnPower");
            s += Math.Min(hp, times * (b + add) + add * (1 + x.Fine) * (x.T - k));
        }
        return 0.7 * p["w_damage"] * s / 10.0;     // it may be drawn too late or without the energy
    }

    public static Fx Plan(Policy p, Ctx x, List<(CardModel Card, MegaCrit.Sts2.Core.Entities.Creatures.Creature? Target)> set,
        List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, int left)
    {
        int m = enemies.Count;
        var fx = new Fx { Pre = new double[m], Tick2 = new double[m], Burn = (double[])x.Burn.Clone(), Fine = x.Fine, Scorch = x.Scorch };
        double touch = x.Touch, added = 0;
        int At(MegaCrit.Sts2.Core.Entities.Creatures.Creature? t) => Math.Max(0, t == null ? 0 : enemies.IndexOf(t));
        foreach (var k in set)
        {
            string n = N(k.Card);
            fx.Swarm += SwarmGain(k.Card);
            if (n == "ThisIsFine") fx.Fine += V(k.Card, "ThisIsFinePower");
            if (n == "Scorching") fx.Scorch += V(k.Card, "ScorchingPower");
            if (n == "ScaldingTouch") touch += V(k.Card, "ScaldingTouchPower");
            if (n == "MagicianRed" && p["alisa_red"] > 0) fx.Stun = At(k.Target);
        }
        if (p["alisa_swarm"] > 0 && fx.Swarm > 0)
            foreach (var k in set.Where(k => N(k.Card) == "YouAreWeakEma")) fx.Single += V(k.Card, "ExtraDamage") * Math.Min(12 - x.Swarm, fx.Swarm);
        if (p["alisa_burn"] <= 0) return fx;
        var arti = (bool[])x.Arti.Clone();
        var direct = new double[m];
        void Add(int i, double b)
        {
            if (b <= 0) return;
            if (arti[i]) { arti[i] = false; return; }
            fx.Burn[i] += b; added += b;
        }
        void Apply(CardModel c, MegaCrit.Sts2.Core.Entities.Creatures.Creature? t, double b)
        {
            if (c.TargetType == TargetType.AllEnemies) { for (int i = 0; i < m; i++) Add(i, b); }
            else if (c.TargetType == TargetType.AnyEnemy && m > 0) Add(At(t), b);
        }
        foreach (var k in set)
        {
            string n = N(k.Card);
            if (n is not ("FireOnFire" or "SpreadBurn" or "FireJudgementCourt"))
                Apply(k.Card, k.Target, n == "FireTornado" ? Math.Max(0, left) : BurnOf(k.Card));
            if (touch > 0 && k.Card.Type == CardType.Attack && Policy.Var(k.Card, "Damage") + Policy.Var(k.Card, "CalculatedDamage") > 0)
                Apply(k.Card, k.Target, touch * (n == "FireTornado" ? Math.Max(0, left) : Math.Max(1, Policy.Hits(k.Card))));
        }
        foreach (var k in set.Where(k => N(k.Card) == "FireOnFire"))
            if (m > 0 && fx.Burn[At(k.Target)] > 0) Apply(k.Card, k.Target, V(k.Card, "BurnPower"));
        foreach (var k in set.Where(k => N(k.Card) == "SpreadBurn"))
        {
            int s = At(k.Target);
            double b = m > 0 ? fx.Burn[s] : 0;
            if (b <= 0) continue;
            for (int i = 0; i < m; i++) if (i != s) Add(i, b);
            fx.Swarm += (int)V(k.Card, "FireballGainPerSpread") * (m - 1);
        }
        foreach (var k in set.Where(k => N(k.Card) == "FireJudgementCourt"))
        {
            Apply(k.Card, null, V(k.Card, "BurnPower"));
            double mk = x.Majoka + set.Where(q => N(q.Card) == "TraumaShitoAlisa").Sum(q => V(q.Card, "MajokaPower"));
            double times = Math.Floor(3 * Math.Min(1, mk / 100.0));
            for (int i = 0; i < m; i++) direct[i] += times * Tick(x, i, fx.Burn[i], 0);
        }
        for (int i = 0; i < m; i++)
        {
            fx.Pre[i] = direct[i] + Tick(x, i, fx.Burn[i], fx.Fine) - Tick(x, i, x.Burn[i], x.Fine);
            fx.Tick2[i] = Tick(x, i, fx.Burn[i] + fx.Scorch, fx.Fine);
        }
        double dgDmg = x.DgDmg + set.Where(k => N(k.Card) == "DisasterGirl").Sum(k => V(k.Card, "DisasterGirlDmg"));
        if (dgDmg > 0 && added > 0 && m > 0) fx.Aoe = Math.Floor((x.DgCredit + added) / 5) * dgDmg / m;   // random enemy: expected share each
        return fx;
    }

    /// <summary>Value of the set on later turns: Burn that keeps ticking (up to the HP left) and Fireball Swarm kept.</summary>
    public static double Later(Policy p, Ctx x, Fx fx, double[] hp, double hpW, Player player)
    {
        double v = 0;
        if (p["alisa_burn"] > 0)
        {
            double s = 0;
            for (int i = 0; i < hp.Length; i++)
            {
                if (hp[i] <= 0) continue;
                s += Math.Min(hp[i], Sum(x, i, fx.Burn[i], fx.Fine, fx.Scorch));
                s -= Math.Min(hp[i], Sum(x, i, x.Burn[i], x.Fine, x.Scorch));
            }
            v += p["alisa_burn"] * p["w_damage"] * s / 10.0;
        }
        if (p["alisa_swarm"] > 0 && fx.Swarm != 0)
        {
            double net = Math.Clamp(x.Swarm + fx.Swarm, 0, 12) - x.Swarm;
            v += p["alisa_swarm"] * p["fireball_cost"] * net * (net > 0 ? Math.Min(1, x.T / 2) : 1);
            // LegIrons level 4: heals the stacks at the end of our turn
            if (x.RelicLevel >= 4) v += p["alisa_swarm"] * hpW * Math.Sign(net) * Math.Min(Math.Abs(net), player.Creature.MaxHp - player.Creature.CurrentHp);
        }
        return v;
    }
}


/// <summary>
/// Tachibana Sherry rules (study 12/23). Every rule has its own Policy switch (sherry_*, default 0) and acts only when the player is Sherry.
/// Core: Strength is permanent, raises every later hit and (MagnifyingGlass) cuts attack damage taken by 5% per stack up to a cap.
/// </summary>
static class SherryRules
{
    static readonly string[] Switches = { "sherry_seq", "sherry_future", "sherry_clue", "sherry_vars", "sherry_lock", "sherry_witch", "sherry_panic", "sherry_idle" };
    public static bool On(Policy p, Player player) =>
        player.Character?.GetType().Name == "TachibanaSherry" && Switches.Any(k => p[k] > 0);

    static int Amt(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, string n) => c.Powers.FirstOrDefault(pw => pw.GetType().Name == n)?.Amount ?? 0;
    static bool Mine(CardModel c) => c.GetType().Namespace?.Contains("TachibanaSherry") == true;

    /// <summary>Strength the card gives us: for good, for this turn only (clue ticks are in Ticks).</summary>
    static (double perm, double temp) Str(CardModel c, Player player)
    {
        string n = c.GetType().Name;
        if (Mine(c))
        {
            bool reward = Amt(player.Creature, "SherryDetectiveRewardPower") > 0;
            return (n switch
            {
                "LeftPunch" or "RightPunch" or "YouAreThis" or "UnsteadyLegs" or "Crossbow" or "SixSeven" => Policy.Var(c, "StrengthPower"),
                "Ignite" or "SanFindsClue" or "Achuba" => 1,
                "BigInvestigation" or "DontRush" or "IceCube" or "WhatDoYouMean" => reward ? 2 : 0,
                "MasterKey" => reward ? 1 : 0,
                "TrustingLeap" or "Surrender" => -2,
                "SuperPunch" => Policy.MajokaOf(player) >= 100 ? 5 : 0,
                _ => 0,
            }, 0);
        }
        if (c.TargetType != TargetType.Self) return default;
        double temp = Policy.Var(c, "TemporaryStrength") + Policy.Var(c, "FleetingStrengthPower"), perm = 0;
        if (n == "HouseKeeping") temp += Policy.Var(c, "StrengthPower");
        else if (n != "ShowOff" && (c.Type != CardType.Power || n == "Inflame")) perm = Policy.Var(c, "StrengthPower");
        return (perm, temp);
    }

    /// <summary>Clue ticks of the card: every 5th clue gives +1 Strength.</summary>
    static int Ticks(CardModel c, Player player)
    {
        if (!Mine(c) || c.GetType().Name == "SixSeven") return 0;
        int now = Amt(player.Creature, "CluePower");
        return (int)((now + Policy.Var(c, "CluePower")) / 5) - now / 5;
    }

    /// <summary>Share of attack damage the MagnifyingGlass takes off at this Strength.</summary>
    static double Cut(Player player, double str)
    {
        if (str <= 0 || player.Relics.FirstOrDefault(r => r.GetType().Name == "MagnifyingGlass") is not { } g) return 0;
        int lv = RelicRules.Level(g);
        return Math.Min(0.05 * str, lv >= 4 ? 0.60 : lv >= 2 ? 0.45 : 0.30);
    }

    /// <summary>Value of +x Strength for the turns after this one.</summary>
    static double Future(Policy p, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, double x, double rem)
    {
        var pcs = player.PlayerCombatState!;
        double T = Math.Clamp(rem - 1, 0, 8);
        var all = pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards).Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
        if (T <= 0 || all.Count == 0) return 0;
        double avgCost = Math.Max(0.5, all.Average(k => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved())));
        double hits = Math.Min(5, pcs.MaxEnergy / avgCost) * all.Where(k => k.Type == CardType.Attack).Sum(k => Policy.Hits(k)) / all.Count;
        double s = Amt(player.Creature, "StrengthPower"), hpFrac = (double)player.Creature.CurrentHp / Math.Max(1, player.Creature.MaxHp);
        double threat = enemies.Sum(e => (Policy.ThreatOf(e, player) + Policy.NextThreat(e, player)) / 2.0);
        double cut = (Cut(player, s + x) - Cut(player, s)) / (1 - Cut(player, s));
        return p["w_damage"] * 0.8 * x * hits * T / 10.0 + p["w_hp_taken"] * (2 - hpFrac) * 0.6 * cut * threat * T;
    }

    public static bool Adjust(Policy p, CardModel c, Player player, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies, int energy, double rem,
        ref double dmg, ref double block, ref double other, ref int prio, ref MegaCrit.Sts2.Core.Entities.Creatures.Creature? tgt)
    {
        string n = c.GetType().Name;
        var me = player.Creature;
        // BrokenLock stays in hand: cards drawn with no energy left are only discarded at the end of the turn
        if (n == "BrokenLock" && energy < p["sherry_lock"] && player.PlayerCombatState!.Hand.Cards.Count < 9
            && enemies.Sum(e => Policy.ThreatOf(e, player)) - me.Block < me.CurrentHp) return false;
        // the retained BrokenLocks are the start of the loop (LoopPilot): 5 cards a turn rarely hold two MasterKeys and the TrustingLeap
        if (n == "BrokenLock" && p["sherry_loop_hold"] > 0 && player.PlayerCombatState is { } ls && ls.Hand.Cards.Count < 9
            && enemies.Sum(e => Policy.ThreatOf(e, player)) - me.Block < me.CurrentHp
            && ls.Hand.Cards.Count(k => k.GetType().Name == "BrokenLock") <= p["sherry_loop_hold"])
        {
            var pile = ls.Hand.Cards.Concat(ls.DrawPile.Cards).Concat(ls.DiscardPile.Cards).Select(k => k.GetType().Name).ToList();
            if (pile.Contains("TrustingLeap") && pile.Count(k => k is "MasterKey" or "YukiBackflip") >= 2) return false;
        }
        var (perm, temp) = Str(c, player);
        if (p["sherry_future"] > 0 && (perm != 0 || n == "SuperPunch"))
        {
            double flat = c.DynamicVars.ContainsKey("StrengthPower") ? Policy.Var(c, "StrengthPower") : 0;
            other += p["sherry_future"] * Future(p, player, enemies, perm, rem) - p["w_str"] * flat;
            if (c.Type == CardType.Power) other -= p["w_power"] * Math.Clamp((rem - 1) / 3.0, 0, 1.5);
        }
        if (p["sherry_clue"] > 0 && Policy.Var(c, "CluePower") is var clue && clue > 0)
        {
            // a share of the +1 Strength per 5 clues, and 1 damage when the investigation (5 credits, 1 per turn) still comes in this fight
            int credit = me.Powers.FirstOrDefault(pw => pw.GetType().Name == "InvestigationMomentPower")?.DisplayAmount ?? 0;
            double worth = 0.2 * Future(p, player, enemies, 1, rem) + (rem >= 5 - credit ? p["w_damage"] / 10.0 : 0);
            other += clue * (p["sherry_clue"] * worth - p["w_clue"]);
        }
        if (p["sherry_vars"] > 0)
        {
            switch (n)
            {
                case "TruthIsOnlyOne":
                {
                    decimal raw = Amt(me, "CluePower") + (decimal)Policy.Var(c, "CluePower");
                    try
                    {
                        block = (double)Math.Max(0, MegaCrit.Sts2.Core.Hooks.Hook.ModifyBlock(c.CombatState!, me, raw,
                            MegaCrit.Sts2.Core.ValueProps.ValueProp.Move, c, null, out _));
                    }
                    catch { block = (double)raw; }
                    break;
                }
                case "HangingKill":
                {
                    if (enemies.MaxBy(e => Amt(e, "HangingKillPower")) is { } marked && Amt(marked, "HangingKillPower") is var mult && mult > 1) { tgt = marked; dmg *= mult; }
                    break;
                }
                case "FryFryFry":
                    other += p["w_heal"] * Math.Min(Amt(me, "CluePower"), Math.Max(0, me.MaxHp - me.CurrentHp - Policy.Var(c, "Heal")));
                    break;
            }
        }
        // WitchLanguageMastery: the whole hit (blocked part too) is also lost by every living enemy
        if (n == "WitchLanguageMastery" && p["sherry_witch"] > 0)
        {
            double threat = enemies.Sum(e => (Policy.ThreatOf(e, player) + Policy.NextThreat(e, player)) / 2.0);
            double hp = enemies.Sum(e => e.CurrentHp + e.Block), perTurn = hp / Math.Max(0.1, rem);
            double turns = Math.Clamp(hp / Math.Max(1, perTurn + threat * enemies.Count), 0, 8);
            other += p["sherry_witch"] * p["w_damage"] * threat * enemies.Count * turns / 10.0 - p["w_power"] * Math.Clamp((rem - 1) / 3.0, 0, 1.5);
        }
        if (p["sherry_panic"] > 0)
        {
            // PanicButton locks every block card for the rest of this turn and the next one: after the other blocks, and it costs next turn's block
            if (n == "PanicButton")
            {
                prio = 5;
                other -= p["sherry_panic"] * p["w_hp_taken"] * Math.Min(12, enemies.Sum(e => (double)Policy.NextThreat(e, player)));
            }
            // under No Block the measured average block of the card must not come back
            if (Amt(me, "NoBlockPower") > 0 && (c.GainsBlock || c.DynamicVars.ContainsKey("Block"))) block = 0;
        }
        if (p["sherry_seq"] > 0)
        {
            if (perm < 0) prio = n == "TrustingLeap" ? 7 : 6;
            else if (perm + temp > 0 && c.Type != CardType.Attack) prio = Math.Min(prio, 1);
        }
        return true;
    }

    /// <summary>No enemy on the field (Test Subject between forms): attacks and blocks hit nothing, so one-use cards and Strength losses wait.</summary>
    public static bool KeepWhenIdle(CardModel c) => c.Type != CardType.Power
        && (c.GetType().Name is "PanicButton" or "TrustingLeap" or "Surrender"
            || c.Keywords.Contains(CardKeyword.Exhaust) && (c.Type == CardType.Attack || Policy.Var(c, "Block") > 0 || c.GetType().Name == "BrokenCrossbow"));

    /// <summary>
    /// The set in the order it is played: Strength skills, the punches, the other attacks, Strength losses last (TrustingLeap once its energy is needed).
    /// Each attack gets the Strength gained before it. cut = change of the MagnifyingGlass factor on this enemy turn, block = Detective Reward block.
    /// </summary>
    public static List<Policy.Cand> Sequence(List<Policy.Cand> set, Player player, int energy, int majoka, out double cut, out double block)
    {
        cut = 1; block = 0;
        var info = set.Select(k => (k, s: Str(k.Card, player), t: Ticks(k.Card, player))).ToList();
        if (info.All(x => x.s.perm == 0 && x.s.temp == 0 && x.t == 0)) return set;
        static bool Leap(Policy.Cand k) => k.Card.GetType().Name == "TrustingLeap";
        var order = info.OrderBy(x => x.s.perm < 0 ? 3 : x.s.perm + x.s.temp + x.t <= 0 ? 2 : x.k.Card.Type == CardType.Attack ? 1 : 0)
            .ThenByDescending(x => x.k.Single + x.k.Aoe).ToList();
        bool reward = Amt(player.Creature, "SherryDetectiveRewardPower") > 0;
        double mul = RelicRules.MajokaMultiplier(majoka) * (Amt(player.Creature, "WeakPower") > 0 ? 0.75 : 1);
        double add = 0, perm = 0, left = energy + set.Where(k => !Leap(k)).Sum(k => k.Gain);
        var leaps = new Queue<double>(set.Where(Leap).Select(k => k.Gain));
        var res = new List<Policy.Cand>();
        foreach (var (k, s, t) in order)
        {
            if (!k.X && !Leap(k))
            {
                while (leaps.Count > 0 && left < k.Cost) { left += leaps.Dequeue(); add -= 2; }
                left -= k.Cost;
            }
            var nk = k;
            if (k.Card.Type == CardType.Attack && add != 0 && k.Single + k.Aoe > 0)
            {
                double h = Policy.Hits(k.Card), h1 = k.Card.GetType().Name == "DoublePunch" ? Math.Clamp(h + add, 1, 5) : h;
                double New(double d) => d <= 0 ? 0 : Math.Max(0, d / h + add * mul) * h1;
                if (h > 0) nk = k with { Single = New(k.Single), Aoe = New(k.Aoe) };
            }
            res.Add(nk);
            if (!Leap(k)) add += s.perm + s.temp + t;
            perm += s.perm + t;
            if (reward) block += (s.perm + s.temp > 0 ? 1 : 0) + t;
        }
        double now = Amt(player.Creature, "StrengthPower");
        cut = (1 - Cut(player, now + perm)) / (1 - Cut(player, now));
        return res;
    }

    /// <summary>"Could it be that...?" options, in HP-like units (all of them hit ourselves in solo play).</summary>
    public static double TokenValue(CardModel c, Player player, MegaCrit.Sts2.Core.Combat.ICombatState combat)
    {
        var me = player.Creature;
        int energy = player.PlayerCombatState!.Energy;
        var hand = player.PlayerCombatState.Hand.Cards.Where(k => k.Type is not (CardType.Status or CardType.Curse)).ToList();
        double hp = me.CurrentHp, threat = Policy.IncomingDamage(player, combat), unmet = Math.Max(0, threat - me.Block);
        double costSum = hand.Where(k => !k.EnergyCost.CostsX).Sum(k => Math.Max(0, k.EnergyCost.GetResolved()));
        switch (c.GetType().Name)
        {
            case "CouldItBeThatTruthRevealedToken": return 12 + threat;
            case "CouldItBeThatMeruruArrivalToken": return Math.Min(10, me.MaxHp - hp);
            case "CouldItBeThatCombatFeelsGoodToken": return 6;
            case "CouldItBeThatHannasFridgeToken": return costSum > energy ? 6 : 1;
            case "CouldItBeThatEmmaCharityToken": return 4;
            case "CouldItBeThatBigFistsToken":
                return Math.Min(12, 4 * hand.Where(k => k.Type == CardType.Attack && k.EnergyCost.GetResolved() <= energy).Take(3).Sum(k => Policy.Hits(k)));
            case "CouldItBeThatCrimeSceneToken": return 1.5;
            case "CouldItBeThatLeiaBountyToken": return 1;
            case "CouldItBeThatSlitherToken": return 3 * (costSum - 1.5 * hand.Count);
            case "CouldItBeThatHandEraseToken": return -4;
            case "CouldItBeThatEqualTreatmentToken": return hp + me.Block <= 10 ? -200 : -Math.Max(0, 10 - me.Block);
            case "CouldItBeThatPrisonFoodToken": return hp <= 15 ? -100 : -15;
            case "CouldItBeThatWardenMassProductionToken": return -14;
            // HP becomes 1 (Buffer stops only the next hit): good only when this turn kills us anyway
            case "CouldItBeThatEquivalentExchangeToken": return hp <= 1 ? 15 : unmet >= hp ? 5 : -90;
        }
        return 0;
    }
}

/// <summary>
/// Cards from outside the character's pool (colorless, event, quest, curse): real effects that no card var shows, for every character.
/// cl_vars = read the vars as the card uses them; cl_unread = value of effects without a var; cl_hold = do not play for nothing;
/// cl_power = powers with a computable yield; cl_flame = price of BrightestFlame's permanent max HP loss; cl_set = effects of the whole set;
/// cl_select = the choices these cards ask for; cl_tinker = the Tinker Time event.
/// </summary>
static class ColorlessRules
{
    static readonly HashSet<string> Names = new()
    {
        "MadScience", "Maul", "RipAndTear", "Shockwave", "SeekerStrike", "BeatDown", "Catastrophe", "Purity", "DualWield", "Jackpot", "JackOfAllTrades",
        "NeowsFury", "Automation", "Scrawl", "Relax", "Omnislice", "Fisticuffs", "Metamorphosis", "TheBomb", "Apotheosis", "HiddenGem", "Discovery",
        "Splash", "Distraction", "Abundance", "SecretWeapon", "Wish", "ToricToughness", "FeedingFrenzy", "DarkShackles", "Whistle",
        "BrightestFlame", "Enlightenment", "Impatience", "Restlessness", "MindBlast", "Rebound", "Fasten", "Panache", "RollingBoulder", "Nostalgia",
        "Stratagem", "Entropy", "Anointed", "Prolong", "Entrench",
    };
    static string N(CardModel c) => c.GetType().Name;
    static double B(CardModel c, string k) => c.DynamicVars.TryGetValue(k, out var d) ? (double)d.BaseValue : 0;
    static bool Junk(CardModel c) => c.Type is CardType.Status or CardType.Curse;
    static int Amt(MegaCrit.Sts2.Core.Entities.Creatures.Creature c, string n) => c.Powers.FirstOrDefault(pw => pw.GetType().Name == n)?.Amount ?? 0;
    static int Cost(CardModel k) => k.EnergyCost.CostsX ? 2 : Math.Max(0, k.EnergyCost.GetResolved());
    /// <summary>Cards whose debuff / stat vars have other names than the generic reading knows.</summary>
    public static bool Aliased(CardModel c) => N(c) is "MadScience" or "Shockwave";

    /// <summary>cl_vars: the amount the card really gives for a var name. null = the var is right.</summary>
    public static double? VarOf(CardModel c, string key)
    {
        string n = N(c);
        if (!Names.Contains(n)) return null;
        switch (n)
        {
            case "MadScience" when c is MegaCrit.Sts2.Core.Models.Cards.MadScience ms:
            {
                // the card lists the vars of all three types and nine riders; only the ones built in Tinker Time are real
                string r = ms.TinkerTimeRider.ToString();
                switch (key)
                {
                    case "Damage": return ms.TinkerTimeType == CardType.Attack ? null : 0;
                    case "Block": return ms.TinkerTimeType == CardType.Skill ? null : 0;
                    case "Repeat": return r == "Violence" ? 3 : 1;
                    case "WeakPower" or "VulnerablePower": return r == "Sapping" ? 2 : 0;
                    case "Energy": return r == "Energized" ? 2 : 0;
                    case "Cards": return r == "Wisdom" ? 3 : 0;
                    case "StrengthPower" or "DexterityPower": return r == "Expertise" ? 2 : 0;
                }
                return null;
            }
            case "Maul" or "RipAndTear" when key == "Repeat": return 2;
            case "Shockwave" when key is "WeakPower" or "VulnerablePower": return B(c, "Power");
            case "SeekerStrike" when key == "Cards": return 1;    // one of three
            case "BeatDown" or "Catastrophe" or "Purity" or "DualWield" or "Jackpot" or "JackOfAllTrades" or "Relax" when key == "Cards": return 0;
            case "NeowsFury" when key == "Cards" && c.Owner?.PlayerCombatState is { } s0: return Math.Min(B(c, "Cards"), s0.DiscardPile.Cards.Count(k => !Junk(k)));
            case "Scrawl" when key == "Cards" && c.Owner?.PlayerCombatState is { } s1:
                return Math.Min(Math.Max(0, 11 - s1.Hand.Cards.Count), s1.DrawPile.Cards.Count + s1.DiscardPile.Cards.Count);
            case "Automation" when key == "Energy": return 0;     // one energy per ten cards drawn, none now
        }
        return null;
    }

    /// <summary>Rough plan value of playing card k once for free.</summary>
    static double Worth(Policy p, CardModel k, int foes)
    {
        if (Junk(k)) return -0.3;
        double t = k.TargetType == TargetType.AllEnemies ? Math.Max(1, foes) : 1;
        double v = 0.3 * CardValues.Quality(k) + p["w_damage"] * Policy.AttackDamage(k) * Policy.Hits(k) * (k.EnergyCost.CostsX ? 2 : 1) * t / 10.0
            + 1.2 * Math.Max(0, Policy.Var(k, "Block") + Policy.Var(k, "CalculatedBlock")) / 10.0;
        if (k.Type == CardType.Power) v += 1.5;
        return v;
    }

    /// <summary>Values and order in the turn plan. false = do not play the card now.</summary>
    public static bool Adjust(Policy p, CardModel c, Player player, PlayerCombatState pcs, List<MegaCrit.Sts2.Core.Entities.Creatures.Creature> enemies,
        int energy, int cost, double rem, bool modeled, ISet<CardModel> tried, ref double dmg, ref double block, ref double other, ref int prio, ref bool aoe,
        ref double gain, ref double cut, ref MegaCrit.Sts2.Core.Entities.Creatures.Creature? tgt)
    {
        string n = N(c);
        if (!Names.Contains(n)) return true;
        double u = p["cl_unread"], hpw = p["w_hp_taken"], wd = p["w_damage"] / 10.0, later = Math.Clamp(rem - 1, 0, 8);
        bool hold = p["cl_hold"] > 0, vars = p["cl_vars"] > 0, pow = p["cl_power"] > 0 && c.Type == CardType.Power && !modeled;
        double gen = p["power_turns"] > 0 ? p["w_power"] * Math.Clamp((rem - 1) / 3.0, 0, 1.5) : 0;
        var hand = pcs.Hand.Cards.Where(k => k != c && !tried.Contains(k)).ToList();
        var draw = pcs.DrawPile.Cards;
        var all = pcs.Hand.Cards.Concat(draw).Concat(pcs.DiscardPile.Cards).Where(k => k != c).ToList();
        int left = energy - cost, foes = Math.Max(1, enemies.Count);
        double Seen(double extra) => Math.Min(1, 5 * later / Math.Max(1, draw.Count + extra));   // chance that a card in the draw pile is drawn in time
        double hpAll = enemies.Sum(e => (double)(e.CurrentHp + e.Block));
        bool Payable(CardModel k) => !Junk(k) && !k.EnergyCost.CostsX && Cost(k) <= left && k.CanPlay(out _, out _);
        switch (n)
        {
            case "MadScience" when vars && c is MegaCrit.Sts2.Core.Models.Cards.MadScience ms:
                // the measured average effects mix all the types
                if (ms.TinkerTimeType != CardType.Attack) dmg = 0;
                if (ms.TinkerTimeType != CardType.Skill) block = 0;
                if (ms.TinkerTimeRider.ToString() == "Choking")
                {
                    // Strangle 6: every later card of this turn costs the target 6 HP
                    int e0 = left, cnt = 0;
                    foreach (var k in hand.Where(Payable).OrderBy(Cost)) { if (Cost(k) > e0) break; e0 -= Cost(k); cnt++; }
                    other += wd * B(c, "ChokingDamage") * cnt; prio = -1;
                }
                else if (ms.TinkerTimeRider.ToString() == "Chaos") other += 1.1;
                break;
            case "Omnislice" when vars && enemies.Count > 1: aoe = true; break;
            case "Fisticuffs" when vars:
                block = Amt(player.Creature, "NoBlockPower") > 0 ? 0
                    : (dmg + Amt(player.Creature, "DexterityPower")) * (Amt(player.Creature, "FrailPower") > 0 ? 0.75 : 1);
                break;
            case "Maul" when vars:
                other += 0.5 * wd * 2 * B(c, "Increase") * later * Math.Min(1, 5.0 * (1 + all.Count(k => N(k) == "Maul")) / Math.Max(5, all.Count + 1));
                break;
            case "Metamorphosis":
                // N attacks of the own pool, free for the whole fight, shuffled into the draw pile
                if (hold && later < 1) return false;
                other += u * B(c, "Cards") * Seen(B(c, "Cards"));
                break;
            case "TheBomb":
            {
                // goes off at the end of the third player turn, this one included; the enemies lose HP until then
                if (rem < 2.5) { if (hold) return false; break; }
                double at = 1 - 2 / Math.Max(3, rem);
                other += Math.Min(8, u * 0.8 * wd * enemies.Sum(e => Math.Min(B(c, "BombDamage"), (e.CurrentHp + e.Block) * at)))
                    - (u > 0 ? p["w_var_other"] * (B(c, "BombDamage") + B(c, "Turns")) : 0);
                break;
            }
            case "Apotheosis":
                if (all.Count > 0) other += u * 1.1 * (later + 0.5) * all.Count(k => k.IsUpgradable) / all.Count;
                prio = -1; break;
            case "Catastrophe" when vars:
            {
                var pool = draw.Where(k => !k.Keywords.Contains(CardKeyword.Unplayable)).ToList();
                if (pool.Count == 0) { if (hold) return false; break; }
                other += u * Math.Min(B(c, "Cards"), pool.Count) * pool.Average(k => Worth(p, k, foes));
                prio = 0; break;
            }
            case "BeatDown" when vars:
            {
                var pool = pcs.DiscardPile.Cards.Where(k => k.Type == CardType.Attack && !k.Keywords.Contains(CardKeyword.Unplayable)).ToList();
                if (pool.Count == 0) { if (hold) return false; break; }
                dmg = Math.Min(B(c, "Cards"), pool.Count) * pool.Average(k => Policy.AttackDamage(k) * Policy.Hits(k) * (k.EnergyCost.CostsX ? 0 : 1));
                break;
            }
            case "HiddenGem":
            {
                var pool = draw.Where(k => k.Type is CardType.Attack or CardType.Skill or CardType.Power && !k.Keywords.Contains(CardKeyword.Unplayable)).ToList();
                if (pool.Count == 0) { if (hold) return false; break; }
                other += u * B(c, "Replay") * pool.Average(k => Worth(p, k, foes)) * Seen(0);
                break;
            }
            case "Discovery": other += u * 1.3; prio = 0; break;
            case "Splash": other += u * 1.5; prio = 0; break;
            case "Distraction": other += u * 1.0; prio = 0; break;
            case "Abundance": other += u * (0.5 + p["w_power"] * Math.Clamp(later / 3, 0, 1.5)); prio = 0; break;
            case "Jackpot" when vars: other += u * 0.6 * B(c, "Cards"); prio = Math.Min(prio, 2); break;
            case "JackOfAllTrades" when vars: other += u * 0.8 * B(c, "Cards"); prio = 0; break;
            case "Anointed":
            {
                int r = draw.Count(k => k.Rarity == CardRarity.Rare);
                if (r == 0) { if (hold) return false; break; }
                other += u * Math.Min(r, 11 - pcs.Hand.Cards.Count) * 0.5; prio = 0; break;
            }
            case "SecretWeapon" or "Wish":
            {
                var pay = draw.Where(k => !Junk(k) && (n == "Wish" || k.Type == CardType.Attack))
                    .Where(k => !k.EnergyCost.CostsX && Cost(k) <= left).ToList();
                if (pay.Count == 0) { if (hold) return false; break; }
                other += u * 0.8 * pay.Max(k => Worth(p, k, foes)); prio = 0; break;
            }
            case "SeekerStrike" when vars: prio = Math.Min(prio, 2); break;
            case "Scrawl": if (hold && Policy.Var(c, "Cards") < 4) return false; break;
            case "ToricToughness":
            {
                double thr = enemies.Sum(e => (Policy.ThreatOf(e, player) + (double)Policy.NextThreat(e, player)) / 2);
                other += u * hpw * 0.8 * Math.Min(block, thr) * Math.Min(B(c, "Turns"), later); break;
            }
            case "Relax" when vars: other += u * 0.25 * B(c, "Cards") * Math.Min(1, later); break;
            case "FeedingFrenzy" when vars:
            {
                // temporary Strength: only this turn's attack hits
                int e0 = left, hits = 0;
                foreach (var k in hand.Where(k => k.Type == CardType.Attack && Payable(k)).OrderBy(Cost)) { if (Cost(k) > e0) break; e0 -= Cost(k); hits += Policy.Hits(k); }
                if (hits == 0) return false;
                other += (wd * hits - p["w_str"]) * Policy.Var(c, "StrengthPower"); prio = -1; break;
            }
            case "DarkShackles" when hold:
                if (Policy.EnemyReduction(c, enemies, player) < 5) return false;
                break;
            case "Whistle" when vars && enemies.Count > 0:
            {
                // 33 damage and the target loses this turn's move
                double hitW = dmg; var best = enemies.OrderByDescending(e => Policy.ThreatOf(e, player) + 0.4 * Math.Min(hitW, e.CurrentHp + e.Block)).First();
                tgt = best; cut = Policy.ThreatOf(best, player);
                if (hold && cut < 8 && dmg < hpAll && rem > 2) other -= 1.0;   // one use: wait for an attack
                break;
            }
            case "BrightestFlame": other -= p["cl_flame"] * hpw * B(c, "MaxHp"); break;
            case "Enlightenment":
            {
                double saved = hand.Where(k => !Junk(k) && !k.EnergyCost.CostsX).Sum(k => Math.Max(0, Cost(k) - 1));
                if (saved <= 0) { if (hold) return false; break; }
                if (vars) { gain = Math.Min(saved, 3); prio = -1; }
                break;
            }
            case "DualWield" when vars:
            {
                var pool = hand.Where(k => k.Type is CardType.Attack or CardType.Power).ToList();
                if (pool.Count == 0) return !hold;
                other += u * B(c, "Cards") * pool.Max(k => Worth(p, k, foes) * (Cost(k) <= left ? 0.8 : 0.4)); prio = 0; break;
            }
            case "Purity":
            {
                int junk = PurityPick(hand, player, rem).Count;
                if (junk == 0) { if (hold) return false; break; }
                other += u * 0.35 * Math.Min(junk, B(c, "Cards")) * Math.Min(1, later / 2); break;
            }
            case "Impatience" when hold: if (hand.Any(k => k.Type == CardType.Attack)) return false; break;
            case "Restlessness" when hold: if (pcs.Hand.Cards.Count > 1) return false; break;
            case "MindBlast" when vars: if (hand.Any(k => Policy.Var(k, "Cards") > 0)) prio = -1; break;   // before the pile shrinks
            case "Rebound" when vars:
                if (hand.Any(k => k.Type is CardType.Attack or CardType.Skill && !k.Keywords.Contains(CardKeyword.Exhaust) && Payable(k)))
                { prio = Math.Min(prio, 2); other += 0.3 * Math.Min(1, later); }
                break;
            case "Prolong":
                if (hold && player.Creature.Block <= 0 && !hand.Any(k => Payable(k) && Policy.Var(k, "Block") > 0)) return false;
                prio = 8; break;
            case "Entrench":
                if (hold && player.Creature.Block <= 0 && !hand.Any(k => Payable(k) && Policy.Var(k, "Block") > 0)) return false;
                prio = 7; break;
            // powers whose yield can be computed, instead of the flat power value
            case "Panache" when pow:
            {
                double avg = all.Where(k => !Junk(k)).Select(k => (double)Cost(k)).DefaultIfEmpty(1).Average();
                double plays = Math.Min(6, pcs.MaxEnergy / Math.Max(0.3, avg));
                other += wd * B(c, "PanacheDamage") * foes * later * Math.Clamp((plays - 2.5) / 2.5, 0, 1.2) - gen - p["w_var_other"] * B(c, "PanacheDamage"); break;
            }
            case "RollingBoulder" when pow:
            {
                double sum = 0;
                for (int t = 1; t <= (int)Math.Round(later); t++) sum += B(c, "RollingBoulderPower") + B(c, "IncrementAmount") * (t - 1);
                other += Math.Min(9, 0.7 * wd * Math.Min(sum * foes, 0.8 * hpAll)) - gen; break;
            }
            case "Fasten" when pow:
                other += 0.12 * B(c, "ExtraBlock") * later * Math.Min(3, 5.0 * all.Count(k => k.Tags.Contains(CardTag.Defend)) / Math.Max(1, all.Count)) - gen; break;
            case "Automation" when pow: other += 0.4 * later - gen; break;
            case "Nostalgia" or "Stratagem" or "Entropy" when pow: other += 0.25 * later - gen; break;
        }
        return true;
    }

    /// <summary>Hand cards Purity should exhaust: statuses, curses, and in a longer fight the plain Strikes / Defends there is no energy for.</summary>
    public static List<CardModel> PurityPick(IEnumerable<CardModel> list, Player player, double rem) =>
        list.Where(k => Junk(k) && N(k) != "FranticEscape"
                || rem >= 4 && CardValues.IsBasicStrikeOrDefend(k) && !k.IsUpgraded && Cost(k) > (player.PlayerCombatState?.Energy ?? 0))
            .OrderBy(k => Junk(k) ? 0 : 1).ToList();

    /// <summary>cl_select: the choice asked by the colorless / event card being played. null = not one of them.</summary>
    public static List<CardModel>? Select(Policy p, List<CardModel> list, int min, int max, Player player)
    {
        var pcs = player.PlayerCombatState;
        if (pcs == null || list.Count == 0 || player.Creature.CombatState is not { } cs) return null;
        var src = pcs.PlayPile.Cards.LastOrDefault();
        if (src == null) return null;
        var en = cs.Enemies.Where(e => e.IsAlive).ToList();
        double V(CardModel k)
        {
            double v = Worth(p, k, en.Count);
            // payable now: full value; otherwise it only waits (or is discarded at the end of the turn)
            return k.EnergyCost.CostsX ? (pcs.Energy > 0 ? v : 0.3 * v) : Cost(k) <= pcs.Energy ? v + 0.3 : 0.4 * v;
        }
        return N(src) switch
        {
            "Purity" => PurityPick(list, player, Policy.RemainingTurns(player, pcs, en)).Take(max).ToList(),
            "DualWield" or "SecretWeapon" or "Wish" or "SeekerStrike" => list.OrderByDescending(V).Take(Math.Max(1, min)).ToList(),
            "NeowsFury" => list.Where(k => !Junk(k)).OrderByDescending(V).Take(max).ToList(),
            _ => null,
        };
    }

    /// <summary>cl_tinker: Tinker Time options, best first (picked at random before).</summary>
    static readonly string[] Tinker = { "VIOLENCE", "SAPPING", "CHOKING", "EXPERTISE", "ENERGIZED", "WISDOM", "CHAOS", "IMPROVEMENT", "CURIOUS", "ATTACK", "SKILL", "POWER" };
    public static int TinkerRank(string key) { int i = Array.IndexOf(Tinker, key.Split('.').Last()); return i < 0 ? 99 : i; }
}
