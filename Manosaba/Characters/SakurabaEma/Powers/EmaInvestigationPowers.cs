using BaseLib.Utils;
using Manosaba.Characters.Common.Powers;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace manosaba.Characters.SakurabaEma.Powers;

public sealed class InformationNetworkPower : PathCustomPowerModel
{
    public const decimal DamagePerStack = 6m;
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    protected override IEnumerable<DynamicVar> CanonicalVars => [new DynamicVar("TriggerDamage", DamagePerStack)];
    internal async Task AfterPresentEvidence(PlayerChoiceContext context)
    {
        if (Owner.CombatState is not { } combat) return;
        var enemies = combat.GetOpponentsOf(Owner).Where(c => c.IsHittable).ToList();
        if (enemies.Count == 0) return;
        Creature? target = combat.RunState.Rng.CombatTargets.NextItem(enemies);
        if (target == null) return;
        Flash();
        await CreatureCmd.Damage(context, target, DynamicVars["TriggerDamage"].BaseValue * Amount, ValueProp.Unpowered, Owner, null, null);
    }
}

public sealed class SakurabaEmeowPower : PathCustomPowerModel
{
    private bool _applyingBleed;
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<BleedPower>()];
    public override async Task AfterDamageGiven(PlayerChoiceContext context, Creature? dealer, DamageResult result,
        ValueProp props, Creature target, CardModel? cardSource)
    {
        // Self-inflicted damage (including Bleed) credits its receiver as dealer.
        if (_applyingBleed || dealer != Owner || target == Owner || result.TotalDamage <= 0 || !target.IsAlive) return;
        _applyingBleed = true;
        try
        {
            Flash();
            await PowerCmd.Apply<BleedPower>(context, target, result.TotalDamage * Amount, Owner, cardSource);
        }
        finally { _applyingBleed = false; }
    }
}

public sealed class GluttonyPower : PathCustomPowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    protected override IEnumerable<DynamicVar> CanonicalVars =>
        [new PowerVar<FleetingStrengthPower>(1m), new PowerVar<FleetingDexterityPower>(1m), new PowerVar<MajokaPower>(10m),
            new DynamicVar("Heal", 1m), new PowerVar<GuiltPower>(1m)];
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        [HoverTipFactory.FromKeyword(CardKeyword.Exhaust), HoverTipFactory.FromPower<FleetingStrengthPower>(), HoverTipFactory.FromPower<FleetingDexterityPower>(),
            HoverTipFactory.FromPower<MajokaPower>(), HoverTipFactory.FromPower<GuiltPower>()];
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (player != Owner.Player || PileType.Hand.GetPile(player).IsEmpty) return;
        var selected = (await CardSelectCmd.FromHand(context, player,
            new CardSelectorPrefs(CardSelectorPrefs.ExhaustSelectionPrompt, 1), null, this)).FirstOrDefault();
        if (selected == null) return;
        await CardCmd.Exhaust(context, selected);
    }

    public override async Task AfterCardExhausted(PlayerChoiceContext context, CardModel card, bool causedByEthereal)
    {
        if (card.Owner != Owner.Player || !Owner.IsAlive) return;
        Flash();
        switch (card.Type)
        {
            case CardType.Attack:
                await CommonActions.Apply<FleetingStrengthPower>(context, Owner, null, DynamicVars["FleetingStrengthPower"].BaseValue); break;
            case CardType.Skill:
                await CommonActions.Apply<FleetingDexterityPower>(context, Owner, null, DynamicVars["FleetingDexterityPower"].BaseValue); break;
            case CardType.Power:
                await CommonActions.Apply<MajokaPower>(context, Owner, null, DynamicVars["MajokaPower"].BaseValue); break;
            case CardType.Status:
                await CreatureCmd.Heal(Owner, DynamicVars["Heal"].BaseValue); break;
            case CardType.Curse:
                await CommonActions.Apply<GuiltPower>(context, Owner, null, DynamicVars["GuiltPower"].BaseValue); break;
        }
    }
}

