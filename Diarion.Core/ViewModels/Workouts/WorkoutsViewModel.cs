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

/// <summary>The three leaves of the module's screen, switched like "Notes / Planner" on the home screen.</summary>
public enum WorkoutsTab
{
    /// <summary>The workouts on offer and the person's own, and the way into a session.</summary>
    Programs,

    /// <summary>The exercises the figure can show, by difficulty.</summary>
    Exercises,

    /// <summary>Every session done.</summary>
    History
}

/// <summary>
/// One of the workouts on offer: a shipped one or one the person built. Its card carries a picture,
/// the figure in one exercise of the workout, so that the row of workouts is not a row of words.
/// </summary>
public partial class WorkoutProgramChoice : ObservableObject
{
    public WorkoutProgramChoice(WorkoutDefinition workout, string name, CustomWorkout? custom = null)
    {
        Workout = workout;
        Name = name;
        Custom = custom;
        ExerciseId = workout.Cover ?? workout.Exercises[0];
        _exercisesText = WorkoutText.ExerciseCount(workout.Exercises.Count);
    }

    public WorkoutDefinition Workout { get; }

    /// <summary>The built workout behind the card; null for a shipped one.</summary>
    public CustomWorkout? Custom { get; }

    public bool IsCustom => Custom is not null;

    public string Name { get; }

    /// <summary>The exercise whose picture stands for the workout.</summary>
    public string ExerciseId { get; }

    /// <summary>"12 exercises": how many a session of it lists as things are chosen now, the moves of a warm-up among them.</summary>
    [ObservableProperty]
    private string _exercisesText;

    /// <summary>How long a session of it takes as things are chosen now, "8:00".</summary>
    [ObservableProperty]
    private string _lengthText = string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPicture))]
    private string? _picture;

    public bool HasPicture => Picture is not null;
}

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

/// <summary>
/// The module's own screen (spec 22, R11), in three leaves (the owner's word of 2026-12-08: the list
/// of exercises and the history of sessions apart, "like the notebook and the planner in the main
/// menu"): the workouts with the way into a session, the library of exercises, the history.
/// <para>
/// The first leaf holds the week in hand and the streak, the workouts on offer (those the catalogue
/// features, whose every exercise the figure can show, and the ones the person built) and the card
/// of the workout in hand. Which one is in hand is remembered with the rest of the choice.
/// </para>
/// <para>
/// There is no length to choose (the owner's word of 2026-12-08): a workout is its exercises once,
/// in its order, and the level is the pace they are done at. That pace stands on the card beside
/// the time it adds up to, so that a higher level reads as what it is: longer work on the same
/// exercises. A workout with a pace of its own (the 20/10 intervals, a built one) has no level to
/// choose.
/// </para>
/// <para>
/// "Start" does not start: it opens the list of the exercises the session will hold as chosen, and
/// the session begins from there (the owner's word of 2026-12-07: a circuit that only says
/// "12 exercises" does not say what one is about to do). That list is also where the warm-up is
/// offered (the owner's word of 2026-12-08): switched on, its moves stand first in the list, under
/// their own heading, and the length says so.
/// </para>
/// <para>
/// Every exercise the screen lists has a small picture, and a press on one shows the figure doing
/// it (the owner's word of 2026-12-07: a list of names alone is "too primitive"). The pictures are
/// not shipped: the screen draws them from the person's own figure in the person's own colours
/// (D17) and hands them here to be kept; this class only knows which are missing and which file
/// shows which exercise.
/// </para>
/// <para>
/// The screen can be opened with an intent (<see cref="WorkoutRoutes.IntentParameter"/>): the
/// day's block opens it for today's workout of the plan, and then the list of that workout is up
/// as soon as the screen has read what it shows. The widget's link asks the same, and when the
/// screen is already in front the asking is handed to it where it stands (R13).
/// </para>
/// </summary>
[QueryProperty(nameof(Intent), WorkoutRoutes.IntentParameter)]
public partial class WorkoutsViewModel : BaseViewModel
{
    private readonly IWorkoutCatalog _catalog;
    private readonly WorkoutTimelineBuilder _builder;
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly IAccessGuard _access;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IExercisePictureStore _pictures;
    private readonly TimeProvider _time;
    private readonly List<WorkoutProgramChoice> _shipped = new();
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    private WorkoutProgramChoice _program;
    private ExerciseRow? _lastShown;
    private readonly HashSet<string> _answeredIntents = new(StringComparer.Ordinal);
    private WorkoutPlanStatus? _plan;
    private DateTime _today;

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

        Title = AppResources.WorkoutsTitle;

        foreach (var workout in catalog.FeaturedWorkouts)
        {
            var choice = new WorkoutProgramChoice(workout, WorkoutText.WorkoutName(workout.Id));
            _shipped.Add(choice);
            Programs.Add(choice);
        }

        foreach (var level in Enum.GetValues<WorkoutLevel>())
        {
            Levels.Add(new WorkoutLevelChoice(level));
        }

        foreach (var section in ExerciseLibrary.Sections(catalog))
        {
            Library.Add(section);
        }

        IsWarmupOffered = catalog.HasWarmup;
        IsStretchOffered = catalog.HasStretch;

        // Until the profile says which: the first on offer.
        _program = _shipped[0];
        ShowWorkout();
    }

    // ---- The leaves ----------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProgramsTab), nameof(IsExercisesTab), nameof(IsHistoryTab))]
    private WorkoutsTab _tab;

    public bool IsProgramsTab => Tab == WorkoutsTab.Programs;

    public bool IsExercisesTab => Tab == WorkoutsTab.Exercises;

    public bool IsHistoryTab => Tab == WorkoutsTab.History;

    [RelayCommand]
    private void SelectTab(WorkoutsTab tab) => Tab = tab;

    // ---- The first leaf: the week, the workouts, the one in hand -----------------

    /// <summary>Days with a workout in a row, by the schedule (spec 22, D10).</summary>
    [ObservableProperty]
    private int _streak;

    [ObservableProperty]
    private int _bestStreak;

    /// <summary>Sessions that count.</summary>
    [ObservableProperty]
    private int _sessionsDone;

    /// <summary>The seven days of the week in hand: which of them had a workout.</summary>
    public ObservableCollection<WorkoutWeekDay> Week { get; } = new();

    /// <summary>True while a plan is being followed (spec 22, phase D).</summary>
    [ObservableProperty]
    private bool _isFollowingPlan;

    /// <summary>The first line of the plan's card: what the card is for, or the plan and how far it has got.</summary>
    [ObservableProperty]
    private string _planTitle = AppResources.WorkoutPlanTitle;

    /// <summary>Its second line: what a plan is, today's workout of the plan, or when the next one falls.</summary>
    [ObservableProperty]
    private string _planLine = AppResources.WorkoutPlanCardAbout;

    /// <summary>True when a workout of the plan waits to be done today: the card offers to start it.</summary>
    [ObservableProperty]
    private bool _isPlanDue;

    /// <summary>
    /// On the list a session begins from: "By the plan: workout 5 of 12", when the session about
    /// to begin is the plan's; empty otherwise.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlanNote))]
    private string _planNote = string.Empty;

    public bool HasPlanNote => PlanNote.Length > 0;

    /// <summary>The workouts on offer: the shipped ones, then the person's own in the order they were made.</summary>
    public ObservableCollection<WorkoutProgramChoice> Programs { get; } = new();

    [ObservableProperty]
    private string _workoutName = string.Empty;

    /// <summary>One line on what the workout in hand is; empty when it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWorkoutAbout))]
    private string _workoutAbout = string.Empty;

    public bool HasWorkoutAbout => WorkoutAbout.Length > 0;

    /// <summary>The workout in hand is one the person built: it can be changed.</summary>
    [ObservableProperty]
    private bool _isCustomWorkout;

    /// <summary>False for a workout with a pace of its own: the level does not shape it.</summary>
    [ObservableProperty]
    private bool _isLevelChoiceShown = true;

    /// <summary>The real length of the session as chosen, "8:00": what the person is told before the start (D2).</summary>
    [ObservableProperty]
    private string _lengthText = string.Empty;

    /// <summary>
    /// "12 exercises": how many the session lists as chosen. The moves of the warm-up count, as
    /// they do in the list's numbers and in the session's own "1 of 16".
    /// </summary>
    [ObservableProperty]
    private string _exercisesText = string.Empty;

    public ObservableCollection<WorkoutLevelChoice> Levels { get; } = new();

    /// <summary>"30 s exercise · 10 s rest": the pace of the session as chosen, which is what a level is.</summary>
    [ObservableProperty]
    private string _paceText = string.Empty;

    // ---- The list before the start, and the exercise on show -----------------------

    /// <summary>
    /// The exercises of the session as chosen, in the order they come: the moves of the warm-up
    /// when it is on, and the easier or harder ones of the level.
    /// </summary>
    public ObservableCollection<WorkoutPreviewRow> Preview { get; } = new();

    /// <summary>True when the figure can show every move of the warm-up: only then is there one to offer.</summary>
    public bool IsWarmupOffered { get; }

    /// <summary>The person's answer to the offer, remembered with the rest of the choice.</summary>
    [ObservableProperty]
    private bool _isWarmupOn;

    /// <summary>"4 exercises · 2:00": what the warm-up is, whether or not it is on.</summary>
    [ObservableProperty]
    private string _warmupText = string.Empty;

    /// <summary>True when the figure can show every move of the stretch: only then is there one to offer.</summary>
    public bool IsStretchOffered { get; }

    /// <summary>The person's answer to the offer of a stretch after the workout, remembered like the other.</summary>
    [ObservableProperty]
    private bool _isStretchOn;

    /// <summary>"4 exercises · 2:00": what the stretch is, whether or not it is on.</summary>
    [ObservableProperty]
    private string _stretchText = string.Empty;

    /// <summary>The sheet is on the screen, over the page.</summary>
    [ObservableProperty]
    private bool _isPreviewOpen;

    /// <summary>
    /// What the sheet is: the list of a session with the way into it, or (false) one exercise of
    /// the library and nothing else.
    /// </summary>
    [ObservableProperty]
    private bool _isSessionPreview = true;

    /// <summary>The row whose exercise the figure is showing; null while a list is read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExerciseShown), nameof(ShownExerciseId), nameof(ShownName), nameof(ShownNote),
        nameof(HasShownNote), nameof(ShownPositionText))]
    private ExerciseRow? _shownRow;

    public bool IsExerciseShown => ShownRow is not null;

    /// <summary>
    /// What the figure shows. Like the three lines below, it stays what it was after the list is
    /// back: the figure and its caption fade away as they are, and do not empty on the way out.
    /// </summary>
    public string? ShownExerciseId => (ShownRow ?? _lastShown)?.ExerciseId;

    public string ShownName => (ShownRow ?? _lastShown)?.Name ?? string.Empty;

    public string ShownNote => (ShownRow ?? _lastShown)?.Note ?? string.Empty;

    public bool HasShownNote => ShownNote.Length > 0;

    /// <summary>
    /// Beside the way back: "5 of 12", where the exercise stands in the session, or for one of the
    /// library the category it stands in.
    /// </summary>
    public string ShownPositionText => (ShownRow ?? _lastShown) switch
    {
        WorkoutPreviewRow row => string.Format(
            CultureInfo.CurrentCulture, AppResources.WorkoutExercisesDoneFormat, row.Number, Preview.Count),
        ExerciseLibraryRow row => row.DifficultyName,
        _ => string.Empty
    };

    // ---- The second leaf: the library -----------------------------------------------

    /// <summary>The exercises the figure can show, by difficulty, the warm-up moves first.</summary>
    public ObservableCollection<ExerciseLibrarySection> Library { get; } = new();

    // ---- The third leaf: the history --------------------------------------------------

    /// <summary>Every session, by month, the latest first.</summary>
    public ObservableCollection<WorkoutHistoryMonth> History { get; } = new();

    [ObservableProperty]
    private bool _hasHistory;

    /// <summary>The marks (spec 22, "Досягнення"): the earned ones and how far the others are.</summary>
    public ObservableCollection<WorkoutMarkRow> Marks { get; } = new();

    /// <summary>"2 of 7": how many of the marks are earned.</summary>
    [ObservableProperty]
    private string _marksText = string.Empty;

    // ---- The figure and its pictures ------------------------------------------------------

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

    /// <summary>
    /// The exercises that have no picture yet: what the screen is to draw. Every exercise the
    /// figure can show is wanted, not only the ones of the list in hand: the workouts' cards, the
    /// library and the builder all show them, and a picture drawn once is kept.
    /// </summary>
    public IReadOnlyList<string> MissingPictures =>
        _catalog.Exercises.Where(e => e.Animated && !_files.ContainsKey(e.Id)).Select(e => e.Id).ToList();

    /// <summary>What the screen was opened for, if for more than itself; see <see cref="WorkoutRoutes.IntentParameter"/>.</summary>
    public string? Intent { get; set; }

    /// <summary>Reads everything the screen shows. Called each time the screen appears: a session just ended, or a workout just built, changes it.</summary>
    public async Task LoadAsync()
    {
        var profile = await _profiles.GetUserProfileAsync();
        Figure = profile.GetWorkoutFigure();
        SkinColor = profile.WorkoutSkinColor;
        HairColor = profile.WorkoutHairColor;
        ShirtColor = profile.WorkoutShirtColor;
        ShortsColor = profile.WorkoutShortsColor;

        _files.Clear();
        foreach (var (id, file) in _pictures.Find(Look(), _catalog.Exercises.Where(e => e.Animated).Select(e => e.Id)))
        {
            _files[id] = file;
        }

        ShowPrograms(await _workouts.GetCustomWorkoutsAsync());
        ShowChoice(profile);

        var today = _time.GetLocalNow().Date;
        var overview = await _workouts.GetOverviewAsync(today);
        _today = today;
        _plan = overview.ActivePlan;
        ShowPlan();
        Streak = overview.Streak.Length;
        BestStreak = overview.BestStreak;
        SessionsDone = overview.SessionsDone;

        Marks.Clear();
        foreach (var mark in WorkoutHistory.Marks(overview.Achievements))
        {
            Marks.Add(mark);
        }

        MarksText = string.Format(
            AppResources.Culture ?? CultureInfo.CurrentCulture,
            AppResources.WorkoutMarksProgressFormat, Marks.Count(mark => mark.IsEarned), Marks.Count);

        var sessions = await _workouts.GetSessionsAsync();
        Week.Clear();
        foreach (var day in WorkoutHistory.Week(sessions, today))
        {
            Week.Add(day);
        }

        History.Clear();
        foreach (var month in WorkoutHistory.Months(sessions))
        {
            History.Add(month);
        }

        HasHistory = History.Count > 0;

        await AnswerIntentAsync();
    }

    /// <summary>
    /// Does what the screen was opened for, once. The screen is read again each time it appears,
    /// and the session it led to brings the person back here: the same asking is not answered a
    /// second time.
    /// <para>
    /// Every asking answered is remembered, not only the last. The navigation hands the screen the
    /// asking it was opened with again on each return from a page above it; were only the last one
    /// remembered, an asking handed over since (the widget tapped while the screen was up) would
    /// make that first one look new, and the list would come up unasked: it did, after "Start the
    /// plan" (emulator, 2026-12-09).
    /// </para>
    /// </summary>
    private async Task AnswerIntentAsync()
    {
        if (Intent is not { } intent || !_answeredIntents.Add(intent)) return;

        if (WorkoutRoutes.IsPlanDayIntent(intent)) await StartPlanDayAsync();
    }

    [RelayCommand]
    private async Task SelectProgramAsync(WorkoutProgramChoice? choice)
    {
        if (choice is null || choice.IsSelected) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutId = choice.Workout.Id;
        await _profiles.SaveUserProfileAsync(profile);
        ShowChoice(profile);

        // The widget names the workout in hand when no plan says otherwise (spec 22, R13), and a
        // profile write announces nothing by itself.
        WeakReferenceMessenger.Default.Send(new WidgetRefreshRequestedMessage());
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

    /// <summary>The answer to the offer of a warm-up, given in the list before the start and kept.</summary>
    [RelayCommand]
    private async Task ToggleWarmupAsync()
    {
        if (!IsWarmupOffered) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutWarmupEnabled = !profile.IsWorkoutWarmupEnabled;
        await _profiles.SaveUserProfileAsync(profile);
        ShowChoice(profile);
    }

    /// <summary>The answer to the offer of a stretch after the workout, given in the same list and kept (D3).</summary>
    [RelayCommand]
    private async Task ToggleStretchAsync()
    {
        if (!IsStretchOffered) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutStretchEnabled = !profile.IsWorkoutStretchEnabled;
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
        if (!CanWrite()) return;

        ShownRow = null;
        IsSessionPreview = true;
        IsPreviewOpen = true;
    }

    [RelayCommand]
    private void ClosePreview()
    {
        IsPreviewOpen = false;
        ShownRow = null;
    }

    /// <summary>To the page of the plan: where one is chosen, or where the one being followed is looked at.</summary>
    [RelayCommand]
    private Task OpenPlanAsync() => _navigation.NavigateToAsync(WorkoutRoutes.Plan);

    /// <summary>
    /// Today's workout of the plan: takes it in hand and opens the list a session begins from, as
    /// "Start" does for any workout. Nothing here marks the session as the plan's: it is the
    /// plan's because it is the plan's workout on a day the plan has one waiting, however the
    /// person came to it (see <see cref="PlanContextAsync"/>).
    /// </summary>
    [RelayCommand]
    private async Task StartPlanDayAsync()
    {
        if (_plan is not { } plan || !plan.IsDueOn(_today) || plan.NextDay is not { } day) return;
        if (Programs.FirstOrDefault(p => !p.IsCustom && p.Workout.Id == day.Workout) is not { } choice) return;

        if (_access.CanWrite && !choice.IsSelected)
        {
            await SelectProgramAsync(choice);
        }

        Start();
    }

    /// <summary>A press on a row of the list before the start: the figure shows that exercise, in place of the list.</summary>
    [RelayCommand]
    private void ShowExercise(WorkoutPreviewRow? row)
    {
        if (row is null || !IsPreviewOpen || !IsSessionPreview) return;

        _lastShown = row;
        ShownRow = row;
    }

    /// <summary>A press on an exercise of the library: the sheet comes up with the figure doing it.</summary>
    [RelayCommand]
    private void ShowLibraryExercise(ExerciseLibraryRow? row)
    {
        if (row is null || IsPreviewOpen) return;

        _lastShown = row;
        IsSessionPreview = false;
        ShownRow = row;
        IsPreviewOpen = true;
    }

    /// <summary>Back from the exercise on show: to the list it was pressed in, or, from the library, off the sheet.</summary>
    [RelayCommand]
    private void HideExercise()
    {
        if (IsSessionPreview) ShownRow = null;
        else ClosePreview();
    }

    /// <summary>
    /// Takes the pictures the screen has drawn (PNG, by exercise), has them kept and shows them in
    /// the rows they belong to. A picture that could not be kept is not shown: the row stays as it was.
    /// </summary>
    public async Task KeepPicturesAsync(IReadOnlyDictionary<string, byte[]> pictures)
    {
        if (pictures.Count == 0) return;

        var look = Look();
        var files = await _pictures.SaveAsync(look, pictures);

        // The person hardly ever changes the figure meanwhile, but the files are theirs only if
        // the look is still the same.
        if (look != Look()) return;

        foreach (var (id, file) in files)
        {
            _files[id] = file;
        }

        ShowPictures();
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

        if (!CanWrite()) return;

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
            Workout = _program.Workout,
            Level = profile.WorkoutLevel,
            Options = OptionsOf(profile),
            Context = _program.Custom is { } custom
                ? new WorkoutSessionContext { CustomWorkout = custom }
                : await PlanContextAsync()
        };

        await _navigation.NavigateToAsync(
            WorkoutRoutes.Session,
            new Dictionary<string, object> { [WorkoutRoutes.LaunchParameter] = launch });
    }

    /// <summary>To the builder, for a new workout of the person's own.</summary>
    [RelayCommand]
    private Task NewWorkoutAsync() => CanWrite() ? _navigation.NavigateToAsync(WorkoutRoutes.Builder) : Task.CompletedTask;

    /// <summary>To the builder, with the built workout in hand.</summary>
    [RelayCommand]
    private Task EditWorkoutAsync()
    {
        if (_program.Custom is not { } custom || !CanWrite()) return Task.CompletedTask;

        return _navigation.NavigateToAsync(
            WorkoutRoutes.Builder,
            new Dictionary<string, object> { [WorkoutRoutes.CustomWorkoutParameter] = custom.Id.ToString() });
    }

    [RelayCommand]
    private Task OpenSettingsAsync() => _navigation.NavigateToAsync(WorkoutRoutes.Settings);

    /// <summary>
    /// The day of the plan the session about to begin does, or null. A session is the plan's when
    /// a day of the plan waits to be done today and the workout in hand is that day's workout,
    /// whether the person pressed the plan's card or picked the same workout from the row: a
    /// workout of the plan done on its day must not be lost to the plan for the way it was begun.
    /// </summary>
    private async Task<WorkoutSessionContext?> PlanContextAsync()
    {
        var plan = await _workouts.GetActivePlanAsync();
        var today = _time.GetLocalNow().Date;
        return plan is not null && plan.IsDueOn(today) && plan.NextDayIndex is { } index
            && plan.NextDay?.Workout == _program.Workout.Id
            ? new WorkoutSessionContext { PlanRunId = plan.Run.Id, PlanDayIndex = index }
            : null;
    }

    /// <summary>The plan's card, and the note on the list a session begins from.</summary>
    private void ShowPlan()
    {
        var culture = AppResources.Culture ?? CultureInfo.CurrentCulture;
        if (_plan is not { Plan: not null } plan || plan.NextDay is not { } day || plan.NextDayIndex is not { } index)
        {
            IsFollowingPlan = false;
            IsPlanDue = false;
            PlanTitle = AppResources.WorkoutPlanTitle;
            PlanLine = AppResources.WorkoutPlanCardAbout;
            PlanNote = string.Empty;
            return;
        }

        var workout = WorkoutText.WorkoutName(day.Workout);
        var due = plan.IsDueOn(_today);
        IsFollowingPlan = true;
        IsPlanDue = due;
        PlanTitle = string.Format(
            culture, AppResources.WorkoutPlanCardProgressFormat, WorkoutText.PlanName(plan.Run.PlanId), index + 1, plan.TotalDays);
        PlanLine = due
            ? string.Format(culture, AppResources.WorkoutPlanCardTodayFormat, workout)
            : string.Format(culture, AppResources.WorkoutPlanCardNextFormat, DayInWords(plan.NextTrainingDate(_today), culture), workout);
        PlanNote = due && !_program.IsCustom && _program.Workout.Id == day.Workout
            ? string.Format(culture, AppResources.WorkoutPlanNoteFormat, index + 1, plan.TotalDays)
            : string.Empty;
    }

    /// <summary>"tomorrow", or the name of the day of the week.</summary>
    private string DayInWords(DateTime? day, CultureInfo culture) =>
        day is null ? string.Empty
        : day.Value == _today.AddDays(1) ? AppResources.WorkoutPlanTomorrow
        : culture.DateTimeFormat.GetDayName(day.Value.DayOfWeek);

    /// <summary>A read-only diary changes nothing and is shown why (AC7).</summary>
    private bool CanWrite()
    {
        if (_access.CanWrite) return true;

        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
        return false;
    }

    /// <summary>
    /// What the session is laid out by: the person's choice, as far as the figure can show it. A
    /// warm-up or a stretch some move of which has no motion yet is left out, whatever the profile
    /// remembers.
    /// </summary>
    private WorkoutOptions OptionsOf(UserProfile profile) => new()
    {
        Warmup = profile.IsWorkoutWarmupEnabled && _catalog.HasWarmup,
        Stretch = profile.IsWorkoutStretchEnabled && _catalog.HasStretch
    };

    /// <summary>
    /// The row of workouts: the shipped ones as they are, then the built ones as the diary has
    /// them now. A built workout this build cannot lay out (an exercise from a newer catalogue) is
    /// not offered.
    /// </summary>
    private void ShowPrograms(IEnumerable<CustomWorkout> built)
    {
        var chosen = _program.Workout.Id;
        Programs.Clear();
        foreach (var choice in _shipped)
        {
            Programs.Add(choice);
        }

        foreach (var custom in built)
        {
            if (custom.Exercises.Count == 0 || custom.Exercises.Any(id => _catalog.FindExercise(id) is null)) continue;

            Programs.Add(new WorkoutProgramChoice(custom.ToDefinition(), custom.Name, custom));
        }

        // The cards were made anew: the one in hand is the one with the same workout, if it is still there.
        _program = Programs.FirstOrDefault(p => p.Workout.Id == chosen) ?? _shipped[0];
    }

    /// <summary>The card of the workout in hand: its name, its line, and whether a level shapes it.</summary>
    private void ShowWorkout()
    {
        WorkoutName = _program.Name;
        WorkoutAbout = _program.IsCustom ? string.Empty : WorkoutText.WorkoutAbout(_program.Workout.Id);
        IsCustomWorkout = _program.IsCustom;
        IsLevelChoiceShown = !_program.Workout.HasOwnDurations;
    }

    private void ShowChoice(UserProfile profile)
    {
        // A remembered workout this build no longer offers, or a built one since removed, is the first on offer again.
        _program = Programs.FirstOrDefault(p => p.Workout.Id == profile.WorkoutId) ?? _shipped[0];
        ShowWorkout();

        var options = OptionsOf(profile);
        foreach (var program in Programs)
        {
            program.IsSelected = ReferenceEquals(program, _program);
            var session = _builder.Build(program.Workout, profile.WorkoutLevel, options);
            program.LengthText = WorkoutText.Clock(session.TotalSeconds);
            program.ExercisesText = WorkoutText.ExerciseCount(Listed(session));
        }

        foreach (var level in Levels)
        {
            level.IsSelected = level.Level == profile.WorkoutLevel;
        }

        IsWarmupOn = options.Warmup;
        var rules = _catalog.Timing;
        WarmupText = WorkoutText.ExerciseCount(Math.Max(1, rules.BlockSeconds / rules.BlockSegmentSeconds)) + " · " +
                     WorkoutText.Clock(rules.BlockSeconds);

        // The two blocks are of one measure: as many moves, as long.
        IsStretchOn = options.Stretch;
        StretchText = WarmupText;

        var timeline = _builder.Build(_program.Workout, profile.WorkoutLevel, options);
        LengthText = WorkoutText.Clock(timeline.TotalSeconds);
        ExercisesText = WorkoutText.ExerciseCount(Listed(timeline));
        ShowPreview(timeline);

        // Whether the workout in hand is today's of the plan changes with the workout in hand.
        ShowPlan();
    }

    /// <summary>How many exercises a session lists: every stretch of work, whichever part of the session it is in.</summary>
    private static int Listed(WorkoutTimeline timeline) =>
        timeline.Segments.Count(segment => segment.Kind == WorkoutSegmentKind.Work);

    /// <summary>
    /// The list before the start, read off the very timeline the session will walk: what is listed
    /// is what is done.
    /// </summary>
    private void ShowPreview(WorkoutTimeline timeline)
    {
        var work = timeline.Segments.Where(s => s.Kind == WorkoutSegmentKind.Work).ToList();
        var circuit = work.Where(s => s.Part == WorkoutSessionPart.Circuit).ToList();
        var rest = timeline.Segments.FirstOrDefault(s => s.Kind == WorkoutSegmentKind.Rest && s.Part == WorkoutSessionPart.Circuit);
        PaceText = WorkoutText.Pace(circuit[0].DurationSeconds, rest?.DurationSeconds ?? 0);

        // A session of one part needs no headings; one with a warm-up says where each part begins.
        var parts = work.Select(s => s.Part).Distinct().Count();

        ShownRow = null;
        _lastShown = null;
        Preview.Clear();
        for (var i = 0; i < work.Count; i++)
        {
            var first = i == 0 || work[i - 1].Part != work[i].Part;
            Preview.Add(new WorkoutPreviewRow
            {
                ExerciseId = work[i].ExerciseId,
                Number = i + 1,
                Name = WorkoutText.ExerciseName(work[i].ExerciseId),
                Note = NoteOf(work[i]),
                Header = parts > 1 && first ? PartName(work[i].Part) : string.Empty
            });
        }

        ShowPictures();
    }

    private static string PartName(WorkoutSessionPart part) => part switch
    {
        WorkoutSessionPart.Warmup => WorkoutText.GroupName(ExerciseGroup.Warmup),
        WorkoutSessionPart.Stretch => WorkoutText.GroupName(ExerciseGroup.Stretch),
        _ => AppResources.WorkoutPreviewPartWorkout
    };

    /// <summary>What a row says under the name: the part of the body, and "each side" where the side changes halfway.</summary>
    private string NoteOf(WorkoutSegment segment)
    {
        var exercise = _catalog.Exercise(segment.ExerciseId);

        // Under the heading of the warm-up or the stretch the group would say the heading again.
        var group = segment.Part == WorkoutSessionPart.Circuit && exercise.Group != ExerciseGroup.Warmup
            ? WorkoutText.GroupName(exercise.Group)
            : string.Empty;
        if (segment.SwitchSideAtSeconds is null) return group;

        return group.Length > 0 ? group + " · " + AppResources.WorkoutPreviewEachSide : AppResources.WorkoutPreviewEachSide;
    }

    /// <summary>Puts the kept pictures into every row and card that shows an exercise.</summary>
    private void ShowPictures()
    {
        // A row whose picture is of another look loses it: the file is gone with that look.
        foreach (var row in Preview)
        {
            row.Picture = _files.GetValueOrDefault(row.ExerciseId);
        }

        foreach (var row in Library.SelectMany(section => section.Rows))
        {
            row.Picture = _files.GetValueOrDefault(row.ExerciseId);
        }

        foreach (var program in Programs)
        {
            program.Picture = _files.GetValueOrDefault(program.ExerciseId);
        }
    }

    /// <summary>
    /// Everything that makes a picture what it is, as one text: the figure, its four colours, and
    /// what the screen draws it on. Another figure or another colour is another look, and the
    /// pictures of the old one are no longer shown.
    /// </summary>
    private string Look() => ExercisePictureLook.Of(Figure, SkinColor, HairColor, ShirtColor, ShortsColor, PictureStyle);
}
