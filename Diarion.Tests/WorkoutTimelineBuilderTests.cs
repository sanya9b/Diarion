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
/// themselves stated over every workout and level of the catalogue.
/// <para>
/// The rule the owner set on 2026-12-08: a session is the workout's exercises once, in its order.
/// The budget of minutes it replaces gave a beginner, whose exercises are the shortest, the most
/// of them, and went round the list again in the middle of it.
/// </para>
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
        Fixtures().Count().Should().BeGreaterThanOrEqualTo(17);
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

    [Theory]
    [InlineData(WorkoutLevel.Beginner, 10 + 12 * 20 + 11 * 20)]     // 7:50
    [InlineData(WorkoutLevel.Intermediate, 10 + 12 * 30 + 11 * 10)] // 8:00
    [InlineData(WorkoutLevel.Advanced, 10 + 12 * 40 + 11 * 10)]     // 10:00
    public void TheClassicCircuit_IsItsTwelveExercisesOnce_AtEveryLevel(WorkoutLevel level, int seconds)
    {
        var timeline = Build("classic-circuit", level);

        timeline.CircuitExercises.Should().Be(12);
        timeline.TotalSeconds.Should().Be(seconds);
        CircuitWork(timeline).Select(s => s.ExerciseId).Should().OnlyHaveUniqueItems();
        timeline.Segments[0].Should().BeEquivalentTo(new
        {
            Kind = WorkoutSegmentKind.Prepare,
            ExerciseId = "jumping-jacks",
            StartSeconds = 0,
            DurationSeconds = 10
        });
        timeline.Segments[^1].Kind.Should().Be(WorkoutSegmentKind.Work, "the last exercise is not followed by a rest");
    }

    // ---- The rules, over everything the catalogue offers ---------------------

    public static IEnumerable<object[]> EveryWorkoutAndLevel() =>
        from workout in Catalog.Workouts
        from level in Enum.GetValues<WorkoutLevel>()
        select new object[] { workout.Id, level };

    public static IEnumerable<object[]> EveryWorkout() => Catalog.Workouts.Select(w => new object[] { w.Id });

    [Theory]
    [MemberData(nameof(EveryWorkoutAndLevel))]
    public void ASession_IsTheWorkoutsExercisesOnce_InTheWorkoutsOrder(string workoutId, WorkoutLevel level)
    {
        var workout = Catalog.FindWorkout(workoutId)!;

        var done = CircuitWork(Build(workoutId, level)).Select(s => s.ExerciseId).ToList();

        done.Should().HaveCount(workout.Exercises.Count);
        done.Should().OnlyHaveUniqueItems("nothing is done twice");
        for (var i = 0; i < done.Count; i++)
        {
            // The listed exercise, or the form of it the level does instead.
            var listed = Catalog.Exercise(workout.Exercises[i]);
            new[] { listed.Id, listed.Easier, listed.Harder }.Should().Contain(done[i]);
        }
    }

    [Theory]
    [MemberData(nameof(EveryWorkout))]
    public void AHigherLevel_IsTheSameNumberOfExercises_AndNeverTheShorterSession(string workoutId)
    {
        // What the owner could not make sense of: by the minutes, the beginner had the most
        // exercises and the longest session.
        var beginner = Build(workoutId, WorkoutLevel.Beginner);
        var intermediate = Build(workoutId, WorkoutLevel.Intermediate);
        var advanced = Build(workoutId, WorkoutLevel.Advanced);

        intermediate.CircuitExercises.Should().Be(beginner.CircuitExercises);
        advanced.CircuitExercises.Should().Be(beginner.CircuitExercises);
        intermediate.TotalSeconds.Should().BeGreaterThanOrEqualTo(beginner.TotalSeconds);
        advanced.TotalSeconds.Should().BeGreaterThanOrEqualTo(intermediate.TotalSeconds);

        if (Catalog.FindWorkout(workoutId)!.HasOwnDurations) return;

        WorkSeconds(intermediate).Should().BeGreaterThan(WorkSeconds(beginner), "a level is more work on the same exercises");
        WorkSeconds(advanced).Should().BeGreaterThan(WorkSeconds(intermediate));
    }

    [Theory]
    [MemberData(nameof(EveryWorkoutAndLevel))]
    public void WorkAndRest_LastWhatTheLevelSays_OrWhatTheWorkoutSaysOfItself(string workoutId, WorkoutLevel level)
    {
        var workout = Catalog.FindWorkout(workoutId)!;
        var timing = Catalog.TimingFor(level);
        var work = workout.WorkSeconds ?? timing.WorkSeconds;
        var rest = workout.RestSeconds ?? timing.RestSeconds;

        var timeline = Build(workoutId, level);

        CircuitWork(timeline).Should().OnlyContain(s => s.DurationSeconds == work);
        timeline.Segments.Where(s => s.Kind == WorkoutSegmentKind.Rest).Should()
            .HaveCount(workout.Exercises.Count - 1, "a rest stands between two exercises and after none")
            .And.OnlyContain(s => s.DurationSeconds == rest);
    }

    [Theory]
    [MemberData(nameof(EveryWorkoutAndLevel))]
    public void Segments_FollowEachOtherWithoutGaps(string workoutId, WorkoutLevel level)
    {
        var timeline = Builder.Build(Catalog.FindWorkout(workoutId)!, level, new WorkoutOptions { Warmup = true, Stretch = true });

        timeline.Segments.Select(s => s.Index).Should().Equal(Enumerable.Range(0, timeline.Segments.Count));
        timeline.Segments[0].StartSeconds.Should().Be(0);
        for (var i = 1; i < timeline.Segments.Count; i++)
        {
            timeline.Segments[i].StartSeconds.Should().Be(timeline.Segments[i - 1].EndSeconds);
        }

        timeline.TotalSeconds.Should().Be(timeline.Segments[^1].EndSeconds);
    }

    [Theory]
    [MemberData(nameof(EveryWorkoutAndLevel))]
    public void PrepareAndRest_NameTheExerciseThatFollows(string workoutId, WorkoutLevel level)
    {
        var timeline = Builder.Build(Catalog.FindWorkout(workoutId)!, level, new WorkoutOptions { Warmup = true, Stretch = true });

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
    [MemberData(nameof(EveryWorkoutAndLevel))]
    public void AQuietWorkout_StaysQuietAtEveryLevel(string workoutId, WorkoutLevel level)
    {
        var workout = Catalog.FindWorkout(workoutId)!;
        if (!workout.Quiet) return;

        CircuitWork(Build(workoutId, level)).Should().OnlyContain(s => Catalog.Exercise(s.ExerciseId).Quiet);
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
        var timeline = Build("core", WorkoutLevel.Intermediate);

        var sidePlank = timeline.Segments.First(s => s.Kind == WorkoutSegmentKind.Work && s.ExerciseId == "side-plank");
        sidePlank.SwitchSideAtSeconds.Should().Be(15);
        timeline.Segments.Where(s => s.ExerciseId != "side-plank" || s.Kind != WorkoutSegmentKind.Work)
            .Should().OnlyContain(s => s.SwitchSideAtSeconds == null);
    }

    [Fact]
    public void AWarmupOfTwentySecondMoves_AndATwoMinuteStretch_ComeOnTopOfTheWorkout()
    {
        var plain = Build("classic-circuit", WorkoutLevel.Intermediate);
        var full = Builder.Build(Catalog.FindWorkout("classic-circuit")!, WorkoutLevel.Intermediate,
            new WorkoutOptions { Warmup = true, Stretch = true });

        var warmup = full.Segments.Where(s => s.Part == WorkoutSessionPart.Warmup && s.Kind == WorkoutSegmentKind.Work).ToList();
        var stretch = full.Segments.Where(s => s.Part == WorkoutSessionPart.Stretch && s.Kind == WorkoutSegmentKind.Work).ToList();

        warmup.Should().OnlyContain(s => s.DurationSeconds == 20);
        warmup.Sum(s => s.DurationSeconds).Should().Be(80);
        stretch.Should().OnlyContain(s => s.DurationSeconds == 30);
        stretch.Sum(s => s.DurationSeconds).Should().Be(120);
        warmup.Select(s => s.ExerciseId).Should().Equal(Catalog.WarmupExercises);
        stretch.Select(s => s.ExerciseId).Should().Equal(Catalog.StretchExercises);
        // One rest leads from the warm-up into the circuit and one from the circuit into the stretch.
        full.TotalSeconds.Should().Be(plain.TotalSeconds + 80 + 10 + 10 + 120);
        full.CircuitExercises.Should().Be(plain.CircuitExercises);
        full.Segments[0].ExerciseId.Should().Be(Catalog.WarmupExercises[0]);
    }

    // ---- Workouts with seconds of their own -----------------------------------

    [Fact]
    public void AWorkoutWithItsOwnDurations_KeepsItsPace_WhateverTheLevel()
    {
        var custom = new WorkoutDefinition
        {
            Id = "mine",
            Exercises = ["push-up", "squat", "plank"],
            WorkSeconds = 45,
            RestSeconds = 15
        };

        var beginner = Builder.Build(custom, WorkoutLevel.Beginner, new WorkoutOptions());
        var advanced = Builder.Build(custom, WorkoutLevel.Advanced, new WorkoutOptions());

        CircuitWork(beginner).Select(s => s.ExerciseId).Should().Equal("push-up", "squat", "plank");
        CircuitWork(beginner).Should().OnlyContain(s => s.DurationSeconds == 45);
        beginner.TotalSeconds.Should().Be(10 + 3 * 45 + 2 * 15);
        advanced.Segments.Should().BeEquivalentTo(beginner.Segments, "no level swaps a harder form into it either");
    }

    [Fact]
    public void AWorkoutThePersonBuilds_MayListAnExerciseTwice_AndIsDoneAsListed()
    {
        var custom = new WorkoutDefinition { Id = "mine", Exercises = ["plank", "crunches", "plank"], WorkSeconds = 20, RestSeconds = 5 };

        var timeline = Builder.Build(custom, WorkoutLevel.Intermediate, new WorkoutOptions());

        CircuitWork(timeline).Select(s => s.ExerciseId).Should().Equal("plank", "crunches", "plank");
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
    public void TheIntervals_AreEightDifferentBouts_FourMinutes_AtAnyLevel()
    {
        var timeline = Build("intervals-20-10", WorkoutLevel.Beginner);

        var work = CircuitWork(timeline);
        work.Should().HaveCount(8).And.OnlyContain(s => s.DurationSeconds == 20);
        work.Select(s => s.ExerciseId).Should().OnlyHaveUniqueItems();
        (work[^1].EndSeconds - work[0].StartSeconds).Should().Be(3 * 60 + 50, "eight bouts of twenty seconds and seven rests of ten");
        timeline.TotalSeconds.Should().Be(4 * 60, "with the ten seconds to get ready");
        timeline.Segments.Where(s => s.Kind == WorkoutSegmentKind.Rest).Should().OnlyContain(s => s.DurationSeconds == 10);
        timeline.Segments.Should().BeEquivalentTo(Build("intervals-20-10", WorkoutLevel.Advanced).Segments);
    }

    [Fact]
    public void Build_RefusesWhatItCannotLayOut()
    {
        var unknown = new WorkoutDefinition { Id = "mine", Exercises = ["no-such-exercise"] };
        var empty = new WorkoutDefinition { Id = "mine", Exercises = [] };
        var noWork = new WorkoutDefinition { Id = "mine", Exercises = ["plank"], WorkSeconds = 0, RestSeconds = 10 };

        ((Action)(() => Builder.Build(unknown, WorkoutLevel.Intermediate, new WorkoutOptions())))
            .Should().Throw<ArgumentException>().WithMessage("*no-such-exercise*");
        ((Action)(() => Builder.Build(empty, WorkoutLevel.Intermediate, new WorkoutOptions())))
            .Should().Throw<ArgumentException>();
        ((Action)(() => Builder.Build(noWork, WorkoutLevel.Intermediate, new WorkoutOptions())))
            .Should().Throw<ArgumentException>().WithMessage("*positive*");
    }

    private static WorkoutTimeline Build(string workoutId, WorkoutLevel level) =>
        Builder.Build(Catalog.FindWorkout(workoutId)!, level, new WorkoutOptions());

    private static List<WorkoutSegment> CircuitWork(WorkoutTimeline timeline) =>
        timeline.Segments.Where(s => s.Part == WorkoutSessionPart.Circuit && s.Kind == WorkoutSegmentKind.Work).ToList();

    private static int WorkSeconds(WorkoutTimeline timeline) => CircuitWork(timeline).Sum(s => s.DurationSeconds);

    private static List<string> Exercises(string workoutId, WorkoutLevel level) =>
        CircuitWork(Build(workoutId, level)).Select(s => s.ExerciseId).ToList();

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
