using System;
using System.Collections.Generic;
using System.Linq;

namespace Diarion.Models.Workouts;

/// <summary>
/// One run of a plan (spec 22, D1, D10): a row of <c>workout_plan_progress</c>. It holds what the
/// person decided, which plan, from which day and on which weekdays, and nothing that can be worked
/// out. The days done are the sessions that name this run
/// (<see cref="WorkoutSessionRecord.PlanRunId"/>), so a session that arrives late from the watch or
/// is deleted moves the plan without a second place to keep in step; see <see cref="WorkoutPlanStatus"/>.
/// </summary>
public class WorkoutPlanProgress
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The catalogue's id of the plan.</summary>
    public string PlanId { get; set; } = string.Empty;

    private DateTime _startDate;

    /// <summary>The first day of the run, a calendar day.</summary>
    public DateTime StartDate
    {
        get => _startDate;
        set => _startDate = AsCalendarDay(value);
    }

    /// <summary>
    /// The training days of the week, as a weekly rule anchored at <see cref="StartDate"/>. The
    /// streak reads it (a rest day does not break a streak, a missed training day does), and so do
    /// the reminder and the day's block.
    /// </summary>
    public RecurrenceRule Schedule { get; set; } = new() { Kind = RecurrenceKind.Weekly };

    private DateTime? _stoppedOn;

    /// <summary>
    /// The day the person left the plan before its end, or began another one; null while the run is
    /// on, and for a run that was done to its last day. The run no longer applies from this day on.
    /// </summary>
    public DateTime? StoppedOn
    {
        get => _stoppedOn;
        set => _stoppedOn = value is null ? null : AsCalendarDay(value.Value);
    }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// The weekdays offered before the person picks their own: spread over the working week with
    /// rest days between them where the number allows it.
    /// </summary>
    public static IReadOnlyList<DayOfWeek> DefaultTrainingDays(int daysPerWeek) => daysPerWeek switch
    {
        <= 1 => [DayOfWeek.Monday],
        2 => [DayOfWeek.Monday, DayOfWeek.Thursday],
        3 => [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday],
        4 => [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Thursday, DayOfWeek.Friday],
        5 => [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday],
        6 => [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday],
        _ => [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday]
    };

    private static DateTime AsCalendarDay(DateTime value) =>
        DateTime.SpecifyKind(value.Date, DateTimeKind.Unspecified);
}

/// <summary>
/// Where a run of a plan stands, worked out from the run, the plan in the catalogue and the sessions
/// that name the run. Nothing here is stored.
/// </summary>
public sealed record WorkoutPlanStatus
{
    public required WorkoutPlanProgress Run { get; init; }

    /// <summary>The plan in the catalogue; null when this build's catalogue no longer has it.</summary>
    public WorkoutPlanDefinition? Plan { get; init; }

    /// <summary>
    /// How many days a week the person trains in this run: the weekdays of its schedule, within
    /// what the plan allows. Every week of the plan gives its first so many days.
    /// </summary>
    public required int DaysPerWeek { get; init; }

    /// <summary>The days done, counted from zero across the weeks, ascending.</summary>
    public required IReadOnlyList<int> DaysDone { get; init; }

    public required int TotalDays { get; init; }

    /// <summary>The day the last training day of the plan was done; null until then.</summary>
    public DateTime? CompletedOn { get; init; }

    public bool IsCompleted => CompletedOn is not null;

    /// <summary>The plan is being followed: not done to its end, not left, and still in the catalogue.</summary>
    public bool IsActive => Plan is not null && !IsCompleted && Run.StoppedOn is null;

    /// <summary>The first day not done yet; null once every day is done.</summary>
    public int? NextDayIndex
    {
        get
        {
            for (var i = 0; i < TotalDays; i++)
            {
                if (!DaysDone.Contains(i)) return i;
            }

            return null;
        }
    }

    /// <summary>The training day that comes next, or null when the plan is done or unknown.</summary>
    public WorkoutPlanDay? NextDay =>
        Plan is not null && NextDayIndex is { } index ? DayAt(Plan, index, DaysPerWeek) : null;

    /// <summary>
    /// How many training days the person's weekdays have brought from the first day of the run
    /// through <paramref name="today"/>, never more than the plan holds.
    /// </summary>
    public int ScheduledThrough(DateTime today)
    {
        var count = 0;
        for (var day = Run.StartDate; day <= today.Date && count < TotalDays; day = day.AddDays(1))
        {
            if (Run.Schedule.IsOccurrenceOn(day)) count++;
        }

        return count;
    }

    /// <summary>
    /// True when a training day of the plan waits to be done on <paramref name="today"/>: today is
    /// one of the person's weekdays, or an earlier one was left undone. The plan goes by sessions
    /// and not by the calendar, so a missed day stays the next one until it is done.
    /// </summary>
    public bool IsDueOn(DateTime today) => IsActive && DaysDone.Count < ScheduledThrough(today);

    /// <summary>
    /// The day the next training day falls on, as of <paramref name="today"/>: today when one is
    /// due, otherwise the next of the person's weekdays. Null when the plan is not being followed.
    /// </summary>
    public DateTime? NextTrainingDate(DateTime today)
    {
        if (!IsActive) return null;

        var day = today.Date;
        if (IsDueOn(day)) return day;

        for (var ahead = 1; ahead <= 7; ahead++)
        {
            if (Run.Schedule.IsOccurrenceOn(day.AddDays(ahead))) return day.AddDays(ahead);
        }

        return null;
    }

    /// <summary>
    /// The last day the run's schedule applies to, inclusive: the day before it was left, the day it
    /// was completed, or null while it is still on.
    /// </summary>
    public DateTime? LastScheduledDay => Run.StoppedOn?.AddDays(-1) ?? CompletedOn;

    public static WorkoutPlanStatus From(
        WorkoutPlanProgress run,
        WorkoutPlanDefinition? plan,
        IEnumerable<WorkoutSessionRecord> sessions)
    {
        ArgumentNullException.ThrowIfNull(run);

        var perWeek = plan?.DaysPerWeek(run.Schedule?.DaysOfWeek?.Distinct().Count() ?? 0) ?? 0;
        var total = (plan?.Weeks.Count ?? 0) * perWeek;
        // The earliest counted session of each day: the day was done when it was first done.
        var doneOn = (sessions ?? [])
            .Where(s => s.PlanRunId == run.Id && s.Counts && s.PlanDayIndex is >= 0 && s.PlanDayIndex < total)
            .GroupBy(s => s.PlanDayIndex!.Value)
            .ToDictionary(g => g.Key, g => g.Min(s => s.Date));

        return new WorkoutPlanStatus
        {
            Run = run,
            Plan = plan,
            DaysPerWeek = perWeek,
            DaysDone = doneOn.Keys.OrderBy(i => i).ToList(),
            TotalDays = total,
            CompletedOn = total > 0 && doneOn.Count == total ? doneOn.Values.Max() : null
        };
    }

    /// <summary>
    /// The day of a plan at a flat index for a person who trains <paramref name="daysPerWeek"/>
    /// days a week: the first so many days of every week, weeks laid end to end. Null when out of
    /// range.
    /// </summary>
    public static WorkoutPlanDay? DayAt(WorkoutPlanDefinition plan, int index, int daysPerWeek)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var perWeek = plan.DaysPerWeek(daysPerWeek);
        if (index < 0 || perWeek == 0 || index >= plan.Weeks.Count * perWeek) return null;

        return plan.Weeks[index / perWeek].Days[index % perWeek];
    }
}
