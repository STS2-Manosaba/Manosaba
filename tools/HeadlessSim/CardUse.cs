using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// --card-use: how the bot uses each card, written into the run results (RunResult.CardUse) for card_balance/bot_check.py, which warns when a new
/// card is probably not understood by the bot. Reads the game state only, so it changes no decision. Not part of the mod.
/// </summary>
static class CardUse
{
    public static bool On;

    /// <summary>[turns the card could be played at the start of the cards, those turns in which it was played, plays, plays without a visible effect]</summary>
    static int[] Row(RunResult r, string card)
    {
        r.CardUse ??= new();
        if (!r.CardUse.TryGetValue(card, out var v)) r.CardUse[card] = v = new int[4];
        return v;
    }

    /// <summary>Cards in hand that can be played now, by class.</summary>
    public static HashSet<string> TurnStart(RunResult r, Player player)
    {
        var s = new HashSet<string>();
        foreach (var c in player.PlayerCombatState!.Hand.Cards)
            if (c.CanPlay()) s.Add(c.GetType().Name);
        foreach (var n in s) Row(r, n)[0]++;
        return s;
    }

    public sealed record Snap(double Hp, double Block, double Powers, int Cards, int Hand, int Energy, int Exhausted, int Creatures);

    public static Snap State(Player player, ICombatState combat)
    {
        double hp = 0, blk = 0, pow = 0;
        int n = 0;
        foreach (var c in combat.Enemies.Concat(combat.Allies))
        {
            n++;
            hp += c.CurrentHp + c.MaxHp * 7.0;
            blk += c.Block;
            foreach (var p in c.Powers) pow += 1000 + p.Amount;
        }
        var s = player.PlayerCombatState!;
        return new Snap(hp, blk, pow, s.Hand.Cards.Count + s.DrawPile.Cards.Count + s.DiscardPile.Cards.Count + s.ExhaustPile.Cards.Count,
            s.Hand.Cards.Count, s.Energy, s.ExhaustPile.Cards.Count, n);
    }

    public static void Played(RunResult r, CardModel card, HashSet<string>? start, int cost, Snap a, Snap b)
    {
        string n = card.GetType().Name;
        var v = Row(r, n);
        if (start != null && start.Remove(n)) v[1]++;
        v[2]++;
        // the card itself leaves the hand, costs energy and may be exhausted or (a power) leave the piles
        bool seen = a.Hp != b.Hp || a.Block != b.Block || a.Powers != b.Powers || a.Creatures != b.Creatures || b.Cards > a.Cards
            || b.Hand != a.Hand - 1 || b.Energy != a.Energy - cost || b.Exhausted > a.Exhausted + 1;
        if (!seen) v[3]++;
    }
}
