import HealthKit
import SwiftUI
import WatchKit

/// What the system tells the app outside its screens. The phone starts the watch app when a
/// workout begins there (spec 22, R17), the way the system offers for workouts begun on a phone,
/// and the app may be launched for that with no screen at all: so the model is made here, and the
/// line to the phone with it.
final class WatchAppDelegate: NSObject, WKApplicationDelegate {
    func applicationDidFinishLaunching() {
        _ = AppModel.shared
    }

    /// The phone began a workout and asks the watch to join in. Where that session stands lies
    /// with the system by now, or comes in a moment by itself.
    func handle(_ workoutConfiguration: HKWorkoutConfiguration) {
        AppModel.shared.lookForTheSessionOfThePhone()
    }
}

/// The Apple Watch app (spec 22, D12): a workout chosen, started and done on the wrist, with the
/// phone away. The rules of a session are DiarionWatchCore; what is here is the screens.
@main
struct DiarionWatchApp: App {
    @WKApplicationDelegateAdaptor(WatchAppDelegate.self) private var delegate
    @StateObject private var app = AppModel.shared

    var body: some Scene {
        WindowGroup {
            RootView()
                .environmentObject(app)
        }
    }
}

/// A session, when one is being done, takes the whole screen; otherwise the list of programs.
struct RootView: View {
    @EnvironmentObject private var app: AppModel

    var body: some View {
        #if targetEnvironment(simulator)
        // For the pictures CI takes: what the watch-face complication is made of, on a screen.
        if UserDefaults.standard.string(forKey: "screen") == "complication" {
            ComplicationPreview()
        } else {
            screens
        }
        #else
        screens
        #endif
    }

    @ViewBuilder
    private var screens: some View {
        if let session = app.session {
            SessionScreen(session: session)
        } else if let library = app.library {
            NavigationStack(path: $app.path) {
                ProgramListView(library: library)
            }
        } else {
            // The catalogue is not in the bundle. The build checks that it is, so this is never seen.
            Text(verbatim: "Diarion")
                .font(.headline)
        }
    }
}
