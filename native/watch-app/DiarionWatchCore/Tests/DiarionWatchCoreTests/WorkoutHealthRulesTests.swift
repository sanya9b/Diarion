import XCTest
@testable import DiarionWatchCore

/// When the watch may touch HealthKit (spec 22, AC10), and what a dimmed screen needs to redraw.
final class WorkoutHealthRulesTests: XCTestCase {
    private final class TestClock {
        var now = Date(timeIntervalSinceReferenceDate: 818_323_200)
    }

    private let clock = TestClock()

    private func makeEngine() throws -> WorkoutSessionEngine {
        let catalog = try Repository.catalog()
        let workout = try XCTUnwrap(catalog.findWorkout("classic-circuit"))
        let timeline = try WorkoutTimelineBuilder(catalog: catalog).build(workout: workout, level: .intermediate, options: WorkoutOptions())
        let clock = self.clock
        return try WorkoutSessionEngine(timeline: timeline, now: { clock.now })
    }

    private func advance(_ seconds: TimeInterval) {
        clock.now = clock.now.addingTimeInterval(seconds)
    }

    func testTheAppAsksOnceBeforeTheFirstStart() {
        XCTAssertTrue(WorkoutHealthRules.asksBeforeStart(consent: .notAsked, healthAvailable: true))
        XCTAssertFalse(WorkoutHealthRules.asksBeforeStart(consent: .allowed, healthAvailable: true))
        XCTAssertFalse(WorkoutHealthRules.asksBeforeStart(consent: .declined, healthAvailable: true))
        XCTAssertFalse(WorkoutHealthRules.asksBeforeStart(consent: .notAsked, healthAvailable: false),
                       "a device without Health is not asked about it")
    }

    func testHealthIsUsedOnlyAfterAYes() {
        XCTAssertTrue(WorkoutHealthRules.usesHealth(consent: .allowed, healthAvailable: true))
        XCTAssertFalse(WorkoutHealthRules.usesHealth(consent: .notAsked, healthAvailable: true))
        XCTAssertFalse(WorkoutHealthRules.usesHealth(consent: .declined, healthAvailable: true))
        XCTAssertFalse(WorkoutHealthRules.usesHealth(consent: .allowed, healthAvailable: false))
    }

    func testTheAnswerIsKeptUnderTheSameWordsItWasKeptBefore() {
        // The raw values are what the watch stores: renaming one forgets every answer given.
        XCTAssertEqual(HealthConsent.notAsked.rawValue, "NotAsked")
        XCTAssertEqual(HealthConsent.allowed.rawValue, "Allowed")
        XCTAssertEqual(HealthConsent.declined.rawValue, "Declined")
    }

    func testASessionWithNoExerciseDoneIsNotAWorkoutForHealth() throws {
        let early = try makeEngine()
        early.start()
        advance(25) // the "get ready" and half of the first exercise
        early.finish()
        XCTAssertFalse(WorkoutHealthRules.keepsWorkout(try XCTUnwrap(early.result)))

        let later = try makeEngine()
        later.start()
        advance(95) // two exercises done
        later.finish()
        XCTAssertTrue(WorkoutHealthRules.keepsWorkout(try XCTUnwrap(later.result)))
    }

    func testReadingsWithinOneSecondOfAStretchLookAlike() throws {
        let engine = try makeEngine()
        engine.start()
        advance(12.2)
        let first = engine.state()
        advance(0.5)
        let sameSecond = engine.state()
        advance(0.5)
        let nextSecond = engine.state()

        XCTAssertTrue(first.looksAlike(sameSecond))
        XCTAssertFalse(first.looksAlike(nextSecond))
        XCTAssertNotEqual(first, sameSecond, "they are not the same reading, only the same picture")
    }

    func testAPauseAndANewStretchDoNotLookLikeWhatWasBefore() throws {
        let engine = try makeEngine()
        engine.start()
        advance(12.2)
        let running = engine.state()

        engine.pause()
        XCTAssertFalse(running.looksAlike(engine.state()))
        engine.resume()

        engine.skipSegment()
        XCTAssertFalse(running.looksAlike(engine.state()))
    }
}
