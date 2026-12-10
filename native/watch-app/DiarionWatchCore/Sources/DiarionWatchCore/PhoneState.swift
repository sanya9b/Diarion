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

    /// What the rule says about starting one workout: the phone's `WorkoutAccess.Of`.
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

/// What the phone tells the watch (spec 22, R15), version 1: a small JSON text, the latest one
/// standing for all before it. The phone writes it with `WatchStateMessage.Write` of Diarion.Core;
/// the two are held to the same example in `Diarion.Tests/Fixtures/watch-messages`.
///
/// Every key but the first two may be missing, and a key this reader does not know is passed over:
/// the phone app and the watch app are updated a moment apart.
public struct PhoneState: Codable, Equatable, Sendable {
    public static let kindOfState = "phone-state"
    public static let currentVersion = 1

    public let kind: String
    public let version: Int
    public let level: String?
    public let language: String?
    public let access: String?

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
}
