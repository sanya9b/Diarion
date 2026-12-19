import Combine
import Foundation
import DiarionWatchCore

/// What the watch app keeps between its screens: the catalogue, the level the person trains at,
/// what they said about Health and the session being done. Used from the main thread only.
///
/// There is one, made when the app is launched, with a screen or without: the phone wakes the app
/// for a workout begun there (spec 22, R17), and the line to the phone has to be open then.
final class AppModel: ObservableObject {
    static let shared = AppModel()

    /// How long after its end a session the phone led still shows its summary here. A watch app
    /// opened in the evening has nothing to say about the morning's workout on the phone.
    private static let summaryStaysFor: TimeInterval = 600

    private static let levelKey = "workout.level"
    private static let healthKey = "workout.health"
    private static let phoneKey = "phone.state"
    private static let planDoneKey = "plan.done"

    /// Nil when the catalogue could not be read. The build checks that the file is in the bundle.
    let library: WorkoutLibrary?

    /// The films of the exercises, as the phone drew and sent them (spec 22, D12): shown where
    /// the watch cannot draw the figure itself.
    let poses = PoseShelf()

    /// The figure the watch draws itself (spec 22, D12; the owner's word, 2026-12-11: the films
    /// jerked). Nil until its model has been read, a moment after the launch, and for good when
    /// the model is not in the bundle or does not read.
    @Published private(set) var figure: FigureStage?

    /// What the phone last said (spec 22, R15): the level, the app's language, which workouts may be
    /// started, the workouts from the builder and the plan's next day. Kept, so that the watch knows
    /// it with the phone away; nil until the phone has spoken.
    @Published private(set) var phone: PhoneState? = AppModel.keptPhoneState()

    /// The day of the plan done on this watch that the phone has not counted yet, by its mark. The
    /// record may be on its way for hours, and the same day must not be offered twice meanwhile; the
    /// mark is forgotten when the phone names another day.
    @Published private(set) var donePlanDay: String? = AppModel.keptPlanDone() {
        didSet {
            UserDefaults.standard.set(donePlanDay, forKey: AppModel.planDoneKey)
        }
    }

    /// The level of the next session. It starts where the phone app starts, at the first one, follows
    /// the phone when the level is changed there, and is kept on the watch.
    @Published var level: WorkoutLevel = AppModel.keptLevel() {
        didSet {
            UserDefaults.standard.set(level.rawValue, forKey: AppModel.levelKey)
        }
    }

    /// What the person said about Health (spec 22, R16). Until they say yes on the app's own screen
    /// the system is not asked and nothing is written (AC10).
    @Published var health: HealthConsent = AppModel.keptHealth() {
        didSet {
            UserDefaults.standard.set(health.rawValue, forKey: AppModel.healthKey)
        }
    }

    /// The programs opened on top of the list, by id; empty on the list itself.
    @Published var path: [String] = []

    /// The session being done; nil while the person is choosing.
    @Published private(set) var session: SessionModel? = nil

    private init() {
        library = try? WorkoutLibrary()
        WatchText.language = phone?.appLanguage
        // Records of sessions that the phone has not got yet go as soon as the line is open, and
        // what the phone has to say comes in.
        PhoneLink.shared.onState = { [weak self] state in
            self?.take(state)
        }
        PhoneLink.shared.onPoses = { [weak self] file in
            self?.takePoses(at: file)
        }
        PhoneLink.shared.onLive = { [weak self] live in
            self?.take(live)
        }
        PhoneLink.shared.say(posesHeld: poses.packName)
        PhoneLink.shared.open()
        raiseTheFigure()
        #if targetEnvironment(simulator)
        openScreenAskedFor()
        #endif
    }

    /// Reads the figure's model and builds its stage, off the main thread: three megabytes of
    /// model are a moment's work, and the list of programs should not wait for it.
    private func raiseTheFigure() {
        guard let catalog = library?.catalog else {
            return
        }

        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let stage = FigureStage.raise(for: catalog)
            DispatchQueue.main.async {
                self?.figure = stage
            }
        }
    }

    private static func keptLevel() -> WorkoutLevel {
        UserDefaults.standard.string(forKey: levelKey).flatMap { WorkoutLevel(rawValue: $0) } ?? .beginner
    }

    private static func keptHealth() -> HealthConsent {
        UserDefaults.standard.string(forKey: healthKey).flatMap { HealthConsent(rawValue: $0) } ?? .notAsked
    }

    private static func keptPhoneState() -> PhoneState? {
        UserDefaults.standard.string(forKey: phoneKey).flatMap { PhoneState.read($0) }
    }

    private static func keptPlanDone() -> String? {
        UserDefaults.standard.string(forKey: planDoneKey)
    }

    /// Which workouts may be started: the phone's rule (spec 22, D14). A watch the phone has not
    /// spoken to yet locks nothing.
    var access: WorkoutAccessRule {
        phone?.accessRule ?? .open
    }

    /// The phone has spoken: the watch follows it in the level and the language, and keeps what was
    /// said for the time the phone is away.
    func take(_ state: PhoneState) {
        guard state != phone else {
            return
        }

        level = state.levelToTrainAt(after: phone, onTheWatch: level)
        WatchText.language = state.appLanguage
        let stillDone = state.planDayStillDone(donePlanDay)
        if stillDone != donePlanDay {
            donePlanDay = stillDone
        }
        phone = state
        if let data = try? JSONEncoder().encode(state), let json = String(data: data, encoding: .utf8) {
            UserDefaults.standard.set(json, forKey: AppModel.phoneKey)
        }
    }

    /// A pack of poses has come from the phone: it takes the place of the one held, and the phone is
    /// told which pack the watch holds now.
    private func takePoses(at file: URL) {
        if poses.take(fileAt: file) {
            objectWillChange.send()
        }
        PhoneLink.shared.say(posesHeld: poses.packName)
    }

    /// The workouts from the phone app's builder that this watch can do as written, in the phone's order.
    var builtWorkouts: [WorkoutDefinition] {
        guard let catalog = library?.catalog, let said = phone else {
            return []
        }

        return said.builtDefinitions(in: catalog)
    }

    /// The workout of the plan's day that waits to be done now; nil when no day does, or when this
    /// watch has done it already.
    var planWorkout: WorkoutDefinition? {
        guard let day = phone?.planDayDue(on: Date(), doneOnTheWatch: donePlanDay) else {
            return nil
        }

        return library?.catalog.findWorkout(day.workoutId)
    }

    /// A workout by the id it is opened and run under: one of the catalogue, or one from the builder.
    func workout(withId id: String) -> WorkoutDefinition? {
        if let shipped = library?.catalog.findWorkout(id) {
            return shipped
        }

        return builtWorkouts.first(where: { $0.id == id })
    }

    /// The name of a workout: the person's own for one from the builder, the dictionary's otherwise.
    func name(of workoutId: String) -> String {
        phone?.builtWorkout(for: workoutId)?.name ?? WatchText.workout(workoutId)
    }

    /// True when the app's own screen about Health has to come before a start.
    var asksAboutHealth: Bool {
        WorkoutHealthRules.asksBeforeStart(consent: health, healthAvailable: HealthSession.isAvailable)
    }

    /// The person said yes on the app's screen: the system's own sheet follows, and then `done`.
    func allowHealth(then done: @escaping () -> Void) {
        health = .allowed
        HealthSession.askForAccess(done)
    }

    func start(_ workout: WorkoutDefinition) {
        guard session == nil,
              access.start(of: workout) == .allowed,
              let timeline = library?.timeline(of: workout, level: level),
              let started = try? SessionModel(
                  timeline: timeline,
                  name: name(of: workout.id),
                  planDay: phone?.planDay(doneBy: workout.id, on: Date(), doneOnTheWatch: donePlanDay),
                  builtWorkout: phone?.builtWorkout(for: workout.id),
                  withHealth: WorkoutHealthRules.usesHealth(consent: health, healthAvailable: HealthSession.isAvailable)) else {
            return
        }

        // A day of the plan done here is not offered again while its record is on the way to the phone.
        started.onPlanDayDone = { [weak self] day in
            self?.donePlanDay = day.mark
        }
        session = started
        started.start()
    }

    /// Leaves the session's screens for the list of programs.
    func close() {
        session = nil
        path = []
    }

    // MARK: A session the phone leads (spec 22, R17)

    /// The phone's word about a session it leads (the owner's word, 2026-12-19: a workout started
    /// on the phone is seen on the watch). One that goes on is followed here from where it stands;
    /// one followed already is moved to where the phone says, or ended as the phone says. A session
    /// of the watch's own is never given up for the phone's.
    func take(_ live: PhoneLiveSession) {
        if let current = session, current.isLed(by: live.id) {
            current.follow(live)
            // Broken off on the phone, or over long ago: there is nothing to show for it here.
            if let ended = current.result,
               !ended.completed || Date().timeIntervalSince(ended.endedAt) > AppModel.summaryStaysFor {
                close()
            }
            return
        }

        guard live.isGoingOn(at: Date()) else {
            return
        }

        if let current = session, current.result == nil {
            guard current.isLed else {
                return
            }

            // The phone leads another session now: the one followed is over there.
            current.endOnItsOwn()
        }

        guard let started = try? SessionModel(
            following: live,
            withHealth: WorkoutHealthRules.usesHealth(consent: health, healthAvailable: HealthSession.isAvailable)) else {
            return
        }

        path = []
        session = started
        started.start()
    }

    /// The phone has woken the app for a workout begun there. Where that session stands lies with
    /// the system already, or comes in a moment by itself; this looks at what is there.
    func lookForTheSessionOfThePhone() {
        PhoneLink.shared.readAgain()
    }
}

#if targetEnvironment(simulator)
extension AppModel {
    /// For the screens CI shoots on a simulator (scripts/watch-screens.sh): there is no Mac on the
    /// team, and this is the only look at the watch's screens before a watch. `-screen <name>` at
    /// launch opens a program at that point, the first one or the one `-program <n>` counts to;
    /// `-skips <n>` moves a session that many stretches further; `-phoneAccess <word>`,
    /// `-phoneLanguage <code>`, `-phonePlan <workout id>` and `-phoneBuilt 1` stand for what a phone
    /// would have said, for this run only; `-own 1` opens the first workout from the builder in the
    /// program's place; `-screen led` and `-screen led-paused` show a session the phone leads, as
    /// its word would have brought it. Never compiled for a watch.
    func openScreenAskedFor() {
        var said: [String] = []
        if let access = UserDefaults.standard.string(forKey: "phoneAccess") {
            said.append("\"access\":\"" + access + "\"")
        }
        if let language = UserDefaults.standard.string(forKey: "phoneLanguage") {
            said.append("\"language\":\"" + language + "\"")
        }
        if let planned = UserDefaults.standard.string(forKey: "phonePlan") {
            said.append("\"plan\":{\"runId\":\"5b1e7c94-2f6a-4d08-b3c1-9a7e0d2f4c66\",\"dayIndex\":4,"
                + "\"workoutId\":\"" + planned + "\",\"dueFrom\":\"2026-01-01\"}")
        }
        if UserDefaults.standard.bool(forKey: "phoneBuilt") {
            said.append("\"customWorkouts\":["
                + "{\"id\":\"3d5f9a10-7c2e-4b61-9e0a-4f1b8c2d6e73\",\"definitionId\":\"custom-3d5f9a107c2e4b619e0a4f1b8c2d6e73\","
                + "\"name\":\"Ранкове\",\"exercises\":[\"jumping-jacks\",\"squat\",\"plank\"],\"workSeconds\":40,\"restSeconds\":15},"
                + "{\"id\":\"a84c1e52-0b9d-4f37-8a26-c5d7e9f01b24\",\"definitionId\":\"custom-a84c1e520b9d4f378a26c5d7e9f01b24\","
                + "\"name\":\"Після роботи, без відпочинку\",\"exercises\":[\"push-up\",\"squat\",\"push-up\"],\"workSeconds\":20,\"restSeconds\":0}]")
        }
        if !said.isEmpty,
           let state = PhoneState.read("{\"kind\":\"phone-state\",\"version\":1," + said.joined(separator: ",") + "}") {
            // Not kept: the next launch of the simulator shoots another screen.
            WatchText.language = state.appLanguage
            phone = state
        }

        guard let screen = UserDefaults.standard.string(forKey: "screen"),
              let programs = library?.programs, !programs.isEmpty else {
            return
        }

        var workout = programs[min(max(0, UserDefaults.standard.integer(forKey: "program")), programs.count - 1)]
        if UserDefaults.standard.bool(forKey: "own"), let own = builtWorkouts.first {
            workout = own
        }

        switch screen {
        case "start", "consent":
            path = [workout.id]
        case "led", "led-paused":
            if let live = PhoneLiveSession.read(AppModel.wordOfAPhone(paused: screen == "led-paused")) {
                take(live)
            }
        case "session", "paused", "controls", "summary", "vitals", "vitals-summary":
            start(workout)
            // Past the "get ready", then as far as asked.
            for _ in 0...max(0, UserDefaults.standard.integer(forKey: "skips")) {
                session?.skip()
            }
            if screen.hasPrefix("vitals") {
                session?.showVitals(WorkoutVitals(heartRate: 128, averageHeartRate: 121, activeCalories: 54))
            }
            if screen == "paused" {
                session?.togglePause()
            }
            if screen.hasSuffix("summary") {
                session?.finish()
            }
        default:
            break
        }
    }

    /// What a phone says of a session it began fourteen seconds ago: three exercises of the first
    /// program, the first of them just begun.
    private static func wordOfAPhone(paused: Bool) -> String {
        let now = Int64(Date().timeIntervalSince1970 * 1000)
        let began = now - 14_000
        let times: String = "\"startedAt\":\(began),\"at\":\(now),\"position\":14,\"paused\":\(paused),"
        let parts: [String] = [
            "{\"kind\":\"live-session\",\"version\":1,\"id\":\"0b6d3f52-8c1e-4a97-b5d4-2e9f7a1c6d30\",\"seq\":1,",
            "\"name\":\"Класичне коло\",\"workoutId\":\"classic-circuit\",\"level\":\"Beginner\",",
            times,
            "\"circuitExercises\":3,\"segments\":[",
            "{\"kind\":\"Prepare\",\"part\":\"Circuit\",\"exercise\":\"jumping-jacks\",\"seconds\":10},",
            "{\"kind\":\"Work\",\"part\":\"Circuit\",\"exercise\":\"jumping-jacks\",\"seconds\":30},",
            "{\"kind\":\"Rest\",\"part\":\"Circuit\",\"exercise\":\"squat\",\"seconds\":10},",
            "{\"kind\":\"Work\",\"part\":\"Circuit\",\"exercise\":\"squat\",\"seconds\":30},",
            "{\"kind\":\"Rest\",\"part\":\"Circuit\",\"exercise\":\"plank\",\"seconds\":10},",
            "{\"kind\":\"Work\",\"part\":\"Circuit\",\"exercise\":\"plank\",\"seconds\":30}]}"
        ]
        return parts.joined()
    }
}
#endif
