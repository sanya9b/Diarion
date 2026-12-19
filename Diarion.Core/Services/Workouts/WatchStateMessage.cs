using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>Which workouts the watch may start, as the phone's access rule has it (spec 22, D14, R10).</summary>
public enum WatchWorkoutAccess
{
    /// <summary>Every workout: Plus, a trial, or a tier nobody asks about yet.</summary>
    Open,

    /// <summary>The trial workout only: Base, and the free months of a 1.0 user.</summary>
    TrialOnly,

    /// <summary>Nothing: the diary is read-only.</summary>
    ReadOnly
}

/// <summary>A workout from the builder, as much of it as the watch needs to run it (AC8).</summary>
public sealed record WatchCustomWorkout
{
    public required Guid Id { get; init; }

    /// <summary>The id the workout goes by in a session record: <see cref="CustomWorkout.DefinitionId"/>.</summary>
    public required string DefinitionId { get; init; }

    public required string Name { get; init; }

    public required IReadOnlyList<string> Exercises { get; init; }

    public required int WorkSeconds { get; init; }

    public required int RestSeconds { get; init; }
}

/// <summary>The training day of the plan that comes next (spec 22, D8).</summary>
public sealed record WatchPlanDay
{
    /// <summary>The run of the plan: a session done as this day names it, and so moves the plan on.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Which day of the plan, counted from zero across its weeks.</summary>
    public required int DayIndex { get; init; }

    public required string WorkoutId { get; init; }

    /// <summary>
    /// The first calendar day the workout waits on: the day the state was read when it was due
    /// already, otherwise the next of the person's weekdays. It waits from then until it is done.
    /// </summary>
    public required DateTime DueFrom { get; init; }
}

/// <summary>What the watch follows the phone in (spec 22, R15).</summary>
public sealed record WatchState
{
    /// <summary>The level the person trains at.</summary>
    public required WorkoutLevel Level { get; init; }

    /// <summary>The language of the app, "uk" or "en": the watch speaks it too, whatever its own is.</summary>
    public required string Language { get; init; }

    public required WatchWorkoutAccess Access { get; init; }

    /// <summary>The workouts from the builder, in the order they were made.</summary>
    public IReadOnlyList<WatchCustomWorkout> CustomWorkouts { get; init; } = [];

    /// <summary>Null when no plan is being followed, or the plan has no day left.</summary>
    public WatchPlanDay? Plan { get; init; }
}

/// <summary>
/// The state as the phone sends it to the Apple Watch app (spec 22, R15), version 1: a small JSON
/// text, the latest one standing for all before it. The watch reads it with <c>PhoneState</c> of
/// DiarionWatchCore; the two are held to the same examples in
/// <c>Diarion.Tests/Fixtures/watch-messages</c>, these tests writing them and the watch's reading
/// them. A key may be added without a new version: the watch passes over keys it does not know.
/// </summary>
public static class WatchStateMessage
{
    public const string Kind = "phone-state";

    public const int Version = 1;

    private const string DayFormat = "yyyy-MM-dd";

    // Names of built workouts are the person's own words, Cyrillic mostly: written as they are, not
    // as six characters of escape each. The text goes into a dictionary, never into a web page.
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(WatchState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", Kind);
            writer.WriteNumber("version", Version);
            writer.WriteString("level", state.Level.ToString());
            writer.WriteString("language", state.Language);
            writer.WriteString("access", state.Access.ToString());

            writer.WriteStartArray("customWorkouts");
            foreach (var workout in state.CustomWorkouts)
            {
                writer.WriteStartObject();
                writer.WriteString("id", workout.Id.ToString());
                writer.WriteString("definitionId", workout.DefinitionId);
                writer.WriteString("name", workout.Name);
                writer.WriteStartArray("exercises");
                foreach (var exercise in workout.Exercises)
                {
                    writer.WriteStringValue(exercise);
                }

                writer.WriteEndArray();
                writer.WriteNumber("workSeconds", workout.WorkSeconds);
                writer.WriteNumber("restSeconds", workout.RestSeconds);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            if (state.Plan is { } plan)
            {
                writer.WriteStartObject("plan");
                writer.WriteString("runId", plan.RunId.ToString());
                writer.WriteNumber("dayIndex", plan.DayIndex);
                writer.WriteString("workoutId", plan.WorkoutId);
                writer.WriteString("dueFrom", plan.DueFrom.ToString(DayFormat, CultureInfo.InvariantCulture));
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
