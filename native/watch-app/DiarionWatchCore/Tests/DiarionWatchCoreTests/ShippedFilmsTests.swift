import XCTest
@testable import DiarionWatchCore

/// The films that ship inside the watch app (`DiarionWatch/Films/exercise-films.bin`; spec 22,
/// D12), read from the repository as they lie, with the very code the watch reads them with. The
/// phone's tests (`Diarion.Tests/WatchShippedFilmsTests.cs`) hold the same file to the whole
/// catalogue, and say how it is drawn anew.
final class ShippedFilmsTests: XCTestCase {
    private static let file = Repository.root.appendingPathComponent("native/watch-app/DiarionWatch/Films/exercise-films.bin")

    func testEveryExerciseASessionShowsHasAFilm() throws {
        let pack = try XCTUnwrap(PosePack(data: try Data(contentsOf: Self.file)), "the file is not a pack")
        let catalog = try Repository.catalog()

        // What a session can name: the exercises of the workouts, of the warm-up and of the
        // stretch, and those a level puts in their place.
        let named = catalog.workouts.flatMap { $0.exercises } + catalog.warmupExercises + catalog.stretchExercises
        let swapped = named
            .compactMap { catalog.findExercise($0) }
            .flatMap { exercise in [exercise.easier, exercise.harder].compactMap { $0 } }
        let shown = Set(named + swapped).sorted()
        XCTAssertFalse(shown.isEmpty)

        for id in shown {
            let data = try XCTUnwrap(pack.picture(of: id), "no film of \(id)")
            let film = try XCTUnwrap(PoseFilm(data: data), "\(id) is not a film")
            XCTAssertEqual(Array(film.picture.prefix(2)), [0xFF, 0xD8], "the picture of \(id) is not a JPEG")
        }
    }
}
