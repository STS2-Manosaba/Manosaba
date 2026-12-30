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
    private static Task _visit = Task.CompletedTask;

    // ── version adapters ──
    // main: MerchantRoom.Inventories + MerchantEntry.OnTryPurchaseWrapper (synchronized).
    // beta 1119+: RunManager.MerchantSynchronizer.GetInventoryFor + MerchantEntryPurchasedMessage
    //             + MerchantInventory.TryPurchaseEntryWithIdUnsynchronized.
    private static MerchantInventory? GetInventory(RunState run, MerchantRoom room, Player ai)
    {
        if (AccessTools.Property(typeof(MerchantRoom), "Inventories")?.GetValue(room) is System.Collections.IList list)
        {
            int slot = run.GetPlayerSlotIndex(ai);
            return slot < list.Count ? list[slot] as MerchantInventory : null;
        }
        object? sync = AccessTools.Property(typeof(RunManager), "MerchantSynchronizer")?.GetValue(RunManager.Instance);
        var get = sync == null ? null : AccessTools.Method(sync.GetType(), "GetInventoryFor", [typeof(Player)]);
        try { return get?.Invoke(sync, [ai]) as MerchantInventory; }
        catch (System.Reflection.TargetInvocationException) { return null; }
    }

    private static async Task<bool> Purchase(Player ai, MerchantEntry e, MerchantInventory inv)
    {
        var wrapper = AccessTools.Method(typeof(MerchantEntry), "OnTryPurchaseWrapper");
        if (wrapper != null)
            return await (Task<bool>)wrapper.Invoke(e, [inv, false])!;

        if (AccessTools.Property(typeof(MerchantEntry), "Id")?.GetValue(e) is not uint id) return false;
        var msgType = AccessTools.TypeByName("MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.MerchantEntryPurchasedMessage");
        var tryBuy = AccessTools.Method(typeof(MerchantInventory), "TryPurchaseEntryWithIdUnsynchronized", [typeof(uint)]);
        if (msgType == null || tryBuy == null) return false;
        object msg = Activator.CreateInstance(msgType)!;
        AccessTools.Field(msgType, "id")!.SetValue(msg, id);
        AccessTools.Property(msgType, "Location")!.SetValue(msg, RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation);
        AccessTools.Method(typeof(AiPeer), nameof(AiPeer.SendToClients))!.MakeGenericMethod(msgType).Invoke(null, [msg, ai.NetId]);
        return await (Task<bool>)tryBuy.Invoke(inv, [id])!;
    }

    internal static Task Visit(RunState run, MerchantRoom room)
    {
        if (ReferenceEquals(_shopped, room)) return Task.CompletedTask;
        _shopped = room;
        return _visit = Shop(run, room);
    }

    /// <summary>beta: nobody leaves the shop before every machine has said that its player is leaving; the host says it for the AI, after its purchases.</summary>
    internal static async Task Leave()
    {
        try { await _visit; }
        catch (Exception e) { Log.Error($"[Manosaba AI] shop failed: {e}"); }
        var type = AccessTools.TypeByName("MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.ExitingMerchantRoomMessage");
        if (type == null) return;
        foreach (ulong id in AiPeer.Ids.ToList())
        {
            object msg = Activator.CreateInstance(type)!;
            AccessTools.Property(type, "Location")!.SetValue(msg, RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation);
            AccessTools.Method(typeof(AiPeer), nameof(AiPeer.Send))!.MakeGenericMethod(type).Invoke(null, [msg, id]);
        }
    }

    private static async Task Shop(RunState run, MerchantRoom room)
    {
        await Task.Delay(1000);
        if (AutopilotBrain.BasePolicy is not { } basePolicy) return;
        foreach (var ai in run.Players.Where(p => AiPeer.IsAi(p.NetId) && !p.Creature.IsDead).ToList())
        {
            if (GetInventory(run, room, ai) is not { } inv) continue;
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
                    try { ok = await Purchase(ai, e, inv); }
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

[HarmonyPatch]
internal static class Patch_AiLeavesShop
{
    private static System.Reflection.MethodBase? Target() =>
        AccessTools.TypeByName("MegaCrit.Sts2.Core.Multiplayer.Game.MerchantSynchronizer") is { } t ? AccessTools.Method(t, "BeforeLocalMerchantExited") : null;

    private static bool Prepare() => Target() != null;   // main has no such step

    private static System.Reflection.MethodBase TargetMethod() => Target()!;

    private static void Postfix()
    {
        if (AiEvents.Active) MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(AiShop.Leave());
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
