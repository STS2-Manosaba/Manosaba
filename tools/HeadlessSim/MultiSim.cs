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
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.Core.Entities.Cards;

static partial class RunSim
{
    /// <summary>
    /// P1: full multiplayer run. Player 1 leads (map path, events); combat, rewards, rest, shop and treasure are per player
    /// with each player's own character policy. Returns one RunResult per player; Won = party cleared every act.
    /// </summary>
    public static async Task<List<RunResult>> MultiRun(string[] characters, string seed, Policy policy)
    {
        var players = characters.Select((c, i) => Player.CreateForNewRun(Boot.Character(c), UnlockState.all, (ulong)(i + 1))).ToList();
        var results = characters.Select(c => new RunResult { Character = c, Seed = seed }).ToList();
        var res = results[0];
        var leader = players[0];
        CardValues.Multiplayer = true;   // before ForCharacter: it adds the "+mp" values
        PartyInfo = players.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => (policy.ForCharacter(characters[x.i]), characters[x.i]));
        Party = players; Policy.Team = PartyRules.TeamValue; Policy.HitHook = PartyRules.Hit; Policy.FfHook = PartyRules.FfOn; Policy.FfHitHook = PartyRules.FfHit; CardValues.Multiplayer = true;
        var run = RunState.CreateForTest(players.ToArray(), acts: RunSim.ActsFor(seed), ascensionLevel: Ascension, seed: seed);
        LocalContext.NetId = leader.NetId;
        RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
        var sel = new BotSelector(PartyInfo[leader].pol) { Player = leader, ExploreRng = new System.Random(StableHash(seed + "/explore")) };
        SimFix.NewRun(sel);
        using var selScope = SimCompat.UseSelector(players, new SimFix.Selector(sel));
        var rng = new System.Random(StableHash(seed) ^ 0x5eed);
        bool Wiped() => players.All(p => p.Creature.IsDead);
        bool won = false;
        try
        {
            RunManager.Instance.GenerateRooms();
            if (FinalizeRelics) await RunManager.Instance.FinalizeStartingRelics();
            SwitchTo(leader, sel);
            int floor = 0;
            for (int act = 0; act < Math.Min(run.Acts.Count, MaxActs); act++)
            {
                foreach (var r in results) r.Act = act;
                await RunManager.Instance.SetActInternal(act);
                var map = run.Map;
                MapPoint? point = map.StartingMapPoint;
                while (point != null)
                {
                    floor++;
                    foreach (var r in results) r.Floor = floor;
                    var log = new RoomLog { Act = act + 1, Floor = floor, HpBefore = leader.Creature.CurrentHp };
                    var hpBefore = players.Select(p => p.Creature.CurrentHp).ToList();
                    var deckBefore = RoomSnapshots ? players.Select(p => p.Deck.Cards.Select(c => c.GetType().Name + (c.IsUpgraded ? "+" : "") + "|" + c.Rarity).ToList()).ToList() : null;
                    var relicsBefore = RoomSnapshots ? players.Select(p => p.Relics.Select(r => r.GetType().Name + "|" + r.Rarity + "|" + RelicState(r)).ToList()).ToList() : null;
                    int bossesBefore = res.BossesKilled;
                    PreBoss = point.Children.Any(c => c.PointType == MapPointType.Boss);
                    Decisions.RestPoint = point;
                    Decisions.RestFights = res.Rooms.Select(r => new Decisions.Fight(r.Act, r.Type, Math.Max(0, r.HpBefore - r.HpAfter) / (double)leader.Creature.MaxHp)).ToList();
                    await Visit(run, leader, point, PartyInfo[leader].pol, sel, res, log, new System.Random(StableHash(seed + "/" + floor)));
                    SwitchTo(leader, sel);
                    log.HpAfter = leader.Creature.CurrentHp;
                    for (int i = 0; i < players.Count; i++)
                    {
                        var li = i == 0 ? log : new RoomLog { Act = log.Act, Floor = floor, Type = log.Type, Detail = log.Detail, Turns = log.Turns };
                        li.HpBefore = hpBefore[i]; li.HpAfter = players[i].Creature.CurrentHp;
                        if (deckBefore != null) { li.Deck = deckBefore[i]; li.Relics = relicsBefore![i]; }
                        results[i].Rooms.Add(li);
                    }
                    if (Verbose) Console.WriteLine($"  A{log.Act} F{floor,2} {log.Type,-9} {log.Detail,-34} " + string.Join("  ", players.Select(p => $"{p.Creature.CurrentHp}/{p.Creature.MaxHp}")));
                    if (Wiped() || log.Type == "Boss" && res.BossesKilled == bossesBefore)
                    {
                        for (int i = 0; i < results.Count; i++) { results[i].DeathCause = log.Detail; results[i].PotionsAtDeath = string.Join("/", players[i].Potions.Select(x => x.GetType().Name)); }
                        goto done;
                    }
                    if (point == map.SecondBossMapPoint || point == map.BossMapPoint && (map.SecondBossMapPoint == null || !SimFix.On("second_boss"))) break;   // A10: two bosses in the last act
                    if (policy["mp_vote"] > 0)
                    {
                        // bots talk it over: every living player votes with its own planner; majority wins, ties go to the weakest player's pick
                        var votes = new List<(MapPoint? pt, double hp)>();
                        for (int i = 0; i < players.Count; i++)
                            if (!players[i].Creature.IsDead)
                            {
                                SwitchTo(players[i], sel);
                                votes.Add((ChoosePath(point, players[i], PartyInfo[players[i]].pol, rng, results[i], act), (double)players[i].Creature.CurrentHp / Math.Max(1, players[i].Creature.MaxHp)));
                            }
                        SwitchTo(leader, sel);
                        point = votes.GroupBy(v => v.pt).OrderByDescending(g => g.Count()).ThenBy(g => g.Min(v => v.hp)).First().Key;
                    }
                    else point = ChoosePath(point, leader, PartyInfo[leader].pol, rng, res, act);
                }
            }
            foreach (var r in results) r.ActsTotal = Math.Min(run.Acts.Count, MaxActs);
            won = !Wiped() && res.BossesKilled >= res.ActsTotal + (SimFix.On("second_boss") && run.Acts.Take(res.ActsTotal).Any(a => a.HasSecondBoss) ? 1 : 0);
        }
        catch (Exception e)
        {
            res.Errors++;
            res.ErrorMessages.Add("run: " + Inner(e).GetType().Name + ": " + Inner(e).Message + " @ " + Inner(e).StackTrace?.Split('\n').FirstOrDefault()?.Trim());
        }
        done:
        try
        {
            for (int i = 0; i < players.Count; i++)
            {
                results[i].BossesKilled = res.BossesKilled; results[i].Combats = res.Combats; results[i].Elites = res.Elites;
                if (i > 0) { results[i].Errors = res.Errors; results[i].ErrorMessages = res.ErrorMessages; }
                Finish(results[i], players[i], sel, won);
            }
        }
        finally
        {
            Party = null; PartyInfo = new(); CardValues.Multiplayer = false;
            try { RunManager.Instance.CleanUp(graceful: true); } catch { }
            try { CombatManager.Instance.Reset(graceful: false); } catch { }
        }
        return results;
    }

    /// <summary>One member of a team snapshot: character, deck ("Card[+]"), relics ("Relic|rarity|state").</summary>
    public record TeamMember(string Character, List<string> Deck, List<string> Relics);

    /// <summary>
    /// P3 team trial: build the team from snapshots, add <paramref name="extra"/> cards to member <paramref name="target"/>,
    /// fight one encounter at full HP. Returns team win (someone alive), team HP loss share (sum lost / sum max; 1 on a loss), turns.
    /// </summary>
    public static async Task<(bool win, double loss, int turns)> TeamTrial(IReadOnlyList<TeamMember> team, int target, IEnumerable<string> extra,
        string seed, string encId, Policy policy)
    {
        var players = new List<Player>();
        for (int i = 0; i < team.Count; i++)
        {
            var m = team[i];
            var p = Player.CreateForNewRun(Boot.Character(m.Character), UnlockState.all, (ulong)(i + 1));
            foreach (var k in p.Deck.Cards.ToList()) p.Deck.RemoveInternal(k);
            foreach (var id in m.Deck) AddCardToDeck(p, id.Split('|')[0].TrimEnd('+'), id.Split('|')[0].EndsWith('+'));
            foreach (var entry in m.Relics)
            {
                var parts = entry.Split('|');
                var have = p.Relics.FirstOrDefault(r => r.GetType().Name == parts[0]);
                if (have == null && ModelDb.AllRelics.FirstOrDefault(r => r.GetType().Name == parts[0]) is { } rel)
                    try { have = rel.ToMutable(); p.AddRelicInternal(have, silent: true); } catch { have = null; }
                if (have != null && parts.Length > 2 && RestoreRelicState) SetRelicState(have, parts[2]);
            }
            if (i == target) foreach (var id in extra) AddCardToDeck(p, id.TrimEnd('+'), id.EndsWith('+'));
            players.Add(p);
        }
        CardValues.Multiplayer = true;   // before ForCharacter: it adds the "+mp" values
        PartyInfo = players.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => (policy.ForCharacter(team[x.i].Character), team[x.i].Character));
        Party = players; Policy.Team = PartyRules.TeamValue; Policy.HitHook = PartyRules.Hit; Policy.FfHook = PartyRules.FfOn; Policy.FfHitHook = PartyRules.FfHit; CardValues.Multiplayer = true;
        var leader = players[0];
        var run = RunState.CreateForTest(players.ToArray(), ascensionLevel: Ascension, seed: seed + "/" + encId);
        LocalContext.NetId = leader.NetId;
        RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
        var sel = new BotSelector(PartyInfo[leader].pol) { Player = leader };
        using var selScope = SimCompat.UseSelector(players, sel);
        var res = new RunResult { Character = team[0].Character, Seed = seed };
        try
        {
            RunManager.Instance.GenerateRooms();
            SwitchTo(leader, sel);
            await RunManager.Instance.SetActInternal(EncAct.TryGetValue(encId, out var ea) ? ea : 0);
            var enc = ModelDb.AllEncounters.First(e => e.Id.Entry == encId).ToMutable();
            var room = new CombatRoom(enc, run);
            var log = new RoomLog { Type = room.RoomType.ToString() };
            run.PushRoom(room);
            double max = players.Sum(p => (double)p.Creature.MaxHp);
            try { await Combat(run, leader, room, PartyInfo[leader].pol, sel, res, log, giveRewards: false); }
            catch (Exception e) { res.Errors++; res.ErrorMessages.Add(encId + ": " + Inner(e).Message); }
            finally
            {
                try { await room.Exit(run); } catch { }
                try { CombatManager.Instance.Reset(graceful: true); } catch { }
                if (run.CurrentRoom == room) run.PopCurrentRoom();
            }
            bool win = players.Any(p => !p.Creature.IsDead) && res.Errors == 0 && !log.Detail.Contains("stalemate");
            double lost = players.Sum(p => (double)p.Creature.MaxHp - Math.Max(0, p.Creature.CurrentHp));
            return (win, win ? lost / max : 1.0, log.Turns);
        }
        finally
        {
            Party = null; PartyInfo = new(); CardValues.Multiplayer = false;
            try { RunManager.Instance.CleanUp(graceful: true); } catch { }
            try { CombatManager.Instance.Reset(graceful: false); } catch { }
        }
    }

    public static async Task<string> MultiProbe(string[] characters, string seed, Policy policy, string encId)
    {
        var players = characters.Select((c, i) => Player.CreateForNewRun(Boot.Character(c), UnlockState.all, (ulong)(i + 1))).ToList();
        var run = RunState.CreateForTest(players.ToArray(), ascensionLevel: Ascension, seed: seed + "/" + encId);
        LocalContext.NetId = players[0].NetId;
        RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
        var sel = new BotSelector(policy) { Player = players[0] };
        using var selScope = SimCompat.UseSelector(players, sel);
        var sb = new System.Text.StringBuilder();
        if (AuditPath != null) AuditContext.Value = new { characters, seed, encId };
        Party = players; Policy.Team = PartyRules.TeamValue; Policy.HitHook = PartyRules.Hit; Policy.FfHook = PartyRules.FfOn; Policy.FfHitHook = PartyRules.FfHit;
        CardValues.Multiplayer = true;   // before ForCharacter: it adds the "+mp" values
        PartyInfo = players.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => (policy.ForCharacter(characters[x.i]), characters[x.i]));
        CardValues.Multiplayer = true;
        try
        {
            RunManager.Instance.GenerateRooms();
            if (FinalizeRelics) await RunManager.Instance.FinalizeStartingRelics();
            await RunManager.Instance.SetActInternal(EncAct.TryGetValue(encId, out var ea) ? ea : 0);
            var enc = ModelDb.AllEncounters.First(e => e.Id.Entry == encId).ToMutable();
            var room = new CombatRoom(enc, run);
            run.PushRoom(room);
            if (AuditPath != null) Audit(new { seed, encId, party = players.Select(AuditPlayer) });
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
                        var pick = SwitchTo(p, sel)!.ChooseCard(p, combat, turns, tried);
                        if (pick == null) break;
                        tried.Add(pick.Value.card);
                        EnsureCardId(pick.Value.card);
                        if (AuditPath != null) Audit(new { actor = p.NetId, play = pick.Value.card.GetType().Name,
                            target = players.FirstOrDefault(q => q.Creature == pick.Value.target)?.NetId });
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
            if (AuditPath != null) Audit(new { turns, end = players.Select(AuditPlayer),
                outcome = Outcome(null, turns >= 40 && CombatManager.Instance.IsInProgress, !AllDead() && combat.Enemies.Any(e => e.IsAlive), AllDead()) });
            sb.AppendLine($"end turns {turns} inProgress {CombatManager.Instance.IsInProgress} players " + string.Join(", ", players.Select(p => $"{p.Character.GetType().Name} {p.Creature.CurrentHp}/{p.Creature.MaxHp}")));
            try { await room.Exit(run); } catch { }
        }
        catch (Exception e) { sb.AppendLine("ERROR " + Inner(e)); }
        finally
        {
            try { CombatManager.Instance.Reset(graceful: true); } catch { }
            try { RunManager.Instance.CleanUp(graceful: true); } catch { }
            Party = null;
            PartyInfo = new();
            CardValues.Multiplayer = false;
        }
        return sb.ToString();
    }
}
