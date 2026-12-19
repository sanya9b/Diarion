using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Diarion.Models.Workouts;
using Diarion.Resources.Localization;

namespace Diarion.Services.Workouts;

/// <summary>The sounds of a session, beside the voice (spec 22, D4).</summary>
public enum WorkoutSignal
{
    None,

    /// <summary>An exercise begins.</summary>
    ExerciseStart,

    /// <summary>Three seconds are left of the exercise, the rest or the "get ready".</summary>
    EndingSoon,

    /// <summary>A rest begins.</summary>
    Rest,

    /// <summary>The session has run to its end.</summary>
    Finish
}

/// <summary>
/// The lines the voice has on record (spec 22, D4): one small recording for each id, in each
/// language of the app (<c>tools/workouts/gen_voice.py</c>). The name of an exercise is a line of
/// its own, said alone or after a lead-in, so it is recorded once and sounds the same wherever
/// it comes.
/// </summary>
public static class WorkoutVoiceLine
{
    public const string GetReady = "get-ready";
    public const string RestNext = "rest-next";
    public const string Halfway = "halfway";
    public const string SwitchSide = "switch-side";
    public const string Three = "three";
    public const string Two = "two";
    public const string One = "one";
    public const string Finished = "finished";

    private const string ExercisePrefix = "exercise-";

    /// <summary>Every line that is not the name of an exercise.</summary>
    public static IReadOnlyList<string> Fixed { get; } = [GetReady, RestNext, Halfway, SwitchSide, Three, Two, One, Finished];

    /// <summary>The line that names an exercise.</summary>
    public static string Exercise(string exerciseId) => ExercisePrefix + exerciseId;

    /// <summary>The exercise a line names, or null for a line that names none.</summary>
    public static string? ExerciseOf(string line) =>
        line is not null && line.StartsWith(ExercisePrefix, StringComparison.Ordinal) ? line[ExercisePrefix.Length..] : null;
}

/// <summary>
/// What the voice says and which signal sounds for each cue of a session (spec 22, D4). One place,
/// pure and testable: the phone plays the recorded lines, the watch will read the same table, and
/// both have to say the same thing. Whether the voice or the signals are switched on is not
/// decided here.
/// </summary>
public static class WorkoutCueScript
{
    /// <summary>
    /// The language the recordings are taken in: the app's own where the voice was recorded in it,
    /// English otherwise, as with the words on screen.
    /// </summary>
    public static string VoiceLanguage =>
        (AppResources.Culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "uk" ? "uk" : "en";

    /// <summary>
    /// The recorded lines for a cue, in the order they are said; none where the voice stays silent.
    /// </summary>
    public static IReadOnlyList<string> Lines(WorkoutCue cue, WorkoutTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentNullException.ThrowIfNull(timeline);

        switch (cue.Kind)
        {
            case WorkoutCueKind.NextExercise:
                var leadIn = SegmentOf(cue, timeline)?.Kind == WorkoutSegmentKind.Prepare
                    ? WorkoutVoiceLine.GetReady
                    : WorkoutVoiceLine.RestNext;
                return Named(cue) is { } next ? [leadIn, next] : [leadIn];

            case WorkoutCueKind.SegmentStarted:
                // The warm-up and the stretch run without rests between their exercises, and so does
                // a built workout with a rest of zero: nothing has named the exercise before it starts.
                return IsUnannouncedWork(cue, timeline) && Named(cue) is { } started ? [started] : [];

            case WorkoutCueKind.Halfway:
                return [WorkoutVoiceLine.Halfway];

            case WorkoutCueKind.SwitchSide:
                return [WorkoutVoiceLine.SwitchSide];

            case WorkoutCueKind.Countdown:
                return cue.Count switch
                {
                    3 => [WorkoutVoiceLine.Three],
                    2 => [WorkoutVoiceLine.Two],
                    1 => [WorkoutVoiceLine.One],
                    _ => []
                };

            case WorkoutCueKind.Finished:
                return [WorkoutVoiceLine.Finished];

            default:
                return [];
        }
    }

    /// <summary>
    /// The words for a cue in the app's language: what its lines say, read in a row. Null where
    /// the voice stays silent.
    /// </summary>
    public static string? Phrase(WorkoutCue cue, WorkoutTimeline timeline)
    {
        var lines = Lines(cue, timeline);
        return lines.Count == 0 ? null : string.Join(' ', lines.Select(Words));
    }

    /// <summary>
    /// What a line says, in the app's language. The recording is made from these very words, and a
    /// test holds the two together: a line reworded here and not recorded again fails it.
    /// </summary>
    public static string Words(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line switch
        {
            WorkoutVoiceLine.GetReady => LeadIn(AppResources.WorkoutCueGetReady),
            WorkoutVoiceLine.RestNext => LeadIn(AppResources.WorkoutCueRestNext),
            WorkoutVoiceLine.Halfway => AppResources.WorkoutCueHalfway,
            WorkoutVoiceLine.SwitchSide => AppResources.WorkoutCueSwitchSide,
            WorkoutVoiceLine.Three => AppResources.WorkoutCueThree,
            WorkoutVoiceLine.Two => AppResources.WorkoutCueTwo,
            WorkoutVoiceLine.One => AppResources.WorkoutCueOne,
            WorkoutVoiceLine.Finished => AppResources.WorkoutCueFinished,
            _ => WorkoutText.ExerciseName(WorkoutVoiceLine.ExerciseOf(line))
        };
    }

    /// <summary>
    /// Every line a session over this timeline can call for, so that all of them can be got ready
    /// before the first one is due.
    /// </summary>
    public static IReadOnlyList<string> LinesOf(WorkoutTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        var lines = new List<string>(WorkoutVoiceLine.Fixed);
        foreach (var segment in timeline.Segments)
        {
            if (string.IsNullOrEmpty(segment.ExerciseId)) continue;

            var line = WorkoutVoiceLine.Exercise(segment.ExerciseId);
            if (!lines.Contains(line)) lines.Add(line);
        }

        return lines;
    }

    /// <summary>The signal for a cue, or <see cref="WorkoutSignal.None"/>.</summary>
    public static WorkoutSignal Signal(WorkoutCue cue, WorkoutTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentNullException.ThrowIfNull(timeline);

        switch (cue.Kind)
        {
            case WorkoutCueKind.SegmentStarted:
                return SegmentOf(cue, timeline)?.Kind switch
                {
                    WorkoutSegmentKind.Work => WorkoutSignal.ExerciseStart,
                    WorkoutSegmentKind.Rest => WorkoutSignal.Rest,
                    _ => WorkoutSignal.None
                };

            case WorkoutCueKind.Countdown:
                // One signal at three seconds, not three: the voice does the counting.
                return cue.Count == 3 ? WorkoutSignal.EndingSoon : WorkoutSignal.None;

            case WorkoutCueKind.Finished:
                return WorkoutSignal.Finish;

            default:
                return WorkoutSignal.None;
        }
    }

    /// <summary>The line that names the exercise of a cue, when the cue has one.</summary>
    private static string? Named(WorkoutCue cue) =>
        string.IsNullOrEmpty(cue.ExerciseId) ? null : WorkoutVoiceLine.Exercise(cue.ExerciseId);

    /// <summary>
    /// The words said before the name of an exercise. The sentence in the resources ends with the
    /// name; the lead-in is that sentence without it, and the name follows as a line of its own.
    /// </summary>
    private static string LeadIn(string sentence) =>
        string.Format(CultureInfo.CurrentCulture, sentence, string.Empty).Trim();

    private static WorkoutSegment? SegmentOf(WorkoutCue cue, WorkoutTimeline timeline) =>
        cue.SegmentIndex >= 0 && cue.SegmentIndex < timeline.Segments.Count ? timeline.Segments[cue.SegmentIndex] : null;

    private static bool IsUnannouncedWork(WorkoutCue cue, WorkoutTimeline timeline)
    {
        if (SegmentOf(cue, timeline) is not { Kind: WorkoutSegmentKind.Work }) return false;

        return cue.SegmentIndex == 0 || timeline.Segments[cue.SegmentIndex - 1].Kind == WorkoutSegmentKind.Work;
    }
}
