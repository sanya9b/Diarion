import Combine
import Foundation
import DiarionWatchCore

/// What the watch app keeps between its screens: the catalogue, the level the person trains at and
/// the session being done. Used from the main thread only.
final class AppModel: ObservableObject {
    private static let levelKey = "workout.level"

    /// Nil when the catalogue could not be read. The build checks that the file is in the bundle.
    let library: WorkoutLibrary?

    /// The level of the next session. It starts where the phone app starts, at the first one, and is
    /// kept on the watch.
    @Published var level: WorkoutLevel = AppModel.keptLevel() {
        didSet {
            UserDefaults.standard.set(level.rawValue, forKey: AppModel.levelKey)
        }
    }

    /// The programs opened on top of the list, by id; empty on the list itself.
    @Published var path: [String] = []

    /// The session being done; nil while the person is choosing.
    @Published private(set) var session: SessionModel? = nil

    init() {
        library = try? WorkoutLibrary()
        #if targetEnvironment(simulator)
        openScreenAskedFor()
        #endif
    }

    private static func keptLevel() -> WorkoutLevel {
        UserDefaults.standard.string(forKey: levelKey).flatMap { WorkoutLevel(rawValue: $0) } ?? .beginner
    }

    func start(_ workout: WorkoutDefinition) {
        guard session == nil,
              let timeline = library?.timeline(of: workout, level: level),
              let started = try? SessionModel(timeline: timeline) else {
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
        case "start":
            path = [workout.id]
        case "session", "paused", "controls", "summary":
            start(workout)
            // Past the "get ready", then as far as asked.
            for _ in 0...max(0, UserDefaults.standard.integer(forKey: "skips")) {
                session?.skip()
            }
            if screen == "paused" {
                session?.togglePause()
            }
            if screen == "summary" {
                session?.finish()
            }
        default:
            break
        }
    }
}
#endif
