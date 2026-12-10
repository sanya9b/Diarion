import Foundation

/// The record of a session as the watch sends it to the phone (spec 22, R15), version 1: a small
/// JSON text. The phone reads it with `WatchSessionMessage.Read` of Diarion.Core; the two are held
/// to the same examples in `Diarion.Tests/Fixtures/watch-messages`, these tests writing them and
/// the phone's reading them.
///
/// A key may be added without a new version: the phone passes over keys it does not know. A key that
/// changes its meaning needs a new version.
public struct WatchSessionMessage: Codable, Equatable, Sendable {
    public static let kindOfSession = "workout-session"
    public static let currentVersion = 1

    public let kind: String
    public let version: Int
    /// The session's own id, given on the watch. The phone keeps one record for an id, so a record
    /// delivered twice adds nothing.
    public let id: String
    public let workoutId: String
    /// "Beginner", "Intermediate" or "Advanced".
    public let level: String
    /// Milliseconds since 1970.
    public let startedAt: Int64
    public let endedAt: Int64
    /// The calendar day the session started on by the clock on the wrist, as "2026-12-10": the day
    /// it shows under in the diary, wherever the phone is when the record arrives.
    public let localDate: String
    public let plannedSeconds: Int
    public let activeSeconds: Int
    public let exercisesPlanned: Int
    public let exercisesDone: Int
    /// "Completed", "EndedEarly" or "Aborted": the phone's names.
    public let outcome: String
    /// Beats a minute over the session. Left out when Health measured nothing.
    public let averageHeartRate: Int?
    /// Kilocalories of activity, to one decimal. Left out when Health measured nothing.
    public let activeCalories: Double?
    /// The run of the plan and the day of it the session did; both or neither.
    public let planRunId: String?
    public let planDayIndex: Int?
    /// The workout from the builder the session ran, and the name it had that day; both or neither.
    /// The name goes with the record, so that the diary still names the session after the workout
    /// is renamed or deleted.
    public let customWorkoutId: String?
    public let workoutName: String?

    public init(id: UUID, result: WorkoutSessionResult, averageHeartRate: Double?, activeCalories: Double?,
                planDay: PhonePlanDay? = nil, builtWorkout: PhoneBuiltWorkout? = nil,
                timeZone: TimeZone = .current) {
        self.kind = WatchSessionMessage.kindOfSession
        self.version = WatchSessionMessage.currentVersion
        self.id = id.uuidString
        self.workoutId = result.workoutId
        self.level = result.level.rawValue
        self.startedAt = WatchSessionMessage.milliseconds(result.startedAt)
        self.endedAt = WatchSessionMessage.milliseconds(result.endedAt)
        self.localDate = WatchSessionMessage.day(of: result.startedAt, in: timeZone)
        self.plannedSeconds = result.plannedSeconds
        self.activeSeconds = result.activeSeconds
        self.exercisesPlanned = result.exercisesPlanned
        self.exercisesDone = result.exercisesDone
        self.outcome = !result.completed ? "Aborted" : result.endedEarly ? "EndedEarly" : "Completed"
        self.averageHeartRate = WatchSessionMessage.measured(averageHeartRate).map { Int($0.rounded()) }
        self.activeCalories = WatchSessionMessage.measured(activeCalories).map { ($0 * 10).rounded() / 10 }

        // The phone's ids, written the way this message writes its own.
        let run = planDay.flatMap { UUID(uuidString: $0.runId) }
        self.planRunId = run?.uuidString
        self.planDayIndex = run == nil ? nil : planDay?.dayIndex
        let built = builtWorkout.flatMap { UUID(uuidString: $0.id) }
        self.customWorkoutId = built?.uuidString
        self.workoutName = built == nil ? nil : builtWorkout?.name
    }

    /// The message as text, its keys in order, so that the same record always gives the same text:
    /// the outbox tells by the text whether the phone already has what it holds.
    public func json() -> String? {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        guard let data = try? encoder.encode(self) else {
            return nil
        }

        return String(data: data, encoding: .utf8)
    }

    private static func milliseconds(_ date: Date) -> Int64 {
        Int64((date.timeIntervalSince1970 * 1000).rounded())
    }

    /// The day by the Gregorian calendar whatever calendar the watch shows, since the phone reads it so.
    static func day(of date: Date, in timeZone: TimeZone) -> String {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = timeZone
        let parts = calendar.dateComponents([.year, .month, .day], from: date)
        return padded(parts.year ?? 0, 4) + "-" + padded(parts.month ?? 0, 2) + "-" + padded(parts.day ?? 0, 2)
    }

    private static func padded(_ number: Int, _ width: Int) -> String {
        let digits = String(number)
        return String(repeating: "0", count: max(0, width - digits.count)) + digits
    }

    /// A measurement worth sending: a number above zero. Health gives nothing, not zero, when it
    /// measured nothing, and a number that is not one must not reach the rounding.
    private static func measured(_ value: Double?) -> Double? {
        guard let value = value, value.isFinite, value > 0, value < 100_000 else {
            return nil
        }

        return value
    }
}

extension WorkoutSessionState {
    /// True once the session is past its opening "get ready". Only then is there something for the
    /// diary to keep: a session closed before its first exercise leaves no record, on the phone
    /// (`WorkoutSessionViewModel`) and here.
    public var exerciseBegun: Bool {
        segmentIndex > 0 || segment?.kind == .work
    }
}
