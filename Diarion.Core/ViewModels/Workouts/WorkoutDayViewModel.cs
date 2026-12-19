using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>A workout done on the day, as the day's block names it.</summary>
public sealed record WorkoutDaySession
{
    public required string Name { get; init; }

    /// <summary>"5:50 · Just right": the time spent and how it felt; the time alone when nobody said.</summary>
    public required string Detail { get; init; }

    /// <summary>How it felt: the mark beside the words, as in the module's history.</summary>
    public WorkoutRating Rating { get; init; }

    /// <summary>"121 BPM · 54 kcal" under the name of a session the watch measured (AC9); empty for any other.</summary>
    public string Measured { get; init; } = string.Empty;

    public bool HasMeasured => Measured.Length > 0;
}

/// <summary>
/// The "Workouts" block of the day screen (spec 22, D8): today's workout of the plan while it
/// waits, and the workouts done on the day being looked at.
/// <para>
/// The block is there only when it has something to say. A person who never opened the module
/// sees no empty card in their diary; a day of rest with nothing done shows nothing; a past day
/// shows what was done on it. The plan's workout is shown on today alone: it is "today's", and on
/// any other day there is nothing to begin.
/// </para>
/// </summary>
public partial class WorkoutDayViewModel : ObservableObject
{
    private readonly IWorkoutService _workouts;
    private readonly INavigationService _navigation;
    private readonly TimeProvider _time;
    private int _load;

    public WorkoutDayViewModel(IWorkoutService workouts, INavigationService navigation, TimeProvider time)
    {
        _workouts = workouts;
        _navigation = navigation;
        _time = time;
    }

    /// <summary>True when the block is to be on the screen: switched on in the settings, and with something to show.</summary>
    [ObservableProperty]
    private bool _isVisible;

    /// <summary>True while a workout of the plan waits to be done today.</summary>
    [ObservableProperty]
    private bool _hasPlanDay;

    /// <summary>The name of the plan's workout that waits; empty when none does.</summary>
    [ObservableProperty]
    private string _planWorkout = string.Empty;

    /// <summary>True when workouts were done on the day.</summary>
    [ObservableProperty]
    private bool _hasSessions;

    /// <summary>True when both parts are shown, and a line stands between them.</summary>
    [ObservableProperty]
    private bool _hasBoth;

    /// <summary>The workouts done on the day, the earliest first. Only the ones that count: a session broken off at once is no workout of the day.</summary>
    public ObservableCollection<WorkoutDaySession> Sessions { get; } = [];

    /// <summary>
    /// Reads the day. <paramref name="shown"/> is the profile's switch of the block: switched off,
    /// nothing is read at all. Never throws: the day's diary is not to fail over this block.
    /// </summary>
    public async Task LoadAsync(DateTime day, bool shown)
    {
        // The last day asked for wins: the days of a calendar are tapped faster than they are read.
        var load = Interlocked.Increment(ref _load);

        if (!shown)
        {
            Show(null, []);
            return;
        }

        try
        {
            var date = day.Date;
            var today = _time.GetLocalNow().Date;
            var sessions = (await _workouts.GetSessionsAsync(date, date))
                .Where(session => session.Counts)
                .OrderBy(session => session.StartedAt)
                .ToList();
            var plan = date == today ? await _workouts.GetActivePlanAsync() : null;
            if (load != _load) return;

            var waiting = plan is not null && plan.IsDueOn(today) ? plan.NextDay : null;
            Show(waiting, sessions);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"The workouts of the day were not read: {ex}");
            if (load == _load) Show(null, []);
        }
    }

    private void Show(WorkoutPlanDay? waiting, IReadOnlyList<WorkoutSessionRecord> sessions)
    {
        Sessions.Clear();
        foreach (var session in sessions)
        {
            Sessions.Add(new WorkoutDaySession
            {
                Name = WorkoutText.SessionName(session),
                Detail = WorkoutText.SessionDetail(session),
                Rating = session.Rating,
                Measured = WorkoutText.Measured(session)
            });
        }

        PlanWorkout = waiting is null ? string.Empty : WorkoutText.WorkoutName(waiting.Workout);
        HasPlanDay = waiting is not null;
        HasSessions = Sessions.Count > 0;
        HasBoth = HasPlanDay && HasSessions;
        IsVisible = HasPlanDay || HasSessions;
    }

    /// <summary>To the module's screen.</summary>
    [RelayCommand]
    private Task OpenAsync() => _navigation.NavigateToAsync(WorkoutRoutes.Module);

    /// <summary>
    /// To the module's screen with today's workout of the plan in hand: the list of its exercises
    /// comes up there, as after "Start" on the plan's card. Each press is an intent of its own, so
    /// that the screen acts on it once (see <see cref="WorkoutRoutes.PlanDayIntent"/>).
    /// </summary>
    [RelayCommand]
    private Task StartAsync() => _navigation.NavigateToAsync(
        WorkoutRoutes.Module,
        new Dictionary<string, object> { [WorkoutRoutes.IntentParameter] = WorkoutRoutes.NewPlanDayIntent() });
}
