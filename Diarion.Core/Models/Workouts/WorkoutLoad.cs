using System;
using System.Collections.Generic;

namespace Diarion.Models.Workouts;

/// <summary>One set done with a weight in the hands: which exercise, which set of it, how many and how heavy.</summary>
public class WorkoutLoadSet
{
    /// <summary>The exercise, by the catalogue's id.</summary>
    public string ExerciseId { get; set; } = string.Empty;

    /// <summary>Which set of the exercise it was, counted from one.</summary>
    public int Number { get; set; }

    /// <summary>Repetitions done, or seconds held.</summary>
    public int Amount { get; set; }

    /// <summary>
    /// The weight in kilograms: of one dumbbell, whether the exercise takes one or a pair; of the
    /// whole barbell, the bar counted in, where the exercise is done with one.
    /// </summary>
    public double WeightKg { get; set; }
}

/// <summary>
/// The weights of one session: a row of <c>workout_loads</c> (the owner's "weight with history"
/// and his yes to this collection, 2026-12-20). Its id is the id of the session among the diary's
/// workouts, so a session has one such row or none, and a session deleted takes its weights with
/// it. Only the sets the person gave a weight for are here.
/// <para>
/// Additive only (spec 12): a new property needs a default that is right for every row written
/// before it.
/// </para>
/// </summary>
public class WorkoutLoadRecord
{
    /// <summary>The id of the session these weights were lifted in.</summary>
    public Guid Id { get; set; }

    private DateTime _date;

    /// <summary>The calendar day of the session, as the session has it: a day, not an instant.</summary>
    public DateTime Date
    {
        get => _date;
        set => _date = DateTime.SpecifyKind(value.Date, DateTimeKind.Unspecified);
    }

    /// <summary>The instant the session started: what puts two sessions of one day in order.</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>The workout by sets, by its id.</summary>
    public string WorkoutId { get; set; } = string.Empty;

    public List<WorkoutLoadSet> Sets { get; set; } = [];
}

/// <summary>A point of an exercise's history: the heaviest set of a day.</summary>
public sealed record WorkoutLoadPoint(DateTime Date, double WeightKg);

/// <summary>An exercise in one session: the day, and the weight of every set of it that had one, in order.</summary>
public sealed record WorkoutLoadDay(DateTime Date, IReadOnlyList<double> Weights);

/// <summary>An exercise of one session: its sets that had a weight, in the order they were done.</summary>
public sealed record WorkoutLoadExercise(string ExerciseId, IReadOnlyList<WorkoutLoadSet> Sets);
