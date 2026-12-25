using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

/// <summary>
/// probe Char [--only A,B]: checks single effects by running them, without a bot.
///   R| every relic: what picking it up changes, and what is different on turn 1 of a fight, against the same fight without it
///   P| every potion: what drinking it on turn 1 changes, now and after the enemy turn
///   D| what keeps the player alive: 999 damage with the relic / potion held
///   N| every power: applied to the player and to the enemy, two cards played, two enemy turns (errors and what differs)
///   C| every card of the character's pool and the colorless pool, played on turn 1 with 10 energy
/// --kind RPDNC picks the parts. "(nothing)" or an engine error next to a model is a candidate for "has no effect in the simulator".
/// </summary>
static partial class RunSim
{
    static Dictionary<string, string> Snap(Player p, ICombatState? c)
    {
        static string Pw(Creature x) => string.Join(" ", x.Powers.Select(w => w.GetType().Name.Replace("Power", "") + w.Amount));
        static string Cd(IEnumerable<CardModel> l) => string.Join(" ", l.Select(k => k.GetType().Name + (k.IsUpgraded ? "+" : "") + (k.Enchantment != null ? "@" + k.Enchantment.GetType().Name : "")).OrderBy(s => s, StringComparer.Ordinal));
        var d = new Dictionary<string, string>
        {
            ["hp"] = $"{p.Creature.CurrentHp}/{p.Creature.MaxHp}", ["gold"] = p.Gold.ToString(), ["deck"] = Cd(p.Deck.Cards), ["slots"] = p.MaxPotionCount.ToString(),
            ["pots"] = string.Join(" ", p.Potions.Select(x => x.GetType().Name)), ["relics"] = string.Join(" ", p.Relics.Select(r => r.GetType().Name)),
        };
        if (c == null || p.PlayerCombatState is not { } s) return d;
        d["blk"] = p.Creature.Block.ToString(); d["E"] = $"{s.Energy}/{s.MaxEnergy}"; d["pw"] = Pw(p.Creature);
        d["hand"] = string.Join(" ", s.Hand.Cards.Select(k => k.GetType().Name + (k.IsUpgraded ? "+" : "") + ":" + (k.EnergyCost.CostsX ? "X" : k.EnergyCost.GetResolved().ToString())).OrderBy(x => x, StringComparer.Ordinal));
        d["draw"] = s.DrawPile.Cards.Count.ToString(); d["disc"] = s.DiscardPile.Cards.Count.ToString(); d["exh"] = s.ExhaustPile.Cards.Count.ToString();
        d["orbs"] = s.OrbQueue == null ? "" : s.OrbQueue.Capacity + "[" + string.Join(" ", s.OrbQueue.Orbs.Select(o => o.GetType().Name)) + "]";
        d["foes"] = string.Join("; ", c.Enemies.Select(e => $"{e.Monster?.GetType().Name} {e.CurrentHp}+{e.Block} {Pw(e)}"));
        d["pets"] = string.Join(" ", c.PlayerCreatures.Where(x => x != p.Creature).Select(x => $"{x.Monster?.GetType().Name}{x.CurrentHp}"));
        return d;
    }
    static string Diff(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        static string Words(string x, string y)   // word lists: only what was added / removed
        {
            var l = x.Split(' ').ToList(); var add = new List<string>();
            foreach (var w in y.Split(' ')) if (!l.Remove(w)) add.Add(w);
            return (l.Count > 0 ? "-[" + string.Join(" ", l) + "]" : "") + (add.Count > 0 ? "+[" + string.Join(" ", add) + "]" : "");
        }
        var o = b.Where(kv => a.TryGetValue(kv.Key, out var v) ? v != kv.Value : kv.Value != "")
            .Select(kv => kv.Key + " " + (kv.Key is "deck" or "hand" or "relics" or "pots" or "pw" ? Words(a.GetValueOrDefault(kv.Key, ""), kv.Value) : a.GetValueOrDefault(kv.Key, "") + " -> " + kv.Value)).ToList();
        return o.Count == 0 ? "(nothing)" : string.Join(" | ", o);
    }

    public static async Task Probe(string character, Policy policy0, HashSet<string>? only, string kind)
    {
        CardValues.Character = character; Ascension = 10;
        var policy = policy0.ForCharacter(character);
        // act: pick-up or turn-1 action under test; returns snapshots (before pick-up, after pick-up, turn 1, after the action, next turn)
        async Task<(List<Dictionary<string, string>> s, List<string> errs)> One(string enc, Func<Player, Task>? pickup, Func<Player, ICombatState, Task>? play)
        {
            var player = Player.CreateForNewRun(Boot.Character(character), UnlockState.all, 1uL);
            foreach (var id in new[] { "Bludgeon", "ShrugItOff", "Inflame", "Backflip", "TwinStrike" }) AddCardToDeck(player, id);
            var run = RunState.CreateForTest(new[] { player }, acts: null, ascensionLevel: 10, seed: "PROBE");
            LocalContext.NetId = player.NetId;
            RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
            var bot = new BotSelector(policy) { Player = player, Context = BotSelector.Ctx.Event };
            SimFix.NewRun(bot);
            using var _ = SimCompat.UseSelector(player, new SimFix.Selector(bot));
            var outp = new List<Dictionary<string, string>>(); var errs = new List<string>();
            try
            {
                RunManager.Instance.GenerateRooms();
                await RunManager.Instance.FinalizeStartingRelics();
                await RunManager.Instance.SetActInternal(0);
                run.AddVisitedMapCoord(run.Map.StartingMapPoint.coord);
                player.Gold = 200; player.Creature.SetCurrentHpInternal(player.Creature.MaxHp * 0.6m);
                run.AppendToMapPointHistory(MegaCrit.Sts2.Core.Map.MapPointType.Monster, RoomType.Monster, null);
                RunManager.Instance.ActionExecutor.Unpause();
                outp.Add(Snap(player, null));
                try { if (pickup != null) await pickup(player); await RunManager.Instance.ActionExecutor.FinishedExecutingActions(); } catch (Exception e) { errs.Add("pickup " + Inner(e).GetType().Name + " " + Inner(e).Message); }
                outp.Add(Snap(player, null));
                var room = new CombatRoom(ModelDb.AllEncounters.First(e => e.Id.Entry == enc).ToMutable(), run);
                run.PushRoom(room);
                await Hook.BeforeRoomEntered(run, room);
                var combat = room.CombatState;
                combat.AddPlayer(player);
                room.Encounter.GenerateMonstersWithSlots(run);
                foreach (var (m, slot) in room.Encounter.MonstersWithSlots) combat.AddCreature(combat.CreateCreature(m, CombatSide.Enemy, slot));
                CombatManager.Instance.SetUpCombat(combat);
                await Hook.AfterRoomEntered(run, room);
                bot.Context = BotSelector.Ctx.Combat;
                CombatManager.Instance.AfterCombatRoomLoaded();
                bool Ready(int t) => !CombatManager.Instance.IsInProgress || player.PlayerCombatState?.Phase == PlayerTurnPhase.Play && player.PlayerCombatState.TurnNumber >= t;
                await WaitUntil(() => Ready(1));
                outp.Add(Snap(player, combat));
                if (play != null)
                {
                    try { await play(player, combat); await RunManager.Instance.ActionExecutor.FinishedExecutingActions(); } catch (Exception e) { errs.Add("use " + Inner(e).GetType().Name + " " + Inner(e).Message); }
                    outp.Add(Snap(player, combat));
                    if (CombatManager.Instance.IsInProgress) { PlayerCmd.EndTurn(player, canBackOut: false); await WaitUntil(() => Ready(2)); }
                    outp.Add(Snap(player, combat));
                }
            }
            catch (Exception e) { errs.Add(Inner(e).GetType().Name + " " + Inner(e).Message); }
            finally
            {
                errs.AddRange(SimFix.TakeSilent());
                try { CombatManager.Instance.Reset(graceful: true); } catch { }
                try { RunManager.Instance.CleanUp(graceful: true); } catch { }
                try { CombatManager.Instance.Reset(graceful: false); } catch { }
            }
            return (outp, errs);
        }
        string E(List<string> l) => l.Count == 0 ? "" : "  !! " + string.Join(" ;; ", l.Distinct().Take(3));
        bool Want(object m) => only == null || only.Contains(m.GetType().Name);
        const string Foe = "NIBBITS_WEAK";
        var b0 = await One(Foe, null, null);
        var w0 = await One(Foe, null, (_, _) => Task.CompletedTask);
        Console.WriteLine("BASE " + E(b0.errs) + string.Join(" | ", b0.s.Last().Select(kv => kv.Key + " " + kv.Value)));
        if (kind.Contains('R')) foreach (var r in ModelDb.AllRelics.Where(Want).OrderBy(r => r.GetType().Name))
        {
            var (s, e) = await One(Foe, p => RelicCmd.Obtain(r.ToMutable(), p), (_, _) => Task.CompletedTask);
            string up = s.Count > 1 ? Diff(s[0], s[1]) : "?";
            // fight: against the fight without the relic, leaving out what the pick-up already changed
            string fight = s.Count > 2 ? Diff(b0.s[2], s[2]) : "?";
            string idle = s.Count > 4 ? Diff(w0.s[4], s[4]) : "?";   // turn 2, no card played on turn 1
            Console.WriteLine($"R|{r.GetType().Name}|{r.Rarity}|{up}|{fight}|{idle}{E(e)}");
        }
        if (kind.Contains('P')) foreach (var po in ModelDb.AllPotions.Where(Want).OrderBy(r => r.GetType().Name))
        {
            var (s, e) = await One(Foe, p => { p.AddPotionInternal(po.ToMutable(), silent: true); return Task.CompletedTask; }, async (p, c) =>
            {
                var m = p.Potions.First(x => x.GetType() == po.GetType());
                await UsePotionList(p, c, new List<PotionModel> { m });
                if (p.Potions.Contains(m)) throw new InvalidOperationException("not used (" + m.Usage + "," + m.TargetType + ")");
            });
            Console.WriteLine($"P|{po.GetType().Name}|{po.Rarity}|{(s.Count > 3 ? Diff(s[2], s[3]) : "?")}|{(s.Count > 4 ? Diff(w0.s[4], s[4]) : "?")}{E(e)}");
        }
        var ctx = new MegaCrit.Sts2.Core.GameActions.Multiplayer.ThrowingPlayerChoiceContext();
        async Task Hand(Player p, int n)   // plays the first n playable cards of the hand
        {
            for (int k = 0; k < n && CombatManager.Instance.IsInProgress; k++)
            {
                var c = p.PlayerCombatState!.Hand.Cards.FirstOrDefault(x => x.CanPlay(out _, out _));
                if (c == null) return;
                c.TryManualPlay(c.TargetType == TargetType.AnyEnemy ? p.Creature.CombatState!.Enemies.FirstOrDefault(e => e.IsAlive) : null);
                await RunManager.Instance.ActionExecutor.FinishedExecutingActions();
            }
        }
        if (kind.Contains('D')) foreach (var what in new[] { "", "LizardTail", "FairyInABottle" })
        {
            var (s, e) = await One(Foe, async p =>
            {
                if (what == "LizardTail") await RelicCmd.Obtain(ModelDb.AllRelics.First(r => r.GetType().Name == what).ToMutable(), p);
                if (what == "FairyInABottle") p.AddPotionInternal(ModelDb.AllPotions.First(r => r.GetType().Name == what).ToMutable(), silent: true);
            }, (p, c) => CreatureCmd.Damage(ctx, p.Creature, 999, MegaCrit.Sts2.Core.ValueProps.ValueProp.Unpowered, c.Enemies[0]));
            Console.WriteLine($"D|{(what == "" ? "none" : what)}|{(s.Count > 3 ? Diff(s[2], s[3]) : "?")}{E(e)}");
        }
        if (kind.Contains('N'))
        {
            var n0 = await One(Foe, null, (p, _) => Hand(p, 2));
            foreach (var t in ModelDb.AllAbstractModelSubtypes.Where(t => typeof(PowerModel).IsAssignableFrom(t) && !t.IsAbstract && !t.Name.Contains("Mock")).OrderBy(t => t.Name))
            {
                if (only != null && !only.Contains(t.Name)) continue;
                foreach (bool foe in new[] { false, true })
                {
                    var (s, e) = await One(Foe, null, async (p, c) =>
                    {
                        var m = ((PowerModel)ModelDb.GetById<PowerModel>(ModelDb.GetId(t))).ToMutable();
                        await PowerCmd.Apply(ctx, m, foe ? c.Enemies[0] : p.Creature, 2, p.Creature, null);
                        await Hand(p, 2);
                    });
                    Console.WriteLine($"N|{t.Name}|{(foe ? "enemy" : "self")}|{(s.Count > 3 ? Diff(n0.s[3], s[3]) : "?")}|{(s.Count > 4 ? Diff(n0.s[4], s[4]) : "?")}{E(e)}");
                }
            }
        }
        if (kind.Contains('C'))
        {
            var pool = Boot.Character(character).CardPool.AllCards.Concat(ModelDb.CardPool<MegaCrit.Sts2.Core.Models.CardPools.ColorlessCardPool>().AllCards)
                .Where(Want).DistinctBy(k => k.GetType()).OrderBy(k => k.GetType().Name).ToList();
            foreach (var k in pool)
            {
                bool played = false;
                var (s, e) = await One(Foe, null, async (p, c) =>
                {
                    p.PlayerCombatState!.Energy = 10;
                    var m = c.CreateCard(k, p);
                    await CardPileCmd.AddGeneratedCardsToCombat(new[] { m }, PileType.Hand, p);
                    played = m.CanPlay(out _, out _) && m.TryManualPlay(m.TargetType == TargetType.AnyEnemy ? c.Enemies.First() : null);
                });
                Console.WriteLine($"C|{k.GetType().Name}|{k.Type}|{(played ? "" : "NOT PLAYED ")}{(s.Count > 3 ? Diff(s[2], s[3]) : "?")}|{(s.Count > 4 ? Diff(w0.s[4], s[4]) : "?")}{E(e)}");
            }
        }
    }
}
