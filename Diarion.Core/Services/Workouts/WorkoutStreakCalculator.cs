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
/// The workout streak (spec 22, D10): how many days with a workout stand in a row without a planned
/// workout missed in between. It counts by the schedule, like a habit with one:
/// <list type="bullet">
/// <item>While a plan is on, its training weekdays are the planned workouts. A rest day is invisible,
/// a training day without a workout is a miss.</item>
/// <item>Without a plan the week has a goal (three workouts unless told otherwise). A week that ends
/// short of it has as many misses as it is short.</item>
/// <item>Every day with a workout counts, also one on a rest day or beyond the week's goal.</item>
/// <item>Today, the week still running, the week of the very first workout and a week in which a plan
/// began or ended are never held against the person.</item>
/// </list>
/// Misses are forgiven from the same budget as the diary's streak, per run. The walk itself is
/// <see cref="StreakWalker"/>'s: the days and weeks are first laid out as a row of planned workouts,
/// done or missed, and the walker counts along that row. Nothing is stored; the answer is a pure
/// function of the history, so a late session from the watch or a changed budget re-reads it.
/// </summary>
public static class WorkoutStreakCalculator
{
    /// <summary>Workouts a week is expected to hold while no plan says otherwise (spec 22, D10).</summary>
    public const int DefaultWeeklyGoal = 3;

    // The walker thinks in calendar days; the row of planned workouts is handed to it as a made-up
    // calendar in which every workout, done or missed, is one day.
    private static readonly DateTime RowStart = new(2000, 1, 1);

    public static WorkoutStreak Calculate(
        IEnumerable<DateTime> trainedDays,
        IReadOnlyList<WorkoutSchedulePeriod>? periods,
        DateTime today,
        int graceBudget,
        int weeklyGoal = DefaultWeeklyGoal)
    {
        var todayOnly = today.Date;
        var done = (trainedDays ?? []).Select(d => d.Date).Where(d => d <= todayOnly).ToHashSet();
        if (done.Count == 0) return WorkoutStreak.None;

        var row = LayOut(done, periods ?? [], todayOnly, Math.Max(1, weeklyGoal));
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
    /// The history as a row of planned workouts in the order they were due: true for one done, false
    /// for one missed.
    /// </summary>
    private static List<bool> LayOut(
        HashSet<DateTime> done,
        IReadOnlyList<WorkoutSchedulePeriod> periods,
        DateTime today,
        int weeklyGoal)
    {
        var row = new List<bool>();
        var first = done.Min();
        var firstWeek = WeekStart(first);
        var thisWeek = WeekStart(today);

        for (var monday = firstWeek; monday <= thisWeek; monday = monday.AddDays(7))
        {
            var trainedFreely = 0;
            var planTouchesTheWeek = false;

            for (var i = 0; i < 7; i++)
            {
                var day = monday.AddDays(i);
                var period = PeriodOn(periods, day);
                planTouchesTheWeek |= period is not null;
                if (day < first || day > today) continue;

                if (done.Contains(day))
                {
                    row.Add(true);
                    if (period is null) trainedFreely++;
                }
                else if (period is not null && day < today && period.IsTrainingDay(day))
                {
                    row.Add(false);
                }
            }

            // The weekly goal judges only a whole week of its own that is over.
            if (!planTouchesTheWeek && monday != firstWeek && monday != thisWeek)
            {
                for (var missed = trainedFreely; missed < weeklyGoal; missed++)
                {
                    row.Add(false);
                }
            }
        }

        return row;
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

    /// <summary>Weeks run from Monday to Sunday here, whatever the device's region says.</summary>
    private static DateTime WeekStart(DateTime day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
}
