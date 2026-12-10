import XCTest
@testable import DiarionWatchCore

/// The Swift builder against the examples the C# builder is held to (spec 22, R2):
/// Diarion.Tests/Fixtures/workout-timelines, read from the repository as they lie, with the very
/// catalogue file the phone app embeds. A rule changed on one side only fails here or in xUnit.
final class WorkoutTimelineFixtureTests: XCTestCase {
    private struct SegmentFixture: Decodable, Equatable {
        let kind: WorkoutSegmentKind
        let part: WorkoutSessionPart
        let exercise: String
        let start: Int
        let duration: Int
        let switchSideAt: Int?
    }

    private struct OptionsFixture: Decodable {
        let warmup: Bool
        let stretch: Bool
    }

    private struct TimelineFixture: Decodable {
        let name: String
        let workout: String?
        let custom: WorkoutDefinition?
        let level: WorkoutLevel
        let options: OptionsFixture
        let totalSeconds: Int
        let circuitExercises: Int
        let segments: [SegmentFixture]
    }

    /// The root of the repository: this file lies six steps below it.
    private static let repository: URL = {
        var url = URL(fileURLWithPath: #filePath)
        for _ in 0..<6 {
            url.deleteLastPathComponent()
        }
        return url
    }()

    private static let catalogFile = repository.appendingPathComponent("Diarion.Core/Resources/Workouts/workout-catalog.json")
    private static let fixtures = repository.appendingPathComponent("Diarion.Tests/Fixtures/workout-timelines")

    private func loadCatalog() throws -> WorkoutCatalog {
        try WorkoutCatalog(data: Data(contentsOf: Self.catalogFile))
    }

    func testEveryReferenceTimelineIsBuiltTheSame() throws {
        let catalog = try loadCatalog()
        let builder = WorkoutTimelineBuilder(catalog: catalog)
        let files = try FileManager.default
            .contentsOfDirectory(at: Self.fixtures, includingPropertiesForKeys: nil)
            .filter { $0.pathExtension == "json" }
            .sorted { $0.lastPathComponent < $1.lastPathComponent }

        XCTAssertGreaterThanOrEqual(files.count, 17, "the shared examples are not where they were")

        for file in files {
            let fixture = try JSONDecoder().decode(TimelineFixture.self, from: Data(contentsOf: file))
            let workout: WorkoutDefinition
            if let custom = fixture.custom {
                workout = custom
            } else {
                workout = try XCTUnwrap(catalog.findWorkout(fixture.workout ?? ""), "\(fixture.name): the catalogue has no such workout")
            }

            let timeline = try builder.build(
                workout: workout,
                level: fixture.level,
                options: WorkoutOptions(warmup: fixture.options.warmup, stretch: fixture.options.stretch))

            XCTAssertEqual(timeline.totalSeconds, fixture.totalSeconds, fixture.name)
            XCTAssertEqual(timeline.circuitExercises, fixture.circuitExercises, fixture.name)

            let built = timeline.segments.map {
                SegmentFixture(kind: $0.kind, part: $0.part, exercise: $0.exerciseId, start: $0.startSeconds,
                               duration: $0.durationSeconds, switchSideAt: $0.switchSideAtSeconds)
            }
            XCTAssertEqual(built, fixture.segments, fixture.name)

            // The segments are numbered in order and leave no gap on the clock.
            for (position, segment) in timeline.segments.enumerated() {
                XCTAssertEqual(segment.index, position, fixture.name)
            }
            XCTAssertEqual(timeline.segments.last?.endSeconds, timeline.totalSeconds, fixture.name)
        }
    }

    func testTheCatalogueOfThePhoneAppIsRead() throws {
        let catalog = try loadCatalog()

        XCTAssertFalse(catalog.workouts.isEmpty)
        XCTAssertFalse(catalog.featured.isEmpty)
        XCTAssertEqual(catalog.workouts.filter(\.trial).count, 1, "one workout is the trial one")
        for level in WorkoutLevel.allCases {
            XCTAssertGreaterThan(catalog.timing(for: level).workSeconds, 0)
        }
        for id in catalog.featured {
            XCTAssertNotNil(catalog.findWorkout(id), "featured '\(id)' is not among the workouts")
        }
    }

    func testAWorkoutWithoutExercisesIsRefused() throws {
        let builder = WorkoutTimelineBuilder(catalog: try loadCatalog())
        let empty = WorkoutDefinition(id: "empty", exercises: [])

        XCTAssertThrowsError(try builder.build(workout: empty, level: .beginner, options: WorkoutOptions())) { error in
            XCTAssertEqual(error as? WorkoutTimelineError, .noExercises(workout: "empty"))
        }
    }

    func testAnExerciseTheCatalogueDoesNotHaveIsRefused() throws {
        let builder = WorkoutTimelineBuilder(catalog: try loadCatalog())
        let strange = WorkoutDefinition(id: "strange", exercises: ["plank", "no-such-exercise"])

        XCTAssertThrowsError(try builder.build(workout: strange, level: .beginner, options: WorkoutOptions())) { error in
            XCTAssertEqual(error as? WorkoutTimelineError, .unknownExercise(workout: "strange", exercise: "no-such-exercise"))
        }
    }

    func testOwnDurationsWithoutWorkTimeAreRefused() throws {
        let builder = WorkoutTimelineBuilder(catalog: try loadCatalog())
        let idle = WorkoutDefinition(id: "idle", exercises: ["plank"], workSeconds: 0, restSeconds: 10)

        XCTAssertThrowsError(try builder.build(workout: idle, level: .beginner, options: WorkoutOptions())) { error in
            XCTAssertEqual(error as? WorkoutTimelineError, .badDurations(workout: "idle"))
        }
    }

    func testACatalogueOfAnotherSchemaIsRefused() throws {
        let data = try Data(contentsOf: Self.catalogFile)
        var object = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
        object["schemaVersion"] = 2
        let newer = try JSONSerialization.data(withJSONObject: object)

        XCTAssertThrowsError(try WorkoutCatalog(data: newer)) { error in
            XCTAssertEqual(error as? WorkoutCatalogError, .schema(2))
        }
    }

    func testWhatIsNotACatalogueIsRefused() {
        XCTAssertThrowsError(try WorkoutCatalog(data: Data("{}".utf8))) { error in
            guard case .unreadable = error as? WorkoutCatalogError else {
                return XCTFail("expected 'unreadable', got \(error)")
            }
        }
    }
}
