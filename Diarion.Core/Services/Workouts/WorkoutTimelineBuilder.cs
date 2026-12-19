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
/// A session is the workout's exercises once, in the order the workout lists them, with a rest
/// between two and none after the last. There is no time budget and no second lap (owner,
/// 2026-12-08: the budget gave a beginner, whose exercises are the shortest, the most of them, and
/// went round the list again in the middle of it). The level gives the seconds of work and of rest
/// and may put the easier or the harder form of an exercise in its place; a workout with its own
/// durations takes its seconds from itself and nothing from the level. The "get ready" countdown,
/// the warm-up and the stretch come on top, and <see cref="WorkoutTimeline.TotalSeconds"/> is the
/// whole of it: what the person is shown before the start.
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
            // Its own seconds, whatever the level, and its exercises exactly as listed.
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
            circuit = workout.Exercises.Select(id => ForLevel(workout, id, level)).ToList();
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

        // A workout that already lists the variant would do it twice.
        return workout.Exercises.Contains(variantId) ? id : variantId;
    }

    /// <summary>A warm-up or a stretch: the block's exercises in order, round again if the block is longer than the list.</summary>
    private static List<string> Block(IReadOnlyList<string> exercises, WorkoutTimingRules rules)
    {
        var count = Math.Max(1, rules.BlockSeconds / rules.BlockSegmentSeconds);
        return Enumerable.Range(0, count).Select(i => exercises[i % exercises.Count]).ToList();
    }
}
