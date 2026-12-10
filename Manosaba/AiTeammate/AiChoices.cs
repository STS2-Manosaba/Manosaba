using HarmonyLib;
using Manosaba.Autopilot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.AiTeammate;

/// <summary>
/// Card choices an AI teammate's cards trigger (CardSelectCmd). On the host the game would wait for the AI's
/// PlayerChoiceMessage (WaitForRemoteChoice); instead the host answers with the bot selector and sends the answer to
/// clients as the AI. The options come from the CardSelectCmd call that reserved the choice (captured below).
/// </summary>
internal static class AiChoices
{
    internal enum Kind { Index, Indexes, CombatCards, CombatCard, DeckCards }

    private sealed record Pending(List<CardModel> Options, int Min, int Max, Kind Kind, BotSelector.Ctx Ctx);

    private static readonly Dictionary<ulong, Pending> _pending = [];

    internal static void Capture(Player player, IEnumerable<CardModel> options, int min, int max, Kind kind, BotSelector.Ctx ctx = BotSelector.Ctx.Combat)
    {
        if (!AiPeer.IsAi(player.NetId)) return;
        _pending[player.NetId] = new Pending(options.ToList(), min, max, kind, ctx);
    }

    private static readonly Dictionary<ulong, ulong> _pendingTarget = [];

    /// <summary>The AI's next player-target choice (e.g. the MEND rest option) picks this player.</summary>
    internal static void CaptureTarget(Player player, Player target) => _pendingTarget[player.NetId] = target.NetId;

    internal static PlayerChoiceResult? Answer(Player player)
    {
        if (_pendingTarget.Remove(player.NetId, out var target)) return PlayerChoiceResult.FromPlayerId(target);
        if (!_pending.Remove(player.NetId, out var p)) return null;
        List<CardModel> picked;
        try
        {
            var policy = AutopilotBrain.BasePolicy?.ForCharacter(player.Character.GetType().Name);
            if (policy == null || p.Options.Count == 0) picked = p.Options.Take(p.Min).ToList();
            else
            {
                string? prev = CardValues.Character;
                CardValues.Character = player.Character.GetType().Name;
                try
                {
                    var sel = new BotSelector(policy) { Player = player, Context = p.Ctx };
                    picked = sel.GetSelectedCards(p.Options, p.Min, Math.Max(p.Min, p.Max)).GetAwaiter().GetResult().ToList();
                }
                finally { CardValues.Character = prev; }
            }
        }
        catch (Exception e)
        {
            Log.Warn($"[Manosaba AI] choice failed, taking the first options: {e.Message}");
            picked = p.Options.Take(p.Min).ToList();
        }
        return p.Kind switch
        {
            Kind.Index => PlayerChoiceResult.FromIndex(picked.Count == 0 ? null : p.Options.IndexOf(picked[0])),
            Kind.Indexes => PlayerChoiceResult.FromIndexes(picked.Select(c => p.Options.IndexOf(c)).ToList()),
            Kind.CombatCard => PlayerChoiceResult.FromMutableCombatCard(picked.FirstOrDefault()),
            Kind.CombatCards => PlayerChoiceResult.FromMutableCombatCards(picked),
            _ => PlayerChoiceResult.FromMutableDeckCards(picked),
        };
    }
}

[HarmonyPatch(typeof(PlayerChoiceSynchronizer), nameof(PlayerChoiceSynchronizer.WaitForRemoteChoice))]
internal static class Patch_AiAnswersOwnChoice
{
    private static bool Prefix(Player player, uint choiceId, ref Task<PlayerChoiceResult> __result)
    {
        if (!AiPeer.IsAi(player.NetId) || RunManager.Instance.NetService?.Type != NetGameType.Host) return true;
        if (AiChoices.Answer(player) is not { } result) return true;   // unknown choice: keep waiting (logged by the game)
        AiPeer.SendToClients(new PlayerChoiceMessage { choiceId = choiceId, result = result.ToNetData() }, player.NetId);
        __result = Task.FromResult(result);
        return false;
    }
}

// ── capture the options of each CardSelectCmd entry point (prefix runs before the choice id is reserved) ──

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen))]
internal static class Patch_AiCapture_ChooseACard
{
    private static void Prefix(IReadOnlyList<CardModel> cards, Player player, bool canSkip) =>
        AiChoices.Capture(player, cards, canSkip ? 0 : 1, 1, AiChoices.Kind.Index, BotSelector.Ctx.Reward);
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromSimpleGridForRewards))]
internal static class Patch_AiCapture_GridRewards
{
    private static void Prefix(List<CardCreationResult> cards, Player player, CardSelectorPrefs prefs) =>
        AiChoices.Capture(player, cards.Select(c => c.Card), prefs.MinSelect, prefs.MaxSelect, AiChoices.Kind.Indexes, BotSelector.Ctx.Reward);
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromSimpleGrid))]
internal static class Patch_AiCapture_Grid
{
    private static void Prefix(IReadOnlyList<CardModel> cardsIn, Player player, CardSelectorPrefs prefs) =>
        AiChoices.Capture(player, cardsIn, prefs.MinSelect, prefs.MaxSelect, AiChoices.Kind.Indexes);
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromCombatPile),
    [typeof(PlayerChoiceContext), typeof(CardPile), typeof(Player), typeof(CardSelectorPrefs), typeof(Func<CardModel, bool>)])]
internal static class Patch_AiCapture_CombatPile
{
    private static void Prefix(CardPile pile, Player player, CardSelectorPrefs prefs, Func<CardModel, bool>? filter) =>
        AiChoices.Capture(player, pile.Cards.Where(c => filter == null || filter(c)), prefs.MinSelect, prefs.MaxSelect, AiChoices.Kind.CombatCards);
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHand))]
internal static class Patch_AiCapture_Hand
{
    private static void Prefix(Player player, CardSelectorPrefs prefs, Func<CardModel, bool>? filter) =>
        AiChoices.Capture(player, Hand(player).Where(c => filter == null || filter(c)), prefs.MinSelect, prefs.MaxSelect, AiChoices.Kind.CombatCards);

    internal static IEnumerable<CardModel> Hand(Player p) => p.PlayerCombatState?.Hand.Cards ?? Enumerable.Empty<CardModel>();
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHandForDiscard))]
internal static class Patch_AiCapture_HandDiscard
{
    private static void Prefix(Player player, CardSelectorPrefs prefs, Func<CardModel, bool>? filter) =>
        AiChoices.Capture(player, Patch_AiCapture_Hand.Hand(player).Where(c => filter == null || filter(c)), prefs.MinSelect, prefs.MaxSelect, AiChoices.Kind.CombatCards);
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHandForUpgrade))]
internal static class Patch_AiCapture_HandUpgrade
{
    private static void Prefix(Player player) =>
        AiChoices.Capture(player, Patch_AiCapture_Hand.Hand(player).Where(c => c.IsUpgradable), 1, 1, AiChoices.Kind.CombatCard, BotSelector.Ctx.Upgrade);
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckForUpgrade))]
internal static class Patch_AiCapture_DeckUpgrade
{
    private static void Prefix(Player player, CardSelectorPrefs prefs) =>
        AiChoices.Capture(player, player.Deck.Cards.Where(c => c.IsUpgradable), prefs.MinSelect, prefs.MaxSelect, AiChoices.Kind.DeckCards, BotSelector.Ctx.Upgrade);
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromDeckGeneric))]
internal static class Patch_AiCapture_DeckGeneric
{
    private static void Prefix(Player player, CardSelectorPrefs prefs, Func<CardModel, bool>? filter) =>
        AiChoices.Capture(player, player.Deck.Cards.Where(c => filter == null || filter(c)), prefs.MinSelect, prefs.MaxSelect, AiChoices.Kind.DeckCards, BotSelector.Ctx.Remove);
}

/// <summary>Card rewards wait for the owner's choice directly (not through CardSelectCmd): capture the offered cards.</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Rewards.CardReward), "OnSelect")]
internal static class Patch_AiCapture_CardReward
{
    private static readonly AccessTools.FieldRef<MegaCrit.Sts2.Core.Rewards.CardReward, List<CardCreationResult>> Cards =
        AccessTools.FieldRefAccess<MegaCrit.Sts2.Core.Rewards.CardReward, List<CardCreationResult>>("_cards");

    private static void Prefix(MegaCrit.Sts2.Core.Rewards.CardReward __instance) =>
        AiChoices.Capture(__instance.Player, Cards(__instance).Select(c => c.Card), 0, 1, AiChoices.Kind.Index, BotSelector.Ctx.Reward);
}
