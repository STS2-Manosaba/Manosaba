using BaseLib.Utils;
using manosaba.Characters.SakurabaEma.Combat;
using HikamiMeruruCharacter = manosaba.Characters.HikamiMeruru.HikamiMeruru;
using MegaCrit.Sts2.Core.Models;
using Manosaba.Characters.Common.Powers;
using Manosaba.Extensions;
using manosaba.Characters.SakurabaEma;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.ValueProps;

namespace manosaba.Characters.SakurabaEma.Cards;

[Pool(typeof(SakurabaEmaCardPool))]
public sealed class SuspiciousIWasntInvited : EmaTrialCard
{
    protected override bool HasProgressEffect => true;
    public override bool GainsBlock => true;
    protected override IEnumerable<DynamicVar> CanonicalVars =>
        [new BlockVar(8m, ValueProp.Move), new DynamicVar("AllyBlock", 3m), new CardsVar(1), new PowerVar<SusPower>(1m)];
    protected override IEnumerable<IHoverTip> TrialExtraHoverTips =>
        [HoverTipFactory.FromPower<SusPower>(), HoverTipFactory.FromCard<EnaSan>(), HoverTipFactory.FromCard<AccompliceSakurabaEma>()];
    public SuspiciousIWasntInvited() : base(1, CardType.Skill, CardRarity.Uncommon, TargetType.AnyPlayer, true) { }
    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        await CreatureCmd.GainBlock(Owner.Creature, new BlockVar(DynamicVars.Block.BaseValue, TrialMoveValueProp), cardPlay);
        await CardPileCmd.Draw(choiceContext, DynamicVars.Cards.IntValue, Owner);
        if (cardPlay.Target is not { } target) return;
        await CommonActions.Apply<SusPower>(choiceContext, target, this, DynamicVars["SusPower"].BaseValue);
        if (ProgressReady(this) && cardPlay.Target?.GetPowerAmount<SusPower>() > 0m)
        {
            decimal allyBlock = DynamicVars["AllyBlock"].BaseValue * target.GetPowerAmount<SusPower>();
            await CreatureCmd.GainBlock(Owner.Creature, new BlockVar(allyBlock, TrialMoveValueProp), cardPlay);
            if (cardPlay.Target != Owner.Creature)
                await CreatureCmd.GainBlock(cardPlay.Target, new BlockVar(allyBlock, TrialMoveValueProp), cardPlay);
        }

        if (CombatState is { } combat && EmaCardTargeting
            .FindTeammatesByCharacterIds(combat, Owner.Creature, HikamiMeruruCharacter.CharacterId)
            .Any(player => player != Owner))
        {
            CardModel gift = Owner.RunState.Rng.CombatCardSelection.NextInt(2) == 0
                ? combat.CreateCard<EnaSan>(Owner) : combat.CreateCard<AccompliceSakurabaEma>(Owner);
            CardCmd.PreviewCardPileAdd(await EmaCardGeneration.Add(gift, PileType.Hand, Owner));
        }
    }
    protected override void OnUpgrade()
    {
        DynamicVars.Block.UpgradeValueBy(3m);
        DynamicVars["AllyBlock"].UpgradeValueBy(1m);
        DynamicVars["SusPower"].UpgradeValueBy(1m);
    }
}