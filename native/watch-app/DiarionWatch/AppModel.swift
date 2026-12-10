import Combine
import Foundation
import DiarionWatchCore

/// What the watch app keeps between its screens: the catalogue, the level the person trains at,
/// what they said about Health and the session being done. Used from the main thread only.
final class AppModel: ObservableObject {
    private static let levelKey = "workout.level"
    private static let healthKey = "workout.health"
    private static let phoneKey = "phone.state"

    /// Nil when the catalogue could not be read. The build checks that the file is in the bundle.
    let library: WorkoutLibrary?

    /// What the phone last said (spec 22, R15): the level, the app's language and which workouts may
    /// be started. Kept, so that the watch knows it with the phone away; nil until the phone has spoken.
    @Published private(set) var phone: PhoneState? = AppModel.keptPhoneState()

    /// The level of the next session. It starts where the phone app starts, at the first one, follows
    /// the phone when the level is changed there, and is kept on the watch.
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
        WatchText.language = phone?.appLanguage
        // Records of sessions that the phone has not got yet go as soon as the line is open, and
        // what the phone has to say comes in.
        PhoneLink.shared.onState = { [weak self] state in
            self?.take(state)
        }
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

    private static func keptPhoneState() -> PhoneState? {
        UserDefaults.standard.string(forKey: phoneKey).flatMap { PhoneState.read($0) }
    }

    /// Which workouts may be started: the phone's rule (spec 22, D14). A watch the phone has not
    /// spoken to yet locks nothing.
    var access: WorkoutAccessRule {
        phone?.accessRule ?? .open
    }

    /// The phone has spoken: the watch follows it in the level and the language, and keeps what was
    /// said for the time the phone is away.
    func take(_ state: PhoneState) {
        guard state != phone else {
            return
        }

        level = state.levelToTrainAt(after: phone, onTheWatch: level)
        WatchText.language = state.appLanguage
        phone = state
        if let data = try? JSONEncoder().encode(state), let json = String(data: data, encoding: .utf8) {
            UserDefaults.standard.set(json, forKey: AppModel.phoneKey)
        }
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
              access.start(of: workout) == .allowed,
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
    /// launch opens a program at that point, the first one or the one `-program <n>` counts to;
    /// `-skips <n>` moves a session that many stretches further; `-phoneAccess <word>` and
    /// `-phoneLanguage <code>` stand for what a phone would have said, for this run only. Never
    /// compiled for a watch.
    func openScreenAskedFor() {
        var said: [String] = []
        if let access = UserDefaults.standard.string(forKey: "phoneAccess") {
            said.append("\"access\":\"" + access + "\"")
        }
        if let language = UserDefaults.standard.string(forKey: "phoneLanguage") {
            said.append("\"language\":\"" + language + "\"")
        }
        if !said.isEmpty,
           let state = PhoneState.read("{\"kind\":\"phone-state\",\"version\":1," + said.joined(separator: ",") + "}") {
            // Not kept: the next launch of the simulator shoots another screen.
            WatchText.language = state.appLanguage
            phone = state
        }

        guard let screen = UserDefaults.standard.string(forKey: "screen"),
              let programs = library?.programs, !programs.isEmpty else {
            return
        }

        let workout = programs[min(max(0, UserDefaults.standard.integer(forKey: "program")), programs.count - 1)]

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
