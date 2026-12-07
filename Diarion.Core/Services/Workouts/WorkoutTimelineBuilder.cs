using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// Lays a workout out as a session (spec 22, R2, D2, D3). A pure function of its arguments and the
/// catalogue: no clock, no state. The watch app carries the same rules in Swift, and both are held
/// to the examples in <c>Diarion.Tests/Fixtures/workout-timelines</c>.
/// <para>
/// The chosen duration is a time budget for the circuit: the session goes round the workout's
/// circle for as many whole exercises as fit, and the last one is not followed by a rest. The
/// "get ready" countdown, the warm-up and the stretch are on top of that budget, which is why the
/// person is shown <see cref="WorkoutTimeline.TotalSeconds"/> before the start.
/// </para>
/// </summary>
public sealed class WorkoutTimelineBuilder
{
    private readonly IWorkoutCatalog _catalog;

    public WorkoutTimelineBuilder(IWorkoutCatalog catalog)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    }

    public WorkoutTimeline Build(WorkoutDefinition workout, WorkoutLevel level, WorkoutOptions options)
    {
        ArgumentNullException.ThrowIfNull(workout);
        ArgumentNullException.ThrowIfNull(options);

        if (workout.Exercises.Count == 0)
        {
            throw new ArgumentException($"Workout '{workout.Id}' has no exercises.", nameof(workout));
        }

        foreach (var id in workout.Exercises)
        {
            if (_catalog.FindExercise(id) is null)
            {
                throw new ArgumentException($"Workout '{workout.Id}' names the exercise '{id}', which the catalogue does not have.", nameof(workout));
            }
        }

        var rules = _catalog.Timing;
        int work;
        int rest;
        List<string> circuit;

        if (workout.HasOwnDurations)
        {
            // A workout from the builder: its own seconds, once through, exactly as written.
            work = workout.WorkSeconds!.Value;
            rest = workout.RestSeconds!.Value;
            if (work <= 0 || rest < 0)
            {
                throw new ArgumentException($"Workout '{workout.Id}' has no positive work time or a negative rest.", nameof(workout));
            }

            circuit = workout.Exercises.ToList();
        }
        else
        {
            var timing = _catalog.TimingFor(level);
            work = timing.WorkSeconds;
            rest = timing.RestSeconds;

            var lap = workout.Exercises.Select(id => ForLevel(workout, id, level)).ToList();
            if (options.FullCircle && workout.FullCircle)
            {
                // The full circle: every exercise once at the level's pace, whatever that adds up to.
                circuit = lap;
            }
            else
            {
                if (options.DurationMinutes <= 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(options), "The duration must be positive.");
                }

                // n exercises take n * work + (n - 1) * rest seconds; the largest n within the budget.
                var count = Math.Max(1, (options.DurationMinutes * 60 + rest) / (work + rest));
                circuit = Enumerable.Range(0, count).Select(i => lap[i % lap.Count]).ToList();
            }
        }

        var warmup = options.Warmup ? Block(_catalog.WarmupExercises, rules) : [];
        var stretch = options.Stretch ? Block(_catalog.StretchExercises, rules) : [];

        var segments = new List<WorkoutSegment>();
        var clock = 0;

        // A prepare or a rest belongs to the part it leads into, and names the exercise that follows.
        Add(WorkoutSegmentKind.Prepare, warmup.Count > 0 ? WorkoutSessionPart.Warmup : WorkoutSessionPart.Circuit,
            warmup.Count > 0 ? warmup[0] : circuit[0], rules.PrepareSeconds);

        foreach (var id in warmup)
        {
            AddWork(WorkoutSessionPart.Warmup, id, rules.BlockSegmentSeconds);
        }

        for (var i = 0; i < circuit.Count; i++)
        {
            if ((i > 0 || warmup.Count > 0) && rest > 0)
            {
                Add(WorkoutSegmentKind.Rest, WorkoutSessionPart.Circuit, circuit[i], rest);
            }

            AddWork(WorkoutSessionPart.Circuit, circuit[i], work);
        }

        if (stretch.Count > 0)
        {
            if (rest > 0)
            {
                Add(WorkoutSegmentKind.Rest, WorkoutSessionPart.Stretch, stretch[0], rest);
            }

            foreach (var id in stretch)
            {
                AddWork(WorkoutSessionPart.Stretch, id, rules.BlockSegmentSeconds);
            }
        }

        return new WorkoutTimeline
        {
            WorkoutId = workout.Id,
            Level = level,
            Segments = segments,
            TotalSeconds = clock,
            CircuitExercises = circuit.Count
        };

        void Add(WorkoutSegmentKind kind, WorkoutSessionPart part, string exerciseId, int duration, int? switchSideAt = null)
        {
            segments.Add(new WorkoutSegment
            {
                Index = segments.Count,
                Kind = kind,
                Part = part,
                ExerciseId = exerciseId,
                StartSeconds = clock,
                DurationSeconds = duration,
                SwitchSideAtSeconds = switchSideAt
            });
            clock += duration;
        }

        void AddWork(WorkoutSessionPart part, string exerciseId, int duration)
        {
            var eachSide = _catalog.Exercise(exerciseId).Sides == ExerciseSides.Each;
            Add(WorkoutSegmentKind.Work, part, exerciseId, duration, eachSide ? duration / 2 : null);
        }
    }

    /// <summary>
    /// The exercise this level does in place of the listed one. A quiet workout never gets a variant
    /// that is not quiet: "no jumps" is a promise the level must not break.
    /// </summary>
    private string ForLevel(WorkoutDefinition workout, string id, WorkoutLevel level)
    {
        var exercise = _catalog.Exercise(id);
        var variantId = level switch
        {
            WorkoutLevel.Beginner => exercise.Easier,
            WorkoutLevel.Advanced => exercise.Harder,
            _ => null
        };

        if (variantId is null || _catalog.FindExercise(variantId) is not { } variant)
        {
            return id;
        }

        if (workout.Quiet && !variant.Quiet)
        {
            return id;
        }

        // A circle that already holds the variant would do it twice.
        return workout.Exercises.Contains(variantId) ? id : variantId;
    }

    /// <summary>A warm-up or a stretch: the block's exercises in order, round again if the block is longer than the list.</summary>
    private static List<string> Block(IReadOnlyList<string> exercises, WorkoutTimingRules rules)
    {
        var count = Math.Max(1, rules.BlockSeconds / rules.BlockSegmentSeconds);
        return Enumerable.Range(0, count).Select(i => exercises[i % exercises.Count]).ToList();
    }
}
