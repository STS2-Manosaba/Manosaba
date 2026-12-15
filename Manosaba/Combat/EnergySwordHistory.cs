using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace Manosaba.Combat;

public static class EnergySwordHistory
{
    private sealed class CombatCounts
    {
        public readonly Dictionary<ulong, int> PowerCardsPlayedByPlayer = [];
    }

    private static readonly ConditionalWeakTable<ICombatState, CombatCounts> CountsByCombat = [];

    public static void RecordPowerCardPlayed(ICombatState combatState, CardModel card)
    {
        if (card.Type != CardType.Power || card.Owner is not { } owner)
        {
            return;
        }

        CombatCounts counts = CountsByCombat.GetOrCreateValue(combatState);
        counts.PowerCardsPlayedByPlayer[owner.NetId] =
            counts.PowerCardsPlayedByPlayer.GetValueOrDefault(owner.NetId) + 1;
    }

    public static int GetPowerCardsPlayed(CardModel card)
    {
        ICombatState? combatState = card.CombatState ?? card.Owner?.PlayerCombatState;
        if (combatState == null || card.Owner is not { } owner)
        {
            return 0;
        }

        return CountsByCombat.TryGetValue(combatState, out CombatCounts? counts)
            ? counts.PowerCardsPlayedByPlayer.GetValueOrDefault(owner.NetId)
            : 0;
    }
}
