using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;

namespace Diarion.Services.Workouts;

/// <summary>
/// The words of a workout by sets (spec 22, R19). Its name and its one line come from the
/// resources like those of a catalogue workout (<see cref="WorkoutText.WorkoutName"/>,
/// <see cref="WorkoutText.WorkoutAbout"/>); here is what is made of its numbers.
/// </summary>
public static class SetWorkoutText
{
    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentUICulture;

    /// <summary>"3 × 8", "3 × 0:30": the sets of one exercise and the number of each.</summary>
    public static string Sets(ProgressionUnit unit, int sets, int amount) =>
        sets.ToString(Culture) + " × " + ProgressionText.Amount(unit, amount);

    /// <summary>"Exercise 2 of 4 · set 1 of 3": what stands over the name of the exercise while a set is on.</summary>
    public static string Stage(SetWorkoutSet set, int exercises)
    {
        ArgumentNullException.ThrowIfNull(set);
        return string.Format(Culture, AppResources.WorkoutSetStage, set.ExerciseNumber, exercises, set.Number, set.Of);
    }

    /// <summary>"≈ 17 min": about how long, in whole minutes and never none.</summary>
    public static string Length(int seconds) =>
        string.Format(Culture, AppResources.WorkoutSetLength, Math.Max(1, (int)Math.Round(seconds / 60.0)));

    /// <summary>"Rest: 60 s between sets, 90 s between exercises".</summary>
    public static string Rest() => string.Format(
        Culture,
        AppResources.WorkoutSetRest,
        SetWorkout.RestBetweenSetsSeconds,
        SetWorkout.RestBetweenExercisesSeconds);

    /// <summary>
    /// The moves of the stretch after a workout by sets: the module's own stretch, as many moves
    /// as it has after a circuit. Empty when the figure cannot show every one of them.
    /// </summary>
    public static IReadOnlyList<string> Stretch(IWorkoutCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!catalog.HasStretch || catalog.StretchExercises.Count == 0) return [];

        var moves = catalog.StretchExercises;
        return Enumerable.Range(0, catalog.Timing.BlockMoves).Select(i => moves[i % moves.Count]).ToList();
    }

    /// <summary>
    /// About how long the whole of it takes, in seconds: the sets and the rests, and the warm-up
    /// and the stretch when the person asked for them.
    /// </summary>
    public static int Seconds(SetWorkout workout, SetWorkoutPlan plan, IWorkoutCatalog catalog, bool warmup, bool stretch)
    {
        ArgumentNullException.ThrowIfNull(workout);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(catalog);

        var seconds = plan.EstimatedSeconds;
        if (warmup) seconds += workout.Warmup.Count * ProgressionProgram.WarmupMoveSeconds;
        if (stretch) seconds += Stretch(catalog).Count * catalog.Timing.BlockSegmentSeconds;
        return seconds;
    }
}
