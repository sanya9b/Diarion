using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The watch is shown the session the phone leads (spec 22, R17): woken at the start, told of
/// every move with a rising number, told how it ended; and its taps reach only the session they
/// were meant for.
/// </summary>
public class WorkoutWatchMirrorTests
{
    private static readonly Guid SessionId = Guid.Parse("0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30");

    private readonly FakeTimeProvider _clock = new(new DateTime(2026, 12, 20, 7, 30, 0));
    private readonly HandLink _link = new();
    private readonly WorkoutWatchMirror _mirror;
    private readonly WorkoutSessionEngine _engine;

    public WorkoutWatchMirrorTests()
    {
        _mirror = new WorkoutWatchMirror(_link, _clock);
        _engine = new WorkoutSessionEngine(Timeline(), _clock);
    }

    private static WorkoutTimeline Timeline() => new()
    {
        WorkoutId = "classic-circuit",
        Level = WorkoutLevel.Beginner,
        TotalSeconds = 50,
        CircuitExercises = 1,
        Segments =
        [
            new WorkoutSegment
            {
                Index = 0, Kind = WorkoutSegmentKind.Prepare, Part = WorkoutSessionPart.Circuit,
                ExerciseId = "jumping-jacks", StartSeconds = 0, DurationSeconds = 10
            },
            new WorkoutSegment
            {
                Index = 1, Kind = WorkoutSegmentKind.Work, Part = WorkoutSessionPart.Circuit,
                ExerciseId = "jumping-jacks", StartSeconds = 10, DurationSeconds = 40
            }
        ]
    };

    private void Begin()
    {
        _engine.Start();
        _mirror.Begin(SessionId, "Класичне коло", _engine.Timeline, _engine.GetState());
    }

    private JsonNode Said(int index) => JsonNode.Parse(_link.Shown[index].Json)!;

    [Fact]
    public void WithNoWatch_NothingIsSaid()
    {
        _link.IsWatchThere = false;

        Begin();
        _mirror.Move(_engine.GetState());
        _engine.Finish();
        _mirror.End(_engine.Result!, keeps: true);

        _link.Shown.Should().BeEmpty();
    }

    [Fact]
    public void TheStart_WakesTheWatch_AndSaysTheWholeSession()
    {
        Begin();

        _link.Shown.Should().ContainSingle();
        _link.Shown[0].Wake.Should().BeTrue();
        var said = Said(0);
        said["kind"]!.GetValue<string>().Should().Be("live-session");
        Guid.Parse(said["id"]!.GetValue<string>()).Should().Be(SessionId);
        said["seq"]!.GetValue<int>().Should().Be(1);
        said["name"]!.GetValue<string>().Should().Be("Класичне коло");
        said["paused"]!.GetValue<bool>().Should().BeFalse();
        said["position"]!.GetValue<double>().Should().Be(0);
        said["startedAt"]!.GetValue<long>().Should().Be(_clock.GetUtcNow().ToUnixTimeMilliseconds());
        said["segments"]!.AsArray().Should().HaveCount(2);
        said["ended"].Should().BeNull();
    }

    [Fact]
    public void EveryMove_IsSaidWithAHigherNumber_AndWakesNobody()
    {
        Begin();

        _clock.Advance(TimeSpan.FromSeconds(12));
        _engine.Pause();
        _mirror.Move(_engine.GetState());
        _clock.Advance(TimeSpan.FromSeconds(30));
        _engine.Resume();
        _mirror.Move(_engine.GetState());

        _link.Shown.Should().HaveCount(3);
        _link.Shown[1].Wake.Should().BeFalse();
        _link.Shown[2].Wake.Should().BeFalse();

        Said(1)["seq"]!.GetValue<int>().Should().Be(2);
        Said(1)["paused"]!.GetValue<bool>().Should().BeTrue();
        Said(1)["position"]!.GetValue<double>().Should().Be(12);

        Said(2)["seq"]!.GetValue<int>().Should().Be(3);
        Said(2)["paused"]!.GetValue<bool>().Should().BeFalse();
        // The pause is no time of the session: it stands where it was paused.
        Said(2)["position"]!.GetValue<double>().Should().Be(12);
        Said(2)["at"]!.GetValue<long>().Should().Be(_clock.GetUtcNow().ToUnixTimeMilliseconds());
        Said(2)["startedAt"]!.GetValue<long>().Should().Be(Said(0)["startedAt"]!.GetValue<long>());
    }

    [Fact]
    public void TheEnd_SaysHowItEnded_AndAfterItNothingMoreIsSaid()
    {
        Begin();
        _clock.Advance(TimeSpan.FromSeconds(30));
        _engine.Finish();

        _mirror.End(_engine.Result!, keeps: true);
        _mirror.Move(_engine.GetState());

        _link.Shown.Should().HaveCount(2);
        var ended = Said(1)["ended"]!;
        ended["at"]!.GetValue<long>().Should().Be(_engine.Result!.EndedAt.ToUnixTimeMilliseconds());
        ended["completed"]!.GetValue<bool>().Should().BeTrue();
        ended["endedEarly"]!.GetValue<bool>().Should().BeTrue();
        ended["activeSeconds"]!.GetValue<int>().Should().Be(30);
        ended["exercisesDone"]!.GetValue<int>().Should().Be(0);
        ended["exercisesPlanned"]!.GetValue<int>().Should().Be(1);
        ended["keeps"]!.GetValue<bool>().Should().BeTrue();
        Said(1)["seq"]!.GetValue<int>().Should().Be(2);
    }

    [Fact]
    public void ATapForTheSessionBeingLed_IsPassedOn_AndOneForAnotherIsNot()
    {
        var heard = new List<WatchLiveCommandKind>();
        _mirror.Command += heard.Add;

        // Nothing is led yet.
        _link.Tap(new WatchLiveCommand(SessionId, WatchLiveCommandKind.Pause));
        Begin();
        _link.Tap(new WatchLiveCommand(SessionId, WatchLiveCommandKind.Pause));
        _link.Tap(new WatchLiveCommand(Guid.NewGuid(), WatchLiveCommandKind.Skip));
        _link.Tap(new WatchLiveCommand(SessionId, WatchLiveCommandKind.Finish));

        heard.Should().Equal(WatchLiveCommandKind.Pause, WatchLiveCommandKind.Finish);

        // A tap that was on its way while the session ended means nothing any more.
        _engine.Finish();
        _mirror.End(_engine.Result!, keeps: false);
        _link.Tap(new WatchLiveCommand(SessionId, WatchLiveCommandKind.Resume));

        heard.Should().HaveCount(2);
    }

    [Fact]
    public void TheWatchMeasures_OnlyTheSessionItNamed()
    {
        _mirror.WatchMeasures(SessionId).Should().BeFalse();

        _link.Followed = SessionId;

        _mirror.WatchMeasures(SessionId).Should().BeTrue();
        _mirror.WatchMeasures(Guid.NewGuid()).Should().BeFalse();
    }

    [Fact]
    public void ALineThatThrows_IsSurvived()
    {
        _link.Throws = true;

        var act = () =>
        {
            Begin();
            _mirror.Move(_engine.GetState());
            _engine.Finish();
            _mirror.End(_engine.Result!, keeps: true);
            _mirror.WatchMeasures(SessionId).Should().BeFalse();
        };

        act.Should().NotThrow();
    }

    /// <summary>A line that writes down what it was handed, and taps when the test says so.</summary>
    private sealed class HandLink : IWatchLiveLink
    {
        public List<(string Json, bool Wake)> Shown { get; } = [];

        public bool Throws { get; set; }

        public Guid? Followed { get; set; }

        private bool _isWatchThere = true;

        public bool IsWatchThere
        {
            get => Throws ? throw new InvalidOperationException("the line is down") : _isWatchThere;
            set => _isWatchThere = value;
        }

        public event Action<WatchLiveCommand>? Command;

        public void Show(string json, bool wake)
        {
            if (Throws) throw new InvalidOperationException("the line is down");

            Shown.Add((json, wake));
        }

        public bool IsFollowing(Guid sessionId) =>
            Throws ? throw new InvalidOperationException("the line is down") : Followed == sessionId;

        public void Tap(WatchLiveCommand command) => Command?.Invoke(command);
    }
}
