using Godot;
using Manosaba.Characters.Common.Commands;
using Manosaba.Config;
using manosaba.Characters.SakurabaEma.Cards;
using manosaba.Characters.SakurabaEma.Powers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.TestSupport;

namespace manosaba.Characters.SakurabaEma.Combat;

/// <summary>Explicitly invoked by the source card, never by the shared evidence mechanic.</summary>
public static class EmaTrialPresentation
{
    public sealed record Cue(string CardName, string VoiceSource, RefuteCutInVariant? CutIn = null,
        int RequiredProgress = 10, string? Bgm = null)
    {
        public string VoicePath => $"res://Manosaba/audio/SFX/ema/{CardName}.ogg";
    }

    private static bool _cutInPlayedThisRun;
    private static bool _accUhEartsPlayedThisRun;
    private static bool _darimePlayedThisRun;

    public static void ResetForNewRun()
    {
        _cutInPlayedThisRun = false;
        _accUhEartsPlayedThisRun = false;
        _darimePlayedThisRun = false;
    }

    public static Cue? GetCue(CardModel card) => card switch
    {
        PresentEvidence => new("present_evidence", "CommonTrial_Ema05119.ogg", RefuteCutInVariant.Ema2),
        Rebuttal => new("rebuttal", "CommonTrial_Ema05117.ogg", RefuteCutInVariant.Ema2),
        Agreement => new("agreement", "CommonTrial_Ema05121.ogg", RefuteCutInVariant.Ema2),
        Sophistry => new("sophistry", "CommonTrial_Ema06197.ogg", RefuteCutInVariant.Ema1),
        Question => new("question", "CommonTrial_Ema05123.ogg"),
        ExhaustiveMethod => new("exhaustive_method", "CommonTrial_Ema06196.ogg", RefuteCutInVariant.Ema2),
        Statement => new("statement", "CommonTrial_Ema05124.ogg"),
        AccUhEartsIndictment => new("acc_uh_earts_indictment", "CommonTrial_Ema06192.ogg", RefuteCutInVariant.Ema3,
            Bgm: "event:/Manosaba/audio/bgm/AccUhEarts (-告-).mp3"),
        AccUhEartsRevelation => new("acc_uh_earts_revelation", "CommonTrial_Ema06195.ogg", RefuteCutInVariant.Ema3,
            Bgm: "event:/Manosaba/audio/bgm/AccUhEarts (-発-).mp3"),
        DArime => new("d_arime", "CommonTrial_Ema06197.ogg", RefuteCutInVariant.Ema3, 20,
            "event:/Manosaba/audio/bgm/DArime.mp3"),
        _ => null
    };

    public static bool IsEligible(CardModel card, Cue cue) =>
        card.Owner?.Character is SakurabaEma
        && (cue.CutIn == null || (EmaTrialCard.Progress(card) >= cue.RequiredProgress
            && !card.Owner.Creature.HasPower<SpecialMagicPower>()));

    private static bool ClaimPlayback(ManosabaFxPlayMode mode, ref bool playedThisRun)
    {
        if (mode == ManosabaFxPlayMode.Never || (mode == ManosabaFxPlayMode.OncePerRun && playedThisRun))
            return false;

        playedThisRun = true;
        return true;
    }

    public static async Task Play(CardModel card)
    {
        Cue? cue = GetCue(card);
        if (!TestMode.IsOff || cue == null || !IsEligible(card, cue)
            || NCombatRoom.Instance is not { } room || !room.IsInsideTree())
            return;

        if (cue.Bgm is { } bgm)
        {
            bool playBgm = card is AccUhEartsBase
                ? ClaimPlayback(ManosabaConfig.AccUhEartsBgmFrequency, ref _accUhEartsPlayedThisRun)
                : ClaimPlayback(ManosabaConfig.DarimeBgmFrequency, ref _darimePlayedThisRun);
            if (playBgm)
                SfxCmd.Play(bgm, 1f);
        }

        if (cue.CutIn is { } variant
            && ClaimPlayback(ManosabaConfig.EmaWitchTrialAudioFrequency, ref _cutInPlayedThisRun))
        {
            await RefuteCutInCmd.Play(variant, cue.VoicePath);
        }
        else
        {
            var voice = new AudioStreamPlayer
            {
                Stream = ResourceLoader.Load<AudioStream>(cue.VoicePath),
                Bus = "SFX",
                VolumeLinear = ManosabaConfig.GetManosabaSfxVolume()
            };
            room.AddChild(voice);
            voice.Finished += () => voice.QueueFree();
            voice.Play();
        }
    }
}
