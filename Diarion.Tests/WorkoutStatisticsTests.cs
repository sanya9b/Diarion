using System;
using System.Linq;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;
using FluentAssertions;
using Xunit;
using static Diarion.Tests.WorkoutSessionDoubles;

namespace Diarion.Tests;

/// <summary>
/// The arithmetic behind the workouts tab of the statistics (spec 22, D9, R12): which sessions are
/// counted, how the window is cut into bars, how the ratings are told apart.
/// </summary>
public class WorkoutStatisticsTests
{
    private static readonly DateTime End = new(2026, 12, 8);

    private static StatsRange Last(int days) => new(End.AddDays(-(days - 1)), End);

    [Fact]
    public void OnlySessionsThatCount_AndFallInsideTheWindow_AreWorkouts()
    {
        var sessions = new[]
        {
            Done(End.AddDays(-7)),                 // the day before the window
            Done(End.AddDays(-6), 300),
            BrokenOff(End.AddDays(-3)),            // kept, but not a workout
            Done(End, 480),
            Done(End.AddDays(1))                   // the day after
        };

        var stats = WorkoutStatisticsCalculator.Of(sessions, Last(7));

        stats.Sessions.Should().Be(2);
        stats.ActiveSeconds.Should().Be(780);
        stats.Buckets.Sum(b => b.Sessions).Should().Be(2);
        stats.Buckets.Sum(b => b.ActiveSeconds).Should().Be(780);
    }

    [Fact]
    public void ASessionWithHalfItsExercisesDone_Counts_AndOneWithFewerDoesNot()
    {
        var half = Done(End);
        half.ExercisesDone = 6;
        half.Outcome = WorkoutOutcome.EndedEarly;

        var less = Done(End);
        less.ExercisesDone = 5;
        less.Outcome = WorkoutOutcome.EndedEarly;

        WorkoutStatisticsCalculator.Of(new[] { half, less }, Last(7)).Sessions.Should().Be(1);
    }

    [Theory]
    [InlineData(1, WorkoutStatsUnit.Day)]
    [InlineData(14, WorkoutStatsUnit.Day)]
    [InlineData(15, WorkoutStatsUnit.Week)]
    [InlineData(92, WorkoutStatsUnit.Week)]
    [InlineData(93, WorkoutStatsUnit.Month)]
    [InlineData(365, WorkoutStatsUnit.Month)]
    public void TheLengthOfTheWindow_DecidesWhatABarSpans(int days, WorkoutStatsUnit expected)
    {
        WorkoutStatisticsCalculator.UnitFor(days).Should().Be(expected);
        WorkoutStatisticsCalculator.Of(Array.Empty<WorkoutSessionRecord>(), Last(days)).Unit.Should().Be(expected);
    }

    [Fact]
    public void AWeek_HasABarForEveryDay_AndASessionStandsInItsOwn()
    {
        var stats = WorkoutStatisticsCalculator.Of(new[] { Done(End.AddDays(-2), 600) }, Last(7));

        stats.Buckets.Should().HaveCount(7);
        stats.Buckets.Select(b => b.Start).Should().Equal(Enumerable.Range(0, 7).Select(i => End.AddDays(i - 6)));
        stats.Buckets.Should().OnlyContain(b => b.Start == b.End);
        stats.Buckets[4].Should().Be(new WorkoutStatsBucket(End.AddDays(-2), End.AddDays(-2), 1, 600));
        stats.Buckets.Where((_, i) => i != 4).Should().OnlyContain(b => b.Sessions == 0 && b.ActiveSeconds == 0);
    }

    [Fact]
    public void AMonth_IsCutIntoWeeksCountedBackFromItsEnd()
    {
        // Thirty days: four whole weeks and two days left over at the far end.
        var sessions = new[]
        {
            Done(End.AddDays(-29)),      // the leftover bar
            Done(End.AddDays(-6), 300),  // first day of the last week
            Done(End, 420)               // its last day
        };

        var stats = WorkoutStatisticsCalculator.Of(sessions, Last(30));

        stats.Buckets.Should().HaveCount(5);
        stats.Buckets[0].Should().Be(new WorkoutStatsBucket(End.AddDays(-29), End.AddDays(-28), 1, 480));
        stats.Buckets[^1].Should().Be(new WorkoutStatsBucket(End.AddDays(-6), End, 2, 720));
        stats.Buckets.Skip(1).Should().OnlyContain(b => (b.End - b.Start).Days == 6);
    }

    [Fact]
    public void HalfAYear_IsCutIntoCalendarMonths()
    {
        var range = new StatsRange(new DateTime(2026, 6, 15), End);
        var sessions = new[] { Done(new DateTime(2026, 6, 20)), Done(new DateTime(2026, 11, 1)), Done(new DateTime(2026, 11, 30)) };

        var stats = WorkoutStatisticsCalculator.Of(sessions, range);

        stats.Unit.Should().Be(WorkoutStatsUnit.Month);
        stats.Buckets.Select(b => b.Start.Month).Should().Equal(6, 7, 8, 9, 10, 11, 12);
        stats.Buckets[0].Start.Should().Be(new DateTime(2026, 6, 15), "the window begins in the middle of June");
        stats.Buckets[^1].End.Should().Be(End);
        stats.Buckets.Select(b => b.Sessions).Should().Equal(1, 0, 0, 0, 0, 2, 0);
    }

    [Fact]
    public void TwoSessionsOnOneDay_AreTwoWorkouts_AndTheirSecondsAreAdded()
    {
        var stats = WorkoutStatisticsCalculator.Of(new[] { Done(End, 240), Done(End, 480) }, Last(7));

        stats.Sessions.Should().Be(2);
        stats.Buckets[^1].Should().Be(new WorkoutStatsBucket(End, End, 2, 720));
    }

    [Fact]
    public void Ratings_AreCountedByKind_AndASessionLeftWithoutOneIsInNone()
    {
        var sessions = new[]
        {
            Done(End, rating: WorkoutRating.Easy),
            Done(End.AddDays(-1), rating: WorkoutRating.JustRight),
            Done(End.AddDays(-2), rating: WorkoutRating.JustRight),
            Done(End.AddDays(-3), rating: WorkoutRating.Hard),
            Done(End.AddDays(-4))
        };

        var stats = WorkoutStatisticsCalculator.Of(sessions, Last(7));

        (stats.Easy, stats.JustRight, stats.Hard).Should().Be((1, 2, 1));
        stats.Rated.Should().Be(4);
        stats.Sessions.Should().Be(5);
    }

    [Fact]
    public void AWindowWithoutAWorkout_KeepsItsEmptyBars()
    {
        var stats = WorkoutStatisticsCalculator.Of(Array.Empty<WorkoutSessionRecord>(), Last(30));

        stats.Sessions.Should().Be(0);
        stats.ActiveSeconds.Should().Be(0);
        stats.Rated.Should().Be(0);
        stats.Buckets.Should().HaveCount(5).And.OnlyContain(b => b.Sessions == 0);
    }

    [Fact]
    public void AWindowGivenBackwards_IsReadTheRightWayRound()
    {
        var stats = WorkoutStatisticsCalculator.Of(new[] { Done(End.AddDays(-1)) }, new StatsRange(End, End.AddDays(-6)));

        stats.Range.Should().Be(Last(7));
        stats.Sessions.Should().Be(1);
        stats.Buckets.Should().HaveCount(7);
    }

    [Fact]
    public void TheTimeOfDayOfTheWindowsEnds_DoesNotCutASessionOff()
    {
        var range = new StatsRange(End.AddDays(-6).AddHours(15), End.AddHours(9));

        WorkoutStatisticsCalculator.Of(new[] { Done(End.AddDays(-6)), Done(End) }, range).Sessions.Should().Be(2);
    }
}
