using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services.Database;
using Diarion.Services.Store;
using LiteDB;

namespace Diarion.Services.Workouts;

public class WorkoutService : IWorkoutService
{
    private readonly IDatabaseContext _dbContext;
    private readonly IWorkoutCatalog _catalog;
    private readonly IProfileService _profiles;
    private readonly IAccessGuard _accessGuard;

    public WorkoutService(
        IDatabaseContext dbContext,
        IWorkoutCatalog catalog,
        IProfileService profiles,
        IAccessGuard? accessGuard = null)
    {
        _dbContext = dbContext;
        _catalog = catalog;
        _profiles = profiles;
        _accessGuard = accessGuard ?? AccessGuard.Unrestricted;
    }

    private ILiteCollection<WorkoutSessionRecord> Sessions =>
        _dbContext.GetCollection<WorkoutSessionRecord>(DatabaseConstants.WorkoutSessionsCollection);

    private ILiteCollection<CustomWorkout> CustomWorkouts =>
        _dbContext.GetCollection<CustomWorkout>(DatabaseConstants.CustomWorkoutsCollection);

    private ILiteCollection<WorkoutPlanProgress> PlanRuns =>
        _dbContext.GetCollection<WorkoutPlanProgress>(DatabaseConstants.WorkoutPlanProgressCollection);

    /// <summary>
    /// Says, once a write is done, that the module's records changed (<see cref="WorkoutStoreChangedMessage"/>):
    /// the widget's snapshot is rebuilt on that word. A write that failed says nothing.
    /// </summary>
    private static async Task<T> Announcing<T>(Task<T> write)
    {
        var result = await write;
        WeakReferenceMessenger.Default.Send(new WorkoutStoreChangedMessage());
        return result;
    }

    private static async Task Announcing(Task write)
    {
        await write;
        WeakReferenceMessenger.Default.Send(new WorkoutStoreChangedMessage());
    }

    // ---- Sessions ------------------------------------------------------------

    public Task<WorkoutSessionRecord> RecordSessionAsync(WorkoutSessionResult result, WorkoutSessionContext? context = null)
    {
        _accessGuard.EnsureWritable();
        var record = WorkoutSessionRecord.From(result);
        if (context?.CustomWorkout is { } custom)
        {
            record.CustomWorkoutId = custom.Id;
            record.WorkoutName = custom.Name;
        }

        record.PlanRunId = context?.PlanRunId;
        record.PlanDayIndex = context?.PlanDayIndex;

        return Announcing(Task.Run(() =>
        {
            Sessions.Upsert(record);
            return record;
        }));
    }

    public Task SaveSessionAsync(WorkoutSessionRecord record)
    {
        _accessGuard.EnsureWritable();
        ArgumentNullException.ThrowIfNull(record);
        return Announcing(Task.Run(() => Sessions.Upsert(record)));
    }

    public Task<bool> SetRatingAsync(Guid sessionId, WorkoutRating rating)
    {
        _accessGuard.EnsureWritable();
        return Announcing(Task.Run(() =>
        {
            var record = Sessions.FindById(sessionId);
            if (record is null) return false;

            record.Rating = rating;
            return Sessions.Update(record);
        }));
    }

    public Task<WorkoutSessionRecord?> SetVitalsAsync(Guid sessionId, int? averageHeartRate, double? activeCalories)
    {
        _accessGuard.EnsureWritable();
        return Announcing(Task.Run(() =>
        {
            var record = Sessions.FindById(sessionId);
            if (record is null) return null;

            if (averageHeartRate is not null) record.AverageHeartRate = averageHeartRate;
            if (activeCalories is not null) record.ActiveCalories = activeCalories;
            Sessions.Update(record);
            return record;
        }));
    }

    public Task<bool> DeleteSessionAsync(Guid sessionId)
    {
        _accessGuard.EnsureWritable();
        return Announcing(Task.Run(() =>
        {
            // The weights lifted in the session are a row under the same id (R19) and go with it.
            _dbContext
                .GetCollection<WorkoutLoadRecord>(DatabaseConstants.WorkoutLoadsCollection)
                .Delete(sessionId);
            return Sessions.Delete(sessionId);
        }));
    }

    public Task<List<WorkoutSessionRecord>> GetSessionsAsync() => Task.Run(AllSessions);

    public Task<List<WorkoutSessionRecord>> GetSessionsAsync(DateTime from, DateTime to)
    {
        var first = from.Date;
        var last = to.Date;
        return Task.Run(() => Sessions.Find(s => s.Date >= first && s.Date <= last)
            .OrderBy(s => s.StartedAt)
            .ToList());
    }

    // ---- Built workouts ------------------------------------------------------

    public Task<List<CustomWorkout>> GetCustomWorkoutsAsync() =>
        Task.Run(() => CustomWorkouts.FindAll().OrderBy(w => w.CreatedAt).ToList());

    public Task<CustomWorkout> SaveCustomWorkoutAsync(CustomWorkout workout)
    {
        _accessGuard.EnsureWritable();
        ArgumentNullException.ThrowIfNull(workout);

        var name = (workout.Name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("A built workout needs a name.", nameof(workout));
        }

        // An id the catalogue does not have would stop the session at the start (the timeline
        // builder refuses it); a workout synced from a newer build may carry one.
        var exercises = (workout.Exercises ?? []).Where(id => _catalog.FindExercise(id) is not null).ToList();
        if (exercises.Count == 0)
        {
            throw new ArgumentException("A built workout needs at least one exercise of the catalogue.", nameof(workout));
        }

        workout.Name = name.Length > CustomWorkout.MaxNameLength ? name[..CustomWorkout.MaxNameLength] : name;
        workout.Exercises = exercises;
        workout.WorkSeconds = Math.Clamp(workout.WorkSeconds, CustomWorkout.MinWorkSeconds, CustomWorkout.MaxWorkSeconds);
        workout.RestSeconds = Math.Clamp(workout.RestSeconds, 0, CustomWorkout.MaxRestSeconds);
        workout.UpdatedAt = DateTime.UtcNow;

        return Announcing(Task.Run(() =>
        {
            CustomWorkouts.Upsert(workout);
            return workout;
        }));
    }

    public Task<bool> DeleteCustomWorkoutAsync(Guid id)
    {
        _accessGuard.EnsureWritable();
        return Announcing(Task.Run(() => CustomWorkouts.Delete(id)));
    }

    // ---- Plans ---------------------------------------------------------------

    public Task<WorkoutPlanStatus?> GetActivePlanAsync() => Task.Run(() => ActivePlan(PlanStatuses(AllSessions())));

    public Task<List<WorkoutPlanStatus>> GetPlanRunsAsync() => Task.Run(() => PlanStatuses(AllSessions()));

    public Task<WorkoutPlanStatus> StartPlanAsync(string planId, IEnumerable<DayOfWeek> trainingDays, DateTime startDate)
    {
        _accessGuard.EnsureWritable();

        var plan = _catalog.FindPlan(planId)
            ?? throw new ArgumentException($"The catalogue has no plan '{planId}'.", nameof(planId));
        var days = (trainingDays ?? []).Distinct().OrderBy(d => d).ToList();
        if (days.Count < WorkoutPlanDefinition.MinDaysPerWeek || days.Count > plan.MaxDaysPerWeek)
        {
            throw new ArgumentException(
                $"Plan '{planId}' is followed {WorkoutPlanDefinition.MinDaysPerWeek} to {plan.MaxDaysPerWeek} days a week; "
                + $"{days.Count} weekdays were given.",
                nameof(trainingDays));
        }

        var start = startDate.Date;
        return Announcing(Task.Run(() =>
        {
            var sessions = AllSessions();
            // One plan at a time: the one being followed ends where the new one begins.
            foreach (var active in PlanStatuses(sessions).Where(s => s.IsActive))
            {
                active.Run.StoppedOn = start;
                PlanRuns.Update(active.Run);
            }

            var run = new WorkoutPlanProgress
            {
                PlanId = plan.Id,
                StartDate = start,
                Schedule = new RecurrenceRule
                {
                    Kind = RecurrenceKind.Weekly,
                    DaysOfWeek = days.Select(d => (int)d).ToList(),
                    Anchor = start
                }
            };
            PlanRuns.Insert(run);
            return WorkoutPlanStatus.From(run, plan, sessions);
        }));
    }

    public Task StopPlanAsync(DateTime today)
    {
        _accessGuard.EnsureWritable();
        var day = today.Date;
        return Announcing(Task.Run(() =>
        {
            foreach (var active in PlanStatuses(AllSessions()).Where(s => s.IsActive))
            {
                active.Run.StoppedOn = day;
                PlanRuns.Update(active.Run);
            }
        }));
    }

    // ---- What is worked out --------------------------------------------------

    public async Task<WorkoutOverview> GetOverviewAsync(DateTime today)
    {
        var profile = await _profiles.GetUserProfileAsync();
        var grace = profile.GetEffectiveStreakGrace();
        var level = profile.WorkoutLevel;

        return await Task.Run(() =>
        {
            var sessions = AllSessions();
            var standing = Standing(sessions, today, grace);

            return new WorkoutOverview
            {
                Streak = standing.Streak.Current,
                BestStreak = standing.Streak.Best,
                SessionsDone = standing.SessionsDone,
                Achievements = standing.Marks,
                LevelAdvice = WorkoutLevelAdvisor.Advise(
                    sessions,
                    level,
                    // A day of a program to a result has its own numbers too, and a workout by
                    // sets its own level: how either felt says nothing about the pace of the circuits.
                    session => _catalog.FindWorkout(session.WorkoutId) is { HasOwnDurations: true }
                        || ProgressionSessions.ProgramIdOf(session.WorkoutId) is not null
                        || SetWorkoutSessions.IsOne(session)),
                ActivePlan = ActivePlan(standing.Plans)
            };
        });
    }

    public async Task<IReadOnlyList<WorkoutAchievementKind>> GetMarksEarnedByAsync(Guid sessionId, DateTime today)
    {
        var profile = await _profiles.GetUserProfileAsync();
        var grace = profile.GetEffectiveStreakGrace();

        return await Task.Run<IReadOnlyList<WorkoutAchievementKind>>(() =>
        {
            var sessions = AllSessions();
            var without = sessions.Where(s => s.Id != sessionId).ToList();
            if (without.Count == sessions.Count) return [];

            return WorkoutAchievements.NewlyEarned(
                Standing(without, today, grace).Marks, Standing(sessions, today, grace).Marks);
        });
    }

    /// <summary>What a history comes to: its streak, its sessions that count, its marks, its runs of plans.</summary>
    private sealed record HistoryStanding(
        WorkoutStreak Streak, int SessionsDone, IReadOnlyList<WorkoutAchievement> Marks, List<WorkoutPlanStatus> Plans);

    private HistoryStanding Standing(List<WorkoutSessionRecord> sessions, DateTime today, int grace)
    {
        var counted = sessions.Where(s => s.Counts).ToList();
        var plans = PlanStatuses(sessions);

        // A run whose plan this build no longer has cannot say what its days ask for; its days
        // fall back to the weekly goal.
        var periods = plans
            .Where(p => p.Plan is not null)
            .Select(p => new WorkoutSchedulePeriod(p.Run.StartDate, p.LastScheduledDay, p.Run.Schedule.IsOccurrenceOn))
            .ToList();
        var streak = WorkoutStreakCalculator.Calculate(counted.Select(s => s.Date), periods, today, grace);

        return new HistoryStanding(
            streak,
            counted.Count,
            WorkoutAchievements.Evaluate(
                counted.Count, streak.Best, plans.Count(p => p.IsCompleted), counted.Count(s => s.IsCustom)),
            plans);
    }

    private List<WorkoutSessionRecord> AllSessions() => Sessions.FindAll().OrderBy(s => s.StartedAt).ToList();

    private List<WorkoutPlanStatus> PlanStatuses(List<WorkoutSessionRecord> sessions) =>
        PlanRuns.FindAll()
            .OrderBy(r => r.StartDate).ThenBy(r => r.CreatedAt)
            .Select(r => WorkoutPlanStatus.From(r, _catalog.FindPlan(r.PlanId), sessions))
            .ToList();

    private static WorkoutPlanStatus? ActivePlan(List<WorkoutPlanStatus> plans) => plans.LastOrDefault(p => p.IsActive);
}
