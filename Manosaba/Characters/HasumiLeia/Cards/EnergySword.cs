using System;
using System.Collections.Generic;
using BaseLib.Utils;
using manosaba.Characters.HasumiLeia;
using Manosaba.Combat;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Manosaba.Characters.HasumiLeia.Cards;

[Pool(typeof(HasumiLeiaCardPool))]
public sealed class EnergySword : PathCustomCardModel
{
    private const int energyCost = 1;
    private const CardType type = CardType.Attack;
    private const CardRarity rarity = CardRarity.Uncommon;
    private const TargetType targetType = TargetType.AnyEnemy;
    private const bool shouldShowInCardLibrary = true;

    private sealed class EnergySwordCalculatedDamageVar : CalculatedDamageVar
    {
        public EnergySwordCalculatedDamageVar()
            : base(ValueProp.Move)
        {
            WithMultiplier(static (card, _) => EnergySwordHistory.GetPowerCardsPlayed(card));
        }

        public override void UpdateCardPreview(CardModel card, CardPreviewMode previewMode, Creature? target, bool runGlobalHooks)
        {
            EnchantmentModel? enchantment = card.Enchantment;
            if (enchantment != null)
            {
                decimal baseValue = GetBaseVar().BaseValue;
                baseValue += enchantment.EnchantDamageAdditive(baseValue, Props);
                baseValue *= enchantment.EnchantDamageMultiplicative(baseValue, Props);
                baseValue = Math.Max(baseValue, 0m);
                if (card.IsEnchantmentPreview)
                {
                    PreviewValue = baseValue;
                }
                else
                {
                    EnchantedValue = baseValue;
                }
            }

            decimal damage = GetBaseVar().BaseValue + GetExtraVar().BaseValue * EnergySwordHistory.GetPowerCardsPlayed(card);
            if (runGlobalHooks)
            {
                ICombatState? combatState = card.CombatState;
                if (combatState == null || card.Owner == null)
                {
                    PreviewValue = Math.Max(damage, 0m);
                }
                else
                {
                    PreviewValue = Hook.ModifyDamage(
                        card.Owner.RunState,
                        combatState,
                        target,
                        IsFromOsty ? card.Owner.Osty : card.Owner.Creature,
                        damage,
                        Props,
                        card,
                        null,
                        ModifyDamageHookType.All,
                        previewMode,
                        out IEnumerable<AbstractModel> _);
                }
            }
            else if (!card.IsEnchantmentPreview)
            {
                if (enchantment != null)
                {
                    damage += enchantment.EnchantDamageAdditive(damage, Props);
                    damage *= enchantment.EnchantDamageMultiplicative(damage, Props);
                }

                PreviewValue = damage;
            }

            PreviewValue = Math.Max(PreviewValue, 0m);
        }
    }

    protected override IEnumerable<DynamicVar> CanonicalVars =>
    [
        new CalculationBaseVar(6m),
        new ExtraDamageVar(2m),
        new EnergySwordCalculatedDamageVar(),
    ];

    public override IEnumerable<CardKeyword> CanonicalKeywords => [ManosabaKeywords.SwordTechnique];

    public EnergySword()
        : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (cardPlay.Target is not { } target)
        {
            return;
        }

        decimal damage = DynamicVars.CalculationBase.BaseValue +
            DynamicVars.ExtraDamage.BaseValue * EnergySwordHistory.GetPowerCardsPlayed(this);
        await DamageCmd.Attack(damage)
            .FromCard(this, cardPlay)
            .Targeting(target)
            .Execute(choiceContext);
    }

    protected override void OnUpgrade()
    {
        DynamicVars.ExtraDamage.UpgradeValueBy(1m);
    }
}
