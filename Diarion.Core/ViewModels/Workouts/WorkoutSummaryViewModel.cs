using System;
using System.Globalization;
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
/// level when two sessions in a row said the same, and then the usual mood of the day, which may
/// be passed over. Nothing here is required: "done" leaves at any moment.
/// </summary>
[QueryProperty(nameof(Session), WorkoutRoutes.SessionParameter)]
public partial class WorkoutSummaryViewModel : BaseViewModel
{
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly IDiaryService _diary;
    private readonly IMoodIconSetService _moodIconSets;
    private readonly INavigationService _navigation;
    private readonly TimeProvider _time;

    private WorkoutSessionRecord? _session;
    private WorkoutLevel _offeredLevel;

    public WorkoutSummaryViewModel(
        IWorkoutService workouts,
        IProfileService profiles,
        IDiaryService diary,
        IMoodIconSetService moodIconSets,
        INavigationService navigation,
        TimeProvider time)
    {
        _workouts = workouts;
        _profiles = profiles;
        _diary = diary;
        _moodIconSets = moodIconSets;
        _navigation = navigation;
        _time = time;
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
        }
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

    /// <summary>Today in the diary, for the five faces; null until loaded.</summary>
    [ObservableProperty]
    private DiaryEntryViewModel? _day;

    /// <summary>Reads today's page of the diary, so the faces show the mood the day already has.</summary>
    public async Task LoadAsync()
    {
        if (Day is not null) return;

        var entry = await _diary.GetEntryForDateAsync(_time.GetLocalNow().Date);
        Day = new DiaryEntryViewModel(entry) { IconSet = _moodIconSets.Current };
    }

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

    /// <summary>A face: the mood of the day, written the way the home screen writes it.</summary>
    [RelayCommand]
    private async Task SelectMoodAsync(EmotionQuadrant quadrant)
    {
        if (Day is not { } day || quadrant == EmotionQuadrant.None) return;

        var before = day.Emotion;
        day.SelectQuadrantCommand.Execute(quadrant);

        // The precise states live in the bubble of the home screen; here one tap is the whole answer.
        day.IsRefinementOpen = false;
        if (day.Emotion == before) return;

        day.SyncToModel();
        if (!await WriteGate.TryAsync(() => _diary.SaveEntryAsync(day.Model)))
        {
            day.Emotion = before;
            day.IsRefinementOpen = false;
        }
    }

    [RelayCommand]
    private Task DoneAsync() => _navigation.NavigateBackAsync();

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
