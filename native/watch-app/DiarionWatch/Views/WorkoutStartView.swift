import SwiftUI
import DiarionWatchCore

/// One program before its start: what it is, the level, and the button that begins the session.
struct WorkoutStartView: View {
    @EnvironmentObject private var app: AppModel
    let library: WorkoutLibrary
    let workout: WorkoutDefinition

    var body: some View {
        List {
            VStack(alignment: .leading, spacing: 2) {
                Text(WatchText.workout(workout.id))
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

            Button {
                app.start(workout)
            } label: {
                Text(WatchText.string("WorkoutStartButton"))
                    .font(.headline)
                    .foregroundStyle(Brand.midnight)
                    .frame(maxWidth: .infinity)
            }
            .listRowBackground(RoundedRectangle(cornerRadius: 14).fill(Brand.earth))
        }
    }

    private var detail: String {
        library.timeline(of: workout, level: app.level).map { WatchText.detail(of: $0) } ?? ""
    }
}
