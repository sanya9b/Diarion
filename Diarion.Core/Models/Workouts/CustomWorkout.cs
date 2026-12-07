using System;
using System.Collections.Generic;
using System.Linq;
using LiteDB;

namespace Diarion.Models.Workouts;

/// <summary>
/// A workout the person put together in the builder (spec 22, "Конструктор"): a row of
/// <c>custom_workouts</c>. A name, exercises of the library in the order chosen, and its own seconds
/// of work and of rest. It is done once through, as written; the level does not touch it.
/// </summary>
public class CustomWorkout
{
    public const int DefaultWorkSeconds = 30;
    public const int DefaultRestSeconds = 10;
    public const int MinWorkSeconds = 5;
    public const int MaxWorkSeconds = 300;
    public const int MaxRestSeconds = 120;
    public const int MaxNameLength = 60;

    /// <summary>What a built workout's id starts with wherever a catalogue id is expected.</summary>
    public const string DefinitionIdPrefix = "custom-";

    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    /// <summary>Exercise ids of the catalogue, in the order they are done. One may appear twice.</summary>
    public List<string> Exercises { get; set; } = new();

    public int WorkSeconds { get; set; } = DefaultWorkSeconds;

    /// <summary>Zero means the exercises follow each other without rests.</summary>
    public int RestSeconds { get; set; } = DefaultRestSeconds;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>The id this workout goes by in a timeline and in a session record.</summary>
    [BsonIgnore]
    public string DefinitionId => DefinitionIdPrefix + Id.ToString("N");

    /// <summary>The workout as the timeline builder takes it.</summary>
    public WorkoutDefinition ToDefinition() => new()
    {
        Id = DefinitionId,
        Exercises = Exercises.ToList(),
        WorkSeconds = WorkSeconds,
        RestSeconds = RestSeconds
    };
}
