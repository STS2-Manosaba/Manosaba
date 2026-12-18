using BaseLib.Utils;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Characters.KurobeNanoka.Powers;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;

namespace Manosaba.Characters.KurobeNanoka.Cards;

[Pool(typeof(TokenCardPool))]
public sealed class NanokaExtremeDash : PathCustomCardModel
{
    private const string BaseAccurateVar = "BaseAccurate";
    private const decimal NormalBaseAccurate = 50m;
    private const decimal UpgradedBaseAccurate = 70m;

    private sealed class NanokaExtremeDashAccurateVar : CalculatedVar
    {
        public NanokaExtremeDashAccurateVar()
            : base("AccuratePower")
        {
        }

        public override void UpdateCardPreview(CardModel card, CardPreviewMode previewMode, Creature? target, bool runGlobalHooks)
        {
            _ = previewMode;
            _ = target;
            _ = runGlobalHooks;
            PreviewValue = GetCurrentAccurateAmount(card);
        }
    }

    private const int energyCost = 0;
    private const CardType type = CardType.Power;
    private const CardRarity rarity = CardRarity.Token;
    private const TargetType targetType = TargetType.Self;
    private const bool shouldShowInCardLibrary = false;

    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;

    protected override IEnumerable<DynamicVar> CanonicalVars =>
    [
        new CalculationBaseVar(NormalBaseAccurate),
        new CalculationExtraVar(0m),
        new DynamicVar(BaseAccurateVar, NormalBaseAccurate),
        new NanokaExtremeDashAccurateVar(),
        new CardsVar(1),
    ];

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromPower<AccuratePower>(),
        HoverTipFactory.FromPower<NanokaExtremeDashScalingPower>(),
    ];

    public NanokaExtremeDash()
        : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        await CommonActions.Apply<AccuratePower>(
            choiceContext,
            Owner.Creature,
            this,
            GetCurrentAccurateAmount(this));
        await CommonActions.Apply<NanokaExtremeDashScalingPower>(
            choiceContext,
            Owner.Creature,
            this,
            DynamicVars[BaseAccurateVar].BaseValue);
        await CardPileCmd.Draw(choiceContext, DynamicVars.Cards.BaseValue, Owner);
    }

    protected override void OnUpgrade()
    {
        DynamicVars[BaseAccurateVar].BaseValue = UpgradedBaseAccurate;
        DynamicVars.CalculationBase.BaseValue = UpgradedBaseAccurate;
    }

    private static decimal GetCurrentAccurateAmount(CardModel card)
    {
        decimal baseAmount = card.DynamicVars.CalculationBase.BaseValue;
        decimal accumulatedBonus = card.Owner?.Creature?.GetPower<NanokaExtremeDashScalingPower>()?.Amount ?? 0m;
        return baseAmount + accumulatedBonus;
    }
}
