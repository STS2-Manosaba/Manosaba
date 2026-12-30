using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;

namespace Manosaba.AiTeammate;

/// <summary>
/// Host lobby controls for AI teammates (P5): pick a Manosaba character and add / remove an AI player. The AI is a
/// normal lobby player (ready, own slot) announced to clients with PlayerJoinedMessage; its id is registered with
/// AiPeer so the host drives it during the run.
/// </summary>
internal static class AiLobby
{
    private static readonly System.Reflection.MethodInfo? TryAddSlot =
        AccessTools.Method(typeof(StartRunLobby), "TryAddPlayerInFirstAvailableSlot");

    internal static string Text(string key, string fallback) =>
        LocString.GetIfExists("settings_ui", "MANOSABA-" + key)?.GetFormattedText() ?? fallback;

    internal static List<CharacterModel> Characters() =>
        ModelDb.AllCharacters.Where(c => c.GetType().Namespace?.StartsWith("manosaba", StringComparison.OrdinalIgnoreCase) == true)
            .OrderBy(c => c.GetType().Name, StringComparer.Ordinal).ToList();

    private static int LobbyInt(StartRunLobbyPlayer p, string field) =>
        AccessTools.Field(typeof(StartRunLobbyPlayer), field)?.GetValue(p) is int v ? v : 0;

    internal static bool Add(StartRunLobby lobby, CharacterModel character)
    {
        if (lobby.NetService.Type != NetGameType.Host || TryAddSlot == null) return false;
        if (lobby.Players.Count(p => AiPeer.IsAi(p.id)) >= AiPeer.MaxAi) return false;
        var host = lobby.LocalPlayer;
        ulong id = AiPeer.NextFreeId();
        object?[] slotArgs = TryAddSlot.GetParameters().Length >= 5
            ? [host.unlockState, LobbyInt(host, "maxStandardAscension"), LobbyInt(host, "maxBlitzAscension"), true, id]   // beta 1119+
            : [host.unlockState, LobbyInt(host, "maxMultiplayerAscensionUnlocked"), true, id];                            // main
        if (TryAddSlot.Invoke(lobby, slotArgs) is not StartRunLobbyPlayer added)
            return false;   // lobby full
        int idx = lobby.Players.FindIndex(p => p.id == id);
        added.character = character;
        added.isReady = true;
        lobby.Players[idx] = added;
        AiPeer.Register(id);
        lobby.LobbyListener.PlayerConnected(added);
        lobby.NetService.SendMessage(new PlayerJoinedMessage { lobbyPlayer = added });
        Log.Info($"[Manosaba AI] added AI teammate {id} as {character.GetType().Name}");
        return true;
    }

    internal static bool RemoveLast(StartRunLobby lobby)
    {
        if (lobby.NetService.Type != NetGameType.Host) return false;
        int idx = lobby.Players.FindLastIndex(p => AiPeer.IsAi(p.id));
        if (idx < 0) return false;
        var p = lobby.Players[idx];
        lobby.Players.RemoveAt(idx);
        AiPeer.Unregister(p.id);
        lobby.LobbyListener.RemotePlayerDisconnected(p);
        lobby.NetService.SendMessage(new PlayerLeftMessage { playerId = p.id });
        return true;
    }
}

/// <summary>Adds the AI teammate row (character picker + add / remove) to the host's multiplayer character select.</summary>
[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.InitializeMultiplayerAsHost))]
internal static class Patch_CharacterSelect_AiTeammateControls
{
    private static void Postfix(NCharacterSelectScreen __instance)
    {
        AiPeer.Clear();
        if (!AiPeer.Enabled) return;
        if (__instance.GetNodeOrNull("ManosabaAiTeammate") != null) return;
        var chars = AiLobby.Characters();
        if (chars.Count == 0) return;
        var box = new HBoxContainer { Name = "ManosabaAiTeammate", Position = new Vector2(40, 40) };
        box.AddThemeConstantOverride("separation", 8);
        var picker = new OptionButton();
        foreach (var c in chars) picker.AddItem(c.Title.GetFormattedText());
        var add = new Button { Text = AiLobby.Text("AI_TEAMMATE.add", "Add AI teammate") };
        var remove = new Button { Text = AiLobby.Text("AI_TEAMMATE.remove", "Remove AI teammate") };
        remove.Disabled = true;
        void Refresh()
        {
            add.Disabled = AiPeer.Ids.Count >= AiPeer.MaxAi;
            remove.Disabled = AiPeer.Ids.Count == 0;
        }
        add.Pressed += () =>
        {
            if (__instance.Lobby is { } lobby && picker.Selected >= 0) AiLobby.Add(lobby, chars[picker.Selected]);
            Refresh();
        };
        remove.Pressed += () =>
        {
            if (__instance.Lobby is { } lobby) AiLobby.RemoveLast(lobby);
            Refresh();
        };
        box.AddChild(picker);
        box.AddChild(add);
        box.AddChild(remove);
        __instance.AddChild(box);
    }
}

/// <summary>
/// Loading a saved multiplayer run: AI teammates are players in the save (ids in AiPeer's reserved range). They never
/// connect, so the host adds them to the load lobby as ready and registers them again.
/// </summary>
[HarmonyPatch(typeof(LoadRunLobby), nameof(LoadRunLobby.AddLocalHostPlayer))]
internal static class Patch_LoadRunLobby_RestoreAiTeammates
{
    private static void Postfix(LoadRunLobby __instance)
    {
        AiPeer.Clear();
        if (!AiPeer.Enabled || __instance.NetService.Type != NetGameType.Host) return;
        foreach (var sp in __instance.Run.Players)
        {
            if (!AiPeer.IsAiRange(sp.NetId) || __instance.Players.Any(p => p.id == sp.NetId)) continue;
            var lp = new LoadRunLobbyPlayer { id = sp.NetId, isReady = true, isModded = true };
            __instance.Players.Add(lp);
            AiPeer.Register(sp.NetId);
            __instance.LobbyListener.PlayerConnected(lp);
            Log.Info($"[Manosaba AI] restored AI teammate {sp.NetId} from save");
        }
    }
}

/// <summary>
/// AI teammates have no platform account: show "character name(AI)" on every machine (recognised by id range).
/// The character comes from the run when one is in progress, otherwise from the character-select lobby.
/// </summary>
[HarmonyPatch]
internal static class Patch_AiTeammateName
{
    // the platform classes and not PlatformUtil.GetPlayerNameRaw: that one is a single call, which the runtime builds into its
    // callers, so a patch on it is never reached
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods() =>
        AccessTools.GetTypesFromAssembly(typeof(MegaCrit.Sts2.Core.Platform.PlatformUtil).Assembly)
            .Where(t => t.IsClass && !t.IsAbstract && t.GetInterface("IPlatformUtilStrategy") != null)
            .Select(t => AccessTools.DeclaredMethod(t, "GetPlayerName", [typeof(ulong)]))
            .Where(m => m != null)!;

    internal static WeakReference<NCharacterSelectScreen>? Screen;

    private static bool Prefix(ulong playerId, ref string __result)
    {
        if (!AiPeer.IsAiRange(playerId)) return true;
        CharacterModel? ch = null;
        try
        {
            ch = MegaCrit.Sts2.Core.Runs.RunManager.Instance.DebugOnlyGetState()?.Players.FirstOrDefault(p => p.NetId == playerId)?.Character;
            if (ch == null && Screen != null && Screen.TryGetTarget(out var s) && GodotObject.IsInstanceValid(s) && s.Lobby is { } lobby)
                ch = lobby.Players.FirstOrDefault(p => p.id == playerId).character;
        }
        catch (Exception e) { Log.Warn($"[Manosaba AI] name lookup failed: {e.Message}"); }
        string title = ch?.Title.GetFormattedText() ?? AiLobby.Text("AI_TEAMMATE.name", "AI teammate");
        __result = $"{title}(AI)";
        return false;
    }
}

[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.InitializeMultiplayerAsHost))]
internal static class Patch_AiName_HostScreen
{
    private static void Postfix(NCharacterSelectScreen __instance) => Patch_AiTeammateName.Screen = new(__instance);
}

[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.InitializeMultiplayerAsClient))]
internal static class Patch_AiName_ClientScreen
{
    private static void Postfix(NCharacterSelectScreen __instance) => Patch_AiTeammateName.Screen = new(__instance);
}
