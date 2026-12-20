using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Diagnostics;
using Diarion.Messages;
using Diarion.Models;
using Diarion.Services;
using Diarion.Helpers;
using Diarion.Services.Store;

namespace Diarion.ViewModels;

public partial class MainViewModel : BaseViewModel
{
    private readonly ICrashReporter? _crashReporter;
    private readonly Diarion.Services.Review.IReviewPromptService? _reviewPrompt;

    private readonly IDiaryService _diaryService;
    private readonly IDiaryHabitSyncService _diaryHabitSyncService;
    private readonly INavigationService _navigationService;
    private readonly IDialogService _dialogService;
    private readonly IProfileService _profileService;
    private readonly IGuidedPromptService _guidedPromptService;
    private readonly IMoodIconSetService _moodIconSets;

    // The shell is built anew when the language changes, and the home screen it had stays in
    // memory with the day as it was then. Only the screen made last answers for the day on show.
    private static int _screensMade;
    private readonly int _screenNumber;

    // Read once and reused across day loads; the library only changes when the user edits it.
    private PromptLibrary? _promptLibrary;

    public CalendarSectionViewModel CalendarSection { get; }
    public PlannerSectionViewModel PlannerSection { get; }
    public QuickMenuViewModel QuickMenuSection { get; }
    public HabitsSectionViewModel HabitsSection { get; }
    public CycleStatusViewModel CycleStatusSection { get; }

    /// <summary>The first-run coach marks over this screen. Idle until the page starts it.</summary>
    public TourViewModel Tour { get; }

    /// <summary>The note field at the foot of the day; what it takes goes to Notes, not to the day.</summary>
    public QuickNoteViewModel QuickNote { get; }

    /// <summary>The "Workouts" block of the day (spec 22, D8): there only when the day has something to say.</summary>
    public Workouts.WorkoutDayViewModel WorkoutDay { get; }

    /// <summary>What Apple Health measured for the day (spec 23, D16): a line for the sleep block, a line for the health block.</summary>
    public HealthDayViewModel HealthDay { get; }

    /// <summary>The photos of the day on show (spec 24, step E); null only where the screen is built without them.</summary>
    public PhotoStripViewModel? DayPhotos { get; }

    /// <summary>The photos of the day's meals in the food block (spec 24, step F); null only where the screen is built without them.</summary>
    public MealPhotosViewModel? MealPhotos { get; }

    [ObservableProperty]
    private DiaryEntryViewModel? _currentEntry;

    // Drives which home-screen blocks are shown; the sections bind their IsVisible to these flags.
    [ObservableProperty]
    private UserProfile _profile = new();

    // False until the first LoadEntriesAsync completes. Home content stays hidden behind the
    // loading indicator until then, so the user never sees the default all-blocks-visible layout
    // (Profile starts as new() with every block flag true) before the real profile is applied.
    [ObservableProperty]
    private bool _isContentReady;

    public bool IsLoading => IsBusy || !IsContentReady;

    partial void OnIsContentReadyChanged(bool value) => OnPropertyChanged(nameof(IsLoading));
    protected override void OnBusyStateChanged() => OnPropertyChanged(nameof(IsLoading));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStreakLong))]
    private int _currentStreak;

    public bool IsStreakVisible => CurrentStreak > 0;

    /// <summary>
    /// Three digits and up. The tile is 50 points wide and the count has no upper limit, so from 100 on
    /// the number is set a size smaller rather than being cut — a run that long is the last one to hide.
    /// </summary>
    public bool IsStreakLong => CurrentStreak >= 100;

    /// <summary>
    /// The picture over the count: a sprout in spring, a sun in summer, a yellow leaf in autumn, a
    /// snowflake in winter (owner, 2026-10-23). Read from today's date when the streak is counted, so the
    /// tile turns with the season on its own.
    /// </summary>
    [ObservableProperty]
    private Season _streakSeason = SeasonCalendar.Of(DateTime.Today);

    public Microsoft.Maui.Controls.Shapes.Geometry StreakIcon => Diarion.Resources.Icons.AppIcons.ForSeason(StreakSeason);

    partial void OnStreakSeasonChanged(Season value) => OnPropertyChanged(nameof(StreakIcon));

    /// <summary>The run is alive only thanks to forgiven days (streak settings); the tile marks it, as statistics does.</summary>
    [ObservableProperty]
    private bool _isStreakHeldByGrace;

    /// <summary>What a screen reader says for the streak tile.</summary>
    [ObservableProperty]
    private string _streakAccessibleText = string.Empty;

    [ObservableProperty]
    private bool _isPlannerMode;

    [ObservableProperty]
    private bool _isDiaryMode = true;

    private readonly AsyncDebouncer _autoSaveDebouncer = new AsyncDebouncer(TimeSpan.FromSeconds(1));

    public MainViewModel(
        IDiaryService diaryService, 
        IDiaryHabitSyncService diaryHabitSyncService,
        INavigationService navigationService,
        IDialogService dialogService,
        IProfileService profileService,
        IGuidedPromptService guidedPromptService,
        CalendarSectionViewModel calendarSection,
        PlannerSectionViewModel plannerSection,
        QuickMenuViewModel quickMenuSection,
        HabitsSectionViewModel habitsSection,
        CycleStatusViewModel cycleStatusSection,
        TourViewModel tour,
        IMoodIconSetService moodIconSets,
        QuickNoteViewModel quickNote,
        Workouts.WorkoutDayViewModel workoutDay,
        HealthDayViewModel healthDay,
        ICrashReporter? crashReporter = null,
        Diarion.Services.Review.IReviewPromptService? reviewPrompt = null,
        PhotoStripViewModel? dayPhotos = null,
        MealPhotosViewModel? mealPhotos = null)
    {
        _crashReporter = crashReporter;
        _reviewPrompt = reviewPrompt;
        _screenNumber = Interlocked.Increment(ref _screensMade);
        using var trace = StartupTrace.Measure("MainViewModel..ctor");
        _diaryService = diaryService;
        _diaryHabitSyncService = diaryHabitSyncService;
        _navigationService = navigationService;
        _dialogService = dialogService;
        _profileService = profileService;
        _guidedPromptService = guidedPromptService;
        _moodIconSets = moodIconSets;

        CalendarSection = calendarSection;
        PlannerSection = plannerSection;
        QuickMenuSection = quickMenuSection;
        HabitsSection = habitsSection;
        CycleStatusSection = cycleStatusSection;
        Tour = tour;
        QuickNote = quickNote;
        WorkoutDay = workoutDay;
        HealthDay = healthDay;
        DayPhotos = dayPhotos;
        MealPhotos = mealPhotos;
        if (MealPhotos is not null) MealPhotos.WhenPhotographed = TickMealOfTheOpenDayAsync;

        // The night Health measured is shown in the entry's own fields where nothing is typed
        // (spec 23, D17). Both live as long as the app does.
        HealthDay.Loaded += (_, _) => ShowMeasuredSleep(CurrentEntry);

        Title = Diarion.Resources.Localization.AppResources.MyEntriesTitle;

        WeakReferenceMessenger.Default.Register<DateSelectedMessage>(this, (r, m) =>
        {
            _ = LoadDayContentAsync(m.SelectedDate);
        });

        WeakReferenceMessenger.Default.Register<TodoChangedMessage>(this, (r, m) =>
        {
            _ = CalendarSection.UpdateCalendarTasksForDayAsync(m.Date);
        });

        // The streak counts days with something written, and the day's autosave is what usually turns today
        // into one; the tile at the top must move then, not on the next visit.
        WeakReferenceMessenger.Default.Register<DocumentChangedMessage>(this, (r, m) =>
        {
            if (m.SourceKind == DocumentKind.Diary)
                _ = ((MainViewModel)r).UpdateStreakAsync();
        });

        WeakReferenceMessenger.Default.Register<PromptLibraryChangedMessage>(this, (r, m) =>
        {
            _promptLibrary = null;
        });

        // A restored backup replaced the database under this screen: drop everything cached from the
        // old one and read the day again, now from the restored file.
        WeakReferenceMessenger.Default.Register<DatabaseRestoredMessage>(this, (r, m) =>
        {
            var self = (MainViewModel)r;
            self._promptLibrary = null;
            _ = self.ReloadAfterRestoreAsync();
        });

        // A home-screen widget was tapped (spec 20, D3): the deep link has already landed on this tab
        // and now asks for the half it was about, the same way the two tabs under the date do.
        WeakReferenceMessenger.Default.Register<HomeSectionRequestedMessage>(this, (r, m) =>
        {
            var self = (MainViewModel)r;
            if (m.Section == HomeSection.Planner) _ = self.SwitchToPlannerModeAsync();
            else self.SwitchToDiaryMode();
        });

        WeakReferenceMessenger.Default.Register<CycleLogChangedMessage>(this, (r, m) =>
        {
            // Marking one day moves every later prediction, so the whole grid is repainted, not that cell.
            _ = CalendarSection.UpdateCalendarTasksCompletionAsync();

            // A period recorded from the health block's own panel changes the day shown right here;
            // there is no page to come back from that would reload it.
            _ = ((MainViewModel)r).RefreshCycleDayAsync();
        });

        // The faces' picture set was changed in settings: the day already open redraws them now.
        WeakReferenceMessenger.Default.Register<MoodIconSetChangedMessage>(this, (r, m) =>
        {
            if (((MainViewModel)r).CurrentEntry is { } entry) entry.IconSet = m.Set;
        });

        // A workout that counts ticks "Physical activity" (spec 22). The day open here is ticked
        // in the entry this screen holds and saved as a tap is: written past the screen, the tick
        // would be undone by its next autosave, or stored as a second entry of the day.
        WeakReferenceMessenger.Default.Register<HabitTickRequestedMessage>(this, (r, m) =>
        {
            var self = (MainViewModel)r;
            if (self._screenNumber == Volatile.Read(ref _screensMade))
            {
                m.Take(self.TickHabitOfTheOpenDayAsync(m.Day, m.HabitId, m.Minutes));
            }
        });

        // A day ticked past this screen, because it was not open here when the tick was asked
        // for, may have been opened here meanwhile: the app starts and the watch delivers its
        // session in the same moment. What was read before the tick is read again.
        WeakReferenceMessenger.Default.Register<DayEntryChangedElsewhereMessage>(this, (r, m) =>
        {
            var self = (MainViewModel)r;
            if (self._screenNumber == Volatile.Read(ref _screensMade))
            {
                _ = self.ReadTheOpenDayAgainAsync(m.Day);
            }
        });

        CalendarSection.Initialize();
        QuickMenuSection.Initialize();
    }

    /// <summary>
    /// Recounts the cycle day of the day on screen, after a period was recorded or removed. The number
    /// is ours, not the user's, so changing it schedules no save (see <see cref="NonPersistedProperties"/>).
    /// </summary>
    public async Task RefreshCycleDayAsync()
    {
        if (CurrentEntry is not { } entry) return;

        await CycleStatusSection.UpdateForDateAsync(entry.Date);

        // The user may have moved to another day while the count ran; that day has its own.
        if (!ReferenceEquals(CurrentEntry, entry)) return;
        GiveTheEntryItsCycleLines(entry);
    }

    /// <summary>
    /// Hands the entry what the health block shows about the cycle: the day number and, on today, the
    /// words about the next period. Cleared, not left alone, when tracking is off: a day that no longer
    /// counts must not keep showing what it was given.
    /// </summary>
    private void GiveTheEntryItsCycleLines(DiaryEntryViewModel entry)
    {
        var tracked = CycleStatusSection.IsVisible;
        entry.CycleDay = tracked ? CycleStatusSection.CycleDay : string.Empty;
        entry.CycleOutlook = tracked ? CycleStatusSection.Outlook : string.Empty;
    }

    [RelayCommand]
    public async Task SwitchToPlannerModeAsync()
    {
        if (IsPlannerMode) return;

        IsPlannerMode = true;
        IsDiaryMode = false;
        await PlannerSection.LoadTodosForDateAsync(CalendarSection.GetSelectedDate());
    }

    [RelayCommand]
    public void SwitchToDiaryMode()
    {
        IsPlannerMode = false;
        IsDiaryMode = true;
        PlannerSection.ClearTodos();
    }

    partial void OnCurrentEntryChanged(DiaryEntryViewModel? oldValue, DiaryEntryViewModel? newValue)
    {
        if (oldValue != null)
        {
            oldValue.PropertyChanged -= OnEntryPropertyChanged;
            oldValue.Habits.CollectionChanged -= OnHabitsCollectionChanged;
            foreach (var h in oldValue.Habits)
            {
                h.PropertyChanged -= OnEntryPropertyChanged;
            }
            // Fixed 17 slots, never added or removed, so no CollectionChanged handling is needed.
            foreach (var h in oldValue.HourlyMood)
            {
                h.PropertyChanged -= OnEntryPropertyChanged;
            }
        }

        if (newValue != null)
        {
            newValue.PropertyChanged += OnEntryPropertyChanged;
            newValue.Habits.CollectionChanged += OnHabitsCollectionChanged;
            foreach (var h in newValue.Habits)
            {
                h.PropertyChanged += OnEntryPropertyChanged;
            }
            foreach (var h in newValue.HourlyMood)
            {
                h.PropertyChanged += OnEntryPropertyChanged;
            }
        }

        HabitsSection.Entry = newValue;

        // An entry made again for the day already read keeps the night that was shown in it.
        ShowMeasuredSleep(newValue);
    }

    /// <summary>The day the entry on screen was read for.</summary>
    private DateTime? _entryDay;

    /// <summary>
    /// Hands the entry the night Apple Health measured, when what was read is of the entry's day.
    /// It is shown, not written: see <see cref="DiaryEntryViewModel.ShowMeasuredSleep"/>.
    /// </summary>
    private void ShowMeasuredSleep(DiaryEntryViewModel? entry)
    {
        if (entry is not null && _entryDay is { } day && HealthDay?.Day == day)
        {
            entry.ShowMeasuredSleep(HealthDay.SleepStart, HealthDay.SleepEnd, HealthDay.SleepHours, HealthDay.SleepQuality);
        }
    }

    private void OnHabitsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (HabitItemViewModel item in e.OldItems) item.PropertyChanged -= OnEntryPropertyChanged;
        }
        if (e.NewItems != null)
        {
            foreach (HabitItemViewModel item in e.NewItems) item.PropertyChanged += OnEntryPropertyChanged;
        }

        // Subscriptions above must always be rebuilt; only the save is skipped while loading, matching
        // OnEntryPropertyChanged. Repopulating the list on load is not a user edit.
        if (IsBusy) return;
        ScheduleAutoSave();
    }

    /// <summary>
    /// Presentation-only state that lives on the entry view-models but is not part of the entry.
    /// Saving on these would persist a blank row just because the user expanded a panel or highlighted
    /// an hour — the same way browsing a day used to create entries.
    /// </summary>
    private static readonly HashSet<string> NonPersistedProperties =
    [
        nameof(IsBusy),
        nameof(DiaryEntryViewModel.SelectedHour),
        nameof(DiaryEntryViewModel.IsHourSelected),
        nameof(DiaryEntryViewModel.CurrentMood),

        // Counted from the recorded periods, never typed: a recount after recording a period on this
        // screen must not persist an otherwise untouched day (the same rule LoadDayContentAsync keeps
        // by holding IsBusy). It is written with the entry whenever the user does change something.
        nameof(DiaryEntryViewModel.CycleDay),
        nameof(DiaryEntryViewModel.HasCycleDay),

        // The words about the next period (spec 24): counted the same way and not stored at all.
        nameof(DiaryEntryViewModel.CycleOutlook),
        nameof(DiaryEntryViewModel.HasCycleOutlook),
        nameof(HourMoodViewModel.IsSelected),

        // The mood row's own state (spec 18): which face is lit, what the caption says, whether a
        // bubble is out and where it points. Raised on hour changes and taps that write nothing.
        nameof(DiaryEntryViewModel.CurrentQuadrant),
        nameof(DiaryEntryViewModel.HasRefinements),
        nameof(DiaryEntryViewModel.IsRefinementOpen),
        nameof(DiaryEntryViewModel.SelectedColumn),
        nameof(DiaryEntryViewModel.HasCurrentMood),
        nameof(DiaryEntryViewModel.CurrentMoodName),
        nameof(DiaryEntryViewModel.CurrentColorKey),
        nameof(DiaryEntryViewModel.CurrentEmoji),
        nameof(DiaryEntryViewModel.IconSet),
        nameof(DiaryEntryViewModel.IsHourPickerOpen),
        nameof(DiaryEntryViewModel.LoggedHourCount),
        nameof(DiaryEntryViewModel.HourChipText),
        nameof(DiaryEntryViewModel.HourChipBadge),
        nameof(DiaryEntryViewModel.HasHourChipBadge),
        nameof(DiaryEntryViewModel.IsHourChipFilled),
        nameof(DiaryEntryViewModel.HourChipFillColorKey),

        // What the sleep fields show of a night Apple Health measured (spec 23, D17). A time that
        // is typed changes SleepStart or SleepEnd too, and those save the day.
        .. DiaryEntryViewModel.MeasuredSleepProperties,
    ];

    private void OnEntryPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (IsBusy || CurrentEntry == null) return;
        if (e.PropertyName != null && NonPersistedProperties.Contains(e.PropertyName)) return;
        ScheduleAutoSave();
    }

    private void ScheduleAutoSave(bool asksForRating = true)
    {
        // Capture the entry being edited NOW; the debounced save must persist THIS entry even if
        // the user switches to another day before the debounce fires (otherwise edits are lost).
        var entry = CurrentEntry;
        if (entry == null)
        {
            return;
        }

        _autoSaveDebouncer.Debounce(async () =>
        {
            entry.SyncToModel();
            if (!await WriteGate.TryAsync(() => _diaryService.SaveEntryAsync(entry.Model))) return;
            System.Diagnostics.Debug.WriteLine($"Auto-saved entry for {entry.Date:dd.MM.yyyy}");
            if (asksForRating) await AfterEntrySavedAsync();
        });
    }

    public Task FlushAutoSaveAsync()
    {
        // The pending action already captured the correct entry (see ScheduleAutoSave).
        return _autoSaveDebouncer.FlushAsync();
    }

    /// <summary>
    /// Ticks a habit in the entry on screen when it is the entry of the day asked about, and has
    /// it saved. A habit counted in minutes takes the minutes of the activity instead of a bare
    /// tick. False when another day is open here: the one who asked writes the stored entry.
    /// </summary>
    private async Task<bool> TickHabitOfTheOpenDayAsync(DateTime day, Guid habitId, double minutes)
    {
        // A day being opened is waited for: until it is read the entry here is the one before
        // it, and autosave is held, so a tick put in now would be lost with the old entry.
        await WhenIdleAsync();
        if (CurrentEntry is not { } entry || _entryDay != day.Date) return false;

        if (entry.Habits.FirstOrDefault(h => h.HabitId == habitId) is { } habit && habit.TakeActivity(minutes))
        {
            // Saved now, not a second later: the screen of the workout reads the day next. And
            // without the question about a rating, which is for what the person saved by hand.
            ScheduleAutoSave(asksForRating: false);
            await FlushAutoSaveAsync();
        }

        return true;
    }

    /// <summary>
    /// A meal was photographed (spec 24, step F; the owner's «так» of 2026-12-20): the meal
    /// happened, so its box is ticked as the person would have ticked it, and the day is saved at
    /// once. Only on the day open here: a photo kept for another day stays a photo, and the box
    /// there is the person's to tick.
    /// </summary>
    private async Task TickMealOfTheOpenDayAsync(DateTime day, DayMeal meal)
    {
        try
        {
            // A day being opened is waited for, as for a habit ticked from outside: until it is
            // read the entry here is the one before it, and autosave is held.
            await WhenIdleAsync();
            if (CurrentEntry is not { } entry || _entryDay != day.Date) return;
            if (!entry.MarkMealDone(meal)) return;

            // Without the question about a rating: that is for what the person saved by hand.
            ScheduleAutoSave(asksForRating: false);
            await FlushAutoSaveAsync();
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("MainViewModel.TickMealOfTheOpenDay (survived)", ex);
        }
    }

    /// <summary>Reads the day on screen again when it is the day that was changed past this screen.</summary>
    private async Task ReadTheOpenDayAgainAsync(DateTime day)
    {
        try
        {
            await WhenIdleAsync();
            if (_entryDay == day.Date) await LoadDayContentAsync(day.Date);
        }
        catch (Exception ex)
        {
            _crashReporter?.Record("MainViewModel.ReadTheOpenDayAgain (survived)", ex);
        }
    }

    /// <summary>Ends when no day is being opened here.</summary>
    private async Task WhenIdleAsync()
    {
        while (IsBusy)
        {
            var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Watch(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(IsBusy) && !IsBusy) idle.TrySetResult();
            }

            PropertyChanged += Watch;
            try
            {
                if (IsBusy) await idle.Task;
            }
            finally
            {
                PropertyChanged -= Watch;
            }
        }
    }

    private async Task LoadDayContentAsync(DateTime date)
    {
        using var _ = StartupTrace.Measure("MainViewModel.LoadDayContentAsync");

        // Persist any pending edits for the currently-open day BEFORE switching, otherwise the
        // debounced save would still be pending and the previous day's edits could be lost.
        await FlushAutoSaveAsync();

        // Own the busy scope for the whole load. CycleDay below is written by us, not by the user, so
        // autosave must stay suppressed until it is set — otherwise merely browsing a day persists an
        // otherwise-empty entry, which then counts as a journaled day in the streak.
        var wasBusy = IsBusy;
        IsBusy = true;
        try
        {
            await LoadEntriesForDateAsync(date);
            await CycleStatusSection.UpdateForDateAsync(date);

            if (CurrentEntry != null)
            {
                GiveTheEntryItsCycleLines(CurrentEntry);
            }

            // The day's workouts are their own records, not a part of the entry; the block reads
            // them itself and fails nothing if it cannot.
            await WorkoutDay.LoadAsync(date, Profile.IsWorkoutBlockVisible);

            // So are the day's photos: they belong to the day itself, entry or no entry, and are
            // kept the moment they are chosen (spec 24, step E).
            if (DayPhotos is not null)
            {
                await DayPhotos.LoadAsync(PhotoOwner.Day(date), Profile.IsPhotosBlockVisible);
            }

            // And the photos of its meals, shown in the food block (step F).
            if (MealPhotos is not null)
            {
                await MealPhotos.LoadAsync(date, Profile.IsFoodBlockVisible);
            }
        }
        finally
        {
            IsBusy = wasBusy;
        }

        // What Apple Health measured for the day. After the busy scope on purpose: it writes nothing
        // into the entry, and autosave is not held while Health is asked for today's steps.
        await HealthDay.LoadAsync(date);

        if (IsPlannerMode)
        {
            await PlannerSection.LoadTodosForDateAsync(date);
            return;
        }

        PlannerSection.ClearTodos();
    }

    private async Task LoadEntriesForDateAsync(DateTime date)
    {
        using var _ = StartupTrace.Measure("MainViewModel.LoadEntriesForDateAsync");
        var entry = await _diaryService.GetEntryForDateAsync(date.Date);
        if (await _diaryHabitSyncService.SyncHabitsForEntryAsync(entry))
        {
            await KeepTheRecountAsync(entry);
        }

        var library = await EnsurePromptLibraryAsync();
        _entryDay = date.Date;
        CurrentEntry = new DiaryEntryViewModel(entry, library)
        {
            IconSet = _moodIconSets.Current
        };
    }

    /// <summary>
    /// The goal of a counted habit was edited after this day was counted, and the tick came out
    /// different (spec 24, step C). Stored at once: statistics and the widgets read the stored
    /// tick, and it must be the one this screen shows. Only a day that already carries an amount
    /// gets here, so no empty day is written by being opened. A diary that takes no changes
    /// keeps the old tick, and says nothing: nobody asked for a write.
    /// </summary>
    private async Task KeepTheRecountAsync(DiaryEntry entry)
    {
        try
        {
            await _diaryService.SaveEntryAsync(entry);
        }
        catch (ReadOnlyAccessException)
        {
            // Read-only: the screen shows the recount, the stored day stays as it was.
        }
    }

    private async Task ReloadAfterRestoreAsync()
    {
        try
        {
            await QuickMenuSection.RefreshAsync();
            await LoadEntriesAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Reload after restore failed: {ex}");
            _crashReporter?.Record("MainViewModel.ReloadAfterRestoreAsync (survived)", ex);
        }
    }

    private async Task<PromptLibrary> EnsurePromptLibraryAsync()
        => _promptLibrary ??= await _guidedPromptService.GetLibraryAsync();

    [RelayCommand]
    public async Task OpenPromptLibraryAsync() => await _navigationService.NavigateToAsync("PromptLibrary");

    [RelayCommand]
    public async Task SaveEntryAsync()
    {
        if (CurrentEntry == null) return;
        
        IsBusy = true;
        try
        {
            CurrentEntry.SyncToModel();
            if (!await WriteGate.TryAsync(() => _diaryService.SaveEntryAsync(CurrentEntry.Model))) return;
            await UpdateStreakAsync();
            await AfterEntrySavedAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error saving entry: {ex}");
            _crashReporter?.Record("MainViewModel.SaveEntryAsync (survived)", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task LoadEntriesAsync()
    {
        if (IsBusy)
            return;

        using var _ = StartupTrace.Measure("MainViewModel.LoadEntriesAsync");

        try
        {
            IsBusy = true;
            // Reload so home-screen block visibility reflects changes made in settings.
            Profile = await _profileService.GetUserProfileAsync();
            await LoadDayContentAsync(CalendarSection.GetSelectedDate());
            await CalendarSection.UpdateCalendarTasksCompletionAsync();
            await UpdateStreakAsync();
        }
        catch (Exception ex)
        {
            // Not rethrown: the screen stays up with its empty state. But not silent either — this is
            // where "the diary came back empty after the update" was going unseen. The report lands
            // in Settings next to a crash, which it would otherwise have been.
            System.Diagnostics.Debug.WriteLine($"Error loading entries: {ex}");
            _crashReporter?.Record("MainViewModel.LoadEntriesAsync (survived)", ex);
        }
        finally
        {
            IsContentReady = true;
            IsBusy = false;
        }
    }

    /// <summary>
    /// A saved entry is the moment the rating policy counts from: not launch, not a tap on a tab, but
    /// the thing the app is for. The service decides whether this is the seventh such day.
    /// </summary>
    private Task AfterEntrySavedAsync() => _reviewPrompt?.MaybeRequestAsync() ?? Task.CompletedTask;

    private async Task UpdateStreakAsync()
    {
        var streak = await _diaryService.GetCurrentStreakAsync();
        StreakSeason = SeasonCalendar.Of(DateTime.Today);
        CurrentStreak = streak.Length;
        IsStreakHeldByGrace = streak.HeldByGrace;
        StreakAccessibleText = string.Format(Diarion.Resources.Localization.AppResources.StreakTileAccessibleFormat, streak.Length);
        OnPropertyChanged(nameof(IsStreakVisible));
    }

    /// <summary>The streak tile opens the statistics, where the days themselves are shown.</summary>
    [RelayCommand]
    private Task OpenStatisticsAsync() => _navigationService.NavigateToAsync("//StatisticsPage");

    [RelayCommand]
    public void OpenMenu()
    {
        _ = _navigationService.OpenFlyoutAsync();
    }

    [RelayCommand]
    public async Task GoToNewEntryAsync()
    {
        await _navigationService.NavigateToAsync("DiaryDetail");
    }


    [RelayCommand]
    public async Task GoToNewTodoAsync()
    {
        var selectedDate = Uri.EscapeDataString(CalendarSection.GetSelectedDate().ToString("O", CultureInfo.InvariantCulture));
        await _navigationService.NavigateToAsync($"TodoDetail?Date={selectedDate}");
    }

    [RelayCommand]
    public async Task OpenCreateItemAsync()
    {
        if (IsPlannerMode)
        {
            await GoToNewTodoAsync();
            return;
        }

        await GoToNewEntryAsync();
    }

    [RelayCommand]
    public async Task GoToEntryDetailsAsync(DiaryEntryViewModel entry)
    {
        if (entry == null) return;
        await _navigationService.NavigateToAsync($"DiaryDetail?Id={entry.Id}");
    }
}
