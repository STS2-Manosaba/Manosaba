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
