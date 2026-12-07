using System;
using System.Collections.Generic;
using System.Linq;

namespace Diarion.Services.Workouts;

/// <summary>The marks of spec 22 ("Досягнення"). Their names and pictures live in the app, keyed by this.</summary>
public enum WorkoutAchievementKind
{
    FirstWorkout,
    TenSessions,
    FiftySessions,
    HundredSessions,
    SevenDayStreak,
    ThirtyDayStreak,
    PlanCompleted,
    FirstCustomWorkout
}

/// <summary>One mark and how far the person is towards it; <see cref="Progress"/> never passes <see cref="Target"/>.</summary>
public sealed record WorkoutAchievement(WorkoutAchievementKind Kind, int Progress, int Target)
{
    public bool IsEarned => Progress >= Target;
}

/// <summary>
/// The marks worked out from the history, never stored: a session that arrives late from the watch
/// earns what it earns without a second place to keep in step. Only workouts that count are counted
/// (see <see cref="Models.Workouts.WorkoutSessionRecord.Counts"/>).
/// </summary>
public static class WorkoutAchievements
{
    /// <param name="sessionsDone">Sessions that count.</param>
    /// <param name="bestStreak">The longest streak the history holds.</param>
    /// <param name="plansCompleted">Runs of plans done to their last day.</param>
    /// <param name="customSessionsDone">Sessions that count and were a workout from the builder.</param>
    public static IReadOnlyList<WorkoutAchievement> Evaluate(
        int sessionsDone,
        int bestStreak,
        int plansCompleted,
        int customSessionsDone) =>
    [
        Mark(WorkoutAchievementKind.FirstWorkout, sessionsDone, 1),
        Mark(WorkoutAchievementKind.TenSessions, sessionsDone, 10),
        Mark(WorkoutAchievementKind.FiftySessions, sessionsDone, 50),
        Mark(WorkoutAchievementKind.HundredSessions, sessionsDone, 100),
        Mark(WorkoutAchievementKind.SevenDayStreak, bestStreak, 7),
        Mark(WorkoutAchievementKind.ThirtyDayStreak, bestStreak, 30),
        Mark(WorkoutAchievementKind.PlanCompleted, plansCompleted, 1),
        Mark(WorkoutAchievementKind.FirstCustomWorkout, customSessionsDone, 1)
    ];

    /// <summary>The marks a session has just earned: those earned after it that were not before.</summary>
    public static IReadOnlyList<WorkoutAchievementKind> NewlyEarned(
        IEnumerable<WorkoutAchievement> before,
        IEnumerable<WorkoutAchievement> after)
    {
        var had = (before ?? []).Where(a => a.IsEarned).Select(a => a.Kind).ToHashSet();
        return (after ?? []).Where(a => a.IsEarned && !had.Contains(a.Kind)).Select(a => a.Kind).ToList();
    }

    private static WorkoutAchievement Mark(WorkoutAchievementKind kind, int progress, int target) =>
        new(kind, Math.Clamp(progress, 0, target), target);
}
