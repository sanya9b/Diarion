import Foundation

/// The signals of a session, beside the voice (spec 22, D4). On the watch each is a tap on the wrist.
public enum WorkoutSignal: String, Sendable {
    /// No signal. Not called "none": that name reads as an absent optional.
    case silent = "None"
    /// An exercise begins.
    case exerciseStart = "ExerciseStart"
    /// Three seconds are left of the exercise, the rest or the "get ready".
    case endingSoon = "EndingSoon"
    /// A rest begins.
    case rest = "Rest"
    /// The session has run to its end.
    case finish = "Finish"
}

/// The sounds of the last seconds of a stretch on the watch (the owner's word, 2026-12-10): a short
/// one at three, at two and at one, and a long one as the stretch ends.
public enum WorkoutBeep: Sendable {
    case short
    case long
}

/// Which signal goes with each cue of a session (spec 22, D4): the Swift twin of the signal table of
/// `WorkoutCueScript` in Diarion.Core, so that the watch taps where the phone sounds. The recorded
/// voice lines are not here: the watch has no voice. The beeps of the last seconds are the watch's
/// own and have no twin on the phone, where the voice counts.
public enum WorkoutCueScript {
    /// The sound that goes with a cue, if any: short at each of "three, two, one", long at the end
    /// of the stretch they counted. A stretch too short to be counted ends without a sound, and so
    /// does one that was skipped: the engine hands out none of its cues.
    public static func beep(for cue: WorkoutCue, in timeline: WorkoutTimeline) -> WorkoutBeep? {
        switch cue.kind {
        case .countdown:
            guard let count = cue.count, (1...3).contains(count), segment(of: cue, in: timeline) != nil else {
                return nil
            }
            return .short

        case .segmentEnded:
            guard let ended = segment(of: cue, in: timeline),
                  ended.durationSeconds >= WorkoutSessionEngine.countdownMinimumSeconds else {
                return nil
            }
            return .long

        case .segmentStarted, .nextExercise, .halfway, .switchSide, .finished:
            return nil
        }
    }

    public static func signal(for cue: WorkoutCue, in timeline: WorkoutTimeline) -> WorkoutSignal {
        switch cue.kind {
        case .segmentStarted:
            guard let started = segment(of: cue, in: timeline) else { return .silent }

            switch started.kind {
            case .work: return .exerciseStart
            case .rest: return .rest
            case .prepare: return .silent
            }

        case .countdown:
            // One signal at three seconds, not three: the count itself is on the screen.
            return cue.count == 3 ? .endingSoon : .silent

        case .finished:
            return .finish

        case .nextExercise, .halfway, .switchSide, .segmentEnded:
            return .silent
        }
    }

    private static func segment(of cue: WorkoutCue, in timeline: WorkoutTimeline) -> WorkoutSegment? {
        timeline.segments.indices.contains(cue.segmentIndex) ? timeline.segments[cue.segmentIndex] : nil
    }
}
