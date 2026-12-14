using BaseLib.Utils;
using Manosaba.Characters.Common.Cards;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using Manosaba.Characters.Common.Powers;
using Manosaba.Characters.Common.Overrides;
using Manosaba.Combat;
using manosaba.Characters.SakurabaEma.Combat;
using manosaba.Characters.SakurabaEma.Relics;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.ValueProps;

namespace manosaba.Characters.SakurabaEma.Powers;

public sealed class InterrogationStartPower : FieldPowerModel
{
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override bool AllowNegative => false;
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        [HoverTipFactory.FromPower<GuiltPower>(), HoverTipFactory.FromCard<FirstDiscoverer>(),
            HoverTipFactory.FromCard<Counterargument>(), HoverTipFactory.FromCard<GuiltQuestion>(),
            HoverTipFactory.FromKeyword(ManosabaKeywords.Evidence)];

    internal static Player[] LivingPlayers(ICombatState field) =>
        field.Players.Where(p => p.Creature.IsAlive).OrderBy(p => p.NetId).ToArray();

    internal static Player Pick(Player[] players) =>
        players[players[0].RunState.Rng.CombatTargets.NextInt(players.Length)];

    internal static async Task Give<T>(Player player, PileType pile) where T : CardModel
    {
        if (player.Creature.CombatState is not { } combat || CombatManager.Instance.IsOverOrEnding) return;
        var card = combat.CreateCard<T>(player);
        var position = pile == PileType.Draw ? CardPilePosition.Random : CardPilePosition.Bottom;
        CardCmd.PreviewCardPileAdd(await EmaCardGeneration.Add(card, pile, player, position));
    }

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState combat)
    {
        var players = LivingPlayers(combat);
        if (players.Length == 0) return;
        await Give<GuiltQuestion>(Pick(players), PileType.Hand);
        foreach (var player in players)
            await WitchEncyclopediaState.GenerateRandomEvidence(player);
    }

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, MegaCrit.Sts2.Core.Entities.Cards.CardPlay? cardPlay)
    {
        bool trialAttack = IsTrialAttack(props, cardSource);
        bool culpritAttack = dealer?.GetPowerAmount<TrueCulpritPower>() > 0 && props.IsPoweredAttack();
        return dealer != null && (trialAttack || culpritAttack)
            ? dealer.GetPowerAmount<GuiltPower>()
            : 0m;
    }

    internal static bool IsTrialAttack(ValueProp props, CardModel? cardSource) =>
        props.HasFlag(ValueProp.Move) && cardSource?.Type == CardType.Attack &&
        cardSource.Keywords.Contains(ManosabaKeywords.Trial);

    public static async Task ApplyToField(PlayerChoiceContext choiceContext, Creature applier, CardModel? cardSource)
    {
        var field = applier.CombatState
            ?? throw new InvalidOperationException("Interrogation Start requires an active combat.");
        bool alreadyActive = FieldPowerState.Has<InterrogationStartPower>(field);
        FieldPowerState.Apply<InterrogationStartPower>(field, 1);

        FieldPowerState.Ensure<InterrogationProgressPower>(field);
        if (alreadyActive) return;

        await InterrogationStartPresentation.Play();
        var players = LivingPlayers(field);
        if (players.Length == 0) return;
        await Give<FirstDiscoverer>(Pick(players), PileType.Hand);
        foreach (var player in players)
            await Give<Counterargument>(player, PileType.Draw);

        foreach (var player in field.Players.OrderBy(player => player.NetId))
            foreach (var legRing in player.Relics.OfType<LegRing>())
                await legRing.OnInterrogationStart(choiceContext, field);
    }
}
