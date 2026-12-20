using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;

namespace Diarion.Services.Workouts;

/// <summary>
/// The arithmetic of the weights a person lifts (spec 22, R19): what a weight may be, the weight
/// an exercise was last done with, and how it grew. Pure functions of their arguments.
/// </summary>
public static class WorkoutLoads
{
    /// <summary>What one press of plus or minus changes the weight of a dumbbell by, in kilograms.</summary>
    public const double StepKg = 0.5;

    /// <summary>The same for a barbell: the lightest pair of plates a bar usually takes, 1.25 kg a side.</summary>
    public const double BarbellStepKg = 2.5;

    /// <summary>A weight is kept to a quarter of a kilogram: the lightest plate there is doubles to that.</summary>
    public const double GrainKg = 0.25;

    /// <summary>More than anyone holds in a hand: a typed number beyond it is a slip of the finger.</summary>
    public const double MaxKg = 300;

    /// <summary>
    /// A weight as it is kept: to the grain, never above the most. Null for nothing, for zero and
    /// for what is not a number: a set without a weight is not written down at all.
    /// </summary>
    public static double? Normalize(double? kg)
    {
        if (kg is not { } value || double.IsNaN(value) || double.IsInfinity(value)) return null;

        var kept = Math.Round(Math.Clamp(value, 0, MaxKg) / GrainKg, MidpointRounding.AwayFromZero) * GrainKg;
        return kept > 0 ? kept : null;
    }

    /// <summary>
    /// What the person typed, as a weight: "7,5" and "7.5" are the same seven and a half. An empty
    /// field and a zero are an answer too, "no weight", and give null. False for what is not a
    /// number: that is no answer at all.
    /// </summary>
    public static bool TryParse(string? text, out double? kg)
    {
        kg = null;
        var typed = (text ?? string.Empty).Trim().Replace(',', '.');
        if (typed.Length == 0) return true;

        if (!double.TryParse(typed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        kg = Normalize(value);
        return true;
    }

    /// <summary>The weight a step heavier or lighter; a step down from the lightest leaves no weight.</summary>
    public static double? Stepped(double? kg, int steps, double stepKg = StepKg) =>
        Normalize((kg ?? 0) + steps * stepKg);

    /// <summary>What one press of plus or minus changes the weight of an exercise by: a barbell's step or a dumbbell's.</summary>
    public static double StepOf(bool barbell) => barbell ? BarbellStepKg : StepKg;

    /// <summary>The weight every exercise was last done with: the last set of its latest session.</summary>
    public static IReadOnlyDictionary<string, double> LastWeights(IEnumerable<WorkoutLoadRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        var last = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var set in InOrder(records).SelectMany(record => record.Sets.OrderBy(s => s.Number)))
        {
            if (Normalize(set.WeightKg) is { } kg) last[set.ExerciseId] = kg;
        }

        return last;
    }

    /// <summary>How an exercise grew: the heaviest set of every day it was done with a weight, oldest first.</summary>
    public static IReadOnlyList<WorkoutLoadPoint> History(IEnumerable<WorkoutLoadRecord> records, string exerciseId)
    {
        ArgumentNullException.ThrowIfNull(records);

        return InOrder(records)
            .Select(record => (
                record.Date,
                Heaviest: record.Sets
                    .Where(set => set.ExerciseId == exerciseId)
                    .Select(set => Normalize(set.WeightKg) ?? 0)
                    .DefaultIfEmpty(0)
                    .Max()))
            .Where(day => day.Heaviest > 0)
            .GroupBy(day => day.Date)
            .Select(day => new WorkoutLoadPoint(day.Key, day.Max(d => d.Heaviest)))
            .OrderBy(point => point.Date)
            .ToList();
    }

    /// <summary>
    /// The sessions an exercise was done in with a weight, the latest first, each with the
    /// weights of its sets in the order they were done.
    /// </summary>
    public static IReadOnlyList<WorkoutLoadDay> Sessions(IEnumerable<WorkoutLoadRecord> records, string exerciseId)
    {
        ArgumentNullException.ThrowIfNull(records);

        return InOrder(records)
            .Select(record => new WorkoutLoadDay(
                record.Date,
                record.Sets
                    .Where(set => set.ExerciseId == exerciseId)
                    .OrderBy(set => set.Number)
                    .Select(set => Normalize(set.WeightKg) ?? 0)
                    .Where(kg => kg > 0)
                    .ToList()))
            .Where(day => day.Weights.Count > 0)
            .Reverse()
            .ToList();
    }

    /// <summary>
    /// What was lifted in one session: its exercises in the order they were done, each with the
    /// sets of it that had a weight. What the history and the text export say of a session.
    /// </summary>
    public static IReadOnlyList<WorkoutLoadExercise> Exercises(WorkoutLoadRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var order = new List<string>();
        var sets = new Dictionary<string, List<WorkoutLoadSet>>(StringComparer.Ordinal);
        foreach (var set in record.Sets)
        {
            if (Normalize(set.WeightKg) is not { } kg) continue;

            if (!sets.TryGetValue(set.ExerciseId, out var own))
            {
                sets[set.ExerciseId] = own = [];
                order.Add(set.ExerciseId);
            }

            own.Add(new WorkoutLoadSet { ExerciseId = set.ExerciseId, Number = set.Number, Amount = set.Amount, WeightKg = kg });
        }

        return order
            .Select(id => new WorkoutLoadExercise(id, sets[id].OrderBy(set => set.Number).ToList()))
            .ToList();
    }

    /// <summary>
    /// The weights of a session as its row: one entry per set that was done with a weight given.
    /// <paramref name="done"/> and <paramref name="weights"/> go set by set from the first of
    /// <paramref name="sets"/>. Null when no set had a weight: such a session leaves no row.
    /// </summary>
    public static WorkoutLoadRecord? RecordOf(
        WorkoutSessionRecord session,
        IReadOnlyList<SetWorkoutSet> sets,
        IReadOnlyList<int> done,
        IReadOnlyList<double?> weights)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(sets);
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(weights);

        var lifted = new List<WorkoutLoadSet>();
        var count = Math.Min(sets.Count, Math.Min(done.Count, weights.Count));
        for (var i = 0; i < count; i++)
        {
            if (Normalize(weights[i]) is not { } kg) continue;

            lifted.Add(new WorkoutLoadSet
            {
                ExerciseId = sets[i].ExerciseId,
                Number = sets[i].Number,
                Amount = done[i],
                WeightKg = kg
            });
        }

        return lifted.Count == 0
            ? null
            : new WorkoutLoadRecord
            {
                Id = session.Id,
                Date = session.Date,
                StartedAt = session.StartedAt,
                WorkoutId = session.WorkoutId,
                Sets = lifted
            };
    }

    private static IEnumerable<WorkoutLoadRecord> InOrder(IEnumerable<WorkoutLoadRecord> records) =>
        records.OrderBy(record => record.Date).ThenBy(record => record.StartedAt);
}

/// <summary>The words of a weight.</summary>
public static class WorkoutLoadText
{
    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentUICulture;

    /// <summary>"8 kg", "7.5 kg": the number as the language writes it, without needless zeros.</summary>
    public static string Weight(double kg) =>
        string.Format(Culture, AppResources.WorkoutLoadKilograms, Number(kg));

    /// <summary>"8 · 8 · 10 kg": the weights of the sets of one exercise, in order.</summary>
    public static string Weights(IEnumerable<double> kilograms) =>
        string.Format(Culture, AppResources.WorkoutLoadKilograms, string.Join(" · ", (kilograms ?? []).Select(Number)));

    /// <summary>The bare number, as the field of the prompt takes it.</summary>
    public static string Number(double kg) => kg.ToString("0.##", Culture);

    /// <summary>What stands under the weight and says whose it is: one dumbbell's, or the barbell's with its bar.</summary>
    public static string Caption(bool barbell) =>
        barbell ? AppResources.WorkoutLoadCaptionBarbell : AppResources.WorkoutLoadCaption;

    /// <summary>What the prompt for the number says: the same, at length.</summary>
    public static string Prompt(bool barbell) =>
        barbell ? AppResources.WorkoutLoadPromptBarbell : AppResources.WorkoutLoadPrompt;
}
