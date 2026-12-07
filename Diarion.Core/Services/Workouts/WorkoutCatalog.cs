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

    private WorkoutCatalog(WorkoutCatalogData data)
    {
        _data = data;
        _exercises = data.Exercises.ToDictionary(e => e.Id, StringComparer.Ordinal);
        _workouts = data.Workouts.ToDictionary(w => w.Id, StringComparer.Ordinal);
        _plans = data.Plans.ToDictionary(p => p.Id, StringComparer.Ordinal);
        _levels = data.Levels.ToDictionary(l => l.Level);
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

    public IReadOnlyList<WorkoutDefinition> Workouts => _data.Workouts;

    public IReadOnlyList<WorkoutPlanDefinition> Plans => _data.Plans;

    public WorkoutTimingRules Timing => _data.Timing;

    public IReadOnlyList<string> WarmupExercises => _data.Blocks.Warmup;

    public IReadOnlyList<string> StretchExercises => _data.Blocks.Stretch;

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
        var exercises = CheckExercises(data, faults);
        CheckBlock("warmup", data.Blocks.Warmup, ExerciseGroup.Warmup, exercises, faults);
        CheckBlock("stretch", data.Blocks.Stretch, ExerciseGroup.Stretch, exercises, faults);
        var workouts = CheckWorkouts(data, exercises, faults);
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
        if (timing.PrepareSeconds <= 0 || timing.BlockSeconds <= 0 || timing.BlockSegmentSeconds <= 0)
        {
            faults.Add("timing has a duration that is not positive");
        }

        if (timing.DurationsMinutes.Count == 0 || timing.DurationsMinutes.Any(m => m <= 0))
        {
            faults.Add("timing offers no durations, or one that is not positive");
        }
    }

    private static Dictionary<string, ExerciseDefinition> CheckExercises(WorkoutCatalogData data, List<string> faults)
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

                // With both forms in one circle a level could not swap one for the other without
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

    private static void CheckPlans(
        WorkoutCatalogData data,
        Dictionary<string, WorkoutDefinition> workouts,
        List<string> faults)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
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

            if (plan.Weeks.Any(w => w.Days.Count != plan.Weeks[0].Days.Count))
            {
                faults.Add($"plan '{plan.Id}' has weeks with different numbers of training days");
            }

            foreach (var day in plan.Weeks.SelectMany(w => w.Days))
            {
                if (!workouts.TryGetValue(day.Workout, out var workout))
                {
                    faults.Add($"plan '{plan.Id}' names the missing workout '{day.Workout}'");
                }

                if (!day.FullCircle)
                {
                    if (!data.Timing.DurationsMinutes.Contains(day.Minutes))
                    {
                        faults.Add($"plan '{plan.Id}' asks for {day.Minutes} minutes, which is not a duration on offer");
                    }

                    continue;
                }

                // A day is either a duration or the full circle; both at once would leave two readers
                // (this one and the watch) free to pick different ones.
                if (day.Minutes != 0)
                {
                    faults.Add($"plan '{plan.Id}' asks '{day.Workout}' for the full circle and for {day.Minutes} minutes at once");
                }

                if (workout is { FullCircle: false })
                {
                    faults.Add($"plan '{plan.Id}' asks for the full circle of '{day.Workout}', which does not offer one");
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
