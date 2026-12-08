import ActivityKit
import SwiftUI
import WidgetKit
import DiarionWidgetsShared

/// The card of a running workout (spec 22, R14): on the lock screen the workout, the exercise and
/// the time left of the session; in the Dynamic Island the brand letter and the time.
///
/// The app writes the card only while it is in front (WorkoutActivityBridge.swift in
/// native/ios-storekit). After the person leaves, the one thing that moves here is the countdown,
/// which the system draws from two dates; the exercise stands as it was written until the app
/// comes back. Every word on the card comes from the app, in the app's own language.
@available(iOS 16.2, *)
struct WorkoutLiveActivity: Widget {
    var body: some WidgetConfiguration {
        ActivityConfiguration(for: WorkoutActivityAttributes.self) { context in
            WorkoutCardView(context: context, palette: WorkoutCardView.appPalette())
        } dynamicIsland: { context in
            DynamicIsland {
                DynamicIslandExpandedRegion(.leading) {
                    DiarionGlyph(size: 26, palette: .island)
                        .padding(.leading, 8)
                }
                DynamicIslandExpandedRegion(.trailing) {
                    WorkoutClock(state: context.state)
                        .font(.title2.monospacedDigit())
                        .foregroundStyle(WidgetPalette.island.text)
                        .frame(width: 84, alignment: .trailing)
                        .padding(.trailing, 4)
                }
                DynamicIslandExpandedRegion(.center) {
                    Text(verbatim: context.attributes.workout)
                        .font(.caption)
                        .foregroundStyle(WidgetPalette.island.secondary)
                        .lineLimit(1)
                }
                DynamicIslandExpandedRegion(.bottom) {
                    HStack(alignment: .firstTextBaseline, spacing: 8) {
                        Text(verbatim: context.headline)
                            .font(.headline)
                            .foregroundStyle(WidgetPalette.island.text)
                            .lineLimit(1)
                        Spacer(minLength: 8)
                        Text(verbatim: context.note)
                            .font(.caption)
                            .foregroundStyle(WidgetPalette.island.secondary)
                            .lineLimit(1)
                    }
                    .padding(.horizontal, 8)
                }
            } compactLeading: {
                DiarionGlyph(size: 18, palette: .island)
            } compactTrailing: {
                WorkoutClock(state: context.state)
                    .font(.body.monospacedDigit())
                    .foregroundStyle(WidgetPalette.island.text)
                    .frame(width: 48, alignment: .trailing)
            } minimal: {
                DiarionGlyph(size: 16, palette: .island)
            }
        }
    }
}

/// The lock-screen card, in the app's own theme like the widgets (spec 20, D7).
@available(iOS 16.2, *)
private struct WorkoutCardView: View {
    let context: ActivityViewContext<WorkoutActivityAttributes>
    let palette: WidgetPalette

    var body: some View {
        HStack(alignment: .center, spacing: 12) {
            DiarionGlyph(size: 30, palette: palette)
                .padding(.trailing, 4)
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: context.attributes.workout)
                    .font(.caption)
                    .foregroundStyle(palette.secondary)
                    .lineLimit(1)
                Text(verbatim: context.headline)
                    .font(.headline)
                    .foregroundStyle(palette.text)
                    .lineLimit(2)
            }
            Spacer(minLength: 8)
            VStack(alignment: .trailing, spacing: 2) {
                WorkoutClock(state: context.state)
                    .font(.title2.monospacedDigit())
                    .foregroundStyle(palette.text)
                    .frame(width: 84, alignment: .trailing)
                Text(verbatim: context.note)
                    .font(.caption)
                    .foregroundStyle(palette.secondary)
                    .lineLimit(1)
            }
        }
        .padding(16)
        .activityBackgroundTint(palette.background)
        .activitySystemActionForegroundColor(palette.text)
    }

    /// The theme the app last wrote for its widgets; the brand palette when there is no file yet.
    static func appPalette() -> WidgetPalette {
        SnapshotStore.appGroup()?.load()?.theme.map(WidgetPalette.init(theme:)) ?? .fallback
    }
}

/// The time left of the session: counted down by the system while the session runs, standing
/// still while it is paused.
@available(iOS 16.2, *)
private struct WorkoutClock: View {
    let state: WorkoutActivityAttributes.ContentState

    var body: some View {
        if let seconds = state.pausedSecondsLeft {
            Text(verbatim: String(format: "%d:%02d", max(seconds, 0) / 60, max(seconds, 0) % 60))
        } else {
            // The range is asked for again when the card is drawn after its end, and a range that
            // ends before it starts is a crash: hence the lower bound.
            Text(timerInterval: min(state.from, state.endsAt)...state.endsAt, countsDown: true)
                .multilineTextAlignment(.trailing)
        }
    }
}

@available(iOS 16.2, *)
private extension ActivityViewContext where Attributes == WorkoutActivityAttributes {
    /// The time has run out and the app has not come back to take the card down.
    var isOver: Bool {
        isStale && state.pausedSecondsLeft == nil
    }

    var headline: String {
        isOver ? attributes.finished : state.exercise
    }

    var note: String {
        isOver ? "" : state.note
    }
}

extension WidgetPalette {
    /// The Dynamic Island is black whatever the theme: Snow on it, Dust for the second line.
    static let island = WidgetPalette(
        background: Color(hex: 0x000000),
        text: Color(hex: 0xFFFFFF),
        secondary: Color(hex: 0xE0E6EA),
        track: Color(hex: 0x929FA7),
        accent: Color(hex: 0xC26D53),
        sage: Color(hex: 0x8FA083),
        amber: Color(hex: 0xC9985A),
        ocean: Color(hex: 0x929FA7))
}
