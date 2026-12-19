import Combine
import Foundation
import DiarionWatchCore

/// One session on the watch: the engine, asked where it stands a few times a second, the taps on
/// the wrist and the beeps that go with its cues, and, when the person allowed it, the workout of
/// Health that runs alongside. When it ends, its record goes to the phone's diary.
///
/// A session may also be one the phone leads (spec 22, R17; the owner's word, 2026-12-19: a
/// workout started on the phone is seen on the watch and reaches Health by itself). The phone is
/// the one that counts then: its word says where the session stands and how it ended, a tap here
/// is sent to the phone and changes nothing before the phone answers, the sounds are the phone's,
/// and the record of the session is the phone's too. What the watch adds is the taps on the wrist,
/// the heart rate and the calories, and the workout in Health, which it writes in the phone's place.
///
/// Used from the main thread only.
final class SessionModel: ObservableObject {
    /// How long a led session that ran out by the watch's clock waits for the phone to say how it
    /// ended: the phone's count is the one that is kept.
    private static let patienceForThePhone: TimeInterval = 2

    /// How often a led session looks at its clock by itself. Its cues may be a second late and
    /// still be played, so this is often enough.
    private static let heartbeatEvery: TimeInterval = 0.25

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

    /// The session's own id: the diary on the phone keeps one record for it, however often it
    /// arrives. For a session the phone leads, the id the phone gave it.
    private let id: UUID

    /// The day of the plan the session does and the workout from the builder it runs, if any: both
    /// go into the record, as on the phone.
    private let planDay: PhonePlanDay?
    private let builtWorkout: PhoneBuiltWorkout?

    /// Called once, when the session has ended as one that counts for its day of the plan.
    var onPlanDayDone: ((PhonePlanDay) -> Void)?

    /// The clock the session counts by: one that nobody sets.
    private let clock: SteadyClock
    private let engine: WorkoutSessionEngine
    private let withHealth: Bool
    private var health: HealthSession?

    /// "Pi, pi, pi, piii" at the end of each stretch.
    private let beeper = Beeper()

    /// True once the session got past its opening "get ready": only then is there something to keep.
    private var exerciseBegun = false

    /// The phone's latest word about the session, when the phone leads it; nil for a session of
    /// the watch's own.
    private var led: PhoneLiveSession?

    /// When a led session ran out by the watch's clock with the phone's word of its end still to come.
    private var ranOutAt: Date?

    /// True once the phone is not waited for any more: it leads another session now.
    private var leftByThePhone = false

    /// True once the tap of the session's end has been played.
    private var finishPlayed = false

    /// A led session may begin with no screen at all: the phone wakes the app, and the wrist may
    /// be down. The taps have to come all the same, so such a session ticks by itself as well.
    private var heartbeat: Timer?

    init(timeline: WorkoutTimeline, name: String, planDay: PhonePlanDay?, builtWorkout: PhoneBuiltWorkout?,
         withHealth: Bool) throws {
        // Counted by a clock nobody sets (the owner's word, 2026-12-11: the timer freezes and
        // comes back). The watch's time of day is corrected from the phone now and then, and the
        // engine holds a session where it was for as long as the time of day is behind it.
        let clock = SteadyClock()
        let engine = try WorkoutSessionEngine(timeline: timeline, now: clock.now)
        self.clock = clock
        self.engine = engine
        self.timeline = timeline
        self.name = name
        self.id = UUID()
        self.planDay = planDay
        self.builtWorkout = builtWorkout
        self.withHealth = withHealth
        self.state = engine.state()
    }

    /// A session the phone leads, as the phone's word describes it: every stretch of it comes with
    /// the word, so the watch builds nothing of its own.
    init(following live: PhoneLiveSession, withHealth: Bool) throws {
        let clock = SteadyClock()
        let engine = try WorkoutSessionEngine(timeline: live.timeline, now: clock.now)
        self.clock = clock
        self.engine = engine
        self.timeline = live.timeline
        self.name = live.name
        self.id = live.id
        self.planDay = nil
        self.builtWorkout = nil
        self.withHealth = withHealth
        self.led = live
        self.state = engine.state()
    }

    deinit {
        heartbeat?.invalidate()
    }

    var isPaused: Bool {
        state.phase == .paused
    }

    /// True for a session the phone leads.
    var isLed: Bool {
        led != nil
    }

    /// True for the session the phone leads under this id.
    func isLed(by id: UUID) -> Bool {
        led?.id == id
    }

    func start() {
        if let live = led {
            // Where the phone said, and as far on as the word was on its way. No beeps are made
            // ready: a session the phone leads sounds on the phone.
            engine.follow(position: live.position(at: Date()), paused: live.paused)
            heartbeat = Timer.scheduledTimer(withTimeInterval: SessionModel.heartbeatEvery, repeats: true) { [weak self] _ in
                self?.tick(visible: false)
            }
        } else {
            engine.start()
            beeper.prepare()
        }

        if withHealth, let started = HealthSession(startingAt: Date()) {
            started.onVitals = { [weak self] vitals in
                self?.vitals = vitals
            }
            health = started
            if let live = led {
                if live.paused {
                    started.pause()
                }

                // From here the workout in Health is the watch's to write, and the phone is told so.
                PhoneLink.shared.say(following: live.id)
            }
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
            finishPlayed = finishPlayed || cue.kind == .finished
            if led == nil, let beep = WorkoutCueScript.beep(for: cue, in: timeline) {
                beeper.play(beep)
            }
        }

        let reading = engine.state()
        exerciseBegun = exerciseBegun || reading.exerciseBegun
        if visible ? reading != state : !reading.looksAlike(state) {
            stateReadAt = Date()
            state = reading
        }

        if result == nil, let ended = engine.result, !waitsForThePhone() {
            result = ended
            close(ended)
        }
    }

    /// True while a led session that ran out by the watch's clock gives the phone a moment to say
    /// how it ended. The two clocks reach the end together, give or take the way between them.
    private func waitsForThePhone() -> Bool {
        guard let live = led, live.ended == nil, !leftByThePhone else {
            return false
        }

        guard let ranOut = ranOutAt else {
            ranOutAt = clock.now()
            // The session closes when the moment is over, with a screen ticking or without.
            DispatchQueue.main.asyncAfter(deadline: .now() + SessionModel.patienceForThePhone + 0.1) {
                self.tick(visible: false)
            }
            return true
        }

        return clock.now().timeIntervalSince(ranOut) < SessionModel.patienceForThePhone
    }

    /// The session is over: the workout of Health is closed, and the record of the session is kept
    /// for the phone (spec 22, D12). It is kept at once, with what was measured so far, so that
    /// nothing is lost if the app is closed here; Health gives its final numbers a moment later,
    /// and the record goes with those. The screen may be gone by then, so nothing below needs it.
    private func close(_ ended: WorkoutSessionResult) {
        heartbeat?.invalidate()
        heartbeat = nil

        if let live = led {
            closeLed(ended, keeps: live.ended?.keeps ?? WorkoutHealthRules.keepsWorkout(ended))
            return
        }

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

        health.end(at: ended.endedAt, keepingWorkout: WorkoutHealthRules.keepsWorkout(ended)) { last, _ in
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

    /// A session the phone led is over. Its record is the phone's own; what goes to the phone is
    /// what the watch measured and whether the watch's Health holds the workout now: the phone
    /// left the writing to the watch, and writes the workout itself only when told that the watch
    /// did not. Nothing is said before Health has answered: a guess either way could leave the
    /// workout in Health twice, or the phone sure of a workout that is not there.
    private func closeLed(_ ended: WorkoutSessionResult, keeps: Bool) {
        guard let health = health else {
            return
        }

        let id = self.id
        let soFar = vitals
        health.end(at: ended.endedAt, keepingWorkout: keeps) { last, saved in
            PhoneLink.shared.keep(WatchVitalsMessage(
                id: id,
                averageHeartRate: last?.averageHeartRate ?? soFar.averageHeartRate,
                activeCalories: last?.activeCalories ?? soFar.activeCalories,
                saved: saved))
            PhoneLink.shared.send()
        }
    }

    // MARK: A session the phone leads

    /// The phone's next word about the session: where it stands now, or how it ended. A word that
    /// is not newer than the last one heard is passed over: each comes two ways.
    func follow(_ live: PhoneLiveSession) {
        guard let last = led, live.id == last.id, live.sequence > last.sequence, last.ended == nil,
              result == nil else {
            return
        }

        led = live
        if let ended = live.result {
            engine.end(with: ended)
            // A session that ran to its end on the phone a moment before it did here: the tap of
            // the end is owed all the same.
            if ended.completed && !ended.endedEarly && !finishPlayed {
                finishPlayed = true
                Haptics.play(.finish)
            }
            tick()
            return
        }

        // Ran out here already: the phone's word of the end is what is waited for.
        guard engine.result == nil else {
            return
        }

        let wasPaused = engine.phase == .paused
        engine.follow(position: live.position(at: Date()), paused: live.paused)
        if live.paused && !wasPaused {
            health?.pause()
        } else if !live.paused && wasPaused {
            health?.resume()
        }
        tick()
    }

    /// The phone leads another session now, so the one followed here is over there and the word
    /// of its end was missed: it ends here, by the watch's own count.
    func endOnItsOwn() {
        guard led != nil, result == nil else {
            return
        }

        leftByThePhone = true
        engine.finish()
        tick()
    }

    /// A tap on the wrist in a session the phone leads goes to the phone, which acts on it and
    /// says where the session stands then; nothing changes here before that. A phone that cannot
    /// hear is answered with the tap of a refusal.
    private func ask(_ word: String) {
        guard result == nil, engine.result == nil else {
            return
        }

        PhoneLink.shared.command(word, for: id) {
            Haptics.refused()
        }
    }

    // MARK: The taps on the screen

    func togglePause() {
        if led != nil {
            ask(engine.phase == .paused ? "resume" : "pause")
            return
        }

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
        if led != nil {
            ask("skip")
            return
        }

        engine.skipSegment()
        tick()
    }

    /// Ends the session here and keeps it as done.
    func finish() {
        if led != nil {
            ask("finish")
            return
        }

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
