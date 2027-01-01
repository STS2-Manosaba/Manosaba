using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

/// <summary>
/// capcheck A,B: every player of a party plays Gallows (25 damage, ignores what limits a single hit) and, for comparison, Bludgeon (32 damage)
/// at an enemy with each power that limits damage. Shows HP lost and the power left. The limits sit at different steps of the damage in the
/// release and the beta, so run it on both.
/// </summary>
static class CapCheck
{
    public static async Task<int> Run(string[] characters)
    {
        int bad = 0;
        var players = characters.Select((c, i) => Player.CreateForNewRun(Boot.Character(c), UnlockState.all, (ulong)(i + 1))).ToList();
        var run = RunState.CreateForTest(players.ToArray(), ascensionLevel: 10, seed: "CAP");
        LocalContext.NetId = players[0].NetId;
        RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
        RunSim.Party = players.Count > 1 ? players : null;
        try
        {
            RunManager.Instance.GenerateRooms();
            await RunManager.Instance.SetActInternal(0);
            var enc = ModelDb.AllEncounters.First(e => e.Id.Entry == "SHRINKER_BEETLE_WEAK").ToMutable();
            var room = new CombatRoom(enc, run);
            run.PushRoom(room);
            var combat = room.CombatState;
            foreach (var p in players) if (!combat.Players.Contains(p)) combat.AddPlayer(p);
            if (!enc.HaveMonstersBeenGenerated) enc.GenerateMonstersWithSlots(run);
            foreach (var (monster, slot) in enc.MonstersWithSlots) combat.AddCreature(combat.CreateCreature(monster, CombatSide.Enemy, slot));
            CombatManager.Instance.SetUpCombat(combat);
            await Hook.AfterRoomEntered(run, room);
            CombatManager.Instance.AfterCombatRoomLoaded();
            for (int i = 0; i < 5000 && !players.All(p => p.PlayerCombatState?.Phase == PlayerTurnPhase.Play); i++) await Task.Delay(1);
            var enemy = combat.Enemies.First();
            await CreatureCmd.SetMaxHp(enemy, 5000);
            await CreatureCmd.Heal(enemy, 5000);
            var ctx = new ThrowingPlayerChoiceContext();
            var gallows = ModelDb.AllCards.First(c => c.GetType().Name == "Gallows");
            var cases = new (string name, int amount, Func<int, Task> apply)[]
            {
                ("no limit", 0, _ => Task.CompletedTask),
                ("HardToKill", 9, n => PowerCmd.Apply<HardToKillPower>(ctx, enemy, n, enemy, null)),
                ("Slippery", 9, n => PowerCmd.Apply<SlipperyPower>(ctx, enemy, n, enemy, null)),
                ("Intangible", 9, n => PowerCmd.Apply<IntangiblePower>(ctx, enemy, n, enemy, null)),
                ("HardenedShell", 5, n => PowerCmd.Apply<HardenedShellPower>(ctx, enemy, n, enemy, null)),
            };
            foreach (var (name, amount, apply) in cases)
                foreach (bool own in new[] { true, false })
                    foreach (var p in players)
                    {
                        foreach (var w in enemy.Powers.ToList()) await PowerCmd.Remove(w);
                        await apply(amount);
                        LocalContext.NetId = p.NetId;
                        await PlayerCmd.GainEnergy(10, p);
                        var card = combat.CreateCard(own ? gallows : ModelDb.Card<Bludgeon>(), p);
                        await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, p);
                        int hp = enemy.CurrentHp;
                        string error = "";
                        try
                        {
                            bool played = card.TryManualPlay(enemy);
                            await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                            if (!played) error = " NOT PLAYED";
                        }
                        catch (Exception e) { error = " " + e.GetType().Name + " " + e.Message; }
                        int lost = hp - enemy.CurrentHp;
                        bool wrong = error != "" || own && name != "HardenedShell" && lost != 25;
                        if (wrong) bad++;
                        Console.WriteLine($"  {name,-14} player {p.NetId} {(own ? "Gallows 25 " : "Bludgeon 32")} -> HP -{lost}, powers {string.Join(",", enemy.Powers.Select(w => w.GetType().Name + " " + w.Amount))}{(wrong ? "  <-- WRONG" : "")}{error}");
                    }
            Console.WriteLine(bad == 0 ? "capcheck OK" : $"capcheck FAILED: {bad}");
        }
        finally
        {
            RunSim.Party = null;
            try { CombatManager.Instance.Reset(graceful: true); } catch { }
            try { RunManager.Instance.CleanUp(graceful: true); } catch { }
        }
        return bad;
    }
}
