using System;
using System.Collections.Generic;
using System.Linq;

namespace Diarion.Services.Workouts;

/// <summary>
/// A stretch of days on which a plan's schedule says what a training day is: from the day the plan
/// began to the day it was done or left (<paramref name="To"/> inclusive, null while it is on).
/// </summary>
public sealed record WorkoutSchedulePeriod(DateTime From, DateTime? To, Func<DateTime, bool> IsTrainingDay);

/// <summary>The streak as it stands today and the longest one the history holds.</summary>
public readonly record struct WorkoutStreak(StreakResult Current, int Best)
{
    public static readonly WorkoutStreak None = new(StreakResult.None, 0);
}

/// <summary>
/// The workout streak (spec 22, D10): how many days with a workout stand in a row without a miss in
/// between. A pause may last up to two days (the owner's word, 2026-12-08):
/// <list type="bullet">
/// <item>Every day with a workout counts.</item>
/// <item>Without a plan, two days in a row without a workout cost nothing; every third one is a miss.</item>
/// <item>While a plan is on, its rest days are invisible, and a workout of a training day may be
/// done up to two days late, on a day the plan leaves free. A training day not made up is a miss.</item>
/// <item>Today is never held against the person, and neither is a planned workout that can still
/// be made up.</item>
/// </list>
/// Misses are forgiven from the same budget as the diary's streak, per run. The walk itself is
/// <see cref="StreakWalker"/>'s: the days are first laid out as a row of workouts, done or missed,
/// and the walker counts along that row. Nothing is stored; the answer is a pure function of the
/// history, so a late session from the watch or a changed budget re-reads it.
/// </summary>
public static class WorkoutStreakCalculator
{
    /// <summary>Days in a row without a workout that cost nothing, and days a planned workout may be late.</summary>
    public const int FreeDaysOff = 2;

    // The walker thinks in calendar days; the row of workouts is handed to it as a made-up calendar
    // in which every workout, done or missed, is one day.
    private static readonly DateTime RowStart = new(2000, 1, 1);

    public static WorkoutStreak Calculate(
        IEnumerable<DateTime> trainedDays,
        IReadOnlyList<WorkoutSchedulePeriod>? periods,
        DateTime today,
        int graceBudget)
    {
        var todayOnly = today.Date;
        var done = (trainedDays ?? []).Select(d => d.Date).Where(d => d <= todayOnly).ToHashSet();
        if (done.Count == 0) return WorkoutStreak.None;

        var row = LayOut(done, periods ?? [], todayOnly);
        var doneInRow = Enumerable.Range(0, row.Count).Where(i => row[i]).Select(i => RowStart.AddDays(i)).ToList();

        var current = AsOf(doneInRow, row.Count, graceBudget);

        // A streak only grows along a run of done workouts, so its peaks are at the ends of the runs.
        var best = current.Length;
        for (var i = 0; i < row.Count - 1; i++)
        {
            if (row[i] && !row[i + 1])
            {
                best = Math.Max(best, AsOf(doneInRow, i + 1, graceBudget).Length);
            }
        }

        return new WorkoutStreak(current, best);
    }

    /// <summary>The streak as it stood right after the first <paramref name="count"/> places of the row.</summary>
    private static StreakResult AsOf(List<DateTime> doneInRow, int count, int graceBudget) =>
        // "Today" is one place past the end and never done: the walker steps over it for free, which
        // is right, because what must not cost anything was left out of the row to begin with.
        StreakWalker.Walk(doneInRow, RowStart.AddDays(count), graceBudget);

    /// <summary>
    /// The history as a row of workouts in the order of their days: true for one done, false for
    /// one missed.
    /// </summary>
    private static List<bool> LayOut(HashSet<DateTime> done, IReadOnlyList<WorkoutSchedulePeriod> periods, DateTime today)
    {
        var row = new List<bool>();
        var madeUpOn = new HashSet<DateTime>();
        var off = 0;

        for (var day = done.Min(); day <= today; day = day.AddDays(1))
        {
            if (done.Contains(day))
            {
                row.Add(true);
                off = 0;
                continue;
            }

            // Today can still hold a workout.
            if (day == today) break;

            if (PeriodOn(periods, day) is { } period)
            {
                // The plan judges its own days; the count of free days off begins anew after it.
                off = 0;
                if (period.IsTrainingDay(day) && !MadeUp(day, done, periods, today, madeUpOn)) row.Add(false);
            }
            else if (++off > FreeDaysOff)
            {
                row.Add(false);
                off = 0;
            }
        }

        return row;
    }

    /// <summary>
    /// Whether the workout of a planned day was done late, or still can be: on one of the next two
    /// days, on a day the plan leaves free. One late workout makes up for one planned day.
    /// </summary>
    private static bool MadeUp(
        DateTime planned,
        HashSet<DateTime> done,
        IReadOnlyList<WorkoutSchedulePeriod> periods,
        DateTime today,
        HashSet<DateTime> madeUpOn)
    {
        for (var late = 1; late <= FreeDaysOff; late++)
        {
            var day = planned.AddDays(late);
            if (!done.Contains(day))
            {
                // There is still time: today counts as time.
                if (day >= today) return true;
                continue;
            }

            if (PeriodOn(periods, day)?.IsTrainingDay(day) == true || !madeUpOn.Add(day)) continue;
            return true;
        }

        return false;
    }

    /// <summary>The plan in force on a day: of those that cover it, the one begun last.</summary>
    private static WorkoutSchedulePeriod? PeriodOn(IReadOnlyList<WorkoutSchedulePeriod> periods, DateTime day)
    {
        WorkoutSchedulePeriod? found = null;
        foreach (var period in periods)
        {
            if (day < period.From.Date || (period.To is { } to && day > to.Date)) continue;
            if (found is null || period.From > found.From) found = period;
        }

        return found;
    }
}
