// WorkoutActivityAttributes.swift — what the card of a running workout carries (spec 22, R14).
//
// This file exists twice, byte for byte: in native/ios-storekit/Sources/DiarionStoreKit (the app's
// side, which writes the card) and in native/ios-widgets/DiarionWidgets (the extension, which draws
// it). ActivityKit matches the two sides by the name of the type and hands the state from one to
// the other as JSON, so the copies must not differ: build-xcframework.sh and build-appex.sh both
// compare them. Change both or neither.

#if os(iOS)
import ActivityKit
import Foundation

@available(iOS 16.2, *)
struct WorkoutActivityAttributes: ActivityAttributes {
    struct ContentState: Codable, Hashable {
        /// The exercise on the session screen when the app last wrote the card.
        var exercise: String
        /// "3 of 12", or the word for a pause.
        var note: String
        /// The countdown runs from `from` to `endsAt`, and the system draws it without the app.
        var from: Date
        var endsAt: Date
        /// Set while the session is paused: the seconds that stand still on the card.
        var pausedSecondsLeft: Int?
    }

    /// The name of the workout.
    var workout: String
    /// What the card says once the time has run out and the app has not come back.
    var finished: String
}
#endif
