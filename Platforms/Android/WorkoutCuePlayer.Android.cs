using System.Collections.Generic;
using Android.Content;
using Android.Media;
using Diarion.Services.Workouts;

namespace Diarion.Services;

/// <summary>
/// Android's part of the cue player: a <see cref="SoundPool"/> for the signals, and a transient
/// audio focus that lets other players duck while a phrase is said (spec 22, R6).
/// </summary>
public sealed partial class WorkoutCuePlayer
{
    private readonly Dictionary<WorkoutSignal, int> _soundIds = new();
    private SoundPool? _pool;
    private AudioFocusRequestClass? _focus;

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

    partial void BeginPhrase()
    {
        if (Audio is not { } audio) return;

        _focus ??= new AudioFocusRequestClass.Builder(AudioFocus.GainTransientMayDuck)!
            .SetAudioAttributes(Attributes(AudioContentType.Speech))!
            .Build();

        if (_focus is not null) audio.RequestAudioFocus(_focus);
    }

    partial void EndPhrase()
    {
        if (_focus is not null) Audio?.AbandonAudioFocusRequest(_focus);
    }

    partial void ReleaseSignals()
    {
        _pool?.Release();
        _pool = null;
        _soundIds.Clear();
    }
}
