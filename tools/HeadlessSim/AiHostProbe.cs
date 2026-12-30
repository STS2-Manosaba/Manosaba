using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;

/// <summary>
/// aihost A,B [--enc ENC_ID] [--runs N] --manosaba-ai-teammate: a fight hosted like an online game (NetHostGameService without a network) in which
/// player 1 is a human (played by the simulator's bot, slowly) and player 2 the mod's AI teammate (Manosaba/AiTeammate) driven by its own code.
/// Checks that both play in the same turn and that the turn passes to the enemies.
/// </summary>
static class AiHostProbe
{
    /// <summary>A host nobody is connected to.</summary>
    sealed class NoNetHost(INetHostHandler handler) : AbstractTestNetHost(handler)
    {
        public override IEnumerable<ulong> ConnectedPeerIds => [];
        public override bool IsConnected => true;
        public override ulong NetId => 1;
        public override void Update() { }
        public override void SetHostIsClosed(bool isClosed) { }
        public override void SendMessageToClient(ulong peerId, byte[] bytes, int length, NetTransferMode mode, int channel = 0) => throw new InvalidOperationException($"message to {peerId}");
        public override void SendMessageToAll(byte[] bytes, int length, NetTransferMode mode, int channel = 0) { }
#if AI_PROBE_BETA
        public override void DisconnectClient(ulong peerId, NetError reason, bool now = false, string? debugReason = null) { }
#else
        public override void DisconnectClient(ulong peerId, NetError reason, bool now = false) { }
#endif
        public override void StopHost(NetError reason, bool now = false) { }
        public override string? GetRawLobbyIdentifier() => null;
        public override Task<NetErrorInfo?> StartHost(int maxClients) => Task.FromResult<NetErrorInfo?>(null);
    }

    static bool NoName(ref string __result) { __result = "?"; return false; }

    public static async Task<bool> Run(string[] characters, string seed, Policy policy, string encId)
    {
        var peer = AccessTools.TypeByName("Manosaba.AiTeammate.AiPeer") ?? throw new Exception("this Manosaba.dll has no AI teammate");
        if (AccessTools.Field(peer, "Enabled").GetValue(null) is not true) throw new Exception("start with --manosaba-ai-teammate");
        ulong aiId = (ulong)AccessTools.Field(peer, "FirstAiId").GetRawConstantValue()!;
        var human = Player.CreateForNewRun(Boot.Character(characters[0]), UnlockState.all, 1UL);
        var ai = Player.CreateForNewRun(Boot.Character(characters[1]), UnlockState.all, aiId);
        var run = RunState.CreateForTest([human, ai], ascensionLevel: RunSim.Ascension, seed: seed + "/" + encId);
        LocalContext.NetId = 1;
        foreach (var t in new[] { "Multiplayer.Serialization.MessageTypes", "GameActions.Multiplayer.ActionTypes" })
            AccessTools.Method(AccessTools.TypeByName("MegaCrit.Sts2.Core." + t), "Initialize")?.Invoke(null, null);
        var net = new NetHostGameService(PeerVersionInfo.LocalDefault());
        await net.StartTestHost(new NoNetHost(net), 4);
        RunManager.Instance.SetUpTest(run, net);
        AccessTools.Method(peer, "Register").Invoke(null, [aiId]);
        // player names come from Steam or, here, from files the engine would have to open
        new Harmony("probe").Patch(AccessTools.PropertyGetter(typeof(MegaCrit.Sts2.Core.Entities.Creatures.Creature), "Name"), prefix: new HarmonyMethod(typeof(AiHostProbe), nameof(NoName)));
        if (Environment.GetCommandLineArgs().Contains("--without-ready"))   // shows that the test finds the fault it was written for
            new Harmony("probe").Unpatch(AccessTools.Method(typeof(CombatManager), "SetReadyToBeginEnemyTurn"), HarmonyPatchType.Postfix, "Manosaba");
        var sel = new BotSelector(policy.ForCharacter(characters[0])) { Player = human };
        using var scope = SimCompat.UseSelector(human, sel);
        // the driver is a Godot node; without the engine its _Process is called from here
        var dt = AccessTools.TypeByName("Manosaba.AiTeammate.AiTeammateDriver")!;
        object driver = RuntimeHelpers.GetUninitializedObject(dt);
        foreach (var f in dt.GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Where(f => f.DeclaringType == dt && f.FieldType.IsGenericType))
            f.SetValue(driver, Activator.CreateInstance(f.FieldType));
        var process = dt.GetMethod("_Process")!;
        void Tick() => process.Invoke(driver, [0.016]);
        async Task Until(Func<bool> cond, string what, int ms = 20000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!cond())
            {
                if (sw.ElapsedMilliseconds > ms) throw new TimeoutException($"stuck: {what}; human {human.PlayerCombatState?.Phase} T{human.PlayerCombatState?.TurnNumber}, ai {ai.PlayerCombatState?.Phase} T{ai.PlayerCombatState?.TurnNumber}"
                    + $" ready {CombatManager.Instance.IsPlayerReadyToEndTurn(human)}/{CombatManager.Instance.IsPlayerReadyToEndTurn(ai)}"
                    + $" running {RunManager.Instance.ActionExecutor.CurrentlyRunningAction}, state {RunManager.Instance.ActionExecutor.CurrentlyRunningAction?.State}, ai potions {string.Join("/", ai.Potions.Select(p => p.GetType().Name))}"
                    + $" hand {string.Join("/", ai.PlayerCombatState?.Hand.Cards.Select(c => c.GetType().Name) ?? [])} E {ai.PlayerCombatState?.Energy}");
                Tick();
                await Task.Delay(5);
            }
        }
        int aiPlays = 0, together = 0, turns = 0;
        try
        {
            RunManager.Instance.GenerateRooms();
            await RunManager.Instance.SetActInternal(0);
            var enc = ModelDb.AllEncounters.First(e => e.Id.Entry == encId).ToMutable();
            var room = new CombatRoom(enc, run);
            run.PushRoom(room);
            run.AppendToMapPointHistory(MegaCrit.Sts2.Core.Map.MapPointType.Monster, RoomType.Monster, null);
            var combat = room.CombatState;
            foreach (var p in run.Players) if (!combat.Players.Contains(p)) combat.AddPlayer(p);
            if (!enc.HaveMonstersBeenGenerated) enc.GenerateMonstersWithSlots(run);
            foreach (var (monster, slot) in enc.MonstersWithSlots) combat.AddCreature(combat.CreateCreature(monster, CombatSide.Enemy, slot));
            CombatManager.Instance.SetUpCombat(combat);
            await Hook.AfterRoomEntered(run, room);
            CombatManager.Instance.AfterCombatRoomLoaded();
            CardValues.Character = characters[0];
            bool Over() => !CombatManager.Instance.IsInProgress || human.Creature.IsDead && ai.Creature.IsDead;
            while (turns < 40)
            {
                await Until(() => Over() || (human.Creature.IsDead || human.PlayerCombatState is { Phase: PlayerTurnPhase.Play } h && h.TurnNumber > turns)
                                       && (ai.Creature.IsDead || ai.PlayerCombatState is { Phase: PlayerTurnPhase.Play } b && b.TurnNumber > turns), "start of the players' turn");
                if (Over()) break;
                turns++;
                int Played(Player p) => CombatManager.Instance.History.CardPlaysFinished.Count(e => e.CardPlay.Card.Owner == p);
                int aiBefore = Played(ai);
                if (!human.Creature.IsDead)
                {
                    var tried = new HashSet<CardModel>();
                    for (int g = 0; g < 40 && human.PlayerCombatState?.Phase == PlayerTurnPhase.Play && !Over(); g++)
                    {
                        if (policy.ForCharacter(characters[0]).ChooseCard(human, combat, turns, tried) is not { } pick) break;
                        tried.Add(pick.card);
                        pick.card.TryManualPlay(pick.target);
                        await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
                        for (int w = 0; w < 60; w++) { Tick(); await Task.Delay(5); }   // a human thinks: the AI has to play meanwhile
                    }
                    if (Over()) break;
                    if (Played(ai) > aiBefore) together++;
                    if (CardValues.Character != characters[0]) throw new Exception("the AI left its own settings behind: " + CardValues.Character);
                    int t = turns;
                    RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new EndPlayerTurnAction(human, human.PlayerCombatState!.TurnNumber));
                    await Until(() => Over() || human.PlayerCombatState?.Phase != PlayerTurnPhase.Play || human.PlayerCombatState.TurnNumber > t || human.Creature.IsDead, "the turn does not pass to the enemies");
                }
                else await Until(() => Over() || ai.PlayerCombatState?.TurnNumber > turns || ai.PlayerCombatState?.Phase != PlayerTurnPhase.Play, "the AI alone does not end its turn");
                aiPlays += Math.Max(0, Played(ai) - aiBefore);   // the history is empty when the fight is over
            }
            Console.WriteLine($"OK {string.Join("+", characters)} {encId}: {turns} turns, AI played {aiPlays} cards, {together} turns together with the human, "
                + $"HP {human.Creature.CurrentHp}/{ai.Creature.CurrentHp}, enemies left {combat.Enemies.Count(e => e.IsAlive)}, over {Over()}");
            if (human.Creature.IsDead || ai.Creature.IsDead) return aiPlays > 0 && Over();
            // the chest: the AI gets its gold too
            int gold = ai.Gold;
            await RunManager.Instance.OneOffSynchronizer.DoLocalTreasureRoomRewards();
            await Until(() => ai.Gold > gold, "no chest gold for the AI", 5000);
            // the shop: the AI buys, and the party can leave
            await MegaCrit.Sts2.Core.Commands.PlayerCmd.GainGold(400, ai);
            int cards = ai.Deck.Cards.Count, relics = ai.Relics.Count, potions = ai.Potions.Count(), rich = ai.Gold;
#if AI_PROBE_BETA
            var shops = RunManager.Instance.MerchantSynchronizer;
            shops.OnMerchantEntered();
            _ = (Task)AccessTools.Method(AccessTools.TypeByName("Manosaba.AiTeammate.AiShop"), "Visit").Invoke(null, [run, new MerchantRoom()])!;
            shops.BeforeLocalMerchantExited();
            var left = shops.WaitForAllPlayersLeaving();
            await Until(() => left.IsCompleted, "the party cannot leave the shop");
#else
            var shop = new MerchantRoom();
            SimCompat.ShopInventory(run, ai, shop);
            var visit = (Task)AccessTools.Method(AccessTools.TypeByName("Manosaba.AiTeammate.AiShop"), "Visit").Invoke(null, [run, shop])!;
            await Until(() => visit.IsCompleted, "the AI does not finish its purchases");
#endif
            Console.WriteLine($"   chest gold {rich - 400 - gold}; shop: spent {rich - ai.Gold}, cards +{ai.Deck.Cards.Count - cards}, relics +{ai.Relics.Count - relics}, potions {ai.Potions.Count() - potions:+0;-0;0}; shop done");
            // rewards of a fight
            cards = ai.Deck.Cards.Count; rich = ai.Gold;
            var offered = MegaCrit.Sts2.Core.Commands.RewardsCmd.OfferForRoomEnd(ai, room);
            await Until(() => offered.IsCompleted, "the AI does not finish its rewards");
            Console.WriteLine($"   rewards: gold +{ai.Gold - rich}, cards +{ai.Deck.Cards.Count - cards}");
            // rest site: everybody rests, then the party goes on
            int hp = ai.Creature.CurrentHp, up = ai.Deck.Cards.Count(c => c.IsUpgraded);
            var rest = RunManager.Instance.RestSiteSynchronizer;
            rest.BeginRestSite();
            var chosen = rest.ChooseLocalOption(0);
            await Until(() => chosen.IsCompleted, "the human cannot rest");
            rest.BeforeLocalRestSiteExited();
            var rested = rest.AfterAllRestSitesCompleted();
            await Until(() => rested.IsCompleted, "the party cannot leave the rest site");
            Console.WriteLine($"   rest site: HP {hp} -> {ai.Creature.CurrentHp}, upgraded cards +{ai.Deck.Cards.Count(c => c.IsUpgraded) - up}");
            // relics of a treasure room
            relics = ai.Relics.Count;
            var chest = RunManager.Instance.TreasureRoomRelicSynchronizer;
            chest.BeginRelicPicking();
            chest.PickRelicLocally(0);
            await Until(() => chest.CurrentRelics == null, "the relics are not handed out");
            Console.WriteLine("   treasure: every vote received");   // the relics themselves are handed out by the screen (RelicsAwarded)
            // events: its own copy, and one in which the party votes
            var events = RunManager.Instance.EventSynchronizer;
            foreach (bool shared in new[] { false, true })
                foreach (var ev in ModelDb.AllEvents.Where(e => e.IsShared == shared && e.LayoutType == MegaCrit.Sts2.Core.Events.EventLayoutType.Default && e.IsAllowed(run)).OrderBy(e => e.Id.Entry).Take(200))
                {
                    try
                    {
                        events.BeginEvent(ev);
                        if (shared)
                            for (int step = 0; step < 6 && !events.GetEventForPlayer(ai).IsFinished; step++)
                            {
                                var opts = events.GetLocalEvent().CurrentOptions.ToList();
                                int o = opts.FindLastIndex(x => !x.IsLocked);
                                if (o < 0) break;
                                events.ChooseLocalOption(o);
                                await Until(() => run.Players.All(p => !events.GetPlayerVote(p).HasValue), "shared event waits for votes", 5000);
                                await events.AwaitPendingOptionTasks();
                            }
                        else await Until(() => events.GetEventForPlayer(ai).IsFinished, "the AI does not finish its event", 12000);
                        Console.WriteLine($"   event {ev.Id.Entry} (shared {shared}): AI finished {events.GetEventForPlayer(ai).IsFinished}");
                    }
                    catch (Exception e) { while (e is TargetInvocationException { InnerException: { } i }) e = i; Console.WriteLine($"   event {ev.Id.Entry} (shared {shared}) FAILED: {e.GetType().Name} {e.Message.Split(';')[0]}"); }
                    if (!CombatManager.Instance.IsInProgress) try { events.BeforeExitingRoom(); } catch { }
                }
            return aiPlays > 0 && Over();
        }
        catch (Exception e)
        {
            while (e is TargetInvocationException { InnerException: { } i }) e = i;
            Console.WriteLine($"FAILED {string.Join("+", characters)} {encId} turn {turns}, AI plays {aiPlays}: {e.GetType().Name} {e.Message}\n{e.StackTrace?.Split('\n').FirstOrDefault()}");
            return false;
        }
        finally
        {
            AccessTools.Method(peer, "Clear").Invoke(null, null);
            try { CombatManager.Instance.Reset(graceful: true); } catch { }
            try { RunManager.Instance.CleanUp(graceful: true); } catch { }
        }
    }
}
