import WatchKit
import DiarionWatchCore

/// The taps on the wrist (spec 22, D12): one where the phone has a sound. Which tap feels like what
/// only a wrist can tell; these are the system's own for "started", "stopped" and "done".
enum Haptics {
    static func play(_ signal: WorkoutSignal) {
        let tap: WKHapticType
        switch signal {
        case .silent:
            return
        case .exerciseStart:
            tap = .start
        case .endingSoon:
            tap = .click
        case .rest:
            tap = .stop
        case .finish:
            tap = .success
        }

        WKInterfaceDevice.current().play(tap)
    }

    /// A tap on the screen that could not be passed on to the phone that leads the session
    /// (spec 22, R17): the system's own for "that did not work".
    static func refused() {
        WKInterfaceDevice.current().play(.failure)
    }
}
