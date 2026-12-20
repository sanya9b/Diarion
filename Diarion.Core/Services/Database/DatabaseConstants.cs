namespace Diarion.Services.Database;

public static class DatabaseConstants
{
    public const string EntriesCollection = "entries";
    public const string TodosCollection = "todos";
    public const string HabitDefinitionsCollection = "habit_definitions";
    public const string HarmfulHabitTrackersCollection = "harmful_habit_trackers";
    public const string ReadingTrackerBooksCollection = "reading_tracker_books";
    public const string HappyMomentsCollection = "happy_moments";
    public const string GoodDeedsCollection = "good_deeds";
    public const string ProfileCollection = "profile";
    public const string WishlistCollection = "wishlist_entries";
    public const string FinanceCollection = "finance_transactions";
    public const string NotesCollection = "Notes";
    public const string BudgetsCollection = "budgets";
    public const string AccountsCollection = "finance_accounts";
    public const string TransfersCollection = "finance_transfers";
    public const string RecurringTransactionsCollection = "finance_recurring";
    public const string GuidedPromptsCollection = "guided_prompts";
    public const string CycleLogsCollection = "cycle_logs";
    public const string RecurringTasksCollection = "todo_recurring";
    public const string WorkoutSessionsCollection = "workout_sessions";
    public const string CustomWorkoutsCollection = "custom_workouts";
    public const string WorkoutPlanProgressCollection = "workout_plan_progress";

    /// <summary>The runs of the programs to a result (spec 22, R18): which program, from which day.</summary>
    public const string ProgressionRunsCollection = "progression_runs";

    /// <summary>The days done in those runs, each with the result of every set.</summary>
    public const string ProgressionDaysCollection = "progression_days";

    /// <summary>The weights lifted in the workouts by sets (spec 22, R19): a row per session that had one.</summary>
    public const string WorkoutLoadsCollection = "workout_loads";

    /// <summary>What Apple Health measured, a row per day (spec 23). Not in the copy in iCloud.</summary>
    public const string HealthDaysCollection = "health_days";

    /// <summary>Body measurements typed by the person, a row per day (spec 24, step D).</summary>
    public const string BodyMeasurementsCollection = "body_measurements";

    /// <summary>
    /// The photos of the diary, whatever they belong to (spec 24, step E): a row per photo with its
    /// small picture, and the picture itself in a collection of its own, read only when it is opened.
    /// </summary>
    public const string PhotosCollection = "photos";
    public const string PhotoFilesCollection = "photo_files";
}
