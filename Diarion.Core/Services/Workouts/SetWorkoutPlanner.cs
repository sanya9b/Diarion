using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// Lays a workout by sets out for a level (spec 22, R19). A pure function of its arguments: no
/// clock, no state. Every exercise the level does goes in <see cref="SetWorkout.SetsPerExercise"/>
/// sets of the level's number, with the short rest between two sets of one exercise, the longer
/// one before another exercise and none after the last set.
/// </summary>
public static class SetWorkoutPlanner
{
    /// <summary>What one repetition is counted as when the length is estimated: down and up, unhurried.</summary>
    public const int SecondsPerRepetition = 3;

    /// <summary>What getting into the position of a hold is counted as: the screen's own "get ready".</summary>
    public const int SecondsToGetReady = 5;

    public static SetWorkoutPlan Plan(SetWorkout workout, WorkoutLevel level)
    {
        ArgumentNullException.ThrowIfNull(workout);

        var exercises = workout.ExercisesAt(level);
        if (exercises.Count == 0)
        {
            throw new ArgumentException($"Workout '{workout.Id}' has no exercise for the level {level}.", nameof(workout));
        }

        var sets = new List<SetWorkoutSet>();
        var seconds = 0;
        for (var e = 0; e < exercises.Count; e++)
        {
            var exercise = exercises[e];
            var amount = exercise.Amount(level);
            for (var s = 0; s < SetWorkout.SetsPerExercise; s++)
            {
                var lastOfExercise = s == SetWorkout.SetsPerExercise - 1;
                var lastOfWorkout = lastOfExercise && e == exercises.Count - 1;
                var rest = lastOfWorkout ? 0
                    : lastOfExercise ? SetWorkout.RestBetweenExercisesSeconds
                    : SetWorkout.RestBetweenSetsSeconds;

                sets.Add(new SetWorkoutSet
                {
                    ExerciseId = exercise.ExerciseId,
                    Unit = exercise.Unit,
                    Planned = amount,
                    ExerciseNumber = e + 1,
                    Number = s + 1,
                    Of = SetWorkout.SetsPerExercise,
                    RestSeconds = rest
                });

                seconds += rest + (exercise.Unit == ProgressionUnit.Seconds
                    ? SecondsToGetReady + amount
                    : amount * SecondsPerRepetition);
            }
        }

        return new SetWorkoutPlan
        {
            WorkoutId = workout.Id,
            Level = level,
            Sets = sets,
            ExerciseCount = exercises.Count,
            EstimatedSeconds = seconds
        };
    }
}

/// <summary>A workout by sets as the diary keeps it: a row of the workouts' own table, like any session.</summary>
public static class SetWorkoutSessions
{
    /// <summary>
    /// The row of a workout by sets that was done. Its "exercises" are the sets, so one left after
    /// fewer than half of them counts as little as a circuit left that early. The pace written
    /// down is the gentlest one, whatever the level of the bar: the time is mostly rest between
    /// sets, and the energy Health is told is worked out from the pace.
    /// </summary>
    public static WorkoutSessionRecord RecordOf(
        SetWorkoutPlan plan, int setsDone, DateTimeOffset startedAt, DateTimeOffset endedAt)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var done = Math.Clamp(setsDone, 0, plan.Sets.Count);
        var seconds = (int)Math.Max(0, Math.Round((endedAt - startedAt).TotalSeconds));
        return new WorkoutSessionRecord
        {
            Date = startedAt.ToLocalTime().DateTime,
            StartedAt = startedAt.UtcDateTime,
            EndedAt = endedAt.UtcDateTime,
            WorkoutId = plan.WorkoutId,
            Level = WorkoutLevel.Beginner,
            PlannedSeconds = seconds,
            ActiveSeconds = seconds,
            ExercisesPlanned = plan.Sets.Count,
            ExercisesDone = done,
            Outcome = done >= plan.Sets.Count ? WorkoutOutcome.Completed : WorkoutOutcome.EndedEarly,
            Source = WorkoutSource.Phone
        };
    }

    /// <summary>True for the row of a workout by sets: its "exercises" are sets.</summary>
    public static bool IsOne(WorkoutSessionRecord? session) =>
        session is not null && !session.IsCustom && SetWorkouts.Find(session.WorkoutId) is not null;
}
