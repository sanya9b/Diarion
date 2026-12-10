import XCTest
@testable import DiarionWatchCore

/// The record of a session as the watch sends it to the phone (spec 22, R15). The examples are
/// shared with the phone's tests (`Diarion.Tests/WatchSessionMessageTests.cs`), which read them:
/// what the watch writes here is what the phone is held to understand.
final class WatchSessionMessageTests: XCTestCase {
    private final class TestClock {
        var now = Date(timeIntervalSinceReferenceDate: 818_323_200)
    }

    private static let examples = Repository.root.appendingPathComponent("Diarion.Tests/Fixtures/watch-messages")

    /// Half past ten in the evening of 9 December 2026 by UTC: already the tenth in Kyiv.
    private let start = Date(timeIntervalSince1970: 1_796_855_400)

    private func zone(hours: Int) throws -> TimeZone {
        try XCTUnwrap(TimeZone(secondsFromGMT: hours * 3600))
    }

    /// Eight in the morning of 11 December 2026 by UTC.
    private let morning = Date(timeIntervalSince1970: 1_796_976_000)

    /// What the phone said, by the example with everything in it.
    private func phoneState() throws -> PhoneState {
        let file = WatchSessionMessageTests.examples.appendingPathComponent("state-v1-full.json")
        return try XCTUnwrap(PhoneState.read(try String(contentsOf: file, encoding: .utf8)))
    }

    private func example(_ file: String) throws -> Data {
        try Data(contentsOf: WatchSessionMessageTests.examples.appendingPathComponent(file))
    }

    private func measuredResult(completed: Bool = true) -> WorkoutSessionResult {
        WorkoutSessionResult(
            workoutId: "classic-circuit", level: .intermediate, startedAt: start,
            endedAt: start.addingTimeInterval(505), completed: completed, endedEarly: false,
            plannedSeconds: 470, activeSeconds: 455, exercisesDone: 11, exercisesPlanned: 12)
    }

    private func measuredMessage(heartRate: Double? = 120.6, calories: Double? = 54.26) throws -> WatchSessionMessage {
        WatchSessionMessage(
            id: try XCTUnwrap(UUID(uuidString: "6F1C2B9E-4D3A-4E7B-9C21-5A8D0E3F7B14")),
            result: measuredResult(), averageHeartRate: heartRate, activeCalories: calories,
            timeZone: try zone(hours: 2))
    }

    /// The text the watch writes says what the example says, key for key: nothing more, nothing less.
    private func assertWrites(_ message: WatchSessionMessage, theExample file: String,
                              line: UInt = #line) throws {
        let wanted = try example(file)
        XCTAssertEqual(message, try JSONDecoder().decode(WatchSessionMessage.self, from: wanted), line: line)

        let text = try XCTUnwrap(message.json(), line: line)
        let written = try JSONSerialization.jsonObject(with: Data(text.utf8)) as? NSDictionary
        XCTAssertNotNil(written, line: line)
        XCTAssertEqual(written, try JSONSerialization.jsonObject(with: wanted) as? NSDictionary, line: line)
    }

    func testTheRecordOfAMeasuredSessionIsTheSharedExample() throws {
        try assertWrites(try measuredMessage(), theExample: "session-v1.json")
    }

    func testTheRecordOfASessionWithoutHealthIsTheBareExample() throws {
        let result = WorkoutSessionResult(
            workoutId: "core", level: .beginner, startedAt: start,
            endedAt: start.addingTimeInterval(240), completed: true, endedEarly: true,
            plannedSeconds: 420, activeSeconds: 232, exercisesDone: 5, exercisesPlanned: 10)
        let message = WatchSessionMessage(
            id: try XCTUnwrap(UUID(uuidString: "0B7A51D2-93C4-4F0E-8A6D-2E19C7F4B350")),
            result: result, averageHeartRate: nil, activeCalories: nil, timeZone: try zone(hours: 0))

        try assertWrites(message, theExample: "session-v1-bare.json")

        let text = try XCTUnwrap(message.json())
        XCTAssertFalse(text.contains("averageHeartRate"), "a measurement that was not made is left out, not sent as nothing")
        XCTAssertFalse(text.contains("activeCalories"))
    }

    func testTheRecordOfADayOfThePlanIsThePlanExample() throws {
        let result = WorkoutSessionResult(
            workoutId: "core", level: .advanced, startedAt: morning,
            endedAt: morning.addingTimeInterval(420), completed: true, endedEarly: false,
            plannedSeconds: 420, activeSeconds: 418, exercisesDone: 10, exercisesPlanned: 10)
        let message = WatchSessionMessage(
            id: try XCTUnwrap(UUID(uuidString: "C2E8F0A4-6B1D-4E93-A5F7-1D3B5C7E9F02")),
            result: result, averageHeartRate: nil, activeCalories: nil,
            planDay: try phoneState().plan, timeZone: try zone(hours: 0))

        try assertWrites(message, theExample: "session-v1-plan.json")

        XCTAssertEqual(message.planDayIndex, 4)
        XCTAssertNil(message.customWorkoutId)
        XCTAssertNil(message.workoutName)
    }

    func testTheRecordOfAWorkoutFromTheBuilderIsTheCustomExample() throws {
        let catalog = try Repository.catalog()
        let built = try XCTUnwrap(try phoneState().customWorkouts.first)
        let definition = try XCTUnwrap(built.definition(in: catalog))
        let timeline = try WorkoutTimelineBuilder(catalog: catalog)
            .build(workout: definition, level: .advanced, options: WorkoutOptions())
        let result = WorkoutSessionResult(
            workoutId: timeline.workoutId, level: .advanced, startedAt: morning,
            endedAt: morning.addingTimeInterval(160), completed: true, endedEarly: false,
            plannedSeconds: timeline.totalSeconds, activeSeconds: 160,
            exercisesDone: 3, exercisesPlanned: timeline.exerciseCount)
        let message = WatchSessionMessage(
            id: try XCTUnwrap(UUID(uuidString: "9A4D6F18-3C5E-4B72-8D90-6E2F4A8C0B15")),
            result: result, averageHeartRate: nil, activeCalories: nil,
            builtWorkout: built, timeZone: try zone(hours: 0))

        try assertWrites(message, theExample: "session-v1-custom.json")

        XCTAssertEqual(message.workoutName, "Ранкове")
        XCTAssertNil(message.planRunId)
        XCTAssertNil(message.planDayIndex)
    }

    func testASessionOutsideThePlanAndTheBuilderNamesNeither() throws {
        let text = try XCTUnwrap(try measuredMessage().json())

        XCTAssertFalse(text.contains("planRunId"), "not sent as nothing, left out: \(text)")
        XCTAssertFalse(text.contains("planDayIndex"))
        XCTAssertFalse(text.contains("customWorkoutId"))
        XCTAssertFalse(text.contains("workoutName"))
    }

    func testAnIdThatIsNoneNamesNoPlanAndNoBuiltWorkout() throws {
        let day = PhonePlanDay(runId: "not-a-run", dayIndex: 2, workoutId: "core", dueFrom: "2026-12-11")
        let built = PhoneBuiltWorkout(
            id: "not-an-id", definitionId: "custom-x", name: "A", exercises: ["squat"], workSeconds: 30, restSeconds: 10)
        let message = WatchSessionMessage(
            id: UUID(), result: measuredResult(), averageHeartRate: nil, activeCalories: nil,
            planDay: day, builtWorkout: built, timeZone: try zone(hours: 0))

        XCTAssertNil(message.planRunId)
        XCTAssertNil(message.planDayIndex, "half a pair would say nothing to the phone")
        XCTAssertNil(message.customWorkoutId)
        XCTAssertNil(message.workoutName)
    }

    func testTheDayIsTheOneOnTheWrist() throws {
        func day(hours: Int) throws -> String {
            WatchSessionMessage(
                id: UUID(), result: measuredResult(), averageHeartRate: nil, activeCalories: nil,
                timeZone: try zone(hours: hours)).localDate
        }

        XCTAssertEqual(try day(hours: 0), "2026-12-09")
        XCTAssertEqual(try day(hours: 2), "2026-12-10")
        XCTAssertEqual(try day(hours: -5), "2026-12-09")
    }

    func testTheDayIsWrittenWithItsZeros() throws {
        // Noon of 5 March 2027 by UTC.
        let result = WorkoutSessionResult(
            workoutId: "core", level: .beginner, startedAt: Date(timeIntervalSince1970: 1_804_248_000),
            endedAt: Date(timeIntervalSince1970: 1_804_248_300), completed: true, endedEarly: false,
            plannedSeconds: 300, activeSeconds: 300, exercisesDone: 6, exercisesPlanned: 6)
        let message = WatchSessionMessage(
            id: UUID(), result: result, averageHeartRate: nil, activeCalories: nil, timeZone: try zone(hours: 0))

        XCTAssertEqual(message.localDate, "2027-03-05")
        XCTAssertEqual(message.startedAt, 1_804_248_000_000)
        XCTAssertEqual(message.endedAt, 1_804_248_300_000)
    }

    func testTheOutcomeHasThePhonesNames() throws {
        let brokenOff = WatchSessionMessage(
            id: UUID(), result: measuredResult(completed: false), averageHeartRate: nil, activeCalories: nil,
            timeZone: try zone(hours: 0))

        XCTAssertEqual(brokenOff.outcome, "Aborted")
        XCTAssertEqual(try measuredMessage().outcome, "Completed")
    }

    func testAMeasurementThatIsNoNumberIsLeftOut() throws {
        XCTAssertNil(try measuredMessage(heartRate: .nan).averageHeartRate)
        XCTAssertNil(try measuredMessage(heartRate: .infinity).averageHeartRate)
        XCTAssertNil(try measuredMessage(heartRate: 0).averageHeartRate)
        XCTAssertNil(try measuredMessage(calories: -1).activeCalories)
        XCTAssertNil(try measuredMessage(calories: .nan).activeCalories)
        XCTAssertEqual(try measuredMessage(heartRate: 97.4).averageHeartRate, 97)
        XCTAssertEqual(try measuredMessage(calories: 12.349).activeCalories, 12.3)
    }

    func testTheSameRecordAlwaysGivesTheSameText() throws {
        let first = try XCTUnwrap(try measuredMessage().json())
        let second = try XCTUnwrap(try measuredMessage().json())

        XCTAssertEqual(first, second)
        XCTAssertTrue(first.hasPrefix("{\"activeCalories\":"), "keys go in order: \(first)")
    }

    private func makeSession() throws -> WorkoutSessionEngine {
        let clock = TestClock()
        let catalog = try Repository.catalog()
        let workout = try XCTUnwrap(catalog.findWorkout("classic-circuit"))
        let timeline = try WorkoutTimelineBuilder(catalog: catalog)
            .build(workout: workout, level: .intermediate, options: WorkoutOptions())
        return try WorkoutSessionEngine(timeline: timeline, now: { clock.now })
    }

    func testNothingIsBegunBeforeTheFirstExercise() throws {
        let session = try makeSession()

        XCTAssertFalse(session.state().exerciseBegun, "not started")

        session.start()
        XCTAssertFalse(session.state().exerciseBegun, "the opening get-ready leaves nothing to keep")

        session.skipSegment()
        XCTAssertTrue(session.state().exerciseBegun, "the first exercise is on")

        session.skipSegment()
        XCTAssertTrue(session.state().exerciseBegun, "and a rest after it is still a session begun")
    }

    func testASessionEndedInItsGetReadyNeverBegan() throws {
        let session = try makeSession()
        session.start()

        session.finish()

        XCTAssertNotNil(session.result)
        XCTAssertFalse(session.state().exerciseBegun, "ended by hand before the first exercise: nothing for the diary")
    }
}
