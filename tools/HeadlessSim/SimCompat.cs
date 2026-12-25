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

    public static IDisposable UseSelector(IEnumerable<Player> players, ICardSelector selector)
    {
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

    public static IDisposable UseSelector(Player player, ICardSelector selector) => UseSelector(new[] { player }, selector);

    sealed class Multi(List<IDisposable> scopes) : IDisposable
    {
        public void Dispose() { for (int i = scopes.Count - 1; i >= 0; i--) scopes[i].Dispose(); }
    }
}
