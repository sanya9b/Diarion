import XCTest
@testable import DiarionWatchCore

/// The rules of wording, held to what `WorkoutText` of the phone app does with the same numbers.
final class WorkoutWordingTests: XCTestCase {
    func testUkrainianPicksTheFormByTheLastDigits() {
        let forms: [(Int, WorkoutWording.CountForm)] = [
            (1, .one), (21, .one), (101, .one),
            (2, .few), (3, .few), (4, .few), (22, .few), (104, .few),
            (0, .many), (5, .many), (9, .many), (10, .many), (11, .many), (12, .many), (13, .many),
            (14, .many), (15, .many), (20, .many), (111, .many), (112, .many), (114, .many)
        ]

        for (count, form) in forms {
            XCTAssertEqual(WorkoutWording.countForm(count, ukrainian: true), form, "\(count)")
        }
    }

    func testAnotherLanguageHasTheSingularForOneOnly() {
        XCTAssertEqual(WorkoutWording.countForm(1, ukrainian: false), .one)
        for count in [0, 2, 5, 11, 21, 101] {
            XCTAssertEqual(WorkoutWording.countForm(count, ukrainian: false), .many, "\(count)")
        }
    }

    func testAClockCountsASecondThatHasBegun() {
        XCTAssertEqual(WorkoutWording.clock(480), "8:00")
        XCTAssertEqual(WorkoutWording.clock(350), "5:50")
        XCTAssertEqual(WorkoutWording.clock(59.2), "1:00")
        XCTAssertEqual(WorkoutWording.clock(9), "0:09")
        XCTAssertEqual(WorkoutWording.clock(0.2), "0:01")
        XCTAssertEqual(WorkoutWording.clock(0), "0:00")
        XCTAssertEqual(WorkoutWording.clock(-3), "0:00")
        XCTAssertEqual(WorkoutWording.clock(3_600), "60:00")
    }

    func testArgumentsGoWhereTheStringMarksThem() {
        XCTAssertEqual(WorkoutWording.fill("Next: {0}", ["Plank"]), "Next: Plank")
        XCTAssertEqual(WorkoutWording.fill("{0} of {1}", ["3", "12"]), "3 of 12")
        XCTAssertEqual(WorkoutWording.fill("{1} after {0}, {0} again", ["a", "b"]), "b after a, a again")
        XCTAssertEqual(WorkoutWording.fill("No places", ["unused"]), "No places")
        XCTAssertEqual(WorkoutWording.fill("{0} and {1}", ["only"]), "only and {1}")
    }

    func testTheProgramsAreTheFeaturedWorkoutsInTheirOrder() throws {
        let catalog = try Repository.catalog()

        XCTAssertEqual(catalog.programs.map { $0.id }, catalog.featured)
        XCTAssertEqual(catalog.programs.first?.id, "classic-circuit")
    }

    func testAnExerciseKnowsItsNumberInTheSession() throws {
        let catalog = try Repository.catalog()
        let workout = try XCTUnwrap(catalog.findWorkout("classic-circuit"))
        let builder = WorkoutTimelineBuilder(catalog: catalog)

        let plain = try builder.build(workout: workout, level: .intermediate, options: WorkoutOptions())
        XCTAssertEqual(plain.exerciseCount, 12)
        XCTAssertNil(plain.exerciseNumber(atSegment: 0), "the prepare is not an exercise")
        XCTAssertEqual(plain.exerciseNumber(atSegment: 1), 1)
        XCTAssertNil(plain.exerciseNumber(atSegment: 2), "a rest is not an exercise")
        XCTAssertEqual(plain.exerciseNumber(atSegment: 3), 2)
        XCTAssertEqual(plain.exerciseNumber(atSegment: plain.segments.count - 1), 12)
        XCTAssertNil(plain.exerciseNumber(atSegment: -1))
        XCTAssertNil(plain.exerciseNumber(atSegment: plain.segments.count))

        let framed = try builder.build(workout: workout, level: .intermediate, options: WorkoutOptions(warmup: true, stretch: true))
        XCTAssertGreaterThan(framed.exerciseCount, 12, "the warm-up and the stretch are exercises too")
        XCTAssertEqual(framed.exerciseNumber(atSegment: framed.segments.count - 1), framed.exerciseCount)
    }
}
