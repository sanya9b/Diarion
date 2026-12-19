import XCTest
@testable import DiarionWatchCore

/// The clock a session on the watch counts by: it begins at the time of day it was given and only
/// goes on from there, whatever is done to the time of day meanwhile.
final class SteadyClockTests: XCTestCase {
    func testTheClockBeginsAtTheTimeOfDayItWasGiven() {
        let origin = Date(timeIntervalSince1970: 1_800_000_000)
        let clock = SteadyClock(startingAt: origin)

        let reading = clock.now()

        XCTAssertGreaterThanOrEqual(reading, origin)
        XCTAssertLessThan(reading.timeIntervalSince(origin), 5, "a test does not take five seconds to read a clock")
    }

    func testTheClockNeverGoesBack() {
        let clock = SteadyClock()
        var last = clock.now()

        for _ in 0..<1000 {
            let reading = clock.now()
            XCTAssertGreaterThanOrEqual(reading, last)
            last = reading
        }
    }

    func testTheClockGoesOnAsTimeDoes() {
        let origin = Date(timeIntervalSince1970: 1_800_000_000)
        let clock = SteadyClock(startingAt: origin)

        Thread.sleep(forTimeInterval: 0.05)

        let passed = clock.now().timeIntervalSince(origin)
        XCTAssertGreaterThanOrEqual(passed, 0.04)
        XCTAssertLessThan(passed, 5)
    }

    func testAnEngineCountsByTheClockItIsGiven() throws {
        let catalog = try Repository.catalog()
        let workout = try XCTUnwrap(catalog.findWorkout("classic-circuit"))
        let timeline = try WorkoutTimelineBuilder(catalog: catalog)
            .build(workout: workout, level: .intermediate, options: WorkoutOptions())
        let clock = SteadyClock(startingAt: Date(timeIntervalSince1970: 1_800_000_000))
        let engine = try WorkoutSessionEngine(timeline: timeline, now: clock.now)

        engine.start()
        Thread.sleep(forTimeInterval: 0.05)

        let state = engine.state()
        XCTAssertEqual(state.phase, .running)
        XCTAssertGreaterThanOrEqual(state.positionSeconds, 0.04)
        XCTAssertLessThan(state.positionSeconds, 5)
    }
}
