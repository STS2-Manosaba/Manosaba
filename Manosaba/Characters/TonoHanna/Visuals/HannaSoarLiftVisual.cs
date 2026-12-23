using System.Collections.Generic;
using System.Linq;
using Godot;
using Manosaba.Patches;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace Manosaba.Characters.TonoHanna.Visuals;

/// <summary>Lifts character art when they receive Hanna's soar-like buff from a same-side source (self or ally), e.g. <see cref="Cards.FlyingBroom"/>.</summary>
/// <remarks>
/// Lowering listens to <see cref="Creature.PowerRemoved"/> instead of <c>PowerModel.AfterRemoved</c>: the game clears powers
/// at combat end without calling AfterRemoved, and a player's <see cref="Creature"/> is reused for the whole run, so a
/// missed removal would keep the art lifted in every later combat.
/// </remarks>
internal static class HannaSoarLiftVisual
{
    private const float BaseLiftPixels = 72f;
    public const float FullLiftPixels = BaseLiftPixels * 3f;
    public const float HalfLiftPixels = FullLiftPixels / 2f;
    private const float DurationSeconds = 0.28f;

    private static readonly Dictionary<Creature, LiftState> s_liftByCreature = new();
    private static readonly object s_lock = new();

    /// <summary>True once this node's height is controlled here, including while (and after) it comes back down.</summary>
    public static bool ControlsHeightOf(NCreature node)
    {
        lock (s_lock)
        {
            return s_liftByCreature.TryGetValue(node.Entity, out LiftState? state) && state.Visuals == node.Visuals;
        }
    }

    /// <param name="wait">False for powers given to several creatures in a row, so they all rise together.</param>
    public static async Task RegisterLiftAsync(Creature owner, Creature? applier, PowerModel source, float liftPixels, bool wait = true)
    {
        if (applier == null || applier.Side != owner.Side)
            return;

        NCreature? node = NCombatRoom.Instance?.GetCreatureNode(owner);
        // The power can already be gone again (death, combat end) by the time AfterApplied runs.
        if (node?.Visuals == null || !owner.Powers.Contains(source))
            return;

        lock (s_lock)
        {
            // A state from an earlier combat points at a freed node and must not carry over.
            if (!s_liftByCreature.TryGetValue(owner, out LiftState? state) || state.Visuals != node.Visuals)
            {
                state = new LiftState(node.Visuals);
                s_liftByCreature[owner] = state;
                owner.PowerRemoved -= OnPowerRemoved;
                owner.PowerRemoved += OnPowerRemoved;
                // A vanilla shake already in progress would keep forcing the height back to 0.
                Patch_NCreature_AnimShake_HannaSoarLift.StopShake(node);
            }

            state.LiftPixelsBySource[source] = liftPixels;
            MoveToCurrentLift(state, DurationSeconds, Tween.EaseType.Out);
        }

        // Do not await the tween itself: a newer lift may kill it, and then it never emits Finished.
        if (wait)
            await Cmd.Wait(DurationSeconds);
    }

    private static void OnPowerRemoved(PowerModel power)
    {
        lock (s_lock)
        {
            if (s_liftByCreature.TryGetValue(power.Owner, out LiftState? state)
                && state.LiftPixelsBySource.Remove(power))
            {
                MoveToCurrentLift(state, DurationSeconds * 0.9f, Tween.EaseType.In);
            }
        }
    }

    private static void MoveToCurrentLift(LiftState state, float duration, Tween.EaseType ease)
    {
        state.HeightTween?.Kill();
        state.HeightTween = null;

        NCreatureVisuals visuals = state.Visuals;
        if (!GodotObject.IsInstanceValid(visuals))
            return;

        // Resting height is 0: NCreature places Visuals at Vector2.Zero.
        float targetY = -state.CurrentLiftPixels;
        if (!visuals.IsInsideTree())
        {
            visuals.Position = new Vector2(visuals.Position.X, targetY);
            return;
        }

        state.HeightTween = visuals.CreateTween();
        state.HeightTween.TweenProperty(visuals, "position:y", targetY, duration)
            .SetTrans(Tween.TransitionType.Sine)
            .SetEase(ease);
    }

    private sealed class LiftState(NCreatureVisuals visuals)
    {
        public NCreatureVisuals Visuals { get; } = visuals;

        public Tween? HeightTween { get; set; }

        public Dictionary<PowerModel, float> LiftPixelsBySource { get; } = new();

        public float CurrentLiftPixels => LiftPixelsBySource.Count == 0 ? 0f : LiftPixelsBySource.Values.Max();
    }
}
