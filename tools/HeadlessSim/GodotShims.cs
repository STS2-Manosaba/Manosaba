using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;

/// <summary>攔截會呼叫 Godot 原生層的遊戲方法，讓戰鬥邏輯能在純 .NET 程序中執行。</summary>
static class GodotShims
{
    public static bool Verbose = Environment.GetEnvironmentVariable("SIM_VERBOSE") == "1";

    public static void Apply()
    {
        var h = new Harmony("manosaba.headless");
        Skip(h, AccessTools.Method(typeof(Logger), "GetIsRunningFromGodotEditor"), nameof(ReturnFalse));
        Skip(h, AccessTools.Method(typeof(ConsoleLogPrinter), "Print"), nameof(LogPrint));
        // 存檔遷移會觸發 Controller 靜態建構子（Godot StringName），戰鬥模擬不需要
        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Saves.Migrations.MigrationRegistry), "RegisterAllMigrations"), nameof(SkipVoid));

        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Debug.ReleaseInfoManager), "GetPossibleReleaseInfoPaths"), nameof(EmptyStrings));

        var clh = typeof(MegaCrit.Sts2.Core.Helpers.CommandLineHelper);
        Skip(h, AccessTools.Method(clh, "HasArg"), nameof(ReturnFalse));
        Skip(h, AccessTools.Method(clh, "TryGetValue"), nameof(NoArgValue));
        Skip(h, AccessTools.Method(clh, "GetValue"), nameof(NullString));

        // 平台／版本資訊鏈（PlatformUtil、GodotFileIo）大量依賴 Godot，單人模擬只需要一個固定值
        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Multiplayer.PeerVersionInfo), "LocalDefault"), nameof(FixedVersion));

        // A party is simulated through the single-player service, where the engine lets one ended turn count for everybody: a teammate who died in the
        // middle of a turn ended it for all, and at the start of a fight nobody got to play. Count the players as in a real online game.
        foreach (var m in AccessTools.GetDeclaredMethods(typeof(MegaCrit.Sts2.Core.Combat.CombatManager)).Where(m => m.Name == "AllPlayersReadyToEndTurn" && m.GetParameters().Length == 1))
            Skip(h, m, nameof(AllReady));

        // 模擬不需要文字；LocManager 未初始化時直接回傳 key
        var loc = typeof(MegaCrit.Sts2.Core.Localization.LocString);
        Skip(h, AccessTools.Method(loc, "GetFormattedText"), nameof(LocKey));
        Skip(h, AccessTools.Method(loc, "GetRawText"), nameof(LocKey));
        Skip(h, AccessTools.Method(loc, "Exists", new[] { typeof(string), typeof(string) }), nameof(ReturnTrue));

        // 怪物台詞泡泡（純 VFX）
        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Commands.TalkCmd), "Play"), nameof(NoSpeech));

        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Runs.RunManager), "WriteReplay"), nameof(SkipVoid));

        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet), "Clear"), nameof(SkipVoid));

        // Godot 原生時間 API 改用 .NET 計時器
        Skip(h, AccessTools.Method(typeof(Godot.Time), "GetTicksMsec"), nameof(TicksMsec));
        Skip(h, AccessTools.Method(typeof(Godot.Time), "GetTicksUsec"), nameof(TicksUsec));
        Skip(h, AccessTools.Method(typeof(Godot.OS), "GetUserDataDir"), nameof(UserDataDir));

        // Godot StringName／NodePath：只保留 .NET 物件、不建立原生字串（UI 類別的靜態欄位大量使用）
        foreach (var t in new[] { typeof(Godot.StringName), typeof(Godot.NodePath) })
        {
            var ctor = AccessTools.Constructor(t, new[] { typeof(string) });
            if (ctor != null) h.Patch(ctor, prefix: new HarmonyMethod(typeof(GodotShims), nameof(SkipVoid)));
        }

        // 資源（圖示、場景）一律視為不存在；hover tip、圖示等 UI 用途
        foreach (var m in typeof(Godot.ResourceLoader).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            if (m.IsGenericMethodDefinition) continue;
            if (m.Name == "Exists") Skip(h, m, nameof(ReturnFalse));
            else if (m.Name == "Load" && !m.ReturnType.IsValueType) Skip(h, m, nameof(ReturnNullObj));
        }
        foreach (var name in new[] { "FileExists", "DirExistsAbsolute" })
        {
            var t = name == "FileExists" ? typeof(Godot.FileAccess) : typeof(Godot.DirAccess);
            var m = AccessTools.Method(t, name);
            if (m != null) Skip(h, m, nameof(ReturnFalse));
        }
        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Assets.AtlasManager), "LoadAtlas"), nameof(SkipVoid));
        Skip(h, AccessTools.Method(typeof(Godot.Engine), "GetMainLoop"), nameof(ReturnNullObj));
        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Platform.PlatformUtil), "GetPlayerName"), nameof(PlayerName));
        // Callable.CallDeferred（下一個 Godot frame 執行）→ 交給 .NET 執行緒池延後執行同一個委派
        foreach (var m in typeof(Godot.Callable).GetMethods().Where(m => m.Name == "CallDeferred"))
            h.Patch(m, prefix: new HarmonyMethod(typeof(GodotShims), nameof(CallDeferred)));

        // 音效單例：遊戲有些地方直接 .Instance.PlayOneShot()（未判 null），給空殼實例並讓所有方法不做事
        StubSingleton(h, typeof(MegaCrit.Sts2.Core.Nodes.Audio.NAudioManager));
        // 死亡動畫（直接呼叫 NCombatRoom.Instance）
        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Models.Monsters.SoulNexus), "AfterDeath", new[] { typeof(MegaCrit.Sts2.Core.Entities.Creatures.Creature) }), nameof(SkipVoid));

        var dir = Path.Combine(Path.GetTempPath(), "manosaba_headless_save");
        Directory.CreateDirectory(dir);
        var save = new MegaCrit.Sts2.Core.Saves.SaveManager(new MegaCrit.Sts2.Core.Saves.Test.MockGodotFileIo(dir), forceSynchronous: true);
        save.InitSettingsDataForTest();
        save.InitPrefsDataForTest();
        // Headless runs have no profile. InitProfileId requires native Godot directory access.
        Skip(h, AccessTools.Method(typeof(MegaCrit.Sts2.Core.Saves.Managers.ProgressSaveManager),
            "SaveProgress", Type.EmptyTypes), nameof(SkipVoid));
        save.PrefsSave.FastMode = MegaCrit.Sts2.Core.Settings.FastModeType.Instant;
        MegaCrit.Sts2.Core.Saves.SaveManager.MockInstanceForTesting(save);
    }

    static readonly List<object> StubKeepAlive = new();

    static void StubSingleton(Harmony h, Type t)
    {
        var stub = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
        GC.SuppressFinalize(stub);
        StubKeepAlive.Add(stub);
        StubInstances[t] = stub;
        h.Patch(AccessTools.PropertyGetter(t, "Instance"), prefix: new HarmonyMethod(typeof(GodotShims), nameof(StubInstance)));
        foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
        {
            if (m.IsGenericMethodDefinition || m.IsAbstract || m.IsSpecialName && !m.Name.StartsWith("get_")) continue;
            string? prefix =
                m.ReturnType == typeof(void) ? nameof(SkipVoid) :
                m.ReturnType == typeof(Task) ? nameof(ReturnCompletedTask) :
                m.ReturnType == typeof(bool) ? nameof(ReturnFalse) :
                !m.ReturnType.IsValueType ? nameof(ReturnNullObj) : null;
            if (prefix == null) continue;
            try { h.Patch(m, prefix: new HarmonyMethod(typeof(GodotShims), prefix)); } catch { }
        }
    }

    static readonly Dictionary<Type, object> StubInstances = new();
    static bool StubInstance(System.Reflection.MethodBase __originalMethod, ref object __result)
    {
        __result = StubInstances[__originalMethod.DeclaringType!];
        return false;
    }
    static bool ReturnCompletedTask(ref Task __result) { __result = Task.CompletedTask; return false; }

    static bool SkipVoid() => false;
    static readonly System.Reflection.PropertyInfo? CallableDelegate = AccessTools.Property(typeof(Godot.Callable), "Delegate");
    static bool CallDeferred(ref Godot.Callable __instance)
    {
        var d = CallableDelegate?.GetValue(__instance) as Delegate;
        if (d != null && d.Method.GetParameters().Length == 0)
        {
            void Go() { try { d.DynamicInvoke(); } catch (Exception e) { SimFix.Note("deferred", e.InnerException ?? e); } }
            if (SynchronizationContext.Current is { } sc) sc.Post(_ => Go(), null); else Task.Run(Go);
        }
        return false;
    }
    static bool PlayerName(ref string __result) { __result = "Bot"; return false; }
    static bool ReturnNullObj(ref object? __result) { __result = null; return false; }
    static bool NoSpeech(ref MegaCrit.Sts2.Core.Nodes.Vfx.NSpeechBubbleVfx? __result) { __result = null; return false; }
    static bool UserDataDir(ref string __result) { __result = Path.Combine(Path.GetTempPath(), "manosaba_headless_save"); return false; }
    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    static bool TicksMsec(ref ulong __result) { __result = (ulong)Clock.ElapsedMilliseconds; return false; }
    static bool TicksUsec(ref ulong __result) { __result = (ulong)(Clock.ElapsedTicks * 1_000_000 / System.Diagnostics.Stopwatch.Frequency); return false; }
    static bool LocKey(MegaCrit.Sts2.Core.Localization.LocString __instance, ref string __result) { __result = __instance.LocEntryKey; return false; }
    static bool EmptyStrings(ref string[] __result) { __result = Array.Empty<string>(); return false; }
    static bool NoArgValue(ref bool __result, ref string? value) { value = null; __result = false; return false; }
    static bool NullString(ref string? __result) { __result = null; return false; }
    static bool AllReady(ref bool __result)
    {
        if (RunSim.Party is not { } party || party.Count < 2) return true;
        __result = MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState()?.CurrentSide != MegaCrit.Sts2.Core.Combat.CombatSide.Enemy && party.All(MegaCrit.Sts2.Core.Combat.CombatManager.Instance.IsPlayerReadyToEndTurn);
        return false;
    }
    static bool FixedVersion(ref MegaCrit.Sts2.Core.Multiplayer.PeerVersionInfo __result)
    {
        __result = new MegaCrit.Sts2.Core.Multiplayer.PeerVersionInfo { version = "headless" };
        return false;
    }
    static bool ReturnTrue(ref bool __result) { __result = true; return false; }

    static void Skip(Harmony h, System.Reflection.MethodBase? m, string prefix)
    {
        if (m == null) throw new MissingMethodException(prefix);
        h.Patch(m, prefix: new HarmonyMethod(typeof(GodotShims), prefix));
    }

    static bool ReturnFalse(ref bool __result) { __result = false; return false; }

    static bool LogPrint(LogLevel logLevel, string text)
    {
        if (logLevel >= LogLevel.Error) { RunSim.AuditError(text); SimFix.Note("log", text); }
        if (Verbose || logLevel >= LogLevel.Warn) Console.WriteLine($"    [game {logLevel}] {text}");
        return false;
    }
}
