using System;
using System.Globalization;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;

namespace Diarion.Services.Workouts;

/// <summary>
/// The names of exercises, workouts, plans, levels and groups in the app's language (spec 22, R1).
/// The catalogue holds ids only, because the watch reads the same file; the words live in the
/// resources, one key per id, and a test keeps the two in step in both languages.
/// </summary>
public static class WorkoutText
{
    public const string ExerciseKeyPrefix = "WorkoutCatalogExercise";
    public const string WorkoutKeyPrefix = "WorkoutCatalogWorkout";
    public const string PlanKeyPrefix = "WorkoutCatalogPlan";
    public const string LevelKeyPrefix = "WorkoutLevel";
    public const string GroupKeyPrefix = "WorkoutGroup";

    public static string ExerciseName(string? exerciseId) => Lookup(ExerciseKeyPrefix, exerciseId);

    /// <summary>The name of a workout the app ships with. A built workout carries its own name.</summary>
    public static string WorkoutName(string? workoutId) => Lookup(WorkoutKeyPrefix, workoutId);

    public static string PlanName(string? planId) => Lookup(PlanKeyPrefix, planId);

    public static string LevelName(WorkoutLevel level) => Lookup(LevelKeyPrefix, level.ToString());

    public static string GroupName(ExerciseGroup group) => Lookup(GroupKeyPrefix, group.ToString());

    /// <summary>
    /// The name a recorded session is shown under: the name a built workout had that day, which the
    /// record keeps, or the shipped workout's name in today's language.
    /// </summary>
    public static string SessionName(WorkoutSessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return string.IsNullOrWhiteSpace(session.WorkoutName) ? WorkoutName(session.WorkoutId) : session.WorkoutName;
    }

    /// <summary>The resource key of an id: <c>jumping-jacks</c> under <c>WorkoutCatalogExercise</c> is <c>WorkoutCatalogExerciseJumpingJacks</c>.</summary>
    public static string ResourceKey(string prefix, string id)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(id);

        var key = new System.Text.StringBuilder(prefix, prefix.Length + id.Length);
        var startOfWord = true;
        foreach (var ch in id)
        {
            if (ch == '-')
            {
                startOfWord = true;
                continue;
            }

            key.Append(startOfWord ? char.ToUpperInvariant(ch) : ch);
            startOfWord = false;
        }

        return key.ToString();
    }

    /// <summary>
    /// An id the resources do not know is shown as it is: a record restored from a newer build must
    /// still read as something, and the test keeps every id of this build's catalogue named.
    /// </summary>
    private static string Lookup(string prefix, string? id)
    {
        if (string.IsNullOrEmpty(id)) return string.Empty;

        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        var name = AppResources.ResourceManager.GetString(ResourceKey(prefix, id), culture);
        return string.IsNullOrEmpty(name) ? id : name;
    }
}
