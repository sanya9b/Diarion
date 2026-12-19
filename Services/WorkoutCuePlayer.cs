using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Diarion.Services.Workouts;
using Microsoft.Maui.Storage;

namespace Diarion.Services;

/// <summary>
/// The voice and the signals of a session (spec 22, R6, D4). Both are small sounds that ship with
/// the app: the voice is recorded ahead, one file per line and language
/// (<c>tools/workouts/gen_voice.py</c>), because the device's own synthesizer put the stresses of
/// Ukrainian words in the wrong places; the signals are four sounds of the project's own making
/// (<c>tools/workouts/gen_signals.py</c>). Whatever the person is listening to is never stopped:
/// it is lowered while a line is said and comes back after it.
///
/// Everything here is called on the UI thread and returns at once: the platform's part does its
/// work with the sound away from that thread, which also draws the figure. Nothing here may end a
/// workout: a sound that fails is a sound that was not heard.
/// </summary>
public sealed partial class WorkoutCuePlayer : IWorkoutCuePlayer
{
    private const string Folder = "workout";
    private const string VoiceFolder = "voice";
    private const string VoiceExtension = ".m4a";

    private static readonly (WorkoutSignal Signal, string File)[] Sounds =
    [
        (WorkoutSignal.ExerciseStart, "signal-start.wav"),
        (WorkoutSignal.EndingSoon, "signal-ending.wav"),
        (WorkoutSignal.Rest, "signal-rest.wav"),
        (WorkoutSignal.Finish, "signal-finish.wav")
    ];

    /// <summary>Long enough for the last line and the last signal to end before their players are let go.</summary>
    private static readonly TimeSpan ReleaseDelay = TimeSpan.FromSeconds(4);

    /// <summary>The recorded lines that are ready to be said, by language and line: where each was unpacked to.</summary>
    private readonly Dictionary<(string Language, string Line), string> _lines = new();
    private int _generation;
    private bool _prepared;

    public async Task PrepareAsync(IReadOnlyCollection<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        // A new session takes the sounds over from a release that is still waiting to happen.
        _generation++;

        try
        {
            if (!_prepared)
            {
                foreach (var (signal, file) in Sounds)
                {
                    var path = await UnpackAsync(file);
                    LoadSignal(signal, path);
                }

                _prepared = true;
            }
        }
        catch (Exception ex)
        {
            Report("prepare", ex);
        }

        var language = WorkoutCueScript.VoiceLanguage;
        foreach (var line in lines)
        {
            if (_lines.ContainsKey((language, line))) continue;

            try
            {
                _lines[(language, line)] = await UnpackAsync(VoiceFolder + "/" + language + "/" + line + VoiceExtension);
            }
            catch (Exception ex)
            {
                // A line without a recording is a line that is not said; the rest of them still are.
                Report("line " + line, ex);
            }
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

    public void Say(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var language = WorkoutCueScript.VoiceLanguage;
        var files = new List<string>(lines.Count);
        foreach (var line in lines)
        {
            if (_lines.TryGetValue((language, line), out var file)) files.Add(file);
        }

        if (files.Count == 0) return;

        Guarded("say", () => SayFiles(files));
    }

    public void Interrupt() => Guarded("interrupt", () => StopSaying());

    public void Release()
    {
        var generation = _generation;
        _ = ReleaseLaterAsync(generation);
    }

    private async Task ReleaseLaterAsync(int generation)
    {
        await Task.Delay(ReleaseDelay);

        if (generation != _generation || !_prepared) return;

        _prepared = false;
        Guarded("release", () => ReleaseSounds());
    }

    /// <summary>
    /// Copies a sound out of the app package into the cache, so every platform's player can be
    /// handed a plain file. The files are small and written again in each run of the app: an
    /// update may have changed them.
    /// </summary>
    private static async Task<string> UnpackAsync(string file)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, "workout-sounds", file.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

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

    // The platform's part. A platform that implements none of these is silent, which is what the
    // Windows build, a stand-in for checking screens, gets.

    /// <summary>Loads one signal from a file so that playing it later is immediate.</summary>
    partial void LoadSignal(WorkoutSignal signal, string path);

    partial void PlaySignal(WorkoutSignal signal);

    /// <summary>
    /// Says the recorded files one after another, in place of whatever is still being said; asks
    /// whatever else is playing to go quieter meanwhile and gives it its loudness back after the
    /// last of them.
    /// </summary>
    partial void SayFiles(IReadOnlyList<string> files);

    /// <summary>Cuts off what is being said and gives the other sound its loudness back.</summary>
    partial void StopSaying();

    partial void ReleaseSounds();
}
