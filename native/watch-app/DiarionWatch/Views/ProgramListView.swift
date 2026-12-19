import SwiftUI
import DiarionWatchCore

/// What can be started from the wrist. The ready programs, in the order of the phone app's screen:
/// the name, how long the session takes at the person's level and how many exercises are in it. A
/// program that only Plus starts carries the phone app's mark; it is seen and opened like the others
/// (spec 22, D14: the showcase).
///
/// Above them, once the phone has said so (R15): the workout of the plan's day that waits to be
/// done, and the workouts the person put together in the builder. With neither, the list is the
/// ready programs and nothing else, without a heading.
struct ProgramListView: View {
    @EnvironmentObject private var app: AppModel
    @Environment(\.scenePhase) private var scenePhase
    let library: WorkoutLibrary

    var body: some View {
        List {
            if let workout = planned {
                Section {
                    row(workout)
                } header: {
                    Text(WatchText.string("WorkoutDayPlanCaption"))
                }
            }

            if !own.isEmpty {
                Section {
                    ForEach(own, id: \.id) { workout in
                        row(workout)
                    }
                } header: {
                    Text(WatchText.string("WorkoutFilterOwn"))
                }
            }

            if planned == nil && own.isEmpty {
                programs
            } else {
                Section {
                    programs
                } header: {
                    Text(WatchText.string("WorkoutsTabPrograms"))
                }
            }
        }
        .navigationTitle(WatchText.string("WorkoutsTitle"))
        .navigationDestination(for: String.self) { id in
            if let workout = app.workout(withId: id) {
                WorkoutStartView(library: library, workout: workout)
            }
        }
    }

    /// The workout of the plan's day. The day comes with the calendar, not with a word from the
    /// phone, so it is looked up again whenever the app comes back to the screen.
    private var planned: WorkoutDefinition? {
        scenePhase == .background ? nil : app.planWorkout
    }

    private var own: [WorkoutDefinition] {
        app.builtWorkouts
    }

    private var programs: some View {
        ForEach(library.programs, id: \.id) { workout in
            row(workout)
        }
    }

    private func row(_ workout: WorkoutDefinition) -> some View {
        NavigationLink(value: workout.id) {
            VStack(alignment: .leading, spacing: 2) {
                Text(app.name(of: workout.id))
                    .font(.headline)
                Text(detail(of: workout))
                    .font(.footnote)
                    .foregroundStyle(Brand.ocean)
                if app.access.start(of: workout) == .needsPlus {
                    Text(WatchText.string("WorkoutPlusBadge"))
                        .font(.caption2)
                        .foregroundStyle(Brand.earth)
                }
            }
        }
    }

    private func detail(of workout: WorkoutDefinition) -> String {
        library.timeline(of: workout, level: app.level).map { WatchText.detail(of: $0) } ?? ""
    }
}
