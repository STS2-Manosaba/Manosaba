using BaseLib.Utils;
using Manosaba.Characters.Common.Powers;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace Manosaba.Characters.HasumiLeia.Powers;

public sealed class ClusterphobiaPower : PathCustomPowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;

    public override async Task AfterPlayerTurnStartLate(PlayerChoiceContext context, Player player)
    {
        if (player != Owner.Player)
            return;

        int unplayableCount = PileType.Hand.GetPile(player).Cards.Count(card => card.CanonicalKeywords.Contains(CardKeyword.Unplayable));
        if (unplayableCount > 0)
            await CommonActions.Apply<TemporaryStrengthPower>(context, Owner, null, (decimal)unplayableCount * Amount);
    }
}
