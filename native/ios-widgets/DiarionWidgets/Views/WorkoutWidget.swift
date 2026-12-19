import SwiftUI
import WidgetKit
import DiarionWidgetsShared

/// "Workouts" (spec 22, R13): one workout — the plan's that waits today, the one done today, the
/// plan's next one, or the one in hand — and the run of days under it. Which of the four, and in
/// what words, the app has decided; the widget lays it out. On the lock screen a rectangle carries
/// the same lines. A tap opens the module's screen and starts nothing.
struct WorkoutWidget: Widget {
    static let kind = "org.diarion.app.widgets.workout"

    var body: some WidgetConfiguration {
        StaticConfiguration(kind: Self.kind, provider: SnapshotProvider()) { entry in
            WorkoutEntryView(entry: entry)
        }
        .configurationDisplayName("workout.name")
        .description("workout.description")
        .supportedFamilies([.systemSmall, .systemMedium, .accessoryRectangular])
    }
}

struct WorkoutEntryView: View {
    @Environment(\.widgetFamily) private var family
    let entry: SnapshotEntry

    var body: some View {
        content
            .diarionBackground(entry.palette, family: family)
            .widgetURL(URL(string: "diarion://workout"))
    }

    @ViewBuilder
    private var content: some View {
        let palette = entry.palette
        // No section in a file from before this widget existed, or on a day whose workouts the app
        // could not read: the button then, as for a file from another day.
        if let snapshot = entry.current, !snapshot.isButtonOnly, let workout = snapshot.workout {
            switch family {
            case .accessoryRectangular: RectangularWorkoutView(workout: workout)
            default: WorkoutView(snapshot: snapshot, workout: workout, palette: palette)
            }
        } else {
            switch family {
            case .accessoryRectangular:
                Label { Text(entry.openLabel) } icon: { Image(systemName: "book.closed") }
            default:
                ButtonOnlyView(label: entry.openLabel, palette: palette)
            }
        }
    }
}

struct WorkoutView: View {
    let snapshot: WidgetSnapshot
    let workout: WidgetSnapshot.Workout
    let palette: WidgetPalette

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack {
                DateLabel(text: snapshot.labels.dateShort, palette: palette)
                Spacer(minLength: 4)
                // The mark speaks of today's workout: filled once one is done, a ring while the
                // plan's waits, absent when nothing is expected today.
                if workout.isExpectedToday {
                    Dot(fill: workout.isDone ? palette.sage : nil, palette: palette, size: 16)
                        .accessibilityHidden(true)
                }
            }
            Text(workout.caption)
                .font(.caption)
                .foregroundStyle(palette.secondary)
                .lineLimit(1)
                .padding(.top, 4)
            Text(workout.title)
                .font(.headline)
                .foregroundStyle(palette.text)
                .lineLimit(2)
                .minimumScaleFactor(0.8)
                .privacySensitive(workout.isOwnTitle)
            if !workout.hint.isEmpty {
                // "Start" is what a tap leads to; "5:50 · Just right" is a note about what is behind.
                Text(workout.hint)
                    .font(.footnote)
                    .foregroundStyle(workout.isDone ? palette.secondary : palette.text)
                    .lineLimit(1)
            }
            Spacer(minLength: 0)
            Text(workout.streakLabel)
                .font(.footnote)
                .foregroundStyle(palette.text)
                .lineLimit(1)
            UpdatedLabel(text: snapshot.labels.updated, palette: palette).padding(.top, 2)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }
}

/// Lock screen rectangle: the caption, the workout's name, and under it how the workout done went,
/// or the run of days while there is nothing done to speak of.
struct RectangularWorkoutView: View {
    let workout: WidgetSnapshot.Workout

    var body: some View {
        VStack(alignment: .leading, spacing: 1) {
            Text(workout.caption)
                .font(.system(size: 13))
                .lineLimit(1)
            Text(workout.title)
                .font(.headline)
                .lineLimit(1)
                .minimumScaleFactor(0.7)
                .widgetAccentable()
                .privacySensitive(workout.isOwnTitle)
            Text(workout.isDone ? workout.hint : workout.streakLabel)
                .font(.system(size: 13))
                .lineLimit(1)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
    }
}
