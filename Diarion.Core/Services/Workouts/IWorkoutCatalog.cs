using System.Collections.Generic;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// The exercises, workouts and plans the app ships with (spec 22, R1). Read once from a file inside
/// the app, never from the network, and already checked: everything a workout or a plan names exists.
/// </summary>
public interface IWorkoutCatalog
{
    int SchemaVersion { get; }

    /// <summary>Every exercise, variants included, in the order of the spec's table.</summary>
    IReadOnlyList<ExerciseDefinition> Exercises { get; }

    /// <summary>
    /// The exercises a person may look through and build a workout from, in the order of the
    /// spec's table: those the figure can show, without the forms that exist only as somebody's
    /// easier or harder variant.
    /// </summary>
    IReadOnlyList<ExerciseDefinition> LibraryExercises { get; }

    IReadOnlyList<WorkoutDefinition> Workouts { get; }

    /// <summary>
    /// The workouts the module's screen offers as ready programs, in its order: those whose every
    /// exercise the figure can already show. Never empty.
    /// </summary>
    IReadOnlyList<WorkoutDefinition> FeaturedWorkouts { get; }

    IReadOnlyList<WorkoutPlanDefinition> Plans { get; }

    /// <summary>
    /// The kinds of workouts by what they need, in the order the screen names them: the ones the
    /// app has and the ones still to come. Never empty: what needs no equipment is always there.
    /// </summary>
    IReadOnlyList<WorkoutEquipmentKind> Kinds { get; }

    WorkoutTimingRules Timing { get; }

    /// <summary>The exercises of the optional warm-up, in order.</summary>
    IReadOnlyList<string> WarmupExercises { get; }

    /// <summary>The exercises of the optional stretch, in order.</summary>
    IReadOnlyList<string> StretchExercises { get; }

    /// <summary>True when the figure can show every move of the warm-up: only then is a warm-up offered.</summary>
    bool HasWarmup { get; }

    /// <summary>True when the figure can show every move of the stretch.</summary>
    bool HasStretch { get; }

    WorkoutLevelTiming TimingFor(WorkoutLevel level);

    /// <summary>The exercise with this id; throws for an id the catalogue does not have.</summary>
    ExerciseDefinition Exercise(string id);

    ExerciseDefinition? FindExercise(string id);

    WorkoutDefinition? FindWorkout(string id);

    WorkoutPlanDefinition? FindPlan(string id);
}
