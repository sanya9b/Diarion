using System;
using System.Collections.Generic;
using System.Linq;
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

/// <summary>
/// How much an exercise asks of the body (owner, 2026-12-08: "створити рівні складності для вправ,
/// 0 категорією це розминочні вправи мають бути"). The numbers are the categories the owner named:
/// 0 is a move that loads nothing and only gets the body going or lets it down (the warm-up, the
/// stretch); 1 to 3 are the exercises proper, from the ones anybody starts with to the ones that
/// take strength or skill.
/// </summary>
public enum ExerciseDifficulty
{
    Warmup = 0,
    Easy = 1,
    Medium = 2,
    Hard = 3
}

/// <summary>The three paces of a session (spec 22, D2). A workout is the same exercises at every
/// level: a higher one works longer on each of them, so it is the longer session too.</summary>
public enum WorkoutLevel
{
    Beginner,
    Intermediate,
    Advanced
}

/// <summary>
/// What a workout or an exercise needs besides the body and the floor (owner, 2026-12-16: "види
/// тренувань закладено": without equipment now, then the bar with the dip bars, then the dumbbells
/// together with the barbell). A workout is of one kind; the kinds are told apart by this.
/// </summary>
public enum WorkoutEquipment
{
    /// <summary>Nothing: the body and the floor.</summary>
    None,

    /// <summary>A pull-up bar and dip bars.</summary>
    BarAndDips,

    /// <summary>Dumbbells and a barbell.</summary>
    Weights
}

/// <summary>
/// One kind of workouts as the catalogue lists it: what it needs, and whether the app has it yet.
/// A kind that is not available is named on the screen as coming and holds nothing to open.
/// </summary>
public sealed record WorkoutEquipmentKind
{
    public required WorkoutEquipment Equipment { get; init; }

    /// <summary>True once the app has workouts of this kind; a file that does not say means not yet.</summary>
    public bool Available { get; init; }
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

    /// <summary>How demanding the exercise is; a file that does not say is refused, not read as a warm-up.</summary>
    public required ExerciseDifficulty Difficulty { get; init; }

    public ExerciseSides Sides { get; init; }

    /// <summary>What the exercise needs besides the body and the floor. A file that does not say means nothing.</summary>
    public WorkoutEquipment Equipment { get; init; }

    /// <summary>
    /// The weight of the exercise is a barbell: one weight for both hands, the bar counted in,
    /// and it grows by a pair of plates. False for a dumbbell or a pair of them, and for an
    /// exercise without a weight.
    /// </summary>
    public bool Barbell { get; init; }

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

    /// <summary>
    /// True once the figure has the movement of this exercise. Only such an exercise is offered:
    /// in the library, in the builder, in a featured workout, in the warm-up. The page shows an
    /// exercise it has no movement for as a person standing still, which reads as a broken app
    /// (the owner saw exactly that). A test holds this flag to the figure models, both ways.
    /// </summary>
    public bool Animated { get; init; }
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

    /// <summary>
    /// The length of the optional stretch; with <see cref="BlockSegmentSeconds"/> it gives the
    /// number of moves of either block (spec 22, D3).
    /// </summary>
    public required int BlockSeconds { get; init; }

    /// <summary>How long one exercise of a stretch lasts; the exercises of a block follow each other without rest.</summary>
    public required int BlockSegmentSeconds { get; init; }

    /// <summary>
    /// How long one move of a warm-up lasts (owner, 2026-12-20: twenty seconds everywhere). A
    /// catalogue that names none warms up by the measure of the stretch.
    /// </summary>
    public int? WarmupSegmentSeconds { get; init; }

    /// <summary>How many moves a warm-up or a stretch has.</summary>
    [JsonIgnore]
    public int BlockMoves => Math.Max(1, BlockSeconds / BlockSegmentSeconds);

    /// <summary>One move of a warm-up, in seconds.</summary>
    [JsonIgnore]
    public int WarmupMoveSeconds => WarmupSegmentSeconds ?? BlockSegmentSeconds;

    /// <summary>The whole warm-up, in seconds.</summary>
    [JsonIgnore]
    public int WarmupSeconds => BlockMoves * WarmupMoveSeconds;
}

/// <summary>The exercises of the two optional blocks, in the order they are done.</summary>
public sealed record WorkoutBlockLists
{
    public required IReadOnlyList<string> Warmup { get; init; }

    public required IReadOnlyList<string> Stretch { get; init; }
}

/// <summary>
/// What a workout is mostly about: what the module's screen sorts the workouts on offer by (the
/// owner's word of 2026-12-09: the row of programs grew past what one looks through). Named by the
/// part of the body, like the groups of exercises; a workout that goes through all of them is of
/// the whole body.
/// </summary>
public enum WorkoutFocus
{
    WholeBody,
    Core,
    Legs,
    Upper,
    Cardio
}

/// <summary>
/// A workout: exercises in the order they are done, each of them once (owner, 2026-12-08: a
/// session that went round its list again to fill the minutes "does not look like a logical
/// sequence"). Most catalogue workouts have no durations of their own: the level gives them. A
/// workout with its own durations keeps its pace whatever the level: one from the builder, or a
/// catalogue program whose pace is the point of it (the 20/10 intervals).
/// </summary>
public sealed record WorkoutDefinition
{
    public required string Id { get; init; }

    public required IReadOnlyList<string> Exercises { get; init; }

    /// <summary>The one workout the Base tier may start (spec 22, D14).</summary>
    public bool Trial { get; init; }

    /// <summary>Promised to have no jumps: a level never swaps a jumping variant into it.</summary>
    public bool Quiet { get; init; }

    /// <summary>Own work time of a workout that is done as written; null for one paced by the level.</summary>
    public int? WorkSeconds { get; init; }

    /// <summary>Own rest time of a workout that is done as written; null for one paced by the level.</summary>
    public int? RestSeconds { get; init; }

    /// <summary>
    /// The exercise whose picture stands for the workout on its card; null for "the first one".
    /// One of the workout's own, and one no level swaps for another form: the card must not show
    /// what the session then leaves out.
    /// </summary>
    public string? Cover { get; init; }

    /// <summary>
    /// What the workout is mostly about. A file that does not say, and a workout a person built,
    /// is of the whole body.
    /// </summary>
    public WorkoutFocus Focus { get; init; }

    /// <summary>
    /// The kind the workout is of: what it needs. A file that does not say, and a workout a person
    /// built, needs nothing. None of its exercises asks for more than this.
    /// </summary>
    public WorkoutEquipment Equipment { get; init; }

    /// <summary>True when the workout brings its own durations instead of taking them from the level.</summary>
    [JsonIgnore]
    public bool HasOwnDurations => WorkSeconds is not null && RestSeconds is not null;
}

/// <summary>One training day of a plan: the workout done that day, once through like any other.</summary>
public sealed record WorkoutPlanDay
{
    public required string Workout { get; init; }
}

/// <summary>
/// One week of a plan: its training days, the ones that matter most first. A person who trains
/// three days a week does the first three of them, one who trains five does all five.
/// </summary>
public sealed record WorkoutPlanWeek
{
    public required IReadOnlyList<WorkoutPlanDay> Days { get; init; }
}

/// <summary>
/// What a plan is for (owner, 2026-12-09: plans "під задачу"). A goal says which programs the plan
/// holds more of and nothing about what comes of it: the general plan takes the parts of the body
/// in turn, the others lean towards cardio, the abs or the glutes.
/// </summary>
public enum WorkoutPlanGoal
{
    General,
    FatBurn,
    Abs,
    Glutes
}

/// <summary>
/// A plan: weeks of training days, in order (spec 22, D1; the scheme the owner approved on
/// 2026-12-09). How many days a week and which weekdays is the person's choice, and the plan lasts
/// its weeks whatever that number is: every week lists more days than most people will take.
/// </summary>
public sealed record WorkoutPlanDefinition
{
    /// <summary>The fewest training days a week a plan is followed with.</summary>
    public const int MinDaysPerWeek = 2;

    /// <summary>The number offered before the person picks their own.</summary>
    public const int DefaultDaysPerWeek = 3;

    public required string Id { get; init; }

    /// <summary>What the plan is for. A file that does not say means the general plan.</summary>
    public WorkoutPlanGoal Goal { get; init; }

    public required IReadOnlyList<WorkoutPlanWeek> Weeks { get; init; }

    /// <summary>The most training days a week: as many as a week lists.</summary>
    [JsonIgnore]
    public int MaxDaysPerWeek => Weeks.Count == 0 ? 0 : Weeks.Min(w => w.Days.Count);

    /// <summary>
    /// How many days a week the plan is followed with by a person who asks for
    /// <paramref name="wanted"/>: that number, within what the plan allows.
    /// </summary>
    public int DaysPerWeek(int wanted) =>
        Math.Clamp(wanted, Math.Min(MinDaysPerWeek, MaxDaysPerWeek), MaxDaysPerWeek);

    /// <summary>The training days of a week, counted from zero, for a person who trains so many days a week.</summary>
    public IReadOnlyList<WorkoutPlanDay> DaysOf(int week, int daysPerWeek) =>
        Weeks[week].Days.Take(DaysPerWeek(daysPerWeek)).ToList();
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

    /// <summary>
    /// The workouts the module's screen offers as ready programs, in its order: those whose every
    /// exercise the figure can already show. A file that names none offers its trial workout.
    /// </summary>
    public IReadOnlyList<string>? Featured { get; init; }

    /// <summary>
    /// The kinds of workouts by what they need, in the order the screen names them: the ones the
    /// app has and the ones still to come. A file that lists none has the one that needs nothing.
    /// </summary>
    public IReadOnlyList<WorkoutEquipmentKind>? Kinds { get; init; }

    public required IReadOnlyList<WorkoutPlanDefinition> Plans { get; init; }
}
