using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models;
using Diarion.Models.Ai.Reports;
using Diarion.Models.Reports;
using Diarion.Models.Workouts;
using Diarion.Services.Workouts;

namespace Diarion.Services.Reports;

/// <summary>
/// Turns two period snapshots into one review. Pure: no clock, no services, no rounding of its own —
/// the snapshot already rounded, and the view decides how many digits to show.
/// </summary>
public static class PeriodReviewCalculator
{
    /// <param name="workouts">
    /// Every workout session the diary holds, of any day, or null where workouts are not looked
    /// at. All of them, not those of the two windows: when the first one was done decides whether
    /// a window without a workout is a zero or not yet a number.
    /// </param>
    /// <param name="sleep">
    /// Sleep of the window as the day screen shows it, the nights Apple Health measured among the
    /// typed ones (spec 23, D18), or null to take the snapshot's, which holds the typed alone.
    /// </param>
    /// <param name="previousSleep">The same for the window before.</param>
    public static PeriodReview Compare(
        PeriodSnapshot current,
        PeriodSnapshot previous,
        StatsRange range,
        StatsRange previousRange,
        IEnumerable<WorkoutSessionRecord>? workouts = null,
        SnapshotSleep? sleep = null,
        SnapshotSleep? previousSleep = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(previous);

        range = range.Normalized();
        previousRange = previousRange.Normalized();

        var previousHabits = previous.Habits.Good
            .Where(h => h.ScheduledDays > 0)
            .GroupBy(h => h.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var habits = current.Habits.Good
            .Where(h => h.ScheduledDays > 0)
            .OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(h =>
            {
                previousHabits.TryGetValue(h.Name, out var before);
                return new ReviewHabit(
                    h.Name,
                    h.CompletedDays,
                    h.ScheduledDays,
                    before?.CompletedDays,
                    before?.ScheduledDays);
            })
            .ToList();

        var (workoutCount, workoutMinutes) = Workouts(workouts, range, previousRange);

        return new PeriodReview
        {
            Range = range,
            PreviousRange = previousRange,
            DayCount = range.Days,
            DaysWritten = new ReviewMetric(DaysWritten(current), DaysWritten(previous)),
            Mood = new ReviewMetric(MeanValence(current), MeanValence(previous)),
            SleepHours = new ReviewMetric(MeanSleepHours(sleep ?? current.Sleep), MeanSleepHours(previousSleep ?? previous.Sleep)),
            SleepQuality = new ReviewMetric(MeanSleepQuality(sleep ?? current.Sleep), MeanSleepQuality(previousSleep ?? previous.Sleep)),
            HabitCompletion = new ReviewMetric(HabitCompletion(current), HabitCompletion(previous)),
            TasksCompleted = new ReviewMetric(TasksCompleted(current), TasksCompleted(previous)),
            TasksTotal = new ReviewMetric(TasksTotal(current), TasksTotal(previous)),
            Expense = new ReviewMetric(Expense(current), Expense(previous)),
            Income = new ReviewMetric(Income(current), Income(previous)),
            Workouts = workoutCount,
            WorkoutMinutes = workoutMinutes,
            TopEmotion = current.Mood.TopEmotion ?? string.Empty,
            Habits = habits
        };
    }

    /// <summary>
    /// Distinct dates with anything on them. Text days come from <see cref="PeriodSnapshot.Days"/>,
    /// which has a row for every calendar day whether or not it was written; mood and sleep are
    /// kept separately in the snapshot and are just as much a record of the day as a sentence is.
    /// </summary>
    private static double DaysWritten(PeriodSnapshot snapshot)
    {
        var dates = new HashSet<string>(StringComparer.Ordinal);

        foreach (var day in snapshot.Days.Where(IsWritten))
        {
            dates.Add(day.Date);
        }

        foreach (var day in snapshot.Mood.Daily.Where(d => d.Valence.HasValue))
        {
            dates.Add(day.Date);
        }

        foreach (var night in snapshot.Sleep.Daily.Where(n => n.Hours.HasValue))
        {
            dates.Add(night.Date);
        }

        return dates.Count;
    }

    private static bool IsWritten(SnapshotDay day) =>
        day.Text is not null
        || day.Title is not null
        || day.Gratitude is not null
        || day.SoulFood is not null
        || day.Triggers is not null
        || day.SupportForOthers is not null
        || day.PromptAnswer is not null
        || day.SleepNotes is not null
        || day.IntimateLife is not null;

    private static double? MeanValence(PeriodSnapshot snapshot) =>
        Mean(snapshot.Mood.Daily.Select(d => d.Valence));

    private static double? MeanSleepHours(SnapshotSleep sleep) =>
        Mean(sleep.Daily.Select(n => n.Hours));

    private static double? MeanSleepQuality(SnapshotSleep sleep) =>
        Mean(sleep.Daily.Select(n => n.Quality));

    private static double? Mean(IEnumerable<double?> values)
    {
        var known = values.Where(v => v.HasValue).Select(v => v!.Value).ToList();
        return known.Count == 0 ? null : known.Average();
    }

    /// <summary>
    /// Completed over scheduled, summed across habits rather than averaged per habit: a daily habit
    /// and a once-a-week habit should weigh what they actually asked of the week.
    /// </summary>
    private static double? HabitCompletion(PeriodSnapshot snapshot)
    {
        var scheduled = snapshot.Habits.Good.Sum(h => h.ScheduledDays);
        if (scheduled == 0) return null;

        var completed = snapshot.Habits.Good.Sum(h => Math.Min(h.CompletedDays, h.ScheduledDays));
        return (double)completed / scheduled;
    }

    private static double? TasksCompleted(PeriodSnapshot snapshot) =>
        snapshot.Tasks.Total > 0 ? snapshot.Tasks.Completed : null;

    private static double? TasksTotal(PeriodSnapshot snapshot) =>
        snapshot.Tasks.Total > 0 ? snapshot.Tasks.Total : null;

    // Money is unknown, not zero, when the period recorded nothing in either direction. The
    // statistics layer cannot tell "spent nothing" from "did not use the finance module", and a
    // review that reports a drop to zero spending because someone stopped logging would be lying.
    private static double? Expense(PeriodSnapshot snapshot) =>
        HasMoney(snapshot) ? (double)snapshot.Finance.Expense : null;

    private static double? Income(PeriodSnapshot snapshot) =>
        HasMoney(snapshot) ? (double)snapshot.Finance.Income : null;

    private static bool HasMoney(PeriodSnapshot snapshot) =>
        snapshot.Finance.Expense != 0 || snapshot.Finance.Income != 0;

    /// <summary>
    /// The workouts of the two windows, counted by the calculator of the workouts tab, so the two
    /// tabs of one screen cannot disagree: only sessions that count as a workout done, minutes
    /// whole. Unlike sleep or money, a window without a workout is not a gap in the record: a
    /// workout is recorded by being done. So zero is a number, but only from the day the person
    /// did a first workout. A window that ended before that day is unknown: "began this week" is
    /// not "three more than last week".
    /// </summary>
    private static (ReviewMetric Count, ReviewMetric Minutes) Workouts(
        IEnumerable<WorkoutSessionRecord>? sessions, StatsRange range, StatsRange previousRange)
    {
        var counted = sessions?.Where(s => s.Counts).ToList();
        if (counted is null || counted.Count == 0) return (ReviewMetric.None, ReviewMetric.None);

        var first = counted.Min(s => s.Date);
        var now = Of(counted, range, first);
        var before = Of(counted, previousRange, first);

        return (new ReviewMetric(now?.Count, before?.Count), new ReviewMetric(now?.Minutes, before?.Minutes));
    }

    private static (double Count, double Minutes)? Of(List<WorkoutSessionRecord> counted, StatsRange window, DateTime first)
    {
        if (first > window.End) return null;

        var stats = WorkoutStatisticsCalculator.Of(counted, window);
        return (stats.Sessions, WorkoutStatisticsCalculator.WholeMinutes(stats.ActiveSeconds));
    }
}
