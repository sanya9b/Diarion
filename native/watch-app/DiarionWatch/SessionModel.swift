import Combine
import Foundation
import DiarionWatchCore

/// One session on the watch: the engine, asked where it stands a few times a second, the taps on
/// the wrist and the beeps that go with its cues, and, when the person allowed it, the workout of
/// Health that runs alongside. When it ends, its record goes to the phone's diary. Used from the main thread only.
final class SessionModel: ObservableObject {
    let timeline: WorkoutTimeline

    /// The workout's name as it was at the start: one from the builder may be renamed on the phone meanwhile.
    let name: String

    /// Where the session stands, as of the last tick that was worth redrawing.
    @Published private(set) var state: WorkoutSessionState

    /// When `state` was read. Between two ticks the dial runs the film of the exercise on from
    /// there by the screen's own clock: the ticks come ten times a second, and a movement drawn
    /// only that often steps.
    private(set) var stateReadAt = Date()

    /// What HealthKit has measured; empty without Health.
    @Published private(set) var vitals = WorkoutVitals()

    /// Set once the session has ended, however it ended.
    @Published private(set) var result: WorkoutSessionResult? = nil

    /// The session's own id: the diary on the phone keeps one record for it, however often it arrives.
    private let id = UUID()

    /// The day of the plan the session does and the workout from the builder it runs, if any: both
    /// go into the record, as on the phone.
    private let planDay: PhonePlanDay?
    private let builtWorkout: PhoneBuiltWorkout?

    /// Called once, when the session has ended as one that counts for its day of the plan.
    var onPlanDayDone: ((PhonePlanDay) -> Void)?

    private let engine: WorkoutSessionEngine
    private let withHealth: Bool
    private var health: HealthSession?

    /// "Pi, pi, pi, piii" at the end of each stretch.
    private let beeper = Beeper()

    /// True once the session got past its opening "get ready": only then is there something to keep.
    private var exerciseBegun = false

    init(timeline: WorkoutTimeline, name: String, planDay: PhonePlanDay?, builtWorkout: PhoneBuiltWorkout?,
         withHealth: Bool) throws {
        // Counted by a clock nobody sets (the owner's word, 2026-12-11: the timer freezes and
        // comes back). The watch's time of day is corrected from the phone now and then, and the
        // engine holds a session where it was for as long as the time of day is behind it.
        let clock = SteadyClock()
        let engine = try WorkoutSessionEngine(timeline: timeline, now: clock.now)
        self.engine = engine
        self.timeline = timeline
        self.name = name
        self.planDay = planDay
        self.builtWorkout = builtWorkout
        self.withHealth = withHealth
        self.state = engine.state()
    }

    var isPaused: Bool {
        state.phase == .paused
    }

    func start() {
        engine.start()
        beeper.prepare()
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
            if let beep = WorkoutCueScript.beep(for: cue, in: timeline) {
                beeper.play(beep)
            }
        }

        let reading = engine.state()
        exerciseBegun = exerciseBegun || reading.exerciseBegun
        if visible ? reading != state : !reading.looksAlike(state) {
            stateReadAt = Date()
            state = reading
        }

        if result == nil, let ended = engine.result {
            result = ended
            close(ended)
        }
    }

    /// The session is over: the workout of Health is closed, and the record of the session is kept
    /// for the phone (spec 22, D12). It is kept at once, with what was measured so far, so that
    /// nothing is lost if the app is closed here; Health gives its final numbers a moment later,
    /// and the record goes with those. The screen may be gone by then, so nothing below needs it.
    private func close(_ ended: WorkoutSessionResult) {
        let id = self.id
        let begun = exerciseBegun
        let soFar = vitals
        let day = planDay
        let built = builtWorkout

        // The last stretch ends with its long beep at this very moment: it is left to sound.
        let beeper = self.beeper
        DispatchQueue.main.asyncAfter(deadline: .now() + 2) {
            beeper.rest()
        }

        if begun {
            PhoneLink.shared.keep(WatchSessionMessage(
                id: id, result: ended,
                averageHeartRate: soFar.averageHeartRate, activeCalories: soFar.activeCalories,
                planDay: day, builtWorkout: built))
        }

        if begun, let day = day, ended.countsAsDone {
            onPlanDayDone?(day)
        }

        guard let health = health else {
            PhoneLink.shared.send()
            return
        }

        health.end(at: ended.endedAt, keepingWorkout: WorkoutHealthRules.keepsWorkout(ended)) { last in
            if begun {
                PhoneLink.shared.keep(WatchSessionMessage(
                    id: id, result: ended,
                    averageHeartRate: last?.averageHeartRate ?? soFar.averageHeartRate,
                    activeCalories: last?.activeCalories ?? soFar.activeCalories,
                    planDay: day, builtWorkout: built))
            }

            PhoneLink.shared.send()
        }

        // HealthKit may never answer. What is kept goes as it is then.
        DispatchQueue.main.asyncAfter(deadline: .now() + 20) {
            PhoneLink.shared.send()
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
