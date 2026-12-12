using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.Autopilot;

/// <summary>
/// 手動遊玩時的對照紀錄（測試期）：自動戰鬥關閉時，玩家每打一張牌、每用一瓶藥水，都在 decisions.log 記下
/// 當下局面與「bot 在同一局面會怎麼做」，用來比對玩家與 bot 打法的差異。只在單人、Manosaba 角色時記錄。
/// </summary>
internal static class ShadowLog
{
    private static object? _combat;
    private static int _turn;
    private static readonly HashSet<CardModel> _playedThisTurn = new();

    private static bool Ready(Player? player, out Policy policy, out ICombatState combat)
    {
        policy = null!; combat = null!;
        if (!AutopilotController.DecisionLogEnabled || AutopilotController.Active || player == null) return false;
        if (!CombatManager.Instance.IsInProgress || !RunManager.Instance.IsInProgress) return false;
        if (RunManager.Instance.NetService?.Type != NetGameType.Singleplayer) return false;
        if (!LocalContext.IsMe(player) || !AutopilotBrain.IsSupported(player)) return false;
        if (AutopilotBrain.BasePolicy is not { } bp) return false;
        if (player.Creature.CombatState is not { } c || player.PlayerCombatState is not { Phase: PlayerTurnPhase.Play }) return false;
        var run = RunManager.Instance.DebugOnlyGetState();
        CardValues.Character = player.Character.GetType().Name;
        CardValues.Multiplayer = false;
        bool boss = run?.CurrentRoom?.RoomType == RoomType.Boss;
        policy = Policy.Style(bp.ForCharacter(CardValues.Character), CardValues.Character, boss);
        combat = c;
        return true;
    }

    /// <summary>First action of a turn: write the turn's starting state (same format as the autopilot's own turn lines).</summary>
    private static void TurnHeader(Player player, ICombatState combat)
    {
        int turn = player.PlayerCombatState!.TurnNumber;
        if (ReferenceEquals(_combat, combat) && _turn == turn) return;
        _combat = combat; _turn = turn; _playedThisTurn.Clear();
        AutopilotController.LogDecision($"[manual] T{turn} HP {player.Creature.CurrentHp}/{player.Creature.MaxHp} block {player.Creature.Block} energy {player.PlayerCombatState!.Energy} incoming {Policy.IncomingDamage(player, combat)}");
        AutopilotController.LogDecision($"  hand [{string.Join(", ", player.PlayerCombatState!.Hand.Cards.Select(c => AutopilotController.CardName(c) + "(" + (c.EnergyCost.CostsX ? "X" : c.EnergyCost.GetResolved().ToString()) + ")"))}]"
            + $" enemies [{string.Join(", ", combat.Enemies.Where(e => e.IsAlive).Select(e => $"{e.Monster?.GetType().Name ?? e.GetType().Name} {e.CurrentHp}hp{(e.Block > 0 ? $" {e.Block}blk" : "")} {string.Join("/", e.Powers.Where(p => p.Amount != 0).Select(p => p.GetType().Name.Replace("Power", "") + p.Amount))}"))}]"
            + $" potions [{string.Join(", ", player.Potions.Select(p => p.GetType().Name))}]");
    }

    public static void BeforeCardPlay(CardModel card, Creature? target)
    {
        try
        {
            var player = card.Owner;
            if (!Ready(player, out var policy, out var combat)) return;
            if (!player.PlayerCombatState!.Hand.Cards.Contains(card)) return;   // auto-play / copies: not the player's own choice
            TurnHeader(player, combat);
            int turn = player.PlayerCombatState!.TurnNumber;
            var pick = policy.ChooseCard(player, combat, turn, new HashSet<CardModel>(_playedThisTurn));
            string you = AutopilotController.CardName(card) + (target?.Monster != null ? " -> " + target.Monster.GetType().Name : "");
            string bot = pick == null ? "end turn"
                : AutopilotController.CardName(pick.Value.card) + (pick.Value.target?.Monster != null ? " -> " + pick.Value.target.Monster.GetType().Name : "");
            bool same = pick != null && ReferenceEquals(pick.Value.card, card)
                        && (pick.Value.target == null || target == null || ReferenceEquals(pick.Value.target, target));
            bool sameName = pick != null && pick.Value.card.GetType() == card.GetType() && pick.Value.card.IsUpgraded == card.IsUpgraded;
            AutopilotController.LogDecision($"  you {you} | bot {bot}{(same || sameName ? " (same)" : "")}");
            _playedThisTurn.Add(card);
        }
        catch (Exception e)
        {
            AutopilotController.LogDecision($"  [manual] log error: {e.Message}");
        }
    }

    public static void BeforePotionUse(PotionModel potion, Creature? target)
    {
        try
        {
            var player = potion.Owner;
            if (!Ready(player, out var policy, out var combat)) return;
            TurnHeader(player, combat);
            var room = RunManager.Instance.DebugOnlyGetState()?.CurrentRoom?.RoomType;
            bool big = room is RoomType.Elite or RoomType.Boss;
            var botUse = policy.SmartPotions(player, combat, player.PlayerCombatState!.TurnNumber, big, AutopilotBrain.NeverUsePotions);
            AutopilotController.LogDecision($"  you potion {potion.GetType().Name}{(target?.Monster != null ? " -> " + target.Monster.GetType().Name : "")}"
                + $" | bot potions now [{string.Join(", ", botUse.Select(p => p.GetType().Name))}]");
        }
        catch (Exception e)
        {
            AutopilotController.LogDecision($"  [manual] log error: {e.Message}");
        }
    }
}

// Manual plays from the hand UI go through EnqueueManualPlay (TryManualPlay is the autopilot's path)
[HarmonyPatch(typeof(CardModel), "EnqueueManualPlay")]
internal static class Patch_CardModel_EnqueueManualPlay_ShadowLog
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(CardModel __instance, Creature? target) => ShadowLog.BeforeCardPlay(__instance, target);
}

/// <summary>Choose-a-card screens (e.g. Meruru PotionSelect): log the player's pick next to the bot's.</summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.CardSelectCmd), nameof(MegaCrit.Sts2.Core.Commands.CardSelectCmd.FromChooseACardScreen))]
internal static class Patch_CardSelect_ChooseACard_ShadowLog
{
    private static void Postfix(IReadOnlyList<CardModel> cards, Player player, ref Task<CardModel?> __result)
    {
        if (!AutopilotController.DecisionLogEnabled || AutopilotController.Active || !LocalContext.IsMe(player) || !AutopilotBrain.IsSupported(player)) return;
        if (RunManager.Instance.NetService?.Type != NetGameType.Singleplayer || AutopilotBrain.BasePolicy is not { } bp) return;
        string bot = "?";
        try
        {
            CardValues.Character = player.Character.GetType().Name;
            var sel = new BotSelector(bp.ForCharacter(CardValues.Character)) { Player = player, Context = BotSelector.Ctx.Combat };
            SelectIntent.Method = "FromChooseACardScreen";
            bot = string.Join(",", sel.GetSelectedCards(cards, 1, 1).GetAwaiter().GetResult().Select(c => c.GetType().Name));
        }
        catch (Exception e) { bot = "error " + e.Message; }
        var options = string.Join(", ", cards.Select(c => c.GetType().Name));
        var potions = string.Join(", ", player.Potions.Select(p => p.GetType().Name));
        __result = Log(__result, options, potions, bot, player);

        static async Task<CardModel?> Log(Task<CardModel?> t, string options, string potions, string bot, Player player)
        {
            var picked = await t;
            AutopilotController.LogDecision($"  choose [{options}] slots [{potions}] HP {player.Creature.CurrentHp}/{player.Creature.MaxHp}"
                + $" | you {picked?.GetType().Name ?? "skip"} | bot {bot}{(picked?.GetType().Name == bot ? " (same)" : "")}");
            return picked;
        }
    }
}

/// <summary>Meruru potion crafting by hand: log which pair was combined.</summary>
[HarmonyPatch(typeof(Manosaba.Characters.HikamiMeruru.PotionCraft.PotionCraftService), nameof(Manosaba.Characters.HikamiMeruru.PotionCraft.PotionCraftService.TryCraftPair))]
internal static class Patch_PotionCraft_ShadowLog
{
    private static void Prefix(Player owner, PotionModel first, PotionModel second)
    {
        if (!AutopilotController.DecisionLogEnabled || AutopilotController.Active || !LocalContext.IsMe(owner)) return;
        if (RunManager.Instance.NetService?.Type != NetGameType.Singleplayer) return;
        AutopilotController.LogDecision($"  you craft {first.GetType().Name} + {second.GetType().Name}"
            + $" (combat {CombatManager.Instance.IsInProgress}) slots [{string.Join(", ", owner.Potions.Select(p => p.GetType().Name))}]");
    }
}

[HarmonyPatch(typeof(PotionModel), nameof(PotionModel.EnqueueManualUse))]
internal static class Patch_PotionModel_EnqueueManualUse_ShadowLog
{
    private static void Prefix(PotionModel __instance, Creature? target) => ShadowLog.BeforePotionUse(__instance, target);
}
