import Foundation

/// The clock a session on the watch counts by (the owner's word, 2026-12-11: the timer of an
/// exercise or of a rest freezes at some moment and then comes back): the time of day at the moment
/// the clock was made, carried on by a clock that nobody sets.
///
/// The watch's own time of day is corrected from the phone now and then. A session counted by it
/// stands still for as long as the time of day was set back (the engine holds a session where it
/// was until the clock catches up), or jumps by as much as it was set forward. This clock never
/// goes back, and it runs on while the watch sleeps.
public struct SteadyClock: Sendable {
    private let origin: Date
    private let started: ContinuousClock.Instant

    public init(startingAt origin: Date = Date()) {
        self.origin = origin
        self.started = ContinuousClock.now
    }

    /// The time of day by this clock.
    public func now() -> Date {
        let passed = started.duration(to: ContinuousClock.now).components
        return origin.addingTimeInterval(Double(passed.seconds) + Double(passed.attoseconds) / 1e18)
    }
}
