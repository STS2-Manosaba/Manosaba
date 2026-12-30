using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Runs;

namespace Manosaba.AiTeammate;

/// <summary>
/// Host-side stand-in for an AI teammate (P5). The host is authoritative, so it can act for a virtual player:
/// game actions go through ActionQueueSynchronizer.EnqueueAction(action, aiId) (enqueued locally and announced to
/// clients with the AI's id), and synchronizer messages are dispatched to the host's own handlers as if sent by the
/// AI and broadcast to clients with the AI as sender. Nothing here runs unless an AI teammate was added.
/// </summary>
internal static class AiPeer
{
    /// <summary>Net ids reserved for AI teammates (high range, never a Steam id).</summary>
    internal const ulong FirstAiId = 0xA1A1_0000_0000_0001UL;

    /// <summary>At most this many AI teammates in a lobby.</summary>
    internal const int MaxAi = 1;

    private static readonly HashSet<ulong> _ids = [];

    internal static IReadOnlyCollection<ulong> Ids => _ids;

    internal static bool IsAi(ulong id) => _ids.Contains(id);

    /// <summary>True for ids handed out by NextFreeId (used to recognise AI players in a save).</summary>
    internal static bool IsAiRange(ulong id) => id >= FirstAiId && id < FirstAiId + 64;

    /// <summary>
    /// Master switch for the AI teammate feature: off unless the game is started with --manosaba-ai-teammate (Steam launch
    /// options), until it has been tried in real games. With it off no lobby controls are shown and no AI id is ever
    /// registered, so every other AI patch stays idle.
    /// </summary>
    internal static readonly bool Enabled =
        Environment.GetCommandLineArgs().Contains("--manosaba-ai-teammate", StringComparer.OrdinalIgnoreCase);

    internal static void Register(ulong id) { if (Enabled) _ids.Add(id); }

    internal static void Unregister(ulong id) => _ids.Remove(id);

    internal static void Clear() => _ids.Clear();

    internal static ulong NextFreeId()
    {
        ulong id = FirstAiId;
        while (_ids.Contains(id)) id++;
        return id;
    }

    private static readonly MethodInfo? EnqueueActionMethod =
        AccessTools.Method(typeof(ActionQueueSynchronizer), "EnqueueAction", [typeof(GameAction), typeof(ulong)]);

    private static readonly FieldInfo? MessageBusField = AccessTools.Field(typeof(NetHostGameService), "_messageBus");

    private static readonly MethodInfo? SendToClientMethod =
        AccessTools.Method(typeof(NetHostGameService), "SendMessageToClientInternal");

    private static readonly FieldInfo? ConnectedPeersField = AccessTools.Field(typeof(NetHostGameService), "_connectedPeers");

    /// <summary>Enqueue a game action owned by the AI player (host only).</summary>
    internal static bool Enqueue(GameAction action, ulong aiId)
    {
        if (RunManager.Instance.NetService is not NetHostGameService || EnqueueActionMethod == null)
        {
            Log.Warn($"[Manosaba AI] cannot enqueue {action}: not host or API missing");
            return false;
        }
        EnqueueActionMethod.Invoke(RunManager.Instance.ActionQueueSynchronizer, [action, aiId]);
        return true;
    }

    /// <summary>Send a synchronizer message as the AI: host handlers first, then every connected client.</summary>
    internal static bool Send<T>(T message, ulong aiId) where T : INetMessage
    {
        if (RunManager.Instance.NetService is not NetHostGameService host
            || MessageBusField?.GetValue(host) is not NetMessageBus bus)
        {
            Log.Warn($"[Manosaba AI] cannot send {typeof(T).Name}: not host or API missing");
            return false;
        }
        bus.SendMessageToAllHandlers(message, aiId);
        return SendToClients(message, aiId);
    }

    /// <summary>Send a message to every connected client with the AI as sender (host handlers are not called).</summary>
    internal static bool SendToClients<T>(T message, ulong aiId) where T : INetMessage
    {
        if (RunManager.Instance.NetService is not NetHostGameService host) return false;
        if (SendToClientMethod == null || ConnectedPeersField?.GetValue(host) is not System.Collections.IEnumerable peers) return true;
        var send = SendToClientMethod.MakeGenericMethod(typeof(T));
        foreach (var peer in peers)
        {
            var t = peer.GetType();
            ulong peerId = (ulong)(t.GetField("peerId")?.GetValue(peer) ?? 0UL);
            bool ready = (bool)(t.GetField("readyForBroadcasting")?.GetValue(peer) ?? false);
            if (!ready || IsAi(peerId)) continue;
            send.Invoke(host, [message, peerId, message.Mode.ToChannelId(), (ulong?)aiId]);
        }
        return true;
    }
}

/// <summary>
/// Messages the host addresses to an AI teammate have no connection behind them: drop them at the transport.
/// (NetHostGameService.SendMessageToClientInternal is generic, which Harmony cannot patch.)
/// </summary>
[HarmonyPatch]
internal static class Patch_NetHost_DropMessagesToAi
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetTypesFromAssembly(typeof(NetHost).Assembly)
            .Where(t => !t.IsAbstract && typeof(NetHost).IsAssignableFrom(t))
            .Select(t => AccessTools.DeclaredMethod(t, "SendMessageToClient"))
            .Where(m => m != null)!;

    private static bool Prefix(ulong peerId) => !AiPeer.IsAi(peerId);
}
