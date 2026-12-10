import Combine
import Foundation
import DiarionWatchCore

/// One session on the watch: the engine, asked where it stands a few times a second, and the taps
/// on the wrist that go with its cues. Used from the main thread only.
final class SessionModel: ObservableObject {
    let timeline: WorkoutTimeline

    /// Where the session stands, as of the last tick.
    @Published private(set) var state: WorkoutSessionState

    /// Set once the session has ended, however it ended.
    @Published private(set) var result: WorkoutSessionResult? = nil

    private let engine: WorkoutSessionEngine

    init(timeline: WorkoutTimeline) throws {
        let engine = try WorkoutSessionEngine(timeline: timeline)
        self.engine = engine
        self.timeline = timeline
        self.state = engine.state()
    }

    var isPaused: Bool {
        state.phase == .paused
    }

    func start() {
        engine.start()
        tick()
    }

    /// Plays what fell due and takes a fresh reading. The screen's timer calls it; the engine does
    /// the counting by the clock, so a tick that came late changes nothing but the moment of redrawing.
    func tick() {
        for cue in engine.advance() {
            Haptics.play(WorkoutCueScript.signal(for: cue, in: timeline))
        }

        let reading = engine.state()
        if reading != state {
            state = reading
        }
        if result == nil, let ended = engine.result {
            result = ended
        }
    }

    func togglePause() {
        if engine.phase == .paused {
            engine.resume()
        } else {
            engine.pause()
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
}
