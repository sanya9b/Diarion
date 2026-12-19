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
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services;
using Diarion.Services.Store;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>An exercise of the workout being built, at its place in the order.</summary>
public partial class WorkoutBuilderRow : ExerciseRow
{
    /// <summary>Its place in the workout, from one.</summary>
    [ObservableProperty]
    private int _number;

    /// <summary>The first has nowhere to go up to, the last nowhere down.</summary>
    [ObservableProperty]
    private bool _canMoveUp;

    [ObservableProperty]
    private bool _canMoveDown;
}

/// <summary>
/// The builder (spec 22, "Конструктор"; the owner's word of 2026-12-08: "створити можливість
/// генерувати свої тренування з різних вправ з різних послідовностей"). A name, exercises of the
/// library in whatever order the person puts them, and the seconds of work and of rest. A built
/// workout is done once through, as written; the level does not touch it.
/// <para>
/// The exercises on offer are the library's: those the figure can show, by difficulty, the
/// warm-up moves among them. A press on an exercise puts it in. How many times it is done is the
/// business of the counter on its tile, a minus and a plus: the same exercise may be put in more
/// than once, the workout is the person's own, but a stray press adds no repeat, and a wrong one
/// is taken back in the library itself (the owner's word of 2026-12-08: "по тапу одразу додаються
/// повторення вправи але не можна зняти в тому вікні"). Nothing is kept until "Save"; leaving
/// with changes unsaved asks first.
/// </para>
/// </summary>
[QueryProperty(nameof(WorkoutId), WorkoutRoutes.CustomWorkoutParameter)]
public partial class WorkoutBuilderViewModel : BaseViewModel
{
    /// <summary>What one press on a plus or a minus changes the seconds by.</summary>
    public const int SecondsStep = 5;

    /// <summary>The most exercises a built workout holds: at the longest pace that is already hours.</summary>
    public const int MaxExercises = 40;

    private readonly IWorkoutCatalog _catalog;
    private readonly WorkoutTimelineBuilder _builder;
    private readonly IWorkoutService _workouts;
    private readonly IProfileService _profiles;
    private readonly IAccessGuard _access;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly IExercisePictureStore _pictures;
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
    private CustomWorkout? _editing;
    private string _look = string.Empty;
    private bool _loaded;
    private bool _dirty;

    public WorkoutBuilderViewModel(
        IWorkoutCatalog catalog,
        WorkoutTimelineBuilder builder,
        IWorkoutService workouts,
        IProfileService profiles,
        IAccessGuard access,
        INavigationService navigation,
        IDialogService dialogs,
        IExercisePictureStore pictures)
    {
        _catalog = catalog;
        _builder = builder;
        _workouts = workouts;
        _profiles = profiles;
        _access = access;
        _navigation = navigation;
        _dialogs = dialogs;
        _pictures = pictures;

        Title = AppResources.WorkoutBuilderTitleNew;
        foreach (var section in ExerciseLibrary.Sections(catalog))
        {
            Sections.Add(section);
        }

        ShowNumbers();
    }

    /// <summary>The id of the built workout to change, as the module's screen hands it over; nothing for a new one.</summary>
    public string? WorkoutId { get; set; }

    /// <summary>What the page draws the small pictures on and how large; the same text the module's screen uses, so the pictures are the same.</summary>
    public string PictureStyle { get; set; } = string.Empty;

    /// <summary>True while the workout has never been kept: there is nothing to delete.</summary>
    [ObservableProperty]
    private bool _isNew = true;

    [ObservableProperty]
    private string _name = string.Empty;

    /// <summary>The exercises chosen, in the order they will be done.</summary>
    public ObservableCollection<WorkoutBuilderRow> Rows { get; } = new();

    [ObservableProperty]
    private bool _hasRows;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkText))]
    private int _workSeconds = CustomWorkout.DefaultWorkSeconds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestText))]
    private int _restSeconds = CustomWorkout.DefaultRestSeconds;

    /// <summary>"30 s".</summary>
    public string WorkText => Seconds(WorkSeconds);

    /// <summary>"10 s"; "0 s" for exercises that follow each other at once.</summary>
    public string RestText => Seconds(RestSeconds);

    /// <summary>"6:30 · 9 exercises": what the workout comes to as it stands; empty while it holds nothing.</summary>
    [ObservableProperty]
    private string _summaryText = string.Empty;

    /// <summary>What stops the workout being kept, said in words; empty when nothing does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    public bool HasError => Error.Length > 0;

    /// <summary>The library to choose from, by difficulty.</summary>
    public ObservableCollection<ExerciseLibrarySection> Sections { get; } = new();

    /// <summary>The library is on the screen, over the workout.</summary>
    [ObservableProperty]
    private bool _isPickerOpen;

    /// <summary>Reads the workout to change, if there is one, and the pictures. Once: coming back to the page keeps what was typed.</summary>
    public async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;

        var profile = await _profiles.GetUserProfileAsync();
        _look = ExercisePictureLook.Of(
            profile.GetWorkoutFigure(), profile.WorkoutSkinColor, profile.WorkoutHairColor,
            profile.WorkoutShirtColor, profile.WorkoutShortsColor, PictureStyle);
        ShowPictures();

        if (Guid.TryParse(WorkoutId, out var workoutId))
        {
            _editing = (await _workouts.GetCustomWorkoutsAsync()).FirstOrDefault(w => w.Id == workoutId);
        }

        if (_editing is { } workout)
        {
            IsNew = false;
            Title = AppResources.WorkoutBuilderTitleEdit;
            Name = workout.Name;
            WorkSeconds = workout.WorkSeconds;
            RestSeconds = workout.RestSeconds;
            foreach (var exerciseId in workout.Exercises)
            {
                if (_catalog.FindExercise(exerciseId) is { } exercise) Rows.Add(Row(exercise));
            }
        }

        ShowNumbers();
        _dirty = false;
    }

    /// <summary>
    /// A press on an exercise of the library that the workout does not hold yet: it goes to the
    /// end. A press on one that is already in changes nothing; its counter does.
    /// </summary>
    [RelayCommand]
    private void Add(ExerciseLibraryRow? row)
    {
        if (row is null || row.IsAdded) return;

        Append(row);
    }

    /// <summary>The plus of an exercise's counter: once more, at the end of the workout.</summary>
    [RelayCommand]
    private void AddOne(ExerciseLibraryRow? row)
    {
        if (row is null) return;

        Append(row);
    }

    /// <summary>
    /// The minus of an exercise's counter: the last place it stands at in the workout is taken
    /// out, which is the one a press has just added.
    /// </summary>
    [RelayCommand]
    private void RemoveOne(ExerciseLibraryRow? row)
    {
        if (row is null) return;

        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (Rows[i].ExerciseId != row.ExerciseId) continue;

            Rows.RemoveAt(i);
            Changed();
            return;
        }
    }

    [RelayCommand]
    private void Remove(WorkoutBuilderRow? row)
    {
        if (row is null || !Rows.Remove(row)) return;

        Changed();
    }

    [RelayCommand]
    private void MoveUp(WorkoutBuilderRow? row) => Move(row, -1);

    [RelayCommand]
    private void MoveDown(WorkoutBuilderRow? row) => Move(row, 1);

    [RelayCommand]
    private void MoreWork() => SetWork(WorkSeconds + SecondsStep);

    [RelayCommand]
    private void LessWork() => SetWork(WorkSeconds - SecondsStep);

    [RelayCommand]
    private void MoreRest() => SetRest(RestSeconds + SecondsStep);

    [RelayCommand]
    private void LessRest() => SetRest(RestSeconds - SecondsStep);

    /// <summary>
    /// Brings the library up. The module's screen draws the pictures, and may still have been at
    /// it when this page came up: what it has kept since is shown now. The library says what
    /// stops an exercise going in, so it comes up without what stopped the last save.
    /// </summary>
    [RelayCommand]
    private void OpenPicker()
    {
        ShowPictures();
        Error = string.Empty;
        IsPickerOpen = true;
    }

    [RelayCommand]
    private void ClosePicker() => IsPickerOpen = false;

    /// <summary>
    /// Keeps the workout and goes back, with the workout in hand on the module's screen. Without a
    /// name or without an exercise it is not kept, and the page says which is missing.
    /// </summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!CanWrite()) return;

        var name = (Name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            Error = AppResources.WorkoutBuilderNameMissing;
            return;
        }

        if (Rows.Count == 0)
        {
            Error = AppResources.WorkoutBuilderExercisesMissing;
            return;
        }

        var workout = _editing ?? new CustomWorkout();
        workout.Name = name;
        workout.Exercises = Rows.Select(row => row.ExerciseId).ToList();
        workout.WorkSeconds = WorkSeconds;
        workout.RestSeconds = RestSeconds;
        var saved = await _workouts.SaveCustomWorkoutAsync(workout);
        _editing = saved;

        var profile = await _profiles.GetUserProfileAsync();
        profile.WorkoutId = saved.DefinitionId;
        await _profiles.SaveUserProfileAsync(profile);

        _dirty = false;
        await _navigation.NavigateBackAsync();
    }

    /// <summary>Removes the built workout, after a question. Sessions done with it stay in the history, under its name.</summary>
    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_editing is not { } workout || !CanWrite()) return;

        var agreed = await _dialogs.ShowConfirmationAsync(
            AppResources.WorkoutBuilderDeleteTitle,
            AppResources.WorkoutBuilderDeleteText,
            AppResources.DeleteButtonLabel,
            AppResources.CancelButtonLabel);
        if (!agreed) return;

        await _workouts.DeleteCustomWorkoutAsync(workout.Id);
        _dirty = false;
        await _navigation.NavigateBackAsync();
    }

    /// <summary>Away from the builder. The library goes first if it is open; changes not kept are asked about.</summary>
    [RelayCommand]
    private async Task CloseAsync()
    {
        if (IsPickerOpen)
        {
            IsPickerOpen = false;
            return;
        }

        if (_dirty)
        {
            var leave = await _dialogs.ShowConfirmationAsync(
                AppResources.WorkoutBuilderDiscardTitle,
                AppResources.WorkoutBuilderDiscardText,
                AppResources.WorkoutBuilderDiscardAccept,
                AppResources.WorkoutBuilderDiscardCancel);
            if (!leave) return;
        }

        _dirty = false;
        await _navigation.NavigateBackAsync();
    }

    partial void OnNameChanged(string value)
    {
        _dirty = true;
        Error = string.Empty;
    }

    private void Append(ExerciseLibraryRow row)
    {
        if (_catalog.FindExercise(row.ExerciseId) is not { } exercise) return;

        if (Rows.Count >= MaxExercises)
        {
            Error = string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutBuilderLimitFormat, MaxExercises);
            return;
        }

        Rows.Add(Row(exercise));
        Changed();
    }

    private void Move(WorkoutBuilderRow? row, int by)
    {
        if (row is null) return;

        var from = Rows.IndexOf(row);
        var to = from + by;
        if (from < 0 || to < 0 || to >= Rows.Count) return;

        Rows.Move(from, to);
        Changed();
    }

    private void SetWork(int seconds)
    {
        var bounded = Math.Clamp(seconds, CustomWorkout.MinWorkSeconds, CustomWorkout.MaxWorkSeconds);
        if (bounded == WorkSeconds) return;

        WorkSeconds = bounded;
        Changed();
    }

    private void SetRest(int seconds)
    {
        var bounded = Math.Clamp(seconds, 0, CustomWorkout.MaxRestSeconds);
        if (bounded == RestSeconds) return;

        RestSeconds = bounded;
        Changed();
    }

    private void Changed()
    {
        _dirty = true;
        Error = string.Empty;
        ShowNumbers();
    }

    /// <summary>The places of the rows, how often the library's exercises are in, and what the workout comes to.</summary>
    private void ShowNumbers()
    {
        for (var i = 0; i < Rows.Count; i++)
        {
            Rows[i].Number = i + 1;
            Rows[i].CanMoveUp = i > 0;
            Rows[i].CanMoveDown = i < Rows.Count - 1;
        }

        HasRows = Rows.Count > 0;

        var counts = Rows.GroupBy(row => row.ExerciseId).ToDictionary(group => group.Key, group => group.Count());
        foreach (var row in Sections.SelectMany(section => section.Rows))
        {
            row.Count = counts.GetValueOrDefault(row.ExerciseId);
        }

        if (Rows.Count == 0)
        {
            SummaryText = string.Empty;
            return;
        }

        var workout = new WorkoutDefinition
        {
            Id = CustomWorkout.DefinitionIdPrefix + "draft",
            Exercises = Rows.Select(row => row.ExerciseId).ToList(),
            WorkSeconds = WorkSeconds,
            RestSeconds = RestSeconds
        };
        var timeline = _builder.Build(workout, WorkoutLevel.Beginner, new WorkoutOptions());
        SummaryText = WorkoutText.Clock(timeline.TotalSeconds) + " · " + WorkoutText.ExerciseCount(Rows.Count);
    }

    /// <summary>Finds the kept pictures of the exercises that still lack one and puts them into their rows.</summary>
    private void ShowPictures()
    {
        var wanted = _catalog.LibraryExercises.Select(e => e.Id).Where(id => !_files.ContainsKey(id)).ToList();
        if (wanted.Count > 0)
        {
            foreach (var (id, file) in _pictures.Find(_look, wanted))
            {
                _files[id] = file;
            }
        }

        foreach (var row in Sections.SelectMany(section => section.Rows).Concat<ExerciseRow>(Rows))
        {
            row.Picture ??= _files.GetValueOrDefault(row.ExerciseId);
        }
    }

    private WorkoutBuilderRow Row(ExerciseDefinition exercise) => new()
    {
        ExerciseId = exercise.Id,
        Name = WorkoutText.ExerciseName(exercise.Id),
        Note = ExerciseLibrary.Note(exercise),
        Picture = _files.GetValueOrDefault(exercise.Id)
    };

    private static string Seconds(int seconds) =>
        string.Format(CultureInfo.CurrentCulture, AppResources.WorkoutBuilderSecondsFormat, seconds);

    /// <summary>A read-only diary keeps nothing and is shown why (AC7).</summary>
    private bool CanWrite()
    {
        if (_access.CanWrite) return true;

        WeakReferenceMessenger.Default.Send(new PaywallRequestedMessage(PaywallReason.WriteBlocked));
        return false;
    }
}
