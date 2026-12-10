import SwiftUI
import DiarionWatchCore

/// The ready programs, in the order of the phone app's screen: the name, how long the session takes
/// at the person's level and how many exercises are in it.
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
