import XCTest
@testable import DiarionWatchCore

/// What the phone tells the watch (spec 22, R15). The example is shared with the phone's tests
/// (`Diarion.Tests/WatchStateTests.cs`), which hold the phone to writing exactly it.
final class PhoneStateTests: XCTestCase {
    private func example() throws -> String {
        let file = Repository.root.appendingPathComponent("Diarion.Tests/Fixtures/watch-messages/state-v1.json")
        return try String(contentsOf: file, encoding: .utf8)
    }

    /// The example with everything in it: two workouts from the builder and a day of the plan.
    private func fullExample() throws -> String {
        let file = Repository.root.appendingPathComponent("Diarion.Tests/Fixtures/watch-messages/state-v1-full.json")
        return try String(contentsOf: file, encoding: .utf8)
    }

    /// The day the full example's plan waits from is 11 December 2026. This is 23:00 of the tenth
    /// by UTC, which is one in the morning of the eleventh in Kyiv.
    private let lateOnTheTenth = Date(timeIntervalSince1970: 1_796_943_600)

    /// Eight in the morning of 11 December 2026 by UTC.
    private let morningOfTheEleventh = Date(timeIntervalSince1970: 1_796_976_000)

    private func zone(hours: Int) throws -> TimeZone {
        try XCTUnwrap(TimeZone(secondsFromGMT: hours * 3600))
    }

    private func state(_ json: String) throws -> PhoneState {
        try XCTUnwrap(PhoneState.read(json), "not read: \(json)")
    }

    private func said(level: String? = nil, access: String? = nil, language: String? = nil) -> PhoneState {
        PhoneState(kind: PhoneState.kindOfState, version: PhoneState.currentVersion,
                   level: level, language: language, access: access)
    }

    func testTheSharedExampleIsRead() throws {
        let read = try state(try example())

        XCTAssertEqual(read.workoutLevel, .intermediate)
        XCTAssertEqual(read.appLanguage, "uk")
        XCTAssertEqual(read.accessRule, .trialOnly)
    }

    func testATextThatIsNoStateIsNotRead() {
        XCTAssertNil(PhoneState.read(""))
        XCTAssertNil(PhoneState.read("[]"))
        XCTAssertNil(PhoneState.read("{\"kind\":\"workout-session\",\"version\":1}"), "another kind of message")
        XCTAssertNil(PhoneState.read("{\"kind\":\"phone-state\",\"version\":2}"), "a version not known here")
        XCTAssertNil(PhoneState.read("{\"kind\":\"phone-state\"}"), "no version")
    }

    func testKeysMayBeMissingAndUnknownOnesArePassedOver() throws {
        let bare = try state("{\"kind\":\"phone-state\",\"version\":1}")
        XCTAssertNil(bare.workoutLevel)
        XCTAssertNil(bare.appLanguage)
        XCTAssertEqual(bare.accessRule, .open, "a phone that says nothing about access locks nothing")

        let newer = try state("{\"kind\":\"phone-state\",\"version\":1,\"level\":\"Advanced\",\"plan\":{\"day\":3}}")
        XCTAssertEqual(newer.workoutLevel, .advanced)
    }

    func testWordsNotKnownHereChangeNothing() throws {
        let odd = try state("{\"kind\":\"phone-state\",\"version\":1,\"level\":\"Expert\",\"language\":\"de\",\"access\":\"Gold\"}")

        XCTAssertNil(odd.workoutLevel)
        XCTAssertNil(odd.appLanguage, "the watch speaks its own language then")
        XCTAssertEqual(odd.accessRule, .open)
    }

    func testTheRuleSaysWhichWorkoutMayStart() {
        let trial = WorkoutDefinition(id: "classic-circuit", exercises: ["jumping-jacks"], trial: true)
        let other = WorkoutDefinition(id: "core", exercises: ["plank"])

        XCTAssertEqual(WorkoutAccessRule.open.start(of: trial), .allowed)
        XCTAssertEqual(WorkoutAccessRule.open.start(of: other), .allowed)
        XCTAssertEqual(WorkoutAccessRule.trialOnly.start(of: trial), .allowed)
        XCTAssertEqual(WorkoutAccessRule.trialOnly.start(of: other), .needsPlus)
        XCTAssertEqual(WorkoutAccessRule.readOnly.start(of: trial), .readOnly, "a read-only diary starts nothing")
        XCTAssertEqual(WorkoutAccessRule.readOnly.start(of: other), .readOnly)
    }

    func testTheCataloguesTrialWorkoutIsTheOneBaseStarts() throws {
        let catalog = try Repository.catalog()
        let startable = catalog.programs.filter { WorkoutAccessRule.trialOnly.start(of: $0) == .allowed }

        XCTAssertEqual(startable.map { $0.id }, ["classic-circuit"])
    }

    func testTheFirstWordOfThePhoneSetsTheLevel() {
        XCTAssertEqual(said(level: "Advanced").levelToTrainAt(after: nil, onTheWatch: .beginner), .advanced)
    }

    func testALevelChosenOnTheWatchStaysUntilThePhoneSaysAnother() {
        let before = said(level: "Intermediate")

        // The phone repeats itself, with another language say: the watch keeps what was chosen on it.
        XCTAssertEqual(said(level: "Intermediate", language: "en").levelToTrainAt(after: before, onTheWatch: .beginner), .beginner)
        // The level was changed on the phone: the watch follows.
        XCTAssertEqual(said(level: "Advanced").levelToTrainAt(after: before, onTheWatch: .beginner), .advanced)
    }

    func testAPhoneThatSaysNoLevelLeavesTheWatchsOwn() {
        XCTAssertEqual(said().levelToTrainAt(after: said(level: "Advanced"), onTheWatch: .intermediate), .intermediate)
        XCTAssertEqual(said(level: "Expert").levelToTrainAt(after: nil, onTheWatch: .intermediate), .intermediate)
    }

    // The workouts from the builder and the day of the plan.

    func testTheFullExampleIsRead() throws {
        let read = try state(try fullExample())

        XCTAssertEqual(read.workoutLevel, .advanced)
        XCTAssertEqual(read.appLanguage, "en")
        XCTAssertEqual(read.accessRule, .open)
        XCTAssertEqual(read.customWorkouts.map { $0.name }, ["Ранкове", "No rests"])
        XCTAssertEqual(read.customWorkouts.first, PhoneBuiltWorkout(
            id: "3d5f9a10-7c2e-4b61-9e0a-4f1b8c2d6e73",
            definitionId: "custom-3d5f9a107c2e4b619e0a4f1b8c2d6e73",
            name: "Ранкове",
            exercises: ["jumping-jacks", "squat", "plank"],
            workSeconds: 40,
            restSeconds: 15))
        XCTAssertEqual(read.customWorkouts.last?.exercises, ["push-up", "push-up"])
        XCTAssertEqual(read.customWorkouts.last?.restSeconds, 0)
        XCTAssertEqual(read.plan, PhonePlanDay(
            runId: "5b1e7c94-2f6a-4d08-b3c1-9a7e0d2f4c66", dayIndex: 4, workoutId: "core", dueFrom: "2026-12-11"))
    }

    func testTheSmallExampleNamesNoBuiltWorkoutAndNoPlan() throws {
        let read = try state(try example())

        XCTAssertTrue(read.customWorkouts.isEmpty)
        XCTAssertNil(read.plan)
    }

    func testTheStateIsKeptAndReadBackWhole() throws {
        let read = try state(try fullExample())

        let kept = try XCTUnwrap(String(data: try JSONEncoder().encode(read), encoding: .utf8))

        XCTAssertEqual(PhoneState.read(kept), read)
    }

    func testABuiltWorkoutIsLaidOutAsWritten() throws {
        let catalog = try Repository.catalog()
        let builder = WorkoutTimelineBuilder(catalog: catalog)
        let definitions = try state(try fullExample()).builtDefinitions(in: catalog)

        XCTAssertEqual(definitions.map { $0.id },
                       ["custom-3d5f9a107c2e4b619e0a4f1b8c2d6e73", "custom-a84c1e520b9d4f378a26c5d7e9f01b24"])

        let first = try XCTUnwrap(definitions.first)
        XCTAssertTrue(first.hasOwnDurations)
        let slow = try builder.build(workout: first, level: .beginner, options: WorkoutOptions())
        let fast = try builder.build(workout: first, level: .advanced, options: WorkoutOptions())
        XCTAssertEqual(slow.segments.filter { $0.kind == .work }.map { $0.exerciseId }, ["jumping-jacks", "squat", "plank"])
        XCTAssertEqual(slow.totalSeconds, catalog.timing.prepareSeconds + 3 * 40 + 2 * 15)
        XCTAssertEqual(slow.totalSeconds, 160, "what the example of its record says was planned")
        XCTAssertEqual(fast.segments, slow.segments, "the level does not touch a workout from the builder")

        // An exercise listed twice is done twice, and no rest means none.
        let second = try XCTUnwrap(definitions.last)
        let other = try builder.build(workout: second, level: .intermediate, options: WorkoutOptions())
        XCTAssertEqual(other.segments.filter { $0.kind == .work }.map { $0.exerciseId }, ["push-up", "push-up"])
        XCTAssertEqual(other.totalSeconds, catalog.timing.prepareSeconds + 2 * 20)
    }

    func testABuiltWorkoutOpensWithPlusAsTheBuilderDoes() throws {
        let catalog = try Repository.catalog()
        let built = try XCTUnwrap(try state(try fullExample()).builtDefinitions(in: catalog).first)

        XCTAssertEqual(WorkoutAccessRule.open.start(of: built), .allowed)
        XCTAssertEqual(WorkoutAccessRule.trialOnly.start(of: built), .needsPlus)
        XCTAssertEqual(WorkoutAccessRule.readOnly.start(of: built), .readOnly)
    }

    func testABuiltWorkoutTheWatchCannotDoAsWrittenIsNotOffered() throws {
        let catalog = try Repository.catalog()
        func built(id: String = "3d5f9a10-7c2e-4b61-9e0a-4f1b8c2d6e73",
                   definitionId: String = "custom-3d5f9a107c2e4b619e0a4f1b8c2d6e73",
                   name: String = "Ранкове", exercises: [String] = ["squat"],
                   work: Int = 30, rest: Int = 10) -> PhoneBuiltWorkout {
            PhoneBuiltWorkout(id: id, definitionId: definitionId, name: name, exercises: exercises,
                              workSeconds: work, restSeconds: rest)
        }

        XCTAssertNotNil(built().definition(in: catalog))
        XCTAssertNil(built(exercises: ["squat", "an-exercise-of-next-year"]).definition(in: catalog),
                     "with an exercise left out it would be another workout under the same name")
        XCTAssertNil(built(exercises: []).definition(in: catalog))
        XCTAssertNil(built(work: 0).definition(in: catalog))
        XCTAssertNil(built(rest: -1).definition(in: catalog))
        XCTAssertNil(built(name: "  ").definition(in: catalog))
        XCTAssertNil(built(id: "not-an-id").definition(in: catalog))
        XCTAssertNil(built(definitionId: "").definition(in: catalog))
        XCTAssertNil(built(definitionId: "classic-circuit").definition(in: catalog),
                     "an id of the catalogue belongs to the catalogue's workout")
    }

    func testAWorkoutNamedTwiceIsOfferedOnce() throws {
        let catalog = try Repository.catalog()
        let one = PhoneBuiltWorkout(
            id: "3d5f9a10-7c2e-4b61-9e0a-4f1b8c2d6e73", definitionId: "custom-3d5f9a107c2e4b619e0a4f1b8c2d6e73",
            name: "A", exercises: ["squat"], workSeconds: 30, restSeconds: 10)
        let twice = PhoneState(kind: PhoneState.kindOfState, version: PhoneState.currentVersion,
                               customWorkouts: [one, one])

        XCTAssertEqual(twice.builtDefinitions(in: catalog).count, 1)
        XCTAssertEqual(twice.builtWorkout(for: "custom-3d5f9a107c2e4b619e0a4f1b8c2d6e73"), one)
        XCTAssertNil(twice.builtWorkout(for: "classic-circuit"), "a workout of the catalogue is not from the builder")
    }

    func testWhatCannotBeReadIsLeftOutAndTheRestStands() throws {
        let good = "{\"id\":\"3d5f9a10-7c2e-4b61-9e0a-4f1b8c2d6e73\",\"definitionId\":\"custom-3d5f9a107c2e4b619e0a4f1b8c2d6e73\","
            + "\"name\":\"A\",\"exercises\":[\"squat\"],\"workSeconds\":30,\"restSeconds\":10}"
        let read = try state("{\"kind\":\"phone-state\",\"version\":1,\"level\":\"Advanced\","
            + "\"customWorkouts\":[{\"id\":7}," + good + ",\"a word\"],\"plan\":\"soon\"}")

        XCTAssertEqual(read.workoutLevel, .advanced)
        XCTAssertEqual(read.customWorkouts.map { $0.name }, ["A"])
        XCTAssertNil(read.plan)

        let noList = try state("{\"kind\":\"phone-state\",\"version\":1,\"access\":\"ReadOnly\",\"customWorkouts\":\"none\"}")
        XCTAssertTrue(noList.customWorkouts.isEmpty)
        XCTAssertEqual(noList.accessRule, .readOnly)
    }

    func testADayOfThePlanThatCannotBeGoneByIsLeftOut() throws {
        func plan(_ body: String) throws -> PhonePlanDay? {
            try state("{\"kind\":\"phone-state\",\"version\":1,\"plan\":{" + body + "}}").plan
        }
        let run = "\"runId\":\"5b1e7c94-2f6a-4d08-b3c1-9a7e0d2f4c66\""

        XCTAssertNotNil(try plan(run + ",\"dayIndex\":0,\"workoutId\":\"core\",\"dueFrom\":\"2026-12-11\""))
        XCTAssertNil(try plan("\"runId\":\"x\",\"dayIndex\":0,\"workoutId\":\"core\",\"dueFrom\":\"2026-12-11\""))
        XCTAssertNil(try plan(run + ",\"dayIndex\":-1,\"workoutId\":\"core\",\"dueFrom\":\"2026-12-11\""))
        XCTAssertNil(try plan(run + ",\"dayIndex\":0,\"workoutId\":\"\",\"dueFrom\":\"2026-12-11\""))
        XCTAssertNil(try plan(run + ",\"dayIndex\":0,\"workoutId\":\"core\",\"dueFrom\":\"11.12.2026\""))
        XCTAssertNil(try plan(run + ",\"dayIndex\":0,\"workoutId\":\"core\",\"dueFrom\":\"2026-12-1\""))
        XCTAssertNil(try plan(run + ",\"dayIndex\":0,\"workoutId\":\"core\""), "no day to wait from")
    }

    func testTheDayOfThePlanIsOfferedFromItsDayByTheClockOnTheWrist() throws {
        let read = try state(try fullExample())
        let utc = try zone(hours: 0)

        XCTAssertNil(read.planDayDue(on: lateOnTheTenth, in: utc, doneOnTheWatch: nil), "still the tenth")
        XCTAssertEqual(read.planDayDue(on: lateOnTheTenth, in: try zone(hours: 2), doneOnTheWatch: nil)?.dayIndex, 4,
                       "already the eleventh on a wrist in Kyiv")
        XCTAssertEqual(read.planDayDue(on: morningOfTheEleventh, in: utc, doneOnTheWatch: nil)?.workoutId, "core")
        // The plan goes by sessions: a day that was missed waits, into the next year if it must.
        XCTAssertNotNil(read.planDayDue(on: morningOfTheEleventh.addingTimeInterval(3 * 86_400), in: utc, doneOnTheWatch: nil))
        XCTAssertNotNil(read.planDayDue(on: morningOfTheEleventh.addingTimeInterval(30 * 86_400), in: utc, doneOnTheWatch: nil))

        XCTAssertNil(said().planDayDue(on: morningOfTheEleventh, in: utc, doneOnTheWatch: nil), "no plan is followed")
    }

    func testADayDoneOnTheWatchIsNotOfferedAgainUntilThePhoneNamesAnother() throws {
        let read = try state(try fullExample())
        let utc = try zone(hours: 0)
        let day = try XCTUnwrap(read.plan)

        XCTAssertEqual(day.mark, "5b1e7c94-2f6a-4d08-b3c1-9a7e0d2f4c66#4")
        XCTAssertNil(read.planDayDue(on: morningOfTheEleventh, in: utc, doneOnTheWatch: day.mark))
        XCTAssertEqual(read.planDayStillDone(day.mark), day.mark,
                       "the phone repeats the day: the record is still on its way")
        XCTAssertNil(read.planDayStillDone(nil))

        // The record has arrived, and the phone names the day after.
        let next = PhoneState(
            kind: PhoneState.kindOfState, version: PhoneState.currentVersion,
            plan: PhonePlanDay(runId: day.runId, dayIndex: 5, workoutId: "classic-circuit", dueFrom: "2026-12-14"))
        XCTAssertNil(next.planDayStillDone(day.mark))
        XCTAssertNil(next.planDayDue(on: morningOfTheEleventh, in: utc, doneOnTheWatch: nil), "its day has not come")
        XCTAssertEqual(
            next.planDayDue(on: morningOfTheEleventh.addingTimeInterval(3 * 86_400), in: utc, doneOnTheWatch: nil)?.dayIndex, 5)

        XCTAssertNil(said().planDayStillDone(day.mark), "the plan was left: nothing to remember")
    }

    func testASessionOfTheDaysWorkoutIsThePlansHoweverItWasBegun() throws {
        let read = try state(try fullExample())
        let utc = try zone(hours: 0)
        let day = try XCTUnwrap(read.plan)

        XCTAssertEqual(read.planDay(doneBy: "core", on: morningOfTheEleventh, in: utc, doneOnTheWatch: nil), day)
        XCTAssertNil(read.planDay(doneBy: "classic-circuit", on: morningOfTheEleventh, in: utc, doneOnTheWatch: nil),
                     "another workout on a day of the plan is not the plan's")
        XCTAssertNil(read.planDay(doneBy: "core", on: lateOnTheTenth, in: utc, doneOnTheWatch: nil),
                     "the day's workout done before its day is a workout like any other")
        XCTAssertNil(read.planDay(doneBy: "core", on: morningOfTheEleventh, in: utc, doneOnTheWatch: day.mark),
                     "done once on this watch: a second session is not the same day again")
    }

    func testASessionCountsForThePlanOnceHalfOfItIsDone() {
        func result(completed: Bool = true, done: Int, of planned: Int) -> WorkoutSessionResult {
            WorkoutSessionResult(
                workoutId: "core", level: .beginner, startedAt: morningOfTheEleventh,
                endedAt: morningOfTheEleventh.addingTimeInterval(300), completed: completed, endedEarly: done < planned,
                plannedSeconds: 420, activeSeconds: 300, exercisesDone: done, exercisesPlanned: planned)
        }

        XCTAssertTrue(result(done: 10, of: 10).countsAsDone)
        XCTAssertTrue(result(done: 5, of: 10).countsAsDone)
        XCTAssertTrue(result(done: 5, of: 9).countsAsDone)
        XCTAssertFalse(result(done: 4, of: 10).countsAsDone, "less than half of it")
        XCTAssertFalse(result(completed: false, done: 10, of: 10).countsAsDone, "one broken off never counts")
        XCTAssertFalse(result(done: 0, of: 0).countsAsDone)
    }
}
