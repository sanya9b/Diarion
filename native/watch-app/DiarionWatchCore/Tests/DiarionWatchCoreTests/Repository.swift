import Foundation
@testable import DiarionWatchCore

/// Where the tests find what the phone app's side owns: the catalogue file and the shared examples.
/// They are read from the repository as they lie, not copied, so there is one of each.
enum Repository {
    /// The root of the repository: this file lies six steps below it.
    static let root: URL = {
        var url = URL(fileURLWithPath: #filePath)
        for _ in 0..<6 {
            url.deleteLastPathComponent()
        }
        return url
    }()

    static let catalogFile = root.appendingPathComponent("Diarion.Core/Resources/Workouts/workout-catalog.json")
    static let timelineFixtures = root.appendingPathComponent("Diarion.Tests/Fixtures/workout-timelines")

    static func catalog() throws -> WorkoutCatalog {
        try WorkoutCatalog(data: Data(contentsOf: catalogFile))
    }
}
