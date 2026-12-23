#if !MANOSABA_MOD   // simulator only (study tool): pick values of offered cards for a recorded deck
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

static partial class RunSim
{
    /// <summary>xcpick X --spec f.json: each entry {character, deck, relics, offered}; prints "XP|index|threshold|card=value,..." for the current policy.</summary>
    public static void XcPick(string specFile, Policy policy0)
    {
        int i = 0;
        foreach (var f in JsonDocument.Parse(File.ReadAllText(specFile)).RootElement.EnumerateArray())
        {
            string ch = f.GetProperty("character").GetString()!;
            try
            {
                CardValues.Character = ch;
                var policy = policy0.ForCharacter(ch);
                var player = Player.CreateForNewRun(Boot.Character(ch), UnlockState.all, 1uL);
                foreach (var k in player.Deck.Cards.ToList()) player.Deck.RemoveInternal(k);
                foreach (var d in f.GetProperty("deck").EnumerateArray()) { var id = d.GetString()!; AddCardToDeck(player, id.TrimEnd('+'), id.EndsWith('+')); }
                foreach (var r in f.GetProperty("relics").EnumerateArray())
                {
                    var rn = r.GetString()!.Split('|')[0];
                    if (player.Relics.All(x => x.GetType().Name != rn) && ModelDb.AllRelics.FirstOrDefault(x => x.GetType().Name == rn) is { } rel)
                        try { player.AddRelicInternal(rel.ToMutable(), silent: true); } catch { }
                }
                RunState.CreateForTest(new[] { player }, ascensionLevel: 10, seed: "XP" + i);
                var vals = new List<string>();
                foreach (var o in f.GetProperty("offered").EnumerateArray())
                {
                    var c = FindCard(player, o.GetString()!)!.ToMutable();
                    try { c.Owner = player; } catch { }
                    vals.Add($"{o.GetString()}={policy.PickValue(c, player, synergy: false):F3}:{policy.PickValue(c, player):F3}");
                }
                Console.WriteLine($"XP|{i}|{policy.PickThreshold(player):F3}|{string.Join(",", vals)}");
            }
            catch (Exception e) { Console.WriteLine($"XP|{i}|err|{e.GetType().Name} {e.Message}"); }
            i++;
        }
    }
}
#endif
