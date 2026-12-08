// WorkoutActivityBridge.swift — the card of a running workout on the lock screen and in the
// Dynamic Island (spec 22, R14).
//
// ActivityKit is Swift-only, so the three calls the app needs from it ride in this facade next to
// StoreKit and the widgets' redraw: same static link, same symbol check in build-ios.yml. No logic
// lives here: the session screen decides what the card says and when it changes
// (WorkoutSessionViewModel), this file hands it to the system. The card is drawn by the widget
// extension (native/ios-widgets/DiarionWidgets/Views/WorkoutLiveActivity.swift).
//
// The app can write the card only while it is in front. That is enough: the countdown is a pair of
// dates the system draws by itself, and the rest is rewritten when the person comes back.

#if os(iOS)
import ActivityKit
import Foundation

/// Copies a C string at call time: the caller frees it as soon as the function returns.
private func text(_ pointer: UnsafePointer<CChar>?) -> String {
    pointer.map { String(cString: $0) } ?? ""
}

/// Hands the commands to ActivityKit one at a time, in the order they were sent: its calls are
/// asynchronous, and an update must not overtake the start it belongs to.
@available(iOS 16.2, *)
private final class WorkoutActivityKeeper: @unchecked Sendable {
    static let shared = WorkoutActivityKeeper()

    enum Command: Sendable {
        case show(WorkoutActivityAttributes, WorkoutActivityAttributes.ContentState, staleAt: Date?)
        case end
    }

    private let commands: AsyncStream<Command>.Continuation

    private init() {
        var continuation: AsyncStream<Command>.Continuation!
        let stream = AsyncStream<Command> { continuation = $0 }
        commands = continuation
        Task.detached {
            await WorkoutActivityKeeper.run(stream)
        }
    }

    func send(_ command: Command) {
        commands.yield(command)
    }

    private static func run(_ commands: AsyncStream<Command>) async {
        var activity: Activity<WorkoutActivityAttributes>?
        var refused = false

        for await command in commands {
            switch command {
            case .show(let attributes, let state, let staleAt):
                let content = ActivityContent(state: state, staleDate: staleAt)
                if let current = activity {
                    // Ended by the system or swiped away by the person: the card stays away until
                    // the next session rather than coming back at every exercise.
                    if current.activityState == .active || current.activityState == .stale {
                        await current.update(content)
                    }
                } else if !refused {
                    await endAll()
                    do {
                        activity = try Activity<WorkoutActivityAttributes>.request(
                            attributes: attributes, content: content, pushType: nil)
                    } catch {
                        // Live Activities are switched off for the app, or the system has no room
                        // for one more: the session goes on without its card and does not ask again.
                        refused = true
                    }
                }

            case .end:
                activity = nil
                refused = false
                await endAll()
            }
        }
    }

    /// Every card of this kind, not only the one this process put up: a card outlives the process,
    /// so the one found at launch belongs to a session nobody is running any more.
    static func endAll() async {
        for activity in Activity<WorkoutActivityAttributes>.activities {
            await activity.end(nil, dismissalPolicy: .immediate)
        }
    }
}

/// Puts the card up, or rewrites the one that is up. `secondsLeft` is the time left of the whole
/// session, counted from this call; with `paused` set the time stands still on the card.
@_cdecl("dsk_workout_activity_show")
public func dsk_workout_activity_show(
    _ workout: UnsafePointer<CChar>?,
    _ finished: UnsafePointer<CChar>?,
    _ exercise: UnsafePointer<CChar>?,
    _ note: UnsafePointer<CChar>?,
    _ secondsLeft: Double,
    _ paused: UInt8
) {
    if #available(iOS 16.2, *) {
        let now = Date()
        let left = max(secondsLeft, 0)
        let isPaused = paused != 0
        let state = WorkoutActivityAttributes.ContentState(
            exercise: text(exercise),
            note: text(note),
            from: now,
            endsAt: now.addingTimeInterval(left),
            pausedSecondsLeft: isPaused ? Int(left.rounded(.up)) : nil)
        let attributes = WorkoutActivityAttributes(workout: text(workout), finished: text(finished))

        // Past its end a running card is stale: that is how the extension knows to say "finished"
        // when the app has not come back to say so itself. A paused card has no end.
        WorkoutActivityKeeper.shared.send(.show(attributes, state, staleAt: isPaused ? nil : state.endsAt))
    }
}

/// Takes the card down, and any card left by a process that is gone.
@_cdecl("dsk_workout_activity_end")
public func dsk_workout_activity_end() {
    if #available(iOS 16.2, *) {
        WorkoutActivityKeeper.shared.send(.end)
    }
}

/// The same for an app that is about to be terminated: waits up to a second, because whatever is
/// still on its way when the process dies never arrives and the card would count on by itself.
@_cdecl("dsk_workout_activity_end_now")
public func dsk_workout_activity_end_now() {
    if #available(iOS 16.2, *) {
        let done = DispatchSemaphore(value: 0)
        Task.detached {
            await WorkoutActivityKeeper.endAll()
            done.signal()
        }
        _ = done.wait(timeout: .now() + 1)
    }
}
#endif
