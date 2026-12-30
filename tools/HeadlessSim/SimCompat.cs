using System.Reflection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

/// <summary>Simulator-only adapters for game APIs that differ between main and beta.</summary>
static class SimCompat
{
    // main: CardSelectCmd.UseSelector(selector) (global); beta: RunManager.Instance.CardSelectorStack.PushSelector(player, selector).
    static readonly MethodInfo? UseSelectorMethod = typeof(CardSelectCmd).GetMethods(BindingFlags.Public | BindingFlags.Static)
        .FirstOrDefault(m => m.Name == "UseSelector" && m.GetParameters().Length >= 1);
    static readonly PropertyInfo? StackProperty = typeof(RunManager).GetProperty("CardSelectorStack");

    static readonly AsyncLocal<ICardSelector?> lastSelector = new();
    /// <summary>beta: the selectors belong to the player objects of the loaded run. After a run was loaded from a save its player has none, and every
    /// choice (card rewards too) silently picked nothing.</summary>
    public static void ReattachSelector(Player player)
    {
        if (UseSelectorMethod == null && lastSelector.Value is { } s) UseSelector(player, s);
    }

    public static IDisposable UseSelector(IEnumerable<Player> players, ICardSelector selector)
    {
        lastSelector.Value = selector;
        if (UseSelectorMethod != null)
        {
            var ps = UseSelectorMethod.GetParameters();
            var args = ps.Select((p, i) => i == 0 ? selector : p.HasDefaultValue ? p.DefaultValue : null).ToArray();
            return (IDisposable)UseSelectorMethod.Invoke(null, args)!;
        }
        var stack = StackProperty?.GetValue(RunManager.Instance) ?? throw new MissingMethodException("CardSelectCmd", "UseSelector/PushSelector");
        var push = stack.GetType().GetMethod("PushSelector", new[] { typeof(Player), typeof(ICardSelector) })
            ?? throw new MissingMethodException(stack.GetType().FullName, "PushSelector");
        var scopes = players.Select(p => (IDisposable)push.Invoke(stack, new object[] { p, selector })!).ToList();
        return new Multi(scopes);
    }

    // main: MerchantEntry.OnTryPurchaseWrapper; beta: OnTryPurchaseUnsynchronized (same parameters).
    static readonly MethodInfo? PurchaseMethod = typeof(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry).GetMethod("OnTryPurchaseWrapper")
        ?? typeof(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry).GetMethod("OnTryPurchaseUnsynchronized");
    public static Task<bool> TryPurchase(MegaCrit.Sts2.Core.Entities.Merchant.MerchantEntry e, MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory? inv, bool free = false) =>
        (Task<bool>)PurchaseMethod!.Invoke(e, new object?[] { inv, free })!;

    // main: MerchantRoom.Inventories; beta: RunManager.Instance.MerchantSynchronizer holds them for the room that is open.
    static readonly PropertyInfo? InventoriesProperty = typeof(MegaCrit.Sts2.Core.Rooms.MerchantRoom).GetProperty("Inventories");
    static MegaCrit.Sts2.Core.Rooms.MerchantRoom? _shop;
    /// <summary>The shop of this player in a room that was not entered through EnterInternal; made at the first call for the room.</summary>
    public static MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory ShopInventory(RunState run, Player player, MegaCrit.Sts2.Core.Rooms.MerchantRoom room)
    {
        if (InventoriesProperty != null)
        {
            var list = (List<MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory>)InventoriesProperty.GetValue(room)!;
            if (list.Count == 0)
            {
                HarmonyLib.AccessTools.Field(typeof(MegaCrit.Sts2.Core.Rooms.MerchantRoom), "_runState").SetValue(room, run);
                foreach (var pl in run.Players) list.Add(MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory.CreateForNormalMerchant(pl));
            }
            return list[run.GetPlayerSlotIndex(player)];
        }
        var sync = typeof(RunManager).GetProperty("MerchantSynchronizer")?.GetValue(RunManager.Instance) ?? throw new MissingMemberException("RunManager", "MerchantSynchronizer");
        if (!ReferenceEquals(_shop, room))
        {
            _shop = room;
            sync.GetType().GetMethod("OnMerchantExited")!.Invoke(sync, null);      // the last shop was not left through the room either
            sync.GetType().GetMethod("OnMerchantEntered")!.Invoke(sync, new object?[] { null });
        }
        return (MegaCrit.Sts2.Core.Entities.Merchant.MerchantInventory)sync.GetType().GetMethod("GetInventoryFor")!.Invoke(sync, new object[] { player })!;
    }

    public static IDisposable UseSelector(Player player, ICardSelector selector) => UseSelector(new[] { player }, selector);

    sealed class Multi(List<IDisposable> scopes) : IDisposable
    {
        public void Dispose() { for (int i = scopes.Count - 1; i >= 0; i--) scopes[i].Dispose(); }
    }
}
