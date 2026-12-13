using manosaba.Characters.TonoHanna;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;

namespace manosaba.Characters.Common;

/// <summary>
/// 各角色在抽卡獎勵、商店、變化中共用卡的出現權重。
/// 原版流程：先抽稀有度，再從該稀有度的候選卡平均抽一張。這裡只改第二步：
/// 角色自己的卡權重固定為 1，共用卡（屬於 CommonCardPool）使用下列權重。
/// 例：某稀有度有 20 張角色卡、30 張共用卡，CommonWeight = 0.5 時共用卡占 15/(20+15) ≈ 43%（原本 60%）。
///
/// - CommonWeight：該角色所有共用卡的預設權重（1 = 與原版相同）。
/// - PerCard：個別共用卡的權重，優先於 CommonWeight。要完全排除請改用 <see cref="CommonCardExclusions"/>，
///   排除清單對所有途徑有效；權重只影響抽卡獎勵、商店、變化（戰鬥中隨機生成卡維持原版平均）。
/// 沒有設定的角色完全照原版抽（連亂數呼叫都相同）。
/// </summary>
public static class CommonCardWeights
{
    public sealed record PoolWeights(float CommonWeight, IReadOnlyDictionary<Type, float>? PerCard = null);

    private static readonly Dictionary<Type, PoolWeights> WeightsByPool = new()
    {
        // 2026-12 權重掃描（tools/card_balance/runs/hanna_common_weights）：0.25 比 1.0 平均分 +4.1±1.6、勝率 8%→14%。
        [typeof(TonoHannaCardPool)] = new(CommonWeight: 0.25f),
        // 2026-12 排除＋權重掃描＋重新評分選牌價值（runs/pool_rescore_*，對功能加入前配對）：
        // 可可 +9.1±2.5、亞里莎 +21.7±2.5；雪莉 -0.4±2.4（持平）。
        [typeof(global::manosaba.Characters.SawatariCoco.SawatariCocoCardPool)] = new(CommonWeight: 0.25f),
        [typeof(global::manosaba.Characters.ShitoAlisa.ShitoAlisaCardPool)] = new(CommonWeight: 0.25f),
        [typeof(global::manosaba.Characters.TachibanaSherry.TachibanaSherryCardPool)] = new(CommonWeight: 0.4f),

        // 範例（取消註解並調整數值即可生效）：
        // [typeof(TonoHannaCardPool)] = new(CommonWeight: 0.7f, PerCard: new Dictionary<Type, float>
        // {
        //     [typeof(Manosaba.Characters.Common.Cards.Boulders)] = 1.5f,
        // }),
    };

    public static float WeightFor(PoolWeights weights, CardModel card)
    {
        // 不能用 card.Pool 判斷：角色卡池也包含共用卡，Pool 會回傳第一個含有該卡的卡池（可能是某角色卡池）。
        if (!ModelDb.CardPool<CommonCardPool>().AllCardIds.Contains(card.Id))
            return 1f;

        if (weights.PerCard != null && weights.PerCard.TryGetValue(card.GetType(), out float perCard))
            return Math.Max(0f, perCard);

        return Math.Max(0f, weights.CommonWeight);
    }

    /// <summary>變化：以被變化卡的擁有者角色決定權重。</summary>
    public static CardModel? PickTransformCard(Rng rng, IEnumerable<CardModel> items, CardModel original)
    {
        Player? owner = original.Owner;
        return owner == null ? rng.NextItem(items) : PickCard(rng, items, owner);
    }

    /// <summary>取代 CardFactory 抽卡獎勵／商店最後的 rng.NextItem(items)。</summary>
    public static CardModel? PickCard(Rng rng, IEnumerable<CardModel> items, Player player)
    {
        if (!WeightsByPool.TryGetValue(player.Character.CardPool.GetType(), out PoolWeights? weights))
            return rng.NextItem(items);

        // 保持候選順序（原版順序是確定的），多人各端結果一致。
        CardModel[] candidates = items as CardModel[] ?? items.ToArray();
        if (candidates.Length == 0)
            return null;

        float total = candidates.Sum(c => WeightFor(weights, c));
        if (total <= 0f)
            return rng.NextItem(candidates);

        return rng.WeightedNextItem(candidates, c => c == null ? 0f : WeightFor(weights, c))
               ?? candidates[^1];
    }
}
