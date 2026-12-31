using manosaba.Characters.SakurabaEma.Combat;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace manosaba.Characters.SakurabaEma.Cards;

internal static class TestimonyCardHelper
{
    private static readonly Type[] Types =
    [
        typeof(SakurabaEmaTestimony),
        typeof(NikaidoHiroTestimony),
        typeof(NatsumeAnanTestimony),
        typeof(JogasakiNoahTestimony),
        typeof(HasumiLeiaTestimony),
        typeof(SaekiMiriaTestimony),
        typeof(HoshoMagoTestimony),
        typeof(KurobeNanokaTestimony),
        typeof(ShitoAlisaTestimony),
        typeof(TachibanaSherryTestimony),
        typeof(TonoHannaTestimony),
        typeof(SawatariCocoTestimony),
        typeof(HikamiMeruruTestimony),
        typeof(WardenTestimony),
        typeof(GuardTestimony),
        typeof(GrandWitchTestimony),
    ];

    private const int PresentCharacterWeight = 3;
    private const int OtherWeight = 1;

    internal static CardModel RollQuestion(Player owner, Player[] livingPlayers)
    {
        var stored = WitchEncyclopediaState.Get(owner)?.Pile.Cards.Select(c => c.Id).ToHashSet();
        var missing = Types.Where(t => stored?.Contains(ModelDb.GetId(t)) != true).ToArray();
        List<CardModel> tickets = [];
        foreach (Type type in missing.Length > 0 ? missing : Types)
        {
            var card = ModelDb.GetById<CardModel>(ModelDb.GetId(type));
            int weight = card is CharacterTestimonyCardBase testimony && livingPlayers.Any(testimony.IsTargetCharacter)
                ? PresentCharacterWeight : OtherWeight;
            tickets.AddRange(Enumerable.Repeat(card, weight));
        }
        return tickets[owner.RunState.Rng.CombatCardSelection.NextInt(tickets.Count)];
    }

    internal static CardModel CreateRandom(ICombatState combat, Player owner)
    {
        Type selected = Types[owner.RunState.Rng.CombatCardSelection.NextInt(Types.Length)];
        return combat.CreateCard(ModelDb.GetById<CardModel>(ModelDb.GetId(selected)), owner);
    }
}
