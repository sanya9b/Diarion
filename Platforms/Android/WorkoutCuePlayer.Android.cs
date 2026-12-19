using System;
using System.Collections.Generic;
using Android.Content;
using Android.Media;
using Android.OS;
using Diarion.Services.Workouts;

namespace Diarion.Services;

/// <summary>
/// Android's part of the cue player: a <see cref="SoundPool"/> for the signals, a chain of
/// <see cref="MediaPlayer"/>s for the lines of the voice, and a transient audio focus that lets
/// other players duck while a line is said (spec 22, R6). The voice is made ready and played on
/// a thread of its own: opening a file for playing takes long enough to be seen in the figure if
/// it is done on the thread that draws.
/// </summary>
public sealed partial class WorkoutCuePlayer
{
    /// <summary>
    /// How long after the last word the other sound stays lowered: long enough for "three, two,
    /// one" to be one lowering of the music and not three.
    /// </summary>
    private const long TailMilliseconds = 600;

    private readonly Dictionary<WorkoutSignal, int> _soundIds = new();
    private SoundPool? _pool;

    // Touched on the voice thread only.
    private readonly List<MediaPlayer> _voice = new();
    private AudioFocusRequestClass? _focus;
    private int _phrase;

    private Handler? _voiceThread;

    private static AudioAttributes Attributes(AudioContentType content) =>
        new AudioAttributes.Builder()!
            .SetUsage(AudioUsageKind.Media)!
            .SetContentType(content)!
            .Build()!;

    private static AudioManager? Audio =>
        Android.App.Application.Context.GetSystemService(Context.AudioService) as AudioManager;

    partial void LoadSignal(WorkoutSignal signal, string path)
    {
        _pool ??= new SoundPool.Builder()!
            .SetMaxStreams(2)!
            .SetAudioAttributes(Attributes(AudioContentType.Sonification))!
            .Build();

        if (_pool is null) return;
        _soundIds[signal] = _pool.Load(path, 1);
    }

    partial void PlaySignal(WorkoutSignal signal)
    {
        if (_pool is null || !_soundIds.TryGetValue(signal, out var id)) return;

        _pool.Play(id, 1f, 1f, 1, 0, 1f);
    }

    partial void SayFiles(IReadOnlyList<string> files) => OnVoiceThread("say", () =>
    {
        StopVoice();
        var phrase = ++_phrase;

        try
        {
            foreach (var file in files)
            {
                var player = new MediaPlayer();
                _voice.Add(player);
                player.SetAudioAttributes(Attributes(AudioContentType.Speech));
                player.SetDataSource(file);
                player.Prepare();
            }

            // Each file starts as the one before it ends, without a gap of the player's making.
            for (var i = 0; i + 1 < _voice.Count; i++)
            {
                _voice[i].SetNextMediaPlayer(_voice[i + 1]);
            }

            _voice[^1].Completion += (_, _) => _voiceThread?.PostDelayed(() => Guarded("restore", () =>
            {
                // Something else was said since, and has an end of its own.
                if (phrase != _phrase) return;

                StopVoice();
                LeaveFocus();
            }), TailMilliseconds);

            TakeFocus();
            _voice[0].Start();
        }
        catch
        {
            StopVoice();
            LeaveFocus();
            throw;
        }
    });

    partial void StopSaying() => OnVoiceThread("interrupt", () =>
    {
        if (_voice.Count == 0) return;

        _phrase++;
        StopVoice();
        LeaveFocus();
    });

    partial void ReleaseSounds()
    {
        _pool?.Release();
        _pool = null;
        _soundIds.Clear();

        OnVoiceThread("release", () =>
        {
            _phrase++;
            StopVoice();
            LeaveFocus();
        });
    }

    /// <summary>
    /// Runs the work on the voice's own thread, which has a message loop: a <see cref="MediaPlayer"/>
    /// reports its end on the thread that made it.
    /// </summary>
    private void OnVoiceThread(string what, Action work)
    {
        if (_voiceThread is null)
        {
            var thread = new HandlerThread("workout-voice");
            thread.Start();
            _voiceThread = new Handler(thread.Looper!);
        }

        _voiceThread.Post(() => Guarded(what, work));
    }

    private void StopVoice()
    {
        foreach (var player in _voice)
        {
            player.Release();
            player.Dispose();
        }

        _voice.Clear();
    }

    private void TakeFocus()
    {
        if (Audio is not { } audio) return;

        _focus ??= new AudioFocusRequestClass.Builder(AudioFocus.GainTransientMayDuck)!
            .SetAudioAttributes(Attributes(AudioContentType.Speech))!
            .Build();

        if (_focus is not null) audio.RequestAudioFocus(_focus);
    }

    private void LeaveFocus()
    {
        if (_focus is not null) Audio?.AbandonAudioFocusRequest(_focus);
    }
}
