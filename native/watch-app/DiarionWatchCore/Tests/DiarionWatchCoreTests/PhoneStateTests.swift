import XCTest
@testable import DiarionWatchCore

/// What the phone tells the watch (spec 22, R15). The example is shared with the phone's tests
/// (`Diarion.Tests/WatchStateTests.cs`), which hold the phone to writing exactly it.
final class PhoneStateTests: XCTestCase {
    private func example() throws -> String {
        let file = Repository.root.appendingPathComponent("Diarion.Tests/Fixtures/watch-messages/state-v1.json")
        return try String(contentsOf: file, encoding: .utf8)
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
}
