using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// 澤渡可可的裝備：頭飾／上衣／裙子／鞋子 4 個部位，同系列集滿 4 件觸發一次套裝獎勵（每場一次）：
/// 龐克 +5 力量、電幻 +5 敏捷、神秘 每回合 +2 能量、可愛 全體 10 中毒 + 10 燃燒。
/// 卡牌的部位／系列是 internal 屬性（EquipSlot、EquipSeries），以反射讀取。
/// </summary>
static class CocoRules
{
    static readonly Dictionary<Type, (string slot, string series)?> cache = new();

    public static (string slot, string series)? Equip(CardModel c)
    {
        var t = c.GetType();
        if (cache.TryGetValue(t, out var hit)) return hit;
        (string, string)? r = null;
        for (var b = t; b != null; b = b.BaseType)
        {
            if (b.Name != "EquipmentCardModel") continue;
            var f = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var slot = b.GetProperty("EquipSlot", f)?.GetValue(c)?.ToString();
            var series = b.GetProperty("EquipSeries", f)?.GetValue(c)?.ToString();
            if (slot != null && series != null) r = (slot, series);
            break;
        }
        cache[t] = r;
        return r;
    }

    static readonly string[] SlotPowers = { "EquipmentHeadwearSlotPower", "EquipmentTopSlotPower", "EquipmentSkirtSlotPower", "EquipmentShoesSlotPower" };
    static readonly string[] SlotNames = { "Headwear", "Top", "Skirt", "Shoes" };

    /// <summary>目前各部位裝備的系列（None／未裝備為 null）。</summary>
    public static Dictionary<string, string?> Equipped(Creature cr)
    {
        var d = new Dictionary<string, string?>();
        for (int i = 0; i < 4; i++)
        {
            var pw = cr.Powers.FirstOrDefault(p => p.GetType().Name == SlotPowers[i]);
            string? s = pw?.GetType().GetProperty("EquippedSeries")?.GetValue(pw)?.ToString();
            d[SlotNames[i]] = s is null or "None" || pw!.Amount <= 0 ? null : s;
        }
        return d;
    }

    static bool SetDone(Creature cr, string series)
    {
        var pw = cr.Powers.FirstOrDefault(p => p.GetType().Name == "EquipmentSetBonusPower");
        if (pw == null) return false;
        var m = pw.GetType().GetMethod("HasTriggered");
        if (m == null) return false;
        var en = m.GetParameters()[0].ParameterType;
        try { return (bool)m.Invoke(pw, new[] { Enum.Parse(en, series) })!; } catch { return false; }
    }

    /// <summary>
    /// 打出裝備牌的套裝進度價值：補齊套裝 → full；同系列已有 k 件且此部位空著／不同系列 → 依 k 小加分；
    /// 覆蓋掉主要系列（件數最多）的部位 → 扣分。
    /// </summary>
    public static double PlayBonus(CardModel c, Player player, double full)
    {
        if (full <= 0 || Equip(c) is not { } e) return 0;
        var cr = player.Creature;
        var eq = Equipped(cr);
        if (SetDone(cr, e.series)) return 0;
        int same = eq.Count(kv => kv.Key != e.slot && kv.Value == e.series);
        string? cur = eq.GetValueOrDefault(e.slot);
        if (cur == e.series) return 0;
        if (same == 3) return full;
        double v = full * 0.15 * same;
        if (cur != null)
        {
            int curCount = eq.Count(kv => kv.Value == cur);
            if (curCount > same + 1) v -= full * 0.15 * curCount;
        }
        return v;
    }

    /// <summary>選卡：牌組裡同系列已涵蓋的其他部位數（0..3），此部位尚未有同系列牌時才算。回傳 0..1。</summary>
    public static double PickBonus(CardModel c, Player player)
    {
        if (Equip(c) is not { } e) return 0;
        var slots = new HashSet<string>();
        bool dup = false;
        foreach (var k in player.Deck.Cards)
            if (Equip(k) is { } ke && ke.series == e.series)
            {
                if (ke.slot == e.slot) dup = true; else slots.Add(ke.slot);
            }
        if (dup) return 0;
        return slots.Count / 3.0;
    }

    // ---------- study 12/23 (coco_* switches in Policy.Spec) ----------
    public static bool IsCoco(Player? p) => p?.Character?.GetType().Name == "SawatariCoco";
    /// <summary>What a card gains when Live Stream mode is on: Need = unplayable without it, flat damage / block, damage per stack (PunkCatTop hits).</summary>
    public readonly record struct Dep(bool Need, double Dmg, double Block, double PerStack);
    public static readonly HashSet<string> LiveOnly = new() { "ShowerStream", "SimultaneousViewing" };
    public static bool LiveGiver(CardModel c) => c.GetType().Name == "ForMyOshi" || c.GetType().Name != "InfiniteMirror" && c.DynamicVars.ContainsKey("LiveStreamModePower");
    /// <summary>ForMyOshi: itself + the OnAir (1) it puts in the hand.</summary>
    public static int GiverCost(CardModel c) => Math.Max(0, c.EnergyCost.GetResolved()) + (c.GetType().Name == "ForMyOshi" ? 1 : 0);
    /// <summary>Extra turn-end damage of k more stacks on L over T turns (the stacks drop by 1 each turn).</summary>
    public static double LiveDamage(double L, double k, int T)
    {
        double s = 0;
        for (int t = 0; t < T; t++) s += Math.Max(0, L + k - t) - Math.Max(0, L - t);
        return s;
    }
    public static int RelicLevel(Player p) =>
        p.Relics.FirstOrDefault(r => r.GetType().Name == "LiveStreamingEquipment") is { } r && r.GetType().GetProperty("RelicLevel")?.GetValue(r) is int n ? n : 0;
    public static int AttackIntents(Creature e) =>
        e.Monster?.NextMove?.Intents.Count(i => i.IntentType.ToString() is "Attack" or "DeathBlow") ?? 0;

    static readonly Dictionary<string, int> Scores = new()
    {
        ["PunkCatHeadwear"] = 2000, ["PunkCatTop"] = 5000, ["PunkCatSkirt"] = 2000, ["PunkCatShoes"] = 1000,
        ["CybercatHeadwear"] = 5000, ["CybercatTop"] = 2000, ["CybercatSkirt"] = 1000, ["CybercatShoes"] = 2000,
        ["MysteriousCatHeadwear"] = 1000, ["MysteriousCatTop"] = 2000, ["MysteriousCatSkirt"] = 5000, ["MysteriousCatShoes"] = 2000,
        ["CutieCatsHeadwear"] = 2000, ["CutieCatsTop"] = 1000, ["CutieCatsSkirt"] = 2000, ["CutieCatsShoes"] = 5000,
    };
    static int ScoreOf(string series, string slot) => Scores.GetValueOrDefault(series + slot);
    static int Amt(Creature c, string n) => c.Powers.FirstOrDefault(p => p.GetType().Name == n)?.Amount ?? 0;

    /// <summary>Slots of a series that are worn, in the combat piles (composition only) or being played now, + 4D pocket stacks.</summary>
    static int Reach(string series, Player player, string? playedSlot = null)
    {
        if (SetDone(player.Creature, series)) return 0;
        var slots = Equipped(player.Creature).Where(kv => kv.Value == series).Select(kv => kv.Key).ToHashSet();
        if (playedSlot != null) slots.Add(playedSlot);
        if (player.PlayerCombatState is { } pcs)
            foreach (var k in pcs.Hand.Cards.Concat(pcs.DrawPile.Cards).Concat(pcs.DiscardPile.Cards))
                if (Equip(k) is { } e && e.series == series) slots.Add(e.slot);
        return slots.Count == 0 ? 0 : slots.Count + Amt(player.Creature, "FourDPocketPower");
    }
    public static bool CanComplete(CardModel c, Player player) => Equip(c) is { } e && Reach(e.series, player, e.slot) >= 4;

    /// <summary>Should a new piece replace the worn one: a set that can still be completed first, then the higher score.</summary>
    static bool Takes(Player player, string slot, string series)
    {
        string? cur = Equipped(player.Creature).GetValueOrDefault(slot);
        if (cur == null || cur == series) return true;
        bool a = Reach(series, player, slot) >= 4, b = Reach(cur, player, slot) >= 4;
        if (a != b) return a;
        return ScoreOf(series, slot) > ScoreOf(cur, slot);
    }

    /// <summary>Value of the score milestones the piece reaches (each once per combat): 3000 Dexterity 1, 6000 Strength 1, 10000 Majoka 20.</summary>
    public static double Milestones(CardModel c, Player player, double turns, Func<double, double, double> majokaValue)
    {
        if (Equip(c) is not { } e || !Takes(player, e.slot, e.series)) return 0;
        var eq = Equipped(player.Creature);
        int now = eq.Where(kv => kv.Value != null).Sum(kv => ScoreOf(kv.Value!, kv.Key));
        int after = now - (eq.GetValueOrDefault(e.slot) is { } cur ? ScoreOf(cur, e.slot) : 0) + ScoreOf(e.series, e.slot);
        int high = now;
        if (player.Creature.Powers.FirstOrDefault(p => p.GetType().Name == "EquipmentScorePower") is { } sp
            && sp.GetType().GetProperty("HighestScoreThisCombat")?.GetValue(sp) is int h) high = Math.Max(high, h);
        double v = 0;
        if (high < 3000 && after >= 3000) v += 0.25 * turns;
        if (high < 6000 && after >= 6000) v += 0.25 * turns;
        if (high < 10000 && after >= 10000) v += majokaValue(Amt(player.Creature, "MajokaPower"), 20);
        // progress toward the next milestone
        int next = high < 3000 ? 3000 : high < 6000 ? 6000 : high < 10000 ? 10000 : 0;
        if (next > 0 && after > high && after < next) v += 0.1 * turns * (after - high) / next;
        return v;
    }

    /// <summary>The outfit choice screen (new piece token / worn piece token): the token to pick, null = not that screen.</summary>
    public static CardModel? PickOutfit(List<CardModel> options, Player player)
    {
        if (options.Count != 2 || !options.All(o => o.GetType().BaseType?.Name == "EquipmentPieceTokenModel")) return null;
        string n = options[0].GetType().Name.Replace("Token", "");
        foreach (var s in new[] { "PunkCat", "Cybercat", "MysteriousCat", "CutieCats" })
            if (n.StartsWith(s))
                return Takes(player, n[s.Length..] == "Pants" ? "Skirt" : n[s.Length..], s) ? options[0] : options[1];
        return null;
    }
}
