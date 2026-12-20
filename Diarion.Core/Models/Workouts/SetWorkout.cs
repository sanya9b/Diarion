using System;
using System.Collections.Generic;
using System.Linq;

namespace Diarion.Models.Workouts;

/// <summary>
/// One exercise of a workout by sets: so many of it in a set, by the level. A level whose number
/// is 0 leaves the exercise out, which is how a workout gives the beginner the easier form of a
/// movement and the others the movement itself: both are listed, each for its levels, and what a
/// level lists is exactly what it does.
/// </summary>
public sealed record SetWorkoutExercise
{
    public SetWorkoutExercise(string exerciseId, int beginner, int intermediate, int advanced)
    {
        ExerciseId = exerciseId;
        Beginner = beginner;
        Intermediate = intermediate;
        Advanced = advanced;
    }

    /// <summary>The catalogue's id of the exercise.</summary>
    public string ExerciseId { get; }

    /// <summary>Repetitions, closed with "Done", or seconds, kept by the clock.</summary>
    public ProgressionUnit Unit { get; init; }

    public int Beginner { get; }

    public int Intermediate { get; }

    public int Advanced { get; }

    /// <summary>The number of one set at <paramref name="level"/>; 0 when the level leaves the exercise out.</summary>
    public int Amount(WorkoutLevel level) => level switch
    {
        WorkoutLevel.Intermediate => Intermediate,
        WorkoutLevel.Advanced => Advanced,
        _ => Beginner
    };
}

/// <summary>
/// A workout by sets (spec 22, R19; the owner's choice of 2026-12-20 for the bar and the dip
/// bars: "sets with a rest"): a few exercises one after another, each of them in several sets of
/// so many, with a rest after every set. The person keeps the pace: a set is closed with "Done".
/// The level is the workout's own kind's (the owner, the same day: a level for the bar that
/// leaves the pace of the circuits alone) and gives the numbers and, for the beginner, the
/// easier forms.
/// </summary>
/// <remarks>
/// Names and words are not here: they live in the resources in both languages, keyed by
/// <see cref="Id"/> like the names of the catalogue's workouts, so an id here is never one of
/// theirs. The workouts are not in the catalogue file: that file is a contract with the watch app,
/// which has no screen of sets yet.
/// </remarks>
public sealed record SetWorkout
{
    /// <summary>How many sets every exercise is done in (the owner, 2026-12-20: three).</summary>
    public const int SetsPerExercise = 3;

    /// <summary>The rest between two sets of one exercise.</summary>
    public const int RestBetweenSetsSeconds = 60;

    /// <summary>The rest before another exercise: longer, there is a way to walk and a grip to change.</summary>
    public const int RestBetweenExercisesSeconds = 90;

    public required string Id { get; init; }

    /// <summary>What the workout needs: the kind it stands under. None of its exercises asks for more.</summary>
    public required WorkoutEquipment Equipment { get; init; }

    /// <summary>The exercises in the order they are done; a level does those whose number for it is not 0.</summary>
    public required IReadOnlyList<SetWorkoutExercise> Exercises { get; init; }

    /// <summary>
    /// The warm-up before the workout, by the catalogue's ids: moves for what the workout works
    /// (the owner, 2026-12-20: every program has its own). Done only when the person asks.
    /// </summary>
    public IReadOnlyList<string> Warmup { get; init; } = [];

    /// <summary>
    /// The exercise the card of the workout pictures, when it is not the first one: two workouts
    /// that begin with the same movement would otherwise stand side by side under one picture.
    /// One that every level does, so that the card never shows what the person will not do.
    /// </summary>
    public string? Cover { get; init; }

    /// <summary>The exercises <paramref name="level"/> does, in order.</summary>
    public IReadOnlyList<SetWorkoutExercise> ExercisesAt(WorkoutLevel level) =>
        Exercises.Where(exercise => exercise.Amount(level) > 0).ToList();

    /// <summary>The exercise the card pictures at <paramref name="level"/>: the cover, or the first one the level does.</summary>
    public string CoverAt(WorkoutLevel level) =>
        Cover ?? ExercisesAt(level).Select(exercise => exercise.ExerciseId).FirstOrDefault() ?? string.Empty;
}

/// <summary>
/// The workouts by sets the app has. On the bar and the dip bars the first three, as the owner
/// took them on 2026-12-20: one of everything, one that pulls, one that pushes, each with the
/// trunk at its end.
/// </summary>
public static class SetWorkouts
{
    public const string BarBasics = "bar-basics";
    public const string BarPullCore = "bar-pull-core";
    public const string BarPushCore = "bar-push-core";

    public static IReadOnlyList<SetWorkout> All { get; } =
    [
        new()
        {
            Id = BarBasics,
            Equipment = WorkoutEquipment.BarAndDips,
            Exercises =
            [
                // Someone who does next to no pull-ups pulls under the dip bars, heels on the floor.
                new("pull-up", 0, 5, 10),
                new("inverted-row", 8, 0, 0),
                // And dips from the floor until the bars carry them.
                new("bar-dip", 0, 6, 12),
                new("floor-dips", 8, 0, 0),
                new("hanging-knee-raise", 6, 10, 15),
                new("dead-hang", 15, 30, 45) { Unit = ProgressionUnit.Seconds }
            ],
            // Shoulders and arms, and the reach overhead a hang begins from.
            Warmup = ["march-arm-swings", "shoulder-circles", "big-arm-circles", "overhead-reach-breath"]
        },
        new()
        {
            Id = BarPullCore,
            Equipment = WorkoutEquipment.BarAndDips,
            Exercises =
            [
                new("pull-up", 0, 5, 10),
                new("inverted-row", 8, 10, 15),
                new("hanging-knee-raise", 6, 10, 15),
                new("dead-hang", 15, 30, 45) { Unit = ProgressionUnit.Seconds }
            ],
            // It begins like the workout above it at every level; the knees to the chest are its own.
            Cover = "hanging-knee-raise",
            // Shoulders, and the sides of the trunk a hang pulls long.
            Warmup = ["shoulder-circles", "big-arm-circles", "overhead-reach-breath", "side-bends"]
        },
        new()
        {
            Id = BarPushCore,
            Equipment = WorkoutEquipment.BarAndDips,
            Exercises =
            [
                new("bar-dip", 0, 6, 12),
                new("floor-dips", 8, 0, 0),
                // From the knees until the push-up itself goes ten times.
                new("push-up", 0, 10, 15),
                new("knee-push-up", 8, 0, 0),
                new("hanging-knee-raise", 6, 10, 15),
                new("plank", 20, 40, 60) { Unit = ProgressionUnit.Seconds }
            ],
            // Shoulders and elbows, and the chest that opens at the bottom of a dip.
            Warmup = ["march-arm-swings", "arm-circles", "shoulder-circles", "torso-twists"]
        }
    ];

    public static SetWorkout? Find(string? id) => All.FirstOrDefault(workout => workout.Id == id);

    /// <summary>The workouts of one kind, in the app's order.</summary>
    public static IReadOnlyList<SetWorkout> Of(WorkoutEquipment equipment) =>
        All.Where(workout => workout.Equipment == equipment).ToList();
}

/// <summary>One set of a workout by sets, as a level lays it out.</summary>
public sealed record SetWorkoutSet
{
    public required string ExerciseId { get; init; }

    public required ProgressionUnit Unit { get; init; }

    /// <summary>Repetitions or seconds.</summary>
    public required int Planned { get; init; }

    /// <summary>Which exercise of the workout the set is of, counted from one.</summary>
    public required int ExerciseNumber { get; init; }

    /// <summary>Which set of that exercise, counted from one.</summary>
    public required int Number { get; init; }

    /// <summary>How many sets that exercise has.</summary>
    public required int Of { get; init; }

    /// <summary>The rest after the set; 0 after the last one of the workout.</summary>
    public int RestSeconds { get; init; }
}

/// <summary>A workout by sets laid out for a level: every set of it, in order.</summary>
public sealed record SetWorkoutPlan
{
    public required string WorkoutId { get; init; }

    public required WorkoutLevel Level { get; init; }

    public required IReadOnlyList<SetWorkoutSet> Sets { get; init; }

    /// <summary>How many exercises the level does.</summary>
    public required int ExerciseCount { get; init; }

    /// <summary>
    /// About how long the sets and the rests take, in seconds: said before the start, and an
    /// estimate only, since the person keeps the pace.
    /// </summary>
    public required int EstimatedSeconds { get; init; }
}
