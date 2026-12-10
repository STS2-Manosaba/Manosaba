using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.AiTeammate;

/// <summary>
/// Out-of-combat steps the game waits on for every player (P5): rest sites and the act-change vote.
/// The host answers for each AI teammate as soon as the step begins.
/// </summary>
internal static class AiRooms
{
    private static readonly AccessTools.FieldRef<RestSiteSynchronizer, RunLocationTargetedMessageBuffer> RestBuffer =
        AccessTools.FieldRefAccess<RestSiteSynchronizer, RunLocationTargetedMessageBuffer>("_messageBuffer");

    private static readonly System.Reflection.FieldInfo? RestSitesField = AccessTools.Field(typeof(RestSiteSynchronizer), "_restSites");

    internal static IEnumerable<Player> AiPlayers(RunState run) => run.Players.Where(p => AiPeer.IsAi(p.NetId) && !p.Creature.IsDead);

    /// <summary>Rest site: heal when below 60% HP (or the boss is next), otherwise upgrade; then skip the rest.</summary>
    internal static async Task RestSite(RestSiteSynchronizer sync)
    {
        var run = RunManager.Instance.DebugOnlyGetState();
        if (run == null || RestSitesField?.GetValue(sync) is not System.Collections.IList sites) return;
        foreach (var ai in AiPlayers(run).ToList())
        {
            try
            {
                int slot = run.GetPlayerSlotIndex(ai);
                if (slot >= sites.Count) continue;
                var opts = (List<RestSiteOption>?)AccessTools.Field(sites[slot]!.GetType(), "options").GetValue(sites[slot]);
                if (opts == null || opts.Count == 0) continue;
                double hp = (double)ai.Creature.CurrentHp / Math.Max(1, ai.Creature.MaxHp);
                int idx = opts.FindIndex(o => o.OptionId == (hp < 0.6 ? "HEAL" : "SMITH"));
                // the autopilot's rest decision (same as the simulator) when the policy is loaded
                if (Manosaba.Autopilot.AutopilotBrain.BasePolicy is { } bp)
                {
                    string ch = ai.Character.GetType().Name;
                    string? prevCh = CardValues.Character;
                    CardValues.Character = ch;
                    try
                    {
                        var map = run.Map;
                        var here = map == null ? null : run.VisitedMapCoords.Count == 0 ? map.StartingMapPoint : map.GetPoint(run.VisitedMapCoords[^1]);
                        bool preBoss = here?.Children.Any(c => c.PointType == MegaCrit.Sts2.Core.Map.MapPointType.Boss) ?? false;
                        var enabled = opts.Where(o => o.IsEnabled).ToList();
                        if (Decisions.RestPick(enabled, ai, bp.ForCharacter(ch), preBoss, pathPlan: false) is { } rp) idx = opts.IndexOf(rp);
                    }
                    finally { CardValues.Character = prevCh; }
                }
                // MEND: when not resting, heal a teammate who stays low even after resting once (sim mp_mend, threshold 0.65 minus one rest of 0.3)
                var mate = run.Players.Where(o => o != ai && !o.Creature.IsDead).OrderBy(o => (double)o.Creature.CurrentHp / Math.Max(1, o.Creature.MaxHp)).FirstOrDefault();
                int mend = opts.FindIndex(o => o.OptionId == "MEND" && o.IsEnabled);
                if (hp >= 0.6 && mend >= 0 && mate != null && (double)mate.Creature.CurrentHp / Math.Max(1, mate.Creature.MaxHp) < 0.35)
                {
                    idx = mend;
                    AiChoices.CaptureTarget(ai, mate);
                }
                if (idx < 0) idx = opts.FindIndex(o => o.OptionId is "HEAL" or "SMITH");
                if (idx < 0) idx = 0;
                var loc = RestBuffer(sync).CurrentLocation;
                Log.Info($"[Manosaba AI] {ai.NetId} rest site: {opts[idx].OptionId}");
                AiPeer.Send(new OptionIndexChosenMessage { type = OptionIndexType.RestSite, optionIndex = (uint)idx, location = loc }, ai.NetId);
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                await Task.Delay(500);
                if (opts.Count > 0) AiPeer.Send(new RestSiteSkippedMessage { Location = loc }, ai.NetId);
            }
            catch (Exception e) { Log.Error($"[Manosaba AI] rest site failed: {e}"); }
        }
    }
}

[HarmonyPatch(typeof(RestSiteSynchronizer), nameof(RestSiteSynchronizer.BeginRestSite))]
internal static class Patch_AiRestSite
{
    private static void Postfix(RestSiteSynchronizer __instance)
    {
        if (AiPeer.Ids.Count == 0 || RunManager.Instance.NetService?.Type != NetGameType.Host) return;
        TaskHelper.RunSafely(AiRooms.RestSite(__instance));
    }
}

[HarmonyPatch(typeof(ActChangeSynchronizer), nameof(ActChangeSynchronizer.SetLocalPlayerReady))]
internal static class Patch_AiActChange
{
    private static void Postfix()
    {
        if (AiPeer.Ids.Count == 0 || RunManager.Instance.NetService?.Type != NetGameType.Host) return;
        var run = RunManager.Instance.DebugOnlyGetState();
        if (run == null) return;
        foreach (var ai in run.Players.Where(p => AiPeer.IsAi(p.NetId)))
            AiPeer.Enqueue(new VoteToMoveToNextActAction(ai, run.CurrentActIndex), ai.NetId);
    }
}

/// <summary>
/// Entering combat waits for every player's SyncPlayerDataMessage (CombatStateSynchronizer). The AI never sends one,
/// so the host sends the AI's serialized player as the AI right after its own.
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Multiplayer.CombatStateSynchronizer), nameof(MegaCrit.Sts2.Core.Multiplayer.CombatStateSynchronizer.StartSync))]
internal static class Patch_AiCombatSync
{
    private static void Postfix()
    {
        if (AiPeer.Ids.Count == 0 || RunManager.Instance.NetService?.Type != NetGameType.Host) return;
        var run = RunManager.Instance.DebugOnlyGetState();
        if (run == null) return;
        foreach (var ai in run.Players.Where(p => AiPeer.IsAi(p.NetId)))
            AiPeer.Send(new MegaCrit.Sts2.Core.Multiplayer.Messages.Game.SyncPlayerDataMessage { player = ai.ToSerializable() }, ai.NetId);
    }
}
