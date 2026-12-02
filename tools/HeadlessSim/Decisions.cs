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

    /// <summary>Shop/selection relic value: base shop_relic_value plus learned delta (relic_learn_w per 5 score points).</summary>
    public static double RelicValue(RelicModel r, Policy p)
    {
        double v = p["shop_relic_value"];
        if (RelicValues != null && RelicValues.TryGetValue(r.GetType().Name, out var d)) v += p["relic_learn_w"] * d / 5;
        return v;
    }

    /// <summary>Shop potion value: base shop_potion_value scaled by rarity when potion_rarity is on.</summary>
    public static double PotionValue(PotionModel m, Policy p) =>
        p["shop_potion_value"] * (p["potion_rarity"] > 0 ? m.Rarity switch { PotionRarity.Rare => 1.8, PotionRarity.Uncommon => 1.35, _ => 1.0 } : 1.0);
    /// <summary>--elite-min：菁英損失下限 0.35。</summary>
    public static bool EliteMin;
    /// <summary>--deck-strength（A10 驗證 −2.17±0.80，預設關）。</summary>
    public static bool DeckStrength;

    static double[]? Risk(string character, int act) =>
        EliteRisk != null && EliteRisk.TryGetValue($"{character}|{(Ascension >= 5 ? 10 : 0)}|{act + 1}", out var er) ? er : null;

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
        if (p["pp_char_prior"] > 0 && Risk(character, act) is { Length: > 2 } erp && erp[2] > 0)
            prior = erp[2];
        double L = (mons.Sum() + prior * 2) / (mons.Count + 2);
        var els = fights.Where(r => r.Act == act + 1 && r.Type == "Elite").Select(r => r.Loss).ToList();
        double LE = Math.Max(EliteMin ? 0.35 : p["pp_elite_min"], (els.Sum() + L * p["pp_elite_mult"] * 2) / (els.Count + 2));
        // 依角色 × 難度 × 幕的實測菁英風險（elite_risk.py 由完整跑局產生）：損失取較大者，死亡率另計懲罰
        double eliteDeath = 0;
        if (Risk(character, act) is { } er)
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
        double Best(MapPoint m, double hp, double gold, int ne)
        {
            if (++n > 200000) return 0;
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
            if (hp <= 0) return -100 + v;
            if (m.Children.Count == 0) return v + p["pp_w_hp_end"] * hp - BossDeathPen(ne, hp);
            return v + m.Children.Max(c => Best(c, hp, gold, ne));
        }
        double hp0 = player.Creature.CurrentHp / max;
        return kids.OrderByDescending(k => Best(k, hp0, player.Gold, elites0)).ThenBy(k => k.coord.col).First();
    }

    /// <summary>休息處：血量低於門檻（Boss 前至少 80%）或沒有可升級的牌就休息，否則鍛造。</summary>
    public static RestSiteOption? RestPick(IReadOnlyList<RestSiteOption> opts, Player player, Policy p, bool preBoss, bool pathPlan)
    {
        double hpFrac = (double)player.Creature.CurrentHp / player.Creature.MaxHp;
        bool canUpgrade = player.Deck.Cards.Any(c => c.IsUpgradable);
        double healBelow = pathPlan && preBoss ? Math.Max(p["rest_heal_below"], 0.8) : p["rest_heal_below"];
        healBelow = RelicRules.HealBelow(player, healBelow, preBoss);
        RestSiteOption? pick = hpFrac < healBelow || !canUpgrade
            ? opts.OfType<HealRestSiteOption>().FirstOrDefault()
            : opts.OfType<SmithRestSiteOption>().FirstOrDefault();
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
            items.Add((rem, p["shop_remove_value"] * (RelicRules.Enabled && !RelicRules.OldRemove && player.Deck.Cards.Any(k => k.Type == CardType.Curse && k.IsRemovable) ? 2 : 1), BotSelector.Ctx.Remove, "remove"));
        foreach (var ce in inv.CardEntries.Where(e => e.CreationResult != null && !CardValues.IsExcluded(e.CreationResult.Card)))
        {
            double q = p.PickValue(ce.CreationResult!.Card, player, synergy: false) - threshold;
            if (q > 0) items.Add((ce, q, BotSelector.Ctx.Reward, ce.CreationResult.Card.GetType().Name));
        }
        foreach (var re in inv.RelicEntries.Where(e => e.Model != null))
            items.Add((re, RelicValue(re.Model!, p), BotSelector.Ctx.Reward, re.Model!.GetType().Name));
        int freeSlots = player.MaxPotionCount - player.Potions.Count();
        foreach (var pe in inv.PotionEntries.Where(e => e.Model != null).OrderByDescending(e => PotionValue(e.Model!, p)).Take(Math.Max(0, freeSlots)))
            items.Add((pe, PotionValue(pe.Model!, p), BotSelector.Ctx.Reward, pe.Model!.GetType().Name));
        items = items.Where(x => x.v > 0).OrderByDescending(x => x.v).Take(14).ToList();
        int gold = player.Gold, bestMask = 0;
        double bestV = 0;
        for (int mask = 1; mask < 1 << items.Count; mask++)
        {
            int cost = 0; double v = 0;
            for (int i = 0; i < items.Count; i++) if ((mask >> i & 1) != 0) { cost += items[i].e.Cost; v += items[i].v; }
            if (cost <= gold && v - RelicRules.SpendCost(player, cost, p) > bestV + 1e-9) { bestV = v - RelicRules.SpendCost(player, cost, p); bestMask = mask; }
        }
        return Enumerable.Range(0, items.Count).Where(i => (bestMask >> i & 1) != 0)
            .OrderBy(i => items[i].name == "remove" ? 0 : 1).ThenByDescending(i => items[i].v)
            .Select(i => (items[i].e, items[i].ctx, items[i].name)).ToList();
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
        // 事件戰鬥選項（*.FIGHT）視同菁英：血量不足或本角色本幕菁英死亡率高時改選其他選項
        if (combatEvents && opts.Count > 1)
        {
            double hpFrac = (double)player.Creature.CurrentHp / player.Creature.MaxHp;
            double death = Risk(character, act) is { } er ? er[1] : 0.1;
            if (hpFrac < p["ev_fight_hp_min"] || death > p["ev_fight_death_max"])
            {
                var noFight = opts.Where(o => !o.TextKey.EndsWith(".FIGHT")).ToList();
                if (noFight.Count > 0) opts = noFight;
            }
        }
        var opt = opts[rng.Next(opts.Count)];
        if (EventValues != null && firstChoice)
        {
            // 學到的選項價值（event_values.py）：只在本事件有任何選項上榜時使用，未上榜選項視為 0
            var known = opts.Select(o => (o, v: EventValues.TryGetValue(eventId + "|" + o.TextKey.Split('.').Last(), out var x) ? (double?)x : null)).ToList();
            // 會接著強制開戰的選項：學到的價值是全角色平均，依本角色本幕典型普通戰損失（elite_risk 第三欄）扣分 → 起始牌組弱的角色避開
            if (p["ev_fight_char_w"] > 0 && Risk(character, act) is { Length: > 2 } er2)
            {
                double pen = p["ev_fight_char_w"] * Math.Max(0, er2[2] - 0.06) / 0.06;
                known = known.Select(k => (k.o, k.v is { } v && LeadsToFight(eventId, k.o.TextKey) ? v - pen : k.v)).ToList();
            }
            if (known.Any(k => k.v != null)) opt = known.OrderByDescending(k => k.v ?? 0).First().o;
        }
        return opt;
    }
}
