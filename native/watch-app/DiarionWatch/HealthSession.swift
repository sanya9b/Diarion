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
    /// and never reaches Health.
    func end(at date: Date, keepingWorkout: Bool) {
        guard endedAt == nil else {
            return
        }

        endedAt = date
        keepsWorkout = keepingWorkout
        HealthSession.ending.append(self)
        session.stopActivity(with: date)
    }

    private func forget() {
        DispatchQueue.main.async {
            HealthSession.ending.removeAll { $0 === self }
        }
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
            if keepsWorkout {
                builder.finishWorkout { _, _ in
                    workoutSession.end()
                    self.forget()
                }
            } else {
                builder.discardWorkout()
                workoutSession.end()
                self.forget()
            }
        }
    }

    func workoutSession(_ workoutSession: HKWorkoutSession, didFailWithError error: Error) {
        // The workout goes on by the app's own clock; only the measuring and the saving are lost.
        forget()
    }
}

extension HealthSession: HKLiveWorkoutBuilderDelegate {
    func workoutBuilder(_ workoutBuilder: HKLiveWorkoutBuilder, didCollectDataOf collectedTypes: Set<HKSampleType>) {
        let beatsAMinute = HKUnit.count().unitDivided(by: .minute())
        let pulse = workoutBuilder.statistics(for: HealthSession.heartRate)
        let energy = workoutBuilder.statistics(for: HealthSession.activeEnergy)
        let vitals = WorkoutVitals(
            heartRate: pulse?.mostRecentQuantity()?.doubleValue(for: beatsAMinute),
            averageHeartRate: pulse?.averageQuantity()?.doubleValue(for: beatsAMinute),
            activeCalories: energy?.sumQuantity()?.doubleValue(for: .kilocalorie()))

        DispatchQueue.main.async { [weak self] in
            self?.onVitals?(vitals)
        }
    }

    func workoutBuilderDidCollectEvent(_ workoutBuilder: HKLiveWorkoutBuilder) {
    }
}
