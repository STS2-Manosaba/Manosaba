using HarmonyLib;
using Manosaba.Autopilot;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.AiTeammate;

/// <summary>
/// Shops for AI teammates (P5). The host buys from the AI's own merchant inventory with the autopilot's shop plan
/// (card removal excluded: it syncs through a separate channel). Merchant entries sync purchases with
/// RewardSynchronizer.SyncLocal* as the host; while the AI is buying those messages are re-sent as the AI instead.
/// </summary>
internal static class AiShop
{
    /// <summary>AI currently buying (host only); redirects RewardSynchronizer.SyncLocal* to the AI.</summary>
    internal static Player? Acting;

    private static readonly AccessTools.FieldRef<RewardSynchronizer, RunLocationTargetedMessageBuffer> Buffer =
        AccessTools.FieldRefAccess<RewardSynchronizer, RunLocationTargetedMessageBuffer>("_messageBuffer");

    internal static MegaCrit.Sts2.Core.Runs.RunLocation Location => Buffer(RunManager.Instance.RewardSynchronizer).CurrentLocation;

    private static MerchantRoom? _shopped;

    internal static async Task Visit(RunState run, MerchantRoom room)
    {
        if (ReferenceEquals(_shopped, room)) return;
        _shopped = room;
        await Task.Delay(1000);
        if (AutopilotBrain.BasePolicy is not { } basePolicy) return;
        foreach (var ai in run.Players.Where(p => AiPeer.IsAi(p.NetId) && !p.Creature.IsDead).ToList())
        {
            int slot = run.GetPlayerSlotIndex(ai);
            if (slot >= room.Inventories.Count) continue;
            var inv = room.Inventories[slot];
            string ch = ai.Character.GetType().Name;
            string? prev = CardValues.Character;
            CardValues.Character = ch;
            try
            {
                var policy = basePolicy.ForCharacter(ch);
                foreach (var (e, _, name) in Decisions.ShopPlan(ai, inv, policy))
                {
                    if (ReferenceEquals(e, inv.CardRemovalEntry) || !e.EnoughGold) continue;
                    Acting = ai;
                    bool ok;
                    try { ok = await e.OnTryPurchaseWrapper(inv); }
                    finally { Acting = null; }
                    Log.Info($"[Manosaba AI] {ai.NetId} shop {name}: {(ok ? "bought" : "failed")}");
                    await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                }
            }
            catch (Exception ex) { Log.Error($"[Manosaba AI] shop failed: {ex}"); }
            finally { CardValues.Character = prev; Acting = null; }
        }
    }

    internal static bool Redirect(RewardObtainedMessage m)
    {
        if (Acting is not { } ai) return true;
        AiPeer.SendToClients(m, ai.NetId);
        return false;
    }
}

[HarmonyPatch(typeof(RewardSynchronizer), "SyncLocalCardEvent")]
internal static class Patch_AiShop_Card
{
    private static bool Prefix(CardModel card, bool skipped) => AiShop.Redirect(new RewardObtainedMessage
        { rewardType = RewardType.Card, cardModel = card, wasSkipped = skipped, location = AiShop.Location });
}

[HarmonyPatch(typeof(RewardSynchronizer), "SyncLocalRelicEvent")]
internal static class Patch_AiShop_Relic
{
    private static bool Prefix(RelicModel relic, bool skipped) => AiShop.Redirect(new RewardObtainedMessage
        { rewardType = RewardType.Relic, relicModel = relic, wasSkipped = skipped, location = AiShop.Location });
}

[HarmonyPatch(typeof(RewardSynchronizer), "SyncLocalPotionEvent")]
internal static class Patch_AiShop_Potion
{
    private static bool Prefix(PotionModel potion, bool skipped) => AiShop.Redirect(new RewardObtainedMessage
        { rewardType = RewardType.Potion, potionModel = potion, wasSkipped = skipped, location = AiShop.Location });
}

[HarmonyPatch(typeof(RewardSynchronizer), nameof(RewardSynchronizer.SyncLocalGoldLost))]
internal static class Patch_AiShop_Gold
{
    private static bool Prefix(int goldLost)
    {
        if (AiShop.Acting is not { } ai) return true;
        AiPeer.SendToClients(new GoldLostMessage { goldLost = goldLost, location = AiShop.Location }, ai.NetId);
        return false;
    }
}
