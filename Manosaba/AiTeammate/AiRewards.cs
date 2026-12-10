using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.AiTeammate;

/// <summary>
/// Combat / event rewards for AI teammates (P5): take every reward in order (potions only with a free slot; card
/// rewards are answered by the bot through AiChoices), then skip what is left so the set completes.
/// </summary>
internal static class AiRewards
{
    private static readonly AccessTools.FieldRef<RewardsSetSynchronizer, RunLocationTargetedMessageBuffer> Buffer =
        AccessTools.FieldRefAccess<RewardsSetSynchronizer, RunLocationTargetedMessageBuffer>("_messageBuffer");

    internal static async Task Take(RewardsSetSynchronizer sync, RewardsSet set)
    {
        await Task.Delay(600);
        var ai = set.Player;
        try
        {
            for (int i = 0; i < set.Rewards.Count; i++)
            {
                var r = set.Rewards[i];
                if (r.SuccessfullySelected) continue;
                if (r is PotionReward && !ai.HasOpenPotionSlots) continue;
                Log.Info($"[Manosaba AI] {ai.NetId} reward {r.GetType().Name}");
                AiPeer.Send(new RewardSelectedMessage { location = Buffer(sync).CurrentLocation, setId = set.Id, rewardIndex = i }, ai.NetId);
                for (int w = 0; w < 50 && !r.SuccessfullySelected; w++) await Task.Delay(100);
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            }
            if (!sync.IsRewardsSetCompleted(set))
                AiPeer.Send(new RewardSetSkippedMessage { location = Buffer(sync).CurrentLocation, setId = set.Id }, ai.NetId);
        }
        catch (Exception e) { Log.Error($"[Manosaba AI] rewards failed: {e}"); }
    }
}

[HarmonyPatch(typeof(RewardsSetSynchronizer), nameof(RewardsSetSynchronizer.BeginRewardsSet))]
internal static class Patch_AiRewards
{
    private static void Postfix(RewardsSetSynchronizer __instance, RewardsSet set)
    {
        if (!AiPeer.IsAi(set.Player.NetId) || RunManager.Instance.NetService?.Type != NetGameType.Host) return;
        TaskHelper.RunSafely(AiRewards.Take(__instance, set));
    }
}
