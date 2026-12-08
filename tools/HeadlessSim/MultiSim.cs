// P0 feasibility probe for multiplayer simulation (see PLAN_multiplayer_scoring.md).
// Creates N players in one RunState, runs a single encounter, each player driven by its own bot.
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.Core.Entities.Cards;

static partial class RunSim
{
    public static async Task<string> MultiProbe(string[] characters, string seed, Policy policy, string encId)
    {
        var players = characters.Select((c, i) => Player.CreateForNewRun(Boot.Character(c), UnlockState.all, (ulong)(i + 1))).ToList();
        var run = RunState.CreateForTest(players.ToArray(), ascensionLevel: Ascension, seed: seed + "/" + encId);
        LocalContext.NetId = players[0].NetId;
        RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
        var sel = new BotSelector(policy) { Player = players[0] };
        using var selScope = CardSelectCmd.UseSelector(sel);
        var sb = new System.Text.StringBuilder();
        try
        {
            RunManager.Instance.GenerateRooms();
            await RunManager.Instance.SetActInternal(EncAct.TryGetValue(encId, out var ea) ? ea : 0);
            var enc = ModelDb.AllEncounters.First(e => e.Id.Entry == encId).ToMutable();
            var room = new CombatRoom(enc, run);
            run.PushRoom(room);
            var combat = room.CombatState;
            foreach (var p in players) if (!combat.Players.Contains(p)) combat.AddPlayer(p);
            if (!enc.HaveMonstersBeenGenerated) enc.GenerateMonstersWithSlots(run);
            foreach (var (monster, slot) in enc.MonstersWithSlots)
                combat.AddCreature(combat.CreateCreature(monster, MegaCrit.Sts2.Core.Combat.CombatSide.Enemy, slot));
            CombatManager.Instance.SetUpCombat(combat);
            await Hook.AfterRoomEntered(run, room);
            CombatManager.Instance.AfterCombatRoomLoaded();
            sb.AppendLine($"players {combat.Players.Count}; enemies " + string.Join(", ", combat.Enemies.Select(e => $"{e.Monster?.GetType().Name} {e.CurrentHp}/{e.MaxHp}")));
            int turns = 0;
            bool AllDead() => players.All(p => p.Creature.IsDead);
            while (turns < 40)
            {
                await WaitUntil(() => !CombatManager.Instance.IsInProgress || AllDead()
                    || players.Where(p => !p.Creature.IsDead).All(p => p.PlayerCombatState?.Phase == PlayerTurnPhase.Play && p.PlayerCombatState.TurnNumber > turns));
                if (!CombatManager.Instance.IsInProgress || AllDead()) break;
                turns++;
                foreach (var p in players.Where(p => !p.Creature.IsDead))
                {
                    LocalContext.NetId = p.NetId;
                    sel.Player = p;
                    var tried = new HashSet<CardModel>();
                    int played = 0; var ph0 = p.PlayerCombatState?.Phase;
                    for (int g = 0; g < 40 && CombatManager.Instance.IsInProgress && !p.Creature.IsDead; g++)
                    {
                        if (p.PlayerCombatState?.Phase != PlayerTurnPhase.Play) break;
                        var pick = policy.ChooseCard(p, combat, turns, tried);
                        if (pick == null) break;
                        tried.Add(pick.Value.card);
                        EnsureCardId(pick.Value.card);
                        pick.Value.card.TryManualPlay(pick.Value.target);
                        await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                        played++;
                    }
                    sb.AppendLine($"T{turns} P{p.NetId} {p.Character.GetType().Name} played {played} ph0 {ph0} hand {p.PlayerCombatState?.Hand.Cards.Count} E {p.PlayerCombatState?.Energy} ph {p.PlayerCombatState?.Phase} canplay {p.PlayerCombatState?.Hand.Cards.Count(c => c.CanPlay(out _, out _))} HP {p.Creature.CurrentHp} blk {p.Creature.Block}");
                    if (!CombatManager.Instance.IsInProgress) break;
                }
                foreach (var p in players.Where(p => !p.Creature.IsDead))
                    if (CombatManager.Instance.IsInProgress && p.PlayerCombatState?.Phase == PlayerTurnPhase.Play) { LocalContext.NetId = p.NetId; PlayerCmd.EndTurn(p, canBackOut: false); }
                sb.AppendLine("   enemies " + string.Join(", ", combat.Enemies.Select(e => $"{e.Monster?.GetType().Name} {e.CurrentHp}")));
            }
            sb.AppendLine($"end turns {turns} inProgress {CombatManager.Instance.IsInProgress} players " + string.Join(", ", players.Select(p => $"{p.Character.GetType().Name} {p.Creature.CurrentHp}/{p.Creature.MaxHp}")));
            try { await room.Exit(run); } catch { }
        }
        catch (Exception e) { sb.AppendLine("ERROR " + Inner(e)); }
        finally
        {
            try { CombatManager.Instance.Reset(graceful: true); } catch { }
            try { RunManager.Instance.CleanUp(graceful: true); } catch { }
        }
        return sb.ToString();
    }
}
