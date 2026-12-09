import SwiftUI
import WidgetKit

/// The three widgets of spec 20 (MVP W1–W3) and the workout one of spec 22 (R13). Each reads the
/// same snapshot; they differ in what they draw.
@main
struct DiarionWidgetsBundle: WidgetBundle {
    var body: some Widget {
        TodayWidget()
        TasksWidget()
        HabitsWidget()
        WorkoutWidget()
        // The card of a running workout (spec 22, R14). ActivityKit came with iOS 16.1 and the
        // calls the app makes with 16.2; the widgets above go back to 16.0.
        if #available(iOS 16.2, *) {
            WorkoutLiveActivity()
        }
    }
}
