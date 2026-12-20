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

    /// <summary>What a plan is for, keyed by the goal: "General", "Abs".</summary>
    public const string PlanGoalKeyPrefix = "WorkoutPlanGoal";

    /// <summary>One line on what the plans of a goal hold, keyed like the goal's name.</summary>
    public const string PlanGoalAboutKeyPrefix = "WorkoutPlanGoalAbout";

    /// <summary>What a kind of workouts needs, keyed by the equipment: "None", "Weights".</summary>
    public const string EquipmentKeyPrefix = "WorkoutEquipment";

    /// <summary>One line on what a kind of workouts holds, keyed like the kind's name.</summary>
    public const string EquipmentAboutKeyPrefix = "WorkoutEquipmentAbout";
    public const string LevelKeyPrefix = "WorkoutLevel";
    public const string GroupKeyPrefix = "WorkoutGroup";
    public const string DifficultyKeyPrefix = "WorkoutDifficulty";

    /// <summary>One line on what a shipped workout is, keyed like its name.</summary>
    public const string AboutKeyPrefix = "WorkoutAbout";

    /// <summary>The marks of the module (spec 22, "Досягнення"), keyed by their kind.</summary>
    public const string MarkKeyPrefix = "WorkoutMark";

    public static string ExerciseName(string? exerciseId) => Lookup(ExerciseKeyPrefix, exerciseId);

    /// <summary>The name of a workout the app ships with. A built workout carries its own name.</summary>
    public static string WorkoutName(string? workoutId) =>
        ProgressionSessions.ProgramIdOf(workoutId) is { } program
            ? ProgressionText.Name(program) // a day of a program to a result goes under the program's name
            : Lookup(WorkoutKeyPrefix, workoutId);

    /// <summary>One line on what a shipped workout is; empty for a workout that has none.</summary>
    public static string WorkoutAbout(string? workoutId)
    {
        if (string.IsNullOrEmpty(workoutId)) return string.Empty;

        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        return AppResources.ResourceManager.GetString(ResourceKey(AboutKeyPrefix, workoutId), culture) ?? string.Empty;
    }

    public static string PlanName(string? planId) => Lookup(PlanKeyPrefix, planId);

    /// <summary>What a plan is for, as the choice of a plan names it: "General", "Abs".</summary>
    public static string PlanGoalName(WorkoutPlanGoal goal) => Lookup(PlanGoalKeyPrefix, goal.ToString());

    /// <summary>
    /// One line on what the plans of a goal hold more of. It says what is inside and promises
    /// nothing: no plan here was tried on anybody.
    /// </summary>
    public static string PlanGoalAbout(WorkoutPlanGoal goal) => Lookup(PlanGoalAboutKeyPrefix, goal.ToString());

    /// <summary>
    /// How long a plan lasts, in the words the general plans are named by: four weeks are "One
    /// month". The catalogue's plans are of four, eight and twelve weeks, and a test holds them to
    /// that; any other length would be said by its number of weeks.
    /// </summary>
    public static string PlanLengthName(int weeks) => weeks switch
    {
        4 => AppResources.WorkoutCatalogPlanMonth,
        8 => AppResources.WorkoutCatalogPlanTwoMonths,
        12 => AppResources.WorkoutCatalogPlanThreeMonths,
        _ => weeks.ToString(AppResources.Culture ?? CultureInfo.CurrentUICulture)
    };

    /// <summary>A kind of workouts by what they need: "No equipment", "Dumbbells and barbell".</summary>
    public static string EquipmentName(WorkoutEquipment equipment) => Lookup(EquipmentKeyPrefix, equipment.ToString());

    /// <summary>One line on what a kind of workouts holds; empty for a kind that has none.</summary>
    public static string EquipmentAbout(WorkoutEquipment equipment)
    {
        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        return AppResources.ResourceManager.GetString(EquipmentAboutKeyPrefix + equipment, culture) ?? string.Empty;
    }

    public static string LevelName(WorkoutLevel level) => Lookup(LevelKeyPrefix, level.ToString());

    public static string GroupName(ExerciseGroup group) => Lookup(GroupKeyPrefix, group.ToString());

    /// <summary>
    /// What a workout is mostly about, in the words the groups of exercises already go by: "Core",
    /// "Legs". The whole body is no group of exercises and has a word of its own.
    /// </summary>
    public static string FocusName(WorkoutFocus focus) => focus switch
    {
        WorkoutFocus.Core => GroupName(ExerciseGroup.Core),
        WorkoutFocus.Legs => GroupName(ExerciseGroup.Legs),
        WorkoutFocus.Upper => GroupName(ExerciseGroup.Upper),
        WorkoutFocus.Cardio => GroupName(ExerciseGroup.Cardio),
        _ => AppResources.WorkoutFocusWholeBody
    };

    /// <summary>The name of a category of exercises by how demanding they are: "Warm-up", "Easy", "Medium", "Hard".</summary>
    public static string DifficultyName(ExerciseDifficulty difficulty) => Lookup(DifficultyKeyPrefix, difficulty.ToString());

    /// <summary>The name of a mark: "10 workouts", "7-day streak".</summary>
    public static string MarkName(WorkoutAchievementKind kind) => Lookup(MarkKeyPrefix, kind.ToString());

    /// <summary>
    /// The name a recorded session is shown under: the name a built workout had that day, which the
    /// record keeps, or the shipped workout's name in today's language.
    /// </summary>
    public static string SessionName(WorkoutSessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return string.IsNullOrWhiteSpace(session.WorkoutName) ? WorkoutName(session.WorkoutId) : session.WorkoutName;
    }

    /// <summary>The word for how a session felt; empty for a session nobody rated.</summary>
    public static string RatingName(WorkoutRating rating) => rating switch
    {
        WorkoutRating.Easy => AppResources.WorkoutRatingEasy,
        WorkoutRating.JustRight => AppResources.WorkoutRatingJustRight,
        WorkoutRating.Hard => AppResources.WorkoutRatingHard,
        _ => string.Empty
    };

    /// <summary>"5:50 · Just right": the time a session took and how it felt; the time alone when nobody said.</summary>
    public static string SessionDetail(WorkoutSessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var felt = RatingName(session.Rating);
        return felt.Length > 0 ? Clock(session.ActiveSeconds) + " · " + felt : Clock(session.ActiveSeconds);
    }

    /// <summary>
    /// "121 BPM · 54 kcal": what the watch measured over a session (spec 22, AC9). Either alone when
    /// only one was measured, and nothing for a session nobody measured.
    /// </summary>
    public static string Measured(WorkoutSessionRecord session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        var beats = session.AverageHeartRate is { } rate
            ? string.Format(culture, AppResources.WatchHeartRateFormat, rate)
            : string.Empty;
        var energy = session.ActiveCalories is { } calories
            ? string.Format(culture, AppResources.WatchCaloriesFormat, (int)Math.Round(calories))
            : string.Empty;
        return beats.Length > 0 && energy.Length > 0 ? beats + " · " + energy : beats + energy;
    }

    /// <summary>
    /// "12 exercises" with the noun in the right form. Ukrainian has three (1 вправа, 3 вправи,
    /// 12 вправ) and picks by the last digits; any other language gets the singular for one only.
    /// </summary>
    public static string ExerciseCount(int count)
    {
        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        string form;
        if (culture.TwoLetterISOLanguageName == "uk")
        {
            var mod10 = count % 10;
            var mod100 = count % 100;
            form = mod10 == 1 && mod100 != 11 ? AppResources.WorkoutExercisesOne
                : mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14 ? AppResources.WorkoutExercisesFew
                : AppResources.WorkoutExercisesMany;
        }
        else
        {
            form = count == 1 ? AppResources.WorkoutExercisesOne : AppResources.WorkoutExercisesMany;
        }

        return string.Format(culture, form, count);
    }

    /// <summary>
    /// "30 s exercise · 10 s rest": how long each exercise is done and how long the rest between
    /// two is. A session with no rest in it says the first half only.
    /// </summary>
    public static string Pace(int workSeconds, int restSeconds)
    {
        var culture = AppResources.Culture ?? CultureInfo.CurrentUICulture;
        var work = string.Format(culture, AppResources.WorkoutPreviewWorkFormat, workSeconds);
        return restSeconds > 0
            ? work + " · " + string.Format(culture, AppResources.WorkoutPreviewRestFormat, restSeconds)
            : work;
    }

    /// <summary>A length of time as a clock shows it: 480 seconds are "8:00".</summary>
    public static string Clock(double seconds)
    {
        var whole = (int)Math.Ceiling(Math.Max(0, seconds));
        return string.Create(CultureInfo.InvariantCulture, $"{whole / 60}:{whole % 60:00}");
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
