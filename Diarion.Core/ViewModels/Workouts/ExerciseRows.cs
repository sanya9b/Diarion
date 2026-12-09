using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;
using Diarion.Services.Workouts;

namespace Diarion.ViewModels.Workouts;

/// <summary>
/// An exercise as any list of the module shows it: its name, a line under it and its small
/// picture. Everything but the picture is known when the row is made; the picture is drawn from
/// the person's own figure and may arrive a moment later.
/// </summary>
public partial class ExerciseRow : ObservableObject
{
    /// <summary>The exercise as the catalogue names it: what the figure is asked to show.</summary>
    public required string ExerciseId { get; init; }

    public required string Name { get; init; }

    /// <summary>What stands under the name; empty when there is nothing to say.</summary>
    public required string Note { get; init; }

    public bool HasNote => Note.Length > 0;

    /// <summary>The file of the small picture of the exercise; null until there is one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPicture))]
    private string? _picture;

    public bool HasPicture => Picture is not null;
}

/// <summary>
/// One exercise of the session in the list a person reads before the start. Read down the list,
/// the note ("Core", with "each side" after it for one held on one side and then the other) is
/// what makes the order a sequence: the parts of the body take turns.
/// </summary>
public partial class WorkoutPreviewRow : ExerciseRow
{
    /// <summary>Its place in the session, from one; the moves of the warm-up are counted too.</summary>
    public required int Number { get; init; }

    /// <summary>
    /// What stands over the row: the name of the part of the session that begins with it
    /// ("Warm-up", "Workout"). Empty for every other row, and for all of them in a session that
    /// has one part only.
    /// </summary>
    public string Header { get; init; } = string.Empty;

    public bool HasHeader => Header.Length > 0;
}

/// <summary>An exercise in the library: what a person looks through and builds a workout from.</summary>
public partial class ExerciseLibraryRow : ExerciseRow
{
    public required ExerciseDifficulty Difficulty { get; init; }

    /// <summary>The name of the category the exercise stands in: "Warm-up", "Easy", "Medium", "Hard".</summary>
    public required string DifficultyName { get; init; }

    /// <summary>How many times the workout being built holds this exercise; nothing else uses it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAdded))]
    private int _count;

    public bool IsAdded => Count > 0;
}

/// <summary>The exercises of one category of difficulty, under its name.</summary>
public sealed record ExerciseLibrarySection
{
    public required ExerciseDifficulty Difficulty { get; init; }

    public required string Title { get; init; }

    /// <summary>The owner's number of the category: 0 for the warm-up moves and the stretches, 3 for the hardest.</summary>
    public int Level => (int)Difficulty;

    public required IReadOnlyList<ExerciseLibraryRow> Rows { get; init; }

    /// <summary>"6 exercises".</summary>
    public string CountText => WorkoutText.ExerciseCount(Rows.Count);
}

/// <summary>
/// One way to look through the library: all of it, or one category of difficulty. A category is
/// named as it is over its exercises in the list.
/// </summary>
public partial class ExerciseLibraryFilterChoice : ObservableObject
{
    private ExerciseLibraryFilterChoice(string name, ExerciseDifficulty? difficulty)
    {
        Name = name;
        Difficulty = difficulty;
    }

    public static ExerciseLibraryFilterChoice All() => new(AppResources.WorkoutFilterAll, null);

    public static ExerciseLibraryFilterChoice Of(ExerciseDifficulty difficulty) =>
        new(WorkoutText.DifficultyName(difficulty), difficulty);

    public string Name { get; }

    /// <summary>The category it holds; null for "all".</summary>
    public ExerciseDifficulty? Difficulty { get; }

    public bool IsAll => Difficulty is null;

    public bool Holds(ExerciseLibrarySection section)
    {
        ArgumentNullException.ThrowIfNull(section);

        return IsAll || section.Difficulty == Difficulty;
    }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Lays the catalogue's library out as a person reads it.</summary>
public static class ExerciseLibrary
{
    /// <summary>
    /// The exercises the figure can show, by difficulty: the warm-up moves first, the hardest last,
    /// and within a category in the order of the spec's table. A category nothing stands in yet is
    /// left out. In the category the warm-up shares with the stretch the stretches stand last,
    /// whatever their numbers: the rows that say "warm-up" are together, and so are the others.
    /// </summary>
    public static IReadOnlyList<ExerciseLibrarySection> Sections(IWorkoutCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return catalog.LibraryExercises
            .GroupBy(exercise => exercise.Difficulty)
            .OrderBy(group => group.Key)
            .Select(group => new ExerciseLibrarySection
            {
                Difficulty = group.Key,
                Title = WorkoutText.DifficultyName(group.Key),
                Rows = group.OrderBy(exercise => exercise.Group == ExerciseGroup.Stretch).Select(Row).ToList()
            })
            .ToList();
    }

    /// <summary>A row of the library for one exercise.</summary>
    public static ExerciseLibraryRow Row(ExerciseDefinition exercise)
    {
        ArgumentNullException.ThrowIfNull(exercise);

        return new ExerciseLibraryRow
        {
            ExerciseId = exercise.Id,
            Name = WorkoutText.ExerciseName(exercise.Id),
            Note = Note(exercise),
            Difficulty = exercise.Difficulty,
            DifficultyName = WorkoutText.DifficultyName(exercise.Difficulty)
        };
    }

    /// <summary>What a row says under the name: the part of the body, and "each side" where one side is held and then the other.</summary>
    public static string Note(ExerciseDefinition exercise)
    {
        ArgumentNullException.ThrowIfNull(exercise);

        // Category 0 holds the warm-up moves and the stretches together, so there too the row says which it is.
        var group = WorkoutText.GroupName(exercise.Group);
        if (exercise.Sides != ExerciseSides.Each) return group;

        return group.Length > 0 ? group + " · " + AppResources.WorkoutPreviewEachSide : AppResources.WorkoutPreviewEachSide;
    }
}
