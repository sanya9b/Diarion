using System;
using System.Collections.Generic;
using System.Linq;

namespace Diarion.Models.Workouts;

/// <summary>What a program to a result counts in.</summary>
public enum ProgressionUnit
{
    /// <summary>Repetitions done in one go.</summary>
    Reps,

    /// <summary>Seconds held in one go.</summary>
    Seconds
}

/// <summary>One step of a program to a result: so many of an exercise in one go.</summary>
public sealed record ProgressionStep(string ExerciseId, int Target);

/// <summary>
/// A program that leads to a result (spec 22, R18; the owner's word, 2026-12-19: workouts "of the
/// growing kind", push-ups, abs and the like, "so as to come to some result"). One exercise, done
/// in sets on its training days, and a ladder of steps, each "so many in one go" (the owner chose
/// steps, 2026-12-20). A program may begin from an easier form of its exercise: the first steps
/// then name that form.
/// </summary>
/// <remarks>
/// Names and words are not here: they live in the resources in both languages, keyed by
/// <see cref="Id"/>. The numbers of a training day are not here either: the rule works them out
/// from what the person can do (<c>ProgressionPlanner</c>).
/// </remarks>
public sealed record ProgressionProgram
{
    public required string Id { get; init; }

    public required ProgressionUnit Unit { get; init; }

    /// <summary>The steps in the order they are climbed; steps of one exercise stand together, ascending.</summary>
    public required IReadOnlyList<ProgressionStep> Steps { get; init; }

    /// <summary>
    /// What the program needs besides the body and the floor: a program belongs to a kind of
    /// workouts as an exercise does, and stands under the kind's name. Nothing, unless it says.
    /// </summary>
    public WorkoutEquipment Equipment { get; init; }

    /// <summary>How long one move of a warm-up is done (the owner, 2026-12-20: twenty seconds each).</summary>
    public const int WarmupMoveSeconds = 20;

    /// <summary>
    /// The warm-up before a day of this program, by the catalogue's ids: moves for what the
    /// program's exercise works (the owner, 2026-12-20: every program has its own, "not arm
    /// circles before squats"). Offered before the day and done only when the person asks.
    /// </summary>
    public IReadOnlyList<string> Warmup { get; init; } = [];

    /// <summary>The exercise the program is about: that of its last step. The first test is of it.</summary>
    public string MainExerciseId => Steps[^1].ExerciseId;

    /// <summary>
    /// The step a person is first tested for: the first one of the main exercise. Above zero in a
    /// program that has an easier form to begin from.
    /// </summary>
    public int EntryStepIndex
    {
        get
        {
            var main = MainExerciseId;
            for (var i = 0; i < Steps.Count; i++)
            {
                if (Steps[i].ExerciseId == main) return i;
            }

            return 0;
        }
    }

    /// <summary>The smallest change of a level, and what every number is rounded to: one repetition, five seconds.</summary>
    public int Grain => Unit == ProgressionUnit.Seconds ? 5 : 1;

    /// <summary>What the program leads to: the target of its last step.</summary>
    public int Goal => Steps[^1].Target;

    /// <summary>The least a person may set as their own goal: one repetition, five seconds.</summary>
    public int MinGoal => Grain;

    /// <summary>The most a person may set as their own goal: a thousand repetitions, an hour.</summary>
    public int MaxGoal => Unit == ProgressionUnit.Seconds ? 3600 : 1000;

    /// <summary>A goal as the program takes it: within its bounds and a whole number of grains (93 seconds are 95).</summary>
    public int NormalizeGoal(int goal)
    {
        var grain = Grain;
        var rounded = (2 * Math.Clamp(goal, 0, MaxGoal) + grain) / (2 * grain) * grain;
        return Math.Clamp(rounded, MinGoal, MaxGoal);
    }

    /// <summary>
    /// The program with the person's own goal (the owner, 2026-12-20: "there must be a way to
    /// change the number I am going to, not only the numbers sewn in"). The steps of an easier
    /// form stay as they are. Of the main exercise, the program's own steps below the goal stay
    /// as the steps on the way and the goal is the last one; beyond the program's own top the
    /// steps go on in the same pattern, ten times larger (10, 20, 30, 50, then 100, 200, 300,
    /// 500). Null, or the program's own goal, gives the program as it is.
    /// </summary>
    public ProgressionProgram WithGoal(int? goal)
    {
        if (goal is null) return this;

        var own = NormalizeGoal(goal.Value);
        if (own == Goal) return this;

        var entry = EntryStepIndex;
        var main = MainExerciseId;
        var pattern = Steps.Skip(entry).Select(step => step.Target).ToList();
        var steps = Steps.Take(entry).ToList();

        for (var scale = 1; ; scale *= 10)
        {
            var onTheWay = pattern.Select(target => target * scale).TakeWhile(target => target < own).ToList();
            steps.AddRange(onTheWay.Select(target => new ProgressionStep(main, target)));
            if (onTheWay.Count < pattern.Count) break;
        }

        steps.Add(new ProgressionStep(main, own));
        return this with { Steps = steps };
    }
}

/// <summary>
/// The programs to a result the app has, a kind of workouts after a kind. Without equipment: the
/// owner's choice of the first four, 2026-12-20 (push-ups, abs, squats and the plank on time).
/// On the bar and the dip bars: pull-ups and dips, which the owner named with the first ones
/// (2026-12-19: "pull-ups, abs, push-ups, dips and whatever else there may be of that sort"), and
/// of that sort the hang on time and the knee raise in a hang.
/// </summary>
public static class ProgressionPrograms
{
    public const string PushUps = "push-ups";
    public const string Abs = "abs";
    public const string Squats = "squats";
    public const string PlankHold = "plank-hold";
    public const string PullUps = "pull-ups";
    public const string BarDips = "bar-dips";
    public const string DeadHang = "dead-hang";
    public const string HangingKneeRaises = "hanging-knee-raises";

    public static IReadOnlyList<ProgressionProgram> All { get; } =
    [
        new()
        {
            Id = PushUps,
            Unit = ProgressionUnit.Reps,
            Steps =
            [
                new("knee-push-up", 10), new("knee-push-up", 20),
                new("push-up", 10), new("push-up", 20), new("push-up", 30), new("push-up", 50)
            ],
            // Shoulders, arms and the trunk that is held straight.
            Warmup = ["march-arm-swings", "shoulder-circles", "big-arm-circles", "torso-twists"]
        },
        new()
        {
            Id = Abs,
            Unit = ProgressionUnit.Reps,
            Steps = [new("crunches", 20), new("crunches", 40), new("crunches", 60), new("crunches", 100)],
            // The trunk, every way it bends and turns.
            Warmup = ["march-arm-swings", "torso-twists", "side-bends", "forward-back-bends"]
        },
        new()
        {
            Id = Squats,
            Unit = ProgressionUnit.Reps,
            Steps = [new("squat", 20), new("squat", 40), new("squat", 60), new("squat", 100)],
            // Hips, knees and ankles, and the movement itself, shallow.
            Warmup = ["march-high-knees", "hip-circles", "standing-knee-hug", "half-squat"]
        },
        new()
        {
            Id = PlankHold,
            Unit = ProgressionUnit.Seconds,
            Steps = [new("plank", 60), new("plank", 120), new("plank", 180), new("plank", 300)],
            // Shoulders and the trunk; the last move is already on the floor, where the plank is.
            Warmup = ["shoulder-circles", "overhead-reach-breath", "torso-twists", "cat-cow"]
        },
        new()
        {
            Id = PullUps,
            Unit = ProgressionUnit.Reps,
            Equipment = WorkoutEquipment.BarAndDips,
            // Someone who does next to no pull-ups begins from the row under the dip bars: the
            // same pull with the heels on the floor.
            Steps =
            [
                new("inverted-row", 10), new("inverted-row", 20),
                new("pull-up", 5), new("pull-up", 10), new("pull-up", 15), new("pull-up", 20)
            ],
            // Shoulders and arms, and the reach overhead a hang begins from.
            Warmup = ["march-arm-swings", "shoulder-circles", "big-arm-circles", "overhead-reach-breath"]
        },
        new()
        {
            Id = BarDips,
            Unit = ProgressionUnit.Reps,
            Equipment = WorkoutEquipment.BarAndDips,
            // The easier form is the dip from the floor, which needs no bars.
            Steps =
            [
                new("floor-dips", 10), new("floor-dips", 20),
                new("bar-dip", 5), new("bar-dip", 10), new("bar-dip", 20), new("bar-dip", 30)
            ],
            // Shoulders and elbows, and the chest that opens at the bottom of a dip.
            Warmup = ["march-arm-swings", "arm-circles", "shoulder-circles", "torso-twists"]
        },
        new()
        {
            Id = DeadHang,
            Unit = ProgressionUnit.Seconds,
            Equipment = WorkoutEquipment.BarAndDips,
            Steps = [new("dead-hang", 30), new("dead-hang", 60), new("dead-hang", 90), new("dead-hang", 120)],
            // Shoulders, and the sides of the trunk a hang pulls long.
            Warmup = ["shoulder-circles", "big-arm-circles", "overhead-reach-breath", "side-bends"]
        },
        new()
        {
            Id = HangingKneeRaises,
            Unit = ProgressionUnit.Reps,
            Equipment = WorkoutEquipment.BarAndDips,
            Steps =
            [
                new("hanging-knee-raise", 10), new("hanging-knee-raise", 15),
                new("hanging-knee-raise", 20), new("hanging-knee-raise", 30)
            ],
            // The shoulders that hold the hang, the trunk, and the hips that lift the knees.
            Warmup = ["march-high-knees", "shoulder-circles", "torso-twists", "forward-back-bends"]
        }
    ];

    public static ProgressionProgram? Find(string? id) => All.FirstOrDefault(program => program.Id == id);
}

/// <summary>
/// One run of a program to a result: a row of <c>progression_runs</c>. It holds what the person
/// decided, which program and from which day; where the run stands is read from its days
/// (<see cref="ProgressionDayRecord"/>), see <see cref="ProgressionStatus"/>.
/// </summary>
public class ProgressionRun
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The id of the program (<see cref="ProgressionProgram.Id"/>).</summary>
    public string ProgramId { get; set; } = string.Empty;

    private DateTime _startDate;

    /// <summary>The day the run was begun, a calendar day.</summary>
    public DateTime StartDate
    {
        get => _startDate;
        set => _startDate = AsCalendarDay(value);
    }

    private DateTime? _stoppedOn;

    /// <summary>The day the person left the program, or began it anew; null while the run is on, and for one climbed to the top.</summary>
    public DateTime? StoppedOn
    {
        get => _stoppedOn;
        set => _stoppedOn = value is null ? null : AsCalendarDay(value.Value);
    }

    /// <summary>
    /// The person's own goal for the program, in its unit: the target of the last step
    /// (<see cref="ProgressionProgram.WithGoal"/>). Null for the program's own goal.
    /// </summary>
    public int? Goal { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    internal static DateTime AsCalendarDay(DateTime value) =>
        DateTime.SpecifyKind(value.Date, DateTimeKind.Unspecified);
}

/// <summary>What a day of a program is.</summary>
public enum ProgressionDayKind
{
    /// <summary>One set, as many as the person can: it says where they stand, and proves a step.</summary>
    Test,

    /// <summary>Sets with rests between them; the last one is as many as the person can.</summary>
    Training
}

/// <summary>One set of a day as it was asked and as it was done.</summary>
public class ProgressionSetResult
{
    /// <summary>Repetitions or seconds asked for; for a set of "as many as you can", the least asked for.</summary>
    public int Planned { get; set; }

    /// <summary>What was done. A set closed with "Done" counts as done in full; an open set holds the number the person gave.</summary>
    public int Done { get; set; }

    /// <summary>True for a set of "as many as you can".</summary>
    public bool Open { get; set; }

    /// <summary>The rest that followed the set, as planned; 0 after the last one.</summary>
    public int RestSeconds { get; set; }
}

/// <summary>
/// One day of a run as it was done: a row of <c>progression_days</c>, with the result of every set
/// (the owner's yes to these two collections, 2026-12-20). The day also keeps where the run stood
/// after it, by the rule as it was that day: a later build with other numbers in the rule does not
/// move a person who is already on their way.
/// </summary>
public class ProgressionDayRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid RunId { get; set; }

    private DateTime _date;

    /// <summary>The calendar day the day's work started on, by the clock of the place.</summary>
    public DateTime Date
    {
        get => _date;
        set => _date = ProgressionRun.AsCalendarDay(value);
    }

    /// <summary>The instant the first set began. LiteDB hands instants back in local time.</summary>
    public DateTime StartedAt { get; set; }

    public DateTime EndedAt { get; set; }

    public ProgressionDayKind Kind { get; set; }

    /// <summary>The step the day worked towards.</summary>
    public int StepIndex { get; set; }

    /// <summary>The exercise done, by the catalogue's id.</summary>
    public string ExerciseId { get; set; } = string.Empty;

    public List<ProgressionSetResult> Sets { get; set; } = [];

    /// <summary>What the day was planned from: the most the person was taken to do in one go; null for a first test.</summary>
    public int? LevelBefore { get; set; }

    /// <summary>The same after the day; null when the step that follows is of another exercise, not tested yet.</summary>
    public int? LevelAfter { get; set; }

    /// <summary>The step the run stands on after the day; the number of steps once the last one is reached.</summary>
    public int StepAfter { get; set; }

    /// <summary>
    /// What the run has reached of the exercise it stands in after the day: the target of the
    /// step just below the one it stands on, 0 on the first step of that exercise. By it the
    /// step is found again in a ladder that has changed since (the person's own goal). Null in a
    /// day written before a goal could be changed: such a day is read by <see cref="StepAfter"/>.
    /// </summary>
    public int? ReachedAfter { get; set; }

    /// <summary>True when this day's test reached the target of its step.</summary>
    public bool StepReached { get; set; }

    /// <summary>The session this day left in the diary's workouts, when it left one.</summary>
    public Guid? SessionId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One set of a day as the rule asks for it.</summary>
public sealed record ProgressionSetPlan
{
    /// <summary>
    /// Repetitions or seconds; for an open set, the least to do. 0 in a first test (there is nothing
    /// to aim at yet) and in a test that follows days that fell short (there is nothing to beat).
    /// </summary>
    public required int Planned { get; init; }

    /// <summary>True for "as many as you can": the person says how many it was.</summary>
    public bool Open { get; init; }

    /// <summary>The rest after the set; 0 after the last one.</summary>
    public int RestSeconds { get; init; }
}

/// <summary>The day that comes next in a run, as the rule lays it out.</summary>
public sealed record ProgressionDayPlan
{
    public required ProgressionDayKind Kind { get; init; }

    public required int StepIndex { get; init; }

    public required string ExerciseId { get; init; }

    /// <summary>The target of the step the day works towards.</summary>
    public required int Target { get; init; }

    public required IReadOnlyList<ProgressionSetPlan> Sets { get; init; }

    /// <summary>True for a test that comes because the training days before it fell short of the plan.</summary>
    public bool AfterShortfalls { get; init; }

    /// <summary>Everything asked for in the day, open sets by their least.</summary>
    public int Total => Sets.Sum(set => set.Planned);
}

/// <summary>
/// Where a person stands in a program to a result: worked out from the program, the run and the
/// run's days. Nothing here is stored.
/// </summary>
public sealed record ProgressionStatus
{
    /// <summary>A day of rest stands between two days of one program.</summary>
    public const int DaysBetween = 2;

    /// <summary>The program as the run climbs it: with the person's own goal, when they set one.</summary>
    public required ProgressionProgram Program { get; init; }

    /// <summary>The latest run of the program; null when it was never begun.</summary>
    public ProgressionRun? Run { get; init; }

    /// <summary>The days of that run, oldest first.</summary>
    public IReadOnlyList<ProgressionDayRecord> Days { get; init; } = [];

    /// <summary>The step being climbed; the number of steps once the last one is reached.</summary>
    /// <remarks>
    /// The ladder may have changed since the last day was written: the person may have set their
    /// own goal. The steps of an easier form never change, so there the step is the one written.
    /// In the main exercise the step is found by what was reached: the first one above it.
    /// </remarks>
    public int StepIndex
    {
        get
        {
            var steps = Program.Steps;
            var entry = Program.EntryStepIndex;
            if (Days.Count == 0) return entry;

            var last = Days[^1];
            if (last.StepAfter < entry || last.ReachedAfter is not { } reached)
            {
                return Math.Min(last.StepAfter, steps.Count);
            }

            var index = entry;
            while (index < steps.Count && steps[index].Target <= reached)
            {
                index++;
            }

            return index;
        }
    }

    /// <summary>The most the person is taken to do in one go of the step's exercise; null until a test has said.</summary>
    public int? Level => Days.Count > 0 ? Days[^1].LevelAfter : null;

    public ProgressionStep? Step => StepIndex >= 0 && StepIndex < Program.Steps.Count ? Program.Steps[StepIndex] : null;

    /// <summary>Every step is reached.</summary>
    public bool IsCompleted => Run is not null && StepIndex >= Program.Steps.Count;

    /// <summary>The program is being followed: begun, not left, not climbed to the top.</summary>
    public bool IsActive => Run is not null && Run.StoppedOn is null && !IsCompleted;

    /// <summary>The day the top step was reached; null until then.</summary>
    public DateTime? CompletedOn => IsCompleted && Days.Count > 0 ? Days[^1].Date : null;

    /// <summary>How many training days were done since the last test.</summary>
    public int TrainingDaysSinceTest
    {
        get
        {
            var count = 0;
            for (var i = Days.Count - 1; i >= 0 && Days[i].Kind == ProgressionDayKind.Training; i--)
            {
                count++;
            }

            return count;
        }
    }

    /// <summary>
    /// How many training days in a row, counted back from the latest day, ended with the open set
    /// below its least. A day left before its last set says nothing and is passed over; a test, or
    /// a day whose open set met its least, ends the count.
    /// </summary>
    public int ShortfallsInARow
    {
        get
        {
            var count = 0;
            for (var i = Days.Count - 1; i >= 0 && Days[i].Kind == ProgressionDayKind.Training; i--)
            {
                var sets = Days[i].Sets;
                if (sets.Count == 0 || !sets[^1].Open) continue;
                if (sets[^1].Done >= sets[^1].Planned) break;
                count++;
            }

            return count;
        }
    }

    /// <summary>How far the person is on the way to the step's target, from 0 to 1.</summary>
    public double ShareOfStep =>
        Step is { Target: > 0 } step && Level is { } level ? Math.Clamp((double)level / step.Target, 0, 1) : 0;

    /// <summary>The most done in one go of the step's exercise in this run; null when nothing was.</summary>
    public int? Best
    {
        get
        {
            var exercise = Step?.ExerciseId ?? Program.MainExerciseId;
            var done = Days.Where(day => day.ExerciseId == exercise).SelectMany(day => day.Sets).Select(set => set.Done).ToList();
            return done.Count > 0 && done.Max() > 0 ? done.Max() : null;
        }
    }

    /// <summary>
    /// The day the next day of the program falls on, as of <paramref name="today"/>: today for a
    /// run with no day done yet, otherwise the day after a day of rest, and today again once that
    /// has passed. A first test that sent the person to the easier form asks for no rest: it was
    /// next to no work, and the test of the easier form may follow at once. Null when the program
    /// is not being followed.
    /// </summary>
    public DateTime? NextDate(DateTime today)
    {
        if (!IsActive) return null;

        var day = ProgressionRun.AsCalendarDay(today);
        if (Days.Count == 0) return day;

        var last = Days[^1];
        var rest = last.StepAfter < last.StepIndex ? 0 : DaysBetween;
        var next = last.Date.AddDays(rest);
        return next > day ? next : day;
    }

    /// <summary>True when the next day of the program waits to be done on <paramref name="today"/>.</summary>
    public bool IsDueOn(DateTime today) => NextDate(today) == ProgressionRun.AsCalendarDay(today);

    public static ProgressionStatus From(
        ProgressionProgram program,
        ProgressionRun? run,
        IEnumerable<ProgressionDayRecord>? days)
    {
        ArgumentNullException.ThrowIfNull(program);

        return new ProgressionStatus
        {
            Program = program.WithGoal(run?.Goal),
            Run = run,
            Days = run is null
                ? []
                : (days ?? []).Where(day => day.RunId == run.Id).OrderBy(day => day.Date).ThenBy(day => day.EndedAt).ToList()
        };
    }
}
