using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

/// <summary>
/// 以無頭方式載入 BaseLib 與 Manosaba：登記到 ModManager（讓 ModelDb 掃描到自訂模型），
/// 再呼叫各自的 [ModInitializer]，並 patch 掉初始化中只與 Godot UI／腳本有關的呼叫。
/// </summary>
static class ModLoader
{
    /// <summary>MANOSABA_BIN 可指定另一份 Manosaba.dll 所在目錄（例如 tools/card_balance/baselines/X：修改前的快照，用來做前後比較）。</summary>
    public static readonly string ModBin = Environment.GetEnvironmentVariable("MANOSABA_BIN") is { Length: > 0 } mb
        ? Path.GetFullPath(mb)
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\..\Manosaba\.godot\mono\temp\bin\Debug"));

    /// <summary>實際遊戲從 Steam 工作坊載入 BaseLib（附 BaseLibCompatibilityHelper），這裡沿用同一份。</summary>
    public static readonly string BaseLibDir = Environment.GetEnvironmentVariable("BASELIB_DIR")
        ?? @"F:\SteamLibrary\steamapps\workshop\content\2868840\3737335127\BaseLib";

    /// <summary>回傳 [BaseLib, Manosaba]；helper 只登記不初始化。</summary>
    public static List<Assembly> Load()
    {
        ShimInitOnlyCalls();
        var mods = (List<Mod>)AccessTools.Field(typeof(ModManager), "_mods").GetValue(null)!;
        Assembly Add(string dir, string id)
        {
            var asm = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir, id + ".dll"));
            var mod = new Mod { path = dir, state = ModLoadState.Loaded,
                manifest = new ModManifest { id = id, affectsGameplay = id == "Manosaba" } };
            mod.assemblies.Add(asm);
            mods.Add(mod);
            return asm;
        }
        // 新版 BaseLib 工作坊項目已不附 helper，有才載入
        if (File.Exists(Path.Combine(BaseLibDir, "BaseLibCompatibilityHelper.dll")))
            Add(BaseLibDir, "BaseLibCompatibilityHelper");
        var baseLib = Add(BaseLibDir, "BaseLib");
        var mano = Add(ModBin, "Manosaba");
        Console.WriteLine($"    BaseLib {baseLib.GetName().Version} from {BaseLibDir}");
        Console.WriteLine($"    Manosaba from {ModBin} ({File.GetLastWriteTime(mano.Location):yyyy-MM-dd HH:mm})");
        return new List<Assembly> { baseLib, mano };
    }

    /// <summary>
    /// 重現 BaseLibMain.Initialize 與 Manosaba Entry.Init 中與玩法相關的步驟（Harmony patch、設定登記）；
    /// 略過日誌監聽、Godot 腳本登記、UI 節點工廠、輸入追蹤與音效登記。
    /// </summary>
    public static void CallInitializers(IReadOnlyList<Assembly> assemblies)
    {
        var baseLib = assemblies[0];
        var mano = assemblies[1];
        ShimBaseLib(baseLib);
        var mainHarmony = (Harmony)AccessTools.Property(baseLib.GetType("BaseLib.BaseLibMain"), "MainHarmony").GetValue(null)!;

        Try("BaseLib config", () => Register(baseLib, "BaseLib", baseLib.GetType("BaseLib.Config.BaseLibConfig")!));
        foreach (var name in new[] { "BaseLib.Patches.Saves.ExtendedSavePatches", "BaseLib.Patches.Content.TheBigPatchToCardPileCmdAdd", "BaseLib.Patches.Content.CustomBadgesPatch" })
            Try(name, () => AccessTools.Method(AccessTools.TypeByName(name), "Patch", new[] { typeof(Harmony) }).Invoke(null, new object[] { mainHarmony }));
        PatchAllTolerant(mainHarmony, baseLib);

        // Manosaba：輸入追蹤（完美防禦的按鍵偵測）只與玩家操作有關
        Try("PerfectGuardInputTracker", () => new Harmony("manosaba.headless.mano").Patch(
            AccessTools.Method(mano.GetType("Manosaba.Input.PerfectGuardInputTracker"), "EnsureInstalled"),
            prefix: new HarmonyMethod(typeof(ModLoader), nameof(SkipCall))));
        Try("Manosaba config",() => Register(baseLib, "Manosaba", mano.GetType("Manosaba.Config.ManosabaConfig")!));
        PatchAllTolerant(new Harmony("Manosaba"), mano);
        Try("common card weights override", () => ApplyCommonWeightOverride(mano));
    }

    /// <summary>
    /// 模擬專用：環境變數 MANOSABA_SIM_COMMON_WEIGHTS="TonoHanna=0.5;SawatariCoco=0.8" 覆寫各角色共用卡權重
    /// （CommonCardWeights.WeightsByPool），用來比較不同權重而不必改遊戲程式碼。PerCard 不支援，維持遊戲設定。
    /// </summary>
    static void ApplyCommonWeightOverride(Assembly mano)
    {
        string? spec = Environment.GetEnvironmentVariable("MANOSABA_SIM_COMMON_WEIGHTS");
        if (string.IsNullOrWhiteSpace(spec)) return;
        var weightsType = mano.GetType("manosaba.Characters.Common.CommonCardWeights")!;
        var recordType = weightsType.GetNestedType("PoolWeights")!;
        var dict = (System.Collections.IDictionary)AccessTools.Field(weightsType, "WeightsByPool").GetValue(null)!;
        foreach (var part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=');
            string character = kv[0].Trim();
            float w = float.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture);
            var poolType = mano.GetTypes().First(t => t.Name == character + "CardPool");
            dict[poolType] = Activator.CreateInstance(recordType, w, null)!;
            Console.WriteLine($"[sim] common card weight {character} = {w}");
        }    }

    static void Register(Assembly baseLib, string id, Type configType)
    {
        var reg = baseLib.GetType("BaseLib.Config.ModConfigRegistry")!;
        AccessTools.Method(reg, "Register").Invoke(null, new[] { id, Activator.CreateInstance(configType)! });
    }

    static readonly HashSet<string> AudioTypes = new()
    {
        "MegaCrit.Sts2.Core.Nodes.Audio.NAudioManager", "MegaCrit.Sts2.Core.Audio.Debug.NDebugAudioManager",
        "MegaCrit.Sts2.Core.Commands.SfxCmd", "MegaCrit.Sts2.Core.Nodes.Audio.NRunMusicController",
    };

    static void PatchAllTolerant(Harmony harmony, Assembly asm)
    {
        int ok = 0, skipped = 0;
        var failed = new List<string>();
        foreach (var type in SafeTypes(asm).Where(t => t.GetCustomAttributes<HarmonyPatch>().Any()))
        {
            // 音效相關 patch 只影響播放，且會在無頭環境碰到 Godot 原生層
            var targets = type.GetCustomAttributes<HarmonyPatch>()
                .Concat(type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).SelectMany(m => m.GetCustomAttributes<HarmonyPatch>()))
                .Select(a => a.info.declaringType).Where(t => t != null);
            if (targets.Any(t => AudioTypes.Contains(t!.FullName!))) { skipped++; continue; }
            try { harmony.CreateClassProcessor(type).Patch(); ok++; }
            catch (Exception e) { failed.Add($"{type.Name}: {Inner(e).Message}"); }
        }
        Console.WriteLine($"    {asm.GetName().Name}: {ok} patch classes applied, {skipped} audio skipped, {failed.Count} failed");
        foreach (var f in failed.Take(15)) Console.WriteLine($"      - {f}");
    }

    static void Try(string what, Action a)
    {
        try { a(); }
        catch (Exception e) { Console.WriteLine($"    [warn] {what}: {Inner(e).GetType().Name}: {Inner(e).Message}"); if (GodotShims.Verbose) Console.WriteLine(Inner(e).StackTrace); }
    }

    static Exception Inner(Exception e)
    {
        while (e is TargetInvocationException or TypeInitializationException && e.InnerException != null) e = e.InnerException!;
        return e;
    }

    static void ShimInitOnlyCalls()
    {
        var h = new Harmony("manosaba.headless.modinit");
        void Skip(MethodBase? m) { if (m == null) throw new MissingMethodException(); h.Patch(m, prefix: new HarmonyMethod(typeof(ModLoader), nameof(SkipCall))); }
        Skip(AccessTools.Method(typeof(Godot.OS), "AddLogger"));
        Skip(AccessTools.Method(typeof(Godot.Bridge.ScriptManagerBridge), "LookupScriptsInAssembly"));
        // BaseLib 的 UI 型別引用了不在發佈包內的 BaseLibCompatibilityHelper；略過無法載入的型別
        h.Patch(AccessTools.PropertyGetter(typeof(MegaCrit.Sts2.Core.Helpers.ReflectionHelper), "ModTypes"),
            prefix: new HarmonyMethod(typeof(ModLoader), nameof(SafeModTypes)));
    }

    /// <summary>BaseLib 載入後才能 patch 的項目（目標型別在 BaseLib 內）。</summary>
    public static void ShimBaseLib(Assembly baseLib)
    {
        var h = new Harmony("manosaba.headless.baselib");
        // 保留 SavedSpireField 初始化；略過 UI 用的 AddedNode 與 Godot 節點類別的欄位
        h.Patch(AccessTools.Method(baseLib.GetType("BaseLib.Patches.PostModInitPatch"), "CheckSpecialSpireField"),
            prefix: new HarmonyMethod(typeof(ModLoader), nameof(SkipUiSpireField)));
    }

    static bool SkipUiSpireField(FieldInfo field)
    {
        if (typeof(Godot.GodotObject).IsAssignableFrom(field.DeclaringType)) return false;
        var ft = field.FieldType;
        return !(ft.IsGenericType && ft.GetGenericTypeDefinition().Name.StartsWith("AddedNode"));
    }

    public static Type[] SafeTypes(Assembly a)
    {
        try { return a.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray()!; }
    }

    static Type[]? _modTypes;
    static bool SafeModTypes(ref Type[] __result)
    {
        __result = _modTypes ??= ModManager.GetLoadedMods().SelectMany(m => m.assemblies).SelectMany(SafeTypes).ToArray();
        return false;
    }

    static bool SkipCall() => false;
}
