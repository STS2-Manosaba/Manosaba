using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using System.Linq;
using System.Reflection;

namespace Manosaba.Patches;

/// <summary>
/// While a player takes an extra turn, a teammate who takes no part can still drink a potion with a card choice. The choice un-ends the
/// teammate's turn, but the end-turn button stays disabled for them, so the fight never goes on. The beta (0.115) has this check itself
/// (CombatManager.CanUnEndTurn, UndoReadyToEndTurn is gone there), so the patch applies only to versions without it.
/// </summary>
[HarmonyPatch]
public static class Patch_CombatManager_KeepEndedTurnInExtraTurn
{
    private static MethodBase? Target =>
        typeof(CombatManager).GetMethod("CanUnEndTurn") == null
            ? typeof(CombatManager).GetMethod("UndoReadyToEndTurn", [typeof(Player)])
            : null;

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target!;

    private static bool Prefix(CombatManager __instance, Player __0)
    {
        var takingExtraTurn = __instance.PlayersTakingExtraTurn;
        return takingExtraTurn.Count == 0 || takingExtraTurn.Contains(__0);
    }
}
