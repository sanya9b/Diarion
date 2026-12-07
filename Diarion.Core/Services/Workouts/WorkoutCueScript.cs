using System;
using System.Globalization;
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
/// What the voice says and which signal sounds for each cue of a session (spec 22, D4). One place,
/// pure and testable: the phone speaks through the device's voice, the watch will read the same
/// table, and both have to say the same thing. Whether the voice or the signals are switched on is
/// not decided here.
/// </summary>
public static class WorkoutCueScript
{
    /// <summary>The words for a cue in the app's language, or null where the voice stays silent.</summary>
    public static string? Phrase(WorkoutCue cue, WorkoutTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentNullException.ThrowIfNull(timeline);

        switch (cue.Kind)
        {
            case WorkoutCueKind.NextExercise:
                var leadIn = SegmentOf(cue, timeline)?.Kind == WorkoutSegmentKind.Prepare
                    ? AppResources.WorkoutCueGetReady
                    : AppResources.WorkoutCueRestNext;
                return string.Format(CultureInfo.CurrentCulture, leadIn, WorkoutText.ExerciseName(cue.ExerciseId));

            case WorkoutCueKind.SegmentStarted:
                // The warm-up and the stretch run without rests between their exercises, and so does
                // a built workout with a rest of zero: nothing has named the exercise before it starts.
                return IsUnannouncedWork(cue, timeline) ? WorkoutText.ExerciseName(cue.ExerciseId) : null;

            case WorkoutCueKind.Halfway:
                return AppResources.WorkoutCueHalfway;

            case WorkoutCueKind.SwitchSide:
                return AppResources.WorkoutCueSwitchSide;

            case WorkoutCueKind.Countdown:
                return cue.Count switch
                {
                    3 => AppResources.WorkoutCueThree,
                    2 => AppResources.WorkoutCueTwo,
                    1 => AppResources.WorkoutCueOne,
                    _ => null
                };

            case WorkoutCueKind.Finished:
                return AppResources.WorkoutCueFinished;

            default:
                return null;
        }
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

    private static WorkoutSegment? SegmentOf(WorkoutCue cue, WorkoutTimeline timeline) =>
        cue.SegmentIndex >= 0 && cue.SegmentIndex < timeline.Segments.Count ? timeline.Segments[cue.SegmentIndex] : null;

    private static bool IsUnannouncedWork(WorkoutCue cue, WorkoutTimeline timeline)
    {
        if (SegmentOf(cue, timeline) is not { Kind: WorkoutSegmentKind.Work }) return false;

        return cue.SegmentIndex == 0 || timeline.Segments[cue.SegmentIndex - 1].Kind == WorkoutSegmentKind.Work;
    }
}
