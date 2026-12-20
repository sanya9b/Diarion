using System;
using System.Collections.Generic;
using System.Linq;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>Where a run stands after a day, by the rule.</summary>
public sealed record ProgressionOutcome
{
    /// <summary>The most the person is taken to do in one go from now on; null when the next step is of another exercise.</summary>
    public int? LevelAfter { get; init; }

    /// <summary>The step the run stands on; the number of steps once the last one is reached.</summary>
    public required int StepAfter { get; init; }

    /// <summary>True when the day's test reached the target of its step.</summary>
    public bool StepReached { get; init; }
}

/// <summary>
/// The rule of the programs to a result (spec 22, R18): what the next day asks for, and where a
/// day that was done leaves the person. A pure function of what the person has done; nothing here
/// reads a clock or the database.
/// </summary>
/// <remarks>
/// The numbers are the app's own and are worked out from the person's test, not read from a table:
/// a level is the most the person does in one go, a training day is five sets of a share of it
/// with a rest between, and the last set is "as many as you can". What the last set gives over
/// its least moves the level up, what it falls short moves it down. Three turns follow one
/// another, each a little heavier and with a longer rest; a test comes when the level has reached
/// the target, at least after every six training days, and at once after two training days in a
/// row whose open set fell short of its least: the plan is too heavy then, and the test says from
/// where to count anew (owner, 2026-12-20).
/// </remarks>
public static class ProgressionPlanner
{
    /// <summary>Sets in a training day.</summary>
    public const int SetsPerDay = 5;

    /// <summary>A test comes after this many training days at the latest.</summary>
    public const int TrainingDaysBetweenTests = 6;

    /// <summary>A test comes after this many training days in a row that fell short of the plan.</summary>
    public const int ShortfallsBeforeATest = 2;

    /// <summary>
    /// A first test below this in the main exercise sends the person to its easier form, where
    /// the program has one.
    /// </summary>
    public const int LeastForTheMainForm = 3;

    private sealed record Turn(int[] Shares, int RestSeconds);

    /// <summary>The shares of the level, in percent, of the five sets; the last is the least of the open set.</summary>
    private static readonly Turn[] Turns =
    [
        new([55, 65, 55, 50, 60], 60),
        new([60, 70, 60, 55, 65], 75),
        new([65, 75, 65, 60, 70], 90)
    ];

    /// <summary>
    /// The day that comes next; null when the program is not being followed (never begun, left,
    /// or climbed to the top).
    /// </summary>
    public static ProgressionDayPlan? Plan(ProgressionStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (!status.IsActive || status.Step is not { } step) return null;

        var grain = status.Program.Grain;
        var level = status.Level;

        var stalled = level is not null && status.ShortfallsInARow >= ShortfallsBeforeATest;

        if (level is null || level >= step.Target || stalled
            || status.TrainingDaysSinceTest >= TrainingDaysBetweenTests)
        {
            return new ProgressionDayPlan
            {
                Kind = ProgressionDayKind.Test,
                StepIndex = status.StepIndex,
                ExerciseId = step.ExerciseId,
                Target = step.Target,
                // After two hard days there is nothing to beat: the test only says where the person stands.
                Sets = [new ProgressionSetPlan { Planned = stalled ? 0 : level ?? 0, Open = true }],
                AfterShortfalls = stalled
            };
        }

        var turn = Turns[status.TrainingDaysSinceTest % Turns.Length];
        var sets = new List<ProgressionSetPlan>(SetsPerDay);
        for (var i = 0; i < turn.Shares.Length; i++)
        {
            var last = i == turn.Shares.Length - 1;
            sets.Add(new ProgressionSetPlan
            {
                Planned = Share(level.Value, turn.Shares[i], grain),
                Open = last,
                RestSeconds = last ? 0 : turn.RestSeconds
            });
        }

        return new ProgressionDayPlan
        {
            Kind = ProgressionDayKind.Training,
            StepIndex = status.StepIndex,
            ExerciseId = step.ExerciseId,
            Target = step.Target,
            Sets = sets
        };
    }

    /// <summary>
    /// Where the run stands after <paramref name="plan"/> was done as <paramref name="done"/> says:
    /// one number per set that was done, in order, fewer than the plan has when the day was left
    /// before its end.
    /// </summary>
    public static ProgressionOutcome Settle(ProgressionStatus status, ProgressionDayPlan plan, IReadOnlyList<int> done)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(done);

        var program = status.Program;
        var grain = program.Grain;
        var unchanged = new ProgressionOutcome { LevelAfter = status.Level, StepAfter = status.StepIndex };

        // A day left before its last set says nothing about what the person can do.
        if (done.Count < plan.Sets.Count || plan.StepIndex < 0 || plan.StepIndex >= program.Steps.Count)
        {
            return unchanged;
        }

        var result = Math.Max(0, done[^1]);

        if (plan.Kind == ProgressionDayKind.Training)
        {
            if (status.Level is not { } level) return unchanged;

            var surplus = result - plan.Sets[^1].Planned;
            var moved = surplus >= 0
                ? level + Math.Max(grain, HalfUp(surplus, 2 * grain) * grain)
                : Math.Max(grain, level - grain);
            return new ProgressionOutcome { LevelAfter = moved, StepAfter = plan.StepIndex };
        }

        var step = program.Steps[plan.StepIndex];

        // The first test of a run is of the main exercise. Someone who does next to none of it
        // begins from the easier form, when the program has one, and is tested in that next.
        if (status.Days.Count == 0 && plan.StepIndex > 0 && result < LeastForTheMainForm * grain)
        {
            return new ProgressionOutcome { LevelAfter = null, StepAfter = 0 };
        }

        // A level is a whole number of grains: a hold of 47 seconds is taken as 45.
        var tested = Math.Max(result / grain * grain, grain);

        if (result < step.Target)
        {
            return new ProgressionOutcome { LevelAfter = tested, StepAfter = plan.StepIndex };
        }

        // The step is reached, and with it every later step of the same exercise the result covers.
        var next = plan.StepIndex + 1;
        while (next < program.Steps.Count
               && program.Steps[next].ExerciseId == step.ExerciseId
               && program.Steps[next].Target <= result)
        {
            next++;
        }

        var another = next < program.Steps.Count && program.Steps[next].ExerciseId != step.ExerciseId;
        return new ProgressionOutcome
        {
            LevelAfter = another ? null : tested,
            StepAfter = next,
            StepReached = true
        };
    }

    /// <summary>
    /// The day as it goes into the diary: the sets that were done, and where the run stands after
    /// them. Null when there is nothing to write: no set was done, the run is no longer on, or
    /// the plan is not of the step the run stands on.
    /// </summary>
    public static ProgressionDayRecord? Day(
        ProgressionStatus status,
        ProgressionDayPlan plan,
        IReadOnlyList<int> done,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(done);

        var count = Math.Min(done.Count, plan.Sets.Count);
        if (count == 0 || !status.IsActive || status.Run is null || plan.StepIndex != status.StepIndex)
        {
            return null;
        }

        var outcome = Settle(status, plan, done);
        return new ProgressionDayRecord
        {
            RunId = status.Run.Id,
            Date = startedAt.ToLocalTime().DateTime,
            StartedAt = startedAt.UtcDateTime,
            EndedAt = endedAt.UtcDateTime,
            Kind = plan.Kind,
            StepIndex = plan.StepIndex,
            ExerciseId = plan.ExerciseId,
            Sets = Enumerable.Range(0, count).Select(i => new ProgressionSetResult
            {
                Planned = plan.Sets[i].Planned,
                Done = Math.Max(0, done[i]),
                Open = plan.Sets[i].Open,
                RestSeconds = plan.Sets[i].RestSeconds
            }).ToList(),
            LevelBefore = status.Level,
            LevelAfter = outcome.LevelAfter,
            StepAfter = outcome.StepAfter,
            ReachedAfter = Reached(status.Program, outcome.StepAfter),
            StepReached = outcome.StepReached
        };
    }

    /// <summary>
    /// What a run that stands on <paramref name="stepIndex"/> has reached of the exercise it
    /// stands in: the target of the step just below, 0 on the first step of that exercise.
    /// </summary>
    public static int Reached(ProgressionProgram program, int stepIndex)
    {
        ArgumentNullException.ThrowIfNull(program);

        var steps = program.Steps;
        if (stepIndex <= 0 || steps.Count == 0) return 0;

        var index = Math.Min(stepIndex, steps.Count);
        var below = steps[index - 1];
        var standsIn = index < steps.Count ? steps[index].ExerciseId : steps[^1].ExerciseId;
        return below.ExerciseId == standsIn ? below.Target : 0;
    }

    /// <summary>A share of a level in percent, rounded to the grain, half up, never below one grain.</summary>
    internal static int Share(int level, int percent, int grain) =>
        Math.Max(grain, HalfUp(level * percent, 100 * grain) * grain);

    /// <summary>A whole division of non-negative numbers that rounds a half up.</summary>
    private static int HalfUp(int value, int by) => (2 * value + by) / (2 * by);
}
