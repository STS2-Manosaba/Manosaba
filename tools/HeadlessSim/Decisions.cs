using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Map;

/// <summary>
/// 非戰鬥決策（路線、休息處、商店、事件），模擬器（RunSim）與遊戲內自動操作（Manosaba/Autopilot）共用。
/// 只做決定，不執行：呼叫端各自以模擬器流程或真實 UI 執行。
/// </summary>
static class Decisions
{
    /// <summary>一場已打過的戰鬥：幕（1 起算）、房間類型（Monster／Elite／Boss）、損失生命比例。</summary>
    public readonly record struct Fight(int Act, string Type, double Loss);

    /// <summary>難度（A5 以上視為 A10 查 elite_risk）。</summary>
    public static int Ascension;
    /// <summary>依角色 × 難度 × 幕的實測菁英風險（elite_risk.json：[損失, 死亡率, 普通戰損失]）。</summary>
    public static Dictionary<string, double[]>? EliteRisk;
    /// <summary>事件選項學習值（event_values.json）。</summary>
    public static Dictionary<string, double>? EventValues;
    /// <summary>Relic values learned from logged runs (relic_values.json, score delta).</summary>
    public static Dictionary<string, double>? RelicValues;

    /// <summary>
    /// Per-character relic values (relic_char_values.json, study/_Rel): "Character|Relic" = score points gained over having no relic when taken in act 1,
    /// "*|Relic" = all characters, "act|1..3" = how much of that is left in the act. Ancient relics: points against the average option of that ancient.
    /// </summary>
    public static Dictionary<string, double>? RelicCharValues;
    static readonly HashSet<string> Ancients = new() { "NEOW", "DARV", "NONUPEIPE", "OROBAS", "PAEL", "TANX", "TEZCATARA", "VAKUU" };

    /// <summary>Points of a relic for a character (this character's entry, else the shared one), or null when the relic is not in the table.</summary>
    static double? RelicPoints(string character, string relic) => RelicCharValues == null ? null
        : RelicCharValues.TryGetValue(character + "|" + relic, out var v) || RelicCharValues.TryGetValue("*|" + relic, out v) ? v : null;

    /// <summary>Shop/selection relic value: base shop_relic_value plus learned delta (relic_learn_w per 5 score points). act 0-based, -1 = unknown.</summary>
    public static double RelicValue(RelicModel r, Policy p, int act = -1)
    {
        // relic_pv: measured points of this relic for this character, 5 points = 1.0
        if (p["relic_pv"] > 0 && RelicPoints(CardValues.Character, r.GetType().Name + (p["rest_tent"] > 0 && r.GetType().Name == "MiniatureTent" ? "Used" : "")) is { } pts)
            return p["relic_pv"] * pts / 5 * (p["relic_act"] > 0 && act >= 0 && RelicCharValues!.TryGetValue("act|" + (Math.Min(act, 2) + 1), out var s) ? s : 1);
        double v = p["shop_relic_value"];
        // relic_char: this character's learned value ("Character|Relic", shrunk toward the shared value) when present
        if (RelicValues != null && (p["relic_char"] > 0 && RelicValues.TryGetValue(CardValues.Character + "|" + r.GetType().Name, out var d)
                                    || RelicValues.TryGetValue(r.GetType().Name, out d))) v += p["relic_learn_w"] * d / 5;
        return v;
    }

    /// <summary>Shop potion value: base shop_potion_value scaled by rarity when potion_rarity is on.</summary>
    public static double PotionValue(PotionModel m, Policy p) =>
        p["pot_values"] > 0 && PotionValues != null
        && (PotionValues.TryGetValue(CardValues.Character + "|" + m.GetType().Name, out var pv) || PotionValues.TryGetValue(m.GetType().Name, out pv))
            ? p["pot_values"] * pv : PotionValueByRarity(m, p);

    /// <summary>pot_values: measured value of one potion for one character ("Character|Potion", else "Potion"), potion_values.json.</summary>
    public static Dictionary<string, double>? PotionValues;

    static double PotionValueByRarity(PotionModel m, Policy p) =>
        p["shop_potion_value"] * (p["potion_rarity"] > 0 ? m.Rarity switch { PotionRarity.Rare => 1.8, PotionRarity.Uncommon => 1.35, _ => 1.0 } : 1.0);
    /// <summary>--elite-min：菁英損失下限 0.35。</summary>
    public static bool EliteMin;
    /// <summary>--deck-strength（A10 驗證 −2.17±0.80，預設關）。</summary>
    public static bool DeckStrength;

    /// <summary>
    /// elite_risk cell for character x ascension x act; a map-specific cell ("...|1|UNDERDOCKS", built from runs on that map)
    /// wins over the plain one (the plain cells came from Overgrowth-only runs before 12/22).
    /// </summary>
    static double[]? Risk(string character, int act, Player? player = null)
    {
        if (EliteRisk == null) return null;
        string key = $"{character}|{(Ascension >= 5 ? 10 : 0)}|{act + 1}";
        string? map = null;
        try { map = player?.RunState?.Act?.Id.Entry; } catch { }
        if (map != null && EliteRisk.TryGetValue(key + "|" + map, out var em)) return em;
        return EliteRisk.TryGetValue(key, out var er) ? er : null;
    }

    /// <summary>
    /// 列舉到 Boss 為止的所有路線，以本局實測的戰鬥損失模擬 HP，
    /// 評估「獎勵總和 + 抵達 Boss 時的 HP − 低血量進戰鬥的風險」，選最好路線的第一步。act 為 0 起算。
    /// </summary>
    public static MapPoint PlanPath(List<MapPoint> kids, Player player, Policy p, IReadOnlyList<Fight> fights, string character, int act)
    {
        double max = player.Creature.MaxHp;
        var mons = fights.Where(r => r.Act == act + 1 && r.Type == "Monster").Select(r => r.Loss).ToList();
        double prior = p["pp_monster_loss"];
        // 角色專屬路線：先驗改用本角色本幕的典型普通戰損失（起始牌組弱的角色一開局就偏向事件／商店／營火）
        if (p["pp_char_prior"] > 0 && Risk(character, act, player) is { Length: > 2 } erp && erp[2] > 0)
            prior = erp[2];
        double L = (mons.Sum() + prior * 2) / (mons.Count + 2);
        var els = fights.Where(r => r.Act == act + 1 && r.Type == "Elite").Select(r => r.Loss).ToList();
        double LE = Math.Max(EliteMin ? 0.35 : p["pp_elite_min"], (els.Sum() + L * (CardValues.Multiplayer && p["mp_elite_mult"] > 0 ? Math.Min(p["pp_elite_mult"], p["mp_elite_mult"]) : p["pp_elite_mult"]) * 2) / (els.Count + 2));
        // 依角色 × 難度 × 幕的實測菁英風險（elite_risk.py 由完整跑局產生）：損失取較大者，死亡率另計懲罰
        double eliteDeath = 0;
        if (Risk(character, act, player) is { } er)
        {
            // 牌組強度修正：本局普通戰實測損失 ÷ 該角色典型損失，至少 2 場才算；強牌組降低菁英風險、弱牌組提高
            double f = 1;
            if (DeckStrength && er.Length > 2 && er[2] > 0 && mons.Count >= 2)
                f = Math.Clamp((mons.Sum() + er[2] * 2) / (mons.Count + 2) / er[2], 0.4, 2.0);
            LE = Math.Max(LE, er[0] * f);
            eliteDeath = Math.Min(1, er[1] * f);
        }

        double Fight(double hp, double loss, ref double v)
        {
            if (hp < p["pp_danger"]) v -= p["pp_danger_pen"] * (p["pp_danger"] - hp) / p["pp_danger"];
            return hp - loss;
        }
        int n = 0;
        // 本幕已打的菁英數：牌組強度代理，影響 Boss 死亡率
        int elites0 = els.Count;
        // Boss 死亡風險：base × decay^菁英數 × (1.5 − 入場 HP)，乘上懲罰（pp_boss_death_pen=0 關閉）
        double BossDeathPen(int ne, double hp) =>
            p["pp_boss_death_pen"] * p["pp_boss_death_base"] * Math.Pow(p["pp_boss_elite_decay"], ne) * (1.5 - Math.Clamp(hp, 0, 1));
        // 死亡機率：單場損失 ~ 常態(平均 loss, sd = pp_loss_sd × loss + 0.04)，損失 ≥ 目前 HP 即死亡。
        // 舊模型只扣平均損失，HP 15% 對平均 12% 的戰鬥會被當成安全；且死亡回傳 −100 + 沿途獎勵，讓「死前多拿獎勵」的路線較高分。
        bool deathModel = p["pp_death_model"] > 0;
        double DeathP(double hp, double loss)
        {
            double sd = p["pp_loss_sd"] * loss + 0.04;
            return Phi((loss - hp) / sd);
        }
        double Best(MapPoint m, double hp, double gold, int ne)
        {
            if (++n > 200000) return 0;
            if (deathModel && m.PointType is MapPointType.Monster or MapPointType.Unknown)
            {
                bool mon = m.PointType == MapPointType.Monster;
                double loss = L, pd = DeathP(hp, L) * (mon ? 1 : p["pp_unknown_fight"]);
                double v0 = 0;
                double hpAfter = mon ? Math.Max(hp - loss, 0.3 * hp) : Math.Max(hp - loss * p["pp_unknown_fight"], 0.5 * hp);
                if (hp < p["pp_danger"]) v0 -= p["pp_danger_pen"] * (p["pp_danger"] - hp) / p["pp_danger"] * (mon ? 1 : p["pp_unknown_fight"]);
                v0 += mon ? p["pp_v_card"] : p["pp_v_unknown"];
                double rest = m.Children.Count == 0 ? p["pp_w_hp_end"] * hpAfter - BossDeathPen(ne, hpAfter)
                    : m.Children.Max(c => Best(c, hpAfter, gold + (mon ? 15 : 0), ne));
                return -pd * p["pp_death_cost"] + (1 - pd) * (v0 + rest);
            }
            double v = 0;
            switch (m.PointType)
            {
                case MapPointType.Monster: hp = Fight(hp, L, ref v); v += p["pp_v_card"]; gold += 15; break;
                case MapPointType.Elite: ne++; v -= eliteDeath * p["pp_elite_death_pen"] * (1.5 - Math.Min(1, hp)); hp = Fight(hp, LE, ref v); v += p["pp_v_relic"] + p["pp_v_card"]; gold += 30; break;
                case MapPointType.Unknown: hp = Fight(hp, L * p["pp_unknown_fight"], ref v); v += p["pp_v_unknown"]; break;
                case MapPointType.RestSite: if (hp < p["rest_heal_below"] + 0.1) hp = Math.Min(1, hp + 0.3); else v += p["pp_v_upgrade"]; break;
                case MapPointType.Shop: v += p["pp_v_gold"] * gold; gold = 0; break;
                case MapPointType.Treasure: v += p["pp_v_relic"]; break;
                case MapPointType.Boss: return hp <= 0 ? -100 : p["pp_w_hp_end"] * hp - BossDeathPen(ne, hp);
            }
            if (hp <= 0) return deathModel ? -p["pp_death_cost"] : -100 + v;
            if (m.Children.Count == 0) return v + p["pp_w_hp_end"] * hp - BossDeathPen(ne, hp);
            return v + m.Children.Max(c => Best(c, hp, gold, ne));
        }
        double hp0 = player.Creature.CurrentHp / max;
        return kids.OrderByDescending(k => Best(k, hp0, player.Gold, elites0)).ThenBy(k => k.coord.col).First();
    }

    /// <summary>標準常態分布累積函數（Abramowitz–Stegun 7.1.26 近似）。</summary>
    static double Phi(double z)
    {
        double t = 1 / (1 + 0.3275911 * Math.Abs(z) / Math.Sqrt(2));
        double erf = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-z * z / 2);
        return z >= 0 ? 0.5 * (1 + erf) : 0.5 * (1 - erf);
    }

    /// <summary>休息處：血量低於門檻（Boss 前至少 80%）或沒有可升級的牌就休息，否則鍛造。</summary>
    /// <summary>休息處預估用：本局戰鬥紀錄與目前地圖點（模擬器在進房前設定；null 時預估規則不作用）。</summary>
    public static IReadOnlyList<Fight>? RestFights;
    public static MapPoint? RestPoint;

    /// <summary>從 m 的子節點走到下一個營火／Boss 前的平均戰鬥量（菁英算 2、問號 0.5）。</summary>
    static double FightsAhead(MapPoint m, Dictionary<MapPoint, double> memo)
    {
        if (memo.TryGetValue(m, out var v)) return v;
        double r = m.Children.Count == 0 ? 0
            : m.Children.Average(c => c.PointType is MapPointType.RestSite or MapPointType.Boss ? 0
                : (c.PointType switch { MapPointType.Monster => 1.0, MapPointType.Elite => 2.0, MapPointType.Unknown => 0.5, _ => 0 }) + FightsAhead(c, memo));
        return memo[m] = r;
    }

    public static RestSiteOption? RestPick(IReadOnlyList<RestSiteOption> opts, Player player, Policy p, bool preBoss, bool pathPlan)
    {
        double hpFrac = (double)player.Creature.CurrentHp / player.Creature.MaxHp;
        bool canUpgrade = player.Deck.Cards.Any(c => c.IsUpgradable);
        double baseHeal = p["rest_heal_below"] + p["rest_heal_act_step"] * (player.RunState?.CurrentActIndex ?? 0);
        double healBelow = pathPlan && preBoss ? Math.Max(baseHeal, 0.8) : baseHeal;
        if (preBoss && p["b8_rest"] > 0 && player.RunState is { } brs && brs.CurrentActIndex >= brs.Acts.Count - 1) healBelow = Math.Max(healBelow, p["b8_rest"]);
        healBelow = RelicRules.HealBelow(player, healBelow, preBoss);
        bool heal = hpFrac < healBelow || !canUpgrade;
        // 依本局本幕普通戰實測損失（牌組強度 × 幕）× 到下一個營火／Boss 前的戰鬥數，預估到時剩餘 HP；低於 rest_margin 就休息。
        // rest_loss_replace=1：非 Boss 前改由預估取代固定門檻（強牌組低血量也可鍛造）。
        if (p["rest_loss_k"] > 0 && RestFights != null && canUpgrade)
        {
            int act = player.RunState?.CurrentActIndex ?? 0;
            var mons = RestFights.Where(f => f.Act == act + 1 && f.Type == "Monster").Select(f => f.Loss).ToList();
            double L = (mons.Sum() + p["pp_monster_loss"] * 2) / (mons.Count + 2);
            double ahead = RestPoint != null ? FightsAhead(RestPoint, new Dictionary<MapPoint, double>()) : 3;
            bool low = hpFrac - p["rest_loss_k"] * L * ahead < p["rest_margin"];
            heal = p["rest_loss_replace"] > 0 && !(pathPlan && preBoss) ? low || hpFrac < 0.3 : heal || low;
        }
        RestSiteOption? pick = heal
            ? opts.OfType<HealRestSiteOption>().FirstOrDefault()
            : opts.OfType<SmithRestSiteOption>().FirstOrDefault();
        // 遺物給的休息處選項（Shovel 挖掘、Girya 舉重、孵蛋、烹飪）：原本只會休息或鍛造，這些遺物買了等於沒作用
        if (p["rest_relic_opts"] > 0)
        {
            RestSiteOption? Opt(string id) => opts.FirstOrDefault(o => o.OptionId == id && o.IsEnabled);
            if (heal) pick ??= Opt("MEND");
            else
            {
                int junk = player.Deck.Cards.Count(c => c.IsRemovable && RelicRules.RemoveScore(c, player) < 0.7);
                pick = Opt("HATCH") ?? Opt("DIG") ?? Opt("LIFT") ?? (junk >= 2 ? Opt("COOK") : null) ?? pick;
            }
        }
        return pick ?? opts.FirstOrDefault();
    }

    /// <summary>
    /// 商店：列出所有值得買的項目（卡＝選卡價值超過門檻的部分、移除、遺物、藥水），在目前金幣內列舉組合取總價值最高者，
    /// 回傳購買順序（先移除，再依價值由高到低）。
    /// </summary>
    public static List<(MerchantEntry e, BotSelector.Ctx ctx, string name)> ShopPlan(Player player, MerchantInventory inv, Policy p)
    {
        double threshold = p.PickThreshold(player);
        var items = new List<(MerchantEntry e, double v, BotSelector.Ctx ctx, string name)>();
        if (inv.CardRemovalEntry is { } rem && player.Deck.Cards.Any(c => RelicRules.RemoveScore(c, player) < 0.7))
            items.Add((rem, p["shop_remove_value"] * (RelicRules.Enabled && !RelicRules.OldRemove && player.Deck.Cards.Any(k => k.Type == CardType.Curse && k.IsRemovable) ? 2 : 1)
                + (RelicRules.Mago8Remove && player.Character.GetType().Name == "HoshoMago" ? 10 * Math.Max(0, player.Deck.Cards.Where(k => k.IsRemovable).Select(k => Policy.Mago8RemoveGain(k, player)).Where(x => !double.IsNaN(x)).DefaultIfEmpty(0).Max() - 0.04) : 0), BotSelector.Ctx.Remove, "remove"));
        // 金幣的機會成本：之後還有商店時，花在普通卡上的錢本可留給移除／遺物（打折的普通卡不再「只要過門檻就買」）
        double goldW = FutureShop(player) ? p["shop_gold_value"] : 0;
        foreach (var ce in inv.CardEntries.Where(e => e.CreationResult != null && !CardValues.IsExcluded(e.CreationResult.Card)))
        {
            double q = p.PickValue(ce.CreationResult!.Card, player, synergy: false) - threshold - goldW * ce.Cost;
            if (q > 0) items.Add((ce, q, BotSelector.Ctx.Reward, ce.CreationResult.Card.GetType().Name));
        }
        foreach (var re in inv.RelicEntries.Where(e => e.Model != null))
            items.Add((re, RelicValue(re.Model!, p, player.RunState?.CurrentActIndex ?? -1) - p["relic_cost"] * goldW * re.Cost, BotSelector.Ctx.Reward, re.Model!.GetType().Name));
        int freeSlots = player.MaxPotionCount - player.Potions.Count();
        foreach (var pe in inv.PotionEntries.Where(e => e.Model != null && !(p["potion_effect"] > 0 && PotionRules.UselessFor(e.Model, player))).OrderByDescending(e => PotionValue(e.Model!, p)).Take(Math.Max(0, freeSlots)))
            items.Add((pe, PotionValue(pe.Model!, p), BotSelector.Ctx.Reward, pe.Model!.GetType().Name));
        items = items.Where(x => x.v > 0).OrderByDescending(x => x.v).Take(14).ToList();
        int gold = player.Gold, bestMask = 0;
        // 留錢：之後還會遇到商店時，剩下的金幣能湊到下一次移除（每次移除漲價）就有價值；最後一間商店不留
        bool future = p["shop_reserve"] > 0 && (player.RunState?.CurrentActIndex ?? 0) >= (int)p["shop_reserve_act"] && FutureShop(player);
        bool junk = player.Deck.Cards.Count(c => RelicRules.RemoveScore(c, player) < 0.7) >= 2;
        int remCost = inv.CardRemovalEntry?.Cost ?? 100;
        int remIdx = items.FindIndex(x => x.name == "remove");
        double Reserve(int left, bool boughtRemove)
        {
            if (!future || !junk) return 0;
            int next = remCost + (boughtRemove ? (Ascension >= 6 ? 50 : 25) : 0);
            return p["shop_reserve"] * p["shop_remove_value"] * Math.Min(1.0, left / (double)Math.Max(1, next));
        }
        double bestV = Reserve(gold, false);
        // relic_member: MembershipCard halves every other price as soon as it is bought -> plan with it first
        int memIdx = p["relic_member"] > 0 ? items.FindIndex(x => x.name == "MembershipCard") : -1;
        for (int mask = 1; mask < 1 << items.Count; mask++)
        {
            int cost = 0; double v = 0;
            bool half = memIdx >= 0 && (mask >> memIdx & 1) != 0;
            for (int i = 0; i < items.Count; i++) if ((mask >> i & 1) != 0) { cost += half && i != memIdx ? (items[i].e.Cost + 1) / 2 : items[i].e.Cost; v += items[i].v; }
            if (cost > gold) continue;
            v += -RelicRules.SpendCost(player, cost, p) + Reserve(gold - cost, remIdx >= 0 && (mask >> remIdx & 1) != 0);
            if (v > bestV + 1e-9) { bestV = v; bestMask = mask; }
        }
        return Enumerable.Range(0, items.Count).Where(i => (bestMask >> i & 1) != 0)
            .OrderBy(i => i == memIdx ? -1 : items[i].name == "remove" ? 0 : 1).ThenByDescending(i => items[i].v)
            .Select(i => (items[i].e, items[i].ctx, items[i].name)).ToList();
    }

    /// <summary>合成用的特殊藥水：不丟棄。</summary>
    static readonly HashSet<string> KeepPotions = new() { "Tredecim" };

    /// <summary>
    /// 藥水欄滿又有藥水獎勵時：新藥水明顯比身上最差的一瓶好（potion_swap_margin）→ 回傳要丟棄的那瓶，否則 null（跳過獎勵）。
    /// </summary>
    public static PotionModel? PotionToReplace(Player player, PotionModel incoming, Policy p)
    {
        if (p["potion_swap"] <= 0 || player.HasOpenPotionSlots) return null;
        if (p["potion_effect"] > 0 && PotionRules.UselessFor(incoming, player)) return null;
        // Meruru crafts from her rack (lesser / normal / Catalyst): the measured table holds drinking values only, so her swaps keep the rarity rule
        double V(PotionModel x) => player.Character.GetType().Name == "HikamiMeruru" ? p["mer8_rack"] > 0 ? p["shop_potion_value"] * Policy.RackWorth(x) : PotionValueByRarity(x, p) : PotionValue(x, p);
        var worst = player.Potions.Where(x => !KeepPotions.Contains(x.GetType().Name)).OrderBy(V).FirstOrDefault();
        if (worst == null) return null;
        return V(incoming) > V(worst) + p["potion_swap_margin"] ? worst : null;
    }

    /// <summary>這間商店之後是否還會遇到商店：第一、二幕必有；第三幕看目前位置之後的路線上是否還有商店。</summary>
    public static bool FutureShop(Player player)
    {
        var run = player.RunState;
        if (run == null) return true;
        if (run.CurrentActIndex < 2) return true;
        var start = run.CurrentMapPoint;
        if (start == null) return false;
        var seen = new HashSet<MapPoint>();
        var stack = new Stack<MapPoint>(start.Children);
        while (stack.Count > 0)
        {
            var m = stack.Pop();
            if (!seen.Add(m)) continue;
            if (m.PointType == MapPointType.Shop) return true;
            foreach (var ch in m.Children) stack.Push(ch);
        }
        return false;
    }

    static EventOption? Opt(List<EventOption> opts, string suffix) => opts.FirstOrDefault(o => o.TextKey.EndsWith("." + suffix));

    static CardModel? OptCard(EventOption o) => o.HoverTips?.OfType<MegaCrit.Sts2.Core.HoverTips.CardHoverTip>().FirstOrDefault()?.Card;

    /// <summary>
    /// 依當下狀況的事件規則。回傳 null 表示交給學到的價值／隨機。
    /// - 給卡事件（AMALGAMATOR、BUGSLAYER）：比較選項提示框上的卡，選選卡價值高的
    /// - 回血事件：缺血多才回血（UNREST_SITE、TABLET_OF_TRUTH、ABYSSAL_BATHS、SPIRALING_WHIRLPOOL）
    /// - 扣血換東西：扣完血量太低就不換（ROOM_FULL_OF_CHEESE、TRASH_HEAP）
    /// - 模組事件 ANOMALOUS_LIBRARY：血量高才挑戰典獄長與看守
    /// - 跑局中沒出現過、沒有學到價值的事件：依效果寫的簡單規則
    /// - 第二頁之後：血量低時優先選收手／離開類選項，否則隨機
    /// </summary>
    static EventOption? SituationalEvent(string ev, List<EventOption> opts, Player player, Policy p, bool firstChoice)
    {
        double hp = player.Creature.CurrentHp, max = Math.Max(1, player.Creature.MaxHp), frac = hp / max, missing = max - hp;
        bool junk = player.Deck.Cards.Any(c => RelicRules.RemoveScore(c, player) < 0.7);
        switch (ev)
        {
            case "AMALGAMATOR":
            case "BUGSLAYER":
            {
                var withCard = opts.Select(o => (o, c: OptCard(o))).Where(x => x.c != null).ToList();
                return withCard.Count >= 2 ? withCard.OrderByDescending(x => p.PickValue(x.c!, player, synergy: false)).First().o : null;
            }
            case "UNREST_SITE":   // REST 完全回血但加詛咒；KILL 扣最大生命換遺物 → 幾乎滿血才 KILL
                return frac >= 0.85 ? Opt(opts, "KILL") ?? Opt(opts, "REST") : Opt(opts, "REST");
            case "TABLET_OF_TRUTH" when firstChoice:   // SMASH 回 20 血；幾乎滿血時回血沒用
                return missing >= 8 ? Opt(opts, "SMASH") : null;
            case "ROOM_FULL_OF_CHEESE":   // SEARCH 扣血換遺物；扣完 < 40% 改 GORGE
                return frac < 0.55 ? Opt(opts, "GORGE") : null;
            case "MANOSABA-ANOMALOUS_LIBRARY_EVENT":
                return frac >= 0.7 ? Opt(opts, "FIGHT") ?? Opt(opts, "LEAVE") : Opt(opts, "LEAVE");
            case "ABYSSAL_BATHS":
                return missing >= 0.25 * max ? Opt(opts, "ABSTAIN") : Opt(opts, "IMMERSE");
            case "SPIRALING_WHIRLPOOL":
                return frac < 0.5 ? Opt(opts, "DRINK") : Opt(opts, "OBSERVE");
            case "TRASH_HEAP":
                return frac >= 0.5 ? Opt(opts, "DIVE_IN") : Opt(opts, "GRAB");
            case "DOORS_OF_LIGHT_AND_DARK":
                return junk ? Opt(opts, "DARK") : Opt(opts, "LIGHT");
            case "SUNKEN_TREASURY":   // 第二個寶箱附帶貪婪詛咒
                return Opt(opts, "FIRST_CHEST");
            case "DROWNING_BEACON":
                return Opt(opts, "BOTTLE");
            case "THE_LANTERN_KEY":
                return frac >= 0.7 ? null : Opt(opts, "RETURN_THE_KEY");
            case "WAR_HISTORIAN_REPY":
                return Opt(opts, "UNLOCK_CHEST");
            case "WATERLOGGED_SCRIPTORIUM":
                return Opt(opts, "BLOODY_INK");
        }
        // 第二頁之後：血量低時選收手類選項
        if (!firstChoice && frac < 0.5)
            return opts.FirstOrDefault(o => o.TextKey.Contains("EXTRACT") || o.TextKey.Contains("GIVE_UP") || o.TextKey.Contains("LEAVE") || o.TextKey.EndsWith(".PROCEED"));
        return null;
    }

    /// <summary>選了之後會開戰的事件選項（直接 FIGHT，或像 DENSE_VEGETATION 的 REST 先回血再強制開戰）。</summary>
    public static bool LeadsToFight(string ev, string key) =>
        key.EndsWith(".FIGHT") || ev == "DENSE_VEGETATION" && key.EndsWith(".REST");

    /// <summary>
    /// 事件選項：排除會致死的選項；血量不足或本角色本幕菁英死亡率高時避開戰鬥選項；
    /// 第一次選擇時若有學到的選項價值就選最高者，否則隨機。combatEvents = 事件戰鬥會實際開打（模擬器 --no-event-fix 時為否）。
    /// </summary>
    public static EventOption? EventPick(string eventId, IReadOnlyList<EventOption> options, Player player, Policy p, string character, int act,
        bool firstChoice, System.Random rng, bool combatEvents = true)
    {
        var opts = options.ToList();
        var safe = opts.Where(o => o.WillKillPlayer == null || !o.WillKillPlayer(player)).ToList();
        if (safe.Count > 0) opts = safe;
        if (opts.Count == 0) return null;
        // relic_anc: the ancients offer three relics -> this character's measured value of each (event_values.json has one shared, noisy value per option)
        if (p["relic_anc"] > 0 && firstChoice && RelicCharValues != null && Ancients.Contains(eventId) && opts.Count(o => o.Relic != null) >= 2)
            return opts.OrderByDescending(o => o.Relic == null ? -99 : RelicPoints(character, o.Relic.GetType().Name + (p["pael_wing"] > 0 && o.Relic.GetType().Name == "PaelsWing" ? "Used" : "")) ?? 0).First();
        // 依當下狀況的事件規則（event_rules）：比較選項給的卡、依缺血量決定回血、沒學過的事件用簡單規則
        // 只用在沒有學到價值的事件（A10：覆蓋有資料的事件 −0.38±0.31，資料比手寫的血量判斷準）
        bool learned = EventValues != null && EventValues.Keys.Any(k => k.StartsWith(eventId + "|"));
        // ev_sit_override：逐條讓情境規則蓋過學到的值（bit1 給卡事件、2 UNREST_SITE、4 TABLET_OF_TRUTH、8 ROOM_FULL_OF_CHEESE）
        int bit = eventId switch { "AMALGAMATOR" or "BUGSLAYER" => 1, "UNREST_SITE" => 2, "TABLET_OF_TRUTH" => 4, "ROOM_FULL_OF_CHEESE" => 8, _ => 0 };
        if (bit != 0 && ((int)p["ev_sit_override"] & bit) != 0) learned = false;
        if (p["event_rules"] > 0 && (!learned || !firstChoice) &&SituationalEvent(eventId, opts, player, p, firstChoice) is { } sit) return sit;
        // 斷橋（SLIPPERY_BRIDGE）：「跨越」移除提示框上的那張牌（第一張從非基本牌隨機），「撐住」扣 3+N 生命換一張。
        // 那張牌值得留（選卡價值高於拿牌門檻）且撐住後血量仍 ≥ 50% → 撐住；否則跨越。每一頁都判斷（不只第一步）
        if (p["event_card_aware"] > 0 && eventId == "SLIPPERY_BRIDGE"
            && opts.FirstOrDefault(o => o.TextKey.EndsWith(".OVERCOME")) is { } over
            && opts.FirstOrDefault(o => o.TextKey.Contains(".HOLD_ON_")) is { } hold)
        {
            var card = over.HoverTips?.OfType<MegaCrit.Sts2.Core.HoverTips.CardHoverTip>().FirstOrDefault()?.Card;
            int loss = hold.WillKillPlayer != null && hold.WillKillPlayer(player) ? int.MaxValue : 4 + (hold.TextKey.Last() - '0');
            double hpAfter = (player.Creature.CurrentHp - Math.Min(loss, 999)) / (double)player.Creature.MaxHp;
            bool keep = card != null && p.PickValue(card, player, synergy: false) > p.PickThreshold(player);
            return keep && hpAfter >= 0.5 ? hold : over;
        }
        // 異常圖書館的典獄長戰：12/07 實測選 41 次死 35 次（進場平均 HP 62）→ 一律不打
        if (p["ev_library_avoid"] > 0 && eventId == "MANOSABA-ANOMALOUS_LIBRARY_EVENT" && opts.Count > 1)
        {
            var noFight = opts.Where(o => !o.TextKey.EndsWith(".FIGHT")).ToList();
            if (noFight.Count > 0) opts = noFight;
        }
        // 事件戰鬥選項（*.FIGHT）視同菁英：血量不足或本角色本幕菁英死亡率高時改選其他選項
        if (combatEvents && opts.Count > 1)
        {
            double hpFrac = (double)player.Creature.CurrentHp / player.Creature.MaxHp;
            double death = Risk(character, act, player) is { } er ? er[1] : 0.1;
            if (hpFrac < p["ev_fight_hp_min"] || death > p["ev_fight_death_max"])
            {
                var noFight = opts.Where(o => !o.TextKey.EndsWith(".FIGHT")).ToList();
                if (noFight.Count > 0) opts = noFight;
            }
        }
        // 事件戰鬥依牌組估損失（ev_fight_model）：事件戰損失 ≈ 比例 × 本幕普通戰實測平均損失（evg 試煉擬合：騎士 1.28、拳擊 0.88），
        // 打完預估 HP 比例低於 ev_fight_margin 就不選會開戰的選項
        if (p["ev_fight_model"] > 0 && RestFights != null && opts.Count > 1)
        {
            (string key, double ratio)? fx = eventId switch
            {
                "THE_LANTERN_KEY" => ("KEEP_THE_KEY", 1.28),
                "PUNCH_OFF" => ("I_CAN_TAKE_THEM", 0.88),
                _ => null
            };
            if (fx is { } f && opts.Any(o => o.TextKey.EndsWith("." + f.key)))
            {
                var mons = RestFights.Where(x => x.Act == act + 1 && x.Type == "Monster").Select(x => x.Loss).ToList();
                double L = (mons.Sum() + p["pp_monster_loss"] * 2) / (mons.Count + 2);
                double hpNow = (double)player.Creature.CurrentHp / player.Creature.MaxHp;
                if (hpNow -p["ev_fight_model"] * f.ratio * L < p["ev_fight_margin"])
                    opts = opts.Where(o => !o.TextKey.EndsWith("." + f.key)).ToList();
            }
        }
        var opt = opts[rng.Next(opts.Count)];
        if (p["cl_tinker"] > 0 && eventId == "TINKER_TIME" && opts.Any(o => ColorlessRules.TinkerRank(o.TextKey) < 99))
            return opts.OrderBy(o => ColorlessRules.TinkerRank(o.TextKey)).First();
        // measured options that come after a first page (the first page has only "go on")
        if (EventValues != null && (firstChoice || eventId is "MUSEUM_OF_TORTURE" or "WATERFALL_OF_OBVIOUS_SECRETS"))
        {
            // 學到的選項價值（event_values.py）：只在本事件有任何選項上榜時使用，未上榜選項視為 0
            // 情境值（event_ctx）：依血量比例 lo(<50%)／hi 學到的值優先，沒有再用整體值
            string bucket = (double)player.Creature.CurrentHp / Math.Max(1, player.Creature.MaxHp) < 0.5 ? "lo" : "hi";
            double? Val(EventOption o)
            {
                string k = eventId + "|" + o.TextKey.Split('.').Last();
                if (p["event_ctx"] > 0 && EventValues.TryGetValue(k + "|" + bucket, out var xc)) return xc;
                return EventValues.TryGetValue(k, out var x) ? x : null;
            }
            var known = opts.Select(o => (o, v: Val(o))).ToList();
            // 會接著強制開戰的選項：學到的價值是全角色平均，依本角色本幕典型普通戰損失（elite_risk 第三欄）扣分 → 起始牌組弱的角色避開
            if (p["ev_fight_char_w"] > 0 && Risk(character, act, player) is { Length: > 2 } er2)
            {
                double pen = p["ev_fight_char_w"] * Math.Max(0, er2[2] - 0.06) / 0.06;
                known = known.Select(k => (k.o, k.v is { } v && LeadsToFight(eventId, k.o.TextKey) ? v - pen : k.v)).ToList();
            }
            if (known.Any(k => k.v != null)) opt = known.OrderByDescending(k => k.v ?? 0).First().o;
        }
        return opt;
    }
}
