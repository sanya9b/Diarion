import Combine
import Foundation
import DiarionWatchCore

/// What the watch app keeps between its screens: the catalogue, the level the person trains at,
/// what they said about Health and the session being done. Used from the main thread only.
final class AppModel: ObservableObject {
    private static let levelKey = "workout.level"
    private static let healthKey = "workout.health"

    /// Nil when the catalogue could not be read. The build checks that the file is in the bundle.
    let library: WorkoutLibrary?

    /// The level of the next session. It starts where the phone app starts, at the first one, and is
    /// kept on the watch.
    @Published var level: WorkoutLevel = AppModel.keptLevel() {
        didSet {
            UserDefaults.standard.set(level.rawValue, forKey: AppModel.levelKey)
        }
    }

    /// What the person said about Health (spec 22, R16). Until they say yes on the app's own screen
    /// the system is not asked and nothing is written (AC10).
    @Published var health: HealthConsent = AppModel.keptHealth() {
        didSet {
            UserDefaults.standard.set(health.rawValue, forKey: AppModel.healthKey)
        }
    }

    /// The programs opened on top of the list, by id; empty on the list itself.
    @Published var path: [String] = []

    /// The session being done; nil while the person is choosing.
    @Published private(set) var session: SessionModel? = nil

    init() {
        library = try? WorkoutLibrary()
        // Records of sessions that the phone has not got yet go as soon as the line is open.
        PhoneLink.shared.open()
        #if targetEnvironment(simulator)
        openScreenAskedFor()
        #endif
    }

    private static func keptLevel() -> WorkoutLevel {
        UserDefaults.standard.string(forKey: levelKey).flatMap { WorkoutLevel(rawValue: $0) } ?? .beginner
    }

    private static func keptHealth() -> HealthConsent {
        UserDefaults.standard.string(forKey: healthKey).flatMap { HealthConsent(rawValue: $0) } ?? .notAsked
    }

    /// True when the app's own screen about Health has to come before a start.
    var asksAboutHealth: Bool {
        WorkoutHealthRules.asksBeforeStart(consent: health, healthAvailable: HealthSession.isAvailable)
    }

    /// The person said yes on the app's screen: the system's own sheet follows, and then `done`.
    func allowHealth(then done: @escaping () -> Void) {
        health = .allowed
        HealthSession.askForAccess(done)
    }

    func start(_ workout: WorkoutDefinition) {
        guard session == nil,
              let timeline = library?.timeline(of: workout, level: level),
              let started = try? SessionModel(
                  timeline: timeline,
                  withHealth: WorkoutHealthRules.usesHealth(consent: health, healthAvailable: HealthSession.isAvailable)) else {
            return
        }

        session = started
        started.start()
    }

    /// Leaves the session's screens for the list of programs.
    func close() {
        session = nil
        path = []
    }
}

#if targetEnvironment(simulator)
extension AppModel {
    /// For the screens CI shoots on a simulator (scripts/watch-screens.sh): there is no Mac on the
    /// team, and this is the only look at the watch's screens before a watch. `-screen <name>` at
    /// launch opens the first program at that point; `-skips <n>` moves a session that many
    /// stretches further. Never compiled for a watch.
    func openScreenAskedFor() {
        guard let screen = UserDefaults.standard.string(forKey: "screen"),
              let workout = library?.programs.first else {
            return
        }

        switch screen {
        case "start", "consent":
            path = [workout.id]
        case "session", "paused", "controls", "summary", "vitals", "vitals-summary":
            start(workout)
            // Past the "get ready", then as far as asked.
            for _ in 0...max(0, UserDefaults.standard.integer(forKey: "skips")) {
                session?.skip()
            }
            if screen.hasPrefix("vitals") {
                session?.showVitals(WorkoutVitals(heartRate: 128, averageHeartRate: 121, activeCalories: 54))
            }
            if screen == "paused" {
                session?.togglePause()
            }
            if screen.hasSuffix("summary") {
                session?.finish()
            }
        default:
            break
        }
    }
}
#endif
