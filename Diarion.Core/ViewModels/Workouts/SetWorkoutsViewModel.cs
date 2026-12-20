using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Diarion.Models;
using Diarion.Models.Workouts;
using Diarion.Services;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>
/// A workout by sets as the leaf of programs shows it (spec 22, R19): a card like a circuit's,
/// with the picture of its first exercise, its name, how many exercises and about how long.
/// </summary>
public partial class SetWorkoutCard : ObservableObject
{
    public SetWorkoutCard(SetWorkout workout)
    {
        ArgumentNullException.ThrowIfNull(workout);
        Workout = workout;
        Name = WorkoutText.WorkoutName(workout.Id);
    }

    public SetWorkout Workout { get; }

    public string Name { get; }

    /// <summary>The exercise the card pictures: the workout's cover, or the first one the person's level does.</summary>
    public string ExerciseId { get; private set; } = string.Empty;

    /// <summary>The still picture of that exercise, as a file; null until one is drawn.</summary>
    [ObservableProperty]
    private string? _picture;

    /// <summary>"≈ 17 min": about how long, with the warm-up and the stretch as chosen.</summary>
    [ObservableProperty]
    private string _lengthText = string.Empty;

    /// <summary>"4 exercises".</summary>
    [ObservableProperty]
    private string _exercisesText = string.Empty;

    /// <summary>Only Plus starts the workout, and the person has no Plus.</summary>
    [ObservableProperty]
    private bool _isLocked;

    /// <summary>What a screen reader says of the card: the name, how many and how long.</summary>
    public string Spoken => Name + ", " + ExercisesText + ", " + LengthText;

    /// <summary>Fills the card for a level, with the warm-up and the stretch as the person wants them.</summary>
    public void Show(IWorkoutCatalog catalog, WorkoutLevel level, bool warmup, bool stretch)
    {
        var plan = SetWorkoutPlanner.Plan(Workout, level);
        ExerciseId = Workout.CoverAt(level);
        ExercisesText = WorkoutText.ExerciseCount(plan.ExerciseCount);
        LengthText = SetWorkoutText.Length(SetWorkoutText.Seconds(Workout, plan, catalog, warmup, stretch));
        OnPropertyChanged(nameof(Spoken));
    }
}

/// <summary>The workouts by sets of one kind, under the kind's name: "Pull-up bar and dip bars".</summary>
public sealed record SetWorkoutSection(WorkoutEquipment Equipment, string Title, IReadOnlyList<SetWorkoutCard> Cards);

/// <summary>
/// The workouts by sets on the leaf of programs (spec 22, R19): a section for every kind that has
/// some, under the workouts without equipment. The leaf starts nothing itself: a card leads to the
/// screen of its workout, which shows what it holds to everyone and starts it for Plus (D14).
/// </summary>
public partial class SetWorkoutsViewModel : ObservableObject
{
    private readonly IWorkoutCatalog _catalog;
    private readonly IWorkoutAccess _gate;
    private readonly INavigationService _navigation;

    public SetWorkoutsViewModel(IWorkoutCatalog catalog, IWorkoutAccess gate, INavigationService navigation)
    {
        _catalog = catalog;
        _gate = gate;
        _navigation = navigation;

        // The cards stand from the first moment, in the app's order, a kind after a kind as the
        // catalogue names the kinds; the profile fills them in.
        Sections = catalog.Kinds
            .Where(kind => kind.Available)
            .Select(kind => new SetWorkoutSection(
                kind.Equipment,
                WorkoutText.EquipmentName(kind.Equipment),
                SetWorkouts.Of(kind.Equipment).Select(workout => new SetWorkoutCard(workout)).ToList()))
            .Where(section => section.Cards.Count > 0)
            .ToList();

        foreach (var card in Cards)
        {
            card.Show(catalog, WorkoutLevel.Beginner, warmup: false, stretch: false);
        }

        ShowLocks();
    }

    public IReadOnlyList<SetWorkoutSection> Sections { get; }

    public bool HasSections => Sections.Count > 0;

    private IEnumerable<SetWorkoutCard> Cards => Sections.SelectMany(section => section.Cards);

    /// <summary>True when the kind has workouts by sets: its place among the kinds still to come is taken.</summary>
    public bool Has(WorkoutEquipment equipment) => Sections.Any(section => section.Equipment == equipment);

    /// <summary>
    /// Fills the cards as the profile's answers shape the workouts: the level of the bar, the
    /// warm-up and the stretch. <paramref name="pictureOf"/> gives the still picture of an exercise
    /// as the module has drawn it for the person's figure.
    /// </summary>
    public void Show(UserProfile profile, Func<string, string?>? pictureOf = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var stretch = profile.IsWorkoutStretchEnabled && SetWorkoutText.Stretch(_catalog).Count > 0;
        foreach (var card in Cards)
        {
            card.Show(_catalog, profile.WorkoutBarLevel, profile.IsWorkoutWarmupEnabled && card.Workout.Warmup.Count > 0, stretch);
        }

        if (pictureOf is not null) ShowPictures(pictureOf);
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

    /// <summary>A card leads to the screen of its workout: seen by everyone, started by Plus.</summary>
    [RelayCommand]
    private Task OpenAsync(SetWorkoutCard? card) =>
        card is null
            ? Task.CompletedTask
            : _navigation.NavigateToAsync(
                WorkoutRoutes.SetWorkout,
                new Dictionary<string, object> { [WorkoutRoutes.SetWorkoutParameter] = card.Workout.Id });
}
