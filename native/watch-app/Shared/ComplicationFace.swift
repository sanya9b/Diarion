import SwiftUI

/// What the watch-face complication of the workouts is made of (spec 22, D15): a dumbbell and,
/// where a face has room for a word, "Workouts". A tap opens the app on its list, where the plan's
/// day already stands on top; the system does the opening by itself.
///
/// Compiled into two targets: the widget extension, which puts these on a face, and the app, whose
/// simulator build shows them on a screen of its own for the pictures CI takes. So nothing of
/// WidgetKit is here.
enum ComplicationFace {
    /// The dumbbell of the phone app's workouts tile. SF Symbols 4: on every watch the app runs on.
    static let symbol = "dumbbell.fill"

    /// The names of the words in Localizable.strings, as the phone app's dictionary has them.
    static let title: LocalizedStringKey = "WorkoutsTitle"
    static let about: LocalizedStringKey = "WatchComplicationAbout"

    /// Midnight of the palette: what stands behind the row in the Smart Stack.
    static let background = Color(red: 34.0 / 255.0, green: 40.0 / 255.0, blue: 44.0 / 255.0)
}

/// The dumbbell alone: the circular and the corner complication.
struct ComplicationGlyph: View {
    var body: some View {
        Image(systemName: ComplicationFace.symbol)
            .font(.title3.weight(.semibold))
    }
}

/// The dumbbell and the word in one line: the inline complication.
struct ComplicationLine: View {
    var body: some View {
        Label {
            Text(ComplicationFace.title)
        } icon: {
            Image(systemName: ComplicationFace.symbol)
        }
    }
}

/// The dumbbell, the word and the app's name: the rectangular complication and the Smart Stack.
struct ComplicationRow: View {
    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: ComplicationFace.symbol)
                .font(.title2.weight(.semibold))
            VStack(alignment: .leading, spacing: 0) {
                Text(ComplicationFace.title)
                    .font(.headline)
                    .lineLimit(1)
                    .minimumScaleFactor(0.7)
                Text(verbatim: "Diarion")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
        }
    }
}
