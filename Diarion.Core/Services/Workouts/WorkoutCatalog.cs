using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// The catalogue file read and checked (spec 22, R1). A file with a dangling reference is refused
/// whole, with every fault named: a workout that points at a missing exercise must fail in a test,
/// not halfway through somebody's session.
/// </summary>
public sealed class WorkoutCatalog : IWorkoutCatalog
{
    /// <summary>The name the file is embedded under (see Diarion.Core.csproj).</summary>
    public const string ResourceName = "Diarion.Workouts.workout-catalog.json";

    private readonly WorkoutCatalogData _data;
    private readonly Dictionary<string, ExerciseDefinition> _exercises;
    private readonly Dictionary<string, WorkoutDefinition> _workouts;
    private readonly Dictionary<string, WorkoutPlanDefinition> _plans;
    private readonly Dictionary<WorkoutLevel, WorkoutLevelTiming> _levels;
    private readonly List<WorkoutDefinition> _featured;
    private readonly List<ExerciseDefinition> _library;
    private readonly List<WorkoutEquipmentKind> _kinds;

    private WorkoutCatalog(WorkoutCatalogData data)
    {
        _data = data;
        _exercises = data.Exercises.ToDictionary(e => e.Id, StringComparer.Ordinal);
        _workouts = data.Workouts.ToDictionary(w => w.Id, StringComparer.Ordinal);
        _plans = data.Plans.ToDictionary(p => p.Id, StringComparer.Ordinal);
        _levels = data.Levels.ToDictionary(l => l.Level);

        // A file that features nothing still has the one workout everybody may start.
        _featured = data.Featured is { Count: > 0 } featured
            ? featured.Select(id => _workouts[id]).ToList()
            : data.Workouts.Where(w => w.Trial).ToList();

        // A file that lists no kinds was written when there was one: what needs nothing.
        _kinds = data.Kinds is { Count: > 0 } kinds
            ? kinds.ToList()
            : [new WorkoutEquipmentKind { Equipment = WorkoutEquipment.None, Available = true }];

        _library = data.Exercises.Where(e => e.Animated && !e.VariantOnly).ToList();
        HasWarmup = data.Blocks.Warmup.All(id => _exercises[id].Animated);
        HasStretch = data.Blocks.Stretch.All(id => _exercises[id].Animated);
    }

    /// <summary>The catalogue that ships inside the app.</summary>
    public static WorkoutCatalog LoadEmbedded() => Parse(ReadEmbeddedJson());

    /// <summary>The text of the shipped file, as the watch app and the tests read it.</summary>
    public static string ReadEmbeddedJson()
    {
        using var stream = typeof(WorkoutCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException($"The workout catalogue '{ResourceName}' is not embedded in the assembly.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Reads and checks a catalogue; throws <see cref="InvalidDataException"/> naming every fault.</summary>
    public static WorkoutCatalog Parse(string json)
    {
        WorkoutCatalogData? data;
        try
        {
            data = JsonSerializer.Deserialize(json, WorkoutJsonContext.Default.WorkoutCatalogData);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The workout catalogue is not readable: {ex.Message}", ex);
        }

        if (data is null)
        {
            throw new InvalidDataException("The workout catalogue is empty.");
        }

        var faults = Check(data);
        if (faults.Count > 0)
        {
            throw new InvalidDataException("The workout catalogue is inconsistent: " + string.Join("; ", faults));
        }

        return new WorkoutCatalog(data);
    }

    public int SchemaVersion => _data.SchemaVersion;

    public IReadOnlyList<ExerciseDefinition> Exercises => _data.Exercises;

    public IReadOnlyList<ExerciseDefinition> LibraryExercises => _library;

    public IReadOnlyList<WorkoutDefinition> Workouts => _data.Workouts;

    public IReadOnlyList<WorkoutDefinition> FeaturedWorkouts => _featured;

    public IReadOnlyList<WorkoutPlanDefinition> Plans => _data.Plans;

    public IReadOnlyList<WorkoutEquipmentKind> Kinds => _kinds;

    public WorkoutTimingRules Timing => _data.Timing;

    public IReadOnlyList<string> WarmupExercises => _data.Blocks.Warmup;

    public IReadOnlyList<string> StretchExercises => _data.Blocks.Stretch;

    public bool HasWarmup { get; }

    public bool HasStretch { get; }

    public WorkoutLevelTiming TimingFor(WorkoutLevel level) => _levels[level];

    public ExerciseDefinition Exercise(string id) =>
        FindExercise(id) ?? throw new KeyNotFoundException($"The workout catalogue has no exercise '{id}'.");

    // The Find methods take ids read back from the diary, and LiteDB hands an empty string back as
    // null: a missing id is "not found", never an exception.
    public ExerciseDefinition? FindExercise(string id) => id is null ? null : _exercises.GetValueOrDefault(id);

    public WorkoutDefinition? FindWorkout(string id) => id is null ? null : _workouts.GetValueOrDefault(id);

    public WorkoutPlanDefinition? FindPlan(string id) => id is null ? null : _plans.GetValueOrDefault(id);

    private static List<string> Check(WorkoutCatalogData data)
    {
        var faults = new List<string>();

        if (data.SchemaVersion != WorkoutCatalogData.CurrentSchemaVersion)
        {
            // Nothing below can be trusted about a file written for another reader.
            faults.Add($"schema {data.SchemaVersion} is not the schema {WorkoutCatalogData.CurrentSchemaVersion} this build reads");
            return faults;
        }

        CheckTiming(data, faults);
        var available = CheckKinds(data, faults);
        var exercises = CheckExercises(data, available, faults);
        CheckBlock("warmup", data.Blocks.Warmup, ExerciseGroup.Warmup, exercises, faults);
        CheckBlock("stretch", data.Blocks.Stretch, ExerciseGroup.Stretch, exercises, faults);
        var workouts = CheckWorkouts(data, exercises, available, faults);
        CheckFeatured(data, workouts, exercises, faults);
        CheckPlans(data, workouts, faults);
        return faults;
    }

    private static void CheckTiming(WorkoutCatalogData data, List<string> faults)
    {
        foreach (var level in Enum.GetValues<WorkoutLevel>())
        {
            var rows = data.Levels.Where(l => l.Level == level).ToList();
            if (rows.Count != 1)
            {
                faults.Add($"level {level} has {rows.Count} rows, not one");
            }
            else if (rows[0].WorkSeconds <= 0 || rows[0].RestSeconds < 0)
            {
                faults.Add($"level {level} has no positive work time or a negative rest");
            }
        }

        var timing = data.Timing;
        if (timing.PrepareSeconds <= 0 || timing.BlockSeconds <= 0 || timing.BlockSegmentSeconds <= 0
            || timing.WarmupSegmentSeconds is <= 0)
        {
            faults.Add("timing has a duration that is not positive");
        }
    }

    /// <summary>The kinds the file has workouts of; what it names as still to come is not among them.</summary>
    private static HashSet<WorkoutEquipment> CheckKinds(WorkoutCatalogData data, List<string> faults)
    {
        // A file that lists no kinds was written when there was one: what needs nothing.
        var available = new HashSet<WorkoutEquipment> { WorkoutEquipment.None };
        if (data.Kinds is not { Count: > 0 } kinds) return available;

        var seen = new HashSet<WorkoutEquipment>();
        foreach (var kind in kinds)
        {
            if (!Enum.IsDefined(kind.Equipment))
            {
                faults.Add($"the kinds list the equipment {(int)kind.Equipment}, which is not one this build knows");
            }
            else if (!seen.Add(kind.Equipment))
            {
                faults.Add($"the kinds list {kind.Equipment} twice");
            }
            else if (kind.Available)
            {
                available.Add(kind.Equipment);
            }
        }

        // What a person builds needs nothing, and so does every file written before the kinds were.
        if (!kinds.Any(k => k.Equipment == WorkoutEquipment.None && k.Available))
        {
            faults.Add($"the kinds do not list {WorkoutEquipment.None} as available");
        }

        return available;
    }

    private static Dictionary<string, ExerciseDefinition> CheckExercises(
        WorkoutCatalogData data,
        HashSet<WorkoutEquipment> available,
        List<string> faults)
    {
        var exercises = new Dictionary<string, ExerciseDefinition>(StringComparer.Ordinal);
        foreach (var exercise in data.Exercises)
        {
            if (string.IsNullOrWhiteSpace(exercise.Id) || string.IsNullOrWhiteSpace(exercise.Clip))
            {
                faults.Add($"exercise '{exercise.Id}' has no id or no clip");
            }
            else if (!exercises.TryAdd(exercise.Id, exercise))
            {
                faults.Add($"exercise '{exercise.Id}' is listed twice");
            }
        }

        foreach (var exercise in exercises.Values)
        {
            // A kind named as still to come holds nothing yet: its card on the screen says so.
            if (!available.Contains(exercise.Equipment))
            {
                faults.Add($"exercise '{exercise.Id}' needs {exercise.Equipment}, a kind that is not available");
            }

            if (exercise.Barbell && exercise.Equipment != WorkoutEquipment.Weights)
            {
                faults.Add($"exercise '{exercise.Id}' is done with a barbell and is not of the kind {WorkoutEquipment.Weights}");
            }

            if (!Enum.IsDefined(exercise.Difficulty))
            {
                faults.Add($"exercise '{exercise.Id}' has the difficulty {(int)exercise.Difficulty}, which is not one of the four");
            }

            // Category 0 is the moves that load nothing, and the warm-up is nothing else.
            var gentle = exercise.Group is ExerciseGroup.Warmup or ExerciseGroup.Stretch;
            if (gentle != (exercise.Difficulty == ExerciseDifficulty.Warmup))
            {
                faults.Add($"exercise '{exercise.Id}' of the group {exercise.Group} has the difficulty {exercise.Difficulty}");
            }

            // The easier form of an exercise is not the harder of the two.
            if (exercise.Easier is { } lighter && exercises.TryGetValue(lighter, out var light) &&
                light.Difficulty > exercise.Difficulty)
            {
                faults.Add($"exercise '{exercise.Id}' names the easier '{lighter}', which is marked as more difficult");
            }

            // A variant must point back, or a beginner and an advanced session disagree about the pair.
            if (exercise.Easier is { } easier &&
                (!exercises.TryGetValue(easier, out var easy) || easy.Harder != exercise.Id))
            {
                faults.Add($"exercise '{exercise.Id}' names the easier '{easier}', which does not name it back as harder");
            }

            if (exercise.Harder is { } harder &&
                (!exercises.TryGetValue(harder, out var hard) || hard.Easier != exercise.Id))
            {
                faults.Add($"exercise '{exercise.Id}' names the harder '{harder}', which does not name it back as easier");
            }
        }

        return exercises;
    }

    private static void CheckBlock(
        string name,
        IReadOnlyList<string> ids,
        ExerciseGroup group,
        Dictionary<string, ExerciseDefinition> exercises,
        List<string> faults)
    {
        if (ids.Count == 0)
        {
            faults.Add($"the {name} block is empty");
        }

        foreach (var id in ids)
        {
            if (!exercises.TryGetValue(id, out var exercise))
            {
                faults.Add($"the {name} block names the missing exercise '{id}'");
            }
            else if (exercise.Group != group)
            {
                faults.Add($"the {name} block names '{id}', which belongs to {exercise.Group}");
            }
        }
    }

    private static Dictionary<string, WorkoutDefinition> CheckWorkouts(
        WorkoutCatalogData data,
        Dictionary<string, ExerciseDefinition> exercises,
        HashSet<WorkoutEquipment> available,
        List<string> faults)
    {
        var workouts = new Dictionary<string, WorkoutDefinition>(StringComparer.Ordinal);
        foreach (var workout in data.Workouts)
        {
            if (string.IsNullOrWhiteSpace(workout.Id) || !workouts.TryAdd(workout.Id, workout))
            {
                faults.Add($"workout '{workout.Id}' has no id or is listed twice");
                continue;
            }

            if (workout.Exercises.Count == 0)
            {
                faults.Add($"workout '{workout.Id}' has no exercises");
            }

            CheckOwnDurations(workout, faults);

            if (!available.Contains(workout.Equipment))
            {
                faults.Add($"workout '{workout.Id}' is of the kind {workout.Equipment}, which is not available");
            }

            if (workout.Cover is { } cover)
            {
                if (!workout.Exercises.Contains(cover))
                {
                    faults.Add($"workout '{workout.Id}' has the cover '{cover}', which is not one of its exercises");
                }
                else if (exercises.TryGetValue(cover, out var shown) && (shown.Easier is not null || shown.Harder is not null))
                {
                    faults.Add($"workout '{workout.Id}' has the cover '{cover}', which a level may swap for another form");
                }
            }

            foreach (var id in workout.Exercises)
            {
                if (!exercises.TryGetValue(id, out var exercise))
                {
                    faults.Add($"workout '{workout.Id}' names the missing exercise '{id}'");
                    continue;
                }

                if (workout.Quiet && !exercise.Quiet)
                {
                    faults.Add($"workout '{workout.Id}' is quiet and lists '{id}', which is not");
                }

                // A workout asks for nothing beyond its kind: one that needs no equipment has no
                // pull-ups in it, while one with a bar may still hold a plank.
                if (exercise.Equipment != WorkoutEquipment.None && exercise.Equipment != workout.Equipment)
                {
                    faults.Add($"workout '{workout.Id}' of the kind {workout.Equipment} lists '{id}', which needs {exercise.Equipment}");
                }

                // With both forms in one workout a level could not swap one for the other without
                // repeating it, and the rule for that would be a guess.
                if ((exercise.Easier is { } easier && workout.Exercises.Contains(easier)) ||
                    (exercise.Harder is { } harder && workout.Exercises.Contains(harder)))
                {
                    faults.Add($"workout '{workout.Id}' lists '{id}' together with its own variant");
                }
            }
        }

        var trials = data.Workouts.Count(w => w.Trial);
        if (trials != 1)
        {
            faults.Add($"{trials} workouts are marked as the trial one, not exactly one");
        }

        return workouts;
    }

    /// <summary>A workout either takes its seconds from the level or brings both of its own.</summary>
    private static void CheckOwnDurations(WorkoutDefinition workout, List<string> faults)
    {
        if ((workout.WorkSeconds is null) != (workout.RestSeconds is null))
        {
            faults.Add($"workout '{workout.Id}' names only one of its own work and rest times");
        }

        if (workout.HasOwnDurations && (workout.WorkSeconds <= 0 || workout.RestSeconds < 0))
        {
            faults.Add($"workout '{workout.Id}' has no positive work time or a negative rest");
        }
    }

    private static void CheckFeatured(
        WorkoutCatalogData data,
        Dictionary<string, WorkoutDefinition> workouts,
        Dictionary<string, ExerciseDefinition> exercises,
        List<string> faults)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in data.Featured ?? [])
        {
            if (!workouts.TryGetValue(id, out var workout))
            {
                faults.Add($"the featured list names the missing workout '{id}'");
                continue;
            }

            if (!seen.Add(id))
            {
                faults.Add($"the featured list names '{id}' twice");
                continue;
            }

            // A workout is offered only together with its movements: its own exercises and the
            // forms a level may put in their place.
            foreach (var exerciseId in workout.Exercises)
            {
                if (!exercises.TryGetValue(exerciseId, out var exercise)) continue;

                foreach (var shown in new[] { exercise.Id, exercise.Easier, exercise.Harder })
                {
                    if (shown is not null && exercises.TryGetValue(shown, out var form) && !form.Animated)
                    {
                        faults.Add($"the featured workout '{id}' can show '{shown}', which the figure has no movement for");
                    }
                }
            }
        }
    }

    private static void CheckPlans(
        WorkoutCatalogData data,
        Dictionary<string, WorkoutDefinition> workouts,
        List<string> faults)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var lengths = new HashSet<(WorkoutPlanGoal, int)>();
        foreach (var plan in data.Plans)
        {
            if (string.IsNullOrWhiteSpace(plan.Id) || !seen.Add(plan.Id))
            {
                faults.Add($"plan '{plan.Id}' has no id or is listed twice");
                continue;
            }

            if (plan.Weeks.Count == 0 || plan.Weeks.Any(w => w.Days.Count == 0))
            {
                faults.Add($"plan '{plan.Id}' has no weeks, or a week without training days");
                continue;
            }

            // A plan is picked by what it is for and how long it lasts: two that agree on both
            // could not be told apart on the page.
            if (!lengths.Add((plan.Goal, plan.Weeks.Count)))
            {
                faults.Add($"plan '{plan.Id}' is a second {plan.Goal} plan of {plan.Weeks.Count} weeks");
            }

            if (plan.Weeks.Any(w => w.Days.Count != plan.Weeks[0].Days.Count))
            {
                faults.Add($"plan '{plan.Id}' has weeks with different numbers of training days");
            }

            if (plan.Weeks[0].Days.Count < WorkoutPlanDefinition.DefaultDaysPerWeek)
            {
                faults.Add(
                    $"plan '{plan.Id}' lists fewer than {WorkoutPlanDefinition.DefaultDaysPerWeek} training days a week");
            }

            if (plan.Weeks.Any(w => w.Days.Select(d => d.Workout).Distinct(StringComparer.Ordinal).Count() != w.Days.Count))
            {
                faults.Add($"plan '{plan.Id}' has a week with the same workout twice");
            }

            foreach (var day in plan.Weeks.SelectMany(w => w.Days))
            {
                if (!workouts.ContainsKey(day.Workout))
                {
                    faults.Add($"plan '{plan.Id}' names the missing workout '{day.Workout}'");
                }
            }
        }
    }
}

/// <summary>
/// Source-generated rather than reflection-based, like the widget snapshot: the trimmed Android and
/// iOS builds carry no warning and no surprise. camelCase names and enums by name are what the Swift
/// side of the watch decodes against.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    WriteIndented = false)]
[JsonSerializable(typeof(WorkoutCatalogData))]
[JsonSerializable(typeof(WorkoutSessionState))]
internal sealed partial class WorkoutJsonContext : JsonSerializerContext
{
}
