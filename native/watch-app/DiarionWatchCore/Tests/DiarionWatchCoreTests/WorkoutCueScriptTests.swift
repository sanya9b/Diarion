import XCTest
@testable import DiarionWatchCore

/// The signal for each cue, held to the same answers as the signal part of
/// Diarion.Tests/WorkoutCueScriptTests.cs: the watch taps where the phone sounds.
final class WorkoutCueScriptTests: XCTestCase {
    private func classic(_ options: WorkoutOptions = WorkoutOptions()) throws -> WorkoutSessionEngine {
        let catalog = try Repository.catalog()
        let workout = try XCTUnwrap(catalog.findWorkout("classic-circuit"))
        let timeline = try WorkoutTimelineBuilder(catalog: catalog).build(workout: workout, level: .intermediate, options: options)
        return try WorkoutSessionEngine(timeline: timeline)
    }

    private func segment(_ engine: WorkoutSessionEngine, _ exerciseId: String, _ kind: WorkoutSegmentKind) throws -> WorkoutSegment {
        try XCTUnwrap(engine.timeline.segments.first { $0.exerciseId == exerciseId && $0.kind == kind })
    }

    private func signals(_ engine: WorkoutSessionEngine, where matches: (WorkoutCue) -> Bool) -> [WorkoutSignal] {
        engine.cues.filter(matches).map { WorkoutCueScript.signal(for: $0, in: engine.timeline) }
    }

    func testTheSessionOpensWithoutASignal() throws {
        let engine = try classic()

        let opening = signals(engine) { $0.atSeconds == 0 }

        XCTAssertEqual(opening, [.silent, .silent])
    }

    func testARestIsSignalled() throws {
        let engine = try classic()
        let rest = try segment(engine, "glute-bridge", .rest)

        XCTAssertEqual(signals(engine) { $0.kind == .segmentStarted && $0.segmentIndex == rest.index }, [.rest])
        XCTAssertEqual(signals(engine) { $0.kind == .nextExercise && $0.segmentIndex == rest.index }, [.silent])
    }

    func testAnExerciseStartsWithTheSignal() throws {
        let engine = try classic()

        for exercise in ["jumping-jacks", "glute-bridge"] {
            let work = try segment(engine, exercise, .work)

            XCTAssertEqual(signals(engine) { $0.kind == .segmentStarted && $0.segmentIndex == work.index }, [.exerciseStart])
        }
    }

    func testHalfwayAndTheChangeOfSideAreNotSignalled() throws {
        let engine = try classic()

        let middles = signals(engine) { $0.kind == .halfway || $0.kind == .switchSide }

        XCTAssertFalse(middles.isEmpty)
        XCTAssertTrue(middles.allSatisfy { $0 == .silent })
    }

    func testTheLastThreeSecondsAreSignalledOnce() throws {
        let engine = try classic()
        let prepare = engine.timeline.segments[0]
        let work = try segment(engine, "jumping-jacks", .work)
        let rest = try segment(engine, "glute-bridge", .rest)

        for one in [prepare, work, rest] {
            XCTAssertEqual(signals(engine) { $0.kind == .countdown && $0.segmentIndex == one.index },
                           [.endingSoon, .silent, .silent])
        }
    }

    func testTheEndOfASegmentIsSilentAndTheEndOfTheSessionIsSignalled() throws {
        let engine = try classic()

        XCTAssertTrue(signals(engine) { $0.kind == .segmentEnded }.allSatisfy { $0 == .silent })

        let finished = try XCTUnwrap(engine.cues.last)
        XCTAssertEqual(finished.kind, .finished)
        XCTAssertEqual(WorkoutCueScript.signal(for: finished, in: engine.timeline), .finish)
    }

    func testWarmupAndStretchExercisesStartWithTheSignalToo() throws {
        let engine = try classic(WorkoutOptions(warmup: true, stretch: true))
        let blocks = engine.timeline.segments.filter { $0.part != .circuit && $0.kind == .work }

        XCTAssertFalse(blocks.isEmpty)
        for work in blocks {
            XCTAssertEqual(signals(engine) { $0.kind == .segmentStarted && $0.segmentIndex == work.index }, [.exerciseStart])
        }
    }

    func testACueOfNoSegmentHasNoSignal() throws {
        let engine = try classic()
        let stray = WorkoutCue(kind: .segmentStarted, segmentIndex: 999, exerciseId: "squat", count: nil, atSeconds: 5)
        let before = WorkoutCue(kind: .segmentStarted, segmentIndex: -1, exerciseId: nil, count: nil, atSeconds: 0)
        let oddCount = WorkoutCue(kind: .countdown, segmentIndex: 1, exerciseId: nil, count: 7, atSeconds: 5)

        for cue in [stray, before, oddCount] {
            XCTAssertEqual(WorkoutCueScript.signal(for: cue, in: engine.timeline), .silent)
        }
    }

    // MARK: - The beeps of the last seconds (the watch's own)

    private func beeps(_ engine: WorkoutSessionEngine, of segment: WorkoutSegment) -> [WorkoutBeep] {
        engine.cues.filter { $0.segmentIndex == segment.index }
            .compactMap { WorkoutCueScript.beep(for: $0, in: engine.timeline) }
    }

    func testAStretchEndsWithThreeShortBeepsAndALongOne() throws {
        let engine = try classic()
        let prepare = engine.timeline.segments[0]
        let work = try segment(engine, "jumping-jacks", .work)
        let rest = try segment(engine, "glute-bridge", .rest)

        for one in [prepare, work, rest] {
            XCTAssertEqual(beeps(engine, of: one), [.short, .short, .short, .long])
        }
    }

    func testTheBeepsFallOnTheLastThreeSecondsAndTheEnd() throws {
        let engine = try classic()
        let work = try segment(engine, "jumping-jacks", .work)

        let sounding = engine.cues.filter { $0.segmentIndex == work.index && WorkoutCueScript.beep(for: $0, in: engine.timeline) != nil }

        XCTAssertEqual(sounding.map { $0.atSeconds }, [work.endSeconds - 3, work.endSeconds - 2, work.endSeconds - 1, work.endSeconds])
    }

    func testNothingElseBeeps() throws {
        let engine = try classic(WorkoutOptions(warmup: true, stretch: true))

        let others = engine.cues.filter { $0.kind != .countdown && $0.kind != .segmentEnded }

        XCTAssertFalse(others.isEmpty)
        XCTAssertTrue(others.allSatisfy { WorkoutCueScript.beep(for: $0, in: engine.timeline) == nil })
    }

    func testEveryCountedStretchOfASessionEndsWithTheLongBeep() throws {
        let engine = try classic(WorkoutOptions(warmup: true, stretch: true))

        for one in engine.timeline.segments {
            let counted = engine.cues.contains { $0.kind == .countdown && $0.segmentIndex == one.index }

            XCTAssertEqual(beeps(engine, of: one), counted ? [.short, .short, .short, .long] : [], "segment \(one.index)")
        }
    }

    func testACueOfNoSegmentDoesNotBeep() throws {
        let engine = try classic()
        let stray = WorkoutCue(kind: .segmentEnded, segmentIndex: 999, exerciseId: "squat", count: nil, atSeconds: 5)
        let strayCount = WorkoutCue(kind: .countdown, segmentIndex: -1, exerciseId: nil, count: 3, atSeconds: 0)
        let oddCount = WorkoutCue(kind: .countdown, segmentIndex: 1, exerciseId: nil, count: 7, atSeconds: 5)
        let noCount = WorkoutCue(kind: .countdown, segmentIndex: 1, exerciseId: nil, count: nil, atSeconds: 5)

        for cue in [stray, strayCount, oddCount, noCount] {
            XCTAssertNil(WorkoutCueScript.beep(for: cue, in: engine.timeline))
        }
    }
}
