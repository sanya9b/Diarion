import SwiftUI
import DiarionWatchCore

/// One workout before its start: what it is, the level, the switch of Health, and the button that
/// begins the session. A workout that is the plan's for today says so: begun from here or from the
/// plan's row, it is the plan's day. The first start asks about Health on a screen of the app's own, before the
/// system is asked anything (spec 22, R16). Where the phone's access rule does not let the workout
/// start, a note stands in the button's place and says where the subscription is (D14).
struct WorkoutStartView: View {
    @EnvironmentObject private var app: AppModel
    let library: WorkoutLibrary
    let workout: WorkoutDefinition

    @State private var askingAboutHealth = WorkoutStartView.opensAsking

    private static var opensAsking: Bool {
        #if targetEnvironment(simulator)
        // For the screens CI shoots on a simulator; see AppModel.openScreenAskedFor().
        return UserDefaults.standard.string(forKey: "screen") == "consent"
        #else
        return false
        #endif
    }

    var body: some View {
        List {
            VStack(alignment: .leading, spacing: 2) {
                if app.planWorkout?.id == workout.id {
                    Text(WatchText.string("WorkoutDayPlanCaption"))
                        .font(.caption2)
                        .foregroundStyle(Brand.earth)
                }
                Text(app.name(of: workout.id))
                    .font(.headline)
                Text(detail)
                    .font(.footnote)
                    .foregroundStyle(Brand.ocean)
            }
            .listRowBackground(Color.clear)

            Picker(WatchText.string("WorkoutLevelLabel"), selection: $app.level) {
                ForEach(WorkoutLevel.allCases, id: \.self) { level in
                    Text(WatchText.level(level))
                        .tag(level)
                }
            }
            .pickerStyle(.navigationLink)

            switch app.access.start(of: workout) {
            case .allowed:
                startRows
            case .needsPlus:
                note("WatchNeedsPlus")
            case .readOnly:
                note("WatchReadOnly")
            }
        }
        // Over the whole screen, with no way round it: the one button leads to the system's sheet,
        // and a "no" is said there.
        .fullScreenCover(isPresented: $askingAboutHealth) {
            HealthConsentView {
                app.allowHealth {
                    askingAboutHealth = false
                    app.start(workout)
                }
            }
        }
        .onAppear {
            // The film of the first exercise is cut while the person reads the screen, so that
            // the figure stands on the dial from the first second of the session. Where the
            // watch draws the figure itself there is no film to cut.
            if let first = library.timeline(of: workout, level: app.level)?.segments.first?.exerciseId,
               app.figure?.movement(of: first) == nil {
                app.poses.prepare(first)
            }
        }
    }

    private func note(_ key: String) -> some View {
        Text(WatchText.string(key))
            .font(.footnote)
            .foregroundStyle(Brand.earth)
            .listRowBackground(Color.clear)
    }

    /// The button and, below it, what the person said about Health.
    @ViewBuilder
    private var startRows: some View {
        Group {
            Button {
                if app.asksAboutHealth {
                    askingAboutHealth = true
                } else {
                    app.start(workout)
                }
            } label: {
                Text(WatchText.string("WorkoutStartButton"))
                    .font(.headline)
                    .foregroundStyle(Brand.midnight)
                    .frame(maxWidth: .infinity)
            }
            .listRowBackground(RoundedRectangle(cornerRadius: 14).fill(Brand.earth))

            // Below the start: the button a person came for stays on the first screen of a small watch.
            if HealthSession.isAvailable {
                Toggle(WatchText.string("WatchHealthTitle"), isOn: healthIsOn)
                    .tint(Brand.sage)
            }

            if HealthSession.isAvailable && app.health != .allowed {
                Text(WatchText.string("WatchHealthOffNote"))
                    .font(.footnote)
                    .foregroundStyle(Brand.ocean)
                    .listRowBackground(Color.clear)
            }
        }
    }

    private var detail: String {
        library.timeline(of: workout, level: app.level).map { WatchText.detail(of: $0) } ?? ""
    }

    /// The switch says what the person answered; turning it on is the same yes as on the first
    /// start, and the system's own sheet follows it once.
    private var healthIsOn: Binding<Bool> {
        Binding(
            get: {
                app.health == .allowed
            },
            set: { isOn in
                if isOn {
                    app.allowHealth {
                    }
                } else {
                    app.health = .declined
                }
            })
    }
}

/// The app's own word about Health, before the system's sheet: what the person gets for a yes, in
/// one sentence, and one button that leads to the system's question. Apple's guideline for a screen
/// shown before a permission request (HIG, Privacy) asks for exactly one button, not named "Allow",
/// and no way to leave without the system's sheet; the "no" is said there, and the switch under the
/// start button takes it back at any time. The same as the phone's card (spec 23, D3).
struct HealthConsentView: View {
    let onContinue: () -> Void

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 8) {
                Text(WatchText.string("WatchHealthTitle"))
                    .font(.headline)
                Text(WatchText.string("WatchHealthAbout"))
                    .font(.footnote)
                Button(action: onContinue) {
                    Text(WatchText.string("HealthConsentContinue"))
                        .font(.headline)
                        .foregroundStyle(Brand.midnight)
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                .tint(Brand.earth)
            }
        }
        // The system puts a close button of its own on a screen shown over another; it would be
        // the way round the system's sheet that the guideline rules out.
        .toolbar(.hidden, for: .navigationBar)
    }
}
