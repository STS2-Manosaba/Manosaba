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
/// act-change votes. The AI plays alongside the humans, looks again whenever it gets cards or energy, and ends its turn
/// when every human has ended theirs. Its map vote copies the humans' majority. Idle unless AiPeer has ids.
/// </summary>
public sealed partial class AiTeammateDriver : Node
{
    private static AiTeammateDriver? _instance;
    private static bool _installPending;

    private static readonly System.Reflection.FieldInfo? MapVotes = HarmonyLib.AccessTools.Field(typeof(MapSelectionSynchronizer), "_votes");

    private RunState? _run;
    private Task? _turn;   // the turn being played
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
        if (AiPeer.Ids.Count == 0 || !RunManager.Instance.IsInProgress) return;
        if (RunManager.Instance.NetService?.Type != NetGameType.Host) return;
        var run = RunManager.Instance.DebugOnlyGetState();
        if (run == null) return;
        if (!ReferenceEquals(run, _run)) Forget(run);
        if (_busy) return;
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

    /// <summary>
    /// This node lives as long as the game. A new or loaded run starts at places that look the same as in the run before (same map
    /// coordinate), so what was done there must not count: the AI would not vote and nobody could move on.
    /// </summary>
    private void Forget(RunState run)
    {
        _run = run;
        _voted.Clear();
        _played.Clear();
        _turn = null;
        _busy = false;
        AiChoices.Forget();
    }

    // ───────────── combat ─────────────

    private bool TryStartTurn(RunState run, Player ai)
    {
        var combat = ai.Creature.CombatState;
        var pcs = ai.PlayerCombatState;
        if (combat == null || pcs == null || pcs.Phase != PlayerTurnPhase.Play) return false;
        if (_played.TryGetValue(ai.NetId, out var last) && ReferenceEquals(last.combat, combat) && last.turn >= pcs.TurnNumber) return false;
        if (CombatManager.Instance.IsPlayerReadyToEndTurn(ai)) return false;
        _played[ai.NetId] = (combat, pcs.TurnNumber);
        _busy = true;
        TaskHelperRun(_turn = PlayTurn(run, ai, combat, pcs.TurnNumber));
        return true;
    }

    private async void TaskHelperRun(Task t)
    {
        try { await t; }
        catch (Exception e) { Log.Error($"[Manosaba AI] turn failed: {e}"); }
        finally { if (_turn == t) _busy = false; }   // not the late end of a turn of an abandoned run
    }

    private static async void TaskHelperRunNoBusy(Task t)
    {
        try { await t; }
        catch (Exception e) { Log.Error($"[Manosaba AI] step failed: {e}"); }
    }

    private static bool StillTurn(Player ai, int turn) =>
        CombatManager.Instance.IsInProgress && !ai.Creature.IsDead
        && ai.PlayerCombatState is { Phase: PlayerTurnPhase.Play } pcs && pcs.TurnNumber == turn;

    private static bool HumansDone(RunState run) =>
        run.Players.All(p => AiPeer.IsAi(p.NetId) || p.Creature.IsDead || CombatManager.Instance.IsPlayerReadyToEndTurn(p));

    /// <summary>
    /// The planner's settings belong to one player at a time. They are the AI's only while the planner is asked, never across an
    /// await, because the human's own autopilot uses the same planner during the same turn.
    /// </summary>
    private static T As<T>(RunState run, Player ai, Func<T> ask)
    {
        string? character = CardValues.Character;
        string[] mates = CardValues.Mates;
        bool multiplayer = CardValues.Multiplayer, allyAware = PotionRules.AllyAware;
        var (team, hit, ff, ffHit) = (Policy.Team, Policy.HitHook, Policy.FfHook, Policy.FfHitHook);
        CardValues.Character = ai.Character.GetType().Name;
        CardValues.Multiplayer = true;
        CardValues.Mates = run.Players.Where(p => p != ai).Select(p => p.Character.GetType().Name).ToArray();
        // what the players of a party do for each other (tested in full two-player runs of the simulator)
        Policy.Team = PartyRules.TeamValue;
        Policy.HitHook = PartyRules.Hit;
        Policy.FfHook = PartyRules.FfOn;
        Policy.FfHitHook = PartyRules.FfHit;
        try { return ask(); }
        finally
        {
            CardValues.Character = character;
            CardValues.Mates = mates;
            CardValues.Multiplayer = multiplayer;
            PotionRules.AllyAware = allyAware;
            Policy.Team = team;
            Policy.HitHook = hit;
            Policy.FfHook = ff;
            Policy.FfHitHook = ffHit;
        }
    }

    private async Task PlayTurn(RunState run, Player ai, ICombatState combat, int turn)
    {
        if (AutopilotBrain.BasePolicy is { } basePolicy)
            try { await PlayCards(run, ai, combat, turn, basePolicy); }
            // whatever goes wrong with a card, the turn must still end: everybody waits for it
            catch (Exception e) { Log.Error($"[Manosaba AI] cards failed, ending the turn: {e}"); }
        while (StillTurn(ai, turn) && !HumansDone(run)) await Task.Delay(200);
        if (StillTurn(ai, turn) && !CombatManager.Instance.IsPlayerReadyToEndTurn(ai)) AiPeer.Enqueue(new EndPlayerTurnAction(ai, turn), ai.NetId);
    }

    private static async Task PlayCards(RunState run, Player ai, ICombatState combat, int turn, Policy basePolicy)
    {
        var roomType = run.CurrentRoom?.RoomType;
        bool boss = roomType == MegaCrit.Sts2.Core.Rooms.RoomType.Boss;
        bool big = boss || roomType == MegaCrit.Sts2.Core.Rooms.RoomType.Elite;
        string name = ai.Character.GetType().Name;
        var policy = As(run, ai, () => Policy.Style(basePolicy.ForCharacter(name), name, boss));
        T Ask<T>(Func<T> f) => As(run, ai, () => { PotionRules.AllyAware = policy["mp_potion_ally"] > 0; return f(); });
        Task Drink(List<MegaCrit.Sts2.Core.Models.PotionModel> potions) => UsePotions(run, ai, combat, potions, turn);
        List<MegaCrit.Sts2.Core.Models.PotionModel> Smart(bool freeOne = false) =>
            Ask(() => policy.SmartPotions(ai, combat, turn, big, AutopilotBrain.NeverUsePotions, freeOne: freeOne));
        await RunManager.Instance.ActionExecutor.FinishedExecutingActions();

        // same order as the autopilot (AutopilotController.PlayTurn); potion crafting is left out (not a synced action)
        if (policy["use_skills"] > 0) await UseSkill(run, ai, turn);
        if (ai.Potions.Any() && policy["potion_smart"] > 0)
        {
            if (Ask(() => policy.PotSeq(ai)))
                for (int pq = 0; pq < 15 && StillTurn(ai, turn); pq++)
                {
                    var one = Smart();
                    if (one.Count == 0) break;
                    await Drink([one[0]]);
                    if (ai.Potions.Contains(one[0])) break;   // not used: stop instead of retrying
                }
            else await Drink(Smart());
        }
        for (int pg = 0; pg < 5 && StillTurn(ai, turn) && Ask(() => policy.NextPlanPotion(ai, combat, turn, big, AutopilotBrain.NeverUsePotions)) is { } planPot; pg++)
            await Drink([planPot]);

        var tried = new HashSet<MegaCrit.Sts2.Core.Models.CardModel>();
        var party = run.Players.ToList();
        (int energy, int cards) Means() => (ai.PlayerCombatState?.Energy ?? 0, ai.PlayerCombatState?.Hand.Cards.Count ?? 0);
        for (int guard = 0; guard < 60 && StillTurn(ai, turn); guard++)
        {
            var pick = Ask(() =>
            {
                var p = policy.ChooseCard(ai, combat, turn, tried);
                // give up plays that hurt a teammate
                var skip = new HashSet<MegaCrit.Sts2.Core.Models.CardModel>(tried);
                for (int i = 0; i < 12 && p is { } x && PartyRules.Avoid(policy, ai, combat, x.card, x.target, party, turn, q => q == ai ? policy : null); i++)
                {
                    skip.Add(x.card);
                    p = policy.ChooseCard(ai, combat, turn, skip);
                }
                return p;
            });
            if (pick == null)
            {
                // nothing to play now: a teammate may still give cards or energy before ending the turn
                var had = Means();
                bool More() => Means() is var now && (now.energy > had.energy || now.cards > had.cards);
                while (StillTurn(ai, turn) && !HumansDone(run) && !More()) await Task.Delay(200);
                if (!StillTurn(ai, turn) || !More()) break;
                tried.Clear();
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                continue;
            }
            tried.Add(pick.Value.card);
            // potion slots full and this card may make a potion: drink the most useful one first
            if (Ask(() => policy.NeedsRoom(ai, pick.Value.card))) await Drink(Smart(freeOne: true));
            if (!StillTurn(ai, turn)) break;
            if (!pick.Value.card.CanPlayTargeting(pick.Value.target)) continue;
            if (policy["zuma_gap"] > 0) Ask(() => { NoahRules.BeforePlay(pick.Value.card, ai); return true; });
            // PaletteGap carries its insert slot in its own action (Patch_CardModel_EnqueueManualPlay_PaletteGap)
            GameAction play = pick.Value.card is Characters.JogasakiNoah.Cards.PaletteGap gap
                ? new Characters.JogasakiNoah.Cards.PaletteGapPlayCardAction(gap, pick.Value.target, gap.PendingInsertIndex)
                : new PlayCardAction(pick.Value.card, pick.Value.target);
            AiPeer.Enqueue(play, ai.NetId);
            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            await Task.Delay(250);   // the humans play at the same time: let them see what happens
            if (policy["use_skills"] > 0 && policy["skill_recheck"] > 0) await UseSkill(run, ai, turn);
            if (policy["potion_recheck"] > 0 && policy["potion_smart"] > 0 && StillTurn(ai, turn) && ai.Potions.Any()) await Drink(Smart());
        }
        // the last potions are judged when the humans are done, with the Block and the enemies that are left then
        while (StillTurn(ai, turn) && !HumansDone(run)) await Task.Delay(200);
        if (StillTurn(ai, turn) && Ask(() => policy.FortifyLatePotion(ai, combat, big)) is { } fort) await Drink([fort]);
        if (StillTurn(ai, turn) && Ask(() => policy.LastStandPotions(ai, combat, AutopilotBrain.NeverUsePotions)) is { Count: > 0 } last) await Drink(last);
    }

    private static async Task UseSkill(RunState run, Player ai, int turn)
    {
        if (!StillTurn(ai, turn) || As(run, ai, () => CharacterSkills.MakeAction(ai)) is not { } act) return;
        Log.Info($"[Manosaba AI] {ai.NetId} skill {act.GetType().Name}");
        AiPeer.Enqueue(act, ai.NetId);
        await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
    }

    private static async Task UsePotions(RunState run, Player ai, ICombatState combat, List<MegaCrit.Sts2.Core.Models.PotionModel> potions, int turn)
    {
        foreach (var potion in potions)
        {
            if (!StillTurn(ai, turn)) return;
            var target = As(run, ai, () => potion.TargetType == MegaCrit.Sts2.Core.Entities.Cards.TargetType.AnyEnemy
                ? PotionRules.EnemyTarget(potion, ai, combat)
                : PotionRules.AllyTarget(potion, ai, combat) ?? ai.Creature);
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
        if (sync == null || MapVotes?.GetValue(sync) is System.Collections.ICollection slots && slots.Count < run.Players.Count) return false;   // still loading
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

/// <summary>
/// After the players' turn every machine reports its own player with ReadyToBeginEnemyTurnAction, and the enemies wait for all of
/// them. The AI has no machine of its own (without this the turn never passed): the host reports it together with the host's player.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(CombatManager), nameof(CombatManager.SetReadyToBeginEnemyTurn))]
internal static class Patch_AiReadyForEnemyTurn
{
    private static void Postfix(Player player)
    {
        if (AiPeer.Ids.Count == 0 || RunManager.Instance.NetService?.Type != NetGameType.Host) return;
        if (!MegaCrit.Sts2.Core.Context.LocalContext.IsMe(player)) return;
        var run = RunManager.Instance.DebugOnlyGetState();
        if (run == null) return;
        foreach (var ai in run.Players.Where(p => AiPeer.IsAi(p.NetId)).ToList())
            AiPeer.Enqueue(new ReadyToBeginEnemyTurnAction(ai), ai.NetId);
    }
}
