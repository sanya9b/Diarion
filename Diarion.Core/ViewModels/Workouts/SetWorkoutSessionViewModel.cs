using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Diagnostics;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Store;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>
/// A workout by sets (spec 22, R19) on the screen of sets: the exercises the level of the bar
/// does, one after another, each in its sets, every set closed with "Done" and none of them open.
/// It begins with the workout's own warm-up and ends with the module's stretch when the person
/// asked for them: the answers they give for every workout of the module.
/// <para>
/// An exercise done with weights carries its weight (the owner's "weight with history",
/// 2026-12-20): the screen starts from what the exercise was last done with, and the weight of
/// every set that had one is written beside the session.
/// </para>
/// </summary>
[QueryProperty(nameof(WorkoutId), WorkoutRoutes.SetWorkoutParameter)]
public partial class SetWorkoutSessionViewModel : SetSessionViewModel
{
    /// <summary>How long the end of a workout waits for Health to take it.</summary>
    public TimeSpan HealthPatience { get; init; } = TimeSpan.FromSeconds(3);

    private readonly IWorkoutCatalog _catalog;
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly ICrashReporter? _crashReporter;
    private readonly IWorkoutHabitMarker? _habitMarker;
    private readonly IWorkoutHealthWriter? _health;
    private readonly IWorkoutLoadService? _loads;

    private SetWorkoutPlan? _plan;

    public SetWorkoutSessionViewModel(
        IWorkoutCatalog catalog,
        IWorkoutService workouts,
        IProfileService profiles,
        IWorkoutCuePlayer cues,
        IUiTimer timer,
        IScreenAwakeService screen,
        INavigationService navigation,
        IDialogService dialogs,
        TimeProvider time,
        ICrashReporter? crashReporter = null,
        IWorkoutHabitMarker? habitMarker = null,
        IWorkoutHealthWriter? health = null,
        IWorkoutLoadService? loads = null)
        : base(profiles, cues, timer, screen, navigation, dialogs, time)
    {
        _catalog = catalog;
        _workouts = workouts;
        _profiles = profiles;
        _crashReporter = crashReporter;
        _habitMarker = habitMarker;
        _health = health;
        _loads = loads;
    }

    /// <summary>Which workout (<see cref="SetWorkout.Id"/>); set by the navigation before the screen appears.</summary>
    public string? WorkoutId { get; set; }

    /// <summary>The workout as the person's level of the bar lays it out; null for an id the app does not have.</summary>
    protected override async Task<SetSessionScript?> ReadAsync()
    {
        if (SetWorkouts.Find(WorkoutId) is not { } workout) return null;

        var profile = await _profiles.GetUserProfileAsync();
        var plan = SetWorkoutPlanner.Plan(workout, profile.WorkoutBarLevel);
        _plan = plan;

        // What every exercise was last done with: the weight its first set starts from.
        var last = _loads is null
            ? new Dictionary<string, double>()
            : WorkoutLoads.LastWeights(await _loads.GetAllAsync());

        return new SetSessionScript
        {
            Title = WorkoutText.WorkoutName(workout.Id),
            Warmup = workout.Warmup,
            Stretch = profile.IsWorkoutStretchEnabled ? SetWorkoutText.Stretch(_catalog) : [],
            StretchMoveSeconds = _catalog.Timing.BlockSegmentSeconds,
            Steps = plan.Sets
                .Select(set => new SetSessionStep
                {
                    ExerciseId = set.ExerciseId,
                    Unit = set.Unit,
                    Planned = set.Planned,
                    RestSeconds = set.RestSeconds,
                    Stage = SetWorkoutText.Stage(set, plan.ExerciseCount),
                    Weighted = IsWeighted(set.ExerciseId),
                    Barbell = _catalog.FindExercise(set.ExerciseId)?.Barbell == true,
                    WeightKg = last.TryGetValue(set.ExerciseId, out var kg) ? kg : null
                })
                .ToList()
        };
    }

    /// <summary>An exercise of the kind with weights is done with one in the hands; a plank beside it is not.</summary>
    private bool IsWeighted(string exerciseId) =>
        _loads is not null && _catalog.FindExercise(exerciseId)?.Equipment == WorkoutEquipment.Weights;

    /// <summary>
    /// Writes the workout as the row of the diary it is: what the streak, the habit of the day,
    /// the statistics and Health read. Null when nothing could be written.
    /// </summary>
    protected override async Task<IDictionary<string, object>?> RecordAsync(
        IReadOnlyList<int> done, DateTimeOffset startedAt, DateTimeOffset endedAt)
    {
        if (_plan is null || done.Count == 0) return null;

        try
        {
            var session = SetWorkoutSessions.RecordOf(_plan, done.Count, startedAt, endedAt);
            await _workouts.SaveSessionAsync(session);
            await SaveWeightsAsync(session, done);

            // A workout that counts is physical activity: the habit of the day is ticked (never throws).
            if (_habitMarker is not null) await _habitMarker.MarkAsync(session);

            // And it goes to Health when the person allowed that (never throws).
            if (_health is not null)
            {
                await Task.WhenAny(_health.WriteAsync(session), Task.Delay(HealthPatience, Time));
            }

            return new Dictionary<string, object> { [WorkoutRoutes.SessionParameter] = session };
        }
        catch (ReadOnlyAccessException)
        {
            // The subscription lapsed while the workout ran: the screen before the start refuses, not this one.
            return null;
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("SetWorkoutSession.Record (survived)", ex);
            return null;
        }
    }

    /// <summary>
    /// The weights of the sets, beside the session that is already written. Never throws: a
    /// weight that could not be kept does not take the workout's row and its summary away.
    /// </summary>
    private async Task SaveWeightsAsync(WorkoutSessionRecord session, IReadOnlyList<int> done)
    {
        if (_loads is null || _plan is null) return;

        try
        {
            if (WorkoutLoads.RecordOf(session, _plan.Sets, done, DoneWeights) is { } weights)
            {
                await _loads.SaveAsync(weights);
            }
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("SetWorkoutSession.Weights (survived)", ex);
        }
    }
}
