using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

/// <summary>
/// 判斷打出某張卡是否可能產生藥水：掃描卡牌 OnPlay（async 狀態機的 MoveNext）的 IL，
/// 是否呼叫 PotionCmd.TryToProcure*。依類型快取。原版與 mod 通用，不需逐卡列名。
/// </summary>
static class PotionGen
{
    static readonly Dictionary<Type, bool> Cache = new();

    public static bool CardMayProcure(CardModel c)
    {
        var t = c.GetType();
        lock (Cache)
        {
            if (Cache.TryGetValue(t, out var b)) return b;
            b = false;
            try
            {
                var methods = new List<MethodBase>();
                for (var cur = t; cur != null && cur != typeof(CardModel); cur = cur.BaseType)
                {
                    var on = cur.GetMethod("OnPlay", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                    if (on != null) methods.Add(on);
                    foreach (var nt in cur.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
                        if (nt.Name.Contains("OnPlay") && nt.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) is { } mn)
                            methods.Add(mn);
                }
                foreach (var m in methods)
                {
                    foreach (var ins in PatchProcessor.GetOriginalInstructions(m))
                        if (ins.operand is MethodInfo mi && mi.DeclaringType?.Name == "PotionCmd" && mi.Name.StartsWith("TryToProcure")) { b = true; break; }
                    if (b) break;
                }
            }
            catch { }
            return Cache[t] = b;
        }
    }
}
