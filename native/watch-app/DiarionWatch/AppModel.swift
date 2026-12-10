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

    /// The session being done; nil while the person is choosing.
    @Published private(set) var session: SessionModel? = nil

    init() {
        library = try? WorkoutLibrary()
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
    }
}
