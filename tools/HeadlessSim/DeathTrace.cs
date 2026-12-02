using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.ValueProps;

/// <summary>除錯用（SIM_DEATH_TRACE=1）：玩家 HP 大幅下降或歸零時印出呼叫堆疊。</summary>
static class DeathTrace
{
    public static void Install()
    {
        if (Environment.GetEnvironmentVariable("SIM_DEATH_TRACE") != "1") return;
        var h = new Harmony("manosaba.headless.deathtrace");
        h.Patch(AccessTools.Method(typeof(Creature), nameof(Creature.SetCurrentHpInternal)),
            prefix: new HarmonyMethod(typeof(DeathTrace), nameof(Pre)));
        h.Patch(AccessTools.Method(typeof(Creature), nameof(Creature.LoseHpInternal)),
            prefix: new HarmonyMethod(typeof(DeathTrace), nameof(PreLose)));
    }

    static void Pre(Creature __instance, decimal amount)
    {
        if (__instance.Player == null || __instance.CurrentHp - amount < 10) return;
        Console.WriteLine($"      [hp] set {__instance.CurrentHp} -> {amount}\n{Stack()}");
    }

    static void PreLose(Creature __instance, decimal amount, ValueProp props)
    {
        if (__instance.Player == null || amount < 10) return;
        Console.WriteLine($"      [hp] lose {amount} ({props}) at {__instance.CurrentHp}\n{Stack()}");
    }

    static string Stack() => string.Join("\n", Environment.StackTrace.Split('\n')
        .Where(l => l.Contains("MegaCrit") || l.Contains("Manosaba")).Take(12).Select(l => "         " + l.Trim()));
}
