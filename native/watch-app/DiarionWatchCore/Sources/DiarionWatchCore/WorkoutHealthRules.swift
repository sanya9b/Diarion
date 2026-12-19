import Foundation

/// What the person said about Health on the watch (spec 22, R16).
public enum HealthConsent: String, Sendable {
    /// Nobody has asked yet: the first start does.
    case notAsked = "NotAsked"
    case allowed = "Allowed"
    case declined = "Declined"
}

/// When the watch may touch HealthKit (spec 22, D13, AC10): never before the person said yes on the
/// app's own screen. Without that the app neither asks the system nor writes anything.
public enum WorkoutHealthRules {
    /// Whether the app's own screen about Health comes before this start. It comes once: an answer,
    /// either way, is kept, and the switch on the start screen changes it afterwards.
    public static func asksBeforeStart(consent: HealthConsent, healthAvailable: Bool) -> Bool {
        healthAvailable && consent == .notAsked
    }

    /// Whether a session runs as a workout of Health.
    public static func usesHealth(consent: HealthConsent, healthAvailable: Bool) -> Bool {
        healthAvailable && consent == .allowed
    }

    /// Whether an ended session is kept as a workout in Health. One in which no exercise was done to
    /// its end is thrown away: a few seconds of "workout" among the person's real ones is noise.
    public static func keepsWorkout(_ result: WorkoutSessionResult) -> Bool {
        result.exercisesDone > 0
    }
}

public extension WorkoutSessionState {
    /// True when a screen that shows whole seconds would draw the two readings alike: the same
    /// phase, the same stretch, the same second left. A screen that is dimmed, or not looked at,
    /// has no use for anything finer.
    func looksAlike(_ other: WorkoutSessionState) -> Bool {
        phase == other.phase
            && segmentIndex == other.segmentIndex
            && isSecondSide == other.isSecondSide
            && segmentRemainingSeconds.rounded(.up) == other.segmentRemainingSeconds.rounded(.up)
    }
}
