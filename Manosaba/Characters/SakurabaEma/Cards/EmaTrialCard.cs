using BaseLib.Utils;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Extensions;
using manosaba.Characters.SakurabaEma.Powers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.ValueProps;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using Manosaba.Combat;

namespace manosaba.Characters.SakurabaEma.Cards;

public abstract class EmaTrialCard : PathCustomCardModel
{
    protected EmaTrialCard(
        int energyCost,
        CardType type,
        CardRarity rarity,
        TargetType targetType,
        bool shouldShowInCardLibrary) : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    internal static int ProgressThreshold(int players) => 10 + 5 * (Math.Clamp(players, 1, 4) - 1);

    internal static int RequiredProgress(CardModel card) => ProgressThreshold(card.IsMutable
        ? card.CombatState?.Players.Count ?? card.Owner?.RunState.Players.Count ?? 1 : 1);

    protected override void AddExtraArgsToDescription(LocString description)
    {
        base.AddExtraArgsToDescription(description);
        if (HasProgressEffect)
            description.Add("RequiredProgress", RequiredProgress(this));
    }

    public static int Progress(CardModel card) =>
        (card.CombatState ?? card.Owner?.Creature?.CombatState) is { } field
            ? FieldPowerState.Get(field).OfType<InterrogationProgressPower>().FirstOrDefault()?.Amount ?? 0
            : 0;
    public static bool ProgressReady(CardModel card) => Progress(card) >= RequiredProgress(card);

    protected ValueProp TrialMoveValueProp =>
        Owner?.Creature?.GetPowerAmount<LawDevilPower>() > 0m
            ? ValueProp.Move
            : ValueProp.Move | ValueProp.Unpowered;

    protected async Task AttackTrialTarget(PlayerChoiceContext context, Creature target, decimal damage, CardPlay cardPlay, int hits = 1)
    {
        if (!target.IsAlive || !Owner.Creature.IsAlive || Owner.Creature.CombatState is not { } combat)
            return;

        // Group the hits so native AfterAttack effects can inspect the complete attack.
        await using var attack = await AttackCommand.CreateContextAsync(combat, context, cardPlay);
        for (int i = 0; i < hits && target.IsAlive && Owner.Creature.IsAlive; i++)
            await DealTrialHit(attack, context, target, damage, cardPlay);
    }

    protected async Task DealTrialHit(AttackContext attack, PlayerChoiceContext context, Creature target, decimal damage, CardPlay cardPlay)
    {
        attack.AddHit(await CreatureCmd.Damage(context, target, damage, TrialMoveValueProp, Owner.Creature, this, cardPlay));
    }

    protected virtual IEnumerable<IHoverTip> TrialExtraHoverTips => [];
    protected virtual bool HasProgressEffect => false;

    protected sealed class TrialBlockVar(decimal block) : BlockVar(block, ValueProp.Move | ValueProp.Unpowered)
    {
        public override void UpdateCardPreview(CardModel card, CardPreviewMode previewMode, Creature? target, bool runGlobalHooks)
        {
            ValueProp props = card.Owner?.Creature?.GetPowerAmount<LawDevilPower>() > 0m
                ? ValueProp.Move : ValueProp.Move | ValueProp.Unpowered;
            PreviewValue = runGlobalHooks && (card.CombatState ?? card.Owner?.Creature?.CombatState) is { } combat
                && (target ?? card.Owner?.Creature) is { } creature
                ? MegaCrit.Sts2.Core.Hooks.Hook.ModifyBlock(combat, creature, BaseValue, props, card, null, out _)
                : BaseValue;
        }
    }

    // Use the same Unpowered rule for the displayed damage as for actual resolution.
    protected sealed class TrialDamageVar(decimal damage) : DamageVar(damage, ValueProp.Move | ValueProp.Unpowered)
    {
        public override void UpdateCardPreview(CardModel card, CardPreviewMode previewMode, Creature? target, bool runGlobalHooks)
        {
            Props = card.Owner?.Creature?.GetPowerAmount<LawDevilPower>() > 0m
                ? ValueProp.Move
                : ValueProp.Move | ValueProp.Unpowered;
            base.UpdateCardPreview(card, previewMode, target, runGlobalHooks);
        }
    }

    public override IEnumerable<CardKeyword> CanonicalKeywords => [ManosabaKeywords.Trial];

    protected override IEnumerable<IHoverTip> ExtraHoverTips
    {
        get
        {
            yield return HoverTipFactory.FromKeyword(ManosabaKeywords.Trial);
            if (Type == CardType.Attack)
            {
                yield return HoverTipFactory.FromPower<InterrogationStartPower>();
                yield return HoverTipFactory.FromPower<LawDevilPower>();
            }
            if (HasProgressEffect)
                yield return InterrogationProgressPower.ForCard(this);
            foreach (IHoverTip tip in TrialExtraHoverTips) yield return tip;
        }
    }
}
