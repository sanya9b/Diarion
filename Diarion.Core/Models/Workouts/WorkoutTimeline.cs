using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Diarion.Models.Workouts;

/// <summary>What a stretch of the session asks of the person.</summary>
public enum WorkoutSegmentKind
{
    /// <summary>The "get ready" countdown before the first exercise.</summary>
    Prepare,

    Work,

    Rest
}

/// <summary>Which part of the session a segment belongs to (spec 22, D3).</summary>
public enum WorkoutSessionPart
{
    Warmup,
    Circuit,
    Stretch
}

/// <summary>What the person chooses before the start, beside the workout and the level.</summary>
public sealed record WorkoutOptions
{
    public const int DefaultDurationMinutes = 7;

    /// <summary>The time budget of the circuit, in minutes. Ignored by a workout with its own durations.</summary>
    public int DurationMinutes { get; init; } = DefaultDurationMinutes;

    /// <summary>
    /// Every exercise of the workout once, instead of the time budget. Only a workout that offers
    /// the full circle (<see cref="WorkoutDefinition.FullCircle"/>) honours it; any other is laid
    /// out by <see cref="DurationMinutes"/>, so one remembered choice can be handed to every workout.
    /// </summary>
    public bool FullCircle { get; init; }

    public bool Warmup { get; init; }

    public bool Stretch { get; init; }
}

/// <summary>One stretch of a session, placed on the session's own clock.</summary>
public sealed record WorkoutSegment
{
    public required int Index { get; init; }

    public required WorkoutSegmentKind Kind { get; init; }

    public required WorkoutSessionPart Part { get; init; }

    /// <summary>The exercise being done (work), or the one that comes next (prepare, rest).</summary>
    public required string ExerciseId { get; init; }

    /// <summary>Seconds from the start of the session.</summary>
    public required int StartSeconds { get; init; }

    public required int DurationSeconds { get; init; }

    /// <summary>For an exercise held on each side: seconds into the segment at which the side changes.</summary>
    public int? SwitchSideAtSeconds { get; init; }

    [JsonIgnore]
    public int EndSeconds => StartSeconds + DurationSeconds;
}

/// <summary>
/// A whole session laid out second by second (spec 22, R2): what the person sees before the start
/// and what the session engine walks along. It holds no clock and no state.
/// </summary>
public sealed record WorkoutTimeline
{
    public required string WorkoutId { get; init; }

    public required WorkoutLevel Level { get; init; }

    public required IReadOnlyList<WorkoutSegment> Segments { get; init; }

    /// <summary>The real length of the session, which is what the person is shown before the start.</summary>
    public required int TotalSeconds { get; init; }

    /// <summary>How many exercises the circuit holds, counting each lap of the circle.</summary>
    public required int CircuitExercises { get; init; }
}
