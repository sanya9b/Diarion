import Foundation

/// One session being done (spec 22, R3). The Swift twin of `WorkoutSessionEngine` in Diarion.Core,
/// with the same tests behind it. The engine keeps no timer: where the session stands is worked out
/// from the timeline, the moment it started, the pauses and the clock, each time somebody asks. A
/// screen that slept for forty seconds asks again and gets the truth.
///
/// The session has a clock of its own, in seconds from its start: a pause stops it, a skipped
/// stretch jumps it forward. Cues are placed on that clock and handed out by `advance()` exactly
/// once; a cue found more than `cueTolerance` late is dropped, not played in a queue.
///
/// A session may be one the phone leads (spec 22, R17). Then `follow` puts it where the phone says
/// it stands, as often as the phone says so, and `end(with:)` ends it with the phone's count; in
/// between it runs by its own clock like any other.
///
/// Not thread-safe: one screen drives it from one thread.
public final class WorkoutSessionEngine {
    /// How late a cue may be and still be played, in seconds.
    public static let cueTolerance: TimeInterval = 1

    /// "Halfway" in a shorter exercise would collide with its start or its countdown.
    private static let halfwayMinimumSeconds = 20

    /// A segment shorter than this has no room for "three, two, one". The dial of the watch and its
    /// sounds ask for the same number (`StretchFace`, `WorkoutCueScript.beep`), so it is not private.
    static let countdownMinimumSeconds = 5

    public let timeline: WorkoutTimeline

    /// Every cue of the session in the order it falls due.
    public let cues: [WorkoutCue]

    public private(set) var phase: WorkoutSessionPhase = .notStarted

    /// Set once the session has ended, however it ended.
    public private(set) var result: WorkoutSessionResult?

    private let now: () -> Date
    private let total: TimeInterval
    private var skippedSegments: Set<Int> = []
    private var cursor = 0
    private var startedAt = Date.distantPast

    /// The moment the clock is read from: the start, until the phone moves a session it leads
    /// (`follow`), and from then whatever makes the clock read what the phone said.
    private var anchor = Date.distantPast
    private var pausedAt = Date.distantPast
    private var pausedFor: TimeInterval = 0
    private var skippedFor: TimeInterval = 0

    /// The session clock as last read. It never goes back, and after a natural end it keeps running
    /// past the total, which is how a cue knows how late it is.
    private var clock: TimeInterval = 0

    public init(timeline: WorkoutTimeline, now: @escaping () -> Date = { Date() }) throws {
        guard !timeline.segments.isEmpty else {
            throw WorkoutSessionError.emptyTimeline
        }

        self.timeline = timeline
        self.now = now
        self.total = TimeInterval(timeline.totalSeconds)
        self.cues = WorkoutSessionEngine.buildCues(timeline)
    }

    // MARK: Commands. Each is ignored in a phase where it means nothing: a double tap is not an error.

    public func start() {
        guard phase == .notStarted else { return }

        startedAt = now()
        anchor = startedAt
        phase = .running
    }

    public func pause() {
        settle()
        guard phase == .running else { return }

        pausedAt = now()
        phase = .paused
    }

    public func resume() {
        guard phase == .paused else { return }

        pausedFor += max(now().timeIntervalSince(pausedAt), 0)
        phase = .running
    }

    /// Jumps to the end of the current segment. What was left of it is neither played nor counted as done.
    public func skipSegment() {
        settle()
        guard phase == .running || phase == .paused else { return }

        let segment = timeline.segments[segmentIndex(at: position)]
        let segmentEnd = TimeInterval(segment.endSeconds)
        skippedSegments.insert(segment.index)
        skippedFor += segmentEnd - clock
        clock = segmentEnd

        while cursor < cues.count && cues[cursor].segmentIndex <= segment.index {
            cursor += 1
        }

        if clock >= total {
            close(as: .finished, endedEarly: false, endedAt: now())
        }
    }

    /// Ends the session now and keeps it as done: the person had enough of the stretch, say.
    public func finish() {
        endByHand(as: .finished)
    }

    /// Ends the session now as broken off.
    public func abort() {
        endByHand(as: .aborted)
    }

    // MARK: Following the phone (spec 22, R17)

    /// Puts the session where the phone says the session it leads stands: `position` seconds on
    /// the session's clock, running or paused. The first word starts the session there; a later
    /// one moves it, forward or back, since the phone is the one that counts. Between two words
    /// the session runs on by its own clock. The cues of the stretches before the one it lands in
    /// are passed over: they were played in their time, or the stretch was skipped on the phone.
    public func follow(position said: TimeInterval, paused: Bool) {
        guard phase == .notStarted || phase == .running || phase == .paused else { return }

        let moment = now()
        let position = said.isFinite ? min(max(said, 0), total) : 0
        if phase == .notStarted {
            startedAt = moment.addingTimeInterval(-position)
        }

        // From here the clock reads `position` at this moment, whatever was paused or skipped before.
        anchor = moment.addingTimeInterval(skippedFor - pausedFor - position)
        clock = position
        pausedAt = moment
        phase = paused ? .paused : .running

        let index = segmentIndex(at: position)
        while cursor < cues.count && cues[cursor].segmentIndex < index {
            cursor += 1
        }
    }

    /// The phone's word that the session it leads is over, with the phone's own count of it. That
    /// count stands, also over one the watch made itself when the session ran out here first.
    public func end(with said: WorkoutSessionResult) {
        guard phase != .notStarted else { return }

        cursor = cues.count
        phase = said.completed ? .finished : .aborted
        result = said
    }

    // MARK: Reading

    /// The cues that fell due since the last call, each handed out once. Nothing while the session
    /// is paused, and nothing that is already more than `cueTolerance` late.
    public func advance() -> [WorkoutCue] {
        settle()
        guard phase == .running || phase == .finished else { return [] }

        var due: [WorkoutCue] = []
        while cursor < cues.count && TimeInterval(cues[cursor].atSeconds) <= clock {
            let cue = cues[cursor]
            cursor += 1
            if clock - TimeInterval(cue.atSeconds) <= WorkoutSessionEngine.cueTolerance {
                due.append(cue)
            }
        }

        return due
    }

    public func state() -> WorkoutSessionState {
        settle()
        if phase == .notStarted {
            return WorkoutSessionState(
                phase: phase,
                segmentIndex: -1,
                segment: nil,
                segmentElapsedSeconds: 0,
                segmentRemainingSeconds: 0,
                positionSeconds: 0,
                remainingSeconds: total,
                isSecondSide: false,
                nextExerciseId: nextWork(after: -1),
                projectedEnd: nil)
        }

        let position = self.position
        let segment = timeline.segments[segmentIndex(at: position)]
        let elapsed = min(position - TimeInterval(segment.startSeconds), TimeInterval(segment.durationSeconds))
        var secondSide = false
        if let switchAt = segment.switchSideAtSeconds {
            secondSide = elapsed >= TimeInterval(switchAt)
        }

        return WorkoutSessionState(
            phase: phase,
            segmentIndex: segment.index,
            segment: segment,
            segmentElapsedSeconds: elapsed,
            segmentRemainingSeconds: TimeInterval(segment.durationSeconds) - elapsed,
            positionSeconds: position,
            remainingSeconds: total - position,
            isSecondSide: secondSide,
            nextExerciseId: nextWork(after: segment.index),
            projectedEnd: phase == .running ? now().addingTimeInterval(total - position) : nil)
    }

    // MARK: Inside

    /// The session clock, never past the end of the timeline.
    private var position: TimeInterval {
        clock < total ? clock : total
    }

    /// Reads the clock and, if the timeline has run out meanwhile, ends the session at the moment it ran out.
    private func settle() {
        guard phase == .running else { return }

        let moment = now()
        let reading = moment.timeIntervalSince(anchor) - pausedFor + skippedFor
        if reading > clock {
            // A wall clock set back leaves the session where it was until the clock catches up.
            clock = reading
        }

        if clock >= total {
            close(as: .finished, endedEarly: false, endedAt: moment.addingTimeInterval(total - clock))
        }
    }

    private func endByHand(as ending: WorkoutSessionPhase) {
        settle()
        guard phase == .running || phase == .paused else { return }

        // Ended while paused: the pause is not session time, so the session ended when it was paused.
        let endedAt = phase == .paused ? pausedAt : now()
        cursor = cues.count
        close(as: ending, endedEarly: true, endedAt: endedAt)
    }

    private func close(as ending: WorkoutSessionPhase, endedEarly: Bool, endedAt: Date) {
        let position = self.position
        let work = timeline.segments.filter { $0.kind == .work }
        let done = work.filter { TimeInterval($0.endSeconds) <= position && !skippedSegments.contains($0.index) }

        phase = ending
        result = WorkoutSessionResult(
            workoutId: timeline.workoutId,
            level: timeline.level,
            startedAt: startedAt,
            endedAt: endedAt,
            completed: ending == .finished,
            endedEarly: endedEarly,
            plannedSeconds: timeline.totalSeconds,
            // To the nearest second, halves to the even one: the same rounding the phone app uses.
            activeSeconds: Int(max(0, position - skippedFor).rounded(.toNearestOrEven)),
            exercisesDone: done.count,
            exercisesPlanned: work.count)
    }

    private func segmentIndex(at position: TimeInterval) -> Int {
        for (index, segment) in timeline.segments.enumerated() where position < TimeInterval(segment.endSeconds) {
            return index
        }

        return timeline.segments.count - 1
    }

    private func nextWork(after index: Int) -> String? {
        for segment in timeline.segments.dropFirst(index + 1) where segment.kind == .work {
            return segment.exerciseId
        }

        return nil
    }

    private static func buildCues(_ timeline: WorkoutTimeline) -> [WorkoutCue] {
        var cues: [WorkoutCue] = []

        func add(_ kind: WorkoutCueKind, _ segment: WorkoutSegment, at seconds: Int, count: Int? = nil) {
            cues.append(WorkoutCue(kind: kind, segmentIndex: segment.index, exerciseId: segment.exerciseId,
                                   count: count, atSeconds: seconds))
        }

        for segment in timeline.segments {
            add(.segmentStarted, segment, at: segment.startSeconds)

            if segment.kind != .work {
                add(.nextExercise, segment, at: segment.startSeconds)
            } else if let switchAt = segment.switchSideAtSeconds {
                add(.switchSide, segment, at: segment.startSeconds + switchAt)
            } else if segment.part == .circuit && segment.durationSeconds >= halfwayMinimumSeconds {
                // The warm-up and the stretch are not counted out loud: "halfway" belongs to effort.
                add(.halfway, segment, at: segment.startSeconds + segment.durationSeconds / 2)
            }

            if segment.durationSeconds >= countdownMinimumSeconds {
                for count in [3, 2, 1] {
                    add(.countdown, segment, at: segment.endSeconds - count, count: count)
                }
            }

            add(.segmentEnded, segment, at: segment.endSeconds)
        }

        cues.append(WorkoutCue(kind: .finished, segmentIndex: timeline.segments.count, exerciseId: nil,
                               count: nil, atSeconds: timeline.totalSeconds))

        // Segments are generated in order, so only cues inside one short segment can be out of
        // order; a stable sort keeps "ended" before the next "started" at the same second.
        return cues.enumerated()
            .sorted { first, second in
                first.element.atSeconds != second.element.atSeconds
                    ? first.element.atSeconds < second.element.atSeconds
                    : first.offset < second.offset
            }
            .map { $0.element }
    }
}
