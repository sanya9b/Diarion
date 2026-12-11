import Combine
import SwiftUI
import UIKit
import DiarionWatchCore

/// A session being done: the countdown in the middle, the controls one swipe to the left, as in the
/// watch's own workout app; and the summary once the session has ended.
struct SessionScreen: View {
    private static let controlsPage = 0
    private static let progressPage = 1

    /// How far into a stretch the film of the exercise after it is cut. Not at the very start:
    /// the film on the dial has only just begun to run then.
    private static let secondsBeforeTheNextFilm: Double = 3

    @EnvironmentObject private var app: AppModel
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.isLuminanceReduced) private var isLuminanceReduced
    @ObservedObject var session: SessionModel

    @State private var page = SessionScreen.firstPage
    @State private var askingToEnd = false

    private static var firstPage: Int {
        #if targetEnvironment(simulator)
        // For the screens CI shoots on a simulator; see AppModel.openScreenAskedFor().
        if UserDefaults.standard.string(forKey: "screen") == "controls" {
            return controlsPage
        }
        #endif
        return progressPage
    }

    /// The screen only asks to be redrawn; the engine counts by the clock.
    private let ticks = Timer.publish(every: 0.1, on: .main, in: .common).autoconnect()

    var body: some View {
        content
            .onReceive(ticks) { _ in
                session.tick(visible: scenePhase == .active)
                prepareTheFilmThatComes()
            }
            .onChange(of: isLuminanceReduced) { _, dimmed in
                // As in the watch's own workout app: a dimmed screen shows the countdown, not
                // the buttons one swipe away from it.
                if dimmed {
                    page = SessionScreen.progressPage
                }
            }
    }

    /// True while the wrist is down or the screen is covered (the owner's word, 2026-12-11: the
    /// watch should not go dark in a workout). No app can hold the screen of a watch lit. What
    /// the system gives a workout is a dimmed screen that it draws about once a second; the dial
    /// then shows one pose of the exercise a second, where a film would stand still.
    private var isQuiet: Bool {
        #if targetEnvironment(simulator)
        // For the screens CI shoots: `-dimmed 1` at launch shows the dial as a dimmed screen has it.
        if UserDefaults.standard.bool(forKey: "dimmed") {
            return true
        }
        #endif
        return scenePhase != .active || isLuminanceReduced
    }

    /// A few seconds into a stretch, has the film of the exercise after this one cut, so that it
    /// stands ready when its turn comes. Not where the watch draws the figure itself: no film is
    /// shown there.
    private func prepareTheFilmThatComes() {
        let state = session.state
        guard session.result == nil,
              state.segmentElapsedSeconds >= SessionScreen.secondsBeforeTheNextFilm,
              let next = state.nextExerciseId,
              app.figure?.movement(of: next) == nil else {
            return
        }

        app.poses.prepare(next)
    }

    /// The film of an exercise, where the watch does not draw the figure itself: the films are
    /// what is left to show when the figure's model could not be read, and cutting one is work
    /// and memory the live figure does not need.
    private func film(of exerciseId: String) -> ShelfPicture? {
        app.figure?.movement(of: exerciseId) == nil ? app.poses.picture(of: exerciseId) : nil
    }

    @ViewBuilder
    private var content: some View {
        if let result = session.result {
            SessionSummaryView(name: session.name, result: result, vitals: session.vitals) {
                app.close()
            }
        } else {
            TabView(selection: $page) {
                SessionControlsView(
                    isPaused: session.isPaused,
                    onPause: {
                        session.togglePause()
                        page = SessionScreen.progressPage
                    },
                    onSkip: {
                        session.skip()
                        page = SessionScreen.progressPage
                    },
                    onEnd: {
                        askingToEnd = true
                    })
                    .tag(SessionScreen.controlsPage)

                SessionProgressView(
                    timeline: session.timeline, state: session.state, readAt: session.stateReadAt,
                    heartRate: session.vitals.heartRate,
                    stage: app.figure,
                    picture: session.state.segment.flatMap { film(of: $0.exerciseId) },
                    quiet: isQuiet)
                    .tag(SessionScreen.progressPage)
            }
            .confirmationDialog(
                WatchText.string("WorkoutSessionEndTitle"),
                isPresented: $askingToEnd,
                titleVisibility: .visible
            ) {
                Button(WatchText.string("WorkoutSessionEndFinish")) {
                    session.finish()
                }
                Button(WatchText.string("WorkoutSessionEndCancel"), role: .cancel) {
                }
            }
        }
    }
}

/// The current stretch of the session, and what it is (spec 22, D12; the owner's word, 2026-12-10,
/// after build 66). A dial: the ring of the countdown, and inside it the figure doing the exercise
/// from the first second of the stretch; in a rest, the exercise that comes. For the last three
/// seconds the figure is taken away and the dial counts them in the accent, a third of the ring
/// going out with each. The figure is drawn by the watch itself, from the phone app's own model
/// (`FigureStage`; the owner's word, 2026-12-11: the films jerked). Where the model could not be
/// read the films stand in: those that ship with the app, or the person's own figure once the
/// phone has sent it (`PoseShelf`). For an exercise with neither the seconds stand inside the
/// ring; with a still pose from a pack of an early build the ring makes room for it, as it did then.
struct SessionProgressView: View {
    /// How much of the ring's width the figure takes. Its frame is a square, and the ring's inside
    /// is a circle: at this size the corners of the frame, where a figure seldom reaches, are cut.
    private static let figureScale: CGFloat = 0.82

    /// How often the film is drawn at most. Thirty times a second flows, and spares the battery
    /// what sixty would cost.
    private static let filmStep: TimeInterval = 1.0 / 30

    /// How long a film runs on past the last reading of the session at most. The readings come
    /// ten times a second; where they have stopped, the film does not run away from the countdown.
    private static let longestRunOn: TimeInterval = 1.5

    let timeline: WorkoutTimeline
    let state: WorkoutSessionState
    /// When `state` was read: the film runs on from there between two readings.
    let readAt: Date
    /// Beats a minute, when Health measures them.
    let heartRate: Double?
    /// The figure the watch draws itself; nil until its model has been read, and when it could
    /// not be.
    let stage: FigureStage?
    /// What the shelf has of the exercise the stretch names; nil when it has nothing, and when
    /// the stage shows the exercise.
    let picture: ShelfPicture?
    /// True while the screen is dimmed or covered: the system draws it about once a second then,
    /// and the dial shows a pose a second in the film's place.
    let quiet: Bool

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        VStack(spacing: 2) {
            top
                .opacity(state.phase == .paused ? 0.45 : 1)

            Text(title)
                .font(.headline)
                .lineLimit(2)
                .minimumScaleFactor(0.7)
                .multilineTextAlignment(.center)

            Text(note)
                .font(.footnote)
                .foregroundStyle(Brand.ocean)
                .lineLimit(1)
                .minimumScaleFactor(0.7)
        }
        .frame(maxWidth: .infinity)
        .overlay(alignment: .topLeading) {
            // In the corner the ring leaves free, opposite the system's clock.
            if let heartRate {
                HStack(spacing: 2) {
                    Image(systemName: "heart.fill")
                        .font(.system(size: 11))
                    Text(String(Int(heartRate.rounded())))
                        .font(.footnote)
                        .monospacedDigit()
                }
                .foregroundStyle(Brand.ocean)
                .padding(.leading, 4)
            }
        }
    }

    /// What stands over the name: the dial, alone or beside a still pose.
    @ViewBuilder
    private var top: some View {
        if let stage, let movement = state.segment.flatMap({ stage.movement(of: $0.exerciseId) }) {
            dial(film: nil, live: (stage, movement), small: false)
        } else {
            switch picture {
            case .film(let film)?:
                dial(film: film, live: nil, small: false)
            case .still(let pose)?:
                HStack(spacing: 6) {
                    dial(film: nil, live: nil, small: true)
                    square(of: pose, mirrored: false)
                }
            case .none:
                dial(film: nil, live: nil, small: false)
            }
        }
    }

    /// The digit of the last count, 3, 2 or 1; nil before it.
    private var finalCount: Int? {
        #if targetEnvironment(simulator)
        // For the screens CI shoots: `-final 2` holds the count at two. A screenshot cannot wait
        // for the right second.
        if SessionProgressView.shownFinalCount > 0 {
            return min(StretchFace.finalSeconds, SessionProgressView.shownFinalCount)
        }
        #endif

        guard let segment = state.segment else {
            return nil
        }
        if case .finalCount(let count) = StretchFace.at(
            elapsed: state.segmentElapsedSeconds, remaining: state.segmentRemainingSeconds, of: segment.durationSeconds) {
            return count
        }
        return nil
    }

    /// How far into the film the dial is; nil when the seconds stand inside the ring instead: in
    /// the last count, and all through a pause, when a person wants to see how much is left.
    private var filmTime: Double? {
        guard state.phase != .paused, finalCount == nil else {
            return nil
        }

        #if targetEnvironment(simulator)
        // For the screens CI shoots: the film held at the moment asked for, wherever the clock is.
        if PoseShelf.heldFilmTime > 0 {
            return PoseShelf.heldFilmTime
        }
        #endif

        return max(0, state.segmentElapsedSeconds)
    }

    /// The ring of the countdown and what stands inside it: the figure the watch draws, or a
    /// film of it, or the seconds.
    private func dial(film: ShelfFilm?, live: (stage: FigureStage, movement: FigureStage.Movement)?,
                      small: Bool) -> some View {
        let width: CGFloat = small ? 5 : 6
        let count = finalCount
        let time = film == nil && live == nil ? nil : filmTime

        return ZStack {
            ring(width: width, count: count)

            // The figure and the digits change into one another gently. The ring does not: its
            // steps are steps.
            ZStack {
                if let live {
                    // The stage stays where it is all through the session and is only hidden for
                    // the digits: a picture taken down and put up again at every stretch would
                    // be made anew each time.
                    alive(live.stage, doing: live.movement, shown: time != nil, inside: width)
                    if time == nil {
                        digits(count: count, small: small)
                            .transition(.opacity)
                    }
                } else if let film, let time {
                    figure(film, at: time, inside: width)
                        .transition(.opacity)
                } else {
                    digits(count: count, small: small)
                        .transition(.opacity)
                }
            }
            .animation(.easeOut(duration: 0.25), value: time != nil)
        }
        .padding(small ? 4 : 5)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(secondsLeft))
    }

    /// The ring. Before the last count it empties as the stretch runs. In the count it is three
    /// arcs in the accent, and one goes out with each second: the same way round as it emptied.
    @ViewBuilder
    private func ring(width: CGFloat, count: Int?) -> some View {
        if let count {
            ZStack {
                ForEach(0..<StretchFace.finalSeconds, id: \.self) { step in
                    Circle()
                        .trim(from: (Double(step) + 0.035) / 3, to: (Double(step) + 0.965) / 3)
                        .stroke(step < count ? Brand.coral : Brand.midnight,
                                style: StrokeStyle(lineWidth: width, lineCap: .butt))
                }
            }
            .rotationEffect(.degrees(-90))
        } else {
            ZStack {
                Circle()
                    .stroke(Brand.midnight, lineWidth: width)
                Circle()
                    .trim(from: 0, to: remainingShare)
                    .stroke(isWork ? Brand.earth : Brand.ocean, style: StrokeStyle(lineWidth: width, lineCap: .round))
                    .rotationEffect(.degrees(-90))
            }
        }
    }

    /// The seconds inside the ring; in the last count, its digit in the accent.
    private func digits(count: Int?, small: Bool) -> some View {
        Text(count.map { String($0) } ?? secondsLeft)
            .font(.system(size: small ? 26 : (count == nil ? 38 : 46), weight: .semibold, design: .rounded))
            .monospacedDigit()
            .foregroundStyle(count == nil ? Color.primary : Brand.coral)
    }

    /// The figure the watch draws itself, inside the ring (the owner's word, 2026-12-11: the
    /// films jerked). It moves at every frame the screen draws. The other side of a two-sided
    /// exercise is the same picture mirrored, as on the phone. A person who asked for less motion
    /// sees the telling moment of the movement, still; a dimmed dial, one pose of it a second.
    private func alive(_ stage: FigureStage, doing movement: FigureStage.Movement, shown: Bool,
                       inside width: CGFloat) -> some View {
        let held = heldShare(of: movement, on: stage)
        return GeometryReader { space in
            let side = min(space.size.width, space.size.height) * SessionProgressView.figureScale
            LiveFigure(
                stage: stage,
                request: FigureStage.Request(movement: movement, held: held),
                running: shown && held == nil)
                .equatable()
                .frame(width: side, height: side)
                .scaleEffect(x: isMirrored ? -1 : 1, y: 1)
                .position(x: space.size.width / 2, y: space.size.height / 2)
        }
        .clipShape(Circle().inset(by: width + 2))
        .opacity(shown ? 1 : 0)
    }

    /// The share of its movement the live figure stands still at; nil while it runs.
    private func heldShare(of movement: FigureStage.Movement, on stage: FigureStage) -> Double? {
        #if targetEnvironment(simulator)
        // For the screens CI shoots: the movement held at the moment asked for, as a film is.
        if PoseShelf.heldFilmTime > 0 {
            let seconds = stage.seconds(of: movement)
            return seconds > 0 ? PoseShelf.heldFilmTime.truncatingRemainder(dividingBy: seconds) / seconds : 0
        }
        #endif

        if reduceMotion {
            return movement.poster
        }
        if quiet {
            return FigureStill.quietShare(
                inSecond: Int(max(0, state.segmentElapsedSeconds)),
                lasting: stage.seconds(of: movement), poster: movement.poster)
        }
        return nil
    }

    /// True for the second side of an exercise done one side at a time.
    private var isMirrored: Bool {
        #if targetEnvironment(simulator)
        // For the screens CI shoots: `-mirrored 1` at launch shows the second side at once.
        if UserDefaults.standard.bool(forKey: "mirrored") {
            return true
        }
        #endif
        return state.isSecondSide
    }

    /// A film of the figure doing the exercise, inside the ring: what is shown where the watch
    /// cannot draw the figure itself. The other side of a two-sided exercise is the same film
    /// mirrored. A person who asked for less motion sees the telling moment of it, still.
    private func figure(_ film: ShelfFilm, at time: Double, inside width: CGFloat) -> some View {
        let scale = SessionProgressView.figureScale
        return moving(film, from: time)
            .scaleEffect(x: state.isSecondSide ? -scale : scale, y: scale)
            .clipShape(Circle().inset(by: width + 2))
    }

    /// The film in motion (the owner's word, 2026-12-11, after build 69: the animation on the
    /// watch lagged badly). The session is read ten times a second, and a film turned over only
    /// then steps; so the screen's own clock runs the film on from the last reading, thirty times
    /// a second, and each frame is shown through the one before it.
    @ViewBuilder
    private func moving(_ film: ShelfFilm, from time: Double) -> some View {
        if reduceMotion {
            cell(film.still)
        } else if quiet {
            cell(film.quiet(inSecond: Int(time)))
        } else if isFilmHeld {
            blend(film, at: time)
        } else {
            TimelineView(.animation(minimumInterval: SessionProgressView.filmStep)) { clock in
                blend(film, at: time + SessionProgressView.runOn(since: readAt, at: clock.date))
            }
        }
    }

    /// Two frames of the film: the one that is on, and over it the one that comes, as far in as
    /// the film has come from the first to the second.
    private func blend(_ film: ShelfFilm, at time: Double) -> some View {
        let moment = film.moment(at: time)
        return ZStack {
            cell(moment.on)
            cell(moment.next)
                .opacity(moment.share)
        }
    }

    /// One frame, as large as the dial lets it be.
    private func cell(_ image: UIImage) -> some View {
        Image(uiImage: image)
            .resizable()
            .scaledToFit()
    }

    /// How long ago the session was read, as far as a film may run on from there.
    private static func runOn(since readAt: Date, at moment: Date) -> Double {
        min(longestRunOn, max(0, moment.timeIntervalSince(readAt)))
    }

    /// True where the film is held at one moment for a screenshot: on a simulator, when asked.
    private var isFilmHeld: Bool {
        #if targetEnvironment(simulator)
        return PoseShelf.heldFilmTime > 0
        #else
        return false
        #endif
    }

    /// A square of its own, whatever the picture's shape.
    private func square(of image: UIImage, mirrored: Bool) -> some View {
        Color.black
            .aspectRatio(1, contentMode: .fit)
            .overlay {
                Image(uiImage: image)
                    .resizable()
                    .scaledToFit()
                    .scaleEffect(x: mirrored ? -1 : 1, y: 1)
            }
            .clipShape(RoundedRectangle(cornerRadius: 12))
    }

    private var isWork: Bool {
        state.segment?.kind == .work
    }

    /// How much of the stretch is left, from one down to nothing: the ring empties as it runs.
    private var remainingShare: Double {
        guard let segment = state.segment, segment.durationSeconds > 0 else {
            return 0
        }
        return min(1, max(0, state.segmentRemainingSeconds / Double(segment.durationSeconds)))
    }

    private var secondsLeft: String {
        String(Int(max(0, state.segmentRemainingSeconds).rounded(.up)))
    }

    #if targetEnvironment(simulator)
    /// `-final 3` at launch: the last count held at that digit, for the screens CI shoots.
    private static let shownFinalCount = UserDefaults.standard.integer(forKey: "final")
    #endif

    /// The exercise being done; for a rest or the "get ready", the word for that.
    private var title: String {
        guard let segment = state.segment else {
            return ""
        }

        switch segment.kind {
        case .work: return WatchText.exercise(segment.exerciseId)
        case .rest: return WatchText.string("WorkoutSessionRest")
        case .prepare: return WatchText.string("WorkoutSessionGetReady")
        }
    }

    /// Under the title: "Paused"; before an exercise, which one comes; in one, the change of side or
    /// which exercise of how many it is.
    private var note: String {
        guard let segment = state.segment else {
            return ""
        }
        if state.phase == .paused {
            return WatchText.string("WorkoutSessionPaused")
        }
        if segment.kind != .work {
            return WatchText.format("WorkoutSessionNextFormat", WatchText.exercise(segment.exerciseId))
        }
        if state.isSecondSide {
            return WatchText.string("WorkoutSessionSecondSide")
        }
        guard let number = timeline.exerciseNumber(atSegment: segment.index) else {
            return ""
        }
        return WatchText.format("WorkoutExercisesDoneFormat", String(number), String(timeline.exerciseCount))
    }
}

/// Pause, skip, end: one swipe away from the countdown, so that a sleeve does not press them.
struct SessionControlsView: View {
    let isPaused: Bool
    let onPause: () -> Void
    let onSkip: () -> Void
    let onEnd: () -> Void

    var body: some View {
        ScrollView {
            VStack(spacing: 6) {
                Button(action: onPause) {
                    Label(WatchText.string(isPaused ? "WorkoutSessionResume" : "WorkoutSessionPause"),
                          systemImage: isPaused ? "play.fill" : "pause.fill")
                        .frame(maxWidth: .infinity)
                }
                Button(action: onSkip) {
                    Label(WatchText.string("WorkoutSessionSkip"), systemImage: "forward.end.fill")
                        .frame(maxWidth: .infinity)
                }
                Button(action: onEnd) {
                    Label(WatchText.string("WorkoutSessionEnd"), systemImage: "xmark")
                        .frame(maxWidth: .infinity)
                }
            }
        }
    }
}

/// What a session left behind: that it is done, how long it took, how much of it was done and,
/// with Health, the heart rate and the calories.
struct SessionSummaryView: View {
    let name: String
    let result: WorkoutSessionResult
    let vitals: WorkoutVitals
    let onDone: () -> Void

    var body: some View {
        ScrollView {
            VStack(spacing: 6) {
                Image(systemName: "checkmark.circle")
                    .font(.title2)
                    .foregroundStyle(Brand.sage)
                Text(WatchText.string("WorkoutCueFinished"))
                    .font(.headline)
                    .multilineTextAlignment(.center)
                Text(name)
                    .font(.footnote)
                    .foregroundStyle(Brand.ocean)
                    .multilineTextAlignment(.center)
                Text(WorkoutWording.clock(Double(result.activeSeconds)) + " · " + done)
                    .font(.body)
                    .monospacedDigit()
                if !measured.isEmpty {
                    Text(measured)
                        .font(.footnote)
                        .foregroundStyle(Brand.ocean)
                        .monospacedDigit()
                        .multilineTextAlignment(.center)
                }
                Button(action: onDone) {
                    Text(WatchText.string("WorkoutSummaryDone"))
                        .frame(maxWidth: .infinity)
                }
            }
        }
    }

    private var done: String {
        WatchText.format("WorkoutExercisesDoneFormat", String(result.exercisesDone), String(result.exercisesPlanned))
    }

    /// "121 BPM · 54 kcal": what Health measured, as much of it as there is.
    private var measured: String {
        var parts: [String] = []
        if let pulse = vitals.averageHeartRate {
            parts.append(WatchText.format("WatchHeartRateFormat", String(Int(pulse.rounded()))))
        }
        if let energy = vitals.activeCalories {
            parts.append(WatchText.format("WatchCaloriesFormat", String(Int(energy.rounded()))))
        }
        return parts.joined(separator: " · ")
    }
}
