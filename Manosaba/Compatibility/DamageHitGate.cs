using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using System.Reflection;

namespace Manosaba.Compatibility;

/// <summary>
/// Tells HP-loss / redirect hooks whether the current call belongs to the damage that is really being applied.
/// <para>
/// Main (1118/1119) runs the damage hooks once per hit, after <c>Hook.BeforeDamageReceived</c>.
/// Beta (1211+) runs the whole pipeline (<c>GetDamageResults</c>) twice per hit with timing None:
/// once before <c>BeforeDamageReceived</c> to pick hit VFX, then again to apply. Card / poison previews run it too.
/// Side effects (consuming stacks, summoning) must happen only in the applying pass, or they happen twice.
/// </para>
/// <para>
/// The gate opens for the target once <c>Hook.BeforeDamageReceived</c> has fully finished and closes after the
/// AfterOsty phase of a non-preview <c>Hook.ModifyHpLost</c>, which every pass reaches. Beta's VFX pass
/// therefore always sees a closed gate, and main behaves exactly as before.
/// It must not open earlier: Thorns deals its own damage inside <c>BeforeDamageReceived</c>, and that nested hit
/// would close the gate before the original hit is applied.
/// </para>
/// </summary>
internal static class DamageHitGate
{
    private static Creature? _liveTarget;
    private static int _previewDepth;

    /// <summary>True while hooks run for the damage actually being applied to <paramref name="target"/>.</summary>
    public static bool IsLive(Creature? target) => target != null && _previewDepth == 0 && _liveTarget == target;

    internal static void Open(Creature? target) => _liveTarget = target;

    internal static void Close()
    {
        if (_previewDepth == 0)
            _liveTarget = null;
    }

    internal static void EnterPreview() => _previewDepth++;

    internal static void ExitPreview() => _previewDepth = Math.Max(0, _previewDepth - 1);
}

/// <remarks>
/// Patches use named parameters only. <c>Hook.ModifyHpLost</c> has an <c>out</c> parameter, and a postfix taking
/// <c>__args</c> would write a stale null back into it.
/// </remarks>
[HarmonyPatch]
internal static class Patch_DamageHitGate
{
    // HpLossHookPhase values differ between versions (beta inserted BeforeWuppy): resolve AfterOsty by name at runtime.
    private static readonly HpLossHookPhase AfterOstyPhase =
        Enum.TryParse(typeof(HpLossHookPhase), "AfterOsty", out object? phase) ? (HpLossHookPhase)phase! : default;

    [HarmonyPatch]
    private static class OpenAfterBeforeDamageReceived
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Hook), "BeforeDamageReceived");

        // Same name on main and beta.
        private static void Postfix(Creature target, ref Task __result)
        {
            if (__result.IsCompletedSuccessfully)
                DamageHitGate.Open(target);
            else
                __result = OpenWhenFinished(__result, target);
        }

        private static async Task OpenWhenFinished(Task hook, Creature target)
        {
            await hook;
            DamageHitGate.Open(target);
        }
    }

    [HarmonyPatch]
    private static class CloseAfterOstyPhase
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Hook), "ModifyHpLost");

        private static void Postfix(HpLossHookPhase phases)
        {
            if (AfterOstyPhase != default && phases.HasFlag(AfterOstyPhase))
                DamageHitGate.Close();
        }
    }

    /// <summary>Beta only: damage previews run the same hooks; mark them so the gate stays shut.</summary>
    [HarmonyPatch]
    private static class MarkDamagePreview
    {
        private static MethodBase? Target => AccessTools.Method(typeof(CreatureCmd), "GetDamageResultsPreview");

        private static bool Prepare() => Target != null;

        private static MethodBase TargetMethod() => Target!;

        private static void Prefix() => DamageHitGate.EnterPreview();

        private static Exception? Finalizer(Exception? __exception)
        {
            DamageHitGate.ExitPreview();
            return __exception;
        }
    }
}
