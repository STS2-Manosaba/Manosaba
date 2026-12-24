using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// 選牌用途：遊戲在 CardSelectorPrefs.Prompt 標明這次選牌是要消耗、捨棄、移除、變化、升級還是其他，
/// 但 ICardSelector.GetSelectedCards 收不到。這裡用 Harmony 在 CardSelectCmd 各入口記下用途，供 BotSelector 判斷要選最好還是最差的牌。
/// 自訂提示（卡牌自己的 selectionScreenPrompt）以英文文字判斷關鍵字。
/// </summary>
static class SelectIntent
{
    public enum Kind { Other, Exhaust, Discard, Remove, Transform, Upgrade }
    public static Kind Current = Kind.Other;
    public static int Seen;

    public static void Install()
    {
        var h = new Harmony("manosaba.headless.selectintent");
        var pre = new HarmonyMethod(typeof(SelectIntent), nameof(Pre));
        foreach (var m in typeof(CardSelectCmd).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name.StartsWith("From")))
            h.Patch(m, prefix: pre, postfix: m.Name == "FromHandForDiscard" ? new HarmonyMethod(typeof(SelectIntent), nameof(PostDiscard)) : null);
    }

    /// <summary>目前選牌的 CardSelectCmd 入口名稱（例如 FromChooseACardScreen）。</summary>
    public static string Method = "";

    /// <summary>目前附魔選牌的附魔 Id（FromDeckForEnchantment；遊戲內由附魔畫面設定），其他入口為 null。</summary>
    public static string? Enchantment;

    /// <summary>Class name of the card / relic / power / potion that asks (FromHand, FromHandForDiscard, FromHandForUpgrade), else "".</summary>
    public static string Source = "";

    /// <summary>
    /// 附魔適配度：依附魔效果挑對象，不只看卡牌品質。
    /// 每次打出都生效的附魔（加傷害、加格擋、完美契合…）放在常打的牌；能力牌與消耗牌每場只打一次，價值低。
    /// 開場自動打出／固有保留適合能力牌；失去消耗只對消耗牌有效。
    /// </summary>
    public static double EnchantFit(string? enchant, CardModel c)
    {
        double q = CardValues.Quality(c);
        if (enchant == null) return CardValues.UpgradePriority(c);
        bool power = c.Type == CardType.Power;
        bool exhaust = c.Keywords.Contains(CardKeyword.Exhaust);
        double plays = power || exhaust ? 1 : 3;                 // 每場預期打出次數（粗估）
        double dmg = Policy.Var(c, "Damage") * Math.Max(1, Policy.Var(c, "Repeat"));
        double blk = Policy.Var(c, "Block");
        int cost = c.EnergyCost.CostsX ? 2 : c.EnergyCost.Canonical;
        string e = enchant.ToUpperInvariant();
        double fit = e switch
        {
            _ when e.Contains("PERFECT_FIT") => power || exhaust ? -5 : q * 2 + (cost <= 1 ? 0.5 : 0),   // 洗牌時置頂：要反覆抽到的牌
            _ when e.Contains("IMBUED") => power ? q * 3 : c.Type == CardType.Attack || blk > 0 ? q : -1,  // 開場自動打出
            _ when e.Contains("ROYALLY_APPROVED") => power ? q * 2.5 : q * 1.2,                           // 固有＋保留
            _ when e.Contains("SOULS_POWER") => exhaust ? q * 3 : -5,                                      // 失去消耗
            _ when e.Contains("SHARP") || e.Contains("INSTINCT") || e.Contains("MOMENTUM") || e.Contains("VIGOROUS")
                   || e.Contains("CORRUPTED") || e.Contains("INKY") =>
                c.Type == CardType.Attack ? plays * (1 + dmg / 10) * Math.Max(1, Policy.Var(c, "Repeat")) : -5,
            _ when e.Contains("NIMBLE") || e.Contains("GOOPY") => blk > 0 ? plays * (1 + blk / 8) : -5,
            _ when e.Contains("ADROIT") || e.Contains("SWIFT") || e.Contains("SOWN") || e.Contains("STEADY") => plays + q,
            _ when e.Contains("SLITHER") || e.Contains("SLUMBERING") => cost >= 2 ? cost + q : -2,
            _ when e.Contains("TEZCATARA") => cost + q,
            _ => CardValues.UpgradePriority(c),
        };
        return fit;
    }

    // FromHandForDiscard calls FromHand before its first await: the inner call must keep the discard intent (GamblingChip threw
    // away the best cards because the inner prefix reset it to Other)
    static bool _inDiscard;
    static void PostDiscard() => _inDiscard = false;

    /// <summary>Class name of the model whose effect asks (top of the choice context: the potion / card being resolved), else "".</summary>
    public static string Asker = "";

    static void Pre(MethodBase __originalMethod, object[] __args)
    {
        Asker = __args.OfType<MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext>().FirstOrDefault()?.LastInvolvedModel?.GetType().Name ?? "";
        Method = __originalMethod.Name;
        Source = __args.OfType<AbstractModel>().LastOrDefault()?.GetType().Name ?? "";
        Enchantment = __args.OfType<EnchantmentModel>().FirstOrDefault()?.Id.Entry;
        var prefs = __args.OfType<CardSelectorPrefs>().FirstOrDefault();
        bool hasPrefs = __args.Any(a => a is CardSelectorPrefs);
        Current = __originalMethod.Name switch
        {
            "FromHandForUpgrade" or "FromDeckForUpgrade" => Kind.Upgrade,
            "FromDeckForTransformation" => Kind.Transform,
            // 捨棄入口一律視為捨棄（例如 Gambling Chip 用自訂提示「捨棄任意張」，文字判斷不出來）
            "FromHandForDiscard" => Kind.Discard,
            "FromHand" when _inDiscard => Kind.Discard,
            _ when hasPrefs => Classify(prefs),
            _ => Kind.Other,
        };
        if (__originalMethod.Name == "FromHandForDiscard") _inDiscard = true;
        if (Current != Kind.Other) Seen++;
    }

    static Kind Classify(CardSelectorPrefs prefs)
    {
        string key = "", text = "";
        try { key = prefs.Prompt.LocEntryKey ?? ""; } catch { }
        try { text = prefs.Prompt.GetRawText() ?? ""; } catch { }
        string s = (key + " " + text).ToUpperInvariant();
        // the raw text is in the player's language: prompts without a telling key are recognised by the card's own key (same result as the English text)
        if (key.StartsWith("PURITY.") || key.StartsWith("ASHWATER.")) return Kind.Exhaust;
        if (key.Contains("WHEEL_OF_FORTUNE.") || key.Contains("JUGGLING.")) return Kind.Discard;
        if (key.Contains("MIRIA_PUPPET.") || key.StartsWith("GUARDS.") || key.StartsWith("CLAWS.")) return Kind.Transform;
        if (key.Contains("SEWING.")) return Kind.Upgrade;
        if (s.Contains("TO_EXHAUST") || s.Contains("EXHAUST")) return Kind.Exhaust;
        if (s.Contains("TO_DISCARD") || s.Contains("DISCARD")) return Kind.Discard;
        // 洗回抽牌堆再抽（WHEEL_OF_FORTUNE）＝換牌：交出最差的
        if (s.Contains("SHUFFLE")) return Kind.Discard;
        if (s.Contains("TO_REMOVE") || s.Contains("REMOVE")) return Kind.Remove;
        if (s.Contains("TO_TRANSFORM") || s.Contains("TRANSFORM")) return Kind.Transform;
        if (s.Contains("TO_UPGRADE") || s.Contains("UPGRADE")) return Kind.Upgrade;
        return Kind.Other;
    }
}
