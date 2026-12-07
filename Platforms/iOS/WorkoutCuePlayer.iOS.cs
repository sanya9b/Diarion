using System.Collections.Generic;
using AVFoundation;
using Diarion.Services.Workouts;
using Foundation;

namespace Diarion.Services;

/// <summary>
/// iOS's part of the cue player: one prepared <see cref="AVAudioPlayer"/> per signal, and an audio
/// session that mixes with whatever is playing and ducks it only while a phrase is said (spec 22,
/// R6). The synthesizer speaks through the app's session, so the same setting covers the voice.
/// The category is playback: a workout is followed by ear, with the phone lying on the floor.
/// </summary>
public sealed partial class WorkoutCuePlayer
{
    private readonly Dictionary<WorkoutSignal, AVAudioPlayer> _players = new();

    partial void LoadSignal(WorkoutSignal signal, string path)
    {
        Configure(duck: false);

        var player = AVAudioPlayer.FromUrl(NSUrl.FromFilename(path), out _);
        if (player is null) return;

        player.PrepareToPlay();
        _players[signal] = player;
    }

    partial void PlaySignal(WorkoutSignal signal)
    {
        if (!_players.TryGetValue(signal, out var player)) return;

        player.CurrentTime = 0;
        player.Play();
    }

    partial void BeginPhrase() => Configure(duck: true);

    partial void EndPhrase()
    {
        // Leaving the session is what tells the other players to come back up; a signal that is
        // still sounding keeps the session, and then the plain setting below has to do.
        AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out _);
        Configure(duck: false);
    }

    partial void ReleaseSignals()
    {
        foreach (var player in _players.Values)
        {
            player.Stop();
            player.Dispose();
        }

        _players.Clear();
        AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out _);
    }

    private static void Configure(bool duck)
    {
        var options = AVAudioSessionCategoryOptions.MixWithOthers;
        if (duck) options |= AVAudioSessionCategoryOptions.DuckOthers;

        var session = AVAudioSession.SharedInstance();
        session.SetCategory(AVAudioSessionCategory.Playback, options, out _);
        session.SetActive(true, out _);
    }
}
