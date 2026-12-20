using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;

namespace Diarion.Services.Workouts;

/// <summary>
/// The words of the programs to a result in the app's language (spec 22, R18). The programs hold
/// ids and numbers only; names live in the resources, one key per program, and a test keeps the
/// two in step in both languages.
/// </summary>
public static class ProgressionText
{
    public const string NameKeyPrefix = "WorkoutProgression";

    /// <summary>One line on where a program leads, keyed like its name.</summary>
    public const string AboutKeyPrefix = "WorkoutProgressionAbout";

    /// <summary>What the test of a hold asks for, where a program has words of its own: keyed like its name.</summary>
    public const string TestHoldKeyPrefix = "WorkoutProgressionTestHoldText";

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentUICulture;

    public static string Name(string? programId) => Lookup(NameKeyPrefix, programId) is { Length: > 0 } name ? name : programId ?? string.Empty;

    public static string About(string? programId) => Lookup(AboutKeyPrefix, programId);

    /// <summary>
    /// What the test of a hold asks for. A hold is known by what gives way first, and that is the
    /// exercise's own: a plank ends when the body sags, a hang when the grip goes. A program with
    /// words of its own has them keyed like its name; any other is told what the plank is told.
    /// </summary>
    public static string TestHold(string? programId) =>
        Lookup(TestHoldKeyPrefix, programId) is { Length: > 0 } own ? own : AppResources.WorkoutProgressionTestHoldText;

    /// <summary>A number of a program as it is read: repetitions as they are, seconds as a clock ("1:30").</summary>
    public static string Amount(ProgressionUnit unit, int value) =>
        unit == ProgressionUnit.Seconds ? WorkoutText.Clock(value) : value.ToString(Culture);

    /// <summary>What a step asks for: "20 in one go", "2:00 without a break".</summary>
    public static string Goal(ProgressionProgram program, ProgressionStep step)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(step);

        return string.Format(
            Culture,
            program.Unit == ProgressionUnit.Seconds ? AppResources.WorkoutProgressionGoalHold : AppResources.WorkoutProgressionGoalReps,
            Amount(program.Unit, step.Target));
    }

    /// <summary>
    /// A step as the ladder names it. A program with one form says the goal alone; one that begins
    /// from an easier form names the exercise too: "Knee push-ups · 10 in one go".
    /// </summary>
    public static string Step(ProgressionProgram program, ProgressionStep step)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(step);

        var goal = Goal(program, step);
        return program.EntryStepIndex == 0 ? goal : WorkoutText.ExerciseName(step.ExerciseId) + " · " + goal;
    }

    /// <summary>
    /// The step in hand, as it is named under the program's own name: the goal alone while the
    /// exercise is the program's, and with the exercise's name while it is an easier form.
    /// </summary>
    public static string StepInHand(ProgressionProgram program, ProgressionStep step)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(step);

        var goal = Goal(program, step);
        return step.ExerciseId == program.MainExerciseId ? goal : WorkoutText.ExerciseName(step.ExerciseId) + " · " + goal;
    }

    /// <summary>The sets of a day in a row, an open one with a plus: "6 · 7 · 6 · 5 · 6+".</summary>
    public static string Sets(ProgressionUnit unit, IEnumerable<ProgressionSetPlan> sets) =>
        string.Join(" · ", (sets ?? []).Select(set => Amount(unit, set.Planned) + (set.Open ? "+" : string.Empty)));

    /// <summary>The sets of a day as they were done: "6 · 7 · 6 · 5 · 9".</summary>
    public static string Done(ProgressionUnit unit, IEnumerable<ProgressionSetResult> sets) =>
        string.Join(" · ", (sets ?? []).Select(set => Amount(unit, set.Done)));

    /// <summary>A day as it is spoken of from <paramref name="today"/>: "today", "tomorrow", or the day of the week.</summary>
    public static string Day(DateTime day, DateTime today)
    {
        var days = (day.Date - today.Date).Days;
        return days <= 0 ? AppResources.WorkoutProgressionDayToday
            : days == 1 ? AppResources.WorkoutProgressionDayTomorrow
            : Culture.DateTimeFormat.GetDayName(day.DayOfWeek);
    }

    private static string Lookup(string prefix, string? id) =>
        string.IsNullOrEmpty(id)
            ? string.Empty
            : AppResources.ResourceManager.GetString(WorkoutText.ResourceKey(prefix, id), Culture) ?? string.Empty;
}

/// <summary>
/// A day of a program as a workout of the diary (spec 22, R18): the day leaves a row in
/// <c>workout_sessions</c> like any workout, so that the streak, the habit of the day, the
/// statistics and Health see it with nothing changed in them. The row names the program by an id
/// no catalogue workout has.
/// </summary>
public static class ProgressionSessions
{
    public const string WorkoutIdPrefix = "progression-";

    public static string WorkoutId(string programId) => WorkoutIdPrefix + programId;

    /// <summary>The program a session row is a day of; null for a row of any other workout.</summary>
    public static string? ProgramIdOf(string? workoutId) =>
        workoutId is not null && workoutId.StartsWith(WorkoutIdPrefix, StringComparison.Ordinal)
            ? workoutId[WorkoutIdPrefix.Length..]
            : null;

    /// <summary>
    /// The row of a day that was done. Its "exercises" are the sets, so a day left after fewer
    /// than half of them counts as little as a circuit left that early. The pace is the gentlest
    /// one: the day is mostly rest between sets, and the energy Health is told is worked out from
    /// the pace.
    /// </summary>
    public static WorkoutSessionRecord RecordOf(ProgressionProgram program, ProgressionDayPlan plan, ProgressionDayRecord day)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(day);

        var seconds = (int)Math.Max(0, Math.Round((day.EndedAt.ToUniversalTime() - day.StartedAt.ToUniversalTime()).TotalSeconds));
        return new WorkoutSessionRecord
        {
            Date = day.Date,
            StartedAt = day.StartedAt.ToUniversalTime(),
            EndedAt = day.EndedAt.ToUniversalTime(),
            WorkoutId = WorkoutId(program.Id),
            Level = WorkoutLevel.Beginner,
            PlannedSeconds = seconds,
            ActiveSeconds = seconds,
            ExercisesPlanned = plan.Sets.Count,
            ExercisesDone = day.Sets.Count,
            Outcome = day.Sets.Count >= plan.Sets.Count ? WorkoutOutcome.Completed : WorkoutOutcome.EndedEarly,
            Source = WorkoutSource.Phone
        };
    }
}
