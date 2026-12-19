import Foundation
import HealthKit

/// What HealthKit has measured of a session so far. Nil where it has measured nothing yet.
struct WorkoutVitals: Equatable {
    /// Beats a minute, the latest reading.
    var heartRate: Double?
    /// Beats a minute, over the session so far.
    var averageHeartRate: Double?
    /// Kilocalories of activity, over the session so far.
    var activeCalories: Double?
}

/// The HealthKit side of a session on the watch (spec 22, D13, R15). While it runs, the watch keeps
/// the app going with the wrist down, which is what lets the taps come on time; it measures the
/// heart rate and the calories; and at the end the session is saved to Health as a workout.
///
/// Made only after the person said yes on the app's own screen (AC10). Used from the main thread;
/// HealthKit calls its delegates on a queue of its own, and what comes from there is passed on to
/// the main thread.
final class HealthSession: NSObject {
    static let store = HKHealthStore()

    private static let heartRate = HKQuantityType(.heartRate)
    private static let activeEnergy = HKQuantityType(.activeEnergyBurned)

    /// Sessions that were told to end and have not finished saving. An ended session's screen may be
    /// closed before HealthKit is done, and the object must live until then.
    private static var ending: [HealthSession] = []

    static var isAvailable: Bool {
        HKHealthStore.isHealthDataAvailable()
    }

    /// Shows the system's sheet about Health, when it has not been answered yet, and calls back on
    /// the main thread when the person is through with it. What they answered there the app is not
    /// told for the data it reads; a session simply measures nothing where it was not allowed to.
    static func askForAccess(_ done: @escaping () -> Void) {
        let toSave: Set<HKSampleType> = [HKObjectType.workoutType()]
        let toRead: Set<HKObjectType> = [heartRate, activeEnergy]
        store.requestAuthorization(toShare: toSave, read: toRead) { _, _ in
            DispatchQueue.main.async(execute: done)
        }
    }

    /// Called on the main thread with every new measurement.
    var onVitals: ((WorkoutVitals) -> Void)?

    private let session: HKWorkoutSession
    private let builder: HKLiveWorkoutBuilder
    private var endedAt: Date?
    private var keepsWorkout = true

    /// Told once, on the main thread, when the session is closed: the final measurements, or nil
    /// when HealthKit failed, and whether Health now holds the workout.
    private var onEnded: ((WorkoutVitals?, Bool) -> Void)?

    /// True once HealthKit said the session failed; it will not answer a request to stop.
    private var failed = false

    /// Starts a workout of Health; nil when the system would not start one.
    init?(startingAt start: Date) {
        // Exercises with the body's own weight, at home: what Health calls functional strength training.
        let configuration = HKWorkoutConfiguration()
        configuration.activityType = .functionalStrengthTraining
        configuration.locationType = .indoor

        guard let session = try? HKWorkoutSession(healthStore: HealthSession.store, configuration: configuration) else {
            return nil
        }

        self.session = session
        self.builder = session.associatedWorkoutBuilder()
        super.init()

        builder.dataSource = HKLiveWorkoutDataSource(healthStore: HealthSession.store, workoutConfiguration: configuration)
        session.delegate = self
        builder.delegate = self
        session.startActivity(with: start)
        builder.beginCollection(withStart: start) { _, _ in
        }
    }

    func pause() {
        session.pause()
    }

    func resume() {
        session.resume()
    }

    /// Ends the session at the moment the workout ended. A workout that is not kept is thrown away
    /// and never reaches Health. `done` is called on the main thread when HealthKit is through, with
    /// the final measurements: the numbers of the whole session, which the last reading during it
    /// may have been short of; and with whether the workout is in Health now, which a session the
    /// phone led tells the phone (spec 22, R17).
    func end(at date: Date, keepingWorkout: Bool, then done: @escaping (WorkoutVitals?, Bool) -> Void) {
        guard endedAt == nil else {
            return
        }

        endedAt = date
        keepsWorkout = keepingWorkout
        guard !failed else {
            done(nil, false)
            return
        }

        onEnded = done
        HealthSession.ending.append(self)
        session.stopActivity(with: date)
    }

    /// The session is closed, saved or not: says so once and lets go of the object.
    private func closed(with vitals: WorkoutVitals?, saved: Bool) {
        DispatchQueue.main.async {
            let tell = self.onEnded
            self.onEnded = nil
            HealthSession.ending.removeAll { $0 === self }
            tell?(vitals, saved)
        }
    }

    private static func measurements(of builder: HKLiveWorkoutBuilder) -> WorkoutVitals {
        let beatsAMinute = HKUnit.count().unitDivided(by: .minute())
        let pulse = builder.statistics(for: heartRate)
        let energy = builder.statistics(for: activeEnergy)
        return WorkoutVitals(
            heartRate: pulse?.mostRecentQuantity()?.doubleValue(for: beatsAMinute),
            averageHeartRate: pulse?.averageQuantity()?.doubleValue(for: beatsAMinute),
            activeCalories: energy?.sumQuantity()?.doubleValue(for: .kilocalorie()))
    }
}

extension HealthSession: HKWorkoutSessionDelegate {
    func workoutSession(_ workoutSession: HKWorkoutSession, didChangeTo toState: HKWorkoutSessionState,
                        from fromState: HKWorkoutSessionState, date: Date) {
        // The builder is closed only after the session has stopped, as HealthKit asks.
        guard toState == .stopped else {
            return
        }

        let builder = self.builder
        let keepsWorkout = self.keepsWorkout
        builder.endCollection(withEnd: endedAt ?? date) { _, _ in
            // The collection is closed: these are the numbers of the whole session.
            let vitals = HealthSession.measurements(of: builder)
            if keepsWorkout {
                builder.finishWorkout { workout, _ in
                    workoutSession.end()
                    self.closed(with: vitals, saved: workout != nil)
                }
            } else {
                builder.discardWorkout()
                workoutSession.end()
                self.closed(with: vitals, saved: false)
            }
        }
    }

    func workoutSession(_ workoutSession: HKWorkoutSession, didFailWithError error: Error) {
        // The workout goes on by the app's own clock; only the measuring and the saving are lost.
        DispatchQueue.main.async {
            self.failed = true
        }
        closed(with: nil, saved: false)
    }
}

extension HealthSession: HKLiveWorkoutBuilderDelegate {
    func workoutBuilder(_ workoutBuilder: HKLiveWorkoutBuilder, didCollectDataOf collectedTypes: Set<HKSampleType>) {
        let vitals = HealthSession.measurements(of: workoutBuilder)

        DispatchQueue.main.async { [weak self] in
            self?.onVitals?(vitals)
        }
    }

    func workoutBuilderDidCollectEvent(_ workoutBuilder: HKLiveWorkoutBuilder) {
    }
}
