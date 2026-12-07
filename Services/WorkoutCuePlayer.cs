using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Diarion.Services.Workouts;
using Microsoft.Maui.Storage;

namespace Diarion.Services;

/// <summary>
/// The voice and the signals of a session (spec 22, R6, D4). The voice is the device's own, through
/// <see cref="ISpeechService"/>; the signals are four small sounds of the project's own making
/// (<c>tools/workouts/gen_signals.py</c>), played by the platform's short-sound player. Whatever
/// the person is listening to is never stopped: it is lowered while a phrase is said and comes
/// back after it. Everything here is called on the UI thread, and nothing here may end a workout:
/// a sound that fails is a sound that was not heard.
/// </summary>
public sealed partial class WorkoutCuePlayer : IWorkoutCuePlayer
{
    private const string Folder = "workout";

    private static readonly (WorkoutSignal Signal, string File)[] Sounds =
    [
        (WorkoutSignal.ExerciseStart, "signal-start.wav"),
        (WorkoutSignal.EndingSoon, "signal-ending.wav"),
        (WorkoutSignal.Rest, "signal-rest.wav"),
        (WorkoutSignal.Finish, "signal-finish.wav")
    ];

    /// <summary>Long enough for the last signal to ring out before its player is let go.</summary>
    private static readonly TimeSpan ReleaseDelay = TimeSpan.FromSeconds(2);

    private readonly ISpeechService _speech;
    private CancellationTokenSource? _speaking;
    private int _phrasesInFlight;
    private int _generation;
    private bool _prepared;

    public WorkoutCuePlayer(ISpeechService speech) => _speech = speech;

    public async Task PrepareAsync()
    {
        // A new session takes the sounds over from a release that is still waiting to happen.
        _generation++;
        if (_prepared) return;

        try
        {
            foreach (var (signal, file) in Sounds)
            {
                var path = await UnpackAsync(file);
                LoadSignal(signal, path);
            }

            _prepared = true;
        }
        catch (Exception ex)
        {
            Report("prepare", ex);
        }
    }

    public void Play(WorkoutSignal signal)
    {
        try
        {
            PlaySignal(signal);
        }
        catch (Exception ex)
        {
            Report("play", ex);
        }
    }

    public void Say(string phrase)
    {
        if (string.IsNullOrWhiteSpace(phrase)) return;

        // The session keeps time: a phrase that is still being said when the next one falls due
        // gives way to it, or "three, two, one" would trail behind the clock.
        _speaking?.Cancel();
        var utterance = _speaking = new CancellationTokenSource();
        _ = SpeakAsync(phrase, utterance);
    }

    public void Interrupt() => _speaking?.Cancel();

    public void Release()
    {
        var generation = _generation;
        _ = ReleaseLaterAsync(generation);
    }

    private async Task SpeakAsync(string phrase, CancellationTokenSource utterance)
    {
        if (_phrasesInFlight++ == 0) Guarded("lower", () => BeginPhrase());
        try
        {
            await _speech.SpeakAsync(phrase, utterance.Token);
        }
        catch (OperationCanceledException)
        {
            // Gave way to the next phrase, or to a pause.
        }
        catch (Exception ex)
        {
            Report("say", ex);
        }
        finally
        {
            if (ReferenceEquals(_speaking, utterance)) _speaking = null;
            utterance.Dispose();
            if (--_phrasesInFlight == 0) Guarded("restore", () => EndPhrase());
        }
    }

    private async Task ReleaseLaterAsync(int generation)
    {
        await Task.Delay(ReleaseDelay);
        while (_phrasesInFlight > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }

        if (generation != _generation || !_prepared) return;

        _prepared = false;
        Guarded("release", () => ReleaseSignals());
    }

    /// <summary>
    /// Copies a sound out of the app package into the cache, so every platform's player can be
    /// handed a plain file. The files are small and written again each time: an update of the app
    /// may have changed them.
    /// </summary>
    private static async Task<string> UnpackAsync(string file)
    {
        var folder = Path.Combine(FileSystem.CacheDirectory, "workout-signals");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file);

        await using var source = await FileSystem.OpenAppPackageFileAsync(Folder + "/" + file);
        await using var target = File.Create(path);
        await source.CopyToAsync(target);
        return path;
    }

    private static void Guarded(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Report(what, ex);
        }
    }

    private static void Report(string what, Exception ex) =>
        System.Diagnostics.Debug.WriteLine($"Workout cue player, {what}: {ex.Message}");

    // The platform's part. A platform that implements none of these has a voice and no signals,
    // which is what the Windows build, a stand-in for checking screens, gets.

    /// <summary>Loads one signal from a file so that playing it later is immediate.</summary>
    partial void LoadSignal(WorkoutSignal signal, string path);

    partial void PlaySignal(WorkoutSignal signal);

    /// <summary>A phrase is about to be said: asks whatever else is playing to go quieter.</summary>
    partial void BeginPhrase();

    /// <summary>The phrase is over: gives the other sound its loudness back.</summary>
    partial void EndPhrase();

    partial void ReleaseSignals();
}
