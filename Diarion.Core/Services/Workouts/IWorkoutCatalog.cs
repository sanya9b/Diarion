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

    IReadOnlyList<WorkoutDefinition> Workouts { get; }

    /// <summary>
    /// The workouts the module's screen offers as ready programs, in its order: those whose every
    /// exercise the figure can already show. Never empty.
    /// </summary>
    IReadOnlyList<WorkoutDefinition> FeaturedWorkouts { get; }

    IReadOnlyList<WorkoutPlanDefinition> Plans { get; }

    WorkoutTimingRules Timing { get; }

    /// <summary>The exercises of the optional warm-up, in order.</summary>
    IReadOnlyList<string> WarmupExercises { get; }

    /// <summary>The exercises of the optional stretch, in order.</summary>
    IReadOnlyList<string> StretchExercises { get; }

    WorkoutLevelTiming TimingFor(WorkoutLevel level);

    /// <summary>The exercise with this id; throws for an id the catalogue does not have.</summary>
    ExerciseDefinition Exercise(string id);

    ExerciseDefinition? FindExercise(string id);

    WorkoutDefinition? FindWorkout(string id);

    WorkoutPlanDefinition? FindPlan(string id);
}
