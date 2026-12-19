using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>What a session was beside what the engine knows: where it came from.</summary>
public sealed record WorkoutSessionContext
{
    /// <summary>The built workout that was done, when it was one.</summary>
    public CustomWorkout? CustomWorkout { get; init; }

    /// <summary>The run of a plan this session was a day of.</summary>
    public Guid? PlanRunId { get; init; }

    /// <summary>Which day of the plan, counted from zero across its weeks.</summary>
    public int? PlanDayIndex { get; init; }
}

/// <summary>Everything the module's screen says about the person's training, worked out in one read.</summary>
public sealed record WorkoutOverview
{
    public required StreakResult Streak { get; init; }

    public required int BestStreak { get; init; }

    /// <summary>Sessions that count (<see cref="WorkoutSessionRecord.Counts"/>).</summary>
    public required int SessionsDone { get; init; }

    public required IReadOnlyList<WorkoutAchievement> Achievements { get; init; }

    public required WorkoutLevelAdvice LevelAdvice { get; init; }

    /// <summary>The plan being followed, if there is one.</summary>
    public WorkoutPlanStatus? ActivePlan { get; init; }
}

/// <summary>
/// The diary's side of the workout module (spec 22, R4, R5): session records, built workouts and
/// runs of plans, and what is worked out from them. Every write goes through the access guard.
/// </summary>
public interface IWorkoutService
{
    /// <summary>Keeps the record of a session the engine has just ended on this phone.</summary>
    Task<WorkoutSessionRecord> RecordSessionAsync(WorkoutSessionResult result, WorkoutSessionContext? context = null);

    /// <summary>
    /// Keeps a record as it is given, replacing one with the same id: how a session from the watch
    /// arrives, and why its second delivery adds nothing (spec 22, R15).
    /// </summary>
    Task SaveSessionAsync(WorkoutSessionRecord record);

    /// <summary>Sets the "easy / just right / hard" of a session; false when there is no such session.</summary>
    Task<bool> SetRatingAsync(Guid sessionId, WorkoutRating rating);

    /// <summary>
    /// Adds what a watch measured of a session done on the phone (spec 22, R17). A measurement
    /// that is null leaves what the record has. The record as it stands now; null when there is
    /// no such session.
    /// </summary>
    Task<WorkoutSessionRecord?> SetVitalsAsync(Guid sessionId, int? averageHeartRate, double? activeCalories);

    Task<bool> DeleteSessionAsync(Guid sessionId);

    /// <summary>Every session, oldest first.</summary>
    Task<List<WorkoutSessionRecord>> GetSessionsAsync();

    /// <summary>The sessions of the calendar days from <paramref name="from"/> to <paramref name="to"/>, both included, oldest first.</summary>
    Task<List<WorkoutSessionRecord>> GetSessionsAsync(DateTime from, DateTime to);

    /// <summary>The workouts from the builder, in the order they were made.</summary>
    Task<List<CustomWorkout>> GetCustomWorkoutsAsync();

    /// <summary>
    /// Adds or replaces a built workout. The name is trimmed, exercises the catalogue does not have
    /// are dropped and the seconds are brought within bounds.
    /// </summary>
    /// <exception cref="ArgumentException">No name, or no exercise the catalogue knows.</exception>
    Task<CustomWorkout> SaveCustomWorkoutAsync(CustomWorkout workout);

    /// <summary>Removes a built workout. Sessions done with it stay, under the name it had.</summary>
    Task<bool> DeleteCustomWorkoutAsync(Guid id);

    /// <summary>The plan being followed, or null.</summary>
    Task<WorkoutPlanStatus?> GetActivePlanAsync();

    /// <summary>Every run of a plan ever begun, oldest first.</summary>
    Task<List<WorkoutPlanStatus>> GetPlanRunsAsync();

    /// <summary>
    /// Begins a plan on <paramref name="startDate"/> with the given training weekdays: from
    /// <see cref="WorkoutPlanDefinition.MinDaysPerWeek"/> of them to as many as the plan lists in a
    /// week. A plan that was being followed is left on that day.
    /// </summary>
    /// <exception cref="ArgumentException">Unknown plan, or too few or too many weekdays.</exception>
    Task<WorkoutPlanStatus> StartPlanAsync(string planId, IEnumerable<DayOfWeek> trainingDays, DateTime startDate);

    /// <summary>Leaves the plan being followed as of <paramref name="today"/>; nothing happens when there is none.</summary>
    Task StopPlanAsync(DateTime today);

    /// <summary>The streak, the marks, the offer about the level and the plan, as of <paramref name="today"/>.</summary>
    Task<WorkoutOverview> GetOverviewAsync(DateTime today);

    /// <summary>
    /// The marks a session earned: those the history holds with it and would not hold without it.
    /// Nothing for a session that does not count or is not there, and nothing for most sessions.
    /// </summary>
    Task<IReadOnlyList<WorkoutAchievementKind>> GetMarksEarnedByAsync(Guid sessionId, DateTime today);
}
