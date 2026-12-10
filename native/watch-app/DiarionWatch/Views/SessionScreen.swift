import Combine
import SwiftUI
import UIKit
import DiarionWatchCore

/// A session being done: the countdown in the middle, the controls one swipe to the left, as in the
/// watch's own workout app; and the summary once the session has ended.
struct SessionScreen: View {
    private static let controlsPage = 0
    private static let progressPage = 1

    @EnvironmentObject private var app: AppModel
    @Environment(\.scenePhase) private var scenePhase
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
            }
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
                    timeline: session.timeline, state: session.state, heartRate: session.vitals.heartRate,
                    picture: session.state.segment.flatMap { app.poses.picture(of: $0.exerciseId) })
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

/// The current stretch of the session, and what it is. With a film from the phone (spec 22, D12;
/// the owner's word, 2026-12-10) the countdown stands for the first three seconds of the stretch
/// and for its last three, and between them the figure does the exercise; in a rest, the exercise
/// that comes. Without a film the countdown stands all the way; with a still pose from a pack of
/// an earlier build the ring makes room for it, as it did then.
struct SessionProgressView: View {
    let timeline: WorkoutTimeline
    let state: WorkoutSessionState
    /// Beats a minute, when Health measures them.
    let heartRate: Double?
    /// What the phone has sent of the exercise the stretch names; nil when it has sent nothing.
    let picture: ShelfPicture?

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

    /// What stands over the name: the countdown, the film, or the countdown beside a still pose.
    @ViewBuilder
    private var top: some View {
        switch picture {
        case .film(let film)?:
            ZStack {
                if let time = filmTime {
                    moving(film, at: time)
                        .transition(.opacity)
                } else {
                    ring(beside: false)
                        .transition(.opacity)
                }
            }
            // The one changes into the other gently; nothing else here is animated.
            .animation(.easeOut(duration: 0.25), value: filmTime != nil)
        case .still(let pose)?:
            HStack(spacing: 6) {
                ring(beside: true)
                square(of: pose, mirrored: false)
            }
        case .none:
            ring(beside: false)
        }
    }

    /// How far into the film the screen is; nil while the countdown stands: for the first three
    /// seconds of the stretch, for its last three, and all through a pause, when a person wants to
    /// see how much is left.
    private var filmTime: Double? {
        guard state.phase != .paused else {
            return nil
        }

        #if targetEnvironment(simulator)
        // For the screens CI shoots: the film or the countdown as asked for, not as the clock says.
        if PoseShelf.showsStandIns {
            return PoseShelf.showsFilmFace ? 1 : nil
        }
        #endif

        switch StretchFace.at(elapsed: state.segmentElapsedSeconds, remaining: state.segmentRemainingSeconds) {
        case .countdown: return nil
        case .film(let time): return time
        }
    }

    /// The figure doing the exercise, and under it a thin line that empties as the stretch runs:
    /// the time without its digits. The other side of a two-sided exercise is the same film
    /// mirrored. A person who asked for less motion sees the telling moment of it, still.
    private func moving(_ film: ShelfFilm, at time: Double) -> some View {
        square(of: reduceMotion ? film.still : film.frame(at: time), mirrored: state.isSecondSide)
            .padding(.bottom, 6)
            // Under the picture and as wide as it is.
            .overlay(alignment: .bottom) {
                Capsule()
                    .fill(Brand.midnight)
                    .overlay(alignment: .leading) {
                        Capsule()
                            .fill(isWork ? Brand.earth : Brand.ocean)
                            .scaleEffect(x: remainingShare, y: 1, anchor: .leading)
                    }
                    .frame(height: 3)
                    .padding(.horizontal, 8)
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(Text(secondsLeft))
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

    /// The ring of the countdown with the seconds in it; smaller when a still pose stands beside it.
    private func ring(beside: Bool) -> some View {
        let width: CGFloat = beside ? 6 : 8
        return ZStack {
            Circle()
                .stroke(Brand.midnight, lineWidth: width)
            Circle()
                .trim(from: 0, to: remainingShare)
                .stroke(isWork ? Brand.earth : Brand.ocean, style: StrokeStyle(lineWidth: width, lineCap: .round))
                .rotationEffect(.degrees(-90))
            Text(secondsLeft)
                .font(.system(size: beside ? 26 : 38, weight: .semibold, design: .rounded))
                .monospacedDigit()
        }
        .padding(beside ? 4 : 6)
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
