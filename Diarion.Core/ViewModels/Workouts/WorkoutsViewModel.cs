using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Store;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>One of the three levels on the card before the start.</summary>
public partial class WorkoutLevelChoice : ObservableObject
{
    public WorkoutLevelChoice(WorkoutLevel level)
    {
        Level = level;
        Name = WorkoutText.LevelName(level);
    }

    public WorkoutLevel Level { get; }

    public string Name { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A length of the session on the card before the start: the full circle or a number of minutes.</summary>
public partial class WorkoutDurationChoice : ObservableObject
{
    public WorkoutDurationChoice(int minutes)
    {
        Minutes = minutes;
        Label = minutes == 0
            ? AppResources.WorkoutDurationFullCircle
            : string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutDurationMinutesFormat, minutes);
    }

    /// <summary>Zero stands for the full circle.</summary>
    public int Minutes { get; }

    public bool IsFullCircle => Minutes == 0;

    public string Label { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A past session in the short list under the card.</summary>
public sealed record WorkoutHistoryRow
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    /// <summary>The day, as "7 December".</summary>
    public required string DateText { get; init; }

    /// <summary>"8:00 · 12 of 12": the time spent and the exercises done.</summary>
    public required string Detail { get; init; }

    /// <summary>How it felt, or how it ended when it did not run to its end; empty when there is neither.</summary>
    public required string Note { get; init; }

    public bool HasNote => Note.Length > 0;
}

/// <summary>One exercise of the session in the list a person reads before the start.</summary>
public sealed record WorkoutPreviewRow
{
    /// <summary>Its place in the session, from one.</summary>
    public required int Number { get; init; }

    public required string Name { get; init; }

    /// <summary>"each side" for an exercise held on one side and then the other; empty otherwise.</summary>
    public required string Note { get; init; }

    public bool HasNote => Note.Length > 0;

    /// <summary>"Lap 2" over the first exercise of a lap, when the session goes round more than once; empty otherwise.</summary>
    public required string LapText { get; init; }

    public bool StartsLap => LapText.Length > 0;
}

/// <summary>
/// The module's own screen (spec 22, R11): the streak, the workout with the choice of level and
/// length, the way into a session and the last few sessions. In phase B it offers one workout, the
/// classic circuit; the other six arrive with their motions in phase C.
/// <para>
/// "Start" does not start: it opens the list of the exercises the session will hold as chosen, and
/// the session begins from there (the owner's word of 2026-12-07: a circuit that only says
/// "12 exercises" does not say what one is about to do).
/// </para>
/// </summary>
public partial class WorkoutsViewModel : BaseViewModel
{
    public const string FeaturedWorkoutId = "classic-circuit";

    /// <summary>How many past sessions the screen lists.</summary>
    public const int HistoryLength = 5;

    private readonly IWorkoutCatalog _catalog;
    private readonly WorkoutTimelineBuilder _builder;
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly IAccessGuard _access;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;
    private readonly WorkoutDefinition _workout;

    public WorkoutsViewModel(
        IWorkoutCatalog catalog,
        WorkoutTimelineBuilder builder,
        IWorkoutService workouts,
        IProfileService profiles,
        IAccessGuard access,
        INavigationService navigation,
        IDialogService dialogs,
        TimeProvider time)
    {
        _catalog = catalog;
        _builder = builder;
        _workouts = workouts;
        _profiles = profiles;
        _access = access;
        _navigation = navigation;
        _dialogs = dialogs;
        _time = time;

        _workout = catalog.FindWorkout(FeaturedWorkoutId)
            ?? throw new InvalidOperationException($"The catalogue has no workout '{FeaturedWorkoutId}'.");

        Title = AppResources.WorkoutsTitle;
        WorkoutName = WorkoutText.WorkoutName(_workout.Id);

        foreach (var level in Enum.GetValues<WorkoutLevel>())
        {
            Levels.Add(new WorkoutLevelChoice(level));
        }

        if (_workout.FullCircle) Durations.Add(new WorkoutDurationChoice(0));
        foreach (var minutes in catalog.Timing.DurationsMinutes)
        {
            Durations.Add(new WorkoutDurationChoice(minutes));
        }
    }

    /// <summary>Days with a workout in a row, by the schedule (spec 22, D10).</summary>
    [ObservableProperty]
    private int _streak;

    [ObservableProperty]
    private int _bestStreak;

    /// <summary>Sessions that count.</summary>
    [ObservableProperty]
    private int _sessionsDone;

    [ObservableProperty]
    private string _workoutName = string.Empty;

    /// <summary>The real length of the session as chosen, "8:00": what the person is told before the start (D2).</summary>
    [ObservableProperty]
    private string _lengthText = string.Empty;

    /// <summary>"12 exercises": how many the circuit holds at this level and length.</summary>
    [ObservableProperty]
    private string _exercisesText = string.Empty;

    public ObservableCollection<WorkoutLevelChoice> Levels { get; } = new();

    public ObservableCollection<WorkoutDurationChoice> Durations { get; } = new();

    public ObservableCollection<WorkoutHistoryRow> History { get; } = new();

    /// <summary>The exercises of the session as chosen, in the order they come: the easier or harder ones of the level included.</summary>
    public ObservableCollection<WorkoutPreviewRow> Preview { get; } = new();

    /// <summary>"30 s exercise · 10 s rest": the pace of the session as chosen.</summary>
    [ObservableProperty]
    private string _paceText = string.Empty;

    /// <summary>The list of exercises is on the screen, over the card.</summary>
    [ObservableProperty]
    private bool _isPreviewOpen;

    [ObservableProperty]
    private bool _hasHistory;

    /// <summary>Reads everything the screen shows. Called each time the screen appears: a session just ended changes all of it.</summary>
    public async Task LoadAsync()
    {
        var profile = await _profiles.GetUserProfileAsync();
        ShowChoice(profile);

        var overview = await _workouts.GetOverviewAsync(_time.GetLocalNow().Date);
        Streak = overview.Streak.Length;
        BestStreak = overview.BestStreak;
        SessionsDone = overview.SessionsDone;

        var sessions = await _workouts.GetSessionsAsync();
        History.Clear();
        foreach (var session in sessions.OrderByDescending(s => s.StartedAt).Take(HistoryLength))
        {
            History.Add(Row(session));
        }

        HasHistory = History.Count > 0;
    }

    [RelayCommand]
    private async Task SelectLevelAsync(WorkoutLevelChoice? choice)
    {
        if (choice is null || choice.IsSelected) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutLevel = choice.Level;
        await _profiles.SaveUserProfileAsync(profile);
        ShowChoice(profile);
    }

    [RelayCommand]
    private async Task SelectDurationAsync(WorkoutDurationChoice? choice)
    {
        if (choice is null || choice.IsSelected) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutFullCircle = choice.IsFullCircle;
        if (!choice.IsFullCircle) profile.WorkoutDurationMinutes = choice.Minutes;
        await _profiles.SaveUserProfileAsync(profile);
        ShowChoice(profile);
    }

    /// <summary>
    /// The button on the card: shows what the session holds. A read-only diary starts nothing and
    /// is shown why (AC7), before it is shown a list it could do nothing with.
    /// </summary>
    [RelayCommand]
    private void Start()
    {
        if (!_access.CanWrite)
        {
            WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
            return;
        }

        IsPreviewOpen = true;
    }

    [RelayCommand]
    private void ClosePreview() => IsPreviewOpen = false;

    /// <summary>
    /// Into the session, from the list. Before the very first session the person reads the health
    /// notice once (D16); declining it leaves them on the card.
    /// </summary>
    [RelayCommand]
    private async Task BeginAsync()
    {
        IsPreviewOpen = false;

        if (!_access.CanWrite)
        {
            WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
            return;
        }

        var profile = await _profiles.GetUserProfileAsync();
        if (profile.WorkoutDisclaimerAcceptedAt is null)
        {
            var agreed = await _dialogs.ShowConfirmationAsync(
                AppResources.WorkoutDisclaimerTitle,
                AppResources.WorkoutDisclaimerText,
                AppResources.WorkoutDisclaimerAccept,
                AppResources.WorkoutDisclaimerCancel);
            if (!agreed) return;

            profile.WorkoutDisclaimerAcceptedAt = _time.GetUtcNow().UtcDateTime;
            await _profiles.SaveUserProfileAsync(profile);
        }

        var launch = new WorkoutLaunch
        {
            Workout = _workout,
            Level = profile.WorkoutLevel,
            Options = OptionsOf(profile)
        };

        await _navigation.NavigateToAsync(
            WorkoutRoutes.Session,
            new Dictionary<string, object> { [WorkoutRoutes.LaunchParameter] = launch });
    }

    [RelayCommand]
    private Task OpenSettingsAsync() => _navigation.NavigateToAsync(WorkoutRoutes.Settings);

    /// <summary>
    /// What the session is laid out by: the remembered choice, brought to what this screen offers.
    /// A number of minutes that is not on offer becomes the usual seven, and the warm-up and the
    /// stretch are left out until their motions exist (phase C), whatever the profile remembers.
    /// </summary>
    private WorkoutOptions OptionsOf(UserProfile profile)
    {
        var options = profile.GetWorkoutOptions();
        return options with
        {
            DurationMinutes = _catalog.Timing.DurationsMinutes.Contains(options.DurationMinutes)
                ? options.DurationMinutes
                : WorkoutOptions.DefaultDurationMinutes,
            FullCircle = options.FullCircle && _workout.FullCircle,
            Warmup = false,
            Stretch = false
        };
    }

    private void ShowChoice(UserProfile profile)
    {
        var options = OptionsOf(profile);

        foreach (var level in Levels)
        {
            level.IsSelected = level.Level == profile.WorkoutLevel;
        }

        var selected = options.FullCircle ? 0 : options.DurationMinutes;
        foreach (var duration in Durations)
        {
            duration.IsSelected = duration.Minutes == selected;
        }

        var timeline = _builder.Build(_workout, profile.WorkoutLevel, options);
        LengthText = WorkoutText.Clock(timeline.TotalSeconds);
        ExercisesText = WorkoutText.ExerciseCount(timeline.CircuitExercises);
        ShowPreview(timeline);
    }

    /// <summary>
    /// The list before the start, read off the very timeline the session will walk: what is listed
    /// is what is done. A session that goes round the circle more than once says where each lap begins.
    /// </summary>
    private void ShowPreview(WorkoutTimeline timeline)
    {
        var work = timeline.Segments.Where(s => s.Kind == WorkoutSegmentKind.Work).ToList();
        var rest = timeline.Segments.FirstOrDefault(s => s.Kind == WorkoutSegmentKind.Rest);
        PaceText = WorkoutText.Pace(work[0].DurationSeconds, rest?.DurationSeconds ?? 0);

        var lap = _workout.Exercises.Count;
        var laps = work.Count > lap;

        Preview.Clear();
        for (var i = 0; i < work.Count; i++)
        {
            Preview.Add(new WorkoutPreviewRow
            {
                Number = i + 1,
                Name = WorkoutText.ExerciseName(work[i].ExerciseId),
                Note = work[i].SwitchSideAtSeconds is null ? string.Empty : AppResources.WorkoutPreviewEachSide,
                LapText = laps && i % lap == 0
                    ? string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutPreviewLapFormat, i / lap + 1)
                    : string.Empty
            });
        }
    }

    private static WorkoutHistoryRow Row(WorkoutSessionRecord session) => new()
    {
        Id = session.Id,
        Name = WorkoutText.SessionName(session),
        DateText = session.Date.ToString("d MMMM", AppResources.Culture ?? CultureInfo.CurrentCulture),
        Detail = WorkoutText.Clock(session.ActiveSeconds) + " · " + string.Format(
            CultureInfo.CurrentCulture, AppResources.WorkoutExercisesDoneFormat, session.ExercisesDone, session.ExercisesPlanned),
        Note = session.Outcome switch
        {
            WorkoutOutcome.Aborted => AppResources.WorkoutOutcomeAborted,
            WorkoutOutcome.EndedEarly when session.Rating == WorkoutRating.None => AppResources.WorkoutOutcomeEndedEarly,
            _ => WorkoutText.RatingName(session.Rating)
        }
    };
}
