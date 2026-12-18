using BaseLib.Utils;
using Manosaba.Extensions;
using Manosaba.Characters.Common.Cards;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Entities.Players;

namespace Manosaba.Characters.HasumiLeia.Powers;

public sealed class GameOfSurvivalPower : PathCustomPowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    internal static async Task TriggerForExhaust(PlayerChoiceContext choiceContext, Player owner, CardModel card)
    {
        if (owner.Creature.GetPower<GameOfSurvivalPower>() is { } survival)
            await survival.OnCardExhausted(choiceContext, card);
    }

    internal async Task OnCardExhausted(PlayerChoiceContext choiceContext, CardModel card)
    {
        _ = card;
        await CommonActions.Apply<StrengthPower>(choiceContext, Owner, null, Amount);
    }
}
