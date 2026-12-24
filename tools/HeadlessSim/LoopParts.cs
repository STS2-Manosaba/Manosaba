using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// loop_parts: card pick / shop / upgrade bonus for the parts of each character's small-deck engine (studies 12/24, _LA.._LD).
/// A single part in a big deck is worth nothing (measured), so the full bonus needs the other parts and a small circulating deck
/// (powers, Exhaust and Ethereal cards leave the cycle once played and do not count).
/// </summary>
static class LoopParts
{
    /// <param name="Need">groups "A|B:2" = at least 2 cards out of A, B in the deck; all groups must hold for the full bonus</param>
    /// <param name="Seed">share of the bonus while the groups do not hold (a first part has to come first)</param>
    sealed record Part(string Card, double Bonus, int MaxCirc = 16, int Copies = 2, string? Need = null, double Seed = 0.3, double Upgrade = 0);

    static readonly Dictionary<string, Part[]> Table = new()
    {
        ["TachibanaSherry"] = new Part[]   // 2 MasterKey / YukiBackflip + TrustingLeap: energy 0, one card ahead every round
        {
            new("MasterKey", 0.5, 20, 3, Seed: 1), new("TrustingLeap", 1.5, 20, 1, "MasterKey|YukiBackflip:2", 0.4, 0.2),
            new("YukiBackflip", 0.5, 20, 2, "TrustingLeap|MasterKey"), new("SanFindsClue", 1.0, 18, 1, "TrustingLeap,MasterKey|YukiBackflip:2"),
            new("RokuBraveFace", 1.0, 18, 1, "SanFindsClue,MasterKey|YukiBackflip:2", 0.1), new("HangingKill", 0.8, 18, 1, "TrustingLeap,MasterKey|YukiBackflip:2", 0.2),
            new("PrisonBreak", 0.3, 18, 1, "TrustingLeap,MasterKey|YukiBackflip:2", 0),
        },
        ["ShitoAlisa"] = new Part[]        // small deck with paid draw
        {
            new("YukiBackflip", 1.0, 16, 2, Seed: 1), new("SweepUp", 1.0, 16, 2, Seed: 1, Upgrade: 0.2), new("LoveFlame", 0.5, 12, 1, "SweepUp:2", 0),
            new("TraumaShitoAlisa", 0, 14, 9, Upgrade: 0.2),
        },
        ["KurobeNanoka"] = new Part[]
        {
            new("SleepingPill", 1.0, 14, 2, "WorldVanquisher|YukiBackflip", 0.4, 0.3), new("YukiBackflip", 0.8, 14, 2, Seed: 1),
            new("WorldVanquisher", 0.6, 14, 1, "SleepingPill|YukiBackflip", 0.4, 0.2), new("ThreeSixtyNoScope", 0.2, 14, 1, Seed: 1),
        },
        ["HikamiMeruru"] = new Part[]
        {
            new("WorldVanquisher", 1.0, 14, 1, "SleepingPill", 0.5, 0.3), new("SleepingPill", 1.2, 14, 2, "WorldVanquisher|CollectData|YukiBackflip", 0.3, 0.3),
            new("CollectData", 0.8, 14, 1, "WorldVanquisher|SleepingPill", 0.4), new("YukiBackflip", 0.5, 14, 1, "WorldVanquisher|SleepingPill", 0.4),
            new("Incitement", 0.5, 12, 1, "WorldVanquisher,SleepingPill", 0),
        },
        ["SaekiMiria"] = new Part[]        // free Block + BodySlam, free draw
        {
            new("SleepingPill", 1.2, 16, 2, "WorldVanquisher|BodySlam|Clumsy", 0.4, 0.3), new("BodySlam", 0.8, 16, 1, "SleepingPill|Clumsy|EvidenceLooting:2", 0.4, 0.3),
            new("Clumsy", 0.5, 16, 1, "SleepingPill|BodySlam|EvidenceLooting", 0.4), new("EvidenceLooting", 0.9, 16, 1, "SleepingPill|WorldVanquisher|BodySlam|Clumsy:2", 0.3),
            new("Sabotage", 0.4, 16, 1, "SleepingPill|BodySlam|EvidenceLooting:2"), new("YukiBackflip", 0.5, 16, 1, "SleepingPill|WorldVanquisher|BodySlam|Clumsy"),
            new("WorldVanquisher", 0.8, 14, 1, "SleepingPill", 0.4, 0.2),
        },
        ["SakurabaEma"] = new Part[]       // Question draws 2; Fever + Trauma stack Majoka fast (LegRing) toward WorldVanquisher
        {
            new("Question", 1.0, 18, 2, Seed: 0.7, Upgrade: 0.4), new("WorldVanquisher", 1.5, 14, 1, "Question", 0.6, 0.1), new("Fever", 1.0, 14, 2, "WorldVanquisher", 0.1, 0.1),
            new("Strangle", 0.8, 16, 1, "Question:2", 0.2), new("EvidenceStrike", 0.4, 12, 1, "Question:2", 0), new("EnoughRedTape", 0.4, 14, 1, "Question", 0, 0.1),
            new("SleepingPill", 0.3, 12, 1, "Question", 0, 0.1),
        },
        ["TonoHanna"] = new Part[]         // MealWithReward x2 + Suspicion + Thrifty (starters)
        {
            new("MealWithReward", 1.0, 30, 2, Seed: 1, Upgrade: 0.2), new("Suspicion", 0, 30, 9, "MealWithReward", 0, 0.3),
            new("NoahPuppet", 0.4, 16, 1, "MealWithReward", 0), new("DreamsInjuredWings", 0.2, 20, 1, Seed: 1),
        },
        ["HasumiLeia"] = new Part[]        // EgoSearch or two free draws; RapierTrick / FastForge thin the deck in the fight
        {
            new("RapierTrick", 0.8, 20, 2, "EgoSearch|SlidingStep|SleepingPill|WorldVanquisher", 0.3, 0.2), new("FastForge", 0.7, 20, 1, "EgoSearch|SlidingStep|SleepingPill|WorldVanquisher", 0.5, 0.2),
            new("EgoSearch", 0.8, 20, 1, "RapierTrick|FastForge", 0.5), new("EnergySword", 1.0, 20, 1, "EgoSearch", 0),
            new("WorldVanquisher", 1.0, 20, 1, "EgoSearch|SlidingStep|SleepingPill", 0.4, 0.2), new("SlidingStep", 0.4, 18, 2, "RapierTrick|FastForge|WorldVanquisher", 0.4),
            new("SleepingPill", 0.3, 14, 1, "SlidingStep|WorldVanquisher", 0, 0.2), new("TraumaHasumiLeia", 0, 18, 1, "WorldVanquisher", 0, 0.2),
        },
        ["NatsumeAnan"] = new Part[]       // GeniusIdea + FlashOfInspiration (starter) + 2 YukiBackflip pay for themselves
        {
            new("GeniusIdea", 1.0, 20, 2, "YukiBackflip|Nandato|Alibi:2", 0.5, 0.4), new("YukiBackflip", 0.5, 20, 3, "GeniusIdea", 0.6),
            new("Nandato", 0.4, 20, 2, "GeniusIdea", 0.5, 0.2), new("PaperMaking", 0.5, 20, 1, "GeniusIdea,YukiBackflip|Nandato:2", 0, 0.1),
            new("WorldVanquisher", 0.8, 18, 1, "GeniusIdea,YukiBackflip|Nandato:2", 0.3, 0.2), new("Reading", 0.3, 14, 1, "GeniusIdea,Nandato", 0, 0.1),
            new("FlashOfInspiration", 0, 20, 1, "GeniusIdea", 0, 0.3), new("TraumaNatsumeAnan", 0, 18, 1, "WorldVanquisher", 0, 0.2),
        },
        ["JogasakiNoah"] = new Part[]      // weak: only WorldVanquisher + SleepingPill+ in a small deck
        {
            new("WorldVanquisher", 0.5, 14, 1, "SleepingPill", 0.3, 0.2), new("SleepingPill", 0.3, 14, 1, "WorldVanquisher", 0.2, 0.2),
        },
        ["SawatariCoco"] = new Part[]
        {
            new("MysteriousCatPants", 1.0, 14, 1, "MysteriousCatHeadwear|SimultaneousViewing"), new("SimultaneousViewing", 1.0, 14, 1, "MysteriousCatPants", 0),
            new("MysteriousCatShoes", 0.8, 12, 1, "MysteriousCatHeadwear|MysteriousCatPants", 0.2, 0.2), new("MysteriousCatHeadwear", 0.5, 12, 2, "MysteriousCatShoes|MysteriousCatPants"),
        },
    };

    static bool Holds(string need, List<string> deck)
    {
        foreach (var g in need.Split(','))
        {
            var q = g.Split(':');
            var set = q[0].Split('|');
            if (deck.Count(set.Contains) < (q.Length > 1 ? int.Parse(q[1]) : 1)) return false;
        }
        return true;
    }

    static int Circ(Player player) => player.Deck.Cards.Count(k => Policy.Circulates(k) && Policy.LoopPiece(k) <= 0);

    static Part? Of(CardModel c, Player player) =>
        player.Character?.GetType().Name is { } ch && Table.TryGetValue(ch, out var t) ? t.FirstOrDefault(p => p.Card == c.GetType().Name) : null;

    /// <summary>Pick value added to a part that is offered.</summary>
    public static double Pick(CardModel c, Player player)
    {
        if (Of(c, player) is not { Bonus: > 0 } p) return 0;
        var deck = player.Deck.Cards.Select(k => k.GetType().Name).ToList();
        if (deck.Count(n => n == p.Card) >= p.Copies) return 0;
        double small = Math.Clamp((p.MaxCirc + 6 - Circ(player)) / 6.0, 0, 1);
        return p.Bonus * small * (p.Need == null || Holds(p.Need, deck) ? 1 : p.Seed);
    }

    /// <summary>Upgrade value added to a part in the deck (parts that only work upgraded, or close the loop once upgraded).</summary>
    public static double Upgrade(CardModel c, Player player)
    {
        if (Of(c, player) is not { Upgrade: > 0 } p) return 0;
        var deck = player.Deck.Cards.Select(k => k.GetType().Name).ToList();
        return p.Need == null || Holds(p.Need, deck) ? p.Upgrade : 0;
    }
}
