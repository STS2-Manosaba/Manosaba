using Godot;
using Manosaba.Autopilot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.AiTeammate;

/// <summary>
/// Drives every registered AI teammate on the host (P5): combat turns with the autopilot planner, map votes and
/// act-change votes. AI turns start after every human player has ended their turn (they act last, like the
/// simulator's mp_interleave 1), and the AI's map vote copies the humans' majority. Idle unless AiPeer has ids.
/// </summary>
public sealed partial class AiTeammateDriver : Node
{
    private static AiTeammateDriver? _instance;
    private static bool _installPending;

    private bool _busy;
    private readonly Dictionary<ulong, (ICombatState combat, int turn)> _played = [];
    private readonly Dictionary<ulong, (MapCoord? from, int gen)> _voted = [];

    public static void EnsureInstalled()
    {
        if (_instance != null && IsInstanceValid(_instance)) return;
        if (_installPending) return;
        if (Engine.GetMainLoop() is not SceneTree tree || tree.Root == null) return;
        _installPending = true;
        _instance = new AiTeammateDriver { Name = nameof(AiTeammateDriver) };
        tree.Root.CallDeferred(Node.MethodName.AddChild, _instance);
    }

    public override void _EnterTree()
    {
        if (ReferenceEquals(_instance, this)) _installPending = false;
    }

    public override void _Process(double delta)
    {
        if (_busy || AiPeer.Ids.Count == 0 || !RunManager.Instance.IsInProgress) return;
        if (RunManager.Instance.NetService?.Type != NetGameType.Host) return;
        var run = RunManager.Instance.DebugOnlyGetState();
        if (run == null) return;
        foreach (var ai in run.Players.Where(p => AiPeer.IsAi(p.NetId)))
        {
            if (ai.Creature.IsDead) continue;
            if (CombatManager.Instance.IsInProgress)
            {
                if (TryStartTurn(run, ai)) return;
            }
            else
            {
                if (run.CurrentRoom is MegaCrit.Sts2.Core.Rooms.MerchantRoom shop) TaskHelperRunNoBusy(AiShop.Visit(run, shop));
                if (TryMapVote(run, ai)) return;
            }
        }
    }

    // ───────────── combat ─────────────

    private bool TryStartTurn(RunState run, Player ai)
    {
        var combat = ai.Creature.CombatState;
        var pcs = ai.PlayerCombatState;
        if (combat == null || pcs == null || pcs.Phase != PlayerTurnPhase.Play) return false;
        if (_played.TryGetValue(ai.NetId, out var last) && ReferenceEquals(last.combat, combat) && last.turn >= pcs.TurnNumber) return false;
        if (CombatManager.Instance.IsPlayerReadyToEndTurn(ai)) return false;
        // humans first: wait until every living human has ended the turn
        if (run.Players.Any(p => !AiPeer.IsAi(p.NetId) && !p.Creature.IsDead && !CombatManager.Instance.IsPlayerReadyToEndTurn(p))) return false;
        _played[ai.NetId] = (combat, pcs.TurnNumber);
        _busy = true;
        TaskHelperRun(PlayTurn(run, ai, combat, pcs.TurnNumber));
        return true;
    }

    private async void TaskHelperRun(Task t)
    {
        try { await t; }
        catch (Exception e) { Log.Error($"[Manosaba AI] turn failed: {e}"); }
        finally { _busy = false; }
    }

    private static async void TaskHelperRunNoBusy(Task t)
    {
        try { await t; }
        catch (Exception e) { Log.Error($"[Manosaba AI] step failed: {e}"); }
    }

    private static bool StillTurn(Player ai, int turn) =>
        CombatManager.Instance.IsInProgress && !ai.Creature.IsDead
        && ai.PlayerCombatState is { Phase: PlayerTurnPhase.Play } pcs && pcs.TurnNumber == turn;

    private async Task PlayTurn(RunState run, Player ai, ICombatState combat, int turn)
    {
        if (AutopilotBrain.BasePolicy is not { } basePolicy) { AiPeer.Enqueue(new EndPlayerTurnAction(ai, turn), ai.NetId); return; }
        string? prevChar = CardValues.Character;
        string[] prevMates = CardValues.Mates;
        bool prevMp = CardValues.Multiplayer;
        CardValues.Character = ai.Character.GetType().Name;
        CardValues.Multiplayer = true;
        CardValues.Mates = run.Players.Where(p => p != ai).Select(p => p.Character.GetType().Name).ToArray();
        try
        {
            var roomType = run.CurrentRoom?.RoomType;
            bool boss = roomType == MegaCrit.Sts2.Core.Rooms.RoomType.Boss;
            bool big = boss || roomType == MegaCrit.Sts2.Core.Rooms.RoomType.Elite;
            var policy = Policy.Style(basePolicy.ForCharacter(CardValues.Character), CardValues.Character, boss);
            PotionRules.AllyAware = policy["mp_potion_ally"] > 0;
            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();

            // same order as the autopilot (AutopilotController.PlayTurn); Meruru potion crafting is left out (not a synced action)
            if (policy["use_skills"] > 0) await UseSkill(ai, turn);
            if (ai.Potions.Any() && policy["potion_smart"] > 0)
            {
                if (policy.PotSeq(ai))
                    for (int pq = 0; pq < 15 && StillTurn(ai, turn); pq++)
                    {
                        var one = policy.SmartPotions(ai, combat, turn, big, AutopilotBrain.NeverUsePotions);
                        if (one.Count == 0) break;
                        await UsePotions(ai, combat, [one[0]], turn);
                        if (ai.Potions.Contains(one[0])) break;   // not used: stop instead of retrying
                    }
                else await UsePotions(ai, combat, policy.SmartPotions(ai, combat, turn, big, AutopilotBrain.NeverUsePotions), turn);
            }
            for (int pg = 0; pg < 5 && StillTurn(ai, turn) && policy.NextPlanPotion(ai, combat, turn, big, AutopilotBrain.NeverUsePotions) is { } planPot; pg++)
                await UsePotions(ai, combat, [planPot], turn);

            var tried = new HashSet<MegaCrit.Sts2.Core.Models.CardModel>();
            for (int guard = 0; guard < 40 && StillTurn(ai, turn); guard++)
            {
                var pick = policy.ChooseCard(ai, combat, turn, tried);
                if (pick == null) break;
                tried.Add(pick.Value.card);
                // potion slots full and this card may make a potion: drink the most useful one first
                if (policy["potion_pre_use"] > 0 && !ai.HasOpenPotionSlots && ai.Potions.Any() && PotionGen.CardMayProcure(pick.Value.card))
                    await UsePotions(ai, combat, policy.SmartPotions(ai, combat, turn, big, AutopilotBrain.NeverUsePotions, freeOne: true), turn);
                if (!StillTurn(ai, turn)) break;
                if (!pick.Value.card.CanPlayTargeting(pick.Value.target)) continue;
                if (policy["zuma_gap"] > 0) NoahRules.BeforePlay(pick.Value.card, ai);
                // PaletteGap carries its insert slot in its own action (Patch_CardModel_EnqueueManualPlay_PaletteGap)
                GameAction play = pick.Value.card is Characters.JogasakiNoah.Cards.PaletteGap gap
                    ? new Characters.JogasakiNoah.Cards.PaletteGapPlayCardAction(gap, pick.Value.target, gap.PendingInsertIndex)
                    : new PlayCardAction(pick.Value.card, pick.Value.target);
                AiPeer.Enqueue(play, ai.NetId);
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                if (policy["use_skills"] > 0 && policy["skill_recheck"] > 0) await UseSkill(ai, turn);
                if (policy["potion_recheck"] > 0 && policy["potion_smart"] > 0 && StillTurn(ai, turn) && ai.Potions.Any())
                    await UsePotions(ai, combat, policy.SmartPotions(ai, combat, turn, big, AutopilotBrain.NeverUsePotions), turn);
            }
            if (StillTurn(ai, turn) && policy.FortifyLatePotion(ai, combat, big) is { } fort)
                await UsePotions(ai, combat, [fort], turn);
            if (StillTurn(ai, turn) && ai.Potions.Any() && policy["potion_last_stand"] > 0) await RelicRules.CraftPotions(ai);
            if (StillTurn(ai, turn) && policy.LastStandPotions(ai, combat, AutopilotBrain.NeverUsePotions) is { Count: > 0 } last)
                await UsePotions(ai, combat, last, turn);
            if (StillTurn(ai, turn)) AiPeer.Enqueue(new EndPlayerTurnAction(ai, turn), ai.NetId);
        }
        finally
        {
            CardValues.Character = prevChar;
            CardValues.Mates = prevMates;
            CardValues.Multiplayer = prevMp;
        }
    }

    private static async Task UseSkill(Player ai, int turn)
    {
        if (!StillTurn(ai, turn) || CharacterSkills.MakeAction(ai) is not { } act) return;
        Log.Info($"[Manosaba AI] {ai.NetId} skill {act.GetType().Name}");
        AiPeer.Enqueue(act, ai.NetId);
        await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
    }

    private static async Task UsePotions(Player ai, ICombatState combat, List<MegaCrit.Sts2.Core.Models.PotionModel> potions, int turn)
    {
        foreach (var potion in potions)
        {
            if (!StillTurn(ai, turn)) return;
            var target = potion.TargetType == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AnyEnemy
                ? PotionRules.EnemyTarget(potion, ai, combat)
                : PotionRules.AllyTarget(potion, ai, combat) ?? ai.Creature;
            if (target == null) continue;
            Log.Info($"[Manosaba AI] {ai.NetId} potion {potion.GetType().Name}");
            AiPeer.Enqueue(new UsePotionAction(potion, target, true), ai.NetId);
            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
        }
    }

    // ───────────── map ─────────────

    private bool TryMapVote(RunState run, Player ai)
    {
        var sync = RunManager.Instance.MapSelectionSynchronizer;
        if (sync == null) return false;
        var humans = run.Players.Where(p => !AiPeer.IsAi(p.NetId)).ToList();
        var votes = humans.Select(sync.GetVote).ToList();
        if (votes.Count == 0 || votes.Any(v => !v.HasValue) || sync.GetVote(ai).HasValue) return false;
        var key = ((MapCoord?)run.MapLocation.coord, sync.MapGenerationCount);
        if (_voted.TryGetValue(ai.NetId, out var done) && done == key) return false;
        _voted[ai.NetId] = key;
        // follow the humans: most common destination, ties go to the first human's vote
        var pick = votes.GroupBy(v => v!.Value.coord).OrderByDescending(g => g.Count()).First().First();
        AiPeer.Enqueue(new VoteForMapCoordAction(ai, run.MapLocation, pick), ai.NetId);
        return true;
    }
}
