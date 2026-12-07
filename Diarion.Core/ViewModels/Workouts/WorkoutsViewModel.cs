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

/// <summary>
/// One exercise of the session in the list a person reads before the start. Everything but the
/// picture is known when the row is made; the picture is drawn from the person's own figure and
/// may arrive a moment later.
/// </summary>
public partial class WorkoutPreviewRow : ObservableObject
{
    /// <summary>The exercise as the catalogue names it: what the figure is asked to show.</summary>
    public required string ExerciseId { get; init; }

    /// <summary>Its place in the session, from one.</summary>
    public required int Number { get; init; }

    public required string Name { get; init; }

    /// <summary>"each side" for an exercise held on one side and then the other; empty otherwise.</summary>
    public required string Note { get; init; }

    public bool HasNote => Note.Length > 0;

    /// <summary>"Lap 2" over the first exercise of a lap, when the session goes round more than once; empty otherwise.</summary>
    public required string LapText { get; init; }

    public bool StartsLap => LapText.Length > 0;

    /// <summary>The file of the small picture of the exercise; null until there is one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPicture))]
    private string? _picture;

    public bool HasPicture => Picture is not null;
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
/// <para>
/// Each row of that list has a small picture of its exercise, and a press on a row shows the figure
/// doing it (the owner's second word of the same day: a list of names alone is "too primitive").
/// The pictures are not shipped: the screen draws them from the person's own figure in the
/// person's own colours (D17) and hands them here to be kept; this class only knows which are
/// missing and which file shows which exercise.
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
    private readonly IExercisePictureStore _pictures;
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
        IExercisePictureStore pictures,
        TimeProvider time)
    {
        _catalog = catalog;
        _builder = builder;
        _workouts = workouts;
        _profiles = profiles;
        _access = access;
        _navigation = navigation;
        _dialogs = dialogs;
        _pictures = pictures;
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

    /// <summary>The row whose exercise the figure is showing, in place of the list; null while the list is read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExerciseShown), nameof(ShownExerciseId), nameof(ShownName), nameof(ShownNote),
        nameof(HasShownNote), nameof(ShownPositionText))]
    private WorkoutPreviewRow? _shownRow;

    public bool IsExerciseShown => ShownRow is not null;

    /// <summary>
    /// What the figure shows. Like the three lines below, it stays what it was after the list is
    /// back: the figure and its caption fade away as they are, and do not empty on the way out.
    /// </summary>
    public string? ShownExerciseId => (ShownRow ?? _lastShown)?.ExerciseId;

    public string ShownName => (ShownRow ?? _lastShown)?.Name ?? string.Empty;

    public string ShownNote => (ShownRow ?? _lastShown)?.Note ?? string.Empty;

    public bool HasShownNote => ShownNote.Length > 0;

    /// <summary>"5 of 12": where the exercise on show stands in the session.</summary>
    public string ShownPositionText => (ShownRow ?? _lastShown) is { } row
        ? string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutExercisesDoneFormat, row.Number, Preview.Count)
        : string.Empty;

    /// <summary>Which figure shows the exercises; null until the profile is read, and the figure loads nothing before.</summary>
    [ObservableProperty]
    private ExerciseFigure? _figure;

    /// <summary>The figure's colours as "#RRGGBB"; null leaves the colour the model carries (spec 22, D17).</summary>
    [ObservableProperty]
    private string? _skinColor;

    [ObservableProperty]
    private string? _hairColor;

    [ObservableProperty]
    private string? _shirtColor;

    [ObservableProperty]
    private string? _shortsColor;

    /// <summary>
    /// What the screen draws the small pictures on and how large, as it likes to write it
    /// ("#E9E7E1/168"). Only the screen knows the theme and the density of the display; here it is
    /// a part of what makes two pictures the same picture. Set before <see cref="LoadAsync"/>.
    /// </summary>
    public string PictureStyle { get; set; } = string.Empty;

    /// <summary>The exercises of the list that have no picture yet, each once: what the screen is to draw.</summary>
    public IReadOnlyList<string> MissingPictures =>
        Preview.Where(row => !row.HasPicture).Select(row => row.ExerciseId).Distinct().ToList();

    private WorkoutPreviewRow? _lastShown;

    [ObservableProperty]
    private bool _hasHistory;

    /// <summary>Reads everything the screen shows. Called each time the screen appears: a session just ended changes all of it.</summary>
    public async Task LoadAsync()
    {
        var profile = await _profiles.GetUserProfileAsync();
        Figure = profile.GetWorkoutFigure();
        SkinColor = profile.WorkoutSkinColor;
        HairColor = profile.WorkoutHairColor;
        ShirtColor = profile.WorkoutShirtColor;
        ShortsColor = profile.WorkoutShortsColor;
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

        ShownRow = null;
        IsPreviewOpen = true;
    }

    [RelayCommand]
    private void ClosePreview()
    {
        IsPreviewOpen = false;
        ShownRow = null;
    }

    /// <summary>A press on a row of the list: the figure shows that exercise, in place of the list.</summary>
    [RelayCommand]
    private void ShowExercise(WorkoutPreviewRow? row)
    {
        if (row is null || !IsPreviewOpen) return;

        _lastShown = row;
        ShownRow = row;
    }

    /// <summary>Back from the exercise on show to the list.</summary>
    [RelayCommand]
    private void HideExercise() => ShownRow = null;

    /// <summary>
    /// Takes the pictures the screen has drawn (PNG, by exercise), has them kept and shows them in
    /// the rows they belong to. A picture that could not be kept is not shown: the row stays as it was.
    /// </summary>
    public async Task KeepPicturesAsync(IReadOnlyDictionary<string, byte[]> pictures)
    {
        if (pictures.Count == 0) return;

        var look = Look();
        var files = await _pictures.SaveAsync(look, pictures);

        // The person may have changed the level meanwhile, and the figure hardly ever: the rows
        // are whatever is listed now, and the files are theirs only if the look is still the same.
        if (look == Look()) ShowPictures(files);
    }

    /// <summary>
    /// Into the session, from the list. Before the very first session the person reads the health
    /// notice once (D16); declining it leaves them on the card.
    /// </summary>
    [RelayCommand]
    private async Task BeginAsync()
    {
        IsPreviewOpen = false;
        ShownRow = null;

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

        ShownRow = null;
        _lastShown = null;
        Preview.Clear();
        for (var i = 0; i < work.Count; i++)
        {
            Preview.Add(new WorkoutPreviewRow
            {
                ExerciseId = work[i].ExerciseId,
                Number = i + 1,
                Name = WorkoutText.ExerciseName(work[i].ExerciseId),
                Note = work[i].SwitchSideAtSeconds is null ? string.Empty : AppResources.WorkoutPreviewEachSide,
                LapText = laps && i % lap == 0
                    ? string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutPreviewLapFormat, i / lap + 1)
                    : string.Empty
            });
        }

        ShowPictures(_pictures.Find(Look(), Preview.Select(row => row.ExerciseId).Distinct()));
    }

    private void ShowPictures(IReadOnlyDictionary<string, string> files)
    {
        foreach (var row in Preview)
        {
            if (files.TryGetValue(row.ExerciseId, out var file)) row.Picture = file;
        }
    }

    /// <summary>
    /// Everything that makes a picture what it is, as one text: the figure, its four colours, and
    /// what the screen draws it on. Another figure or another colour is another look, and the
    /// pictures of the old one are no longer shown.
    /// </summary>
    private string Look() => string.Join('|', Figure?.ToString(), SkinColor, HairColor, ShirtColor, ShortsColor, PictureStyle);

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
