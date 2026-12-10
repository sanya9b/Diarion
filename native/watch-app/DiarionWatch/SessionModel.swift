import Combine
import Foundation
import DiarionWatchCore

/// One session on the watch: the engine, asked where it stands a few times a second, the taps on
/// the wrist that go with its cues, and, when the person allowed it, the workout of Health that
/// runs alongside. Used from the main thread only.
final class SessionModel: ObservableObject {
    let timeline: WorkoutTimeline

    /// Where the session stands, as of the last tick that was worth redrawing.
    @Published private(set) var state: WorkoutSessionState

    /// What HealthKit has measured; empty without Health.
    @Published private(set) var vitals = WorkoutVitals()

    /// Set once the session has ended, however it ended.
    @Published private(set) var result: WorkoutSessionResult? = nil

    private let engine: WorkoutSessionEngine
    private let withHealth: Bool
    private var health: HealthSession?

    init(timeline: WorkoutTimeline, withHealth: Bool) throws {
        let engine = try WorkoutSessionEngine(timeline: timeline)
        self.engine = engine
        self.timeline = timeline
        self.withHealth = withHealth
        self.state = engine.state()
    }

    var isPaused: Bool {
        state.phase == .paused
    }

    func start() {
        engine.start()
        if withHealth, let started = HealthSession(startingAt: Date()) {
            started.onVitals = { [weak self] vitals in
                self?.vitals = vitals
            }
            health = started
        }
        tick()
    }

    /// Plays what fell due and takes a fresh reading. The screen's timer calls it; the engine does
    /// the counting by the clock, so a tick that came late changes nothing but the moment of
    /// redrawing. A screen that is dimmed or covered is redrawn once a second, not ten times: with
    /// the wrist down the taps must stay on time and the rest of the work must stay small.
    func tick(visible: Bool = true) {
        for cue in engine.advance() {
            Haptics.play(WorkoutCueScript.signal(for: cue, in: timeline))
        }

        let reading = engine.state()
        if visible ? reading != state : !reading.looksAlike(state) {
            state = reading
        }

        if result == nil, let ended = engine.result {
            result = ended
            health?.end(at: ended.endedAt, keepingWorkout: WorkoutHealthRules.keepsWorkout(ended))
        }
    }

    func togglePause() {
        if engine.phase == .paused {
            engine.resume()
            health?.resume()
        } else if engine.phase == .running {
            engine.pause()
            health?.pause()
        }
        tick()
    }

    func skip() {
        engine.skipSegment()
        tick()
    }

    /// Ends the session here and keeps it as done.
    func finish() {
        engine.finish()
        tick()
    }

    #if targetEnvironment(simulator)
    /// For the screens CI shoots on a simulator, which has no heart to measure.
    func showVitals(_ shown: WorkoutVitals) {
        vitals = shown
    }
    #endif
}
