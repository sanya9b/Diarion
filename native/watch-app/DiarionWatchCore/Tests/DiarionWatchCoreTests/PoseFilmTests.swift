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

    func testAFilmAnswersForItself() throws {
        let film = try XCTUnwrap(PoseFilm(data: try example()))

        XCTAssertEqual(film.frame(at: 1.0), 8, "half way through two seconds of sixteen frames")
    }

    // MARK: - What a stretch shows

    func testTheCountdownStandsForThreeSecondsAtEachEnd() {
        // Thirty seconds of an exercise.
        XCTAssertEqual(StretchFace.at(elapsed: 0, remaining: 30), .countdown)
        XCTAssertEqual(StretchFace.at(elapsed: 2.9, remaining: 27.1), .countdown, "the digits 30, 29, 28")
        XCTAssertEqual(StretchFace.at(elapsed: 3, remaining: 27), .film(at: 0), "the film begins at its beginning")
        XCTAssertEqual(StretchFace.at(elapsed: 15, remaining: 15), .film(at: 12))
        XCTAssertEqual(StretchFace.at(elapsed: 26.5, remaining: 3.5), .film(at: 23.5))
        XCTAssertEqual(StretchFace.at(elapsed: 27, remaining: 3), .countdown, "the digits 3, 2, 1")
        XCTAssertEqual(StretchFace.at(elapsed: 30, remaining: 0), .countdown)
    }

    func testAShortStretchIsCountdownAllTheWay() {
        // Seven seconds leave one second between the countdowns: not worth the change of picture.
        for tenth in 0...70 {
            let elapsed = Double(tenth) / 10
            XCTAssertEqual(StretchFace.at(elapsed: elapsed, remaining: 7 - elapsed), .countdown)
        }
    }

    func testEightSecondsAreTheShortestStretchWithAFilm() {
        XCTAssertEqual(StretchFace.at(elapsed: 3, remaining: 5), .film(at: 0))
        XCTAssertEqual(StretchFace.at(elapsed: 4.5, remaining: 3.5), .film(at: 1.5))
        XCTAssertEqual(StretchFace.at(elapsed: 5, remaining: 3), .countdown)
    }

    func testARestOfTenSecondsShowsFourOfWhatComes() {
        XCTAssertEqual(StretchFace.at(elapsed: 2, remaining: 8), .countdown)
        XCTAssertEqual(StretchFace.at(elapsed: 5, remaining: 5), .film(at: 2))
        XCTAssertEqual(StretchFace.at(elapsed: 7, remaining: 3), .countdown)
    }

    func testAClockThatIsAHairShortStillShowsTheFilm() {
        // Eight seconds counted by a clock come out as 7.99 as often as 8.
        XCTAssertEqual(StretchFace.at(elapsed: 3.5, remaining: 4.49), .film(at: 0.5))
    }

    func testNumbersThatAreNotTimesAreACountdown() {
        XCTAssertEqual(StretchFace.at(elapsed: .nan, remaining: 10), .countdown)
        XCTAssertEqual(StretchFace.at(elapsed: 10, remaining: .infinity), .countdown)
    }
}
