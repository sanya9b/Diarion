using System;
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

    /// <summary>The screen of one program to a result (R18).</summary>
    public const string Progression = "WorkoutProgression";

    /// <summary>A day of such a program: its sets one after another.</summary>
    public const string ProgressionSession = "WorkoutProgressionSession";

    /// <summary>The id of the program (<see cref="ProgressionProgram.Id"/>) those two screens are of.</summary>
    public const string ProgramParameter = "ProgramId";

    /// <summary>The screen of one workout by sets, before its start (R19).</summary>
    public const string SetWorkout = "WorkoutSetWorkout";

    /// <summary>A workout by sets under way: its sets one after another.</summary>
    public const string SetWorkoutSession = "WorkoutSetWorkoutSession";

    /// <summary>The id of the workout by sets (<see cref="Models.Workouts.SetWorkout.Id"/>) those two screens are of.</summary>
    public const string SetWorkoutParameter = "SetWorkoutId";

    /// <summary>
    /// The <see cref="ProgressionDayResult"/> of a day just done, for the screen that asks how it
    /// went: handed over beside <see cref="SessionParameter"/>.
    /// </summary>
    public const string ProgressionParameter = "Progression";

    /// <summary>
    /// The statistics screen, one of the app's own tabs: its workouts tab is where the history and
    /// the marks are (the owner's word of 2026-12-09).
    /// </summary>
    public const string Statistics = "//StatisticsPage";

    /// <summary>A <see cref="WorkoutLaunch"/> for the session screen.</summary>
    public const string LaunchParameter = "Launch";

    /// <summary>The <see cref="WorkoutSessionRecord"/> just written, for the screen that asks how it went.</summary>
    public const string SessionParameter = "Session";

    /// <summary>The id of the built workout the builder is to change, as text; without it the builder starts a new one.</summary>
    public const string CustomWorkoutParameter = "CustomWorkoutId";

    /// <summary>
    /// What the module's screen is opened for, when it is opened for more than itself: the name
    /// of the thing to do, a colon, and a mark that makes this asking unlike any other. The screen
    /// acts on an intent once; the mark is how it tells a new asking from the one it has already
    /// answered, whatever the navigation hands back to it when the person returns to the screen.
    /// </summary>
    public const string IntentParameter = "Intent";

    /// <summary>Today's workout of the plan, with the list of its exercises open.</summary>
    public const string PlanDayIntent = "plan-day";

    /// <summary>A new asking for today's workout of the plan.</summary>
    public static string NewPlanDayIntent() => PlanDayIntent + ":" + Guid.NewGuid().ToString("N");

    /// <summary>True when <paramref name="intent"/> asks for today's workout of the plan.</summary>
    public static bool IsPlanDayIntent(string? intent) =>
        intent is not null
        && (intent == PlanDayIntent || intent.StartsWith(PlanDayIntent + ":", StringComparison.Ordinal));
}
