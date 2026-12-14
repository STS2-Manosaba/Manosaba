using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.ValueProps;

/// <summary>
/// Sim-only sensitivity levers (--sens dmg=1.1,blk=1.1,draw=1,energy=1): scale the player's powered attack damage and
/// block, add cards to the turn draw or max energy. Previews go through the same hooks, so the bot plans with them.
/// Used to ask "which stat would move this character's win rate" without editing any card. Does not touch the game.
/// </summary>
static class Sensitivity
{
    public static double Dmg = 1, Blk = 1;
    public static int Draw, Energy;

    public static void Install(string spec)
    {
        foreach (var kv in spec.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = kv.Split('=');
            if (p.Length != 2) continue;
            switch (p[0])
            {
                case "dmg": Dmg = double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture); break;
                case "blk": Blk = double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture); break;
                case "draw": Draw = int.Parse(p[1]); break;
                case "energy": Energy = int.Parse(p[1]); break;
            }
        }
        var h = new Harmony("manosaba.headless.sensitivity");
        if (Dmg != 1) h.Patch(AccessTools.Method(typeof(Hook), nameof(Hook.ModifyDamage)), postfix: new HarmonyMethod(typeof(Sensitivity), nameof(PostDamage)));
        if (Blk != 1) h.Patch(AccessTools.Method(typeof(Hook), nameof(Hook.ModifyBlock)), postfix: new HarmonyMethod(typeof(Sensitivity), nameof(PostBlock)));
        if (Draw != 0) h.Patch(AccessTools.Method(typeof(Hook), nameof(Hook.ModifyHandDraw)), postfix: new HarmonyMethod(typeof(Sensitivity), nameof(PostDraw)));
        if (Energy != 0) h.Patch(AccessTools.Method(typeof(Hook), nameof(Hook.ModifyMaxEnergy)), postfix: new HarmonyMethod(typeof(Sensitivity), nameof(PostEnergy)));
        Console.WriteLine($"    sensitivity: dmg x{Dmg} blk x{Blk} draw +{Draw} energy +{Energy}");
    }

    static void PostDamage(Creature? dealer, ValueProp props, ref decimal __result)
    {
        if (dealer?.Player != null && props.HasFlag(ValueProp.Move) && !props.HasFlag(ValueProp.Unpowered) && __result > 0)
            __result = Math.Round(__result * (decimal)Dmg);
    }

    static void PostBlock(Creature target, ValueProp props, ref decimal __result)
    {
        if (target?.Player != null && props.HasFlag(ValueProp.Move) && __result > 0)
            __result = Math.Round(__result * (decimal)Blk);
    }

    static void PostDraw(ref decimal __result) => __result += Draw;

    static void PostEnergy(ref decimal __result) => __result += Energy;
}
