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
        int i = 0; var found = new Dictionary<string, CardModel?>();
        foreach (var f in JsonDocument.Parse(File.ReadAllText(specFile)).RootElement.EnumerateArray())
        {
            string ch = f.GetProperty("character").GetString()!;
            try
            {
                CardValues.Character = ch;
                CardValues.Multiplayer = f.TryGetProperty("party", out _);   // values as in a run with a teammate
                var policy = policy0.ForCharacter(ch);
                var player = Player.CreateForNewRun(Boot.Character(ch), UnlockState.all, 1uL);
                CardModel? Find(string n) => found.TryGetValue(ch + n, out var k) ? k : found[ch + n] = FindCard(player, n);
                bool start = f.TryGetProperty("start", out _);   // "start": the deck list comes on top of the starting deck, "-" removes a Strike / Defend
                if (!start) foreach (var k in player.Deck.Cards.ToList()) player.Deck.RemoveInternal(k);
                foreach (var d in f.GetProperty("deck").EnumerateArray()) { var id = d.GetString()!;
                    if (id == "-") { if (player.Deck.Cards.OrderBy(k => k.GetType().Name.StartsWith("Strike") ? 0 : 1).FirstOrDefault(k => k.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Basic) is { } bas) player.Deck.RemoveInternal(bas); continue; }
                    if (Find(id.TrimEnd('+')) == null) continue;   // a potion or an unknown name in a shop list
                    AddCardToDeck(player, id.TrimEnd('+'), id.EndsWith('+')); }
                foreach (var r in f.GetProperty("relics").EnumerateArray())
                {
                    var rn = r.GetString()!.Split('|')[0];
                    if (player.Relics.All(x => x.GetType().Name != rn) && ModelDb.AllRelics.FirstOrDefault(x => x.GetType().Name == rn) is { } rel)
                        try { player.AddRelicInternal(rel.ToMutable(), silent: true); } catch { }
                }
                var rst = RunState.CreateForTest(new[] { player }, ascensionLevel: 10, seed: "XP" + i);
                if (f.TryGetProperty("act", out var actP)) rst.CurrentActIndex = actP.GetInt32() - 1;
                var vals = new List<string>();
                foreach (var o in f.GetProperty("offered").EnumerateArray())
                {
                    var c = Find(o.GetString()!)!.ToMutable();
                    try { c.Owner = player; } catch { }
                    vals.Add($"{o.GetString()}={policy.PickValue(c, player, synergy: false):F3}:{policy.PickValue(c, player):F3}");
                }
                Console.WriteLine($"XP|{i}|{policy.PickThreshold(player):F3}|{string.Join(",", vals)}");
            }
            catch (Exception e) { Console.WriteLine($"XP|{i}|err|{e.GetType().Name} {e.Message}"); }
            CardValues.Multiplayer = false;
            i++;
        }
    }
}
#endif
