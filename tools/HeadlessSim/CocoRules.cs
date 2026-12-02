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
}
