import XCTest
@testable import DiarionWatchCore

/// A session the phone leads, as the phone tells the watch of it, and what the watch measured of
/// it, as the watch tells the phone (spec 22, R17). The examples are shared with the phone's tests
/// (`Diarion.Tests/WatchLiveMessageTests.cs`): the phone writes the two it sends and reads the one
/// it gets; here it is the other way round.
final class PhoneLiveSessionTests: XCTestCase {
    private final class TestClock {
        var now = Date(timeIntervalSinceReferenceDate: 818_323_200)
    }

    private static let examples = Repository.root.appendingPathComponent("Diarion.Tests/Fixtures/watch-messages")

    private func text(_ file: String) throws -> String {
        try String(contentsOf: PhoneLiveSessionTests.examples.appendingPathComponent(file), encoding: .utf8)
    }

    private func live() throws -> PhoneLiveSession {
        try XCTUnwrap(PhoneLiveSession.read(try text("live-v1.json")))
    }

    /// The example with one thing in it said otherwise.
    private func changed(_ old: String, to new: String, line: UInt = #line) throws -> String {
        let example = try text("live-v1.json")
        XCTAssertTrue(example.contains(old), "the example no longer says " + old, line: line)
        return example.replacingOccurrences(of: old, with: new)
    }

    // MARK: Reading the phone's word

    func testTheSharedExampleIsReadAsThePhoneWroteIt() throws {
        let live = try self.live()

        XCTAssertEqual(live.id, UUID(uuidString: "0B6D3F52-8C1E-4A97-B5D4-2E9F7A1C6D30"))
        XCTAssertEqual(live.sequence, 3)
        XCTAssertEqual(live.name, "Класичне коло")
        XCTAssertEqual(live.startedAt, Date(timeIntervalSince1970: 1_797_751_800))
        XCTAssertEqual(live.at, Date(timeIntervalSince1970: 1_797_751_817.5))
        XCTAssertEqual(live.position, 17.5)
        XCTAssertFalse(live.paused)
        XCTAssertNil(live.ended)
        XCTAssertNil(live.result)
    }

    func testTheWholeSessionComesWithTheWord_StretchByStretch() throws {
        let timeline = try live().timeline

        XCTAssertEqual(timeline.workoutId, "classic-circuit")
        XCTAssertEqual(timeline.level, .beginner)
        XCTAssertEqual(timeline.totalSeconds, 100)
        XCTAssertEqual(timeline.circuitExercises, 2)
        XCTAssertEqual(timeline.segments.map { $0.index }, [0, 1, 2, 3, 4])
        XCTAssertEqual(timeline.segments.map { $0.kind }, [.prepare, .work, .rest, .work, .work])
        XCTAssertEqual(timeline.segments.map { $0.part }, [.circuit, .circuit, .circuit, .circuit, .stretch])
        XCTAssertEqual(timeline.segments.map { $0.exerciseId }, ["jumping-jacks", "jumping-jacks", "squat", "squat", "plank"])
        XCTAssertEqual(timeline.segments.map { $0.startSeconds }, [0, 10, 30, 50, 70])
        XCTAssertEqual(timeline.segments.map { $0.durationSeconds }, [10, 20, 20, 20, 30])
        XCTAssertEqual(timeline.segments.map { $0.switchSideAtSeconds }, [nil, nil, nil, nil, 15])
    }

    func testAnEngineWalksTheSessionTheWordDescribes() throws {
        let live = try self.live()
        let clock = TestClock()
        let engine = try WorkoutSessionEngine(timeline: live.timeline, now: { clock.now })

        // Heard two and a half seconds after the phone said it.
        engine.follow(position: live.position(at: live.at.addingTimeInterval(2.5)), paused: live.paused)

        let state = engine.state()
        XCTAssertEqual(state.phase, .running)
        XCTAssertEqual(state.positionSeconds, 20)
        XCTAssertEqual(state.segment?.exerciseId, "jumping-jacks")
        XCTAssertEqual(state.segment?.kind, .work)
        XCTAssertEqual(state.segmentRemainingSeconds, 10)
        XCTAssertEqual(state.nextExerciseId, "squat")
    }

    func testTheNumberOfExercisesIsCountedWhenThePhoneDoesNotSayIt() throws {
        let live = try XCTUnwrap(PhoneLiveSession.read(try changed("\"circuitExercises\": 2,", to: "")))

        XCTAssertEqual(live.timeline.circuitExercises, 2, "the two exercises of the workout; the stretch is not one")
    }

    // MARK: Where the session stands

    func testARunningSessionStandsAsFarOnAsTheWordIsOld() throws {
        let live = try self.live()

        XCTAssertEqual(live.position(at: live.at), 17.5)
        XCTAssertEqual(live.position(at: live.at.addingTimeInterval(2.5)), 20)
        XCTAssertEqual(live.position(at: live.at.addingTimeInterval(-30)), 17.5, "a watch whose clock is behind the phone's")
        XCTAssertEqual(live.position(at: live.at.addingTimeInterval(3600)), 100, "never past the end")
    }

    func testARunningSessionGoesOnUntilItHasRunOut() throws {
        let live = try self.live()

        XCTAssertTrue(live.isGoingOn(at: live.at))
        XCTAssertTrue(live.isGoingOn(at: live.at.addingTimeInterval(82)))
        XCTAssertFalse(live.isGoingOn(at: live.at.addingTimeInterval(82.5)))
        XCTAssertFalse(live.isGoingOn(at: live.at.addingTimeInterval(86_400)))
    }

    func testAPausedSessionStandsWhereItWasPaused_AndIsGivenUpAfterHours() throws {
        let live = try XCTUnwrap(PhoneLiveSession.read(try changed("\"paused\": false", to: "\"paused\": true")))

        XCTAssertTrue(live.paused)
        XCTAssertEqual(live.position(at: live.at.addingTimeInterval(900)), 17.5)
        XCTAssertTrue(live.isGoingOn(at: live.at.addingTimeInterval(900)))
        XCTAssertFalse(live.isGoingOn(at: live.at.addingTimeInterval(PhoneLiveSession.staleAfter)),
                       "the phone app was closed in the middle of it")
    }

    // MARK: The end

    func testTheWordOfTheEndCarriesThePhonesOwnCount() throws {
        let live = try XCTUnwrap(PhoneLiveSession.read(try text("live-v1-ended.json")))

        XCTAssertEqual(live.sequence, 9)
        XCTAssertEqual(live.ended?.keeps, true)
        XCTAssertFalse(live.isGoingOn(at: live.at))
        XCTAssertEqual(live.position(at: live.at.addingTimeInterval(60)), 80, "an ended session stands where it ended")
        XCTAssertEqual(live.result, WorkoutSessionResult(
            workoutId: "classic-circuit", level: .beginner,
            startedAt: Date(timeIntervalSince1970: 1_797_751_800), endedAt: Date(timeIntervalSince1970: 1_797_751_895),
            completed: true, endedEarly: true, plannedSeconds: 100, activeSeconds: 62,
            exercisesDone: 2, exercisesPlanned: 3))
    }

    // MARK: What is not such a word

    func testAnotherKindOfMessageIsNotASession() throws {
        XCTAssertNil(PhoneLiveSession.read(try text("state-v1-full.json")))
        XCTAssertNil(PhoneLiveSession.read(try text("vitals-v1.json")))
        XCTAssertNil(PhoneLiveSession.read("not json at all"))
        XCTAssertNil(PhoneLiveSession.read(""))
    }

    func testAWordOfALaterVersionIsLeftAlone() throws {
        XCTAssertNil(PhoneLiveSession.read(try changed("\"version\": 1", to: "\"version\": 2")))
    }

    func testAWordThatSaysWhatASessionCannotBeIsRefused() throws {
        XCTAssertNil(PhoneLiveSession.read(try changed("0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30", to: "nobody")))
        XCTAssertNil(PhoneLiveSession.read(try changed("\"level\": \"Beginner\"", to: "\"level\": \"Heroic\"")))
        XCTAssertNil(PhoneLiveSession.read(try changed("\"position\": 17.5", to: "\"position\": -1")))
        XCTAssertNil(PhoneLiveSession.read(try changed("\"kind\": \"Rest\"", to: "\"kind\": \"Nap\"")))
        XCTAssertNil(PhoneLiveSession.read(try changed("\"part\": \"Stretch\"", to: "\"part\": \"Encore\"")))
        XCTAssertNil(PhoneLiveSession.read(try changed("\"seconds\": 10 }", to: "\"seconds\": 0 }")))
        XCTAssertNil(PhoneLiveSession.read(try changed("\"switchAt\": 15", to: "\"switchAt\": 30")),
                     "a change of side at the very end of the exercise is none")
        XCTAssertNil(PhoneLiveSession.read(try changed("\"exercise\": \"plank\"", to: "\"exercise\": \"\"")))
    }

    func testAWordWithNoStretchesIsRefused() throws {
        let example = try text("live-v1.json")
        let from = try XCTUnwrap(example.range(of: "\"segments\": ["))
        let to = try XCTUnwrap(example.range(of: "]", range: from.upperBound..<example.endIndex))

        XCTAssertNil(PhoneLiveSession.read(example.replacingCharacters(in: from.upperBound..<to.lowerBound, with: "")))
    }

    func testAnEndThatCountsMoreDoneThanPlannedIsRefused() throws {
        let example = try text("live-v1-ended.json")
        XCTAssertTrue(example.contains("\"exercisesDone\": 2"))

        XCTAssertNil(PhoneLiveSession.read(example.replacingOccurrences(of: "\"exercisesDone\": 2", with: "\"exercisesDone\": 4")))
    }

    // MARK: What the watch measured, told to the phone

    private func assertWrites(_ message: WatchVitalsMessage, theExample file: String, line: UInt = #line) throws {
        let wanted = Data(try text(file).utf8)
        XCTAssertEqual(message, try JSONDecoder().decode(WatchVitalsMessage.self, from: wanted), line: line)

        let written = try JSONSerialization.jsonObject(with: Data(try XCTUnwrap(message.json(), line: line).utf8)) as? NSDictionary
        XCTAssertNotNil(written, line: line)
        XCTAssertEqual(written, try JSONSerialization.jsonObject(with: wanted) as? NSDictionary, line: line)
    }

    func testWhatWasMeasuredIsWrittenAsTheSharedExample() throws {
        let message = WatchVitalsMessage(
            id: try XCTUnwrap(UUID(uuidString: "0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30")),
            averageHeartRate: 118.43, activeCalories: 47.58, saved: true)

        try assertWrites(message, theExample: "vitals-v1.json")
    }

    func testAMeasurementThatWasNotMadeIsLeftOut() throws {
        let message = WatchVitalsMessage(
            id: try XCTUnwrap(UUID(uuidString: "0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30")),
            averageHeartRate: nil, activeCalories: 0, saved: false)

        let written = try XCTUnwrap(message.json())

        XCTAssertNil(message.averageHeartRate)
        XCTAssertNil(message.activeCalories, "Health gives nothing, not zero, when it measured nothing")
        XCTAssertFalse(written.contains("averageHeartRate"))
        XCTAssertFalse(written.contains("activeCalories"))
        XCTAssertTrue(written.contains("\"saved\":false"), "the phone is to write the workout itself")
        XCTAssertTrue(written.contains("\"id\":\"0B6D3F52-8C1E-4A97-B5D4-2E9F7A1C6D30\""))
    }

    func testTheSameMeasurementsAlwaysGiveTheSameText() throws {
        let id = try XCTUnwrap(UUID(uuidString: "0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30"))
        let first = WatchVitalsMessage(id: id, averageHeartRate: 118.43, activeCalories: 47.58, saved: true)
        let second = WatchVitalsMessage(id: id, averageHeartRate: 118.44, activeCalories: 47.62, saved: true)

        XCTAssertEqual(first.json(), second.json(), "the outbox tells by the text whether the phone has it already")
    }
}
