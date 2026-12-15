using BaseLib.Utils;
using manosaba.Characters.HasumiLeia;
using Manosaba.Characters.Common.Cards;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Characters.HasumiLeia.Powers;
using manosaba.Extensions;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;

namespace Manosaba.Characters.HasumiLeia.Cards;

[Pool(typeof(HasumiLeiaCardPool))]
public sealed class BisqueDollHolic : PathCustomCardModel
{
    private static readonly LocString SelectionPrompt = new("cards", "MANOSABA-BISQUE_DOLL_HOLIC.selectionScreenPrompt");

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Innate];
    protected override IEnumerable<DynamicVar> CanonicalVars => [new DynamicVar("Stacks", 1m), new DynamicVar("Progress", 0m)];
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        [HoverTipFactory.FromPower<BisqueDollHolicPower>(), HoverTipFactory.FromPower<TheIdolOfTheStagePower>()];

    public BisqueDollHolic() : base(2, CardType.Power, CardRarity.Rare, TargetType.Self, true)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        await CommonActions.Apply<BisqueDollHolicPower>(choiceContext, Owner.Creature, this, 1m, silent: true);
        RefreshProgress(Owner);
        await TryGrantFinalForm(Owner);
    }

    protected override void OnUpgrade() => EnergyCost.UpgradeBy(-1);

    internal static async Task ResolveForms(Player owner, int stacks)
    {
        if (owner.Creature.CombatState is not { } combatState)
            return;

        BlockingPlayerChoiceContext context = new();
        List<CardModel> hand = PileType.Hand.GetPile(owner).Cards.ToList();
        int exhaustCount = stacks;
        int upgradedExhaustedCount = 0;
        if (hand.Count > 0)
        {
            int selectedCount = Math.Min(exhaustCount, hand.Count);
            IEnumerable<CardModel> selected = await CardSelectCmd.FromHand(
                context,
                owner,
                new CardSelectorPrefs(new LocString("cards", "MANOSABA-BISQUE_DOLL_HOLIC.exhaustSelectionPrompt"), selectedCount, selectedCount),
                null,
                null);

            foreach (CardModel card in selected.ToList())
            {
                await CardCmd.Exhaust(context, card);
                if (PileType.Exhaust.GetPile(owner).Cards.Contains(card))
                    upgradedExhaustedCount += card.IsUpgraded ? 1 : 0;
            }
        }

        await TryGrantFinalForm(owner);

        List<CardModel> forms =
        [
            combatState.CreateCard<LeiaSwordTechniqueForm>(owner),
            combatState.CreateCard<LeiaPowerForm>(owner),
            combatState.CreateCard<LeiaSimpleSpearForm>(owner),
        ];
        CardModel? selectedForm = (await CardSelectCmd.FromSimpleGrid(context, forms, owner, new CardSelectorPrefs(SelectionPrompt, 1))).FirstOrDefault();
        if (selectedForm == null)
            return;

        int upgradedRewards = Math.Min(stacks, upgradedExhaustedCount);
        for (int i = 0; i < stacks - upgradedRewards; i++)
            await GenerateReward(owner, selectedForm, false);
        for (int i = 0; i < upgradedRewards; i++)
            await GenerateReward(owner, selectedForm, true);

    }

    internal static void RefreshProgress(Player owner)
    {
        if (owner.Creature.GetPower<BisqueDollHolicPower>() is { } normal)
            normal.RefreshProgress(owner.Creature.CombatState!, owner);
    }

    internal static async Task TryGrantFinalForm(Player owner)
    {
        if (owner.Creature.CombatState is not { } combatState
            || owner.Creature.GetPower<BisqueDollHolicPower>() is null
            || !BisqueDollHolicState.TryClaimFinalForm(combatState, owner))
            return;

        CardModel finalForm = combatState.CreateCard<TheIdolOfTheStage>(owner);
        CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardToCombat(finalForm, PileType.Hand, owner));
    }

    private static async Task GenerateReward(Player owner, CardModel selectedForm, bool upgraded)
    {
        if (owner.Creature.CombatState is not { } combatState)
            return;

        CardModel reward = selectedForm switch
        {
            LeiaSimpleSpearForm => combatState.CreateCard<ForgeSpear>(owner),
            LeiaSwordTechniqueForm => CreateRandomReward(owner, card => card.Type == CardType.Attack && card.Keywords.Contains(ManosabaKeywords.SwordTechnique)),
            LeiaPowerForm => CreateRandomReward(owner, card => card.Type == CardType.Power),
            _ => throw new InvalidOperationException("Unknown Bisque Doll Holic form.")
        };

        if (upgraded)
            CardCmd.Upgrade(reward);
        reward.EnergyCost.SetThisTurnOrUntilPlayed(0);
        CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardToCombat(reward, PileType.Hand, owner));
    }

    private static CardModel CreateRandomReward(Player owner, Func<CardModel, bool> predicate)
    {
        IEnumerable<CardModel> candidates = owner.Character!.CardPool
            .GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint)
            .Where(card => card.Rarity == CardRarity.Uncommon && card.CanBeGeneratedInCombat && card.CanBeGeneratedByModifiers && predicate(card));
        List<CardModel> pool = candidates.ToList();
        if (pool.Count == 0)
            return owner.Creature.CombatState!.CreateCard<StrikeHasumiLeia>(owner);

        CardModel canonical = owner.RunState.Rng.CombatCardGeneration.NextItem(pool)!;
        return owner.Creature.CombatState!.CreateCard(canonical, owner);
    }
}

[Pool(typeof(TokenCardPool))]
public sealed class LeiaSwordTechniqueForm : PathCustomCardModel
{
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromKeyword(ManosabaKeywords.SwordTechnique)];
    public override string PortraitPath => "leia_sword_technique_form.png".CardsImagePath();
    public LeiaSwordTechniqueForm() : base(0, CardType.Skill, CardRarity.Token, TargetType.None, false) { }
    protected override Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay) => Task.CompletedTask;
}

[Pool(typeof(TokenCardPool))]
public sealed class LeiaSimpleSpearForm : PathCustomCardModel
{
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromCard<SimpleSpear>()];
    public override string PortraitPath => "leia_simple_spear_form.png".CardsImagePath();
    public LeiaSimpleSpearForm() : base(0, CardType.Skill, CardRarity.Token, TargetType.None, false) { }
    protected override Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay) => Task.CompletedTask;
}

[Pool(typeof(TokenCardPool))]
public sealed class LeiaPowerForm : PathCustomCardModel
{
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;
    public override string PortraitPath => "leia_power_form.png".CardsImagePath();
    public LeiaPowerForm() : base(0, CardType.Skill, CardRarity.Token, TargetType.None, false) { }
    protected override Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay) => Task.CompletedTask;
}
