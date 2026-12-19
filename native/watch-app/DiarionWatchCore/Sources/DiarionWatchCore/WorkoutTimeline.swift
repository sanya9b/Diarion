import Foundation

/// What a stretch of the session asks of the person.
public enum WorkoutSegmentKind: String, Decodable, Sendable {
    /// The "get ready" countdown before the first exercise.
    case prepare = "Prepare"
    case work = "Work"
    case rest = "Rest"
}

/// Which part of the session a segment belongs to (spec 22, D3).
public enum WorkoutSessionPart: String, Decodable, Sendable {
    case warmup = "Warmup"
    case circuit = "Circuit"
    case stretch = "Stretch"
}

/// What the person chooses before the start, beside the workout and the level. There is no length
/// to choose: a workout is its exercises once, and how long that takes follows from the level.
public struct WorkoutOptions: Equatable, Sendable {
    public var warmup: Bool
    public var stretch: Bool

    public init(warmup: Bool = false, stretch: Bool = false) {
        self.warmup = warmup
        self.stretch = stretch
    }
}

/// One stretch of a session, placed on the session's own clock.
public struct WorkoutSegment: Equatable, Sendable {
    public let index: Int
    public let kind: WorkoutSegmentKind
    public let part: WorkoutSessionPart
    /// The exercise being done (work), or the one that comes next (prepare, rest).
    public let exerciseId: String
    /// Seconds from the start of the session.
    public let startSeconds: Int
    public let durationSeconds: Int
    /// For an exercise held on each side: seconds into the segment at which the side changes.
    public let switchSideAtSeconds: Int?

    public var endSeconds: Int { startSeconds + durationSeconds }
}

/// A whole session laid out second by second (spec 22, R2): what the person sees before the start
/// and what the session engine walks along. It holds no clock and no state.
public struct WorkoutTimeline: Equatable, Sendable {
    public let workoutId: String
    public let level: WorkoutLevel
    public let segments: [WorkoutSegment]
    /// The real length of the session, which is what the person is shown before the start.
    public let totalSeconds: Int
    /// How many exercises the workout itself holds; the warm-up and the stretch are not counted.
    public let circuitExercises: Int
}
