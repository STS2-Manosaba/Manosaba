using manosaba.Characters.TonoHanna;
using Manosaba.Characters.Common.Cards;
using MegaCrit.Sts2.Core.Models;

namespace manosaba.Characters.Common;

/// <summary>
/// 各角色卡池要排除的共用卡。被排除的卡不會進入該角色的卡池，
/// 因此抽卡獎勵、商店、變化、戰鬥中隨機生成等所有讀取角色卡池的途徑都拿不到。
/// 卡牌效果直接建立的卡（例如 ModelDb.Card&lt;PicnicTime&gt;()）不受影響。
/// 處刑卡是一個系列，彼此有連動：建議同進退，要排除就整組排除，不要只拿掉其中幾張。
/// 新增排除：在對應角色的集合加入卡牌類別；新角色則新增一筆 [typeof(XxxCardPool)] 項目。
/// </summary>
public static class CommonCardExclusions
{
    private static readonly Dictionary<Type, HashSet<Type>> ExcludedByPool = new()
    {
        // 依 hanna_pool_v2 模擬中被選比例極低的共用卡，經開發者確認。
        [typeof(TonoHannaCardPool)] =
        [
            typeof(Alibi),
            typeof(GuiltConclusive),
            typeof(Prepare),
            typeof(HouseKeeping),
            typeof(FortuneTelling),
            typeof(CulpritVerdict),
            typeof(Prison),
            typeof(Wall),
        ],
    };

    public static bool IsExcluded<TPool>(CardModel card) where TPool : CardPoolModel
        => IsExcluded(typeof(TPool), card);

    /// <summary>characterPoolType：角色卡池型別（例如 player.Character.CardPool.GetType()）。</summary>
    public static bool IsExcluded(Type characterPoolType, CardModel card)
    {
        return ExcludedByPool.TryGetValue(characterPoolType, out HashSet<Type>? excluded)
            && excluded.Contains(card.GetType());
    }

    /// <summary>角色卡池的 GenerateAllCards 使用：共用卡扣掉該角色的排除清單。</summary>
    public static CardModel[] CommonCardsFor<TPool>() where TPool : CardPoolModel
    {
        return ModelDb.CardPool<CommonCardPool>().AllCards
            .Where(card => !IsExcluded<TPool>(card))
            .ToArray();
    }
}
