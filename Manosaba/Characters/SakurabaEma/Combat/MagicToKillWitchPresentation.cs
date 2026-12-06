using Godot;
using Manosaba.Characters.Common.Powers;
using Manosaba.Compatibility;
using Manosaba.Config;
using manosaba.Characters.SakurabaEma.Cards;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace manosaba.Characters.SakurabaEma.Combat;

public static class MagicToKillWitchPresentation
{
    public const string ScenePath = "res://Manosaba/scenes/vfx/magic_to_kill_witch/magic_to_kill_witch.tscn";
    public const string BgmEvent = "event:/Manosaba/audio/bgm/EmA (-狂-).mp3";
    private static bool _effectPlayedThisRun;

    public static void ResetForNewRun() => _effectPlayedThisRun = false;

    public static bool IsEligible(CardModel card) => card is MagicToKillTheWitch
        && card.Owner?.Character is SakurabaEma
        && card.Owner.Creature.GetPowerAmount<MajokaPower>() >= card.DynamicVars["MajokaThreshold"].IntValue;

    private static bool ClaimPlayback(ManosabaFxPlayMode mode)
    {
        if (mode == ManosabaFxPlayMode.Never || (mode == ManosabaFxPlayMode.OncePerRun && _effectPlayedThisRun))
            return false;

        _effectPlayedThisRun = true;
        return true;
    }

    public static async Task Play(CardModel card)
    {
        if (!TestMode.IsOff || !IsEligible(card)
            || NCombatRoom.Instance is not { } room || !room.IsInsideTree())
            return;

        PackedScene? scene = ResourceLoader.Load<PackedScene>(ScenePath);
        if (scene == null)
        {
            GD.PushWarning("[Manosaba] Magic to Kill the Witch scene is missing. Re-export Manosaba.pck.");
            return;
        }
        if (!ClaimPlayback(ManosabaConfig.MagicToKillWitchEffectFrequency))
            return;

        var effect = scene.Instantiate<CanvasLayer>();
        // Both start in the same action before any awaited delay. The router owns
        // music until combat ends; the room owns and cleans up the visual overlay.
        SfxCmd.Play(BgmEvent, 1f);
        room.AddChild(effect);
        ulong started = Time.GetTicksMsec();
        try
        {
            while (GodotObject.IsInstanceValid(effect) && effect.IsInsideTree()
                && GodotObject.IsInstanceValid(room) && room.IsInsideTree()
                && Time.GetTicksMsec() - started < 14000)
            {
                if (!await GameApiCompat.TryWaitForVisual(0.05f))
                    break;
            }
        }
        finally
        {
            if (GodotObject.IsInstanceValid(effect) && !effect.IsQueuedForDeletion())
                effect.QueueFree();
        }
    }
}
