using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Nodes.Relics;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.Autopilot;

/// <summary>最上層畫面（獎勵、選卡、卡牌網格、水晶球…）的處理：每次只點一下，下一幀再看畫面變化。</summary>
public sealed partial class AutopilotController
{
    private static readonly FieldInfo? CardRewardOptions = AccessTools.Field(typeof(NCardRewardSelectionScreen), "_options");
    private static readonly FieldInfo? CardRewardAlternatives = AccessTools.Field(typeof(NCardRewardSelectionScreen), "_extraOptions");

    /// <summary>每個畫面實例已處理過的狀態（已點過的獎勵按鈕、預定選取的卡、已按下的張數）。</summary>
    private readonly Dictionary<ulong, ScreenState> _screens = [];

    private sealed class ScreenState
    {
        public readonly HashSet<ulong> Clicked = [];
        public List<CardModel>? Plan;
        public int Pressed;
        public bool Crafted;
    }

    private ScreenState StateFor(GodotObject screen)
    {
        if (_screens.Count > 64) _screens.Clear();
        ulong id = screen.GetInstanceId();
        if (!_screens.TryGetValue(id, out var s)) _screens[id] = s = new ScreenState();
        return s;
    }

    private static Node? TopOverlay()
    {
        var stack = NOverlayStack.Instance;
        if (stack == null || stack.ScreenCount == 0) return null;
        return stack.Peek() as Node;
    }

    private static Func<Task> Click(NClickableControl button, string log)
    {
        return () =>
        {
            LogDecision(log);
            button.ForceClick();
            return Task.CompletedTask;
        };
    }

    private static Func<Task> PressHolder(NCardHolder holder, string log)
    {
        return () =>
        {
            LogDecision(log);
            holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
            return Task.CompletedTask;
        };
    }

    private static bool Usable(NClickableControl? c) => c != null && GodotObject.IsInstanceValid(c) && c.IsEnabled && c.IsVisibleInTree();

    private Func<Task>? OverlayStep(Node top, RunState run, Player player, Policy policy)
    {
        if (top is CanvasItem ci && !ci.IsVisibleInTree()) return null;
        return top switch
        {
            NRewardsScreen s => RewardsStep(s, player, policy),
            NCardRewardSelectionScreen s => CardRewardStep(s, player, policy),
            NCardGridSelectionScreen s => GridStep(s, player, policy),
            NChooseACardSelectionScreen s => ChooseACardStep(s, player, policy),
            NChooseABundleSelectionScreen s => BundleStep(s, player, policy),
            NChooseARelicSelection s => RelicChoiceStep(s, policy),
            NCrystalSphereScreen s => CrystalSphereStep(s),
            NGameOverScreen => GameOverStep(),
            _ => null,   // 不認得的畫面：交給玩家
        };
    }

    // 戰鬥獎勵／事件獎勵：依序領取（藥水欄滿則略過藥水），卡牌獎勵開啟選卡畫面，最後按前進
    private Func<Task>? RewardsStep(NRewardsScreen screen, Player player, Policy policy)
    {
        var st = StateFor(screen);
        if (!st.Crafted)
        {
            // 與模擬器相同：先合成藥水騰出欄位，避免藥水獎勵浪費
            st.Crafted = true;
            if (policy["potion_smart"] > 0) return () => RelicRules.CraftPotions(player);
        }
        foreach (var b in UiHelper.FindAll<NRewardButton>(screen))
        {
            if (!Usable(b) || b.Reward == null || st.Clicked.Contains(b.GetInstanceId())) continue;
            st.Clicked.Add(b.GetInstanceId());
            if (b.Reward is PotionReward pr && !player.HasOpenPotionSlots)
            {
                // 藥水欄滿：新藥水比身上最差的一瓶好 → 先丟掉那瓶再領取（與模擬器相同）
                if (Decisions.PotionToReplace(player, pr.Potion, policy) is not { } drop) continue;
                var click = Click(b, $"reward PotionReward (swap {drop.GetType().Name} -> {pr.Potion.GetType().Name})");
                return async () => { await PotionCmd.Discard(drop); await click(); };
            }
            return Click(b, $"reward {b.Reward.GetType().Name}");
        }
        var proceed = UiHelper.FindFirst<NProceedButton>(screen);
        return Usable(proceed) ? Click(proceed!, "rewards proceed") : null;
    }

    // 卡牌獎勵：與模擬器同一個判斷（BotSelector.GetSelectedCardReward：選卡價值超過門檻才拿，否則略過）
    private Func<Task>? CardRewardStep(NCardRewardSelectionScreen screen, Player player, Policy policy)
    {
        var holders = UiHelper.FindAll<NCardHolder>(screen).Where(h => h.CardModel != null && h.IsVisibleInTree()).ToList();
        if (holders.Count == 0) return null;
        var options = CardRewardOptions?.GetValue(screen) as IReadOnlyList<CardCreationResult>;
        var alts = CardRewardAlternatives?.GetValue(screen) as IReadOnlyList<CardRewardAlternative> ?? [];
        if (options == null) return null;
        var choice = new BotSelector(policy) { Player = player, Context = BotSelector.Ctx.Reward }.GetSelectedCardReward(options, alts);
        if (choice.card != null && holders.FirstOrDefault(h => h.CardModel == choice.card) is { } pick)
            return PressHolder(pick, $"card reward pick {CardName(pick.CardModel!)} from [{string.Join(", ", holders.Select(h => CardName(h.CardModel!)))}]");

        int skipIndex = alts.ToList().FindIndex(a => a.OptionId.Equals("Skip", StringComparison.OrdinalIgnoreCase));
        var altButtons = UiHelper.FindAll<NCardRewardAlternativeButton>(screen);
        if (skipIndex >= 0 && skipIndex < altButtons.Count && Usable(altButtons[skipIndex]))
            return Click(altButtons[skipIndex], $"card reward skip [{string.Join(", ", holders.Select(h => CardName(h.CardModel!)))}]");
        // 不能略過：拿價值最高的
        var best = holders.OrderByDescending(h => policy.PickValue(h.CardModel!, player)).First();
        return PressHolder(best, $"card reward forced {CardName(best.CardModel!)}");
    }

    /// <summary>卡牌網格選擇（移除、變化、升級、附魔、從牌堆選牌…）：先決定要選哪些卡，逐張點選，再按確認。</summary>
    private Func<Task>? GridStep(NCardGridSelectionScreen screen, Player player, Policy policy)
    {
        var st = StateFor(screen);
        var holders = UiHelper.FindAll<NGridCardHolder>(screen).Where(h => h.CardModel != null).ToList();

        // 預覽已出現（選滿或已按確認）：按預覽裡的確認
        foreach (var name in new[] { "%PreviewContainer", "%UpgradeSinglePreviewContainer", "%UpgradeMultiPreviewContainer" })
        {
            if (screen.GetNodeOrNull<Control>(name) is { } preview && preview.IsVisibleInTree())
            {
                var pc = UiHelper.FindAll<NConfirmButton>(preview).FirstOrDefault(Usable);
                return pc != null ? Click(pc, "confirm selection") : null;
            }
        }

        if (st.Plan == null)
        {
            if (holders.Count == 0) return null;
            var prefs = AccessTools.Field(screen.GetType(), "_prefs")?.GetValue(screen) as CardSelectorPrefs?;
            int min = prefs?.MinSelect ?? 1, max = prefs?.MaxSelect ?? 1;
            var intent = SelectIntent.Current;
            var ctx = screen switch
            {
                NDeckUpgradeSelectScreen or NDeckEnchantSelectScreen => BotSelector.Ctx.Upgrade,
                NDeckCardSelectScreen when intent == SelectIntent.Kind.Remove => BotSelector.Ctx.Remove,
                _ when CombatManager.Instance.IsInProgress => BotSelector.Ctx.Combat,
                _ => BotSelector.Ctx.Event,
            };
            var options = holders.Select(h => h.CardModel!).Distinct().ToList();
            // 附魔畫面：依附魔類型挑對象（例如完美契合放常抽的牌，不放能力牌）
            if (screen is NDeckEnchantSelectScreen && AccessTools.Field(screen.GetType(), "_enchantment")?.GetValue(screen) is EnchantmentModel ench)
            {
                SelectIntent.Enchantment = ench.Id.Entry;
                SelectIntent.Method = "FromDeckForEnchantment";
            }
            var selector = new BotSelector(policy) { Player = player, Context = ctx };
            st.Plan = selector.GetSelectedCards(options, min, max).GetAwaiter().GetResult().ToList();
            LogDecision($"select ({screen.GetType().Name}, {ctx}, intent {intent}{(screen is NDeckEnchantSelectScreen ? ", enchant " + SelectIntent.Enchantment : "")}, {min}-{max}) -> [{string.Join(", ", st.Plan.Select(CardName))}]");
        }

        if (st.Pressed < st.Plan.Count)
        {
            var card = st.Plan[st.Pressed++];
            var holder = holders.FirstOrDefault(h => h.CardModel == card);
            return holder != null ? PressHolder(holder, $"  pick {CardName(card)}") : (() => Task.CompletedTask);
        }
        var confirm = UiHelper.FindAll<NConfirmButton>(screen).FirstOrDefault(Usable);
        return confirm != null ? Click(confirm, "confirm selection") : null;
    }

    private Func<Task>? ChooseACardStep(NChooseACardSelectionScreen screen, Player player, Policy policy)
    {
        var holders = UiHelper.FindAll<NCardHolder>(screen).Where(h => h.CardModel != null && h.IsVisibleInTree()).ToList();
        if (holders.Count == 0) return null;
        var ctx = CombatManager.Instance.IsInProgress ? BotSelector.Ctx.Combat : BotSelector.Ctx.Reward;
        var pick = new BotSelector(policy) { Player = player, Context = ctx }
            .GetSelectedCards(holders.Select(h => h.CardModel!).ToList(), 1, 1).GetAwaiter().GetResult().FirstOrDefault();
        var holder = holders.FirstOrDefault(h => h.CardModel == pick) ?? holders[0];
        return PressHolder(holder, $"choose card {CardName(holder.CardModel!)} from [{string.Join(", ", holders.Select(h => CardName(h.CardModel!)))}]");
    }

    private Func<Task>? BundleStep(NChooseABundleSelectionScreen screen, Player player, Policy policy)
    {
        var confirm = UiHelper.FindAll<NConfirmButton>(screen).FirstOrDefault(Usable);
        if (confirm != null) return Click(confirm, "confirm bundle");
        var bundles = UiHelper.FindAll<NCardBundle>(screen).Where(b => Usable(b.Hitbox)).ToList();
        if (bundles.Count == 0) return null;
        var best = bundles.OrderByDescending(b => b.Bundle.Sum(c => policy.PickValue(c, player))).First();
        return Click(best.Hitbox, $"bundle [{string.Join(", ", best.Bundle.Select(CardName))}]");
    }

    private static Func<Task>? RelicChoiceStep(NChooseARelicSelection screen, Policy policy)
    {
        var holders = UiHelper.FindAll<NRelicBasicHolder>(screen).Where(h => Usable(h) && h.Relic?.Model != null).ToList();
        if (holders.Count > 0)
        {
            var best = holders.OrderByDescending(h => Decisions.RelicValue(h.Relic.Model, policy)).First();
            return Click(best, $"choose relic {best.Relic.Model.GetType().Name} of [{string.Join(", ", holders.Select(h => $"{h.Relic.Model.GetType().Name} {Decisions.RelicValue(h.Relic.Model, policy):0.00}"))}]");
        }
        var button = UiHelper.FindAll<NClickableControl>(screen).FirstOrDefault(Usable);
        return button != null ? Click(button, "choose relic") : null;
    }

    private Func<Task>? CrystalSphereStep(NCrystalSphereScreen screen)
    {
        var proceed = screen.GetNodeOrNull<NProceedButton>("%ProceedButton");
        if (Usable(proceed)) return Click(proceed!, "crystal sphere proceed");
        var cells = screen.GetNodeOrNull<Control>("%Cells");
        if (cells == null) return null;
        var hidden = UiHelper.FindAll<NCrystalSphereCell>(cells).Where(c => c.Visible && c.Entity.IsHidden).ToList();
        if (hidden.Count == 0) return null;
        var cell = hidden[_rng.Next(hidden.Count)];
        return () =>
        {
            LogDecision("crystal sphere cell");
            cell.EmitSignal(NClickableControl.SignalName.Released, cell);
            return Task.CompletedTask;
        };
    }

    // 冒險結束：停下來讓玩家看結算
    private Func<Task>? GameOverStep()
    {
        return () =>
        {
            LogDecision("== game over, autopilot off");
            Active = false;
            return Task.CompletedTask;
        };
    }
}

/// <summary>節點搜尋（與遊戲 AutoSlay 的 UiHelper 相同做法）。</summary>
internal static class UiHelper
{
    public static List<T> FindAll<T>(Node start) where T : Node
    {
        var list = new List<T>();
        if (GodotObject.IsInstanceValid(start)) Collect(start, list);
        return list;
    }

    private static void Collect<T>(Node node, List<T> found) where T : Node
    {
        if (!GodotObject.IsInstanceValid(node)) return;
        if (node is T item) found.Add(item);
        foreach (Node child in node.GetChildren()) Collect(child, found);
    }

    public static T? FindFirst<T>(Node start) where T : Node
    {
        if (!GodotObject.IsInstanceValid(start)) return null;
        if (start is T result) return result;
        foreach (Node child in start.GetChildren())
            if (FindFirst<T>(child) is { } r) return r;
        return null;
    }
}
