import Foundation

/// Which workouts the watch may start, as the phone's access rule has it (spec 22, D14, R10). The
/// subscription lives on the phone; the watch is told the outcome in one of three words.
public enum WorkoutAccessRule: String, Sendable {
    /// Every workout: Plus, a trial, or a tier nobody asks about yet.
    case open = "Open"
    /// The trial workout only: Base, and the free months of a 1.0 user.
    case trialOnly = "TrialOnly"
    /// Nothing: the diary is read-only.
    case readOnly = "ReadOnly"

    /// What the rule says about starting one workout: the phone's `WorkoutAccess.Of`. A workout from
    /// the builder is never the trial one, so it opens with Plus, as the builder does on the phone.
    public func start(of workout: WorkoutDefinition) -> WorkoutStartAccess {
        switch self {
        case .open:
            return .allowed
        case .trialOnly:
            return workout.trial ? .allowed : .needsPlus
        case .readOnly:
            return .readOnly
        }
    }
}

/// What the guard says about starting one workout.
public enum WorkoutStartAccess: Equatable, Sendable {
    case allowed
    /// The workout is seen and not started: it opens with Plus, which is bought on the phone.
    case needsPlus
    /// A read-only diary starts nothing.
    case readOnly
}

/// A workout the person put together in the phone app's builder, as the phone tells it to the watch.
public struct PhoneBuiltWorkout: Codable, Equatable, Sendable {
    /// The workout's id in the phone's diary.
    public let id: String
    /// The id it goes by in a session and in its record: "custom-" and the id without its dashes.
    public let definitionId: String
    /// The name the person gave it.
    public let name: String
    /// Exercises of the catalogue, in the order they are done. One may appear twice.
    public let exercises: [String]
    public let workSeconds: Int
    /// Zero means the exercises follow each other without rests.
    public let restSeconds: Int

    /// The workout as the timeline builder takes it. Nil when this watch cannot do it as written:
    /// an exercise its catalogue does not have, no exercises, seconds that are none, no name, or
    /// an id a workout of the catalogue already goes by. A built workout is done as written or
    /// not at all: one with an exercise left out would be another workout under the same name.
    public func definition(in catalog: WorkoutCatalog) -> WorkoutDefinition? {
        guard UUID(uuidString: id) != nil,
              !definitionId.isEmpty,
              catalog.findWorkout(definitionId) == nil,
              !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              !exercises.isEmpty,
              workSeconds > 0,
              restSeconds >= 0 else {
            return nil
        }
        for exercise in exercises where catalog.findExercise(exercise) == nil {
            return nil
        }

        return WorkoutDefinition(id: definitionId, exercises: exercises, workSeconds: workSeconds, restSeconds: restSeconds)
    }
}

/// The next training day of the plan the person follows, as the phone tells it to the watch. The
/// plan goes by sessions and not by the calendar: a day that was missed stays the next one until it
/// is done, so the watch needs no more than the day to begin offering it on.
public struct PhonePlanDay: Codable, Equatable, Sendable {
    /// The run of the plan in the phone's diary.
    public let runId: String
    /// Which day of the plan, counted from zero across its weeks.
    public let dayIndex: Int
    /// The catalogue workout of that day.
    public let workoutId: String
    /// The calendar day it waits from, as "2026-12-11".
    public let dueFrom: String

    /// What the watch remembers the day by once it has done it.
    public var mark: String {
        runId.lowercased() + "#" + String(dayIndex)
    }

    /// True from the day the phone named on, by the clock on the wrist.
    public func isDue(on date: Date, in timeZone: TimeZone = .current) -> Bool {
        WatchSessionMessage.day(of: date, in: timeZone) >= dueFrom
    }

    /// False for a day this reader cannot go by: no run, no workout, or a date that is not one.
    var isSound: Bool {
        guard UUID(uuidString: runId) != nil, dayIndex >= 0, !workoutId.isEmpty else {
            return false
        }

        let parts = dueFrom.split(separator: "-", omittingEmptySubsequences: false)
        return parts.count == 3
            && PhonePlanDay.isDigits(parts[0], 4)
            && PhonePlanDay.isDigits(parts[1], 2)
            && PhonePlanDay.isDigits(parts[2], 2)
    }

    private static func isDigits(_ part: Substring, _ count: Int) -> Bool {
        part.count == count && part.unicodeScalars.allSatisfy { $0.value >= 48 && $0.value <= 57 }
    }
}

/// One element of a list, read so that an element this reader cannot take does not take the list
/// with it.
private struct Passable<Value: Decodable>: Decodable {
    let value: Value?

    init(from decoder: Decoder) throws {
        value = try? Value(from: decoder)
    }
}

/// What the phone tells the watch (spec 22, R15), version 1: a small JSON text, the latest one
/// standing for all before it. The phone writes it with `WatchStateMessage.Write` of Diarion.Core;
/// the two are held to the same examples in `Diarion.Tests/Fixtures/watch-messages`.
///
/// Every key but the first two may be missing, and a key this reader does not know is passed over:
/// the phone app and the watch app are updated a moment apart. A built workout or a day of the plan
/// that cannot be read is left out, and the rest of the state stands.
public struct PhoneState: Codable, Equatable, Sendable {
    public static let kindOfState = "phone-state"
    public static let currentVersion = 1

    public let kind: String
    public let version: Int
    public let level: String?
    public let language: String?
    public let access: String?
    /// The workouts from the phone app's builder, in the phone's order.
    public let customWorkouts: [PhoneBuiltWorkout]
    /// The next training day of the plan; nil when no plan is being followed.
    public let plan: PhonePlanDay?

    private enum CodingKeys: String, CodingKey {
        case kind, version, level, language, access, customWorkouts, plan
    }

    public init(kind: String, version: Int, level: String? = nil, language: String? = nil, access: String? = nil,
                customWorkouts: [PhoneBuiltWorkout] = [], plan: PhonePlanDay? = nil) {
        self.kind = kind
        self.version = version
        self.level = level
        self.language = language
        self.access = access
        self.customWorkouts = customWorkouts
        self.plan = plan
    }

    public init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        kind = try values.decode(String.self, forKey: .kind)
        version = try values.decode(Int.self, forKey: .version)
        level = try values.decodeIfPresent(String.self, forKey: .level)
        language = try values.decodeIfPresent(String.self, forKey: .language)
        access = try values.decodeIfPresent(String.self, forKey: .access)

        let listed: [Passable<PhoneBuiltWorkout>]? =
            try? values.decodeIfPresent([Passable<PhoneBuiltWorkout>].self, forKey: .customWorkouts)
        customWorkouts = (listed ?? []).compactMap { $0.value }

        let day: PhonePlanDay? = try? values.decodeIfPresent(PhonePlanDay.self, forKey: .plan)
        if let day = day, day.isSound {
            plan = day
        } else {
            plan = nil
        }
    }

    /// The state the text describes; nil for a text that is not one, or of a version not known here.
    public static func read(_ json: String) -> PhoneState? {
        guard let state = try? JSONDecoder().decode(PhoneState.self, from: Data(json.utf8)),
              state.kind == kindOfState, state.version == currentVersion else {
            return nil
        }

        return state
    }

    /// The level the person trains at on the phone; nil when the phone did not say one this reader knows.
    public var workoutLevel: WorkoutLevel? {
        level.flatMap { WorkoutLevel(rawValue: $0) }
    }

    /// The language of the phone app, "uk" or "en"; nil when the phone did not say, and the watch
    /// speaks its own then.
    public var appLanguage: String? {
        language == "uk" || language == "en" ? language : nil
    }

    /// Which workouts may start. A word this reader does not know locks nothing: a workout wrongly
    /// open costs less than a workout wrongly refused to someone who paid for it.
    public var accessRule: WorkoutAccessRule {
        access.flatMap { WorkoutAccessRule(rawValue: $0) } ?? .open
    }

    /// The level to train at on the watch once this state has arrived. The level is the phone's:
    /// when the phone says a level it had not said before, the watch takes it. A level chosen on
    /// the watch since then stays until the phone says another.
    public func levelToTrainAt(after previous: PhoneState?, onTheWatch current: WorkoutLevel) -> WorkoutLevel {
        guard let said = workoutLevel, said != previous?.workoutLevel else {
            return current
        }

        return said
    }

    /// The workouts from the builder that this watch can do as written, as the timeline builder
    /// takes them, in the phone's order. One named twice is offered once.
    public func builtDefinitions(in catalog: WorkoutCatalog) -> [WorkoutDefinition] {
        var offered: [WorkoutDefinition] = []
        for built in customWorkouts {
            if let definition = built.definition(in: catalog), !offered.contains(where: { $0.id == definition.id }) {
                offered.append(definition)
            }
        }

        return offered
    }

    /// The workout from the builder that goes by this id in a session; nil for a workout of the catalogue.
    public func builtWorkout(for definitionId: String) -> PhoneBuiltWorkout? {
        customWorkouts.first { $0.definitionId == definitionId }
    }

    /// The day of the plan that waits to be done now. Nil when no plan is followed, when the day
    /// has not come yet, and when this watch has done the day and the phone has not named another
    /// since: the record may still be on its way, and the same day must not be offered twice.
    public func planDayDue(on date: Date, in timeZone: TimeZone = .current, doneOnTheWatch done: String?) -> PhonePlanDay? {
        guard let day = plan, day.mark != done, day.isDue(on: date, in: timeZone) else {
            return nil
        }

        return day
    }

    /// The day of the plan that a session of this workout, begun now, does: the phone's own rule
    /// (`WorkoutsViewModel.PlanContextAsync`). The session is the plan's when a day of the plan
    /// waits to be done and the workout is that day's workout, whether it was begun from the plan's
    /// row or from the list.
    public func planDay(doneBy workoutId: String, on date: Date, in timeZone: TimeZone = .current,
                        doneOnTheWatch done: String?) -> PhonePlanDay? {
        guard let day = planDayDue(on: date, in: timeZone, doneOnTheWatch: done), day.workoutId == workoutId else {
            return nil
        }

        return day
    }

    /// What the watch still remembers as done once this state has arrived: the mark stands while
    /// the phone names the same day, and is forgotten when the phone names another or none.
    public func planDayStillDone(_ done: String?) -> String? {
        guard let done = done, plan?.mark == done else {
            return nil
        }

        return done
    }
}

public extension WorkoutSessionResult {
    /// Whether the session counts as a workout done, for the day of a plan: the phone's
    /// `WorkoutSessionRecord.Counts`. One broken off never does; any other does once at least half
    /// of its exercises were done to their end.
    var countsAsDone: Bool {
        completed && exercisesPlanned > 0 && exercisesDone * 2 >= exercisesPlanned
    }
}
