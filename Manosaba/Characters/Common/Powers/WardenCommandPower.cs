using Manosaba.Characters.Common.Overrides;
using Manosaba.Extensions;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;

namespace Manosaba.Characters.Common.Powers;

public sealed class WardenCommandPower : PathCustomPowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        [HoverTipFactory.FromKeyword(ManosabaKeywords.Execution), HoverTipFactory.FromKeyword(CardKeyword.Ethereal)];

    public override int ModifyCardPlayCount(CardModel card, Creature? target, int playCount)
    {
        _ = target;
        if (card.Owner.Creature != Owner)
        {
            return playCount;
        }

        if (!ExecutionCardHelper.IsExecutionCard(card))
        {
            return playCount;
        }

        return playCount + Amount;
    }

    /// <summary>回合開始時，每層產生一張帶虛無的隨機處刑卡加入手牌。依 Id 排序後用戰鬥生成 RNG 挑選，多人結果一致。</summary>
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player != Owner.Player || player.Creature?.CombatState is not { } combatState)
        {
            return;
        }

        CardModel[] options = ModelDb.AllCards
            .Where(card => card.CanBeGeneratedInCombat && ExecutionCardHelper.IsExecutionCard(card))
            .OrderBy(card => card.Id.Entry, StringComparer.Ordinal)
            .ToArray();
        if (options.Length == 0)
        {
            return;
        }

        List<CardModel> cards = [];
        for (int i = 0; i < Amount; i++)
        {
            CardModel? canonical = player.RunState.Rng.CombatCardGeneration.NextItem(options);
            if (canonical == null)
            {
                continue;
            }

            CardModel card = combatState.CreateCard(canonical, player);
            card.AddKeyword(CardKeyword.Ethereal);
            cards.Add(card);
        }

        if (cards.Count > 0)
        {
            await CardPileCmd.AddGeneratedCardsToCombat(cards, PileType.Hand, player);
        }
    }
}
