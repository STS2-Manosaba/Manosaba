using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// 體系選卡（預設開，--no-archetype 關）：以卡牌的 ExtraHoverTips（引用的能力、衍生卡、機制）與卡牌標籤當「機制標記」，
/// 同一角色卡池中共用標記的卡視為同一體系；選卡時牌組已有越多同體系的卡，候選卡加分越多（遞減）。
/// 標記在卡池中太普遍（＞35% 的卡）或太罕見（＜2 張）時不算體系。Mago 塔羅的「牌組內有搭檔才加強」另以明確搭檔表處理。
/// 原版與 mod 角色共用同一規則，不需逐角色手寫。
/// </summary>
static class Archetype
{
    // A0 配對驗證：v1（影響拿不拿）−4.78±1.42、v2（只影響選哪張）−2.72±1.26 → 預設關，--archetype 開
    public static bool Enabled = false;

    static readonly Dictionary<string, HashSet<string>> Tokens = new();      // 卡牌類別名 → 標記
    static readonly Dictionary<string, HashSet<string>> Valid = new();       // 角色 → 有效體系標記

    // Mago 塔羅搭檔（見 Manosaba/Characters/HoshoMago/Cards/MajorArcana.cs）：同一組的卡互為搭檔
    static readonly string[][] TarotGroups =
    {
        new[] { "TheFool", "TheWorld" }, new[] { "TheEmpress", "TheEmperor" }, new[] { "TheLovers", "TheDevil" },
        new[] { "TheChariot", "Strength" }, new[] { "TheHermit", "TheMoon", "TheHighPriestess" },
        new[] { "WheelOfFortune", "TheHangedMan" }, new[] { "Justice", "Temperance" }, new[] { "Death", "TheMagician" },
        new[] { "TheTower", "Death" }, new[] { "TheSun", "TheMoon", "TheStar" },
        new[] { "Judgement", "TheHierophant", "TheHighPriestess", "Justice" },
    };

    static HashSet<string> TokensOf(CardModel c)
    {
        var name = c.GetType().Name;
        if (Tokens.TryGetValue(name, out var t)) return t;
        t = new HashSet<string>();
        try
        {
            foreach (var tip in c.HoverTips)
            {
                if (tip.CanonicalModel is { } m) t.Add(m.GetType().Name);          // 能力、衍生卡等模型
                else if (!new[] { "BLOCK", "ENERGY", "EXHAUST", "ETHEREAL", "RETAIN", "INNATE" }.Any(g => tip.Id.Contains(g, StringComparison.OrdinalIgnoreCase))) t.Add(tip.Id); // 其他機制（關鍵字、靜態說明）
            }
        }
        catch { }
        foreach (var tag in c.Tags) if (tag is not (CardTag.Strike or CardTag.Defend)) t.Add("tag:" + tag);
        for (int i = 0; i < TarotGroups.Length; i++) if (TarotGroups[i].Contains(name)) t.Add("tarot:" + i);
        Tokens[name] = t;
        return t;
    }

    static HashSet<string> ValidFor(CharacterModel ch)
    {
        var key = ch.GetType().Name;
        if (Valid.TryGetValue(key, out var v)) return v;
        var pool = ch.CardPool.AllCards.Where(c => !CardValues.IsExcluded(c)).ToList();
        var count = new Dictionary<string, int>();
        foreach (var c in pool) foreach (var t in TokensOf(c)) count[t] = count.GetValueOrDefault(t) + 1;
        v = count.Where(kv => kv.Key.StartsWith("tarot:") || (kv.Value >= 2 && kv.Value <= 0.35 * pool.Count)).Select(kv => kv.Key).ToHashSet();
        Valid[key] = v;
        return v;
    }

    /// <summary>候選卡與牌組（不含基本牌）共用有效體系標記的卡數 k（塔羅搭檔算 2）；回傳 1 − 0.6^k（遞減，最多趨近 1）。</summary>
    public static double Bonus(CardModel c, Player player)
    {
        if (!Enabled) return 0;
        var valid = ValidFor(player.Character);
        var mine = TokensOf(c).Where(valid.Contains).ToHashSet();
        if (mine.Count == 0) return 0;
        double k = 0;
        foreach (var d in player.Deck.Cards)
        {
            if (d.Rarity == CardRarity.Basic || d.GetType() == c.GetType()) continue;
            var shared = TokensOf(d).Where(mine.Contains).ToList();
            if (shared.Count == 0) continue;
            k += shared.Any(s => s.StartsWith("tarot:")) ? 2 : 1;
        }
        return 1 - Math.Pow(0.6, k);
    }

    /// <summary>除錯：列出角色的有效體系標記與各自的卡。</summary>
    public static IEnumerable<string> Describe(CharacterModel ch)
    {
        var valid = ValidFor(ch);
        var pool = ch.CardPool.AllCards.Where(c => !CardValues.IsExcluded(c)).ToList();
        foreach (var t in valid.OrderBy(x => x))
            yield return $"{t}: {string.Join(", ", pool.Where(c => TokensOf(c).Contains(t)).Select(c => c.GetType().Name))}";
    }
}
