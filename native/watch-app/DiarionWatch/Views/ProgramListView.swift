import SwiftUI
import DiarionWatchCore

/// The ready programs, in the order of the phone app's screen: the name, how long the session takes
/// at the person's level and how many exercises are in it. A program that only Plus starts carries
/// the phone app's mark; it is seen and opened like the others (spec 22, D14: the showcase).
struct ProgramListView: View {
    @EnvironmentObject private var app: AppModel
    let library: WorkoutLibrary

    var body: some View {
        List(library.programs, id: \.id) { workout in
            NavigationLink(value: workout.id) {
                VStack(alignment: .leading, spacing: 2) {
                    Text(WatchText.workout(workout.id))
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
        .navigationTitle(WatchText.string("WorkoutsTitle"))
        .navigationDestination(for: String.self) { id in
            if let workout = library.catalog.findWorkout(id) {
                WorkoutStartView(library: library, workout: workout)
            }
        }
    }

    private func detail(of workout: WorkoutDefinition) -> String {
        library.timeline(of: workout, level: app.level).map { WatchText.detail(of: $0) } ?? ""
    }
}
