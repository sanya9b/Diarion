import XCTest
@testable import DiarionWatchCore

/// A session walked through with a clock the test moves by hand (spec 22, R3). These are the tests
/// of Diarion.Tests/WorkoutSessionEngineTests.cs, one for one and with the same numbers, so that the
/// two engines are held to the same behaviour. The session is the classic circuit at the
/// intermediate level unless a test says otherwise: prepare 0–10 s, jumping jacks 10–40, rest
/// 40–50, glute bridge 50–80, and so on through its twelve exercises to 480 s.
final class WorkoutSessionEngineTests: XCTestCase {
    private final class TestClock {
        // A whole second, so that whole and half seconds added to it stay exact.
        var now = Date(timeIntervalSinceReferenceDate: 818_323_200)

        func advance(_ seconds: TimeInterval) {
            now = now.addingTimeInterval(seconds)
        }
    }

    private let clock = TestClock()

    private func makeEngine(_ workoutId: String = "classic-circuit", level: WorkoutLevel = .intermediate,
                            options: WorkoutOptions = WorkoutOptions()) throws -> WorkoutSessionEngine {
        let catalog = try Repository.catalog()
        let workout = try XCTUnwrap(catalog.findWorkout(workoutId))
        let timeline = try WorkoutTimelineBuilder(catalog: catalog).build(workout: workout, level: level, options: options)
        let clock = self.clock
        return try WorkoutSessionEngine(timeline: timeline, now: { clock.now })
    }

    private func kinds(_ cues: [WorkoutCue]) -> [WorkoutCueKind] {
        cues.map { $0.kind }
    }

    // MARK: Start and the plain walk

    func testBeforeTheStartNothingRunsAndNothingIsCued() throws {
        let engine = try makeEngine()

        let state = engine.state()

        XCTAssertEqual(state.phase, .notStarted)
        XCTAssertEqual(state.segmentIndex, -1)
        XCTAssertEqual(state.remainingSeconds, 480)
        XCTAssertEqual(state.nextExerciseId, "jumping-jacks")
        XCTAssertTrue(engine.advance().isEmpty)
        XCTAssertNil(engine.result)
    }

    func testStartCuesThePrepareAndNamesTheFirstExercise() throws {
        let engine = try makeEngine()
        engine.start()

        let cues = engine.advance()

        XCTAssertEqual(kinds(cues), [.segmentStarted, .nextExercise])
        XCTAssertTrue(cues.allSatisfy { $0.segmentIndex == 0 && $0.exerciseId == "jumping-jacks" })
        XCTAssertEqual(engine.state().segment?.kind, .prepare)
    }

    func testAWholeSessionHandsOutEveryCueExactlyOnceAndEndsCompleted() throws {
        let engine = try makeEngine()
        engine.start()
        var heard: [WorkoutCue] = []

        // A screen timer: four ticks a second, for a little longer than the session.
        for _ in 0...(481 * 4) {
            heard.append(contentsOf: engine.advance())
            clock.advance(0.25)
        }

        XCTAssertEqual(heard, engine.cues)
        XCTAssertEqual(heard.last?.kind, .finished)
        XCTAssertEqual(engine.phase, .finished)
        let result = try XCTUnwrap(engine.result)
        XCTAssertEqual(result.workoutId, "classic-circuit")
        XCTAssertEqual(result.level, .intermediate)
        XCTAssertTrue(result.completed)
        XCTAssertFalse(result.endedEarly)
        XCTAssertEqual(result.plannedSeconds, 480)
        XCTAssertEqual(result.activeSeconds, 480)
        XCTAssertEqual(result.exercisesDone, 12)
        XCTAssertEqual(result.exercisesPlanned, 12)
        XCTAssertEqual(result.endedAt, result.startedAt.addingTimeInterval(480))
        XCTAssertTrue(engine.advance().isEmpty, "a cue is never handed out twice")
    }

    func testStateInTheMiddleOfAnExerciseCountsFromItsStart() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(25)

        let state = engine.state()

        XCTAssertEqual(state.phase, .running)
        XCTAssertEqual(state.segmentIndex, 1)
        XCTAssertEqual(state.segment?.exerciseId, "jumping-jacks")
        XCTAssertEqual(state.segmentElapsedSeconds, 15)
        XCTAssertEqual(state.segmentRemainingSeconds, 15)
        XCTAssertEqual(state.positionSeconds, 25)
        XCTAssertEqual(state.remainingSeconds, 455)
        XCTAssertEqual(state.nextExerciseId, "glute-bridge")
        XCTAssertEqual(state.projectedEnd, clock.now.addingTimeInterval(455))
    }

    // MARK: Cues

    func testAnExerciseIsCuedAtItsStartHalfwayThreeTwoOneAndAtItsEnd() throws {
        let engine = try makeEngine()

        let jumpingJacks = engine.cues
            .filter { $0.segmentIndex == 1 }
            .map { cue -> String in
                let count = cue.count.map { String($0) } ?? "-"
                return "\(cue.kind.rawValue) \(cue.atSeconds) \(count)"
            }

        XCTAssertEqual(jumpingJacks, [
            "SegmentStarted 10 -",
            "Halfway 25 -",
            "Countdown 37 3",
            "Countdown 38 2",
            "Countdown 39 1",
            "SegmentEnded 40 -"
        ])
    }

    func testARestNamesTheExerciseThatFollowsAndCountsDown() throws {
        let engine = try makeEngine()

        let rest = engine.cues.filter { $0.segmentIndex == 2 }

        XCTAssertEqual(kinds(rest), [.segmentStarted, .nextExercise, .countdown, .countdown, .countdown, .segmentEnded])
        XCTAssertTrue(rest.allSatisfy { $0.exerciseId == "glute-bridge" })
    }

    func testAnExerciseHeldOnEachSideSaysSwitchSidesInsteadOfHalfway() throws {
        let engine = try makeEngine("core")
        let sidePlank = try XCTUnwrap(engine.timeline.segments.first { $0.kind == .work && $0.exerciseId == "side-plank" })

        let cues = kinds(engine.cues.filter { $0.segmentIndex == sidePlank.index })

        XCTAssertTrue(cues.contains(.switchSide))
        XCTAssertFalse(cues.contains(.halfway))

        engine.start()
        clock.advance(TimeInterval(sidePlank.startSeconds + 14))
        XCTAssertFalse(engine.state().isSecondSide)
        clock.advance(2)
        XCTAssertTrue(engine.state().isSecondSide)
    }

    func testWarmupAndStretchAreNotCountedOutLoud() throws {
        let engine = try makeEngine(options: WorkoutOptions(warmup: true, stretch: true))
        let blocks = Set(engine.timeline.segments.filter { $0.part != .circuit }.map { $0.index })

        XCTAssertFalse(blocks.isEmpty)
        XCTAssertFalse(engine.cues.contains { blocks.contains($0.segmentIndex) && $0.kind == .halfway })
    }

    // MARK: Pause

    func testPauseStopsTheSessionClockAndResumeGoesOnFromThere() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(25)
        _ = engine.advance()

        engine.pause()
        clock.advance(180)

        let paused = engine.state()
        XCTAssertEqual(paused.phase, .paused)
        XCTAssertEqual(paused.positionSeconds, 25)
        XCTAssertNil(paused.projectedEnd)
        XCTAssertTrue(engine.advance().isEmpty)

        engine.resume()
        clock.advance(5)

        let resumed = engine.state()
        XCTAssertEqual(resumed.phase, .running)
        XCTAssertEqual(resumed.positionSeconds, 30)
        XCTAssertEqual(resumed.projectedEnd, clock.now.addingTimeInterval(450))
    }

    func testACueDueJustBeforeThePauseIsStillPlayedAfterIt() throws {
        // Halfway falls at 25 s. The pause comes at 25.2 s, before the screen asked for cues.
        let engine = try makeEngine()
        engine.start()
        clock.advance(24)
        _ = engine.advance()
        clock.advance(1.2)
        engine.pause()
        clock.advance(60)

        engine.resume()

        XCTAssertEqual(kinds(engine.advance()), [.halfway])
    }

    // MARK: Skip

    func testSkipJumpsToTheNextSegmentAndDropsWhatWasLeftOfThisOne() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(20)
        _ = engine.advance()

        engine.skipSegment()

        let state = engine.state()
        XCTAssertEqual(state.segmentIndex, 2)
        XCTAssertEqual(state.segment?.kind, .rest)
        XCTAssertEqual(state.segmentElapsedSeconds, 0)
        XCTAssertEqual(state.positionSeconds, 40)

        let cues = engine.advance()
        XCTAssertEqual(kinds(cues), [.segmentStarted, .nextExercise])
        XCTAssertTrue(cues.allSatisfy { $0.segmentIndex == 2 })
    }

    func testASkippedExerciseIsNeitherDoneNorCountedAsTimeSpent() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(20)
        engine.skipSegment() // 20 s of jumping jacks left out
        clock.advance(440)

        XCTAssertEqual(engine.state().phase, .finished)
        let result = try XCTUnwrap(engine.result)
        XCTAssertTrue(result.completed)
        XCTAssertFalse(result.endedEarly)
        XCTAssertEqual(result.activeSeconds, 460)
        XCTAssertEqual(result.exercisesDone, 11)
        XCTAssertEqual(result.exercisesPlanned, 12)
    }

    func testSkipWhilePausedMovesOnAndStaysPaused() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(42)
        engine.pause()

        engine.skipSegment() // the rest before the glute bridge
        clock.advance(30)

        let state = engine.state()
        XCTAssertEqual(state.phase, .paused)
        XCTAssertEqual(state.segmentIndex, 3)
        XCTAssertEqual(state.positionSeconds, 50)

        engine.resume()
        clock.advance(4)
        XCTAssertEqual(engine.state().positionSeconds, 54)
    }

    func testSkippingTheLastSegmentEndsTheSessionAndTheEndIsStillCued() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(455)
        _ = engine.advance()

        engine.skipSegment()

        XCTAssertEqual(engine.phase, .finished)
        XCTAssertEqual(kinds(engine.advance()), [.finished])
        XCTAssertEqual(engine.result?.exercisesDone, 11)
        XCTAssertEqual(engine.result?.activeSeconds, 455)
    }

    // MARK: Time that jumps (AC2)

    func testBackFromTheBackgroundTheStateFollowsTheClockAndStaleCuesAreDropped() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(12)
        _ = engine.advance()

        // Forty seconds asleep: the rest of the jumping jacks and the whole rest passed.
        clock.advance(40.5)

        let state = engine.state()
        XCTAssertEqual(state.segmentIndex, 3)
        XCTAssertEqual(state.segment?.exerciseId, "glute-bridge")
        XCTAssertEqual(state.segmentElapsedSeconds, 2.5)

        XCTAssertTrue(engine.advance().isEmpty, "everything due in the meantime is more than a second old")

        // From here on the session is cued as usual.
        clock.advance(12.5)
        let cues = engine.advance()
        XCTAssertEqual(kinds(cues), [.halfway])
        XCTAssertEqual(cues.first?.segmentIndex, 3)
    }

    func testACueWithinASecondIsStillPlayedAnOlderOneIsNot() throws {
        let engine = try makeEngine()
        engine.start()
        _ = engine.advance()

        // Countdown cues fall at 7, 8 and 9 s. A screen that stalled until 9.5 s plays only "one".
        clock.advance(9.5)

        XCTAssertEqual(engine.advance().map { $0.count }, [1])
    }

    func testASessionThatRanOutAsleepEndedWhenItRanOutNotWhenThePersonCameBack() throws {
        let engine = try makeEngine()
        engine.start()
        let startedAt = clock.now
        clock.advance(30 * 60)

        let state = engine.state()

        XCTAssertEqual(state.phase, .finished)
        XCTAssertEqual(state.positionSeconds, 480)
        XCTAssertEqual(state.remainingSeconds, 0)
        XCTAssertEqual(state.segmentRemainingSeconds, 0)
        let result = try XCTUnwrap(engine.result)
        XCTAssertEqual(result.endedAt, startedAt.addingTimeInterval(480))
        XCTAssertEqual(result.activeSeconds, 480)
        XCTAssertTrue(result.completed)
        XCTAssertTrue(engine.advance().isEmpty, "the sound of the finish half an hour late is noise")
    }

    func testAClockSetBackDoesNotTakeTheSessionBack() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(60)
        XCTAssertEqual(engine.state().positionSeconds, 60)

        clock.advance(-30)

        XCTAssertEqual(engine.state().positionSeconds, 60)
        clock.advance(35)
        XCTAssertEqual(engine.state().positionSeconds, 65)
    }

    // MARK: Ending by hand

    func testFinishEndsNowAsDoneEarly() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(95) // two exercises done, five seconds into the third

        engine.finish()

        XCTAssertEqual(engine.phase, .finished)
        let result = try XCTUnwrap(engine.result)
        XCTAssertTrue(result.completed)
        XCTAssertTrue(result.endedEarly)
        XCTAssertEqual(result.activeSeconds, 95)
        XCTAssertEqual(result.exercisesDone, 2)
        XCTAssertEqual(result.endedAt, clock.now)
        XCTAssertTrue(engine.advance().isEmpty)
    }

    func testAbortEndsNowAsBrokenOff() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(95)

        engine.abort()

        XCTAssertEqual(engine.phase, .aborted)
        XCTAssertEqual(engine.result?.completed, false)
        XCTAssertEqual(engine.result?.endedEarly, true)
        XCTAssertEqual(engine.state().positionSeconds, 95)
        XCTAssertTrue(engine.advance().isEmpty)
    }

    func testAbortWhilePausedEndsAtTheMomentOfThePause() throws {
        let engine = try makeEngine()
        engine.start()
        clock.advance(95)
        engine.pause()
        let pausedAt = clock.now
        clock.advance(600)

        engine.abort()

        XCTAssertEqual(engine.result?.endedAt, pausedAt)
        XCTAssertEqual(engine.result?.activeSeconds, 95)
    }

    func testCommandsThatMeanNothingInAPhaseAreIgnored() throws {
        let engine = try makeEngine()

        engine.pause()
        engine.resume()
        engine.skipSegment()
        engine.finish()
        XCTAssertEqual(engine.phase, .notStarted)

        engine.start()
        clock.advance(20)
        engine.start()
        XCTAssertEqual(engine.state().positionSeconds, 20, "a second start does not restart the session")

        engine.abort()
        let result = engine.result
        engine.finish()
        engine.skipSegment()
        engine.resume()
        XCTAssertEqual(engine.phase, .aborted)
        XCTAssertEqual(engine.result, result)
    }

    // MARK: Following the phone (spec 22, R17). Only the watch follows, so these have no twin on the phone.

    private func saidByThePhone(completed: Bool = true) -> WorkoutSessionResult {
        WorkoutSessionResult(
            workoutId: "classic-circuit", level: .intermediate, startedAt: clock.now.addingTimeInterval(-500),
            endedAt: clock.now, completed: completed, endedEarly: !completed, plannedSeconds: 480,
            activeSeconds: 431, exercisesDone: 11, exercisesPlanned: 12)
    }

    func testFollowingStartsTheSessionWhereThePhoneSaysItStands() throws {
        let engine = try makeEngine()

        engine.follow(position: 12.5, paused: false)

        XCTAssertEqual(engine.state().phase, .running)
        XCTAssertEqual(engine.state().segmentIndex, 1)
        XCTAssertEqual(engine.state().positionSeconds, 12.5)

        clock.advance(3)

        XCTAssertEqual(engine.state().positionSeconds, 15.5, "between two words the session runs by its own clock")
        XCTAssertEqual(engine.state().segmentRemainingSeconds, 24.5)
    }

    func testFollowingFromTheVeryStartPlaysTheStart() throws {
        let engine = try makeEngine()

        engine.follow(position: 0.5, paused: false)

        XCTAssertEqual(kinds(engine.advance()), [.segmentStarted, .nextExercise])
    }

    func testJoiningInTheMiddlePlaysNothingThatIsBehind() throws {
        let engine = try makeEngine()

        engine.follow(position: 12.5, paused: false)

        XCTAssertTrue(engine.advance().isEmpty, "the exercise began two and a half seconds ago, on the phone")

        clock.advance(12.5)

        XCTAssertEqual(kinds(engine.advance()), [.halfway], "what comes after is played in its time")
    }

    func testASessionPausedOnThePhoneStandsUntilThePhoneSaysOtherwise() throws {
        let engine = try makeEngine()

        engine.follow(position: 20, paused: true)
        clock.advance(30)

        XCTAssertEqual(engine.state().phase, .paused)
        XCTAssertEqual(engine.state().positionSeconds, 20)
        XCTAssertTrue(engine.advance().isEmpty)

        engine.follow(position: 20, paused: false)
        clock.advance(2)

        XCTAssertEqual(engine.state().phase, .running)
        XCTAssertEqual(engine.state().positionSeconds, 22)
    }

    func testAStretchSkippedOnThePhoneIsNotCuedOnTheWatch() throws {
        let engine = try makeEngine()
        engine.follow(position: 0, paused: false)
        _ = engine.advance()
        clock.advance(4)
        XCTAssertTrue(engine.advance().isEmpty)

        // The phone skipped the rest of the "get ready": the first exercise begins now.
        engine.follow(position: 10, paused: false)

        let cues = engine.advance()
        XCTAssertEqual(kinds(cues), [.segmentStarted])
        XCTAssertTrue(cues.allSatisfy { $0.segmentIndex == 1 })
        XCTAssertEqual(engine.state().segment?.kind, .work)
    }

    func testAWordThatPutsTheSessionALittleBackRepeatsNoCue() throws {
        let engine = try makeEngine()
        engine.follow(position: 9.5, paused: false)
        XCTAssertEqual(kinds(engine.advance()), [.countdown])
        clock.advance(1)
        XCTAssertEqual(kinds(engine.advance()), [.segmentEnded, .segmentStarted])

        // The watch ran a little ahead of the phone.
        engine.follow(position: 10.25, paused: false)

        XCTAssertTrue(engine.advance().isEmpty)
        XCTAssertEqual(engine.state().positionSeconds, 10.25)
    }

    func testAFollowedSessionThatRunsOutEndsByItself() throws {
        let engine = try makeEngine()
        engine.follow(position: 478, paused: false)
        clock.advance(3)

        XCTAssertEqual(kinds(engine.advance()).last, .finished)
        XCTAssertEqual(engine.phase, .finished)
        XCTAssertEqual(engine.result?.completed, true)
        XCTAssertEqual(engine.result?.endedEarly, false)
    }

    func testThePhonesCountOfTheEndStandsOverTheWatchsOwn() throws {
        let engine = try makeEngine()
        engine.follow(position: 478, paused: false)
        clock.advance(3)
        XCTAssertNotNil(engine.state().segment)
        XCTAssertNotNil(engine.result, "ran out by the watch's clock first")
        let said = saidByThePhone()

        engine.end(with: said)

        XCTAssertEqual(engine.result, said)
        XCTAssertEqual(engine.phase, .finished)
        XCTAssertTrue(engine.advance().isEmpty)
    }

    func testASessionBrokenOffOnThePhoneIsBrokenOffHere_AndStaysSo() throws {
        let engine = try makeEngine()
        engine.follow(position: 5, paused: false)
        let said = saidByThePhone(completed: false)

        engine.end(with: said)
        engine.follow(position: 30, paused: false)
        clock.advance(600)

        XCTAssertEqual(engine.phase, .aborted)
        XCTAssertEqual(engine.result, said)
        XCTAssertTrue(engine.advance().isEmpty)
    }

    func testAWordOfTheEndForASessionNeverBegunIsIgnored() throws {
        let engine = try makeEngine()

        engine.end(with: saidByThePhone())

        XCTAssertEqual(engine.phase, .notStarted)
        XCTAssertNil(engine.result)
    }

    func testASessionOfNoSegmentsIsRefused() {
        let nothing = WorkoutTimeline(workoutId: "nothing", level: .beginner, segments: [], totalSeconds: 0, circuitExercises: 0)

        XCTAssertThrowsError(try WorkoutSessionEngine(timeline: nothing)) { error in
            XCTAssertEqual(error as? WorkoutSessionError, .emptyTimeline)
        }
    }
}
