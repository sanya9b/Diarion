using System;
using System.Globalization;
using System.Text.Json;
using Diarion.Models.Workouts;

namespace Diarion.Services.Workouts;

/// <summary>
/// The record of a session as the Apple Watch app sends it to the phone (spec 22, R15), version 1:
/// a small JSON text. The watch writes it with <c>WatchSessionMessage</c> of DiarionWatchCore; the
/// two are held to the same examples in <c>Diarion.Tests/Fixtures/watch-messages</c>, the watch's
/// tests writing them and these reading them.
/// <para>
/// A key may be added without a new version: keys this reader does not know are passed over. A key
/// that changes its meaning needs a new version, and a version this reader does not know is refused.
/// </para>
/// </summary>
public static class WatchSessionMessage
{
    public const string Kind = "workout-session";

    public const int Version = 1;

    /// <summary>
    /// Under this key the text lies in the dictionary WatchConnectivity carries:
    /// <c>WatchEnvelope.messageKey</c> on the watch.
    /// </summary>
    public const string EnvelopeKey = "message";

    private const string DayFormat = "yyyy-MM-dd";

    // The last millisecond a DateTime can hold; anything past it is not a time of a workout.
    private const long LastMillisecond = 253_402_300_799_999;

    /// <summary>
    /// The diary's record of the session the text describes, or null when the text is not such a
    /// message or says something a session cannot be. Measurements that make no sense are left out
    /// and the session is kept: the workout was done whatever the sensor said.
    /// </summary>
    public static WorkoutSessionRecord? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (Text(root, "kind") != Kind || Whole(root, "version") != Version) return null;

            if (!Guid.TryParse(Text(root, "id"), out var id) || id == Guid.Empty) return null;
            if (Text(root, "workoutId") is not { Length: > 0 } workoutId) return null;
            if (Named<WorkoutLevel>(Text(root, "level")) is not { } level) return null;
            if (Named<WorkoutOutcome>(Text(root, "outcome")) is not { } outcome) return null;

            var startedAt = Whole(root, "startedAt") ?? -1;
            var endedAt = Whole(root, "endedAt") ?? -1;
            if (startedAt < 0 || endedAt < startedAt || endedAt > LastMillisecond) return null;

            var started = DateTimeOffset.FromUnixTimeMilliseconds(startedAt).UtcDateTime;
            if (!DateTime.TryParseExact(
                    Text(root, "localDate"), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                return null;
            }

            // The day is the watch's own, by the clock on the wrist. No clock on Earth is more than
            // a day away from UTC, so a day further off than that is not the day of this session.
            if (Math.Abs((day - started.Date).TotalDays) > 1) return null;

            if (Count(root, "plannedSeconds") is not { } plannedSeconds) return null;
            if (Count(root, "activeSeconds") is not { } activeSeconds) return null;
            if (Count(root, "exercisesPlanned") is not { } exercisesPlanned || exercisesPlanned == 0) return null;
            if (Count(root, "exercisesDone") is not { } exercisesDone || exercisesDone > exercisesPlanned) return null;

            // A session done as a day of the plan names the run and the day; one without the
            // other names nothing.
            Guid? planRunId = null;
            int? planDayIndex = null;
            if (Guid.TryParse(Text(root, "planRunId"), out var run) && run != Guid.Empty
                && Count(root, "planDayIndex") is { } dayIndex)
            {
                planRunId = run;
                planDayIndex = dayIndex;
            }

            // A workout from the builder comes with the name it had on the day, as the record keeps it.
            Guid? customWorkoutId = null;
            string? workoutName = null;
            if (Guid.TryParse(Text(root, "customWorkoutId"), out var custom) && custom != Guid.Empty
                && Text(root, "workoutName")?.Trim() is { Length: > 0 } name)
            {
                customWorkoutId = custom;
                workoutName = name.Length > CustomWorkout.MaxNameLength ? name[..CustomWorkout.MaxNameLength] : name;
            }

            return new WorkoutSessionRecord
            {
                Id = id,
                Date = day,
                StartedAt = started,
                EndedAt = DateTimeOffset.FromUnixTimeMilliseconds(endedAt).UtcDateTime,
                WorkoutId = workoutId,
                CustomWorkoutId = customWorkoutId,
                WorkoutName = workoutName,
                PlanRunId = planRunId,
                PlanDayIndex = planDayIndex,
                Level = level,
                PlannedSeconds = plannedSeconds,
                ActiveSeconds = activeSeconds,
                ExercisesPlanned = exercisesPlanned,
                ExercisesDone = exercisesDone,
                Outcome = outcome,
                Source = WorkoutSource.Watch,
                AverageHeartRate = Beats(Number(root, "averageHeartRate")),
                ActiveCalories = Calories(Number(root, "activeCalories"))
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Whole(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : null;

    /// <summary>A whole number that is not negative and fits a count of seconds or exercises.</summary>
    private static int? Count(JsonElement root, string name) =>
        Whole(root, name) is >= 0 and <= int.MaxValue and var number ? (int)number : null;

    private static double? Number(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : null;

    /// <summary>Beats a minute a heart can make; anything else is the sensor's mistake.</summary>
    private static int? Beats(double? measured) =>
        measured is >= 20 and <= 260 ? (int)Math.Round(measured.Value) : null;

    private static double? Calories(double? measured) =>
        measured is > 0 and <= 5000 ? measured : null;

    /// <summary>The member with exactly this name. Not <c>Enum.TryParse</c>: that one takes "7" for a member too.</summary>
    private static T? Named<T>(string? name)
        where T : struct, Enum =>
        name is not null && Array.IndexOf(Enum.GetNames<T>(), name) >= 0 ? Enum.Parse<T>(name) : null;
}
