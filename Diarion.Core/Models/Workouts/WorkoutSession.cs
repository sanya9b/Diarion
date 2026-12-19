using System;
using System.Collections.Generic;

namespace Diarion.Models.Workouts;

public enum WorkoutSessionPhase
{
    NotStarted,
    Running,
    Paused,

    /// <summary>The session reached its end, or the person chose to finish it.</summary>
    Finished,

    /// <summary>The person broke the session off.</summary>
    Aborted
}

/// <summary>What the voice and the sounds are told about (spec 22, D4, R3).</summary>
public enum WorkoutCueKind
{
    SegmentStarted,

    /// <summary>A prepare or a rest has begun: name the exercise that follows.</summary>
    NextExercise,

    /// <summary>Half of an exercise of the circuit has passed.</summary>
    Halfway,

    /// <summary>An exercise held on each side has reached its change of side; said instead of "halfway".</summary>
    SwitchSide,

    /// <summary>Three, two and one second before a segment ends.</summary>
    Countdown,

    SegmentEnded,

    /// <summary>The whole session has run to its end.</summary>
    Finished
}

/// <summary>One thing to say or to sound, placed on the session's own clock.</summary>
public sealed record WorkoutCue
{
    public required WorkoutCueKind Kind { get; init; }

    /// <summary>The segment the cue belongs to; one past the last segment for <see cref="WorkoutCueKind.Finished"/>.</summary>
    public required int SegmentIndex { get; init; }

    public string? ExerciseId { get; init; }

    /// <summary>3, 2 or 1 for a countdown.</summary>
    public int? Count { get; init; }

    /// <summary>Seconds from the start of the session, pauses not counted.</summary>
    public required int AtSeconds { get; init; }
}

/// <summary>
/// Where a session stands right now: everything a screen, a Live Activity or a watch face draws.
/// Plain numbers and names only, so it can be written as JSON for code that is not C#.
/// </summary>
public sealed record WorkoutSessionState
{
    public required WorkoutSessionPhase Phase { get; init; }

    /// <summary>-1 before the start.</summary>
    public required int SegmentIndex { get; init; }

    public WorkoutSegment? Segment { get; init; }

    public double SegmentElapsedSeconds { get; init; }

    public double SegmentRemainingSeconds { get; init; }

    /// <summary>Seconds on the session's clock: pauses do not count, a skipped stretch does.</summary>
    public double PositionSeconds { get; init; }

    public double RemainingSeconds { get; init; }

    /// <summary>True once an exercise held on each side has passed its change of side.</summary>
    public bool IsSecondSide { get; init; }

    /// <summary>The exercise of the next work segment after this one; null when none is left.</summary>
    public string? NextExerciseId { get; init; }

    /// <summary>When the session ends if nothing is paused or skipped from now on; null unless it is running.</summary>
    public DateTimeOffset? ProjectedEnd { get; init; }
}

/// <summary>A stretch a session stood still at the person's word, from the pause to the going on.</summary>
public readonly record struct WorkoutPause(DateTimeOffset From, DateTimeOffset To);

/// <summary>What a session leaves behind when it ends, for the record of the day.</summary>
public sealed record WorkoutSessionResult
{
    /// <summary>
    /// The session's own id, and the id of its record in the diary. Known from the session's
    /// start: a watch that follows the session names it by this (spec 22, R17).
    /// </summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    public required string WorkoutId { get; init; }

    public required WorkoutLevel Level { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required DateTimeOffset EndedAt { get; init; }

    /// <summary>False when the person broke the session off.</summary>
    public required bool Completed { get; init; }

    /// <summary>True when the person finished before the session had run to its end.</summary>
    public required bool EndedEarly { get; init; }

    public required int PlannedSeconds { get; init; }

    /// <summary>The time actually spent: pauses and skipped stretches are not in it.</summary>
    public required int ActiveSeconds { get; init; }

    /// <summary>Work segments done to their end.</summary>
    public required int ExercisesDone { get; init; }

    public required int ExercisesPlanned { get; init; }

    /// <summary>
    /// The pauses inside the session, in order. Not kept in the diary: Health is told of them, so
    /// that the workout there is as long as the time spent (spec 22, R16).
    /// </summary>
    public IReadOnlyList<WorkoutPause> Pauses { get; init; } = [];
}
