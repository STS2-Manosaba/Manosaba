using Godot;
using Manosaba.Config;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace manosaba.Characters.SakurabaEma.Combat;

public static class InterrogationStartPresentation
{
    public const string ScenePath = "res://Manosaba/scenes/vfx/interrogation_start/interrogation_start.tscn";
    public const string BgmEvent = "event:/Manosaba/audio/bgm/rAwTell\u00a0Owk....mp3";
    private static bool _effectPlayedThisRun;

    public static void ResetForNewRun() => _effectPlayedThisRun = false;

    private static bool ClaimPlayback(ManosabaFxPlayMode mode)
    {
        if (mode == ManosabaFxPlayMode.Never || (mode == ManosabaFxPlayMode.OncePerRun && _effectPlayedThisRun))
            return false;

        _effectPlayedThisRun = true;
        return true;
    }

    public static async Task Play()
    {
        if (!TestMode.IsOff || NCombatRoom.Instance is not { } room || !room.IsInsideTree())
            return;

        PackedScene? scene = ResourceLoader.Load<PackedScene>(ScenePath);
        if (scene == null)
        {
            GD.PushWarning("[Manosaba] Interrogation start scene is missing. Re-export Manosaba.pck.");
            return;
        }

        if (!ClaimPlayback(ManosabaConfig.InterrogationStartMusicFrequency))
            return;

        var effect = scene.Instantiate<CanvasLayer>();
        SfxCmd.Play(BgmEvent, 1f);
        room.AddChild(effect);
        ulong started = Time.GetTicksMsec();
        try
        {
            while (GodotObject.IsInstanceValid(effect) && effect.IsInsideTree()
                && GodotObject.IsInstanceValid(room) && room.IsInsideTree()
                && Time.GetTicksMsec() - started < 6500)
                await Cmd.Wait(0.05f);
        }
        finally
        {
            if (GodotObject.IsInstanceValid(effect) && !effect.IsQueuedForDeletion())
                effect.QueueFree();
        }
    }
}
