using System;
using System.IO;
using System.Text.Json.Nodes;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The words about a session the phone leads, as they travel to the Apple Watch and back (spec
/// 22, R17). The examples in <c>Fixtures/watch-messages</c> are shared: the watch's tests
/// (DiarionWatchCore, run on macOS) read the two <c>live</c> ones and write the <c>vitals</c> one.
/// </summary>
public class WatchLiveMessageTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "watch-messages");

    private static readonly Guid SessionId = Guid.Parse("0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30");

    // 20 December 2026, 07:30 UTC.
    private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeMilliseconds(1_797_751_800_000);

    private static WorkoutSegment Segment(
        int index, WorkoutSegmentKind kind, string exercise, int start, int seconds,
        WorkoutSessionPart part = WorkoutSessionPart.Circuit, int? switchAt = null) => new()
    {
        Index = index,
        Kind = kind,
        Part = part,
        ExerciseId = exercise,
        StartSeconds = start,
        DurationSeconds = seconds,
        SwitchSideAtSeconds = switchAt
    };

    private static WorkoutTimeline Timeline() => new()
    {
        WorkoutId = "classic-circuit",
        Level = WorkoutLevel.Beginner,
        TotalSeconds = 100,
        CircuitExercises = 2,
        Segments =
        [
            Segment(0, WorkoutSegmentKind.Prepare, "jumping-jacks", 0, 10),
            Segment(1, WorkoutSegmentKind.Work, "jumping-jacks", 10, 20),
            Segment(2, WorkoutSegmentKind.Rest, "squat", 30, 20),
            Segment(3, WorkoutSegmentKind.Work, "squat", 50, 20),
            Segment(4, WorkoutSegmentKind.Work, "plank", 70, 30, WorkoutSessionPart.Stretch, switchAt: 15)
        ]
    };

    private static void ShouldSayWhatTheExampleSays(string written, string example)
    {
        JsonNode.DeepEquals(JsonNode.Parse(written), JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, example))))
            .Should().BeTrue($"the watch is held to reading {example}, and the phone wrote: {written}");
    }

    [Fact]
    public void Write_ASessionInProgress_SaysExactlyWhatTheExampleSays()
    {
        var written = WatchLiveMessage.Write(new WatchLiveSession
        {
            Id = SessionId,
            Sequence = 3,
            Name = "Класичне коло",
            Timeline = Timeline(),
            StartedAt = Start,
            At = Start.AddSeconds(17.5),
            PositionSeconds = 17.5,
            Paused = false
        });

        ShouldSayWhatTheExampleSays(written, "live-v1.json");
        written.Should().Contain("Класичне коло", "the name goes as it is, not as escapes");
        written.Should().NotContain("\"ended\"", "a session that goes on has no ending to speak of");
    }

    [Fact]
    public void Write_ASessionThatEnded_SaysHowItEnded()
    {
        var written = WatchLiveMessage.Write(new WatchLiveSession
        {
            Id = SessionId,
            Sequence = 9,
            Name = "Класичне коло",
            Timeline = Timeline(),
            StartedAt = Start,
            At = Start.AddSeconds(95),
            PositionSeconds = 80,
            Paused = true,
            Ended = new WatchLiveEnding
            {
                At = Start.AddSeconds(95),
                Completed = true,
                EndedEarly = true,
                ActiveSeconds = 62,
                ExercisesDone = 2,
                ExercisesPlanned = 3,
                Keeps = true
            }
        });

        ShouldSayWhatTheExampleSays(written, "live-v1-ended.json");
    }

    [Fact]
    public void Write_KeepsThePositionToTheMillisecond_AndNeverBelowZero()
    {
        string Position(double seconds) => JsonNode.Parse(WatchLiveMessage.Write(new WatchLiveSession
        {
            Id = SessionId,
            Sequence = 1,
            Name = "x",
            Timeline = Timeline(),
            StartedAt = Start,
            At = Start,
            PositionSeconds = seconds,
            Paused = false
        }))!["position"]!.ToJsonString();

        Position(12.3456789).Should().Be("12.346");
        Position(-0.2).Should().Be("0");
    }

    [Theory]
    [InlineData("pause", WatchLiveCommandKind.Pause)]
    [InlineData("resume", WatchLiveCommandKind.Resume)]
    [InlineData("skip", WatchLiveCommandKind.Skip)]
    [InlineData("finish", WatchLiveCommandKind.Finish)]
    public void ATapOnTheWrist_IsReadByItsWord(string word, WatchLiveCommandKind kind)
    {
        WatchLiveCommand.Read("0B6D3F52-8C1E-4A97-B5D4-2E9F7A1C6D30", word)
            .Should().Be(new WatchLiveCommand(SessionId, kind));
    }

    [Theory]
    [InlineData("0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30", "Pause")]
    [InlineData("0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30", "stop")]
    [InlineData("0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30", null)]
    [InlineData("00000000-0000-0000-0000-000000000000", "pause")]
    [InlineData("not an id", "pause")]
    [InlineData(null, "pause")]
    public void WordsThatNameNoCommand_AreNoCommand(string? session, string? word)
    {
        WatchLiveCommand.Read(session, word).Should().BeNull();
    }

    [Fact]
    public void TheWatchsMeasurements_AreReadFromTheSharedExample()
    {
        var vitals = WatchVitalsMessage.Read(File.ReadAllText(Path.Combine(Folder, "vitals-v1.json")));

        vitals.Should().Be(new WatchSessionVitals(SessionId, 118, 47.6, Saved: true));
    }

    [Fact]
    public void Measurements_WithNothingMeasured_StillSayWhetherTheWatchWrote()
    {
        var vitals = WatchVitalsMessage.Read(
            "{\"kind\":\"session-vitals\",\"version\":1,\"id\":\"0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30\",\"saved\":false}");

        vitals.Should().Be(new WatchSessionVitals(SessionId, null, null, Saved: false));
    }

    [Fact]
    public void Measurements_NoHeartCanMake_AreTheSensorsMistake()
    {
        var vitals = WatchVitalsMessage.Read(
            "{\"kind\":\"session-vitals\",\"version\":1,\"id\":\"0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30\","
            + "\"averageHeartRate\":900,\"activeCalories\":-3,\"saved\":true}");

        vitals.Should().Be(new WatchSessionVitals(SessionId, null, null, Saved: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"kind\":\"workout-session\",\"version\":1,\"id\":\"0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30\"}")]
    [InlineData("{\"kind\":\"session-vitals\",\"version\":2,\"id\":\"0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30\"}")]
    [InlineData("{\"kind\":\"session-vitals\",\"version\":1,\"id\":\"nobody\"}")]
    [InlineData("{\"kind\":\"session-vitals\",\"version\":1}")]
    public void ATextThatIsNoSuchMessage_IsRefused(string? json)
    {
        WatchVitalsMessage.Read(json).Should().BeNull();
    }
}
