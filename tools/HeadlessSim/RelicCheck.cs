#if !MANOSABA_MOD   // simulator only (study tool): what the shop plan buys and which ancient relic is taken, without playing a run
using System.Text.Json;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

static partial class RunSim
{
    /// <summary>
    /// reliccheck X --spec fights.json: for every recorded deck / relics / act a fresh merchant (gold 100-400 by index) and the three-relic offer of each ancient.
    /// Prints "SH|index|act|gold|relic:cost:value,...|remove cost|bought" and "AN|index|act|ancient|options|choice"; same seeds for every policy.
    /// </summary>
    public static async Task RelicCheck(string specFile, Policy policy0)
    {
        int i = -1;
        foreach (var f in JsonDocument.Parse(File.ReadAllText(specFile)).RootElement.EnumerateArray())
        {
            i++;
            string ch = f.GetProperty("character").GetString()!; int act = f.GetProperty("act").GetInt32() - 1;
            try
            {
                CardValues.Character = ch; var policy = policy0.ForCharacter(ch); Ascension = 10;
                var player = Player.CreateForNewRun(Boot.Character(ch), UnlockState.all, 1uL);
                foreach (var k in player.Deck.Cards.ToList()) player.Deck.RemoveInternal(k);
                foreach (var d in f.GetProperty("deck").EnumerateArray()) { var id = d.GetString()!; AddCardToDeck(player, id.TrimEnd('+'), id.EndsWith('+')); }
                foreach (var r in f.GetProperty("relics").EnumerateArray())
                {
                    var rn = r.GetString()!.Split('|')[0];
                    if (player.Relics.All(x => x.GetType().Name != rn) && ModelDb.AllRelics.FirstOrDefault(x => x.GetType().Name == rn) is { } rel)
                        try { player.AddRelicInternal(rel.ToMutable(), silent: true); } catch { }
                }
                var run = RunState.CreateForTest(new[] { player }, ascensionLevel: 10, seed: "RC" + i);
                LocalContext.NetId = player.NetId;
                RunManager.Instance.SetUpTest(run, new NetSingleplayerGameService());
                using var _ = SimCompat.UseSelector(player, new BotSelector(policy) { Player = player });
                RunManager.Instance.GenerateRooms();
                await RunManager.Instance.SetActInternal(act);
                player.Creature.SetMaxHpInternal(f.GetProperty("maxHp").GetInt32()); player.Creature.SetCurrentHpInternal(f.GetProperty("hp").GetInt32());
                player.Gold = 100 + i * 37 % 300;
                var inv = MerchantInventory.CreateForNormalMerchant(player);
                string rel3 = string.Join(",", inv.RelicEntries.Where(e => e.Model != null).Select(e => $"{e.Model!.GetType().Name}:{e.Cost}:{Decisions.RelicValue(e.Model!, policy, act):F2}"));
                Console.WriteLine($"SH|{ch}|{i}|{act + 1}|{player.Gold}|{rel3}|{inv.CardRemovalEntry?.Cost}|{string.Join(",", Decisions.ShopPlan(player, inv, policy).Select(x => x.name + ":" + x.e.Cost))}");
                foreach (var ev0 in ModelDb.AllAncients)
                {
                    var ev = ev0.ToMutable();
                    if (ev.Id.Entry == "NEOW" ? act != 0 : act == 0) continue;
                    try
                    {
                        await ((EventModel)ev).BeginEvent(player, null, false);
                        var opts = ((EventModel)ev).CurrentOptions.Where(o => !o.IsLocked).ToList();
                        var pick = Decisions.EventPick(ev.Id.Entry, opts, player, policy, ch, act, true, new System.Random(i));
                        Console.WriteLine($"AN|{ch}|{i}|{act + 1}|{ev.Id.Entry}|{string.Join(",", opts.Select(o => o.Relic?.GetType().Name ?? o.TextKey))}|{pick?.Relic?.GetType().Name}");
                    }
                    catch (Exception e) { Console.WriteLine($"ANERR|{ch}|{i}|{ev.Id.Entry}|{Inner(e).GetType().Name} {Inner(e).Message}"); }
                }
            }
            catch (Exception e) { Console.WriteLine($"RCERR|{ch}|{i}|{Inner(e).GetType().Name} {Inner(e).Message}"); }
            finally { try { RunManager.Instance.CleanUp(graceful: true); } catch { } }
        }
    }
}
#endif
