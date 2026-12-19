import Foundation

public enum WorkoutSessionPhase: String, Sendable {
    case notStarted = "NotStarted"
    case running = "Running"
    case paused = "Paused"
    /// The session reached its end, or the person chose to finish it.
    case finished = "Finished"
    /// The person broke the session off.
    case aborted = "Aborted"
}

/// What the taps and the sounds are told about (spec 22, D4, R3).
public enum WorkoutCueKind: String, Sendable {
    case segmentStarted = "SegmentStarted"
    /// A prepare or a rest has begun: name the exercise that follows.
    case nextExercise = "NextExercise"
    /// Half of an exercise of the circuit has passed.
    case halfway = "Halfway"
    /// An exercise held on each side has reached its change of side; given instead of "halfway".
    case switchSide = "SwitchSide"
    /// Three, two and one second before a segment ends.
    case countdown = "Countdown"
    case segmentEnded = "SegmentEnded"
    /// The whole session has run to its end.
    case finished = "Finished"
}

/// One thing to say, to sound or to tap, placed on the session's own clock.
public struct WorkoutCue: Equatable, Sendable {
    public let kind: WorkoutCueKind
    /// The segment the cue belongs to; one past the last segment for `.finished`.
    public let segmentIndex: Int
    public let exerciseId: String?
    /// 3, 2 or 1 for a countdown.
    public let count: Int?
    /// Seconds from the start of the session, pauses not counted.
    public let atSeconds: Int
}

/// Where a session stands right now: everything a screen or a watch face draws.
public struct WorkoutSessionState: Equatable, Sendable {
    public let phase: WorkoutSessionPhase
    /// -1 before the start.
    public let segmentIndex: Int
    public let segment: WorkoutSegment?
    public let segmentElapsedSeconds: Double
    public let segmentRemainingSeconds: Double
    /// Seconds on the session's clock: pauses do not count, a skipped stretch does.
    public let positionSeconds: Double
    public let remainingSeconds: Double
    /// True once an exercise held on each side has passed its change of side.
    public let isSecondSide: Bool
    /// The exercise of the next work segment after this one; nil when none is left.
    public let nextExerciseId: String?
    /// When the session ends if nothing is paused or skipped from now on; nil unless it is running.
    public let projectedEnd: Date?
}

/// What a session leaves behind when it ends, for the record of the day.
public struct WorkoutSessionResult: Equatable, Sendable {
    public let workoutId: String
    public let level: WorkoutLevel
    public let startedAt: Date
    public let endedAt: Date
    /// False when the person broke the session off.
    public let completed: Bool
    /// True when the person finished before the session had run to its end.
    public let endedEarly: Bool
    public let plannedSeconds: Int
    /// The time actually spent: pauses and skipped stretches are not in it.
    public let activeSeconds: Int
    /// Work segments done to their end.
    public let exercisesDone: Int
    public let exercisesPlanned: Int
}

/// Why a session could not be made.
public enum WorkoutSessionError: Error, Equatable {
    /// A session needs at least one segment.
    case emptyTimeline
}
