import SwiftUI

/// The Apple Watch app (spec 22, D12): a workout chosen, started and done on the wrist, with the
/// phone away. The rules of a session are DiarionWatchCore; what is here is the screens.
@main
struct DiarionWatchApp: App {
    @StateObject private var app = AppModel()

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
