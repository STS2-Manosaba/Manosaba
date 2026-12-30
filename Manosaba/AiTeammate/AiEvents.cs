using HarmonyLib;
using Manosaba.Autopilot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.AiTeammate;

/// <summary>
/// Treasure and events for AI teammates (P5). The AI picks last and does not compete with humans:
/// treasure takes a relic no human chose; shared events follow the humans' majority; its own (non-shared) event copy
/// is played with the autopilot's event decisions.
/// </summary>
internal static class AiEvents
{
    private static readonly System.Reflection.FieldInfo? TreasureVotes = AccessTools.Field(typeof(TreasureRoomRelicSynchronizer), "_votes");
    // beta 1211: relic picking can span several rounds; PickRelicAction must carry the current round.
    private static readonly System.Reflection.FieldInfo? TreasureRound = AccessTools.Field(typeof(TreasureRoomRelicSynchronizer), "_currentRound");
    private static readonly System.Reflection.FieldInfo? EventVotes = AccessTools.Field(typeof(EventSynchronizer), "_playerVotes");
    private static readonly System.Reflection.FieldInfo? EventPage = AccessTools.Field(typeof(EventSynchronizer), "_pageIndex");
    private static readonly AccessTools.FieldRef<EventSynchronizer, RunLocationTargetedMessageBuffer> EventBuffer =
        AccessTools.FieldRefAccess<EventSynchronizer, RunLocationTargetedMessageBuffer>("_messageBuffer");

    internal static bool Active => AiPeer.Ids.Count > 0 && RunManager.Instance.NetService?.Type == NetGameType.Host;

    // ── treasure ──

    // main/1119: PickRelicAction(Player, int?); beta 1211: PickRelicAction(Player, int?, int roundIndex)
    private static PickRelicAction NewPickRelicAction(Player ai, int pick, TreasureRoomRelicSynchronizer sync)
    {
        var ctor = AccessTools.Constructor(typeof(PickRelicAction), [typeof(Player), typeof(int?), typeof(int)]);
        if (ctor != null)
            return (PickRelicAction)ctor.Invoke([ai, (int?)pick, TreasureRound?.GetValue(sync) is int r ? r : 0]);
        return (PickRelicAction)AccessTools.Constructor(typeof(PickRelicAction), [typeof(Player), typeof(int?)])!.Invoke([ai, (int?)pick]);
    }

    internal static void AfterTreasurePick(TreasureRoomRelicSynchronizer sync)
    {
        var run = RunManager.Instance.DebugOnlyGetState();
        if (run == null || sync.CurrentRelics is not { Count: > 0 } relics) return;
        foreach (var ai in run.Players.Where(p => AiPeer.IsAi(p.NetId)))
        {
            if (sync.GetPlayerVote(ai).voteReceived) continue;
            var humans = run.Players.Where(p => !AiPeer.IsAi(p.NetId)).ToList();
            if (humans.Any(h => !sync.GetPlayerVote(h).voteReceived)) return;   // wait for every human
            var taken = run.Players.Select(p => sync.GetPlayerVote(p)).Where(v => v.voteReceived && v.index.HasValue).Select(v => v.index!.Value).ToHashSet();
            int pick = Enumerable.Range(0, relics.Count).FirstOrDefault(i => !taken.Contains(i), 0);
            Log.Info($"[Manosaba AI] {ai.NetId} treasure: {relics[pick].GetType().Name}");
            AiPeer.Enqueue(NewPickRelicAction(ai, pick, sync), ai.NetId);
        }
    }

    // ── shared events ──

    internal static void AfterSharedVote(EventSynchronizer sync)
    {
        var run = RunManager.Instance.DebugOnlyGetState();
        if (run == null || !sync.IsShared) return;
        var humans = run.Players.Where(p => !AiPeer.IsAi(p.NetId)).ToList();
        var votes = humans.Select(sync.GetPlayerVote).ToList();
        if (votes.Any(v => !v.HasValue)) return;
        uint choice = votes.GroupBy(v => v!.Value).OrderByDescending(g => g.Count()).First().Key;
        uint page = (uint)(EventPage?.GetValue(sync) ?? 0u);
        var loc = EventBuffer(sync).CurrentLocation;
        foreach (var ai in run.Players.Where(p => AiPeer.IsAi(p.NetId) && !sync.GetPlayerVote(p).HasValue).ToList())
        {
            Log.Info($"[Manosaba AI] {ai.NetId} shared event vote: {choice}");
            AiPeer.Send(new VotedForSharedEventOptionMessage { optionIndex = choice, pageIndex = page, location = loc }, ai.NetId);
        }
    }

    // ── own event copy ──

    internal static async Task PlayOwnEvents(EventSynchronizer sync)
    {
        await Task.Delay(800);
        var run = RunManager.Instance.DebugOnlyGetState();
        if (run == null || sync.IsShared || AutopilotBrain.BasePolicy is not { } basePolicy) return;
        var rng = new System.Random(run.Rng.StringSeed.GetHashCode() ^ run.TotalFloor);
        foreach (var ai in run.Players.Where(p => AiPeer.IsAi(p.NetId) && !p.Creature.IsDead).ToList())
        {
            string ch = ai.Character.GetType().Name;
            var policy = basePolicy.ForCharacter(ch);
            string? prev = CardValues.Character;
            try
            {
                EventModel ev = sync.GetEventForPlayer(ai);
                bool Here() => RunManager.Instance.IsInProgress && !sync.IsShared && ReferenceEquals(sync.GetEventForPlayer(ai), ev);
                for (int step = 0; step < 20 && Here(); step++)
                {
                    if (ev.IsFinished) break;
                    var opts = ev.CurrentOptions.Where(o => !o.IsLocked).ToList();
                    if (opts.Count == 0) break;
                    CardValues.Character = ch;
                    var opt = Decisions.EventPick(ev.Id.Entry, opts, ai, policy, ch, run.CurrentActIndex, step == 0, rng) ?? opts[0];
                    int idx = ev.CurrentOptions.ToList().IndexOf(opt);
                    Log.Info($"[Manosaba AI] {ai.NetId} event {ev.Id.Entry}: {opt.TextKey}");
                    AiPeer.Send(new OptionIndexChosenMessage { type = OptionIndexType.Event, optionIndex = (uint)idx, location = EventBuffer(sync).CurrentLocation }, ai.NetId);
                    // an option can take a while (rewards first): choose again only when the event shows its next page
                    for (int w = 0; w < 100 && Here() && !ev.IsFinished && ev.CurrentOptions.Contains(opt); w++) await Task.Delay(100);
                    await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                    await Task.Delay(300);
                }
            }
            catch (Exception e) { Log.Error($"[Manosaba AI] event failed: {e}"); }
            finally { CardValues.Character = prev; }
        }
    }
}

[HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.OnPicked))]
internal static class Patch_AiTreasure
{
    private static void Postfix(TreasureRoomRelicSynchronizer __instance)
    {
        if (AiEvents.Active) AiEvents.AfterTreasurePick(__instance);
    }
}

/// <summary>The gold of a treasure chest: every machine opens the chest for its own player, the host also for the AI.</summary>
[HarmonyPatch(typeof(OneOffSynchronizer), nameof(OneOffSynchronizer.DoLocalTreasureRoomRewards))]
internal static class Patch_AiTreasureGold
{
    private static void Postfix()
    {
        if (!AiEvents.Active) return;
        foreach (ulong id in AiPeer.Ids.ToList())
            AiPeer.Send(new MegaCrit.Sts2.Core.Multiplayer.Messages.Game.TreasureChestOpenedMessage { Location = RunManager.Instance.RunLocationTargetedBuffer.CurrentLocation }, id);
    }
}

[HarmonyPatch(typeof(EventSynchronizer), "PlayerVotedForSharedOptionIndex")]
internal static class Patch_AiSharedEventVote
{
    private static void Postfix(EventSynchronizer __instance)
    {
        if (AiEvents.Active) AiEvents.AfterSharedVote(__instance);
    }
}

[HarmonyPatch(typeof(EventSynchronizer), nameof(EventSynchronizer.BeginEvent))]
internal static class Patch_AiOwnEvent
{
    private static void Postfix(EventSynchronizer __instance)
    {
        if (AiEvents.Active) TaskHelper.RunSafely(AiEvents.PlayOwnEvents(__instance));
    }
}
