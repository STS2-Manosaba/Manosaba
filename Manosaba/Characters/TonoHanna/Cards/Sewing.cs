using System.Linq;
using BaseLib.Utils;
using manosaba.Characters.TonoHanna;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Manosaba.Characters.TonoHanna.Cards;

[Pool(typeof(TonoHannaCardPool))]
public class Sewing : PathCustomCardModel
{
    private const int energyCost = 1;
    private const CardType type = CardType.Skill;
    private const CardRarity rarity = CardRarity.Common;
    private const TargetType targetType = TargetType.Self;
    private const bool shouldShowInCardLibrary = true;

    protected override IEnumerable<DynamicVar> CanonicalVars => [new BlockVar(6m, ValueProp.Move)];

    public Sewing() : base(energyCost, type, rarity, targetType, shouldShowInCardLibrary)
    {
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        await CreatureCmd.GainBlock(Owner.Creature, DynamicVars.Block, cardPlay);

        static bool IsUpgradablePuppet(CardModel c) =>
            c.Tags.Contains(ManosabaCardTags.Puppet) && c.IsUpgradable;

        // 手牌沒有人偶牌：隨機生成 1 張升級過的人偶牌加入手牌（候選與米莉亞人偶的轉化規則相同：Hanna 卡池中已解鎖、符合單人／多人限制的人偶牌）
        if (!PileType.Hand.GetPile(Owner).Cards.Any(c => c.Tags.Contains(ManosabaCardTags.Puppet)))
        {
            await GenerateUpgradedPuppet();
            return;
        }

        List<CardModel> upgradablePuppets = PileType.Hand.GetPile(Owner).Cards
            .Where(IsUpgradablePuppet)
            .ToList();
        if (upgradablePuppets.Count == 0)
            return;

        if (IsUpgraded)
        {
            foreach (CardModel c in upgradablePuppets)
                CardCmd.Upgrade(c);
            return;
        }

        var prefs = new CardSelectorPrefs(new LocString("cards", "MANOSABA-SEWING.selectionScreenPrompt"), 1);
        IEnumerable<CardModel> picked = await CardSelectCmd.FromHand(choiceContext, Owner, prefs, IsUpgradablePuppet, this);
        foreach (CardModel c in picked)
            CardCmd.Upgrade(c);
    }

    private async Task GenerateUpgradedPuppet()
    {
        if (CombatState == null || Owner?.RunState == null)
            return;

        // 依 Id 排序後以同步的戰鬥 RNG 抽選，多人連線各端結果一致
        List<CardModel> pool = ModelDb.CardPool<TonoHannaCardPool>()
            .GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint)
            .Where(c => c.Tags.Contains(ManosabaCardTags.Puppet))
            .Where(c => Owner.RunState.Players.Count > 1
                ? c.MultiplayerConstraint != CardMultiplayerConstraint.SingleplayerOnly
                : c.MultiplayerConstraint != CardMultiplayerConstraint.MultiplayerOnly)
            .GroupBy(c => c.Id)
            .Select(g => g.First())
            .OrderBy(c => c.Id.Entry, StringComparer.Ordinal)
            .ToList();
        if (pool.Count == 0)
            return;

        CardModel puppet = CombatState.CreateCard(pool[Owner.RunState.Rng.CombatCardSelection.NextInt(pool.Count)], Owner);
        if (puppet.IsUpgradable)
            CardCmd.Upgrade(puppet);
        CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardToCombat(puppet, PileType.Hand, Owner));
    }
}
