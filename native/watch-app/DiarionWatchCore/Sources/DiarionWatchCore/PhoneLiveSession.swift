import Foundation

/// Where a session that the phone leads stands, as the phone says it (spec 22, R17; the owner's
/// word, 2026-12-19: a workout started on the phone is seen on the watch, and its double can be
/// opened there). The phone is the one that counts: the watch stands where it is told to and runs
/// on from there by its own clock until the next word. The Swift twin of `WatchLiveSession` in
/// Diarion.Core; the two are held to the same examples in `Diarion.Tests/Fixtures/watch-messages`,
/// the phone's tests writing them and these reading them.
///
/// The whole session comes with every word, stretch by stretch, so the watch builds nothing of its
/// own: a workout the watch app has never heard of is followed all the same.
public struct PhoneLiveSession: Equatable, Sendable {
    public static let kindOfLive = "live-session"
    public static let currentVersion = 1

    /// Under this key the text lies in what WatchConnectivity carries from the phone: beside the
    /// state in the application context, and alone in a message sent at once.
    public static let contextKey = "live"

    /// Under this key the watch names the session it measures and will write to Health itself.
    public static let followingKey = "following"

    /// A tap on the wrist: the word of the command, with the session it is meant for.
    public static let commandKey = "command"
    public static let commandSessionKey = "session"

    /// A word this old about a session that stands paused is about a session long gone: the phone
    /// app was closed in the middle of it.
    public static let staleAfter: TimeInterval = 4 * 3600

    /// No session is longer than this; a word that says otherwise is not one of the phone's.
    private static let longestSeconds = 6 * 3600

    /// How a led session ended.
    public struct Ending: Equatable, Sendable {
        public let at: Date
        public let completed: Bool
        public let endedEarly: Bool
        public let activeSeconds: Int
        public let exercisesDone: Int
        public let exercisesPlanned: Int
        /// True when the session is a workout worth keeping in Health: the phone's own rule.
        public let keeps: Bool
    }

    /// The id the session's record has in the phone's diary.
    public let id: UUID
    /// Rises with every word about the session: an older word that arrives late is passed over.
    public let sequence: Int
    /// The workout's name as the phone shows it.
    public let name: String
    public let timeline: WorkoutTimeline
    public let startedAt: Date
    /// When `position` was read on the phone.
    public let at: Date
    /// Seconds on the session's own clock: pauses do not count, a skipped stretch does.
    public let position: TimeInterval
    public let paused: Bool
    /// Nil while the session goes on.
    public let ended: Ending?

    /// The session the text describes; nil when the text is not such a word or says something a
    /// session cannot be.
    public static func read(_ json: String) -> PhoneLiveSession? {
        guard let data = json.data(using: .utf8),
              let wire = try? JSONDecoder().decode(Wire.self, from: data),
              wire.kind == kindOfLive, wire.version == currentVersion,
              let id = UUID(uuidString: wire.id),
              let level = WorkoutLevel(rawValue: wire.level),
              !wire.workoutId.isEmpty, !wire.segments.isEmpty,
              wire.seq >= 0, wire.position.isFinite, wire.position >= 0,
              wire.startedAt >= 0, wire.at >= 0 else {
            return nil
        }

        var segments: [WorkoutSegment] = []
        var clock = 0
        for (index, said) in wire.segments.enumerated() {
            guard let kind = WorkoutSegmentKind(rawValue: said.kind),
                  let part = WorkoutSessionPart(rawValue: said.part),
                  !said.exercise.isEmpty, said.seconds > 0, said.seconds <= longestSeconds else {
                return nil
            }

            if let switchAt = said.switchAt, switchAt <= 0 || switchAt >= said.seconds {
                return nil
            }

            segments.append(WorkoutSegment(
                index: index, kind: kind, part: part, exerciseId: said.exercise,
                startSeconds: clock, durationSeconds: said.seconds, switchSideAtSeconds: said.switchAt))
            clock += said.seconds
        }

        guard clock <= longestSeconds else {
            return nil
        }

        var ending: Ending? = nil
        if let said = wire.ended {
            guard said.at >= 0, said.activeSeconds >= 0, said.exercisesDone >= 0,
                  said.exercisesPlanned >= said.exercisesDone else {
                return nil
            }

            ending = Ending(
                at: date(said.at), completed: said.completed, endedEarly: said.endedEarly,
                activeSeconds: said.activeSeconds, exercisesDone: said.exercisesDone,
                exercisesPlanned: said.exercisesPlanned, keeps: said.keeps)
        }

        let work = segments.filter { $0.kind == .work && $0.part == .circuit }.count
        return PhoneLiveSession(
            id: id, sequence: wire.seq, name: wire.name,
            timeline: WorkoutTimeline(
                workoutId: wire.workoutId, level: level, segments: segments, totalSeconds: clock,
                circuitExercises: wire.circuitExercises ?? work),
            startedAt: date(wire.startedAt), at: date(wire.at), position: wire.position,
            paused: wire.paused, ended: ending)
    }

    /// Where the session stands at `now`: where the phone said, and, when it runs, as far on as
    /// the time since the phone said so. Never past the end, and never back for a clock that
    /// disagrees with the phone's.
    public func position(at now: Date) -> TimeInterval {
        let total = TimeInterval(timeline.totalSeconds)
        guard !paused, ended == nil else {
            return min(position, total)
        }

        return min(position + max(now.timeIntervalSince(at), 0), total)
    }

    /// True when at `now` there is a session to begin following: one that has not ended, has not
    /// run out by its own length, and, when paused, was not left paused long ago.
    public func isGoingOn(at now: Date) -> Bool {
        guard ended == nil else {
            return false
        }

        if paused {
            return now.timeIntervalSince(at) < PhoneLiveSession.staleAfter
        }

        return position(at: now) < TimeInterval(timeline.totalSeconds)
    }

    /// What the session left behind, by the phone's own count; nil while it goes on.
    public var result: WorkoutSessionResult? {
        guard let ended = ended else {
            return nil
        }

        return WorkoutSessionResult(
            workoutId: timeline.workoutId, level: timeline.level, startedAt: startedAt, endedAt: ended.at,
            completed: ended.completed, endedEarly: ended.endedEarly, plannedSeconds: timeline.totalSeconds,
            activeSeconds: ended.activeSeconds, exercisesDone: ended.exercisesDone,
            exercisesPlanned: ended.exercisesPlanned)
    }

    private static func date(_ milliseconds: Int64) -> Date {
        Date(timeIntervalSince1970: Double(milliseconds) / 1000)
    }

    /// The text as the phone writes it.
    private struct Wire: Decodable {
        struct Segment: Decodable {
            let kind: String
            let part: String
            let exercise: String
            let seconds: Int
            let switchAt: Int?
        }

        struct Ended: Decodable {
            let at: Int64
            let completed: Bool
            let endedEarly: Bool
            let activeSeconds: Int
            let exercisesDone: Int
            let exercisesPlanned: Int
            let keeps: Bool
        }

        let kind: String
        let version: Int
        let id: String
        let seq: Int
        let name: String
        let workoutId: String
        let level: String
        let startedAt: Int64
        let at: Int64
        let position: Double
        let paused: Bool
        let circuitExercises: Int?
        let segments: [Segment]
        let ended: Ended?
    }
}

/// What the watch measured of a session the phone led, as it tells the phone when the session is
/// over (spec 22, R17), version 1. The phone reads it with `WatchVitalsMessage.Read` of
/// Diarion.Core; one example is shared, these tests writing it and the phone's reading it.
public struct WatchVitalsMessage: Codable, Equatable, Sendable {
    public static let kindOfVitals = "session-vitals"
    public static let currentVersion = 1

    public let kind: String
    public let version: Int
    /// The session's id, the phone's own.
    public let id: String
    /// Beats a minute over the session, to one decimal. Left out when nothing was measured.
    public let averageHeartRate: Double?
    /// Kilocalories of activity, to one decimal. Left out when nothing was measured.
    public let activeCalories: Double?
    /// True when the watch's Health holds the workout: the phone then writes none of its own.
    public let saved: Bool

    public init(id: UUID, averageHeartRate: Double?, activeCalories: Double?, saved: Bool) {
        self.kind = WatchVitalsMessage.kindOfVitals
        self.version = WatchVitalsMessage.currentVersion
        self.id = id.uuidString
        self.averageHeartRate = WatchVitalsMessage.measured(averageHeartRate)
        self.activeCalories = WatchVitalsMessage.measured(activeCalories)
        self.saved = saved
    }

    /// The message as text, its keys in order, so that the same word always gives the same text:
    /// the outbox tells by the text whether the phone already has what it holds.
    public func json() -> String? {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        guard let data = try? encoder.encode(self) else {
            return nil
        }

        return String(data: data, encoding: .utf8)
    }

    /// A measurement worth sending, to one decimal: a number above zero. Health gives nothing, not
    /// zero, when it measured nothing.
    private static func measured(_ value: Double?) -> Double? {
        guard let value = value, value.isFinite, value > 0, value < 100_000 else {
            return nil
        }

        return (value * 10).rounded() / 10
    }
}
