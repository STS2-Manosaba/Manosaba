using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Events.Custom;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.Autopilot;

/// <summary>地圖與非戰鬥房間（事件、休息處、商店、寶箱）的處理。決策來自 Decisions（與模擬器共用）。</summary>
public sealed partial class AutopilotController
{
    private const string RoomRoot = "/root/Game/RootSceneContainer/Run/RoomContainer/";
    private static readonly MethodInfo? MerchantSlotSelect = AccessTools.Method(typeof(NMerchantSlot), "OnSelected");

    private System.Random _rng = new(1);
    /// <summary>點地圖節點時的已造訪數；房間切換前（或逾時前）暫停其他步驟。-1 = 無。</summary>
    private ulong _travelRoom;
    private ulong _travelUntil;

    /// <summary>Instance id of the current room node (changes when a new room loads).</summary>
    private static ulong CurrentRoomId() =>
        Root.GetNodeOrNull(RoomRoot.TrimEnd('/')) is { } rc && rc.GetChildCount() > 0 ? rc.GetChild(rc.GetChildCount() - 1).GetInstanceId() : 0;
    private readonly HashSet<EventModel> _eventChosen = [];

    /// <summary>每個房間節點實例的進度（休息處已選、寶箱已開、商店購買清單…）。</summary>
    private readonly Dictionary<ulong, RoomState> _rooms = [];

    private sealed class RoomState
    {
        public bool Done;
        public bool Opened;
        public bool Taken;
        public Queue<(MerchantEntry e, BotSelector.Ctx ctx, string name)>? Shop;
        public Task? Pending;
    }

    private RoomState RoomStateFor(GodotObject room)
    {
        if (_rooms.Count > 32) _rooms.Clear();
        ulong id = room.GetInstanceId();
        if (!_rooms.TryGetValue(id, out var s)) _rooms[id] = s = new RoomState();
        return s;
    }

    private static Node Root => ((SceneTree)Engine.GetMainLoop()).Root;

    private static MapPoint? CurrentPoint(RunState run)
    {
        var map = run.Map;
        if (map == null) return null;
        return run.VisitedMapCoords.Count == 0 ? map.StartingMapPoint : map.GetPoint(run.VisitedMapCoords[^1]);
    }

    // ───────────── 地圖：與模擬器相同的路線規劃（列舉到 Boss 的所有路線） ─────────────

    private Func<Task>? MapStep(RunState run, Player player, Policy policy)
    {
        var screen = NMapScreen.Instance;
        if (screen == null || !screen.IsOpen || !screen.IsTravelEnabled || !screen.IsVisibleInTree()) return null;
        var points = UiHelper.FindAll<NMapPoint>(screen).Where(p => p.Point != null).ToList();
        List<MapPoint> kids;
        if (run.VisitedMapCoords.Count == 0)
        {
            kids = run.Map?.StartingMapPoint?.Children.ToList() ?? [];
            if (kids.Count == 0) kids = points.Where(p => p.Point.coord.row == 0).Select(p => p.Point).ToList();
        }
        else kids = CurrentPoint(run)?.Children.ToList() ?? [];
        // 以地圖上實際可點的格子為準：例如第二幕起點的先史事件本身就要點（第一幕的 Neow 會自動進入）
        var enabled = points.Where(p => p.IsEnabled && p.IsVisibleInTree()).Select(p => p.Point).ToList();
        if (enabled.Count > 0 && !kids.Any(k => enabled.Any(e => e.coord.Equals(k.coord)))) kids = enabled;
        else if (enabled.Count > 0) kids = kids.Where(k => enabled.Any(e => e.coord.Equals(k.coord))).ToList();
        kids = kids.OrderBy(c => c.coord.row).ThenBy(c => c.coord.col).ToList();
        if (kids.Count == 0) return null;
        var choice = kids.Count == 1 ? kids[0] : Decisions.PlanPath(kids, player, policy, _fights, CardValues.Character ?? "", run.CurrentActIndex);
        var node = points.FirstOrDefault(p => p.Point.coord.Equals(choice.coord));
        if (!Usable(node)) return null;
        var click = Click(node!, $"map -> {choice.PointType} ({choice.coord.row},{choice.coord.col}) of [{string.Join(", ", kids.Select(k => k.PointType))}]");
        return async () =>
        {
            _travelRoom = CurrentRoomId();
            _travelUntil = Time.GetTicksMsec() + 8000;
            await click();
        };
    }

    private Func<Task>? RoomStep(RunState run, Player player, Policy policy)
    {
        if (Root.GetNodeOrNull<CanvasItem>(RoomRoot + "EventRoom") is { } ev && ev.IsVisibleInTree()) return EventStep(ev, run, player, policy);
        if (Root.GetNodeOrNull<NRestSiteRoom>(RoomRoot + "RestSiteRoom") is { } rest && rest.IsVisibleInTree()) return RestStep(rest, run, player, policy);
        if (Root.GetNodeOrNull<NMerchantRoom>(RoomRoot + "MerchantRoom") is { } shop && shop.IsVisibleInTree()) return ShopStep(shop, player, policy);
        if (Root.GetNodeOrNull<NTreasureRoom>(RoomRoot + "TreasureRoom") is { } chest && chest.IsVisibleInTree()) return TreasureStep(chest);
        // 其他有「前進」鈕的房間（例如打完 Boss 回到戰鬥房間，按前進進入下一幕）
        if (Root.GetNodeOrNull(RoomRoot.TrimEnd('/')) is { } rc)
            foreach (var child in rc.GetChildren())
                if (child is IRoomWithProceedButton pr && child is CanvasItem ci && ci.IsVisibleInTree() && Usable(pr.ProceedButton))
                    return Click(pr.ProceedButton, $"{child.Name} proceed");
        return null;
    }

    // ───────────── 事件 ─────────────

    private Func<Task>? EventStep(Node room, RunState run, Player player, Policy policy)
    {
        // 古代事件：先點對話，選項出現後照一般選項處理
        if (UiHelper.FindFirst<NAncientEventLayout>(room) is { } ancient
            && !UiHelper.FindAll<NEventOptionButton>(ancient).Any(b => Usable(b) && !b.Option.IsLocked)
            && ancient.GetNodeOrNull<NButton>("%DialogueHitbox") is { } dialogue && Usable(dialogue))
        {
            return () =>
            {
                LogDecision("ancient dialogue");
                dialogue.EmitSignal(NClickableControl.SignalName.Released, dialogue);
                return Task.CompletedTask;
            };
        }
        if (UiHelper.FindFirst<NFakeMerchant>(room) is { } fake)
        {
            var leave = UiHelper.FindFirst<NProceedButton>(fake);
            return Usable(leave) ? Click(leave!, "fake merchant proceed") : null;
        }
        var buttons = UiHelper.FindAll<NEventOptionButton>(room).Where(b => Usable(b) && b.Option != null && !b.Option.IsLocked).ToList();
        if (buttons.Count == 0) return null;
        var ev = buttons[0].Event;
        bool first = ev == null || _eventChosen.Add(ev);
        Decisions.RestFights = _fights;
        var opt = Decisions.EventPick(ev?.Id.Entry ?? "", buttons.Select(b => b.Option).ToList(), player, policy,
            CardValues.Character ?? "", run.CurrentActIndex, first, _rng);
        var button = buttons.FirstOrDefault(b => b.Option == opt) ?? buttons[0];
        return Click(button, $"event {ev?.Id.Entry} -> {button.Option.TextKey.Split('.').Last()} of [{string.Join(", ", buttons.Select(b => b.Option.TextKey.Split('.').Last()))}]");
    }

    // ───────────── 休息處 ─────────────

    private Func<Task>? RestStep(NRestSiteRoom room, RunState run, Player player, Policy policy)
    {
        var st = RoomStateFor(room);
        if (!st.Done)
        {
            var buttons = UiHelper.FindAll<NRestSiteButton>(room).Where(b => b.Option is { IsEnabled: true } && b.IsVisibleInTree()).ToList();
            if (buttons.Count == 0) return Usable(room.ProceedButton) ? Click(room.ProceedButton, "rest proceed") : null;
            bool preBoss = CurrentPoint(run)?.Children.Any(c => c.PointType == MapPointType.Boss) ?? false;
            Decisions.RestFights = _fights;
            Decisions.RestPoint = CurrentPoint(run);
            var pick = Decisions.RestPick(buttons.Select(b => b.Option).ToList(), player, policy, preBoss, pathPlan: true);
            var button = buttons.FirstOrDefault(b => b.Option == pick) ?? buttons[0];
            st.Done = true;
            return Click(button, $"rest -> {button.Option.GetType().Name.Replace("RestSiteOption", "")} (HP {player.Creature.CurrentHp}/{player.Creature.MaxHp}{(preBoss ? ", before boss" : "")})");
        }
        return Usable(room.ProceedButton) ? Click(room.ProceedButton, "rest proceed") : null;
    }

    // ───────────── 寶箱 ─────────────

    private Func<Task>? TreasureStep(NTreasureRoom room)
    {
        var st = RoomStateFor(room);
        if (!st.Opened)
        {
            var chest = room.GetNodeOrNull<NClickableControl>("Chest");
            if (!Usable(chest)) return null;
            st.Opened = true;
            return Click(chest!, "open chest");
        }
        var relic = UiHelper.FindAll<NTreasureRoomRelicHolder>(room).FirstOrDefault(h => Usable(h));
        if (relic != null && !st.Taken)
        {
            var take = Click(relic, "take relic");
            return () => { st.Taken = true; return take(); };
        }
        if (relic != null) return null;
        return Usable(room.ProceedButton) ? Click(room.ProceedButton, "treasure proceed") : null;
    }

    // ───────────── 商店：與模擬器相同的預算內最佳組合，逐項以商品欄位購買（含購買動畫） ─────────────

    private Func<Task>? ShopStep(NMerchantRoom room, Player player, Policy policy)
    {
        var st = RoomStateFor(room);
        if (st.Pending is { IsCompleted: false }) return null;   // 購買中（例如移除卡牌的選牌畫面）
        if (st.Done)
            return Usable(room.ProceedButton) ? Click(room.ProceedButton, "shop proceed") : null;
        if (!st.Opened)
        {
            st.Opened = true;
            return () =>
            {
                LogDecision("shop open");
                room.OpenInventory();
                return Task.CompletedTask;
            };
        }
        var inv = room.Inventory?.Inventory;
        if (inv == null || !room.Inventory!.IsOpen) return null;
        if (st.Shop == null)
        {
            st.Shop = new Queue<(MerchantEntry, BotSelector.Ctx, string)>(Decisions.ShopPlan(player, inv, policy));
            LogDecision($"shop plan (gold {player.Gold}): [{string.Join(", ", st.Shop.Select(x => $"{x.name} {x.e.Cost}"))}]");
        }
        while (st.Shop.Count > 0)
        {
            var (e, _, name) = st.Shop.Dequeue();
            if (!e.IsStocked || !e.EnoughGold) continue;
            var slot = room.Inventory.GetAllSlots().FirstOrDefault(s => s.Entry == e);
            if (slot == null || MerchantSlotSelect == null) continue;
            return () =>
            {
                LogDecision($"shop buy {name} ({e.Cost})");
                st.Pending = MerchantSlotSelect.Invoke(slot, null) as Task;
                return Task.CompletedTask;
            };
        }
        // 買完：關閉貨架，再按前進
        st.Done = true;
        var back = UiHelper.FindFirst<NBackButton>(room);
        return Usable(back) ? Click(back!, "shop close") : null;
    }
}
