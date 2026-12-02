using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;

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
            h.Patch(m, prefix: pre);
    }

    /// <summary>目前選牌的 CardSelectCmd 入口名稱（例如 FromChooseACardScreen）。</summary>
    public static string Method = "";

    static void Pre(MethodBase __originalMethod, object[] __args)
    {
        Method = __originalMethod.Name;
        var prefs = __args.OfType<CardSelectorPrefs>().FirstOrDefault();
        bool hasPrefs = __args.Any(a => a is CardSelectorPrefs);
        Current = __originalMethod.Name switch
        {
            "FromHandForUpgrade" or "FromDeckForUpgrade" => Kind.Upgrade,
            "FromDeckForTransformation" => Kind.Transform,
            // 捨棄入口一律視為捨棄（例如 Gambling Chip 用自訂提示「捨棄任意張」，文字判斷不出來）
            "FromHandForDiscard" => Kind.Discard,
            _ when hasPrefs => Classify(prefs),
            _ => Kind.Other,
        };
        if (Current != Kind.Other) Seen++;
    }

    static Kind Classify(CardSelectorPrefs prefs)
    {
        string key = "", text = "";
        try { key = prefs.Prompt.LocEntryKey ?? ""; } catch { }
        try { text = prefs.Prompt.GetRawText() ?? ""; } catch { }
        string s = (key + " " + text).ToUpperInvariant();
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
