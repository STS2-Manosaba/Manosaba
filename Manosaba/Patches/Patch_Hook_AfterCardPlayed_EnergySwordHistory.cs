using System.Threading.Tasks;
using HarmonyLib;
using Manosaba.Combat;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Hooks;

namespace Manosaba.Patches;

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed))]
public static class Patch_Hook_AfterCardPlayed_EnergySwordHistory
{
    [HarmonyPostfix]
    private static Task Postfix(Task __result, ICombatState combatState, CardPlay cardPlay) =>
        RecordAfterPlay(__result, combatState, cardPlay);

    private static async Task RecordAfterPlay(Task originalTask, ICombatState combatState, CardPlay cardPlay)
    {
        await originalTask;
        EnergySwordHistory.RecordPowerCardPlayed(combatState, cardPlay.Card);
    }
}
