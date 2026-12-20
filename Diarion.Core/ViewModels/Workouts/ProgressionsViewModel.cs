using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Diarion.Messages;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>
/// A program to a result as the fourth leaf of the module shows it (spec 22, R18; the owner chose
/// cards of "goal, bar of progress, next day"): where the person stands and when the next day is.
/// </summary>
public partial class ProgressionCard : ObservableObject
{
    public ProgressionCard(string programId)
    {
        ProgramId = programId;
        Name = ProgressionText.Name(programId);
    }

    public string ProgramId { get; }

    public string Name { get; }

    /// <summary>
    /// What stands over the card: the name of the kind of workouts that begins with it ("No
    /// equipment", "Pull-up bar and dip bars"). Empty for every other card.
    /// </summary>
    public string KindTitle { get; init; } = string.Empty;

    public bool HasKindTitle => KindTitle.Length > 0;

    /// <summary>The exercise the card pictures: the one of the step being climbed, else the program's own.</summary>
    public string ExerciseId { get; private set; } = string.Empty;

    /// <summary>The still picture of that exercise, as a file; null until one is drawn.</summary>
    [ObservableProperty]
    private string? _picture;

    /// <summary>"Goal: 20 in one go": the step being climbed, or the top one of a program not begun.</summary>
    [ObservableProperty]
    private string _goalText = string.Empty;

    /// <summary>"Now: 12"; empty until a test has said.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLevelText))]
    private string _levelText = string.Empty;

    public bool HasLevelText => LevelText.Length > 0;

    /// <summary>How far the person is on the way to the step, from 0 to 1.</summary>
    [ObservableProperty]
    private double _share;

    /// <summary>"Step 2 of 6"; empty for a program not begun.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStepText))]
    private string _stepText = string.Empty;

    public bool HasStepText => StepText.Length > 0;

    /// <summary>"Next day: today", "Starts with a test", "Program completed".</summary>
    [ObservableProperty]
    private string _nextText = string.Empty;

    /// <summary>The program is being followed.</summary>
    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isCompleted;

    /// <summary>The next day of the program waits to be done today.</summary>
    [ObservableProperty]
    private bool _isDue;

    /// <summary>Only Plus opens the program, and the person has no Plus.</summary>
    [ObservableProperty]
    private bool _isLocked;

    /// <summary>Fills the card from where the person stands on <paramref name="today"/>.</summary>
    public void Show(ProgressionStatus status, DateTime today)
    {
        ArgumentNullException.ThrowIfNull(status);

        var program = status.Program;
        ExerciseId = (status.IsActive ? status.Step?.ExerciseId : null) ?? program.MainExerciseId;
        IsActive = status.IsActive;
        IsCompleted = status.IsCompleted;
        IsDue = status.IsActive && status.IsDueOn(today);

        // Followed, and the first test is done: before it nobody knows which step is the person's.
        if (status.IsActive && status.Days.Count > 0 && status.Step is { } step)
        {
            GoalText = string.Format(AppResources.WorkoutProgressionGoalLabel, ProgressionText.StepInHand(program, step));
            LevelText = status.Level is { } level
                ? string.Format(AppResources.WorkoutProgressionLevelNow, ProgressionText.Amount(program.Unit, level))
                : string.Empty;
            Share = status.ShareOfStep;
            StepText = string.Format(AppResources.WorkoutProgressionStepOf, status.StepIndex + 1, program.Steps.Count);
            NextText = string.Format(
                AppResources.WorkoutProgressionNextDay,
                ProgressionText.Day(status.NextDate(today) ?? today, today));
            return;
        }

        // Not begun, not tested yet, left or climbed to the top: the card speaks of the program as a whole.
        GoalText = string.Format(AppResources.WorkoutProgressionGoalLabel, ProgressionText.Goal(program, program.Steps[^1]));
        LevelText = string.Empty;
        Share = status.IsCompleted ? 1 : 0;
        StepText = status.IsCompleted
            ? string.Format(AppResources.WorkoutProgressionStepOf, program.Steps.Count, program.Steps.Count)
            : string.Empty;
        NextText = status.IsCompleted ? AppResources.WorkoutProgressionCompleted : AppResources.WorkoutProgressionNotBegun;
    }
}

/// <summary>
/// The fourth leaf of the module: the programs to a result, a card each (spec 22, R18). The leaf
/// starts nothing itself: a card leads to the screen of its program.
/// </summary>
public partial class ProgressionsViewModel : ObservableObject
{
    private readonly IProgressionService _progressions;
    private readonly IWorkoutAccess _gate;
    private readonly INavigationService _navigation;

    public ProgressionsViewModel(IProgressionService progressions, IWorkoutAccess gate, INavigationService navigation)
    {
        _progressions = progressions;
        _gate = gate;
        _navigation = navigation;

        // The cards stand from the first moment, in the app's order; the database fills them in.
        // The programs stand by what they need, and the name of a kind is over its first card.
        WorkoutEquipment? kind = null;
        foreach (var program in ProgressionPrograms.All)
        {
            var card = new ProgressionCard(program.Id)
            {
                KindTitle = program.Equipment == kind ? string.Empty : WorkoutText.EquipmentName(program.Equipment)
            };
            kind = program.Equipment;
            card.Show(ProgressionStatus.From(program, null, []), DateTime.Today);
            Cards.Add(card);
        }

        ShowLocks();
    }

    public ObservableCollection<ProgressionCard> Cards { get; } = new();

    /// <summary>How many programs wait to be done today: the leaf's mark.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDue))]
    private int _dueCount;

    public bool HasDue => DueCount > 0;

    /// <summary>
    /// Reads where the person stands in every program. <paramref name="pictureOf"/> gives the
    /// still picture of an exercise as the module has drawn it for the person's figure.
    /// </summary>
    public async Task LoadAsync(DateTime today, Func<string, string?>? pictureOf = null)
    {
        var statuses = await _progressions.GetStatusesAsync();
        foreach (var status in statuses)
        {
            var card = Cards.FirstOrDefault(c => c.ProgramId == status.Program.Id);
            if (card is null) continue;

            card.Show(status, today);
        }

        if (pictureOf is not null) ShowPictures(pictureOf);
        DueCount = Cards.Count(card => card.IsDue);
        ShowLocks();
    }

    /// <summary>The pictures as the module has them now: drawn late, or of another look.</summary>
    public void ShowPictures(Func<string, string?> pictureOf)
    {
        ArgumentNullException.ThrowIfNull(pictureOf);
        foreach (var card in Cards)
        {
            card.Picture = pictureOf(card.ExerciseId);
        }
    }

    /// <summary>What only Plus opens, as the guard says now; read again when the paywall goes.</summary>
    public void ShowLocks()
    {
        foreach (var card in Cards)
        {
            card.IsLocked = _gate.IsPlusNeeded;
        }
    }

    /// <summary>
    /// A card leads to its program. Without Plus it leads to the Plus screen: the programs to a
    /// result are Plus's, like everything of the module but the classic circuit (D14).
    /// </summary>
    [RelayCommand]
    private Task OpenAsync(ProgressionCard? card)
    {
        if (card is null) return Task.CompletedTask;

        if (_gate.IsPlusNeeded)
        {
            WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.PlusNeeded));
            return Task.CompletedTask;
        }

        return _navigation.NavigateToAsync(
            WorkoutRoutes.Progression,
            new Dictionary<string, object> { [WorkoutRoutes.ProgramParameter] = card.ProgramId });
    }
}
