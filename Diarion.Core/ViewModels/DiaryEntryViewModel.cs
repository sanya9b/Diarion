using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models;
using Diarion.Services;

namespace Diarion.ViewModels;

public partial class DiaryEntryViewModel : ObservableObject
{
    public DiaryEntry Model { get; }

    private readonly PromptLibrary? _promptLibrary;

    /// <summary>
    /// The library is optional so the view model stays constructible from a bare entry. Without it the
    /// guided prompt simply does not render — there is nothing to resolve a stored reference against.
    /// </summary>
    public DiaryEntryViewModel(DiaryEntry model, PromptLibrary? promptLibrary = null)
    {
        Model = model;
        _promptLibrary = promptLibrary;
        _id = model.Id;
        _date = model.Date;
        _sleepStart = model.SleepStart;
        _sleepEnd = model.SleepEnd;
        _sleepQuality = model.SleepQuality;
        _sleepNotes = model.SleepNotes;
        _cycleDay = model.CycleDay;
        _healthStatus = model.HealthStatus;
        _isIntimateLifeDone = model.IsIntimateLifeDone;
        _intimateLife = model.IntimateLife;
        _healthNotes = model.HealthNotes;
        _isBreakfastDone = model.IsBreakfastDone;
        _breakfastFood = model.BreakfastFood;
        _isSecondBreakfastDone = model.IsSecondBreakfastDone;
        _secondBreakfastFood = model.SecondBreakfastFood;
        _isLunchDone = model.IsLunchDone;
        _lunchFood = model.LunchFood;
        _isSnackDone = model.IsSnackDone;
        _snackFood = model.SnackFood;
        _isDinnerDone = model.IsDinnerDone;
        _dinnerFood = model.DinnerFood;
        _triggers = model.Triggers;
        _gratitude = model.Gratitude;
        _soulFood = model.SoulFood;
        _supportForOthers = model.SupportForOthers;
        _promptResourceKey = model.PromptResourceKey;
        _promptAnswer = model.PromptAnswer;
        _title = model.Title;
        _content = model.Content;
        _createdAt = model.CreatedAt;
        _emotion = model.Emotion;

        if (model.HabitsList != null)
        {
            foreach (var h in model.HabitsList)
            {
                Habits.Add(new HabitItemViewModel(h));
            }
        }

        Habits.CollectionChanged += (s, e) => UpdateModelHabits();

        BuildHourlyMood(model);
        RefreshMoodSelection();
        RefreshPrompt();
        RefreshPromptText();
    }

    private void UpdateModelHabits()
    {
        Model.HabitsList.Clear();
        foreach (var h in Habits)
        {
            h.SyncToModel();
            Model.HabitsList.Add(h.Model);
        }
    }

    // --- Hourly mood ---

    public const int FirstHour = MoodAggregate.FirstHour;
    public const int LastHour = MoodAggregate.LastHour;

    /// <summary>
    /// One slot per waking hour, always materialised so the grid has a stable shape. Slots left at
    /// <see cref="Emotion.None"/> are dropped on the way back to the model rather than stored.
    /// </summary>
    public ObservableCollection<HourMoodViewModel> HourlyMood { get; } = new();

    /// <summary>Which hour the emotion row writes to; null means the day-level scalar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentMood))]
    [NotifyPropertyChangedFor(nameof(IsHourSelected))]
    private int? _selectedHour;

    public bool IsHourSelected => SelectedHour != null;

    partial void OnSelectedHourChanged(int? value)
    {
        // Moving between hours closes the bubble: it belonged to the hour that was being edited.
        IsRefinementOpen = false;
        RefreshMoodSelection();
        RefreshHourChip();
    }

    /// <summary>
    /// What the emotion row should show as selected: the chosen hour's mood while an hour is picked,
    /// otherwise the day-level scalar. Without this the row would keep highlighting the day's mood
    /// while the user edits an hour.
    /// </summary>
    public Emotion CurrentMood => SelectedHour is int hour
        ? HourlyMood.FirstOrDefault(h => h.Hour == hour)?.Mood ?? Emotion.None
        : Emotion;

    private void BuildHourlyMood(DiaryEntry model)
    {
        for (var hour = FirstHour; hour <= LastHour; hour++)
        {
            var stored = model.HourlyMood?.FirstOrDefault(h => h.Hour == hour);
            HourlyMood.Add(new HourMoodViewModel(hour, stored?.Mood ?? Emotion.None));
        }
    }

    private void UpdateModelHourlyMood()
    {
        Model.HourlyMood.Clear();
        foreach (var h in HourlyMood.Where(h => h.Mood != Emotion.None))
        {
            Model.HourlyMood.Add(new HourMood { Hour = h.Hour, Mood = h.Mood });
        }
    }

    /// <summary>
    /// From the hour picker. The row becomes that hour's row and the picker goes away so the row is
    /// reachable. Tapping the chosen hour again returns the row to the day.
    /// </summary>
    [RelayCommand]
    private void SelectHour(HourMoodViewModel item)
    {
        if (item == null) return;

        SelectedHour = SelectedHour == item.Hour ? null : item.Hour;
        foreach (var h in HourlyMood) h.IsSelected = h.Hour == SelectedHour;
        IsHourPickerOpen = false;
    }

    /// <summary>The ✕ beside the hours chip: back to the day, keeping whatever the hour got.</summary>
    [RelayCommand]
    private void ExitHourMode()
    {
        SelectedHour = null;
        foreach (var h in HourlyMood) h.IsSelected = false;
        IsHourPickerOpen = false;
    }

    // --- Hour picker: a bubble off the hours chip ---

    /// <summary>Whether the hour grid is out. View state, kept here so it is testable.</summary>
    [ObservableProperty]
    private bool _isHourPickerOpen;

    /// <summary>The hours chip. One bubble at a time: opening this one puts the refinement away.</summary>
    [RelayCommand]
    private void OpenHourPicker()
    {
        IsRefinementOpen = false;
        IsHourPickerOpen = !IsHourPickerOpen;
    }

    [RelayCommand]
    private void CloseHourPicker() => IsHourPickerOpen = false;

    /// <summary>Hours with a mood logged, for the chip's count.</summary>
    public int LoggedHourCount => HourlyMood.Count(h => h.HasMood);

    /// <summary>
    /// What the hours chip says: the chosen hour while the row speaks for an hour ("14:00"), otherwise
    /// the label, with a count of logged hours once there are any. The chip is how the user can tell
    /// which of the two the row is talking about.
    /// </summary>
    public string HourChipText
    {
        get
        {
            if (SelectedHour is int hour) return $"{hour:00}:00";

            var label = Diarion.Resources.Localization.AppResources.MoodHourlyLabel;
            return LoggedHourCount > 0 ? $"{label} · {LoggedHourCount}" : label;
        }
    }

    /// <summary>
    /// What the hours chip shows beside its clock: the chosen hour while the row speaks for one ("14:00"),
    /// otherwise how many hours carry a mood, and nothing at all before the first — then the chip is
    /// just the clock. State, never a caption: <see cref="HourChipText"/> stays the spoken label.
    /// </summary>
    public string HourChipBadge => SelectedHour is int hour
        ? $"{hour:00}:00"
        : LoggedHourCount > 0 ? LoggedHourCount.ToString(System.Globalization.CultureInfo.CurrentCulture) : string.Empty;

    public bool HasHourChipBadge => HourChipBadge.Length > 0;

    /// <summary>True while the row speaks for an hour that already has a mood: the chip wears its colour.</summary>
    public bool IsHourChipFilled => SelectedHour is int hour
        && (HourlyMood.FirstOrDefault(h => h.Hour == hour)?.HasMood ?? false);

    /// <summary>The theme key for the chip's fill layer: the chosen hour's mood hue; null (see-through) otherwise.</summary>
    public string? HourChipFillColorKey
    {
        get
        {
            if (SelectedHour is not int hour) return null;
            var mood = HourlyMood.FirstOrDefault(h => h.Hour == hour)?.Mood ?? Emotion.None;
            return mood == Emotion.None ? null : mood.ToQuadrant().ToThemeKey();
        }
    }

    private void RefreshHourChip()
    {
        OnPropertyChanged(nameof(LoggedHourCount));
        OnPropertyChanged(nameof(HourChipText));
        OnPropertyChanged(nameof(HourChipBadge));
        OnPropertyChanged(nameof(HasHourChipBadge));
        OnPropertyChanged(nameof(IsHourChipFilled));
        OnPropertyChanged(nameof(HourChipFillColorKey));
    }

    // --- Mood row: five faces, a bubble of precise states ---

    /// <summary>
    /// The five faces, left to right from unpleasant to pleasant: Sad, Anxious, Neutral, Calm, Happy.
    /// Each face is a quadrant of the circumplex (Neutral the origin); the quadrant's other emotions
    /// live in the bubble that opens from the face. Quadrant names never appear on the row — people
    /// think "tired", not "unpleasant, calm".
    /// </summary>
    public IReadOnlyList<MoodQuadrantViewModel> Quadrants { get; } = new[]
    {
        new MoodQuadrantViewModel(EmotionQuadrant.UnpleasantCalm, column: 0),
        new MoodQuadrantViewModel(EmotionQuadrant.UnpleasantEnergetic, column: 1),
        new MoodQuadrantViewModel(EmotionQuadrant.Neutral, column: 2),
        new MoodQuadrantViewModel(EmotionQuadrant.PleasantCalm, column: 3),
        new MoodQuadrantViewModel(EmotionQuadrant.PleasantEnergetic, column: 4)
    };

    /// <summary>
    /// The emotions of the quadrant <see cref="CurrentMood"/> sits in, representative first. Rebuilt
    /// only when the quadrant changes, so choosing chips within one quadrant never re-creates them.
    /// Empty with nothing or Neutral chosen: there is nothing to refine.
    /// </summary>
    public ObservableCollection<MoodChipViewModel> Refinements { get; } = new();

    private EmotionQuadrant _refinementQuadrant = EmotionQuadrant.None;

    /// <summary>Whether the bubble under the chosen face is out. View state, kept here so it is testable.</summary>
    [ObservableProperty]
    private bool _isRefinementOpen;

    /// <summary>A tap anywhere outside the bubble, or a scroll, puts it away. The mood stays.</summary>
    [RelayCommand]
    private void CloseRefinement() => IsRefinementOpen = false;

    public EmotionQuadrant CurrentQuadrant => CurrentMood.ToQuadrant();

    public bool HasRefinements => Refinements.Count > 0;

    /// <summary>Which face the caption and the bubble's tail sit under; the middle when nothing is chosen.</summary>
    public int SelectedColumn => Quadrants.FirstOrDefault(q => q.IsSelected)?.Column ?? 2;

    public bool HasCurrentMood => CurrentMood != Emotion.None;

    /// <summary>
    /// The chosen face's glyph, for the copy of the face the refinement panel draws over the real one
    /// while it is out. Empty when nothing is chosen.
    /// </summary>
    public string CurrentEmoji => CurrentQuadrant.ToEmoji();

    /// <summary>
    /// The picture set the five faces are drawn in (spec 18). Not part of the day: the main screen sets
    /// it from the device preference when the day opens and when the preference changes.
    /// </summary>
    [ObservableProperty]
    private MoodIconSet _iconSet;

    partial void OnIconSetChanged(MoodIconSet value)
    {
        foreach (var face in Quadrants) face.IconSet = value;
    }

    /// <summary>The one word on the row: the precise state chosen, shown under its face.</summary>
    public string CurrentMoodName => HasCurrentMood ? CurrentMood.ToLocalizedName() : string.Empty;

    /// <summary>
    /// The theme key of the chosen quadrant's hue for that word; null when nothing is chosen. A key
    /// rather than a colour so each theme decides what a highlight looks like: the pink theme paints
    /// every highlight in pinks, the brand themes use the quadrant's accent.
    /// </summary>
    public string? CurrentColorKey => HasCurrentMood ? CurrentQuadrant.ToThemeKey() : null;

    /// <summary>
    /// A face. The first tap records the quadrant's representative emotion (Sad, Anxious, Neutral, Calm
    /// or Happy — the two-tap promise of spec 05 holds) and opens the bubble with the precise states.
    /// Tapping the chosen face again only toggles the bubble; the mood stays until <see cref="ClearMood"/>.
    /// </summary>
    [RelayCommand]
    private void SelectQuadrant(EmotionQuadrant quadrant)
    {
        if (quadrant == EmotionQuadrant.None) return;

        if (CurrentQuadrant == quadrant)
        {
            IsRefinementOpen = HasRefinements && !IsRefinementOpen;
            return;
        }

        WriteMood(quadrant.Representative());
        IsRefinementOpen = HasRefinements;
    }

    /// <summary>A chip in the bubble: the precise state. Choosing one closes the bubble.</summary>
    [RelayCommand]
    private void SelectEmotion(Emotion emotion)
    {
        WriteMood(emotion);
        IsRefinementOpen = false;
    }

    /// <summary>Un-logs the day, or the selected hour. Lives in the bubble, so a stray double tap cannot do it.</summary>
    [RelayCommand]
    private void ClearMood()
    {
        WriteMood(Emotion.None);
        IsRefinementOpen = false;
    }

    // With no hour selected the row writes the day-level scalar, exactly as before; with an hour
    // selected it writes that hour instead. Either way PropertyChanged reaches the main ViewModel,
    // which triggers the debounced auto-save.
    private void WriteMood(Emotion emotion)
    {
        if (SelectedHour is not int hour)
        {
            Emotion = emotion;
            return;
        }

        var slot = HourlyMood.FirstOrDefault(h => h.Hour == hour);
        if (slot == null) return;

        slot.Mood = emotion;
        OnPropertyChanged(nameof(CurrentMood));
        UpdateModelHourlyMood();
        RefreshPrompt();
        RefreshMoodSelection();
        RefreshHourChip();
    }

    /// <summary>Brings the faces, the caption and the chips in line with <see cref="CurrentMood"/>.</summary>
    private void RefreshMoodSelection()
    {
        var mood = CurrentMood;
        var quadrant = mood.ToQuadrant();

        foreach (var face in Quadrants) face.IsSelected = face.Quadrant == quadrant;

        if (quadrant != _refinementQuadrant)
        {
            _refinementQuadrant = quadrant;
            Refinements.Clear();
            if (quadrant != EmotionQuadrant.None && quadrant != EmotionQuadrant.Neutral)
            {
                foreach (var emotion in quadrant.Emotions())
                {
                    Refinements.Add(new MoodChipViewModel(emotion));
                }
            }
            OnPropertyChanged(nameof(HasRefinements));
        }

        foreach (var chip in Refinements) chip.IsSelected = chip.Emotion == mood;

        if (!HasRefinements) IsRefinementOpen = false;

        OnPropertyChanged(nameof(CurrentQuadrant));
        OnPropertyChanged(nameof(SelectedColumn));
        OnPropertyChanged(nameof(HasCurrentMood));
        OnPropertyChanged(nameof(CurrentMoodName));
        OnPropertyChanged(nameof(CurrentColorKey));
        OnPropertyChanged(nameof(CurrentEmoji));
    }

    [ObservableProperty]
    private Guid _id;

    partial void OnIdChanged(Guid value) => Model.Id = value;

    [ObservableProperty]
    private DateTime _date;

    partial void OnDateChanged(DateTime value) => Model.Date = value;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSleepStart))]
    [NotifyPropertyChangedFor(nameof(IsSleepStartEmpty))]
    [NotifyPropertyChangedFor(nameof(SleepDurationText))]
    [NotifyPropertyChangedFor(nameof(SleepStartTime))]
    [NotifyPropertyChangedFor(nameof(ShownSleepStart))]
    [NotifyPropertyChangedFor(nameof(HasShownSleepStart))]
    [NotifyPropertyChangedFor(nameof(IsShownSleepStartEmpty))]
    private TimeSpan? _sleepStart;

    partial void OnSleepStartChanged(TimeSpan? value) => Model.SleepStart = value;

    public bool HasSleepStart => SleepStart.HasValue;
    public bool IsSleepStartEmpty => !SleepStart.HasValue;

    /// <summary>
    /// The picker's value: it opens at what the field shows, and a time picked in it is typed. A
    /// two-way binding hands the value it was just given straight back, and the picker itself does
    /// so on Windows: that is not a person typing. Seen in a sandbox run on 2026-12-10, where the
    /// night Health measured came back as typed and the day saved itself. So the time the field
    /// already shows is never taken as typed.
    /// </summary>
    public TimeSpan SleepStartTime
    {
        get => ShownSleepStart ?? TimeSpan.Zero;
        set
        {
            if (value != SleepStartTime)
            {
                SleepStart = value;
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSleepEnd))]
    [NotifyPropertyChangedFor(nameof(IsSleepEndEmpty))]
    [NotifyPropertyChangedFor(nameof(SleepDurationText))]
    [NotifyPropertyChangedFor(nameof(SleepEndTime))]
    [NotifyPropertyChangedFor(nameof(ShownSleepEnd))]
    [NotifyPropertyChangedFor(nameof(HasShownSleepEnd))]
    [NotifyPropertyChangedFor(nameof(IsShownSleepEndEmpty))]
    private TimeSpan? _sleepEnd;

    partial void OnSleepEndChanged(TimeSpan? value) => Model.SleepEnd = value;

    public bool HasSleepEnd => SleepEnd.HasValue;
    public bool IsSleepEndEmpty => !SleepEnd.HasValue;

    /// <summary>The same for the end of the night; see <see cref="SleepStartTime"/>.</summary>
    public TimeSpan SleepEndTime
    {
        get => ShownSleepEnd ?? TimeSpan.Zero;
        set
        {
            if (value != SleepEndTime)
            {
                SleepEnd = value;
            }
        }
    }

    /// <summary>
    /// The length of the night in the block's header: from the two times the fields show, typed or
    /// measured. A measured night kept without its times shows the hours Health counted.
    /// </summary>
    public string SleepDurationText
    {
        get
        {
            // The one rule for a night's length, the same the statistics count by.
            var measured = new Diarion.Services.Health.MeasuredNight(
                _measuredSleepStart, _measuredSleepEnd, _measuredSleepHours ?? 0, null);
            if (Diarion.Services.Health.ShownNight.Length(SleepStart, SleepEnd, measured) is not { } duration)
            {
                return string.Empty;
            }

            return $"{(int)duration.TotalHours:00} {Diarion.Resources.Localization.AppResources.HoursShort} {duration.Minutes:00} {Diarion.Resources.Localization.AppResources.MinutesShort}";
        }
    }

    // What Apple Health measured for the night (spec 23, D17). Not the entry's: never in the model.
    private TimeSpan? _measuredSleepStart;
    private TimeSpan? _measuredSleepEnd;
    private double? _measuredSleepHours;
    private int _measuredSleepQuality;

    /// <summary>
    /// The properties a measured night changes. None of them is the entry's own, so the day screen
    /// does not save an untouched day because Health had a night for it: a typed time changes
    /// <see cref="SleepStart"/> or <see cref="SleepEnd"/> as well, and those are saved.
    /// </summary>
    public static IReadOnlyList<string> MeasuredSleepProperties { get; } =
    [
        nameof(ShownSleepStart), nameof(HasShownSleepStart), nameof(IsShownSleepStartEmpty), nameof(SleepStartTime),
        nameof(ShownSleepEnd), nameof(HasShownSleepEnd), nameof(IsShownSleepEndEmpty), nameof(SleepEndTime),
        nameof(SleepDurationText),
        nameof(ShownSleepQuality),
    ];

    /// <summary>
    /// The night Apple Health measured for this day (the owner's word, 2026-12-10: the beginning and
    /// the end fill in by themselves, and the length stands where it always does). Shown where
    /// nothing is typed and never written into the entry: it is kept with Health's days, which the
    /// copy in iCloud leaves out, and a time the person types takes its place. Nulls take it away.
    /// </summary>
    /// <param name="quality">The stars the night's score gives (D19); nought for none.</param>
    public void ShowMeasuredSleep(TimeSpan? start, TimeSpan? end, double? hours, int quality = 0)
    {
        if (_measuredSleepStart == start && _measuredSleepEnd == end && Nullable.Equals(_measuredSleepHours, hours)
            && _measuredSleepQuality == quality)
        {
            return;
        }

        _measuredSleepStart = start;
        _measuredSleepEnd = end;
        _measuredSleepHours = hours;
        _measuredSleepQuality = quality;
        foreach (var name in MeasuredSleepProperties)
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>What the "fell asleep" field shows: the typed time, else the measured one.</summary>
    public TimeSpan? ShownSleepStart => SleepStart ?? _measuredSleepStart;
    public bool HasShownSleepStart => ShownSleepStart.HasValue;
    public bool IsShownSleepStartEmpty => !ShownSleepStart.HasValue;

    /// <summary>What the "woke up" field shows, the same way.</summary>
    public TimeSpan? ShownSleepEnd => SleepEnd ?? _measuredSleepEnd;
    public bool HasShownSleepEnd => ShownSleepEnd.HasValue;
    public bool IsShownSleepEndEmpty => !ShownSleepEnd.HasValue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownSleepQuality))]
    private int _sleepQuality;

    partial void OnSleepQualityChanged(int value) => Model.SleepQuality = value;

    /// <summary>
    /// What the stars of the night show: those the person set, else those the measured night's
    /// score gives (spec 23, D19; the owner's word, 2026-12-11). Stars tapped are the person's
    /// own. The number the stars already show, handed back by a two-way binding, is not taken as
    /// tapped: see <see cref="SleepStartTime"/>.
    /// </summary>
    public int ShownSleepQuality
    {
        get => SleepQuality > 0 ? SleepQuality : _measuredSleepQuality;
        set
        {
            if (value == ShownSleepQuality)
            {
                return;
            }

            SleepQuality = value;

            // Stars taken away leave the measured ones showing: the control is told what stands now.
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    private string _sleepNotes = string.Empty;

    partial void OnSleepNotesChanged(string value) => Model.SleepNotes = value;

    /// <summary>
    /// Which day of the cycle this entry falls on, as a number. Written by the day screen rather than
    /// typed, so it is a read-only line in the health block; empty whenever tracking is off or nothing
    /// has been logged yet, which is what <see cref="HasCycleDay"/> hides the row by.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCycleDay))]
    private string _cycleDay = string.Empty;

    partial void OnCycleDayChanged(string value) => Model.CycleDay = value;

    public bool HasCycleDay => !string.IsNullOrWhiteSpace(CycleDay);

    /// <summary>
    /// The next period in words ("in ~3 days", "expected today"), written by the day screen like
    /// <see cref="CycleDay"/> but never stored: it is true of today only and goes stale by tomorrow.
    /// Empty most of the month, which is what <see cref="HasCycleOutlook"/> hides the line by.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCycleOutlook))]
    private string _cycleOutlook = string.Empty;

    public bool HasCycleOutlook => !string.IsNullOrEmpty(CycleOutlook);

    [ObservableProperty]
    private int _healthStatus;

    partial void OnHealthStatusChanged(int value) => Model.HealthStatus = value;

    [ObservableProperty]
    private bool _isIntimateLifeDone;

    partial void OnIsIntimateLifeDoneChanged(bool value) => Model.IsIntimateLifeDone = value;

    [ObservableProperty]
    private string _intimateLife = string.Empty;

    partial void OnIntimateLifeChanged(string value) => Model.IntimateLife = value;

    [ObservableProperty]
    private string _healthNotes = string.Empty;

    partial void OnHealthNotesChanged(string value) => Model.HealthNotes = value;

    /// <summary>
    /// Ticks a meal as one that happened, as a tap on its box does (spec 24, step F: a meal that
    /// was photographed). False when the tick was there already.
    /// </summary>
    public bool MarkMealDone(DayMeal meal)
    {
        switch (meal)
        {
            case DayMeal.Breakfast when !IsBreakfastDone: IsBreakfastDone = true; return true;
            case DayMeal.SecondBreakfast when !IsSecondBreakfastDone: IsSecondBreakfastDone = true; return true;
            case DayMeal.Lunch when !IsLunchDone: IsLunchDone = true; return true;
            case DayMeal.Snack when !IsSnackDone: IsSnackDone = true; return true;
            case DayMeal.Dinner when !IsDinnerDone: IsDinnerDone = true; return true;
            default: return false;
        }
    }

    [ObservableProperty]
    private bool _isBreakfastDone;

    partial void OnIsBreakfastDoneChanged(bool value) => Model.IsBreakfastDone = value;

    [ObservableProperty]
    private string _breakfastFood = string.Empty;

    partial void OnBreakfastFoodChanged(string value) => Model.BreakfastFood = value;

    [ObservableProperty]
    private bool _isSecondBreakfastDone;

    partial void OnIsSecondBreakfastDoneChanged(bool value) => Model.IsSecondBreakfastDone = value;

    [ObservableProperty]
    private string _secondBreakfastFood = string.Empty;

    partial void OnSecondBreakfastFoodChanged(string value) => Model.SecondBreakfastFood = value;

    [ObservableProperty]
    private bool _isLunchDone;

    partial void OnIsLunchDoneChanged(bool value) => Model.IsLunchDone = value;

    [ObservableProperty]
    private string _lunchFood = string.Empty;

    partial void OnLunchFoodChanged(string value) => Model.LunchFood = value;

    [ObservableProperty]
    private bool _isSnackDone;

    partial void OnIsSnackDoneChanged(bool value) => Model.IsSnackDone = value;

    [ObservableProperty]
    private string _snackFood = string.Empty;

    partial void OnSnackFoodChanged(string value) => Model.SnackFood = value;

    [ObservableProperty]
    private bool _isDinnerDone;

    partial void OnIsDinnerDoneChanged(bool value) => Model.IsDinnerDone = value;

    [ObservableProperty]
    private string _dinnerFood = string.Empty;

    partial void OnDinnerFoodChanged(string value) => Model.DinnerFood = value;

    [ObservableProperty]
    private string _triggers = string.Empty;

    partial void OnTriggersChanged(string value) => Model.Triggers = value;

    [ObservableProperty]
    private string _gratitude = string.Empty;

    partial void OnGratitudeChanged(string value) => Model.Gratitude = value;

    [ObservableProperty]
    private string _soulFood = string.Empty;

    partial void OnSoulFoodChanged(string value) => Model.SoulFood = value;

    [ObservableProperty]
    private string _supportForOthers = string.Empty;

    partial void OnSupportForOthersChanged(string value) => Model.SupportForOthers = value;

    [ObservableProperty]
    private string _promptResourceKey = string.Empty;

    partial void OnPromptResourceKeyChanged(string value)
    {
        Model.PromptResourceKey = value;
        RefreshPromptText();
    }

    [ObservableProperty]
    private string _promptAnswer = string.Empty;

    partial void OnPromptAnswerChanged(string value) => Model.PromptAnswer = value;

    /// <summary>The day's question in the current UI language, empty when there is nothing to show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPrompt))]
    private string _promptText = string.Empty;

    /// <summary>False when the user has emptied the category the day would draw from — the card hides
    /// rather than rendering a blank question.</summary>
    public bool HasPrompt => !string.IsNullOrWhiteSpace(PromptText);

    private void RefreshPromptText() =>
        PromptText = PromptLocalization.ResolveText(_promptLibrary?.Find(PromptResourceKey));

    /// <summary>
    /// Picks the question that fits the day's mood. Re-picks while the answer is still empty — the mood
    /// is usually recorded after the day screen first opens — but never once the user has written
    /// something, so the question they are answering cannot change under them.
    /// </summary>
    public void RefreshPrompt()
    {
        if (_promptLibrary is null) return;
        if (!string.IsNullOrWhiteSpace(PromptAnswer)) return;

        var wanted = PromptSelector.SelectCategory(Emotion, Model.HourlyMood, !string.IsNullOrWhiteSpace(Gratitude));
        if (_promptLibrary.Find(PromptResourceKey)?.Category == wanted) return;

        var picked = PromptSelector.Select(
            Date, Emotion, Model.HourlyMood, !string.IsNullOrWhiteSpace(Gratitude), _promptLibrary);

        PromptResourceKey = PromptLibrary.ReferenceFor(picked);
    }

    [RelayCommand]
    private void ShufflePrompt()
    {
        if (_promptLibrary is null) return;

        var next = PromptSelector.Next(_promptLibrary.Find(PromptResourceKey), Date, _promptLibrary);
        PromptResourceKey = PromptLibrary.ReferenceFor(next);
    }

    [ObservableProperty]
    private string _title = string.Empty;

    partial void OnTitleChanged(string value) => Model.Title = value;

    [ObservableProperty]
    private string _content = string.Empty;

    partial void OnContentChanged(string value) => Model.Content = value;

    [ObservableProperty]
    private DateTime _createdAt;

    partial void OnCreatedAtChanged(DateTime value) => Model.CreatedAt = value;

    [ObservableProperty]
    private Emotion _emotion;

    partial void OnEmotionChanged(Emotion value)
    {
        Model.Emotion = value;
        OnPropertyChanged(nameof(CurrentMood));
        RefreshPrompt();
        RefreshMoodSelection();
    }

    [ObservableProperty]
    private ObservableCollection<HabitItemViewModel> _habits = new();

    public void SyncToModel()
    {
        Model.Id = Id;
        Model.Date = Date;
        Model.SleepStart = SleepStart;
        Model.SleepEnd = SleepEnd;
        Model.SleepQuality = SleepQuality;
        Model.SleepNotes = SleepNotes;
        Model.CycleDay = CycleDay;
        Model.HealthStatus = HealthStatus;
        Model.IsIntimateLifeDone = IsIntimateLifeDone;
        Model.IntimateLife = IntimateLife;
        Model.HealthNotes = HealthNotes;
        Model.IsBreakfastDone = IsBreakfastDone;
        Model.BreakfastFood = BreakfastFood;
        Model.IsSecondBreakfastDone = IsSecondBreakfastDone;
        Model.SecondBreakfastFood = SecondBreakfastFood;
        Model.IsLunchDone = IsLunchDone;
        Model.LunchFood = LunchFood;
        Model.IsSnackDone = IsSnackDone;
        Model.SnackFood = SnackFood;
        Model.IsDinnerDone = IsDinnerDone;
        Model.DinnerFood = DinnerFood;
        Model.Triggers = Triggers;
        Model.Gratitude = Gratitude;
        Model.SoulFood = SoulFood;
        Model.PromptResourceKey = PromptResourceKey;
        Model.PromptAnswer = PromptAnswer;
        Model.SupportForOthers = SupportForOthers;
        Model.Title = Title;
        Model.Content = Content;
        Model.CreatedAt = CreatedAt;
        Model.Emotion = Emotion;

        UpdateModelHabits();
        UpdateModelHourlyMood();
    }
}

/// <summary>One hour slot in the mood grid.</summary>
public partial class HourMoodViewModel : ObservableObject
{
    public HourMoodViewModel(int hour, Emotion mood)
    {
        Hour = hour;
        _mood = mood;
    }

    public int Hour { get; }

    public string HourLabel => Hour.ToString("00");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ColorKey))]
    [NotifyPropertyChangedFor(nameof(HasMood))]
    [NotifyPropertyChangedFor(nameof(AccessibilityText))]
    private Emotion _mood;

    /// <summary>Selected in the grid, so the emotion row writes here instead of the day.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Theme key of the hour's mood hue; null while unset, which the view paints see-through.</summary>
    public string? ColorKey => Mood == Emotion.None ? null : Mood.ToQuadrant().ToThemeKey();

    public bool HasMood => Mood != Emotion.None;

    public string AccessibilityText => string.Format(
        Diarion.Resources.Localization.AppResources.MoodHourAccessibility,
        Hour,
        Mood == Emotion.None
            ? Diarion.Resources.Localization.AppResources.MoodHourEmpty
            : Mood.ToLocalizedName());
}
