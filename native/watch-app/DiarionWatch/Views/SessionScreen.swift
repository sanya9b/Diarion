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
                    pose: session.state.segment.flatMap { app.poses.image(of: $0.exerciseId) })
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

/// The countdown of the current stretch of the session, and what it is. With a pose from the phone
/// (spec 22, D12) the ring makes room for it: the countdown on the left, the figure in the pose of
/// the exercise on the right; in a rest, of the exercise that comes.
struct SessionProgressView: View {
    let timeline: WorkoutTimeline
    let state: WorkoutSessionState
    /// Beats a minute, when Health measures them.
    let heartRate: Double?
    /// The pose of the exercise the stretch names; nil when the phone has sent none.
    let pose: UIImage?

    var body: some View {
        VStack(spacing: 2) {
            HStack(spacing: 6) {
                ring
                if let pose {
                    // A square of its own beside the ring, whatever the picture's shape.
                    Color.black
                        .aspectRatio(1, contentMode: .fit)
                        .overlay {
                            Image(uiImage: pose)
                                .resizable()
                                .scaledToFit()
                        }
                        .clipShape(RoundedRectangle(cornerRadius: 12))
                }
            }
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

    /// The ring of the countdown with the seconds in it; smaller when a pose stands beside it.
    private var ring: some View {
        ZStack {
            Circle()
                .stroke(Brand.midnight, lineWidth: ringWidth)
            Circle()
                .trim(from: 0, to: remainingShare)
                .stroke(isWork ? Brand.earth : Brand.ocean, style: StrokeStyle(lineWidth: ringWidth, lineCap: .round))
                .rotationEffect(.degrees(-90))
            Text(secondsLeft)
                .font(.system(size: pose == nil ? 38 : 26, weight: .semibold, design: .rounded))
                .monospacedDigit()
        }
        .padding(pose == nil ? 6 : 4)
    }

    private var ringWidth: CGFloat {
        pose == nil ? 8 : 6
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
