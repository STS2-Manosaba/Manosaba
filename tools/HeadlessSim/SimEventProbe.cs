using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

/// <summary>
/// eventprobe Char [--only NAME,...]: walks every path of options of the events (class names; default all without a fight) with a fresh character and
/// prints what each path changes: "EV|event|option &gt; option|changes". "!!" marks an engine error. Finds events that a new game version added or broke.
/// </summary>
static partial class RunSim
{
    public static async Task EventProbe(string character, Policy policy, HashSet<string>? only)
    {
        foreach (var canon in ModelDb.AllEvents.Where(e => only == null || only.Contains(e.GetType().Name)).OrderBy(e => e.GetType().Name).ToList())
        {
            var todo = new Queue<int[]>(); todo.Enqueue(Array.Empty<int>()); int paths = 0;
            while (todo.Count > 0 && paths < 40)
            {
                var path = todo.Dequeue(); var names = new List<string>(); string err = "";
                var player = Player.CreateForNewRun(Boot.Character(character), UnlockState.all, 1uL);
                var run = RunState.CreateForTest(new[] { player }, ascensionLevel: 10, seed: "EVPROBE");
                LocalContext.NetId = player.NetId;
                RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
                var sel = new BotSelector(policy) { Player = player, Context = BotSelector.Ctx.Event };
                using var scope = SimCompat.UseSelector(player, new SimFix.Selector(sel));
                CardValues.Character = character; run.CurrentActIndex = 1;
                try { RunManager.Instance.GenerateRooms(); } catch { }
                player.Gold = 400; player.Creature.SetCurrentHpInternal((int)(player.Creature.MaxHp * 0.6m));
                var before = Snap(player, null); bool open = false;
                try
                {
                    var ev = canon.ToMutable();
                    await ev.BeginEvent(player, ev.CanonicalEncounter != null ? new MegaCrit.Sts2.Core.Multiplayer.Game.EventCombatSynchronizer(run, run) : null, false);
                    for (int i = 0; i < 12 && !ev.IsFinished && !player.Creature.IsDead; i++)
                    {
                        var opts = ev.CurrentOptions.Where(o => !o.IsLocked).ToList();
                        if (opts.Count == 0) break;
                        if (i >= path.Length) { open = true; for (int k = 0; k < opts.Count; k++) if (path.Length < 5) todo.Enqueue(path.Append(k).ToArray()); break; }
                        var o = opts[Math.Min(path[i], opts.Count - 1)]; names.Add(o.TextKey.Split('.').Last());
                        await o.Chosen();
                        await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                        if (EventFixes.Pending != null) { EventFixes.Pending = null; names.Add("(fight)"); break; }
                    }
                }
                catch (Exception e) { err = $" !! {Inner(e).GetType().Name}: {Inner(e).Message} @ {Inner(e).StackTrace?.Split('\n').FirstOrDefault()?.Trim()}"; open = false; }
                if (!open) { paths++; Console.WriteLine($"EV|{canon.GetType().Name}|{string.Join(" > ", names)}|{Diff(before, Snap(player, null))}{err}"); }
                try { RunManager.Instance.CleanUp(graceful: true); } catch { }
            }
        }
    }
}
