using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;

namespace Diarion.Tests;

/// <summary>
/// The layout of a session (spec 22, R2). Two kinds of check: the reference timelines of
/// <c>Fixtures/workout-timelines</c>, written by a second implementation of the spec's rules
/// (<c>tools/workouts/gen_timelines.py</c>) and read later by the Swift port too, and the rules
/// themselves stated over every workout, level and duration the catalogue offers.
/// </summary>
public class WorkoutTimelineBuilderTests
{
    private static readonly WorkoutCatalog Catalog = WorkoutCatalog.LoadEmbedded();
    private static readonly WorkoutTimelineBuilder Builder = new(Catalog);
    private static readonly string FixturesDirectory =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "workout-timelines");

    private static readonly JsonSerializerOptions FixtureOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    // ---- Reference timelines -------------------------------------------------

    public static IEnumerable<object[]> Fixtures() =>
        Directory.Exists(FixturesDirectory)
            ? Directory.GetFiles(FixturesDirectory, "*.json").OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => new object[] { Path.GetFileName(f) })
            : [];

    [Fact]
    public void ReferenceTimelines_AreInTheTestOutput()
    {
        // An empty folder would make the theory below pass by having nothing to check.
        Fixtures().Count().Should().BeGreaterThanOrEqualTo(14);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Build_MatchesTheReferenceTimeline(string file)
    {
        var fixture = JsonSerializer.Deserialize<TimelineFixture>(
            File.ReadAllText(Path.Combine(FixturesDirectory, file)), FixtureOptions)!;
        var workout = fixture.Custom ?? Catalog.FindWorkout(fixture.Workout!)!;

        var timeline = Builder.Build(workout, fixture.Level, fixture.Options);

        timeline.TotalSeconds.Should().Be(fixture.TotalSeconds);
        timeline.CircuitExercises.Should().Be(fixture.CircuitExercises);
        timeline.Segments.Select(s => new SegmentFixture
        {
            Kind = s.Kind,
            Part = s.Part,
            Exercise = s.ExerciseId,
            Start = s.StartSeconds,
            Duration = s.DurationSeconds,
            SwitchSideAt = s.SwitchSideAtSeconds
        }).Should().Equal(fixture.Segments);
    }

    // ---- The numbers worked out by hand --------------------------------------

    [Fact]
    public void ClassicCircuit_SevenMinutes_Intermediate_IsTenExercises()
    {
        // 30 s of work and 10 s of rest: ten exercises take 10 * 30 + 9 * 10 = 390 s, an eleventh
        // would make 430 s and the budget is 420.
        var timeline = Build("classic-circuit", WorkoutLevel.Intermediate, 7);

        timeline.CircuitExercises.Should().Be(10);
        timeline.TotalSeconds.Should().Be(10 + 390);
        timeline.Segments[0].Should().BeEquivalentTo(new
        {
            Kind = WorkoutSegmentKind.Prepare,
            ExerciseId = "jumping-jacks",
            StartSeconds = 0,
            DurationSeconds = 10
        });
        timeline.Segments[^1].Kind.Should().Be(WorkoutSegmentKind.Work, "the last exercise is not followed by a rest");
    }

    [Theory]
    [InlineData(WorkoutLevel.Beginner, 11)] // 11 * 20 + 10 * 20 = 420
    [InlineData(WorkoutLevel.Advanced, 8)]  // 8 * 40 + 7 * 10 = 390; a ninth makes 440
    public void ClassicCircuit_SevenMinutes_OtherLevels(WorkoutLevel level, int exercises)
    {
        Build("classic-circuit", level, 7).CircuitExercises.Should().Be(exercises);
    }

    [Fact]
    public void ALongerBudget_GoesRoundTheCircleAgain()
    {
        var timeline = Build("classic-circuit", WorkoutLevel.Intermediate, 15);
        var work = CircuitWork(timeline);

        work.Should().HaveCount(22); // 22 * 30 + 21 * 10 = 870 of 900
        work.Skip(12).Select(s => s.ExerciseId).Should().Equal(work.Take(10).Select(s => s.ExerciseId));
    }

    // ---- The full circle -----------------------------------------------------

    [Theory]
    [InlineData(WorkoutLevel.Beginner, 10 + 12 * 20 + 11 * 20)]
    [InlineData(WorkoutLevel.Intermediate, 10 + 12 * 30 + 11 * 10)]
    [InlineData(WorkoutLevel.Advanced, 10 + 12 * 40 + 11 * 10)]
    public void TheFullCircle_IsEveryExerciseOfTheClassicCircuitOnce(WorkoutLevel level, int seconds)
    {
        var classic = Catalog.FindWorkout("classic-circuit")!;

        var timeline = Builder.Build(classic, level, new WorkoutOptions { FullCircle = true });

        timeline.CircuitExercises.Should().Be(12);
        timeline.TotalSeconds.Should().Be(seconds);
        CircuitWork(timeline).Select(s => s.ExerciseId).Should().OnlyHaveUniqueItems();
        timeline.Segments[^1].Kind.Should().Be(WorkoutSegmentKind.Work);
    }

    [Fact]
    public void TheFullCircle_DoesNotLookAtTheDuration()
    {
        var classic = Catalog.FindWorkout("classic-circuit")!;

        var five = Builder.Build(classic, WorkoutLevel.Intermediate, new WorkoutOptions { DurationMinutes = 5, FullCircle = true });
        var fifteen = Builder.Build(classic, WorkoutLevel.Intermediate, new WorkoutOptions { DurationMinutes = 15, FullCircle = true });
        var none = Builder.Build(classic, WorkoutLevel.Intermediate, new WorkoutOptions { DurationMinutes = 0, FullCircle = true });

        fifteen.Segments.Should().BeEquivalentTo(five.Segments);
        none.Segments.Should().BeEquivalentTo(five.Segments);
    }

    [Fact]
    public void TheFullCircle_AskedOfAWorkoutThatDoesNotOfferIt_IsLaidOutByTheMinutes()
    {
        // One remembered choice goes to every workout; only the one that offers the circle honours it.
        var core = Catalog.FindWorkout("core")!;

        var asked = Builder.Build(core, WorkoutLevel.Intermediate, new WorkoutOptions { DurationMinutes = 5, FullCircle = true });

        asked.Segments.Should().BeEquivalentTo(Build("core", WorkoutLevel.Intermediate, 5).Segments);
    }

    // ---- The rules, over everything the catalogue offers ---------------------

    public static IEnumerable<object[]> EveryCombination() =>
        from workout in Catalog.Workouts
        from level in Enum.GetValues<WorkoutLevel>()
        from minutes in Catalog.Timing.DurationsMinutes
        select new object[] { workout.Id, level, minutes };

    [Theory]
    [MemberData(nameof(EveryCombination))]
    public void Circuit_FillsTheBudgetWithWholeExercises_AndNoMore(string workoutId, WorkoutLevel level, int minutes)
    {
        var timing = Catalog.TimingFor(level);
        var work = CircuitWork(Build(workoutId, level, minutes));

        var circuitSeconds = work[^1].EndSeconds - work[0].StartSeconds;
        circuitSeconds.Should().BeLessThanOrEqualTo(minutes * 60);
        (circuitSeconds + timing.RestSeconds + timing.WorkSeconds).Should().BeGreaterThan(minutes * 60,
            "one more exercise would not fit");
        work.Should().OnlyContain(s => s.DurationSeconds == timing.WorkSeconds);
    }

    [Theory]
    [MemberData(nameof(EveryCombination))]
    public void Segments_FollowEachOtherWithoutGaps(string workoutId, WorkoutLevel level, int minutes)
    {
        var timeline = Builder.Build(Catalog.FindWorkout(workoutId)!, level,
            new WorkoutOptions { DurationMinutes = minutes, Warmup = true, Stretch = true });

        timeline.Segments.Select(s => s.Index).Should().Equal(Enumerable.Range(0, timeline.Segments.Count));
        timeline.Segments[0].StartSeconds.Should().Be(0);
        for (var i = 1; i < timeline.Segments.Count; i++)
        {
            timeline.Segments[i].StartSeconds.Should().Be(timeline.Segments[i - 1].EndSeconds);
        }

        timeline.TotalSeconds.Should().Be(timeline.Segments[^1].EndSeconds);
    }

    [Theory]
    [MemberData(nameof(EveryCombination))]
    public void PrepareAndRest_NameTheExerciseThatFollows(string workoutId, WorkoutLevel level, int minutes)
    {
        var timeline = Builder.Build(Catalog.FindWorkout(workoutId)!, level,
            new WorkoutOptions { DurationMinutes = minutes, Warmup = true, Stretch = true });

        for (var i = 0; i < timeline.Segments.Count - 1; i++)
        {
            var segment = timeline.Segments[i];
            if (segment.Kind == WorkoutSegmentKind.Work) continue;

            var next = timeline.Segments[i + 1];
            next.Kind.Should().Be(WorkoutSegmentKind.Work);
            segment.ExerciseId.Should().Be(next.ExerciseId);
            segment.Part.Should().Be(next.Part);
        }
    }

    [Theory]
    [MemberData(nameof(EveryCombination))]
    public void AQuietWorkout_StaysQuietAtEveryLevel(string workoutId, WorkoutLevel level, int minutes)
    {
        var workout = Catalog.FindWorkout(workoutId)!;
        if (!workout.Quiet) return;

        CircuitWork(Build(workoutId, level, minutes))
            .Should().OnlyContain(s => Catalog.Exercise(s.ExerciseId).Quiet);
    }

    // ---- Levels swap variants ------------------------------------------------

    [Fact]
    public void Beginner_GetsTheEasierVariant_AdvancedTheHarder_IntermediateTheListedOne()
    {
        Exercises("classic-circuit", WorkoutLevel.Beginner).Should().Contain("knee-push-up").And.NotContain("push-up");
        Exercises("classic-circuit", WorkoutLevel.Advanced).Should().Contain("jump-squat").And.NotContain("squat");
        Exercises("classic-circuit", WorkoutLevel.Intermediate).Should().Contain(["push-up", "squat"]);
        Exercises("cardio", WorkoutLevel.Beginner).Should().Contain("burpee-no-jump").And.NotContain("burpee");
    }

    [Fact]
    public void AQuietWorkout_KeepsTheSquat_WhereAdvancedWouldJump()
    {
        Exercises("easy-start", WorkoutLevel.Advanced).Should().Contain("squat").And.NotContain("jump-squat");
        // The harder variant that is quiet is still taken.
        Exercises("easy-start", WorkoutLevel.Advanced).Should().Contain("push-up").And.NotContain("knee-push-up");
    }

    // ---- Sides, warm-up, stretch ---------------------------------------------

    [Fact]
    public void AnExerciseHeldOnEachSide_ChangesSideHalfway_AndNoOtherDoes()
    {
        var timeline = Build("core", WorkoutLevel.Intermediate, 10);

        var sidePlank = timeline.Segments.First(s => s.Kind == WorkoutSegmentKind.Work && s.ExerciseId == "side-plank");
        sidePlank.SwitchSideAtSeconds.Should().Be(15);
        timeline.Segments.Where(s => s.ExerciseId != "side-plank" || s.Kind != WorkoutSegmentKind.Work)
            .Should().OnlyContain(s => s.SwitchSideAtSeconds == null);
    }

    [Fact]
    public void WarmupAndStretch_AreTwoMinutesEach_OnTopOfTheBudget()
    {
        var plain = Build("classic-circuit", WorkoutLevel.Intermediate, 7);
        var full = Builder.Build(Catalog.FindWorkout("classic-circuit")!, WorkoutLevel.Intermediate,
            new WorkoutOptions { DurationMinutes = 7, Warmup = true, Stretch = true });

        var warmup = full.Segments.Where(s => s.Part == WorkoutSessionPart.Warmup && s.Kind == WorkoutSegmentKind.Work).ToList();
        var stretch = full.Segments.Where(s => s.Part == WorkoutSessionPart.Stretch && s.Kind == WorkoutSegmentKind.Work).ToList();

        warmup.Sum(s => s.DurationSeconds).Should().Be(120);
        stretch.Sum(s => s.DurationSeconds).Should().Be(120);
        warmup.Select(s => s.ExerciseId).Should().Equal(Catalog.WarmupExercises);
        stretch.Select(s => s.ExerciseId).Should().Equal(Catalog.StretchExercises);
        // One rest leads from the warm-up into the circuit and one from the circuit into the stretch.
        full.TotalSeconds.Should().Be(plain.TotalSeconds + 120 + 10 + 10 + 120);
        full.CircuitExercises.Should().Be(plain.CircuitExercises);
        full.Segments[0].ExerciseId.Should().Be(Catalog.WarmupExercises[0]);
    }

    // ---- Workouts from the builder -------------------------------------------

    [Fact]
    public void AWorkoutWithItsOwnDurations_IsDoneOnceThrough_WhateverTheLevelAndTheDuration()
    {
        var custom = new WorkoutDefinition
        {
            Id = "mine",
            Exercises = ["push-up", "squat", "plank"],
            WorkSeconds = 45,
            RestSeconds = 15
        };

        var beginner = Builder.Build(custom, WorkoutLevel.Beginner, new WorkoutOptions { DurationMinutes = 15 });
        var advanced = Builder.Build(custom, WorkoutLevel.Advanced, new WorkoutOptions { DurationMinutes = 5 });

        CircuitWork(beginner).Select(s => s.ExerciseId).Should().Equal("push-up", "squat", "plank");
        CircuitWork(beginner).Should().OnlyContain(s => s.DurationSeconds == 45);
        beginner.TotalSeconds.Should().Be(10 + 3 * 45 + 2 * 15);
        advanced.Segments.Should().BeEquivalentTo(beginner.Segments);
    }

    [Fact]
    public void AWorkoutWithoutRest_HasNoRestSegments()
    {
        var custom = new WorkoutDefinition { Id = "mine", Exercises = ["plank", "crunches"], WorkSeconds = 20, RestSeconds = 0 };

        var timeline = Builder.Build(custom, WorkoutLevel.Intermediate, new WorkoutOptions());

        timeline.Segments.Select(s => s.Kind).Should().Equal(
            WorkoutSegmentKind.Prepare, WorkoutSegmentKind.Work, WorkoutSegmentKind.Work);
    }

    [Fact]
    public void Build_RefusesWhatItCannotLayOut()
    {
        var unknown = new WorkoutDefinition { Id = "mine", Exercises = ["no-such-exercise"] };
        var empty = new WorkoutDefinition { Id = "mine", Exercises = [] };
        var classic = Catalog.FindWorkout("classic-circuit")!;

        ((Action)(() => Builder.Build(unknown, WorkoutLevel.Intermediate, new WorkoutOptions())))
            .Should().Throw<ArgumentException>().WithMessage("*no-such-exercise*");
        ((Action)(() => Builder.Build(empty, WorkoutLevel.Intermediate, new WorkoutOptions())))
            .Should().Throw<ArgumentException>();
        ((Action)(() => Builder.Build(classic, WorkoutLevel.Intermediate, new WorkoutOptions { DurationMinutes = 0 })))
            .Should().Throw<ArgumentOutOfRangeException>();
    }

    private static WorkoutTimeline Build(string workoutId, WorkoutLevel level, int minutes) =>
        Builder.Build(Catalog.FindWorkout(workoutId)!, level, new WorkoutOptions { DurationMinutes = minutes });

    private static List<WorkoutSegment> CircuitWork(WorkoutTimeline timeline) =>
        timeline.Segments.Where(s => s.Part == WorkoutSessionPart.Circuit && s.Kind == WorkoutSegmentKind.Work).ToList();

    private static List<string> Exercises(string workoutId, WorkoutLevel level) =>
        CircuitWork(Build(workoutId, level, 15)).Select(s => s.ExerciseId).ToList();

    /// <summary>A reference file as the generator writes it; the Swift tests read the same shape.</summary>
    private sealed record TimelineFixture
    {
        public string Name { get; init; } = string.Empty;
        public string? Workout { get; init; }
        public WorkoutDefinition? Custom { get; init; }
        public WorkoutLevel Level { get; init; }
        public WorkoutOptions Options { get; init; } = new();
        public int TotalSeconds { get; init; }
        public int CircuitExercises { get; init; }
        public List<SegmentFixture> Segments { get; init; } = [];
    }

    private sealed record SegmentFixture
    {
        public WorkoutSegmentKind Kind { get; init; }
        public WorkoutSessionPart Part { get; init; }
        public string Exercise { get; init; } = string.Empty;
        public int Start { get; init; }
        public int Duration { get; init; }
        public int? SwitchSideAt { get; init; }
    }
}
