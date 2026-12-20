using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Store;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>
/// The screen after a session (spec 22, D5): one tap for how it went, an offer to change the
/// level when two sessions in a row said the same, and then the mood, which may be passed over.
/// A session that earned a mark ("Досягнення") is told so first, under what was done.
/// The mood is the home screen's own block, whole: the five faces, the precise states under the
/// chosen one, the hours (the owner's word, 2026-12-08: "потрібно повний модуль з настроєм щоб
/// там був як на головній сторінці"). It opens at the hour of the workout, so a face is written
/// into that hour and the mood the day already has stays as it was. Nothing here is required:
/// "done" leaves at any moment.
/// <para>
/// And Health (spec 22, R16): a session done on the phone goes there by itself once the person has
/// said so. The first time nobody has said anything, so this screen asks, once, and the session
/// that has just ended is written with the yes; afterwards it only says what was written.
/// </para>
/// </summary>
[QueryProperty(nameof(Session), WorkoutRoutes.SessionParameter)]
[QueryProperty(nameof(Progression), WorkoutRoutes.ProgressionParameter)]
public partial class WorkoutSummaryViewModel : BaseViewModel
{
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly IDiaryService _diary;
    private readonly IMoodIconSetService _moodIconSets;
    private readonly INavigationService _navigation;
    private readonly TimeProvider _time;
    private readonly IWorkoutHealthWriter? _health;

    private WorkoutSessionRecord? _session;
    private WorkoutLevel _offeredLevel;

    public WorkoutSummaryViewModel(
        IWorkoutService workouts,
        IProfileService profiles,
        IDiaryService diary,
        IMoodIconSetService moodIconSets,
        INavigationService navigation,
        TimeProvider time,
        IWorkoutHealthWriter? health = null)
    {
        _workouts = workouts;
        _profiles = profiles;
        _diary = diary;
        _moodIconSets = moodIconSets;
        _navigation = navigation;
        _time = time;
        _health = health;
    }

    /// <summary>The record the session screen has just written; set by the navigation.</summary>
    public WorkoutSessionRecord? Session
    {
        get => _session;
        set
        {
            _session = value;
            if (value is null) return;

            Title = WorkoutText.SessionName(value);
            DurationText = WorkoutText.Clock(value.ActiveSeconds);
            ExercisesText = string.Format(
                CultureInfo.CurrentCulture, AppResources.WorkoutExercisesDoneFormat, value.ExercisesDone, value.ExercisesPlanned);
            Rating = value.Rating;
            if (_progression is not null) ShowProgression(_progression);
        }
    }

    private ProgressionDayResult? _progression;

    /// <summary>
    /// Set when the session was a day of a program to a result (R18): what the day gave is said
    /// under what was done.
    /// </summary>
    public ProgressionDayResult? Progression
    {
        get => _progression;
        set
        {
            _progression = value;
            ShowProgression(value);
        }
    }

    /// <summary>What the day of a program gave: "Step reached: 20 in one go", "Test: 12", the sets as done.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgression))]
    private string _progressionTitle = string.Empty;

    public bool HasProgression => ProgressionTitle.Length > 0;

    /// <summary>
    /// "In one go: 10 → 12", the word about the easier form, or what a test gave when the line
    /// above speaks of the step it reached; empty when there is nothing to add.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgressionDetail))]
    private string _progressionDetail = string.Empty;

    public bool HasProgressionDetail => ProgressionDetail.Length > 0;

    /// <summary>"Next day: Wednesday"; empty once the program is climbed to the top.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgressionNext))]
    private string _progressionNext = string.Empty;

    public bool HasProgressionNext => ProgressionNext.Length > 0;

    /// <summary>The day reached a step: the one line of the block that may be festive.</summary>
    [ObservableProperty]
    private bool _isProgressionStepReached;

    private void ShowProgression(ProgressionDayResult? result)
    {
        if (result?.Day is not { } day)
        {
            ProgressionTitle = string.Empty;
            ProgressionDetail = string.Empty;
            ProgressionNext = string.Empty;
            IsProgressionStepReached = false;
            return;
        }

        var status = result.Status;
        var program = status.Program;
        var done = ProgressionText.Done(program.Unit, day.Sets);
        var last = day.Sets.Count > 0 ? day.Sets[^1].Done : 0;

        // The second number of the card: what a test gave, or everything done in the day.
        ExercisesText = ProgressionText.Amount(
            program.Unit,
            day.Kind == ProgressionDayKind.Test ? last : day.Sets.Sum(set => set.Done));

        IsProgressionStepReached = day.StepReached;
        var reached = program.Steps[Math.Clamp(day.StepAfter - 1, 0, program.Steps.Count - 1)];
        ProgressionTitle = status.IsCompleted ? AppResources.WorkoutProgressionSummaryTop
            : day.StepReached ? string.Format(AppResources.WorkoutProgressionStepReached, ProgressionText.Goal(program, reached))
            : day.Kind == ProgressionDayKind.Test ? string.Format(AppResources.WorkoutProgressionDayTest, done)
            : done;

        ProgressionDetail = day.StepAfter < day.StepIndex && status.Step is { } easier
            ? string.Format(AppResources.WorkoutProgressionEasierForm, WorkoutText.ExerciseName(easier.ExerciseId))
            : day.LevelBefore is { } before && day.LevelAfter is { } after && before != after
                ? string.Format(
                    AppResources.WorkoutProgressionLevelChange,
                    ProgressionText.Amount(program.Unit, before),
                    ProgressionText.Amount(program.Unit, after))
                : day.Kind == ProgressionDayKind.Test && (day.StepReached || status.IsCompleted)
                    ? string.Format(AppResources.WorkoutProgressionDayTest, done)
                    : string.Empty;

        var today = _time.GetLocalNow().Date;
        ProgressionNext = status.IsActive && status.NextDate(today) is { } next
            ? string.Format(AppResources.WorkoutProgressionNextDay, ProgressionText.Day(next, today))
            : string.Empty;
    }

    /// <summary>The time actually spent, as minutes and seconds.</summary>
    [ObservableProperty]
    private string _durationText = string.Empty;

    /// <summary>"12 of 12": how many exercises were done to their end.</summary>
    [ObservableProperty]
    private string _exercisesText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRated), nameof(IsEasy), nameof(IsJustRight), nameof(IsHard))]
    private WorkoutRating _rating;

    public bool IsRated => Rating != WorkoutRating.None;

    public bool IsEasy => Rating == WorkoutRating.Easy;

    public bool IsJustRight => Rating == WorkoutRating.JustRight;

    public bool IsHard => Rating == WorkoutRating.Hard;

    /// <summary>Two sessions in a row said "easy" or "hard": the level may be changed, at the person's word only.</summary>
    [ObservableProperty]
    private bool _hasLevelOffer;

    [ObservableProperty]
    private string _levelOfferText = string.Empty;

    /// <summary>The marks this session has just earned (spec 22, "Досягнення"): none, for most sessions.</summary>
    public ObservableCollection<WorkoutMarkRow> NewMarks { get; } = new();

    [ObservableProperty]
    private bool _hasNewMarks;

    /// <summary>"New achievement", or the plural when the session earned more than one.</summary>
    [ObservableProperty]
    private string _newMarksTitle = string.Empty;

    /// <summary>
    /// Nobody has said yet whether the phone's workouts go to Health: asked here, once. The session
    /// waits with the writer for the answer.
    /// </summary>
    [ObservableProperty]
    private bool _hasHealthOffer;

    /// <summary>"Saved to Health, about 45 kcal", or where to allow it when the system says no; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHealthNote))]
    private string _healthNote = string.Empty;

    public bool HasHealthNote => HealthNote.Length > 0;

    /// <summary>The note is about something that did not happen.</summary>
    [ObservableProperty]
    private bool _isHealthNoteWarning;

    /// <summary>
    /// The day of the workout in the diary, as the mood block of the home screen shows a day,
    /// opened at the hour the workout began; null until loaded.
    /// </summary>
    [ObservableProperty]
    private DiaryEntryViewModel? _day;

    /// <summary>Every change of mood made on this screen so far: written, refused, or on its way.</summary>
    private Task _moodWrites = Task.CompletedTask;

    /// <summary>
    /// Reads the diary's page of the day the workout began and opens it at that hour, so the block
    /// shows the mood the hour already has and a tap writes there.
    /// </summary>
    public async Task LoadAsync()
    {
        if (Day is not null) return;

        await ShowNewMarksAsync();
        ShowHealth();
        _healthFollow = FollowHealthAsync();
        Day = await OpenDayAsync();
    }

    /// <summary>The person's yes: the system's sheet follows, and this session is written with it.</summary>
    [RelayCommand]
    private async Task AcceptHealthOfferAsync()
    {
        if (_health is null || !HasHealthOffer) return;

        HasHealthOffer = false;
        var asked = await _health.EnableAsync();
        ShowHealth(couldNotAsk: !asked);
    }

    /// <summary>The person's no. It is not asked again; the switch in the settings stays.</summary>
    [RelayCommand]
    private void DeclineHealthOffer()
    {
        if (_health is null || !HasHealthOffer) return;

        _health.Disable();
        ShowHealth();
    }

    /// <summary>
    /// Health may take longer than the session screen waits for it. This screen then opens with
    /// nothing said about it, and says it when the writing is done.
    /// </summary>
    private Task _healthFollow = Task.CompletedTask;

    /// <summary>Done once a writing to Health that was on its way has been heard of.</summary>
    public Task HealthHeardAsync() => _healthFollow;

    private async Task FollowHealthAsync()
    {
        if (_health is null || _session is not { } session) return;
        if (session.Source != WorkoutSource.Phone || session.ExercisesDone <= 0) return;
        if (HasHealthOffer || HasHealthNote || _health.Status != WorkoutHealthStatus.On) return;

        if (await _health.WrittenAsync(session.Id)) ShowHealth();
    }

    private void ShowHealth(bool couldNotAsk = false)
    {
        if (_health is null || _session is not { } session) return;

        // Only a session Health would take is spoken about: done here, with an exercise done to its end.
        var taken = session.Source == WorkoutSource.Phone && session.ExercisesDone > 0;
        var status = _health.Status;
        var entry = _health.EntryOf(session.Id);

        // A session the watch writes is not asked about: the question is about the phone's writing.
        HasHealthOffer = taken && !couldNotAsk && status == WorkoutHealthStatus.Offered && entry is not { ByWatch: true };

        if (entry is not null)
        {
            HealthNote = entry.ByWatch ? AppResources.WorkoutHealthByWatch
                : entry.ActiveKilocalories is { } energy
                    ? string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutHealthSavedEnergyFormat, energy)
                    : AppResources.WorkoutHealthSaved;
            IsHealthNoteWarning = false;
        }
        else if (taken && (couldNotAsk || status == WorkoutHealthStatus.Refused))
        {
            HealthNote = couldNotAsk ? AppResources.HealthCouldNotAsk : AppResources.HealthWorkoutsRefusedHint;
            IsHealthNoteWarning = true;
        }
        else
        {
            HealthNote = string.Empty;
            IsHealthNoteWarning = false;
        }
    }

    private async Task ShowNewMarksAsync()
    {
        if (_session is not { } session) return;

        var earned = WorkoutHistory.EarnedMarks(
            await _workouts.GetMarksEarnedByAsync(session.Id, _time.GetLocalNow().Date));

        NewMarks.Clear();
        foreach (var mark in earned)
        {
            NewMarks.Add(mark);
        }

        NewMarksTitle = earned.Count > 1 ? AppResources.WorkoutMarksNewMany : AppResources.WorkoutMarksNewOne;
        HasNewMarks = earned.Count > 0;
    }

    /// <summary>Done once every change of mood made so far is in the diary, or was refused.</summary>
    public Task MoodKeptAsync() => _moodWrites;

    private async Task<DiaryEntryViewModel> OpenDayAsync()
    {
        var began = WorkoutBegan();
        var entry = await _diary.GetEntryForDateAsync(began.Date);
        var day = new DiaryEntryViewModel(entry) { IconSet = _moodIconSets.Current };

        // The hour is chosen the way a press in the hours' bubble chooses it, so the bubble shows
        // it as chosen. The diary's hours run from seven to twenty-three: a workout begun outside
        // them has no hour to write into, and the block then speaks for the day, as it does on
        // the home screen before an hour is chosen.
        if (day.HourlyMood.FirstOrDefault(slot => slot.Hour == began.Hour) is { } hour)
        {
            day.SelectHourCommand.Execute(hour);
        }

        return day;
    }

    partial void OnDayChanged(DiaryEntryViewModel? oldValue, DiaryEntryViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnDayPropertyChanged;
            foreach (var hour in oldValue.HourlyMood) hour.PropertyChanged -= OnHourPropertyChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnDayPropertyChanged;
            foreach (var hour in newValue.HourlyMood) hour.PropertyChanged += OnHourPropertyChanged;
        }
    }

    // The block writes through the day's page, whatever was pressed: a face, a precise state in
    // the bubble, "clear"; into the hour that is chosen or, with none chosen, into the day. Either
    // lands in one of two places, and those are watched. Which hour is chosen and which bubble is
    // out are the block's own state and write nothing.
    private void OnDayPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiaryEntryViewModel.Emotion)) KeepMood();
    }

    private void OnHourPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HourMoodViewModel.Mood)) KeepMood();
    }

    /// <summary>
    /// The home screen keeps a change a second after it was made. This screen may be left sooner,
    /// so each change is kept as it is made, one after another.
    /// </summary>
    private void KeepMood()
    {
        if (Day is { } day) _moodWrites = WriteMoodAsync(_moodWrites, day);
    }

    private async Task WriteMoodAsync(Task before, DiaryEntryViewModel day)
    {
        // A change is announced in the middle of the command that makes it: the write waits for
        // the command to finish with the page, and for the write before it. A write that failed
        // has said so where it was awaited and does not stop this one.
        await Task.Yield();
        await Task.WhenAny(before);

        // The page was read again since (a refused write): this change went with the old one.
        if (!ReferenceEquals(day, Day)) return;

        day.SyncToModel();
        if (!await WriteGate.TryAsync(() => _diary.SaveEntryAsync(day.Model)))
        {
            // Refused: the page is read again, so the block shows what the diary really holds.
            Day = await OpenDayAsync();
        }
    }

    /// <summary>
    /// When the workout began, on the person's clock: a session begun at 23:55 belongs to that
    /// evening, whatever the date is by the time this screen opens. Now, if there is no record.
    /// </summary>
    private DateTime WorkoutBegan() => _session is { StartedAt.Year: > 1 } session
        ? TimeZoneInfo.ConvertTime(new DateTimeOffset(session.StartedAt), _time.LocalTimeZone).DateTime
        : _time.GetLocalNow().DateTime;

    /// <summary>One tap; another tap changes the answer.</summary>
    [RelayCommand]
    private async Task RateAsync(WorkoutRating rating)
    {
        if (_session is not { } session || rating == WorkoutRating.None || rating == Rating) return;

        if (!await WriteGate.TryAsync(() => _workouts.SetRatingAsync(session.Id, rating))) return;

        session.Rating = rating;
        Rating = rating;
        await RefreshLevelOfferAsync();
    }

    [RelayCommand]
    private async Task AcceptLevelOfferAsync()
    {
        if (!HasLevelOffer) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutLevel = _offeredLevel;
        await _profiles.SaveUserProfileAsync(profile);
        HasLevelOffer = false;
    }

    /// <summary>
    /// "Keep as is". Nothing is written down about the refusal: the offer comes back by itself
    /// after two more sessions that say the same (AC6).
    /// </summary>
    [RelayCommand]
    private void DeclineLevelOffer() => HasLevelOffer = false;

    /// <summary>Away from the screen. A face pressed a moment before is still on its way to the diary: it is waited for.</summary>
    [RelayCommand]
    private async Task DoneAsync()
    {
        await _moodWrites;
        await _navigation.NavigateBackAsync();
    }

    private async Task RefreshLevelOfferAsync()
    {
        var overview = await _workouts.GetOverviewAsync(_time.GetLocalNow().Date);
        var profile = await _profiles.GetUserProfileAsync();
        var target = WorkoutLevelAdvisor.Apply(profile.WorkoutLevel, overview.LevelAdvice);

        // At the top or the bottom level there is nowhere to go, whatever the ratings say.
        if (overview.LevelAdvice == WorkoutLevelAdvice.None || target == profile.WorkoutLevel)
        {
            HasLevelOffer = false;
            return;
        }

        _offeredLevel = target;
        LevelOfferText = string.Format(
            CultureInfo.CurrentCulture,
            overview.LevelAdvice == WorkoutLevelAdvice.Raise ? AppResources.WorkoutLevelOfferRaise : AppResources.WorkoutLevelOfferLower,
            WorkoutText.LevelName(target));
        HasLevelOffer = true;
    }
}
