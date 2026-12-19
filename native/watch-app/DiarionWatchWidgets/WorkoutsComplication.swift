import SwiftUI
import WidgetKit

/// The widget extension of the watch app (spec 22, D15). It holds one thing: the complication a
/// person puts on a watch face to get to the workouts with one tap.
@main
struct WatchWidgets: WidgetBundle {
    var body: some Widget {
        WorkoutsComplication()
    }
}

/// The complication of the workouts: a dumbbell and, where the face has room, the word. It shows
/// nothing that changes, shares nothing with the app and reads nothing; the tap that opens the app
/// is the system's own ("if the user touches your complication, the system launches your app",
/// Apple, "Migrating ClockKit complications to WidgetKit").
struct WorkoutsComplication: Widget {
    /// For ever: a face remembers the complications on it by this.
    static let kind = "org.diarion.app.watch.workouts"

    var body: some WidgetConfiguration {
        StaticConfiguration(kind: WorkoutsComplication.kind, provider: WorkoutsTimeline()) { _ in
            WorkoutsComplicationView()
        }
        .configurationDisplayName(ComplicationFace.title)
        .description(ComplicationFace.about)
        .supportedFamilies([.accessoryCircular, .accessoryCorner, .accessoryInline, .accessoryRectangular])
    }
}

struct WorkoutsEntry: TimelineEntry {
    let date: Date
}

/// Nothing on the complication changes with time: one entry, and the system is not to ask again.
struct WorkoutsTimeline: TimelineProvider {
    func placeholder(in context: Context) -> WorkoutsEntry {
        WorkoutsEntry(date: Date())
    }

    func getSnapshot(in context: Context, completion: @escaping (WorkoutsEntry) -> Void) {
        completion(WorkoutsEntry(date: Date()))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<WorkoutsEntry>) -> Void) {
        completion(Timeline(entries: [WorkoutsEntry(date: Date())], policy: .never))
    }
}

/// The complication in the shape the face asks for.
struct WorkoutsComplicationView: View {
    @Environment(\.widgetFamily) private var family

    var body: some View {
        // The background is the system's to keep or drop: kept behind the row in the Smart Stack,
        // dropped on a face.
        shape
            .containerBackground(for: .widget) {
                ComplicationFace.background
            }
    }

    @ViewBuilder
    private var shape: some View {
        switch family {
        case .accessoryCorner:
            // The word goes along the curve of the corner.
            ComplicationGlyph()
                .widgetAccentable()
                .widgetLabel {
                    Text(ComplicationFace.title)
                }
        case .accessoryInline:
            ComplicationLine()
        case .accessoryRectangular:
            ComplicationRow()
        default:
            ZStack {
                AccessoryWidgetBackground()
                ComplicationGlyph()
                    .widgetAccentable()
            }
        }
    }
}
