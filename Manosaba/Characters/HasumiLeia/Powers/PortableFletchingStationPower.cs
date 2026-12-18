using Manosaba.Extensions;
using Manosaba.Characters.Common.Cards;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Localization.DynamicVars;

namespace Manosaba.Characters.HasumiLeia.Powers;

public class PortableFletchingStationPower : PathCustomPowerModel
{
    public const string ProcChanceVar = "ProcChance";
    public const int ProcChancePercent = 50;

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override bool AllowNegative => false;
    protected override IEnumerable<DynamicVar> CanonicalVars => [new DynamicVar(ProcChanceVar, ProcChancePercent)];

    public async Task TriggerFlash()
    {
        Flash();
        await Task.CompletedTask;
    }

    internal void UpgradeSpear(CardModel spear)
    {
        if (!spear.IsUpgraded)
            CardCmd.Upgrade(spear, CardPreviewStyle.None);
    }

    public override Task AfterCardChangedPiles(CardModel card, PileType oldPileType, AbstractModel? source)
    {
        _ = oldPileType;
        _ = source;
        if (card.Owner == Owner.Player && card is SimpleSpear && card.Pile?.Type != PileType.Exhaust)
            UpgradeSpear(card);
        return Task.CompletedTask;
    }
}
