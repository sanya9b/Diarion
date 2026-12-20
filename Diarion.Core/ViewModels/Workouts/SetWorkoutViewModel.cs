using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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

/// <summary>An exercise of a workout by sets as its screen lists it: the name, and "3 × 8".</summary>
public partial class SetWorkoutRow : ObservableObject
{
    public SetWorkoutRow(int number, string exerciseId, string setsText)
    {
        Number = number;
        ExerciseId = exerciseId;
        Name = WorkoutText.ExerciseName(exerciseId);
        SetsText = setsText;
    }

    /// <summary>Its place in the workout, counted from one.</summary>
    public int Number { get; }

    public string ExerciseId { get; }

    public string Name { get; }

    /// <summary>"3 × 8", "3 × 0:30".</summary>
    public string SetsText { get; }

    /// <summary>What a screen reader says of the row: the name and the sets.</summary>
    public string Spoken => Name + ", " + SetsText;

    /// <summary>The figure on the screen is doing this one.</summary>
    [ObservableProperty]
    private bool _isShown;
}

/// <summary>
/// The screen of one workout by sets (spec 22, R19), before its start: the figure doing an
/// exercise of it, the exercises with their sets at the person's level of the bar, that level,
/// the warm-up and the stretch as the person wants them, and the way in.
/// </summary>
[QueryProperty(nameof(WorkoutId), WorkoutRoutes.SetWorkoutParameter)]
public partial class SetWorkoutViewModel : BaseViewModel
{
    private readonly IWorkoutCatalog _catalog;
    private readonly IProfileService _profiles;
    private readonly IWorkoutAccess _gate;
    private readonly IAccessGuard _access;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;

    private SetWorkout? _workout;

    public SetWorkoutViewModel(
        IWorkoutCatalog catalog,
        IProfileService profiles,
        IWorkoutAccess gate,
        IAccessGuard access,
        INavigationService navigation,
        IDialogService dialogs,
        TimeProvider time)
    {
        _catalog = catalog;
        _profiles = profiles;
        _gate = gate;
        _access = access;
        _navigation = navigation;
        _dialogs = dialogs;
        _time = time;

        foreach (var level in Enum.GetValues<WorkoutLevel>())
        {
            Levels.Add(new WorkoutLevelChoice(level));
        }

        // The paywall gone, with Plus or without it: the word on the button is read again.
        WeakReferenceMessenger.Default.Register<SetWorkoutViewModel, PaywallClosedMessage>(
            this, static (screen, _) => screen.ShowLock());
    }

    /// <summary>Which workout (<see cref="SetWorkout.Id"/>); set by the navigation before the screen appears.</summary>
    public string? WorkoutId { get; set; }

    // ---- The figure, as the person chose it -----------------------------------

    [ObservableProperty]
    private ExerciseFigure? _figure;

    [ObservableProperty]
    private string? _skinColor;

    [ObservableProperty]
    private string? _hairColor;

    [ObservableProperty]
    private string? _shirtColor;

    [ObservableProperty]
    private string? _shortsColor;

    /// <summary>The exercise the figure shows: the first of the workout, or the one whose row was pressed.</summary>
    [ObservableProperty]
    private string _exerciseId = string.Empty;

    // ---- What the workout is -----------------------------------------------------

    /// <summary>One line on what the workout holds.</summary>
    [ObservableProperty]
    private string _about = string.Empty;

    /// <summary>The exercises the level does, in order.</summary>
    public ObservableCollection<SetWorkoutRow> Rows { get; } = new();

    /// <summary>"4 exercises · ≈ 17 min", with the warm-up and the stretch as chosen.</summary>
    [ObservableProperty]
    private string _lengthText = string.Empty;

    /// <summary>How the workout goes: "Every exercise in 3 sets. After a set, "Done" and the rest counts down".</summary>
    [ObservableProperty]
    private string _howText = string.Empty;

    /// <summary>"Rest: 60 s between sets, 90 s between exercises".</summary>
    [ObservableProperty]
    private string _restText = string.Empty;

    // ---- The level of the bar ------------------------------------------------------

    /// <summary>
    /// The levels to choose from. The choice is the person's level for this kind of workouts (the
    /// owner, 2026-12-20): kept with the profile, and the pace of the circuits is another answer.
    /// </summary>
    public ObservableCollection<WorkoutLevelChoice> Levels { get; } = new();

    /// <summary>
    /// The workout has a level to choose: its numbers differ by level. A workout with weights
    /// has one number for everyone, the weight being the level, and shows no choice.
    /// </summary>
    [ObservableProperty]
    private bool _isLevelOffered;

    /// <summary>The workout is done with weights: the screen says how heavy to take them.</summary>
    [ObservableProperty]
    private bool _isWeightHinted;

    // ---- The warm-up and the stretch ---------------------------------------------

    [ObservableProperty]
    private bool _isWarmupOffered;

    /// <summary>The person's answer to the offer of a warm-up: the one they give for every workout of the module.</summary>
    [ObservableProperty]
    private bool _isWarmupOn;

    /// <summary>"4 exercises · 1:20": what the workout's own warm-up is, whether or not it is on.</summary>
    [ObservableProperty]
    private string _warmupText = string.Empty;

    [ObservableProperty]
    private bool _isStretchOffered;

    /// <summary>The person's answer to the offer of a stretch: the one they give for every workout of the module.</summary>
    [ObservableProperty]
    private bool _isStretchOn;

    [ObservableProperty]
    private string _stretchText = string.Empty;

    // ---- The way in -----------------------------------------------------------------

    /// <summary>"Start", or "Open with Plus".</summary>
    [ObservableProperty]
    private string _startText = string.Empty;

    /// <summary>Only Plus opens the workout, and the person has no Plus: the button says so.</summary>
    [ObservableProperty]
    private bool _isLocked;

    public async Task LoadAsync()
    {
        if (SetWorkouts.Find(WorkoutId) is not { } workout) return;

        _workout = workout;
        var profile = await _profiles.GetUserProfileAsync();
        Figure = profile.GetWorkoutFigure();
        SkinColor = profile.WorkoutSkinColor;
        HairColor = profile.WorkoutHairColor;
        ShirtColor = profile.WorkoutShirtColor;
        ShortsColor = profile.WorkoutShortsColor;

        Title = WorkoutText.WorkoutName(workout.Id);
        About = WorkoutText.WorkoutAbout(workout.Id);
        HowText = string.Format(AppResources.WorkoutSetHow, SetWorkout.SetsPerExercise);
        RestText = SetWorkoutText.Rest();
        IsLevelOffered = workout.HasLevels;
        IsWeightHinted = workout.Equipment == WorkoutEquipment.Weights;

        IsWarmupOffered = workout.Warmup.Count > 0;
        WarmupText = WorkoutText.ExerciseCount(workout.Warmup.Count) + " · " +
                     WorkoutText.Clock(workout.Warmup.Count * ProgressionProgram.WarmupMoveSeconds);

        var stretch = SetWorkoutText.Stretch(_catalog);
        IsStretchOffered = stretch.Count > 0;
        StretchText = WorkoutText.ExerciseCount(stretch.Count) + " · " +
                      WorkoutText.Clock(stretch.Count * _catalog.Timing.BlockSegmentSeconds);

        Show(profile);
        ShowLock();
    }

    /// <summary>The workout as the profile's answers shape it: the level, the warm-up, the stretch.</summary>
    private void Show(UserProfile profile)
    {
        if (_workout is not { } workout) return;

        var level = profile.WorkoutBarLevel;
        foreach (var choice in Levels)
        {
            choice.IsSelected = choice.Level == level;
        }

        IsWarmupOn = IsWarmupOffered && profile.IsWorkoutWarmupEnabled;
        IsStretchOn = IsStretchOffered && profile.IsWorkoutStretchEnabled;

        var plan = SetWorkoutPlanner.Plan(workout, level);
        var exercises = workout.ExercisesAt(level);

        // The figure stays on the exercise it shows while the level still does it.
        var shown = exercises.Any(e => e.ExerciseId == ExerciseId) ? ExerciseId : exercises[0].ExerciseId;

        Rows.Clear();
        for (var i = 0; i < exercises.Count; i++)
        {
            var exercise = exercises[i];
            Rows.Add(new SetWorkoutRow(
                i + 1,
                exercise.ExerciseId,
                SetWorkoutText.Sets(exercise.Unit, SetWorkout.SetsPerExercise, exercise.Amount(level)))
            {
                IsShown = exercise.ExerciseId == shown
            });
        }

        ExerciseId = shown;
        LengthText = WorkoutText.ExerciseCount(plan.ExerciseCount) + " · " +
                     SetWorkoutText.Length(SetWorkoutText.Seconds(workout, plan, _catalog, IsWarmupOn, IsStretchOn));
    }

    private void ShowLock()
    {
        IsLocked = _gate.IsPlusNeeded;
        StartText = IsLocked ? AppResources.WorkoutOpenWithPlus : AppResources.WorkoutStartButton;
    }

    /// <summary>A row pressed: the figure shows its exercise.</summary>
    [RelayCommand]
    private void ShowExercise(SetWorkoutRow? row)
    {
        if (row is null) return;

        foreach (var other in Rows)
        {
            other.IsShown = ReferenceEquals(other, row);
        }

        ExerciseId = row.ExerciseId;
    }

    /// <summary>The level of the bar, chosen here and kept: the numbers and the forms follow it at once.</summary>
    [RelayCommand]
    private async Task SelectLevelAsync(WorkoutLevelChoice? choice)
    {
        if (choice is null || choice.IsSelected || !IsLevelOffered) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutBarLevel = choice.Level;
        await _profiles.SaveUserProfileAsync(profile);
        Show(profile);
    }

    /// <summary>The answer to the offer of a warm-up, given here and kept for every workout of the module.</summary>
    [RelayCommand]
    private async Task ToggleWarmupAsync()
    {
        if (!IsWarmupOffered) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutWarmupEnabled = !profile.IsWorkoutWarmupEnabled;
        await _profiles.SaveUserProfileAsync(profile);
        Show(profile);
    }

    /// <summary>The answer to the offer of a stretch, given here and kept for every workout of the module.</summary>
    [RelayCommand]
    private async Task ToggleStretchAsync()
    {
        if (!IsStretchOffered) return;

        var profile = await _profiles.GetUserProfileAsync();
        profile.IsWorkoutStretchEnabled = !profile.IsWorkoutStretchEnabled;
        await _profiles.SaveUserProfileAsync(profile);
        Show(profile);
    }

    /// <summary>
    /// Into the workout. The tier and the diary's rule are asked first; before the very first
    /// session of the module the person reads the health notice once (D16), and declining it
    /// leaves them here.
    /// </summary>
    [RelayCommand]
    private async Task StartAsync()
    {
        if (_workout is not { } workout || !MayStart()) return;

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

        await _navigation.NavigateToAsync(
            WorkoutRoutes.SetWorkoutSession,
            new Dictionary<string, object> { [WorkoutRoutes.SetWorkoutParameter] = workout.Id });
    }

    [RelayCommand]
    private Task CloseAsync() => _navigation.NavigateBackAsync();

    /// <summary>The workouts by sets are Plus's (D14): without Plus the way in leads to the Plus screen.</summary>
    private bool MayStart()
    {
        if (!_gate.IsPlusNeeded) return MayWrite();

        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.PlusNeeded));
        return false;
    }

    /// <summary>A read-only diary changes nothing and is shown why.</summary>
    private bool MayWrite()
    {
        if (_access.CanWrite) return true;

        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
        return false;
    }
}
