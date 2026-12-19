using System;
using LiteDB;

namespace Diarion.Models.Workouts;

/// <summary>How a session ended.</summary>
public enum WorkoutOutcome
{
    /// <summary>It ran to its end.</summary>
    Completed,

    /// <summary>The person chose "finish" before the end.</summary>
    EndedEarly,

    /// <summary>The person broke it off.</summary>
    Aborted
}

/// <summary>The one tap after a session: easy, just right or hard (spec 22, D5).</summary>
public enum WorkoutRating
{
    /// <summary>Not asked or skipped.</summary>
    None,
    Easy,
    JustRight,
    Hard
}

/// <summary>Where a session was done.</summary>
public enum WorkoutSource
{
    Phone,
    Watch
}

/// <summary>
/// One session as the diary keeps it (spec 22, R4, D8): a row of <c>workout_sessions</c>. Written
/// once when the session ends; the rating is the only thing that changes afterwards. A session from
/// the watch arrives with the id the watch gave it, so a second delivery overwrites the first
/// instead of adding a twin (R15).
/// <para>
/// Additive only (spec 12): a new property needs a default that is right for every row written
/// before it, and an enum only ever gains members at its end.
/// </para>
/// </summary>
public class WorkoutSessionRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    private DateTime _date;

    /// <summary>
    /// The calendar day the session started on, by the clock of the place it started in: the day it
    /// shows under in the diary. A day, not an instant, so the time and the kind are stripped for
    /// the reason given in <see cref="RecurrenceRule"/>.
    /// </summary>
    public DateTime Date
    {
        get => _date;
        set => _date = DateTime.SpecifyKind(value.Date, DateTimeKind.Unspecified);
    }

    /// <summary>The instant the session started. LiteDB hands instants back in local time.</summary>
    public DateTime StartedAt { get; set; }

    public DateTime EndedAt { get; set; }

    /// <summary>The catalogue's id of the workout, or <see cref="CustomWorkout.DefinitionId"/> of a built one.</summary>
    public string WorkoutId { get; set; } = string.Empty;

    /// <summary>Set when the workout came from the builder.</summary>
    public Guid? CustomWorkoutId { get; set; }

    /// <summary>
    /// The name a built workout had on the day, so the record still reads after the workout is
    /// renamed or deleted. Null for a catalogue workout: its name comes from the resources.
    /// </summary>
    public string? WorkoutName { get; set; }

    public WorkoutLevel Level { get; set; }

    /// <summary>The length the session was laid out with, warm-up and stretch included.</summary>
    public int PlannedSeconds { get; set; }

    /// <summary>The time actually spent: pauses and skipped stretches are not in it.</summary>
    public int ActiveSeconds { get; set; }

    public int ExercisesPlanned { get; set; }

    /// <summary>Exercises done to their end; a skipped one is not among them.</summary>
    public int ExercisesDone { get; set; }

    public WorkoutOutcome Outcome { get; set; }

    public WorkoutRating Rating { get; set; }

    public WorkoutSource Source { get; set; }

    /// <summary>Beats per minute over the session, when a watch measured them.</summary>
    public int? AverageHeartRate { get; set; }

    /// <summary>Active energy of the session in kilocalories, when a watch measured it.</summary>
    public double? ActiveCalories { get; set; }

    /// <summary>The run of a plan (<see cref="WorkoutPlanProgress.Id"/>) this session was a day of.</summary>
    public Guid? PlanRunId { get; set; }

    /// <summary>Which day of that plan, counted from zero across its weeks.</summary>
    public int? PlanDayIndex { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonIgnore]
    public bool IsCustom => CustomWorkoutId is not null;

    /// <summary>
    /// Whether the session counts as a workout done: for the streak, the achievements and the day of
    /// a plan. One broken off never does (spec 22, AC5). Any other does once at least half of its
    /// exercises were done to their end, so that starting a session and skipping through it, or
    /// pressing "finish" after the first exercise, keeps no streak alive.
    /// </summary>
    [BsonIgnore]
    public bool Counts =>
        Outcome != WorkoutOutcome.Aborted && ExercisesPlanned > 0 && ExercisesDone * 2 >= ExercisesPlanned;

    /// <summary>The record of a session the engine has just ended on this phone.</summary>
    public static WorkoutSessionRecord From(WorkoutSessionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return new WorkoutSessionRecord
        {
            Id = result.Id,
            Date = result.StartedAt.ToLocalTime().DateTime,
            StartedAt = result.StartedAt.UtcDateTime,
            EndedAt = result.EndedAt.UtcDateTime,
            WorkoutId = result.WorkoutId,
            Level = result.Level,
            PlannedSeconds = result.PlannedSeconds,
            ActiveSeconds = result.ActiveSeconds,
            ExercisesPlanned = result.ExercisesPlanned,
            ExercisesDone = result.ExercisesDone,
            Outcome = !result.Completed ? WorkoutOutcome.Aborted
                : result.EndedEarly ? WorkoutOutcome.EndedEarly
                : WorkoutOutcome.Completed,
            Source = WorkoutSource.Phone
        };
    }
}
