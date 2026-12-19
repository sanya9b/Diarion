using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>What one bar of the workout statistics spans.</summary>
public enum WorkoutStatsUnit
{
    Day,

    /// <summary>Seven days counted back from the end of the window, as in <see cref="ReportPeriod"/>.</summary>
    Week,

    /// <summary>A calendar month.</summary>
    Month
}

/// <summary>One bar: what was done from <paramref name="Start"/> to <paramref name="End"/>, both included.</summary>
public sealed record WorkoutStatsBucket(DateTime Start, DateTime End, int Sessions, int ActiveSeconds);

/// <summary>
/// The workouts of a window as the statistics screen shows them (spec 22, D9, R12): how many, how
/// long, how they fell across the window and how they felt.
/// </summary>
public sealed record WorkoutStatistics
{
    /// <summary>The window, both ends included.</summary>
    public required StatsRange Range { get; init; }

    /// <summary>Sessions that count as a workout done (<see cref="WorkoutSessionRecord.Counts"/>).</summary>
    public required int Sessions { get; init; }

    /// <summary>The time spent in those sessions; pauses are not in it.</summary>
    public required int ActiveSeconds { get; init; }

    public required WorkoutStatsUnit Unit { get; init; }

    /// <summary>The whole window cut into bars, oldest first; a stretch without a workout keeps its bar.</summary>
    public required IReadOnlyList<WorkoutStatsBucket> Buckets { get; init; }

    public required int Easy { get; init; }

    public required int JustRight { get; init; }

    public required int Hard { get; init; }

    /// <summary>Sessions the person said something about; the rest were left without an answer.</summary>
    public int Rated => Easy + JustRight + Hard;
}

/// <summary>
/// Works the statistics of a window out of session records. Plain arithmetic over what it is given,
/// so it is checked against known sessions instead of against a database.
/// </summary>
public static class WorkoutStatisticsCalculator
{
    /// <summary>Up to two weeks every day has its own bar: which days were trained on is the news.</summary>
    public const int MaxDaysForDailyBars = 14;

    /// <summary>Up to a quarter the bars are weeks, the unit a person plans training in; beyond it, months.</summary>
    public const int MaxDaysForWeeklyBars = 92;

    /// <summary>
    /// Seconds as the whole minutes a tile prints; anything done at all is at least one. One rule
    /// for every screen that prints the minutes of workouts, so that two of them never disagree.
    /// </summary>
    public static int WholeMinutes(int seconds) =>
        seconds <= 0 ? 0 : Math.Max(1, (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero));

    public static WorkoutStatsUnit UnitFor(int days) => days switch
    {
        <= MaxDaysForDailyBars => WorkoutStatsUnit.Day,
        <= MaxDaysForWeeklyBars => WorkoutStatsUnit.Week,
        _ => WorkoutStatsUnit.Month
    };

    /// <summary>
    /// The statistics of <paramref name="range"/>. Sessions outside it are ignored, and so is one that
    /// does not count as a workout done: the number here is the number the module's own screen and
    /// the streak go by, not a second opinion.
    /// </summary>
    public static WorkoutStatistics Of(IEnumerable<WorkoutSessionRecord> sessions, StatsRange range)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        range = range.Normalized();
        var counted = sessions
            .Where(s => s.Counts && s.Date >= range.Start && s.Date <= range.End)
            .ToList();

        var unit = UnitFor(range.Days);
        var buckets = Spans(range, unit)
            .Select(span =>
            {
                var inside = counted.Where(s => s.Date >= span.Start && s.Date <= span.End).ToList();
                return new WorkoutStatsBucket(span.Start, span.End, inside.Count, inside.Sum(s => s.ActiveSeconds));
            })
            .ToList();

        return new WorkoutStatistics
        {
            Range = range,
            Sessions = counted.Count,
            ActiveSeconds = counted.Sum(s => s.ActiveSeconds),
            Unit = unit,
            Buckets = buckets,
            Easy = counted.Count(s => s.Rating == WorkoutRating.Easy),
            JustRight = counted.Count(s => s.Rating == WorkoutRating.JustRight),
            Hard = counted.Count(s => s.Rating == WorkoutRating.Hard)
        };
    }

    private static IEnumerable<(DateTime Start, DateTime End)> Spans(StatsRange range, WorkoutStatsUnit unit)
    {
        if (unit == WorkoutStatsUnit.Day)
        {
            for (var day = range.Start; day <= range.End; day = day.AddDays(1))
            {
                yield return (day, day);
            }

            yield break;
        }

        // Weeks and months are cut the way the money trend cuts them, so two tabs of one screen do
        // not disagree about where a week begins.
        var reportUnit = unit == WorkoutStatsUnit.Week ? ReportBucketUnit.Week : ReportBucketUnit.Month;
        foreach (var bucket in ReportPeriod.Buckets(range.Start, range.End, reportUnit))
        {
            yield return (bucket.Start, bucket.End);
        }
    }
}
