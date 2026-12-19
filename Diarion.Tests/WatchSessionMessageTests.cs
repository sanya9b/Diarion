using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The record of a session as the Apple Watch app sends it (spec 22, R15). The examples in
/// <c>Fixtures/watch-messages</c> are shared: the watch's tests (DiarionWatchCore, run on macOS)
/// hold the watch to writing exactly them, and these hold the phone to reading them. A change of
/// the message on one side alone fails on the other.
/// </summary>
public class WatchSessionMessageTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "watch-messages");

    private static string Example(string file) => File.ReadAllText(Path.Combine(Folder, file));

    /// <summary>The measured example with something about it changed.</summary>
    private static string Changed(Action<JsonObject> change)
    {
        var message = JsonNode.Parse(Example("session-v1.json"))!.AsObject();
        change(message);
        return message.ToJsonString();
    }

    [Fact]
    public void Examples_AreInTheTestOutput()
    {
        Directory.GetFiles(Folder, "*.json").Select(Path.GetFileName)
            .Should().BeEquivalentTo(
                "session-v1.json", "session-v1-bare.json", "session-v1-plan.json", "session-v1-custom.json",
                "state-v1.json", "state-v1-full.json",
                // A session the phone leads (R17): WatchLiveMessageTests.
                "live-v1.json", "live-v1-ended.json", "vitals-v1.json");
    }

    [Fact]
    public void Read_TheMeasuredExample_IsTheSessionAsTheWatchKnewIt()
    {
        var record = WatchSessionMessage.Read(Example("session-v1.json"));

        record.Should().NotBeNull();
        record!.Id.Should().Be(Guid.Parse("6f1c2b9e-4d3a-4e7b-9c21-5a8d0e3f7b14"));
        record.Source.Should().Be(WorkoutSource.Watch);
        record.WorkoutId.Should().Be("classic-circuit");
        record.Level.Should().Be(WorkoutLevel.Intermediate);
        record.StartedAt.Should().Be(new DateTime(2026, 12, 9, 22, 30, 0, DateTimeKind.Utc));
        record.StartedAt.Kind.Should().Be(DateTimeKind.Utc);
        record.EndedAt.Should().Be(new DateTime(2026, 12, 9, 22, 38, 25, DateTimeKind.Utc));
        record.EndedAt.Kind.Should().Be(DateTimeKind.Utc);
        record.PlannedSeconds.Should().Be(470);
        record.ActiveSeconds.Should().Be(455);
        record.ExercisesPlanned.Should().Be(12);
        record.ExercisesDone.Should().Be(11);
        record.Outcome.Should().Be(WorkoutOutcome.Completed);
        record.Rating.Should().Be(WorkoutRating.None);
        record.AverageHeartRate.Should().Be(121);
        record.ActiveCalories.Should().Be(54.3);
        record.CustomWorkoutId.Should().BeNull();
        record.PlanRunId.Should().BeNull();
        record.Counts.Should().BeTrue();
    }

    [Fact]
    public void Read_TheDayIsTheOneOnTheWrist_NotTheOneTheInstantFallsOnElsewhere()
    {
        // Half past ten in the evening by UTC is already the tenth in Kyiv, where the watch was;
        // the phone that reads the message may stand anywhere.
        WatchSessionMessage.Read(Example("session-v1.json"))!.Date.Should().Be(new DateTime(2026, 12, 10));
        WatchSessionMessage.Read(Example("session-v1-bare.json"))!.Date.Should().Be(new DateTime(2026, 12, 9));
    }

    [Fact]
    public void Read_TheBareExample_HasNoMeasurements()
    {
        var record = WatchSessionMessage.Read(Example("session-v1-bare.json"));

        record.Should().NotBeNull();
        record!.Id.Should().Be(Guid.Parse("0b7a51d2-93c4-4f0e-8a6d-2e19c7f4b350"));
        record.WorkoutId.Should().Be("core");
        record.Level.Should().Be(WorkoutLevel.Beginner);
        record.Outcome.Should().Be(WorkoutOutcome.EndedEarly);
        record.ExercisesDone.Should().Be(5);
        record.ExercisesPlanned.Should().Be(10);
        record.ActiveSeconds.Should().Be(232);
        record.AverageHeartRate.Should().BeNull();
        record.ActiveCalories.Should().BeNull();
    }

    [Fact]
    public void Read_ASessionDoneAsADayOfThePlan_NamesTheRunAndTheDay()
    {
        var record = WatchSessionMessage.Read(Example("session-v1-plan.json"));

        record.Should().NotBeNull();
        record!.PlanRunId.Should().Be(Guid.Parse("5b1e7c94-2f6a-4d08-b3c1-9a7e0d2f4c66"));
        record.PlanDayIndex.Should().Be(4);
        record.WorkoutId.Should().Be("core");
        record.Date.Should().Be(new DateTime(2026, 12, 11));
        record.CustomWorkoutId.Should().BeNull();
        record.WorkoutName.Should().BeNull();
    }

    [Fact]
    public void Read_ARunWithoutADay_OrADayWithoutARun_NamesNoPlan()
    {
        var noDay = WatchSessionMessage.Read(Changed(message => message["planRunId"] = Guid.NewGuid().ToString()));
        var noRun = WatchSessionMessage.Read(Changed(message => message["planDayIndex"] = 2));
        var badDay = WatchSessionMessage.Read(Changed(message =>
        {
            message["planRunId"] = Guid.NewGuid().ToString();
            message["planDayIndex"] = -1;
        }));

        foreach (var record in new[] { noDay, noRun, badDay })
        {
            record.Should().NotBeNull("the session itself is still a session");
            record!.PlanRunId.Should().BeNull();
            record.PlanDayIndex.Should().BeNull();
        }
    }

    [Fact]
    public void Read_ASessionOfABuiltWorkout_KeepsTheNameItHadOnTheDay()
    {
        var record = WatchSessionMessage.Read(Example("session-v1-custom.json"));

        record.Should().NotBeNull();
        record!.CustomWorkoutId.Should().Be(Guid.Parse("3d5f9a10-7c2e-4b61-9e0a-4f1b8c2d6e73"));
        record.WorkoutName.Should().Be("Ранкове");
        record.WorkoutId.Should().Be("custom-3d5f9a107c2e4b619e0a4f1b8c2d6e73");
        record.IsCustom.Should().BeTrue();
        WorkoutText.SessionName(record).Should().Be("Ранкове");
    }

    [Fact]
    public void Read_ABuiltWorkoutWithoutAName_IsNotOneOfTheBuilder()
    {
        var record = WatchSessionMessage.Read(Changed(message =>
        {
            message["customWorkoutId"] = Guid.NewGuid().ToString();
            message["workoutName"] = "   ";
        }));

        record.Should().NotBeNull();
        record!.CustomWorkoutId.Should().BeNull();
        record.WorkoutName.Should().BeNull();
    }

    [Fact]
    public void Read_PassesOverKeysItDoesNotKnow()
    {
        var record = WatchSessionMessage.Read(Changed(message =>
        {
            message["planDayIndex"] = 3;
            message["pose"] = new JsonObject { ["frame"] = 12 };
        }));

        record.Should().NotBeNull();
        record!.ExercisesDone.Should().Be(11);
    }

    [Fact]
    public void Read_LeavesOutAMeasurementThatMakesNoSense_AndKeepsTheSession()
    {
        var record = WatchSessionMessage.Read(Changed(message =>
        {
            message["averageHeartRate"] = 400;
            message["activeCalories"] = -3;
        }));

        record.Should().NotBeNull();
        record!.AverageHeartRate.Should().BeNull();
        record.ActiveCalories.Should().BeNull();

        WatchSessionMessage.Read(Changed(message => message["averageHeartRate"] = "fast"))!
            .AverageHeartRate.Should().BeNull();
        WatchSessionMessage.Read(Changed(message => message["averageHeartRate"] = 120.6))!
            .AverageHeartRate.Should().Be(121);
    }

    [Fact]
    public void Read_RefusesWhatASessionCannotBe()
    {
        var broken = new Dictionary<string, Action<JsonObject>>
        {
            ["another kind of message"] = message => message["kind"] = "settings",
            ["a version this reader does not know"] = message => message["version"] = 2,
            ["no id"] = message => message.Remove("id"),
            ["an id that is not one"] = message => message["id"] = "abc",
            ["an empty id"] = message => message["id"] = Guid.Empty.ToString(),
            ["no workout"] = message => message["workoutId"] = string.Empty,
            ["a level by its number"] = message => message["level"] = "1",
            ["a level nobody has"] = message => message["level"] = "Expert",
            ["an outcome nobody has"] = message => message["outcome"] = "Won",
            ["an end before the start"] = message => message["endedAt"] = 1796855399000,
            ["a start before 1970"] = message => message["startedAt"] = -5,
            ["a start written as text"] = message => message["startedAt"] = "1796855400000",
            ["a day far from the start"] = message => message["localDate"] = "2026-12-12",
            ["a day in another shape"] = message => message["localDate"] = "10.12.2026",
            ["no day"] = message => message.Remove("localDate"),
            ["more done than planned"] = message => message["exercisesDone"] = 13,
            ["nothing planned"] = message =>
            {
                message["exercisesPlanned"] = 0;
                message["exercisesDone"] = 0;
            },
            ["a negative time"] = message => message["activeSeconds"] = -1,
            ["seconds with a fraction"] = message => message["plannedSeconds"] = 470.5
        };

        foreach (var (what, change) in broken)
        {
            WatchSessionMessage.Read(Changed(change)).Should().BeNull(what);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"workout-session\"")]
    [InlineData("{")]
    [InlineData("not json at all")]
    public void Read_RefusesWhatIsNoMessage(string? text)
    {
        WatchSessionMessage.Read(text).Should().BeNull();
    }

    [Fact]
    public void EnvelopeKey_IsTheOneTheWatchWrapsItsTextIn()
    {
        var watchSide = File.ReadAllText(Path.Combine(
            FindRoot(), "native", "watch-app", "DiarionWatchCore", "Sources", "DiarionWatchCore", "WatchOutbox.swift"));

        watchSide.Should().Contain($"messageKey = \"{WatchSessionMessage.EnvelopeKey}\"");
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
