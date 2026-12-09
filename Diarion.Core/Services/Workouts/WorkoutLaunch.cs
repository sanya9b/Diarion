using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// Everything a session starts with, chosen on the screen before the start and handed to the
/// session screen whole (spec 22, D2, D3).
/// </summary>
public sealed record WorkoutLaunch
{
    public required WorkoutDefinition Workout { get; init; }

    public required WorkoutLevel Level { get; init; }

    public required WorkoutOptions Options { get; init; }

    /// <summary>Where the session comes from: a built workout, a day of a plan. Null for a shipped workout done on its own.</summary>
    public WorkoutSessionContext? Context { get; init; }

    /// <summary>The name the session goes under: a built workout's own, a shipped one's in the app's language.</summary>
    public string Name => Context?.CustomWorkout is { } custom ? custom.Name : WorkoutText.WorkoutName(Workout.Id);
}

/// <summary>The routes of the module's screens and the names of what is handed between them.</summary>
public static class WorkoutRoutes
{
    public const string Module = "Workouts";
    public const string Session = "WorkoutSession";
    public const string Summary = "WorkoutSummary";
    public const string Settings = "WorkoutSettings";
    public const string Builder = "WorkoutBuilder";
    public const string Plan = "WorkoutPlan";

    /// <summary>A <see cref="WorkoutLaunch"/> for the session screen.</summary>
    public const string LaunchParameter = "Launch";

    /// <summary>The <see cref="WorkoutSessionRecord"/> just written, for the screen that asks how it went.</summary>
    public const string SessionParameter = "Session";

    /// <summary>The id of the built workout the builder is to change, as text; without it the builder starts a new one.</summary>
    public const string CustomWorkoutParameter = "CustomWorkoutId";
}
