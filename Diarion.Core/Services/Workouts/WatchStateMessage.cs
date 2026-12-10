using System;
using System.IO;
using System.Text;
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

/// <summary>What the watch follows the phone in (spec 22, R15).</summary>
public sealed record WatchState
{
    /// <summary>The level the person trains at.</summary>
    public required WorkoutLevel Level { get; init; }

    /// <summary>The language of the app, "uk" or "en": the watch speaks it too, whatever its own is.</summary>
    public required string Language { get; init; }

    public required WatchWorkoutAccess Access { get; init; }
}

/// <summary>
/// The state as the phone sends it to the Apple Watch app (spec 22, R15), version 1: a small JSON
/// text, the latest one standing for all before it. The watch reads it with <c>PhoneState</c> of
/// DiarionWatchCore; the two are held to the same example in
/// <c>Diarion.Tests/Fixtures/watch-messages</c>, these tests writing it and the watch's reading it.
/// A key may be added without a new version: the watch passes over keys it does not know.
/// </summary>
public static class WatchStateMessage
{
    public const string Kind = "phone-state";

    public const int Version = 1;

    public static string Write(WatchState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", Kind);
            writer.WriteNumber("version", Version);
            writer.WriteString("level", state.Level.ToString());
            writer.WriteString("language", state.Language);
            writer.WriteString("access", state.Access.ToString());
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
