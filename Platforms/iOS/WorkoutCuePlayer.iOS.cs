using System;
using System.Collections.Generic;
using AVFoundation;
using CoreFoundation;
using Diarion.Services.Workouts;
using Foundation;

namespace Diarion.Services;

/// <summary>
/// iOS's part of the cue player: one prepared <see cref="AVAudioPlayer"/> per signal, players made
/// on the spot for the lines of the voice, and an audio session that mixes with whatever is
/// playing and ducks it only while a line is said (spec 22, R6). The category is playback: a
/// workout is followed by ear, with the phone lying on the floor.
///
/// All of it runs on one queue of its own, never on the main thread. Changing the audio session
/// waits for the system's audio server, and the main thread is the one the figure is drawn
/// through: with the session changed there around every phrase, the figure stood still for a
/// moment each time the voice spoke.
/// </summary>
public sealed partial class WorkoutCuePlayer
{
    /// <summary>A breath between asking for a line and its first sound, so both players start on time.</summary>
    private const double Lead = 0.03;

    /// <summary>
    /// How long after the last word the other sound stays lowered: long enough for "three, two,
    /// one" to be one lowering of the music and not three.
    /// </summary>
    private const double Tail = 0.6;

    private static readonly DispatchQueue Audio = new("org.diarion.workout-cues");

    // Touched on the queue only.
    private readonly Dictionary<WorkoutSignal, AVAudioPlayer> _players = new();
    private readonly List<AVAudioPlayer> _voice = new();
    private int _phrase;
    private bool _sessionSet;

    partial void LoadSignal(WorkoutSignal signal, string path) => OnQueue("load", () =>
    {
        if (!_sessionSet)
        {
            Configure(duck: false);
            _sessionSet = true;
        }

        var player = AVAudioPlayer.FromUrl(NSUrl.FromFilename(path), out _);
        if (player is null) return;

        player.PrepareToPlay();
        _players[signal] = player;
    });

    partial void PlaySignal(WorkoutSignal signal) => OnQueue("play", () =>
    {
        if (!_players.TryGetValue(signal, out var player)) return;

        player.CurrentTime = 0;
        player.Play();
    });

    partial void SayFiles(IReadOnlyList<string> files) => OnQueue("say", () =>
    {
        StopVoice();
        var phrase = ++_phrase;
        Configure(duck: true);

        // Each file starts where the one before it ends, on the clock of the audio device.
        double start = 0, length = 0;
        foreach (var file in files)
        {
            var player = AVAudioPlayer.FromUrl(NSUrl.FromFilename(file), out _);
            if (player is null) continue;

            player.PrepareToPlay();
            if (_voice.Count == 0) start = player.DeviceCurrentTime + Lead;
            player.PlayAtTime(start + length);
            length += player.Duration;
            _voice.Add(player);
        }

        var over = new DispatchTime(DispatchTime.Now, TimeSpan.FromSeconds(Lead + length + Tail));
        Audio.DispatchAfter(over, () => Guarded("restore", () =>
        {
            // Something else was said since, and has an end of its own.
            if (phrase != _phrase) return;

            StopVoice();
            Restore();
        }));
    });

    partial void StopSaying() => OnQueue("interrupt", () =>
    {
        if (_voice.Count == 0) return;

        _phrase++;
        StopVoice();
        Restore();
    });

    partial void ReleaseSounds() => OnQueue("release", () =>
    {
        _phrase++;
        StopVoice();

        foreach (var player in _players.Values)
        {
            player.Stop();
            player.Dispose();
        }

        _players.Clear();
        _sessionSet = false;
        AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out _);
    });

    private static void OnQueue(string what, Action work) => Audio.DispatchAsync(() => Guarded(what, work));

    private void StopVoice()
    {
        foreach (var player in _voice)
        {
            player.Stop();
            player.Dispose();
        }

        _voice.Clear();
    }

    /// <summary>
    /// Leaving the session is what tells the other players to come back up; a signal that is
    /// still sounding keeps the session, and then the plain setting has to do.
    /// </summary>
    private static void Restore()
    {
        AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out _);
        Configure(duck: false);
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
