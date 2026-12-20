using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Diarion.Diagnostics;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Store;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>
/// A day of a program to a result (spec 22, R18) on the screen of sets: the sets the rule lays
/// out for the day, of one exercise, the last of them open. When the person asked for a warm-up
/// (the one answer they give for every workout of the module; the owner, 2026-12-20), the day
/// begins with the program's own.
/// </summary>
[QueryProperty(nameof(ProgramId), WorkoutRoutes.ProgramParameter)]
public partial class ProgressionSessionViewModel : SetSessionViewModel
{
    /// <summary>How long the end of a day waits for Health to take the workout.</summary>
    public TimeSpan HealthPatience { get; init; } = TimeSpan.FromSeconds(3);

    private readonly IProgressionService _progressions;
    private readonly IWorkoutService _workouts;
    private readonly ICrashReporter? _crashReporter;
    private readonly IWorkoutHabitMarker? _habitMarker;
    private readonly IWorkoutHealthWriter? _health;

    private ProgressionStatus? _status;
    private ProgressionDayPlan? _plan;

    public ProgressionSessionViewModel(
        IProgressionService progressions,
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
        IWorkoutHealthWriter? health = null)
        : base(profiles, cues, timer, screen, navigation, dialogs, time)
    {
        _progressions = progressions;
        _workouts = workouts;
        _crashReporter = crashReporter;
        _habitMarker = habitMarker;
        _health = health;
    }

    /// <summary>Which program; set by the navigation before the screen appears.</summary>
    public string? ProgramId { get; set; }

    /// <summary>The day that is due, as the rule lays it out; null when the program is not being followed.</summary>
    protected override async Task<SetSessionScript?> ReadAsync()
    {
        var status = await _progressions.GetStatusAsync(ProgramId ?? string.Empty);
        var plan = status is null ? null : ProgressionPlanner.Plan(status);
        if (status is null || plan is null) return null;

        _status = status;
        _plan = plan;

        var program = status.Program;
        return new SetSessionScript
        {
            Title = ProgressionText.Name(program.Id),
            Warmup = program.Warmup,
            Steps = plan.Sets
                .Select((set, index) => new SetSessionStep
                {
                    ExerciseId = plan.ExerciseId,
                    Unit = program.Unit,
                    Planned = set.Planned,
                    Open = set.Open,
                    RestSeconds = set.RestSeconds,
                    Stage = plan.Kind == ProgressionDayKind.Test
                        ? AppResources.WorkoutProgressionTestTitle
                        : string.Format(AppResources.WorkoutProgressionSetOf, index + 1, plan.Sets.Count)
                })
                .ToList()
        };
    }

    /// <summary>
    /// Writes the day, and with it the workout of the diary it is: the row the streak, the habit
    /// of the day, the statistics and Health read. Null when nothing could be written.
    /// </summary>
    protected override async Task<IDictionary<string, object>?> RecordAsync(
        IReadOnlyList<int> done, DateTimeOffset startedAt, DateTimeOffset endedAt)
    {
        if (_status?.Run is not { } run || _plan is null || done.Count == 0) return null;

        try
        {
            var result = await _progressions.RecordDayAsync(run.Id, _plan, done, startedAt, endedAt);
            if (result.Day is null) return null;

            var session = ProgressionSessions.RecordOf(_status.Program, _plan, result.Day);
            await _workouts.SaveSessionAsync(session);
            await _progressions.LinkSessionAsync(result.Day.Id, session.Id);

            // A workout that counts is physical activity: the habit of the day is ticked (never throws).
            if (_habitMarker is not null) await _habitMarker.MarkAsync(session);

            // And it goes to Health when the person allowed that (never throws).
            if (_health is not null)
            {
                await Task.WhenAny(_health.WriteAsync(session), Task.Delay(HealthPatience, Time));
            }

            return new Dictionary<string, object>
            {
                [WorkoutRoutes.SessionParameter] = session,
                [WorkoutRoutes.ProgressionParameter] = result
            };
        }
        catch (ReadOnlyAccessException)
        {
            // The subscription lapsed while the day ran: the screen before the start refuses, not this one.
            return null;
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("ProgressionSession.Record (survived)", ex);
            return null;
        }
    }
}
