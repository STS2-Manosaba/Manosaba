using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using manosaba.Characters.Common;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.Patches;

/// <summary>
/// 依 <see cref="CommonCardWeights"/> 加權挑卡：把 CardFactory 下列方法最後的 rng.NextItem(items)
/// 換成加權版本，稀有度判定與候選清單維持原版。
/// - CreateForReward（私有，抽卡獎勵）與兩個 CreateForMerchant（商店）：第 0 個參數是 Player。
/// - 兩個 CreateRandomCardForTransform（變化）：第 0 個參數是被變化的 CardModel，以其擁有者決定權重。
/// </summary>
[HarmonyPatch]
public static class Patch_CardFactory_CommonCardWeights
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        MethodBase?[] targets =
        [
            AccessTools.Method(typeof(CardFactory), "CreateForReward",
                [typeof(Player), typeof(IEnumerable<CardModel>), typeof(CardCreationOptions)]),
            // 正式版 (player, options, type/rarity)；beta 多一個 blacklist 參數 (player, options, blacklist, type/rarity)。
            AccessTools.Method(typeof(CardFactory), nameof(CardFactory.CreateForMerchant),
                [typeof(Player), typeof(IEnumerable<CardModel>), typeof(CardType)])
            ?? AccessTools.Method(typeof(CardFactory), nameof(CardFactory.CreateForMerchant),
                [typeof(Player), typeof(IEnumerable<CardModel>), typeof(IEnumerable<CardModel>), typeof(CardType)]),
            AccessTools.Method(typeof(CardFactory), nameof(CardFactory.CreateForMerchant),
                [typeof(Player), typeof(IEnumerable<CardModel>), typeof(CardRarity)])
            ?? AccessTools.Method(typeof(CardFactory), nameof(CardFactory.CreateForMerchant),
                [typeof(Player), typeof(IEnumerable<CardModel>), typeof(IEnumerable<CardModel>), typeof(CardRarity)]),
            AccessTools.Method(typeof(CardFactory), nameof(CardFactory.CreateRandomCardForTransform),
                [typeof(CardModel), typeof(bool), typeof(Rng)]),
            AccessTools.Method(typeof(CardFactory), nameof(CardFactory.CreateRandomCardForTransform),
                [typeof(CardModel), typeof(IEnumerable<CardModel>), typeof(bool), typeof(Rng)]),
        ];

        foreach (MethodBase? target in targets)
        {
            if (target != null)
                yield return target;
            else
                Log.Warn("[CommonCardWeights] A CardFactory target method was not found; weights skip it.");
        }
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        MethodInfo nextItem = AccessTools.Method(typeof(Rng), nameof(Rng.NextItem)).MakeGenericMethod(typeof(CardModel));
        bool isTransform = original.GetParameters()[0].ParameterType == typeof(CardModel);
        MethodInfo pick = isTransform
            ? AccessTools.Method(typeof(CommonCardWeights), nameof(CommonCardWeights.PickTransformCard))
            : AccessTools.Method(typeof(CommonCardWeights), nameof(CommonCardWeights.PickCard));

        int replaced = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if (instruction.Calls(nextItem))
            {
                // 堆疊：rng, items → 追加第 0 個參數（Player 或被變化的卡）後呼叫加權版本。
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return new CodeInstruction(OpCodes.Call, pick);
                replaced++;
                continue;
            }

            yield return instruction;
        }

        if (replaced != 1)
            Log.Warn($"[CommonCardWeights] Expected 1 Rng.NextItem call in CardFactory.{original.Name}, replaced {replaced}.");
    }
}
