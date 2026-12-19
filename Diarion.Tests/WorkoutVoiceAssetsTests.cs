using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Diarion.Resources.Localization;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The recorded voice as the app ships it (spec 22, D4): the files of
/// <c>Resources/Raw/workout/voice</c>, read where they lie in the repository. The recordings are
/// made by a script outside CI (<c>tools/workouts/gen_voice.py</c>), so these are the checks that
/// every line the script of a session can call for has its recording in both languages, and that a
/// recording still says the words the app shows.
/// </summary>
public class WorkoutVoiceAssetsTests : IDisposable
{
    private static readonly string Root = FindRoot();
    private static readonly string Clips = Path.Combine(Root, "Resources", "Raw", "workout", "voice");
    private static readonly string LockFile = Path.Combine(Root, "tools", "workouts", "voice-lock.json");

    private readonly CultureInfo? _previous = AppResources.Culture;

    public void Dispose() => AppResources.Culture = _previous;

    /// <summary>Every line there is: the fixed ones and the name of every exercise of the catalogue.</summary>
    private static List<string> AllLines() =>
        WorkoutVoiceLine.Fixed
            .Concat(WorkoutCatalog.LoadEmbedded().Exercises.Select(exercise => WorkoutVoiceLine.Exercise(exercise.Id)))
            .ToList();

    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void EveryLine_HasItsRecording(string language)
    {
        var missing = AllLines()
            .Where(line => !IsRecording(Path.Combine(Clips, language, line + ".m4a")))
            .ToList();

        missing.Should().BeEmpty("a line without a recording is a line the voice leaves out; record it with tools/workouts/gen_voice.py");
    }

    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void NoRecording_IsLeftOverFromALineThatIsGone(string language)
    {
        var wanted = AllLines().ToHashSet();

        Directory.GetFiles(Path.Combine(Clips, language))
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => !wanted.Contains(name!))
            .Should().BeEmpty("the app carries every file of the folder to every phone");
    }

    /// <summary>
    /// A name changed in the resources and not recorded again would be shown one way and said
    /// another. The lock file holds the words each recording was made from.
    /// </summary>
    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void EveryRecording_SaysTheWordsTheAppShows(string language)
    {
        AppResources.Culture = new CultureInfo(language);
        using var document = JsonDocument.Parse(File.ReadAllText(LockFile));
        var recorded = document.RootElement.GetProperty(language);

        var differing = new List<string>();
        foreach (var line in AllLines())
        {
            var words = recorded.TryGetProperty(line, out var entry) ? entry.GetProperty("words").GetString() : null;
            if (words != WorkoutCueScript.Words(line)) differing.Add($"{line}: recorded '{words}', shown '{WorkoutCueScript.Words(line)}'");
        }

        differing.Should().BeEmpty("record the changed lines again with tools/workouts/gen_voice.py");
    }

    /// <summary>
    /// "Three, two, one" fall a second apart, and each is cut off by the next: a count that runs
    /// longer than its second is never heard to the end.
    /// </summary>
    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void TheCount_FitsInsideItsSecond(string language)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(LockFile));
        var recorded = document.RootElement.GetProperty(language);

        foreach (var line in new[] { WorkoutVoiceLine.Three, WorkoutVoiceLine.Two, WorkoutVoiceLine.One })
        {
            recorded.GetProperty(line).GetProperty("seconds").GetDouble().Should().BeLessThan(0.95, line);
        }
    }

    /// <summary>
    /// A lead-in and the name after it are two recordings played in that order, so the sentence the
    /// app shows has to end with the name in every language.
    /// </summary>
    [Theory]
    [InlineData("uk")]
    [InlineData("en")]
    public void ALeadIn_ComesBeforeTheNameOfTheExercise(string language)
    {
        AppResources.Culture = new CultureInfo(language);

        AppResources.WorkoutCueGetReady.TrimEnd().Should().EndWith("{0}");
        AppResources.WorkoutCueRestNext.TrimEnd().Should().EndWith("{0}");
        WorkoutCueScript.Words(WorkoutVoiceLine.GetReady).Should().NotBeEmpty().And.NotContain("{");
        WorkoutCueScript.Words(WorkoutVoiceLine.RestNext).Should().NotBeEmpty().And.NotContain("{");
    }

    /// <summary>An MPEG-4 file with something in it: the fourth to eighth bytes of one say "ftyp".</summary>
    private static bool IsRecording(string path)
    {
        if (!File.Exists(path)) return false;

        var bytes = File.ReadAllBytes(path);
        return bytes.Length > 1500 && bytes[4] == 'f' && bytes[5] == 't' && bytes[6] == 'y' && bytes[7] == 'p';
    }

    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Diarion.csproj"))) return folder.FullName;
        }

        throw new DirectoryNotFoundException("The repository root (the folder of Diarion.csproj) was not found above the test binaries.");
    }
}
