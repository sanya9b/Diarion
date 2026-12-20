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
    /// <summary>The day's workout with the way into it, the week in hand and the plan.</summary>
    Today,

    /// <summary>The workouts on offer and the person's own, sorted by what they are about.</summary>
    Programs,

    /// <summary>The exercises the figure can show, by difficulty.</summary>
    Exercises,

    /// <summary>The programs to a result, a card each (R18).</summary>
    Progressions
}

/// <summary>What the first leaf says of the day's workout.</summary>
public enum WorkoutTodayState
{
    /// <summary>No plan asks for a workout today and none was done: the workout in hand.</summary>
    InHand,

    /// <summary>A workout of the plan waits to be done today.</summary>
    PlanDue,

    /// <summary>A workout was done today, and no plan asks for another.</summary>
    Done
}

/// <summary>
/// A kind of workouts the app does not have yet (owner, 2026-12-16: the bar and the weights are
/// shown as coming, under the word "Скоро"): its name and a line on what it will hold. There is
/// nothing to press on its card and no lock on it: the plate with "Plus" already means paid.
/// </summary>
public sealed record WorkoutUpcomingKind(string Name, string About)
{
    /// <summary>What a screen reader says for the card: its two lines as one.</summary>
    public string Description => About.Length > 0 ? Name + ". " + About : Name;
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

    /// <summary>
    /// Only Plus starts it, and the person has no Plus: the card wears the mark, and a press shows
    /// what the workout holds without taking it in hand (spec 22, D14).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    private bool _isLocked;

    /// <summary>
    /// What a screen reader says for the card. The plate with "Plus" on it is a picture to the
    /// reader: without the word here, a person who cannot see the card learns that the workout is
    /// Plus's only from the button behind it.
    /// </summary>
    public string SpokenName => IsLocked ? Name + ", " + AppResources.WorkoutPlusBadge : Name;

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
/// One way to look through the workouts on offer: all of them, those about one thing, or the ones
/// the person built.
/// </summary>
public partial class WorkoutFilterChoice : ObservableObject
{
    private WorkoutFilterChoice(string name, WorkoutFocus? focus, bool own)
    {
        Name = name;
        Focus = focus;
        IsOwn = own;
    }

    public static WorkoutFilterChoice All() => new(AppResources.WorkoutFilterAll, null, false);

    public static WorkoutFilterChoice Of(WorkoutFocus focus) => new(WorkoutText.FocusName(focus), focus, false);

    public static WorkoutFilterChoice Own() => new(AppResources.WorkoutFilterOwn, null, true);

    public string Name { get; }

    /// <summary>What the shipped workouts it holds are about; null for "all" and for the person's own.</summary>
    public WorkoutFocus? Focus { get; }

    /// <summary>Holds the workouts the person built, and only those.</summary>
    public bool IsOwn { get; }

    public bool IsAll => Focus is null && !IsOwn;

    /// <summary>
    /// A built workout says nothing of what it is about, so it stands under "all" and under the
    /// person's own, and under no part of the body.
    /// </summary>
    public bool Holds(WorkoutProgramChoice program)
    {
        ArgumentNullException.ThrowIfNull(program);

        if (IsAll) return true;

        return IsOwn ? program.IsCustom : !program.IsCustom && program.Workout.Focus == Focus;
    }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// The module's own screen (spec 22, R11), in three leaves: the day, the programs, the exercises
/// (the owner's words of 2026-12-08, leaves "like the notebook and the planner in the main menu",
/// and of 2026-12-09: the screen was overloaded, so the day's workout comes first and the history
/// goes to the workouts tab of the statistics).
/// <para>
/// The first leaf is the day: one workout with the way into it, the week in hand with the streak,
/// and the plan. The workout is the plan's on a day the plan has one waiting, and otherwise the
/// one in hand, which is remembered with the rest of the choice. The figure there goes through the
/// exercises of that workout once, so the leaf shows what one is about to do before it says it.
/// </para>
/// <para>
/// The second leaf holds the workouts on offer (those the catalogue features, whose every exercise
/// the figure can show, and the ones the person built), looked through by what they are about. A
/// press on one takes it in hand and brings up the list of its exercises.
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
/// their own heading, and the length says so. The level is chosen there too, beside the other
/// things that shape the session.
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
/// <para>
/// The screen is also the showcase (D14). What only Plus opens for the person wears a mark: the
/// workouts past the trial one, and the way to the builder. Such a workout can be looked at: its
/// list comes up, and the button of the list leads to the Plus screen. It is not taken in hand
/// for that, so the day's leaf and the widget go on naming a workout the person can do. Which
/// things those are is the guard's to say (R10); nothing here knows the rule.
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
    private readonly IWorkoutAccess _gate;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IExercisePictureStore _pictures;
    private readonly WatchPoses? _watchPoses;
    private readonly TimeProvider _time;
    private readonly List<WorkoutProgramChoice> _shipped = new();
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    private WorkoutProgramChoice _program;
    private WorkoutProgramChoice _todayProgram;

    /// <summary>The workout the list is of when that is not the one in hand: one only Plus starts, looked at (D14).</summary>
    private WorkoutProgramChoice? _looked;
    private WorkoutOptions _options = new();
    private WorkoutFilterChoice _filter;
    private ExerciseLibraryFilterChoice _libraryFilter;
    private WorkoutLevel _level;
    private bool _doneToday;
    private bool _read;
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
        IWorkoutAccess gate,
        INavigationService navigation,
        IDialogService dialogs,
        IExercisePictureStore pictures,
        TimeProvider time,
        WatchPoses? watchPoses = null,
        ProgressionsViewModel? progressions = null,
        SetWorkoutsViewModel? workoutsBySets = null)
    {
        Progressions = progressions;
        WorkoutsBySets = workoutsBySets;
        _catalog = catalog;
        _builder = builder;
        _workouts = workouts;
        _profiles = profiles;
        _access = access;
        _gate = gate;
        _navigation = navigation;
        _dialogs = dialogs;
        _pictures = pictures;
        _time = time;
        _watchPoses = watchPoses;

        Title = AppResources.WorkoutsTitle;

        foreach (var workout in catalog.FeaturedWorkouts)
        {
            var choice = new WorkoutProgramChoice(workout, WorkoutText.WorkoutName(workout.Id));
            _shipped.Add(choice);
            Programs.Add(choice);
        }

        // What the workouts on offer need, and the kinds whose workouts are still to come: those
        // the catalogue names so, and one that has its exercises and its programs to a result
        // already but no workout of this leaf yet, neither a circuit nor one by sets.
        ProgramsKindName = WorkoutText.EquipmentName(catalog.Kinds.First(k => k.Available).Equipment);
        UpcomingKinds = catalog.Kinds
            .Where(k => !k.Available
                || (!catalog.FeaturedWorkouts.Any(workout => workout.Equipment == k.Equipment)
                    && !(workoutsBySets?.Has(k.Equipment) ?? false)))
            .Select(k => new WorkoutUpcomingKind(WorkoutText.EquipmentName(k.Equipment), WorkoutText.EquipmentAbout(k.Equipment)))
            .ToList();

        foreach (var level in Enum.GetValues<WorkoutLevel>())
        {
            Levels.Add(new WorkoutLevelChoice(level));
        }

        // The ways to look through the library: all of it, then each category it has.
        _libraryFilter = ExerciseLibraryFilterChoice.All();
        _libraryFilter.IsSelected = true;
        LibraryFilters.Add(_libraryFilter);
        foreach (var section in ExerciseLibrary.Sections(catalog))
        {
            Library.Add(section);
            ShownLibrary.Add(section);
            LibraryFilters.Add(ExerciseLibraryFilterChoice.Of(section.Difficulty));
        }

        // After them what needs a bar or weights, a kind under its own name.
        foreach (var section in ExerciseLibrary.KindSections(catalog))
        {
            Library.Add(section);
            ShownLibrary.Add(section);
            LibraryFilters.Add(ExerciseLibraryFilterChoice.Of(section.Equipment));
        }

        IsWarmupOffered = catalog.HasWarmup;
        IsStretchOffered = catalog.HasStretch;

        // Until the profile says which: the first on offer.
        _program = _shipped[0];
        _todayProgram = _program;
        ShowWorkout();

        // The ways to look through them: all, then each thing some shipped workout is about. The
        // person's own get theirs when there is one (see ShowPrograms).
        _filter = WorkoutFilterChoice.All();
        _filter.IsSelected = true;
        Filters.Add(_filter);
        foreach (var focus in Enum.GetValues<WorkoutFocus>())
        {
            if (_shipped.Any(p => p.Workout.Focus == focus)) Filters.Add(WorkoutFilterChoice.Of(focus));
        }

        ShowShownPrograms();
        ShowLocks();

        // The paywall gone, with Plus or without it: what is locked is read again.
        WeakReferenceMessenger.Default.Register<WorkoutsViewModel, PaywallClosedMessage>(
            this, static (screen, _) => screen.ShowLocks());
    }

    // ---- The leaves ----------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTodayTab), nameof(IsProgramsTab), nameof(IsExercisesTab), nameof(IsProgressionsTab))]
    private WorkoutsTab _tab;

    /// <summary>The fourth leaf: the programs to a result (R18). Null where nobody gave one (older tests).</summary>
    public ProgressionsViewModel? Progressions { get; }

    /// <summary>
    /// The workouts by sets (R19), under the workouts without equipment on the leaf of programs:
    /// a section for every kind that has some. Null where nobody gave the screen any.
    /// </summary>
    public SetWorkoutsViewModel? WorkoutsBySets { get; }

    public bool IsProgressionsTab => Tab == WorkoutsTab.Progressions;

    public bool IsTodayTab => Tab == WorkoutsTab.Today;

    public bool IsProgramsTab => Tab == WorkoutsTab.Programs;

    public bool IsExercisesTab => Tab == WorkoutsTab.Exercises;

    [RelayCommand]
    private void SelectTab(WorkoutsTab tab) => Tab = tab;

    // ---- The first leaf: the day's workout, the week, the plan --------------------

    /// <summary>What the leaf says of its workout: the plan's of today, one already done, or simply the one in hand.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTodayDone))]
    private WorkoutTodayState _todayState;

    /// <summary>A workout was done today: the caption wears a tick.</summary>
    public bool IsTodayDone => TodayState == WorkoutTodayState.Done;

    /// <summary>"By the plan today", "Done today" or "The workout in hand": the same words the widget says.</summary>
    [ObservableProperty]
    private string _todayCaption = AppResources.WidgetWorkoutIdle;

    [ObservableProperty]
    private string _todayName = string.Empty;

    /// <summary>One line on what the day's workout is; empty when it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTodayAbout))]
    private string _todayAbout = string.Empty;

    public bool HasTodayAbout => TodayAbout.Length > 0;

    /// <summary>The real length of a session of it as things are chosen now, "8:00".</summary>
    [ObservableProperty]
    private string _todayLengthText = string.Empty;

    /// <summary>"12 exercises": how many a session of it lists as things are chosen now.</summary>
    [ObservableProperty]
    private string _todayExercisesText = string.Empty;

    /// <summary>"Intermediate · 30 s exercise · 10 s rest"; without the level for a workout with a pace of its own.</summary>
    [ObservableProperty]
    private string _todayPaceText = string.Empty;

    /// <summary>The words on the way into the day's workout: "Start", or what a workout only Plus starts says instead (D14).</summary>
    [ObservableProperty]
    private string _todayStartText = AppResources.WorkoutStartButton;

    /// <summary>
    /// The exercises of the day's workout in their order, at the level in hand: what the figure of
    /// the leaf goes through. The workout itself, without a warm-up or a stretch: those are the
    /// same four moves around every workout and say nothing of this one.
    /// </summary>
    public ObservableCollection<WorkoutPreviewRow> TodayRows { get; } = new();

    /// <summary>The exercise the figure of the leaf is showing; null before the screen has read anything.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TourExerciseId), nameof(TourPositionText))]
    private WorkoutPreviewRow? _tourRow;

    public string? TourExerciseId => TourRow?.ExerciseId;

    /// <summary>"3 of 9": where the exercise on show stands in the day's workout.</summary>
    public string TourPositionText => TourRow is { } row
        ? string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutExercisesDoneFormat, row.Number, TodayRows.Count)
        : string.Empty;

    /// <summary>How far the plan being followed has got, from 0 to 1: its days done of all its days.</summary>
    [ObservableProperty]
    private double _planProgress;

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

    /// <summary>The ways to look through them: all, each thing a shipped workout is about, the person's own when there are any.</summary>
    public ObservableCollection<WorkoutFilterChoice> Filters { get; } = new();

    /// <summary>The way in force.</summary>
    public WorkoutFilterChoice Filter => _filter;

    /// <summary>The workouts the second leaf lists: those of <see cref="Programs"/> the filter in force holds.</summary>
    public ObservableCollection<WorkoutProgramChoice> ShownPrograms { get; } = new();

    /// <summary>What the workouts on offer need, said above them: "No equipment".</summary>
    public string ProgramsKindName { get; }

    /// <summary>The kinds of workouts that are still to come, in the catalogue's order; none can be opened.</summary>
    public IReadOnlyList<WorkoutUpcomingKind> UpcomingKinds { get; }

    public bool HasUpcomingKinds => UpcomingKinds.Count > 0;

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

    /// <summary>The words on the button of the list: "Start", or what a workout only Plus starts says instead (D14).</summary>
    [ObservableProperty]
    private string _beginText = AppResources.WorkoutStartButton;

    /// <summary>The builder is Plus's and the person has no Plus: the way to it wears the mark.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewWorkoutSpoken))]
    [NotifyPropertyChangedFor(nameof(IsSettingsLocked))]
    [NotifyPropertyChangedFor(nameof(SettingsSpoken))]
    private bool _isBuilderLocked;

    /// <summary>
    /// The settings of the module (the look of the figure, the voice, the signals, the reminder)
    /// are Plus's as the builder is, and the gear wears the same mark (the owner, 2026-12-17:
    /// without Plus «Класичне коло» is done as it comes; its level, warm-up and stretch stay open).
    /// </summary>
    public bool IsSettingsLocked => IsBuilderLocked;

    /// <summary>What a screen reader says for the gear: its words, and the mark when it wears one.</summary>
    public string SettingsSpoken => IsSettingsLocked
        ? AppResources.WorkoutSettingsOpen + ", " + AppResources.WorkoutPlusBadge
        : AppResources.WorkoutSettingsOpen;

    /// <summary>What a screen reader says for the way to the builder: its words, and the mark when it wears one.</summary>
    public string NewWorkoutSpoken => IsBuilderLocked
        ? AppResources.WorkoutsNewWorkout + ", " + AppResources.WorkoutPlusBadge
        : AppResources.WorkoutsNewWorkout;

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

    // ---- The third leaf: the library ------------------------------------------------

    /// <summary>The exercises the figure can show, by difficulty, the warm-up moves first.</summary>
    public ObservableCollection<ExerciseLibrarySection> Library { get; } = new();

    /// <summary>The ways to look through it: all, then each category it has, in the order of the list.</summary>
    public ObservableCollection<ExerciseLibraryFilterChoice> LibraryFilters { get; } = new();

    /// <summary>The way in force.</summary>
    public ExerciseLibraryFilterChoice LibraryFilter => _libraryFilter;

    /// <summary>A library of one category has nothing to choose between.</summary>
    public bool IsLibraryFilterShown => Library.Count > 1;

    /// <summary>The categories the third leaf lists: those of <see cref="Library"/> the way in force holds.</summary>
    public ObservableCollection<ExerciseLibrarySection> ShownLibrary { get; } = new();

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

    /// <summary>
    /// The exercises whose pose for the watch is still to be drawn (spec 22, D12): the same figure
    /// in the same colours, on black and at the watch's size. Empty when no watch with the app on
    /// it is paired with this phone, so nothing is drawn for a watch that is not there.
    /// </summary>
    public IReadOnlyList<string> MissingWatchPoses =>
        _watchPoses is null || Figure is null ? [] : _watchPoses.ToDraw(WatchLook());

    /// <summary>Takes what the screen has drawn for the watch (a film by exercise, see <see cref="WatchFilm"/>) and has it kept.</summary>
    public Task KeepWatchPosesAsync(IReadOnlyDictionary<string, byte[]> pictures) =>
        _watchPoses is null || Figure is null ? Task.CompletedTask : _watchPoses.KeepAsync(WatchLook(), pictures);

    /// <summary>
    /// The drawing is done for now: the poses that are kept go to the watch as one pack, unless
    /// the watch holds exactly that pack already.
    /// </summary>
    public Task SendWatchPosesAsync() =>
        _watchPoses is null || Figure is null ? Task.CompletedTask : _watchPoses.SendAsync(WatchLook());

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

        // The plan and the last seven days first: which workout the first leaf shows depends on
        // whether the plan has one waiting and whether one was done today. Seven days back hold
        // the week in hand wherever a week begins.
        var today = _time.GetLocalNow().Date;
        var overview = await _workouts.GetOverviewAsync(today);
        var recent = await _workouts.GetSessionsAsync(today.AddDays(-6), today);
        _today = today;
        _plan = overview.ActivePlan;
        _doneToday = recent.Any(session => session.Counts && session.Date == today);

        // A workout looked at is forgotten with its list: read with no list up, the screen lists the one in hand.
        if (!IsPreviewOpen) _looked = null;

        ShowPrograms(await _workouts.GetCustomWorkoutsAsync());
        ShowChoice(profile);

        // The fourth leaf: where the person stands in the programs to a result (R18).
        if (Progressions is not null) await Progressions.LoadAsync(today, id => _files.GetValueOrDefault(id));

        // Back from a workout that counts: the leaf of the day is where it shows (the tick beside
        // the day's words, the disc of the week, the streak), whichever leaf it was begun from.
        var earned = _read && overview.SessionsDone > SessionsDone;
        _read = true;

        Streak = overview.Streak.Length;
        BestStreak = overview.BestStreak;
        SessionsDone = overview.SessionsDone;

        // Made anew only when something changed: coming back from a session that was broken off
        // finds the same seven discs, and they need not blink.
        var week = WorkoutHistory.Week(recent, today);
        if (!week.SequenceEqual(Week))
        {
            Week.Clear();
            foreach (var day in week)
            {
                Week.Add(day);
            }
        }

        if (earned) Tab = WorkoutsTab.Today;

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

        // A workout taken in hand ends the looking at another.
        _looked = null;

        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutId = choice.Workout.Id;
        await _profiles.SaveUserProfileAsync(profile);
        ShowChoice(profile);

        // The widget names the workout in hand when no plan says otherwise (spec 22, R13), and a
        // profile write announces nothing by itself.
        WeakReferenceMessenger.Default.Send(new WidgetRefreshRequestedMessage());
    }

    /// <summary>
    /// A press on a workout's card in the second leaf: takes it in hand and brings up what it
    /// holds, with the way into it. One press, not a choice and then a button somewhere else.
    /// A workout only Plus starts is not taken in hand: its list comes up to be looked at (D14).
    /// </summary>
    [RelayCommand]
    private async Task OpenProgramAsync(WorkoutProgramChoice? choice)
    {
        if (choice is null) return;

        if (!choice.IsSelected && _gate.IsPlusOnly(choice.Workout))
        {
            OpenList(choice);
            return;
        }

        await SelectProgramAsync(choice);
        Start();
    }

    /// <summary>Another way to look through the workouts on offer.</summary>
    [RelayCommand]
    private void SelectFilter(WorkoutFilterChoice? choice)
    {
        if (choice is null || choice.IsSelected || !Filters.Contains(choice)) return;

        TakeFilter(choice);
    }

    /// <summary>Another way to look through the library: all of it, or one category.</summary>
    [RelayCommand]
    private void SelectLibraryFilter(ExerciseLibraryFilterChoice? choice)
    {
        if (choice is null || choice.IsSelected || !LibraryFilters.Contains(choice)) return;

        foreach (var filter in LibraryFilters)
        {
            filter.IsSelected = ReferenceEquals(filter, choice);
        }

        _libraryFilter = choice;
        ShownLibrary.Clear();
        foreach (var section in Library.Where(choice.Holds))
        {
            ShownLibrary.Add(section);
        }

        OnPropertyChanged(nameof(LibraryFilter));
    }

    /// <summary>
    /// The figure's next exercise of the day's workout. False when the last one has been shown:
    /// the tour is over and the first exercise is on show again, for the figure to rest on.
    /// </summary>
    public bool AdvanceTour()
    {
        if (TodayRows.Count == 0) return false;

        var next = (TourRow is null ? -1 : TodayRows.IndexOf(TourRow)) + 1;
        if (next >= TodayRows.Count)
        {
            TourRow = TodayRows[0];
            return false;
        }

        TourRow = TodayRows[next];
        return true;
    }

    /// <summary>The tour from its beginning: the first exercise of the day's workout.</summary>
    public void RestartTour() => TourRow = TodayRows.Count > 0 ? TodayRows[0] : null;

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
    private void Start() => OpenList(_program);

    /// <summary>
    /// Brings up the list of a workout: the one in hand, or one only Plus starts, which is looked
    /// at where it stands (D14). That list comes up for a read-only diary too: its button leads to
    /// the Plus screen, the one subscription that opens the workout.
    /// </summary>
    private void OpenList(WorkoutProgramChoice program)
    {
        if (!_gate.IsPlusOnly(program.Workout) && !CanWrite()) return;

        var looked = ReferenceEquals(program, _program) ? null : program;
        if (!ReferenceEquals(looked, _looked))
        {
            _looked = looked;
            ShowOnList();
        }

        ShownRow = null;
        IsSessionPreview = true;
        IsPreviewOpen = true;
    }

    /// <summary>
    /// The button of the first leaf: the list of the day's workout. The plan's workout is taken
    /// in hand on the way, as the plan's own start does; any other is in hand already.
    /// </summary>
    [RelayCommand]
    private Task StartTodayAsync()
    {
        if (TodayState == WorkoutTodayState.PlanDue) return StartPlanDayAsync();

        Start();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void ClosePreview()
    {
        IsPreviewOpen = false;
        ShownRow = null;
    }

    /// <summary>
    /// To the history and the marks: they live on the workouts tab of the statistics (the owner's
    /// word of 2026-12-09). The statistics screen is asked for that tab once it is there to hear.
    /// </summary>
    [RelayCommand]
    private async Task OpenHistoryAsync()
    {
        await _navigation.NavigateToAsync(WorkoutRoutes.Statistics);
        WeakReferenceMessenger.Default.Send(new WorkoutStatisticsRequestedMessage());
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
        if (DueChoice() is not { } choice) return;

        // A day of the plan that only Plus starts is looked at, like any such workout.
        if (_gate.IsPlusOnly(choice.Workout))
        {
            OpenList(choice);
            return;
        }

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
    /// <para>
    /// From the list of a workout only Plus starts the button leads to the Plus screen (D14), and
    /// the list stays where it is under it: whoever comes back with Plus begins from the same list.
    /// </para>
    /// </summary>
    [RelayCommand]
    private async Task BeginAsync()
    {
        var program = OnList;
        if (_gate.IsPlusOnly(program.Workout))
        {
            RequestPlus();
            return;
        }

        if (_looked is not null)
        {
            // Plus came while the list was up: the workout looked at is taken in hand, as a press
            // on its card would have taken it.
            await SelectProgramAsync(program);
            if (_program.Workout.Id != program.Workout.Id) return;
        }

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
    private Task NewWorkoutAsync() => CanBuild() ? _navigation.NavigateToAsync(WorkoutRoutes.Builder) : Task.CompletedTask;

    /// <summary>To the builder, with the built workout in hand.</summary>
    [RelayCommand]
    private Task EditWorkoutAsync()
    {
        if (OnList.Custom is not { } custom || !CanBuild()) return Task.CompletedTask;

        // The way to it is on the list before the start: the list makes way for the builder.
        IsPreviewOpen = false;
        ShownRow = null;

        return _navigation.NavigateToAsync(
            WorkoutRoutes.Builder,
            new Dictionary<string, object> { [WorkoutRoutes.CustomWorkoutParameter] = custom.Id.ToString() });
    }

    /// <summary>
    /// To the settings of the module. Without Plus the gear leads to the Plus screen, as the way
    /// to the builder does; what was set while everything was open stays as it was set.
    /// </summary>
    [RelayCommand]
    private Task OpenSettingsAsync()
    {
        if (_gate.IsPlusNeeded)
        {
            RequestPlus();
            return Task.CompletedTask;
        }

        return _navigation.NavigateToAsync(WorkoutRoutes.Settings);
    }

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
            PlanProgress = 0;
            PlanTitle = AppResources.WorkoutPlanTitle;
            PlanLine = AppResources.WorkoutPlanCardAbout;
            PlanNote = string.Empty;
            return;
        }

        var workout = WorkoutText.WorkoutName(day.Workout);
        var due = plan.IsDueOn(_today);
        IsFollowingPlan = true;
        IsPlanDue = due;
        PlanProgress = plan.TotalDays > 0 ? (double)index / plan.TotalDays : 0;
        PlanTitle = string.Format(
            culture, AppResources.WorkoutPlanCardProgressFormat, WorkoutText.PlanName(plan.Run.PlanId), index + 1, plan.TotalDays);
        PlanLine = due
            ? string.Format(culture, AppResources.WorkoutPlanCardTodayFormat, workout)
            : string.Format(culture, AppResources.WorkoutPlanCardNextFormat, DayInWords(plan.NextTrainingDate(_today), culture), workout);
        PlanNote = due && !OnList.IsCustom && OnList.Workout.Id == day.Workout
            ? string.Format(culture, AppResources.WorkoutPlanNoteFormat, index + 1, plan.TotalDays)
            : string.Empty;
    }

    /// <summary>
    /// The card of the plan's workout of today, when the plan has one waiting and the screen
    /// offers it; null on every other day.
    /// </summary>
    private WorkoutProgramChoice? DueChoice() =>
        _plan is { } plan && plan.IsDueOn(_today) && plan.NextDay is { } day
            ? Programs.FirstOrDefault(p => !p.IsCustom && p.Workout.Id == day.Workout)
            : null;

    /// <summary>
    /// The first leaf's workout: the plan's on a day the plan has one waiting, otherwise the one
    /// in hand. The leaf is about the day, so a workout picked in the second leaf on a day of the
    /// plan does not take the plan's place here; it is in hand, and the list it was picked for
    /// came up at once.
    /// </summary>
    private void ShowToday()
    {
        var due = DueChoice();
        _todayProgram = due ?? _program;
        TodayState = due is not null ? WorkoutTodayState.PlanDue
            : _doneToday ? WorkoutTodayState.Done
            : WorkoutTodayState.InHand;
        TodayCaption = TodayState switch
        {
            WorkoutTodayState.PlanDue => AppResources.WorkoutDayPlanCaption,
            WorkoutTodayState.Done => AppResources.WidgetWorkoutDone,
            _ => AppResources.WidgetWorkoutIdle
        };

        TodayName = _todayProgram.Name;
        TodayAbout = _todayProgram.IsCustom ? string.Empty : WorkoutText.WorkoutAbout(_todayProgram.Workout.Id);
        TodayLengthText = _todayProgram.LengthText;
        TodayExercisesText = _todayProgram.ExercisesText;

        var segments = _builder.Build(_todayProgram.Workout, _level, new WorkoutOptions()).Segments;
        var work = segments.Where(s => s.Kind == WorkoutSegmentKind.Work).ToList();
        var rest = segments.FirstOrDefault(s => s.Kind == WorkoutSegmentKind.Rest);
        var pace = WorkoutText.Pace(work[0].DurationSeconds, rest?.DurationSeconds ?? 0);
        TodayPaceText = _todayProgram.Workout.HasOwnDurations ? pace : WorkoutText.LevelName(_level) + " · " + pace;

        // Made anew only for another list of exercises: the answer to the offer of a warm-up
        // changes nothing here, and the figure need not start over for it.
        if (TodayRows.Select(row => row.ExerciseId).SequenceEqual(work.Select(s => s.ExerciseId))) return;

        TodayRows.Clear();
        for (var i = 0; i < work.Count; i++)
        {
            TodayRows.Add(new WorkoutPreviewRow
            {
                ExerciseId = work[i].ExerciseId,
                Number = i + 1,
                Name = WorkoutText.ExerciseName(work[i].ExerciseId),
                Note = string.Empty,
                Picture = _files.GetValueOrDefault(work[i].ExerciseId)
            });
        }

        RestartTour();
    }

    /// <summary>The filter in force, and the workouts it holds.</summary>
    private void TakeFilter(WorkoutFilterChoice choice)
    {
        foreach (var filter in Filters)
        {
            filter.IsSelected = ReferenceEquals(filter, choice);
        }

        _filter = choice;
        ShowShownPrograms();
        OnPropertyChanged(nameof(Filter));
    }

    /// <summary>The second leaf's list, made anew only when it is another list: the cards need not blink for a screen read again.</summary>
    private void ShowShownPrograms()
    {
        var shown = Programs.Where(_filter.Holds).ToList();
        if (shown.SequenceEqual(ShownPrograms)) return;

        ShownPrograms.Clear();
        foreach (var program in shown)
        {
            ShownPrograms.Add(program);
        }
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
    /// The builder is Plus's (D14): asked for without Plus, it leads to the Plus screen. With
    /// Plus, or while nobody is asked about the tier, the diary's own rule holds as everywhere.
    /// </summary>
    private bool CanBuild()
    {
        if (!_gate.IsPlusNeeded) return CanWrite();

        RequestPlus();
        return false;
    }

    private static void RequestPlus() =>
        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.PlusNeeded));

    /// <summary>The workout the list is of: one looked at, or the one in hand.</summary>
    private WorkoutProgramChoice OnList => _looked ?? _program;

    /// <summary>
    /// What only Plus opens for the person, as the guard says now (R10): the marks on the cards
    /// and on the way to the builder, and the words on the two buttons. Read with the screen, with
    /// every choice, and when the paywall goes.
    /// </summary>
    private void ShowLocks()
    {
        foreach (var program in Programs)
        {
            program.IsLocked = _gate.IsPlusOnly(program.Workout);
        }

        IsBuilderLocked = _gate.IsPlusNeeded;
        Progressions?.ShowLocks();
        WorkoutsBySets?.ShowLocks();
        BeginText = StartWords(OnList);
        TodayStartText = StartWords(_todayProgram);
    }

    private string StartWords(WorkoutProgramChoice program) =>
        _gate.IsPlusOnly(program.Workout) ? AppResources.WorkoutOpenWithPlus : AppResources.WorkoutStartButton;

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
        if (_looked is { } looked) _looked = Programs.FirstOrDefault(p => p.Workout.Id == looked.Workout.Id);

        // The person's own have a filter of theirs while there is one of them. Standing on it
        // when the last is removed would leave the leaf empty: back to all of them.
        var own = Filters.FirstOrDefault(filter => filter.IsOwn);
        var hasOwn = Programs.Any(p => p.IsCustom);
        if (hasOwn && own is null)
        {
            Filters.Add(WorkoutFilterChoice.Own());
        }
        else if (!hasOwn && own is not null)
        {
            if (own.IsSelected) TakeFilter(Filters[0]);
            Filters.Remove(own);
        }

        ShowShownPrograms();
    }

    /// <summary>The head of the list: the name of its workout, its line, and whether a level shapes it.</summary>
    private void ShowWorkout()
    {
        var program = OnList;
        WorkoutName = program.Name;
        WorkoutAbout = program.IsCustom ? string.Empty : WorkoutText.WorkoutAbout(program.Workout.Id);
        IsCustomWorkout = program.IsCustom;
        IsLevelChoiceShown = !program.Workout.HasOwnDurations;
    }

    private void ShowChoice(UserProfile profile)
    {
        // A remembered workout this build no longer offers, or a built one since removed, is the first on offer again.
        _program = Programs.FirstOrDefault(p => p.Workout.Id == profile.WorkoutId) ?? _shipped[0];
        if (ReferenceEquals(_looked, _program)) _looked = null;
        _level = profile.WorkoutLevel;

        var options = OptionsOf(profile);
        _options = options;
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
        WarmupText = WorkoutText.ExerciseCount(rules.BlockMoves) + " · " + WorkoutText.Clock(rules.WarmupSeconds);

        // As many moves as the warm-up has, each of them longer: a stretch is held.
        IsStretchOn = options.Stretch;
        StretchText = WorkoutText.ExerciseCount(rules.BlockMoves) + " · " + WorkoutText.Clock(rules.BlockSeconds);

        // The workouts by sets follow the same answers, and their own level.
        WorkoutsBySets?.Show(profile);

        ShowOnList();
        ShowToday();
        ShowLocks();
    }

    /// <summary>
    /// The list before the start, for the workout it is of (the one in hand, or one looked at), at
    /// the level and with the warm-up and the stretch as chosen.
    /// </summary>
    private void ShowOnList()
    {
        ShowWorkout();

        var timeline = _builder.Build(OnList.Workout, _level, _options);
        LengthText = WorkoutText.Clock(timeline.TotalSeconds);
        ExercisesText = WorkoutText.ExerciseCount(Listed(timeline));
        ShowPreview(timeline);

        // Whether the workout on the list is today's of the plan changes with the workout.
        ShowPlan();
        BeginText = StartWords(OnList);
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
        Progressions?.ShowPictures(id => _files.GetValueOrDefault(id));
        WorkoutsBySets?.ShowPictures(id => _files.GetValueOrDefault(id));

        // A row whose picture is of another look loses it: the file is gone with that look.
        foreach (var row in Preview)
        {
            row.Picture = _files.GetValueOrDefault(row.ExerciseId);
        }

        foreach (var row in TodayRows)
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

    /// <summary>The look of the poses for the watch: the person's figure and colours, in the watch's style.</summary>
    private string WatchLook() => ExercisePictureLook.Of(Figure, SkinColor, HairColor, ShirtColor, ShortsColor, WatchPoses.Style);
}
