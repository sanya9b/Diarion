using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>How a session the phone led has ended, as the watch is told of it.</summary>
public sealed record WatchLiveEnding
{
    public required DateTimeOffset At { get; init; }

    public required bool Completed { get; init; }

    public required bool EndedEarly { get; init; }

    public required int ActiveSeconds { get; init; }

    public required int ExercisesDone { get; init; }

    public required int ExercisesPlanned { get; init; }

    /// <summary>True when the session is a workout worth keeping in Health: the phone's own rule (R16).</summary>
    public required bool Keeps { get; init; }
}

/// <summary>
/// Where a session that the phone leads stands, as the Apple Watch is told of it (spec 22, R17; the
/// owner's word, 2026-12-19: a workout started on the phone is seen on the watch, and its double
/// can be opened there). The phone is the one that counts; the watch stands where it is told to and
/// runs on from there by its own clock until the next word.
/// </summary>
public sealed record WatchLiveSession
{
    /// <summary>The id the session's record will have in the diary.</summary>
    public required Guid Id { get; init; }

    /// <summary>Rises with every word about the session: an older word that arrives late is passed over.</summary>
    public required int Sequence { get; init; }

    /// <summary>The workout's name as the phone shows it, in the app's language.</summary>
    public required string Name { get; init; }

    /// <summary>The whole session, stretch by stretch: the watch builds nothing of its own.</summary>
    public required WorkoutTimeline Timeline { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>When <see cref="PositionSeconds"/> was read.</summary>
    public required DateTimeOffset At { get; init; }

    /// <summary>Seconds on the session's own clock: pauses do not count, a skipped stretch does.</summary>
    public required double PositionSeconds { get; init; }

    public required bool Paused { get; init; }

    /// <summary>Null while the session goes on.</summary>
    public WatchLiveEnding? Ended { get; init; }
}

/// <summary>
/// The word about a session in progress as it travels to the watch, version 1: a small JSON text.
/// The watch reads it with <c>PhoneLiveSession</c> of DiarionWatchCore; the two are held to the same
/// examples in <c>Diarion.Tests/Fixtures/watch-messages</c>, these tests writing them and the
/// watch's reading them. A key may be added without a new version.
/// </summary>
public static class WatchLiveMessage
{
    public const string Kind = "live-session";

    public const int Version = 1;

    /// <summary>
    /// Under this key the text lies beside the state, in the application context and in a message
    /// sent at once: <c>PhoneLiveSession.contextKey</c> on the watch.
    /// </summary>
    public const string ContextKey = "live";

    /// <summary>
    /// Under this key the watch names the session it measures and will write to Health itself:
    /// in its own application context and in a message sent at once.
    /// </summary>
    public const string FollowingKey = "following";

    /// <summary>A tap on the wrist: the word of the command, with the session it is meant for.</summary>
    public const string CommandKey = "command";

    public const string CommandSessionKey = "session";

    // The name is the person's own words or the app's, Cyrillic mostly: written as it is.
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(WatchLiveSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", Kind);
            writer.WriteNumber("version", Version);
            writer.WriteString("id", session.Id.ToString());
            writer.WriteNumber("seq", session.Sequence);
            writer.WriteString("name", session.Name);
            writer.WriteString("workoutId", session.Timeline.WorkoutId);
            writer.WriteString("level", session.Timeline.Level.ToString());
            writer.WriteNumber("startedAt", session.StartedAt.ToUnixTimeMilliseconds());
            writer.WriteNumber("at", session.At.ToUnixTimeMilliseconds());
            // To the millisecond: more than a wrist can tell, and the text stays short.
            writer.WriteNumber("position", Math.Round(Math.Max(session.PositionSeconds, 0), 3));
            writer.WriteBoolean("paused", session.Paused);
            writer.WriteNumber("circuitExercises", session.Timeline.CircuitExercises);

            writer.WriteStartArray("segments");
            foreach (var segment in session.Timeline.Segments)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", segment.Kind.ToString());
                writer.WriteString("part", segment.Part.ToString());
                writer.WriteString("exercise", segment.ExerciseId);
                writer.WriteNumber("seconds", segment.DurationSeconds);
                if (segment.SwitchSideAtSeconds is { } switchAt) writer.WriteNumber("switchAt", switchAt);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            if (session.Ended is { } ended)
            {
                writer.WriteStartObject("ended");
                writer.WriteNumber("at", ended.At.ToUnixTimeMilliseconds());
                writer.WriteBoolean("completed", ended.Completed);
                writer.WriteBoolean("endedEarly", ended.EndedEarly);
                writer.WriteNumber("activeSeconds", ended.ActiveSeconds);
                writer.WriteNumber("exercisesDone", ended.ExercisesDone);
                writer.WriteNumber("exercisesPlanned", ended.ExercisesPlanned);
                writer.WriteBoolean("keeps", ended.Keeps);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

/// <summary>What a tap on the wrist asks of a session the phone leads.</summary>
public enum WatchLiveCommandKind
{
    Pause,
    Resume,

    /// <summary>On to the next stretch.</summary>
    Skip,

    /// <summary>End here and keep what was done.</summary>
    Finish
}

/// <summary>A tap on the wrist, with the session it was meant for.</summary>
public readonly record struct WatchLiveCommand(Guid SessionId, WatchLiveCommandKind Kind)
{
    /// <summary>The command the two words name; null when they name none.</summary>
    public static WatchLiveCommand? Read(string? sessionId, string? word)
    {
        if (!Guid.TryParse(sessionId, out var id) || id == Guid.Empty) return null;

        return word switch
        {
            "pause" => new WatchLiveCommand(id, WatchLiveCommandKind.Pause),
            "resume" => new WatchLiveCommand(id, WatchLiveCommandKind.Resume),
            "skip" => new WatchLiveCommand(id, WatchLiveCommandKind.Skip),
            "finish" => new WatchLiveCommand(id, WatchLiveCommandKind.Finish),
            _ => null
        };
    }
}

/// <summary>What the watch measured of a session the phone led, and whether it wrote it to Health.</summary>
/// <param name="Id">The session's id, the phone's own.</param>
/// <param name="AverageHeartRate">Beats a minute over the session; null when nothing was measured.</param>
/// <param name="ActiveCalories">Kilocalories of activity; null when nothing was measured.</param>
/// <param name="Saved">True when the watch's Health holds the workout: the phone then writes none.</param>
public sealed record WatchSessionVitals(Guid Id, int? AverageHeartRate, double? ActiveCalories, bool Saved);

/// <summary>
/// The measurements of a led session as the watch sends them when it is over, version 1. The watch
/// writes it with <c>WatchVitalsMessage</c> of DiarionWatchCore; one example is shared, the watch's
/// tests writing it and these reading it.
/// </summary>
public static class WatchVitalsMessage
{
    public const string Kind = "session-vitals";

    public const int Version = 1;

    public static WatchSessionVitals? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String || kind.GetString() != Kind) return null;
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var number) || number != Version)
            {
                return null;
            }

            if (!root.TryGetProperty("id", out var idText) || idText.ValueKind != JsonValueKind.String
                || !Guid.TryParse(idText.GetString(), out var id) || id == Guid.Empty)
            {
                return null;
            }

            var saved = root.TryGetProperty("saved", out var flag) && flag.ValueKind == JsonValueKind.True;

            // The same sense as for a session of the watch's own: what a heart cannot do is the sensor's mistake.
            int? heartRate = Number(root, "averageHeartRate") is >= 20 and <= 260 and var beats ? (int)Math.Round(beats) : null;
            double? calories = Number(root, "activeCalories") is > 0 and <= 5000 and var burnt ? burnt : null;
            return new WatchSessionVitals(id, heartRate, calories, saved);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static double? Number(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : null;
}
