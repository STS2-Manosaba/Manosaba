using Manosaba.Combat;
using Manosaba.Characters.Common.Cards;
using manosaba.Characters.SakurabaEma.Cards;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using static manosaba.Characters.SakurabaEma.Powers.InterrogationStartPower;
using manosaba.Extensions;
using MegaCrit.Sts2.Core.Entities.Powers;

namespace manosaba.Characters.SakurabaEma.Powers;

/// <summary>A shared field counter of Trial card plays.</summary>
public sealed class InterrogationProgressPower : FieldPowerModel
{
    private bool _gaveVerdict;
    private int RequiredProgress => EmaTrialCard.ProgressThreshold(Field.Players.Count);

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        [HoverTipFactory.FromCard<CulpritVerdict>(), HoverTipFactory.FromCard<GuiltConclusive>()];

    internal static HoverTip ForCard(CardModel card)
    {
        var power = ModelDb.Power<InterrogationProgressPower>();
        var description = new LocString("powers", power.SmartDescriptionLocKey);
        description.Add("Amount", card.IsMutable ? EmaTrialCard.Progress(card) : 0);
        description.Add("RequiredProgress", EmaTrialCard.RequiredProgress(card));
        return new HoverTip(power, description.GetFormattedText(), false);
    }

    internal override void AddFieldArgs(LocString description) =>
        description.Add("RequiredProgress", RequiredProgress);

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState combat)
    {
        if (Amount < RequiredProgress) return;
        var players = LivingPlayers(combat);
        if (players.Length == 0) return;

        if (!_gaveVerdict && combat.RoundNumber > 3)
        {
            _gaveVerdict = true;
            await Give<CulpritVerdict>(Pick(players), PileType.Hand);
        }
        if (players[0].RunState.Rng.CombatTargets.NextInt(100) < 10)
            await Give<GuiltConclusive>(Pick(players), PileType.Draw);
    }

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool AllowNegative => false;
    public override bool ShowAtZero => true;
    public override string CustomPackedIconPath => "interrogation_progress1_power.png".PowerImagePath();
    public override string CustomBigIconPath => CustomPackedIconPath;
    public override string CustomBigBetaIconPath => CustomPackedIconPath;
}
