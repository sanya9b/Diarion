using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Diarion.Models.Workouts;

/// <summary>The column "Група" of the exercise table in spec 22.</summary>
public enum ExerciseGroup
{
    Cardio,
    Legs,
    Upper,
    Core,
    Warmup,
    Stretch
}

/// <summary>How an exercise treats the two sides of the body.</summary>
public enum ExerciseSides
{
    /// <summary>Both sides work together.</summary>
    None,

    /// <summary>The sides take turns within the movement; nothing changes halfway.</summary>
    Alternating,

    /// <summary>One side is held, then the other: the segment is split in half and the voice says
    /// "switch sides" (spec 22, D4).</summary>
    Each
}

/// <summary>The three densities of a session (spec 22, D2). The level changes how much of the
/// promised time is work, never the promised time.</summary>
public enum WorkoutLevel
{
    Beginner,
    Intermediate,
    Advanced
}

/// <summary>Where the camera stands for an exercise: yaw 0 is the figure's front, 90 its left side.</summary>
public sealed record ExerciseCamera
{
    public double Yaw { get; init; }

    public double Pitch { get; init; }
}

/// <summary>
/// One exercise of the catalogue (spec 22, R1). Names and hints are not here: they live in the
/// resources in both languages, keyed by <see cref="Id"/>.
/// </summary>
public sealed record ExerciseDefinition
{
    public required string Id { get; init; }

    /// <summary>The number in the spec's table; 0 for a variant the library does not list on its own.</summary>
    public int Number { get; init; }

    public required ExerciseGroup Group { get; init; }

    public ExerciseSides Sides { get; init; }

    /// <summary>The exercise a beginner does instead of this one, if there is one.</summary>
    public string? Easier { get; init; }

    /// <summary>The exercise an advanced session does instead of this one, if there is one.</summary>
    public string? Harder { get; init; }

    /// <summary>The name of the motion inside the figure models.</summary>
    public required string Clip { get; init; }

    public required ExerciseCamera Camera { get; init; }

    /// <summary>No jumping and no stamping: fit for a flat with neighbours below.</summary>
    public bool Quiet { get; init; }

    /// <summary>
    /// True for a form that exists only as the easier or harder variant of another exercise: the
    /// library does not list it on its own. (Stated as the exception, so that an exercise that says
    /// nothing is an ordinary one: the generated JSON reader does not keep a default of true.)
    /// </summary>
    public bool VariantOnly { get; init; }
}

/// <summary>One row of the level table: seconds of work and of rest in the circuit.</summary>
public sealed record WorkoutLevelTiming
{
    public required WorkoutLevel Level { get; init; }

    public required int WorkSeconds { get; init; }

    public required int RestSeconds { get; init; }
}

/// <summary>The numbers of a session that do not depend on the level.</summary>
public sealed record WorkoutTimingRules
{
    /// <summary>The "get ready" countdown before the first exercise.</summary>
    public required int PrepareSeconds { get; init; }

    /// <summary>The length of the optional warm-up and of the optional stretch (spec 22, D3).</summary>
    public required int BlockSeconds { get; init; }

    /// <summary>How long one exercise of a warm-up or a stretch lasts; they follow each other without rest.</summary>
    public required int BlockSegmentSeconds { get; init; }

    /// <summary>The durations on offer, in minutes (spec 22, D2).</summary>
    public required IReadOnlyList<int> DurationsMinutes { get; init; }
}

/// <summary>The exercises of the two optional blocks, in the order they are done.</summary>
public sealed record WorkoutBlockLists
{
    public required IReadOnlyList<string> Warmup { get; init; }

    public required IReadOnlyList<string> Stretch { get; init; }
}

/// <summary>
/// A workout: an ordered circle of exercises. A catalogue workout has no durations of its own, the
/// level gives them and the chosen duration says how far round the circle the session goes. A workout
/// from the builder carries its own durations and is done once through, as written.
/// </summary>
public sealed record WorkoutDefinition
{
    public required string Id { get; init; }

    public required IReadOnlyList<string> Exercises { get; init; }

    /// <summary>The one workout the Base tier may start (spec 22, D14).</summary>
    public bool Trial { get; init; }

    /// <summary>Promised to have no jumps: a level never swaps a jumping variant into it.</summary>
    public bool Quiet { get; init; }

    /// <summary>
    /// The workout offers "the full circle" beside the durations: every exercise once, however long
    /// that takes (owner, 2026-12-07: seven minutes of the classic circuit held ten of its twelve).
    /// </summary>
    public bool FullCircle { get; init; }

    /// <summary>Own work time of a builder workout; null for a catalogue workout.</summary>
    public int? WorkSeconds { get; init; }

    /// <summary>Own rest time of a builder workout; null for a catalogue workout.</summary>
    public int? RestSeconds { get; init; }

    /// <summary>True when the workout brings its own durations instead of taking them from the level.</summary>
    [JsonIgnore]
    public bool HasOwnDurations => WorkSeconds is not null && RestSeconds is not null;
}

/// <summary>
/// One training day of a plan: which workout, and either for how long or "the full circle" of a
/// workout that offers one. A day says exactly one of the two.
/// </summary>
public sealed record WorkoutPlanDay
{
    public required string Workout { get; init; }

    /// <summary>The time budget in minutes; 0 on a day that asks for the full circle.</summary>
    public int Minutes { get; init; }

    public bool FullCircle { get; init; }

    /// <summary>What the session of this day is built with; warm-up and stretch stay the person's choice.</summary>
    public WorkoutOptions ToOptions(bool warmup, bool stretch) => new()
    {
        DurationMinutes = FullCircle ? WorkoutOptions.DefaultDurationMinutes : Minutes,
        FullCircle = FullCircle,
        Warmup = warmup,
        Stretch = stretch
    };
}

public sealed record WorkoutPlanWeek
{
    public required IReadOnlyList<WorkoutPlanDay> Days { get; init; }
}

/// <summary>A plan: weeks of training days, in order. Which weekdays they fall on is the person's choice.</summary>
public sealed record WorkoutPlanDefinition
{
    public required string Id { get; init; }

    public required IReadOnlyList<WorkoutPlanWeek> Weeks { get; init; }
}

/// <summary>
/// The catalogue file as it is written (spec 22, R1). The same file goes into the watch app, so its
/// shape is a contract with code that is not C#: additive changes only, and a new
/// <see cref="SchemaVersion"/> when an old reader could misread it.
/// </summary>
public sealed record WorkoutCatalogData
{
    public const int CurrentSchemaVersion = 1;

    public required int SchemaVersion { get; init; }

    public required IReadOnlyList<WorkoutLevelTiming> Levels { get; init; }

    public required WorkoutTimingRules Timing { get; init; }

    public required IReadOnlyList<ExerciseDefinition> Exercises { get; init; }

    public required WorkoutBlockLists Blocks { get; init; }

    public required IReadOnlyList<WorkoutDefinition> Workouts { get; init; }

    public required IReadOnlyList<WorkoutPlanDefinition> Plans { get; init; }
}
