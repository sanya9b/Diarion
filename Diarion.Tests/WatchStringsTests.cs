using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The words of the Apple Watch app (spec 22, R1). The watch has no dictionary of its own: its
/// build (<c>native/watch-app/scripts/gen-watch-resources.py</c>) copies the strings listed in
/// <c>native/watch-app/strings-keys.txt</c>, and the name of every exercise and workout of the
/// catalogue, out of the two .resx files, and stops when one is missing. That build runs on a
/// macOS runner; these are the same demands, checked wherever the tests run, so that a string
/// renamed or dropped on the phone's side shows here first.
/// </summary>
public class WatchStringsTests
{
    private static readonly string Root = FindRoot();
    private static readonly string KeysFile = Path.Combine(Root, "native", "watch-app", "strings-keys.txt");
    private static readonly string Localization = Path.Combine(Root, "Diarion.Core", "Resources", "Localization");

    private const string English = "AppResources.resx";
    private const string Ukrainian = "AppResources.uk.resx";

    private static List<string> ListedKeys() =>
        File.ReadAllLines(KeysFile)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToList();

    /// <summary>The file as it is written, not through the resource manager: that one answers in English for a string Ukrainian lacks.</summary>
    private static Dictionary<string, string> Words(string file) =>
        XDocument.Load(Path.Combine(Localization, file)).Root!
            .Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => ((string?)data.Element("value") ?? string.Empty).Trim());

    private static List<string> Places(string text) =>
        Regex.Matches(text, @"\{\d+\}").Select(match => match.Value).Distinct().OrderBy(place => place, StringComparer.Ordinal).ToList();

    [Fact]
    public void TheList_NamesEachKeyOnce()
    {
        var keys = ListedKeys();

        keys.Should().NotBeEmpty();
        keys.Should().OnlyHaveUniqueItems();
        keys.Should().OnlyContain(key => Regex.IsMatch(key, "^[A-Za-z0-9]+$"), "a line is one key of the dictionary and nothing else");
    }

    [Theory]
    [InlineData(English)]
    [InlineData(Ukrainian)]
    public void EveryListedKey_HasItsWords(string file)
    {
        var words = Words(file);

        ListedKeys().Where(key => !words.TryGetValue(key, out var text) || text.Length == 0)
            .Should().BeEmpty("the watch app's build stops on a listed string that " + file + " does not have");
    }

    [Theory]
    [InlineData(English)]
    [InlineData(Ukrainian)]
    public void EveryExerciseAndWorkoutOfTheCatalogue_HasItsName(string file)
    {
        var words = Words(file);
        var catalog = WorkoutCatalog.LoadEmbedded();
        var keys = catalog.Exercises.Select(exercise => WorkoutText.ResourceKey(WorkoutText.ExerciseKeyPrefix, exercise.Id))
            .Concat(catalog.Workouts.Select(workout => WorkoutText.ResourceKey(WorkoutText.WorkoutKeyPrefix, workout.Id)));

        keys.Where(key => !words.TryGetValue(key, out var text) || text.Length == 0)
            .Should().BeEmpty("the watch shows every exercise and workout by its name, in " + file + " too");
    }

    [Fact]
    public void AStringWithPlaces_HasTheSamePlacesInBothLanguages()
    {
        // The watch fills {0} and {1} itself; a place one language has and the other lacks would
        // show as braces on the wrist.
        var english = Words(English);
        var ukrainian = Words(Ukrainian);

        foreach (var key in ListedKeys())
        {
            Places(ukrainian.GetValueOrDefault(key, string.Empty))
                .Should().Equal(Places(english.GetValueOrDefault(key, string.Empty)), "the places of {0}", key);
        }
    }

    [Theory]
    [InlineData("NSHealthShareUsageDescription", "HealthShareUsage")]
    [InlineData("NSHealthUpdateUsageDescription", "HealthUpdateUsage")]
    public void WhatTheWatchSaysItWantsFromHealth_IsTheDictionarysEnglish(string plistKey, string key)
    {
        // The Info.plist of the watch app must carry the purpose itself (the build writes both
        // languages beside it), so project.yml repeats the English string. Reworded in one place
        // only, the system's sheet would say one thing in English and another in Ukrainian.
        var project = File.ReadAllText(Path.Combine(Root, "native", "watch-app", "project.yml"));
        var english = Words(English)[key];

        english.Should().NotContain("\"", "the string goes into project.yml between double quotes");
        project.Should().Contain(plistKey + ": \"" + english + "\"");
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
