import XCTest
@testable import DiarionWatchCore

/// The film of an exercise the phone draws (spec 22, D12), and what the screen of a stretch shows
/// at each moment of it. The example of a film is shared with the phone's tests
/// (`Diarion.Tests/WatchFilmTests.cs`), which hold the phone to writing exactly it.
final class PoseFilmTests: XCTestCase {
    /// What stands for the picture in the example: the first bytes of any JPEG, and a line end
    /// inside it.
    private let picture = Data([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10] + Array("JFIF".utf8) + [0x00] + Array("squat\nfilm".utf8))

    private func example() throws -> Data {
        try Data(contentsOf: Repository.root.appendingPathComponent("Diarion.Tests/Fixtures/watch-messages/film-v1.bin"))
    }

    private func film(_ line: String) -> PoseFilm? {
        PoseFilm(data: Data(line.utf8) + picture)
    }

    // MARK: - The film

    func testTheSharedExampleIsRead() throws {
        let film = try XCTUnwrap(PoseFilm(data: try example()))

        XCTAssertEqual(film.frames, 16)
        XCTAssertEqual(film.seconds, 2.0, accuracy: 0.0001)
        XCTAssertEqual(film.poster, 7)
        XCTAssertEqual(film.picture, picture, "a line end inside the picture is the picture's own")
        XCTAssertEqual(film.picture.startIndex, 0)
    }

    func testAFilmCutOutOfLargerBytesIsReadTheSame() throws {
        // Bytes that do not begin at nought: a picture taken out of a pack.
        let larger = Data([1, 2, 3]) + (try example())
        let film = try XCTUnwrap(PoseFilm(data: larger[3...]))

        XCTAssertEqual(film.frames, 16)
        XCTAssertEqual(film.picture, picture)
    }

    func testWhatIsNotAFilmIsNotRead() {
        XCTAssertNil(PoseFilm(data: Data()))
        XCTAssertNil(PoseFilm(data: Data([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00])), "a still picture of an earlier build")
        XCTAssertNil(PoseFilm(data: Data("DIARION-FILM 1 16 2000 7\n".utf8)), "a line and no picture")
        XCTAssertNil(PoseFilm(data: Data("DIARION-FILM 1 16 2000 7".utf8)), "the line has no end")
        XCTAssertNil(film("DIARION-FILM 2 16 2000 7\n"), "a version not known here")
        XCTAssertNil(film("DIARION-FILM 1 16 2000\n"), "a number short")
        XCTAssertNil(film("DIARION-FILM 1 16 2000 7 1\n"), "a number too many")
        XCTAssertNil(film("DIARION-FILM 1 0 2000 0\n"), "no frames")
        XCTAssertNil(film("DIARION-FILM 1 65 2000 7\n"), "more frames than a film has")
        XCTAssertNil(film("DIARION-FILM 1 16 99 7\n"), "too short to be a movement")
        XCTAssertNil(film("DIARION-FILM 1 16 60001 7\n"), "too long to be one")
        XCTAssertNil(film("DIARION-FILM 1 16 2000 16\n"), "the telling frame is past the last one")
        XCTAssertNil(film("DIARION-FILM 1 -16 2000 7\n"))
        XCTAssertNil(film("DIARION-FILM 1 16 2000 +7\n"))
        XCTAssertNil(film("DIARION-FILM 1 16  2000 7\n"), "two spaces")
        XCTAssertNil(film("DIARION-FILM 1 1e1 2000 7\n"))
    }

    func testTheSmallestAndTheLargestFilmAreRead() {
        XCTAssertEqual(film("DIARION-FILM 1 1 100 0\n")?.frames, 1)
        XCTAssertEqual(film("DIARION-FILM 1 64 60000 63\n")?.poster, 63)
    }

    // MARK: - Which frame is on

    func testTheFramesGoRoundInTheTimeTheMovementTakes() {
        // Eight frames in two seconds: a quarter of a second each.
        XCTAssertEqual(PoseFilm.frame(at: 0, of: 8, lasting: 2), 0)
        XCTAssertEqual(PoseFilm.frame(at: 0.24, of: 8, lasting: 2), 0)
        XCTAssertEqual(PoseFilm.frame(at: 0.26, of: 8, lasting: 2), 1)
        XCTAssertEqual(PoseFilm.frame(at: 1.99, of: 8, lasting: 2), 7)
        XCTAssertEqual(PoseFilm.frame(at: 2.01, of: 8, lasting: 2), 0, "after the last frame comes the first")
        XCTAssertEqual(PoseFilm.frame(at: 20.3, of: 8, lasting: 2), 1, "round and round for as long as the exercise lasts")
    }

    func testAFrameIsAlwaysOneTheFilmHas() {
        XCTAssertEqual(PoseFilm.frame(at: -1, of: 8, lasting: 2), 0)
        XCTAssertEqual(PoseFilm.frame(at: .nan, of: 8, lasting: 2), 0)
        XCTAssertEqual(PoseFilm.frame(at: .infinity, of: 8, lasting: 2), 0)
        XCTAssertEqual(PoseFilm.frame(at: 1, of: 1, lasting: 2), 0, "one frame is a still")
        XCTAssertEqual(PoseFilm.frame(at: 1, of: 8, lasting: 0), 0)
        for step in 0..<400 {
            let frame = PoseFilm.frame(at: Double(step) * 0.1, of: 24, lasting: 7)
            XCTAssertTrue((0..<24).contains(frame))
        }
    }

    func testBetweenTwoFramesTheFilmSaysHowFarItHasCome() {
        // Eight frames in two seconds: a quarter of a second each.
        XCTAssertEqual(PoseFilm.place(at: 0.25, of: 8, lasting: 2), PoseFilm.Place(frame: 1, next: 2, share: 0))
        XCTAssertEqual(PoseFilm.place(at: 0.375, of: 8, lasting: 2), PoseFilm.Place(frame: 1, next: 2, share: 0.5))

        let late = PoseFilm.place(at: 0.45, of: 8, lasting: 2)
        XCTAssertEqual(late.frame, 1)
        XCTAssertEqual(late.next, 2)
        XCTAssertEqual(late.share, 0.8, accuracy: 0.0001)
    }

    func testAFilmWithFramesEnoughOfItsOwnIsShownAsItIs() {
        // Sixty frames in two seconds: thirty a second, as often as the dial is drawn.
        XCTAssertEqual(PoseFilm.place(at: 0.05, of: 60, lasting: 2), PoseFilm.Place(frame: 1, next: 2, share: 0))
        // Forty-eight in two seconds are twenty-four a second: enough still.
        XCTAssertEqual(PoseFilm.place(at: 0.06, of: 48, lasting: 2).share, 0)
        // Forty-seven are not: the frame that comes shows through.
        XCTAssertGreaterThan(PoseFilm.place(at: 0.06, of: 47, lasting: 2).share, 0)
    }

    // MARK: - What a dimmed dial shows

    func testADimmedDialShowsAQuickMovementAsItsTwoEnds() {
        // A jumping jack: thirty-four frames in a little over a second, the telling moment at frame eight.
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 0, of: 34, lasting: 1.13, poster: 8), 8)
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 1, of: 34, lasting: 1.13, poster: 8), 25, "half a turn from it")
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 2, of: 34, lasting: 1.13, poster: 8), 8)
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 3, of: 34, lasting: 1.13, poster: 8), 25)
    }

    func testADimmedDialShowsASlowMovementAPoseASecond() {
        // Circles with the arms: sixty-four frames in seven seconds.
        let shown = (0..<8).map { PoseFilm.quietFrame(inSecond: $0, of: 64, lasting: 7, poster: 0) }
        XCTAssertEqual(shown, [0, 9, 18, 27, 36, 45, 54, 0])
        // From the telling moment on, and round past the last frame.
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 1, of: 64, lasting: 7, poster: 60), 5)
    }

    func testADimmedDialAlwaysShowsAFrameTheFilmHas() {
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 5, of: 1, lasting: 2, poster: 0), 0, "one frame is a still")
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 5, of: 8, lasting: 0, poster: 3), 3)
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 5, of: 8, lasting: .nan, poster: 3), 3)
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 0, of: 8, lasting: 2, poster: 99), 7,
                       "a telling moment past the end is the last frame")
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: -1, of: 8, lasting: 2, poster: 0), 4,
                       "a second before the start is still a second")
        XCTAssertEqual(PoseFilm.quietFrame(inSecond: 1, of: 8, lasting: 1e300, poster: 0), 1,
                       "a film said to last for ever has a pose for each frame, no more")
        for second in -10..<200 {
            for frames in [2, 12, 34, 64] {
                let frame = PoseFilm.quietFrame(inSecond: second, of: frames, lasting: 3.4, poster: frames - 1)
                XCTAssertTrue((0..<frames).contains(frame))
            }
        }
    }

    func testAfterTheLastFrameTheFirstComesThroughIt() {
        XCTAssertEqual(PoseFilm.place(at: 1.875, of: 8, lasting: 2), PoseFilm.Place(frame: 7, next: 0, share: 0.5))
        XCTAssertEqual(PoseFilm.place(at: 20.375, of: 8, lasting: 2), PoseFilm.Place(frame: 1, next: 2, share: 0.5),
                       "round and round for as long as the exercise lasts")
    }

    func testThePlaceOfAFilmIsAlwaysOneItHas() {
        let still = PoseFilm.Place(frame: 0, next: 0, share: 0)
        XCTAssertEqual(PoseFilm.place(at: 0, of: 8, lasting: 2), still)
        XCTAssertEqual(PoseFilm.place(at: -1, of: 8, lasting: 2), still)
        XCTAssertEqual(PoseFilm.place(at: .nan, of: 8, lasting: 2), still)
        XCTAssertEqual(PoseFilm.place(at: .infinity, of: 8, lasting: 2), still)
        XCTAssertEqual(PoseFilm.place(at: 1, of: 1, lasting: 2), still, "one frame is a still")
        XCTAssertEqual(PoseFilm.place(at: 1, of: 8, lasting: 0), still)
        for step in 0..<400 {
            let place = PoseFilm.place(at: Double(step) * 0.033, of: 64, lasting: 7)
            XCTAssertTrue((0..<64).contains(place.frame))
            XCTAssertTrue((0..<64).contains(place.next))
            XCTAssertTrue((0...1).contains(place.share))
            XCTAssertEqual(place.frame, PoseFilm.frame(at: Double(step) * 0.033, of: 64, lasting: 7),
                           "the frame that is on is the one the film had before")
        }
    }

    func testAFilmAnswersForItself() throws {
        let film = try XCTUnwrap(PoseFilm(data: try example()))

        XCTAssertEqual(film.frame(at: 1.0), 8, "half way through two seconds of sixteen frames")
    }

    // MARK: - What a stretch shows

    func testTheExerciseStandsInTheDialFromTheFirstSecond() {
        // Thirty seconds of an exercise.
        XCTAssertEqual(StretchFace.at(elapsed: 0, remaining: 30, of: 30), .film(at: 0), "the film begins with the stretch")
        XCTAssertEqual(StretchFace.at(elapsed: 2.9, remaining: 27.1, of: 30), .film(at: 2.9))
        XCTAssertEqual(StretchFace.at(elapsed: 15, remaining: 15, of: 30), .film(at: 15))
        XCTAssertEqual(StretchFace.at(elapsed: 26.5, remaining: 3.5, of: 30), .film(at: 26.5), "the digits still read four")
    }

    func testTheLastThreeSecondsAreCountedWithoutTheExercise() {
        XCTAssertEqual(StretchFace.at(elapsed: 27, remaining: 3, of: 30), .finalCount(3), "the count begins when the digits read three")
        XCTAssertEqual(StretchFace.at(elapsed: 27.9, remaining: 2.1, of: 30), .finalCount(3))
        XCTAssertEqual(StretchFace.at(elapsed: 28, remaining: 2, of: 30), .finalCount(2))
        XCTAssertEqual(StretchFace.at(elapsed: 28.5, remaining: 1.5, of: 30), .finalCount(2))
        XCTAssertEqual(StretchFace.at(elapsed: 29, remaining: 1, of: 30), .finalCount(1))
        XCTAssertEqual(StretchFace.at(elapsed: 29.95, remaining: 0.05, of: 30), .finalCount(1))
        XCTAssertEqual(StretchFace.at(elapsed: 30, remaining: 0, of: 30), .finalCount(1), "the stretch ends on one, never on nought")
    }

    func testARestIsCountedTheSameWay() {
        // Ten seconds of rest: seven of the exercise that comes, then three, two, one.
        XCTAssertEqual(StretchFace.at(elapsed: 2, remaining: 8, of: 10), .film(at: 2))
        XCTAssertEqual(StretchFace.at(elapsed: 6.9, remaining: 3.1, of: 10), .film(at: 6.9))
        XCTAssertEqual(StretchFace.at(elapsed: 7, remaining: 3, of: 10), .finalCount(3))
    }

    func testFiveSecondsAreTheShortestStretchThatIsCounted() {
        // The engine counts "three, two, one" from five seconds up, and the dial with it.
        XCTAssertEqual(StretchFace.at(elapsed: 1, remaining: 4, of: 5), .film(at: 1))
        XCTAssertEqual(StretchFace.at(elapsed: 2, remaining: 3, of: 5), .finalCount(3))

        for tenth in 0...40 {
            let elapsed = Double(tenth) / 10
            XCTAssertEqual(StretchFace.at(elapsed: elapsed, remaining: 4 - elapsed, of: 4), .film(at: elapsed),
                           "four seconds have no count, and no sounds either")
        }
    }

    func testTheDialCountsExactlyWhereTheEngineDoes() throws {
        let catalog = try Repository.catalog()
        let workout = try XCTUnwrap(catalog.findWorkout("classic-circuit"))
        let timeline = try WorkoutTimelineBuilder(catalog: catalog).build(workout: workout, level: .intermediate, options: WorkoutOptions())
        let engine = try WorkoutSessionEngine(timeline: timeline)

        for segment in timeline.segments {
            let counted = engine.cues.contains { $0.kind == .countdown && $0.segmentIndex == segment.index }
            let face = StretchFace.at(elapsed: Double(segment.durationSeconds) - 3, remaining: 3, of: segment.durationSeconds)

            XCTAssertEqual(face == .finalCount(3), counted, "segment \(segment.index)")
        }
    }

    func testAClockThatRanAHairOverStillShowsOne() {
        XCTAssertEqual(StretchFace.at(elapsed: 30.02, remaining: -0.02, of: 30), .finalCount(1))
    }

    func testNumbersThatAreNotTimesShowTheExerciseAtItsBeginning() {
        XCTAssertEqual(StretchFace.at(elapsed: .nan, remaining: 10, of: 30), .film(at: 0))
        XCTAssertEqual(StretchFace.at(elapsed: 10, remaining: .infinity, of: 30), .film(at: 0))
    }
}
