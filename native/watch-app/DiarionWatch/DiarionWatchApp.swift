import SwiftUI

/// The Apple Watch app (spec 22, phase G). This is G0: an app that holds nothing but its name. It is
/// here to prove two things before any of the workout is written for the watch: that a watchOS app
/// built by Xcode can ride inside the MAUI build of the phone app, and that App Store Connect takes
/// the result. The workout itself (R15) comes after.
@main
struct DiarionWatchApp: App {
    var body: some Scene {
        WindowGroup {
            // The name of the app, not a phrase: the same in every language.
            Text(verbatim: "Diarion")
                .font(.headline)
        }
    }
}
