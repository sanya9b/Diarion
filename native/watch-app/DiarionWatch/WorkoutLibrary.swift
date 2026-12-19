import Foundation
import DiarionWatchCore

/// The workouts the watch can run: the phone app's catalogue, read from the watch app's own bundle,
/// so that nothing is needed from the phone to start one.
struct WorkoutLibrary {
    let catalog: WorkoutCatalog

    /// The ready programs, in the order of the phone app's screen.
    let programs: [WorkoutDefinition]

    private let builder: WorkoutTimelineBuilder

    init() throws {
        guard let file = Bundle.main.url(forResource: "workout-catalog", withExtension: "json") else {
            throw WorkoutCatalogError.unreadable("workout-catalog.json is not in the bundle")
        }

        let catalog = try WorkoutCatalog(data: Data(contentsOf: file))
        self.catalog = catalog
        self.programs = catalog.programs
        self.builder = WorkoutTimelineBuilder(catalog: catalog)
    }

    /// The session a workout makes at a level; nil for a workout the rules refuse.
    func timeline(of workout: WorkoutDefinition, level: WorkoutLevel) -> WorkoutTimeline? {
        try? builder.build(workout: workout, level: level, options: WorkoutOptions())
    }
}
