import Foundation

/// Why a workout could not be laid out.
public enum WorkoutTimelineError: Error, Equatable {
    case noExercises(workout: String)
    case unknownExercise(workout: String, exercise: String)
    /// Own durations with no positive work time or a negative rest.
    case badDurations(workout: String)
}

/// Lays a workout out as a session (spec 22, R2, D2, D3). A pure function of its arguments and the
/// catalogue: no clock, no state. The Swift twin of `WorkoutTimelineBuilder` in Diarion.Core; the
/// two are held to the same examples, so a change to the rules is made in both or the tests say so.
///
/// A session is the workout's exercises once, in the order the workout lists them, with a rest
/// between two and none after the last. The level gives the seconds of work and of rest and may
/// put the easier or the harder form of an exercise in its place; a workout with its own durations
/// takes its seconds from itself and nothing from the level. The "get ready" countdown, the warm-up
/// and the stretch come on top.
public struct WorkoutTimelineBuilder: Sendable {
    private let catalog: WorkoutCatalog

    public init(catalog: WorkoutCatalog) {
        self.catalog = catalog
    }

    public func build(workout: WorkoutDefinition, level: WorkoutLevel, options: WorkoutOptions) throws -> WorkoutTimeline {
        guard !workout.exercises.isEmpty else {
            throw WorkoutTimelineError.noExercises(workout: workout.id)
        }
        for id in workout.exercises where catalog.findExercise(id) == nil {
            throw WorkoutTimelineError.unknownExercise(workout: workout.id, exercise: id)
        }

        let rules = catalog.timing
        let work: Int
        let rest: Int
        let circuit: [String]

        if let ownWork = workout.workSeconds, let ownRest = workout.restSeconds {
            // Its own seconds, whatever the level, and its exercises exactly as listed.
            guard ownWork > 0, ownRest >= 0 else {
                throw WorkoutTimelineError.badDurations(workout: workout.id)
            }
            work = ownWork
            rest = ownRest
            circuit = workout.exercises
        } else {
            let timing = catalog.timing(for: level)
            work = timing.workSeconds
            rest = timing.restSeconds
            circuit = workout.exercises.map { forLevel(workout: workout, id: $0, level: level) }
        }

        let warmup = options.warmup ? block(catalog.warmupExercises, rules: rules) : []
        let stretch = options.stretch ? block(catalog.stretchExercises, rules: rules) : []

        var segments: [WorkoutSegment] = []
        var clock = 0

        func add(_ kind: WorkoutSegmentKind, _ part: WorkoutSessionPart, _ exerciseId: String, _ duration: Int,
                 switchSideAt: Int? = nil) {
            segments.append(WorkoutSegment(
                index: segments.count,
                kind: kind,
                part: part,
                exerciseId: exerciseId,
                startSeconds: clock,
                durationSeconds: duration,
                switchSideAtSeconds: switchSideAt))
            clock += duration
        }

        func addWork(_ part: WorkoutSessionPart, _ exerciseId: String, _ duration: Int) {
            let eachSide = catalog.findExercise(exerciseId)?.sides == .each
            add(.work, part, exerciseId, duration, switchSideAt: eachSide ? duration / 2 : nil)
        }

        // A prepare or a rest belongs to the part it leads into, and names the exercise that follows.
        add(.prepare, warmup.isEmpty ? .circuit : .warmup, warmup.first ?? circuit[0], rules.prepareSeconds)

        for id in warmup {
            addWork(.warmup, id, rules.blockSegmentSeconds)
        }

        for (position, id) in circuit.enumerated() {
            if (position > 0 || !warmup.isEmpty) && rest > 0 {
                add(.rest, .circuit, id, rest)
            }
            addWork(.circuit, id, work)
        }

        if let firstOfStretch = stretch.first {
            if rest > 0 {
                add(.rest, .stretch, firstOfStretch, rest)
            }
            for id in stretch {
                addWork(.stretch, id, rules.blockSegmentSeconds)
            }
        }

        return WorkoutTimeline(
            workoutId: workout.id,
            level: level,
            segments: segments,
            totalSeconds: clock,
            circuitExercises: circuit.count)
    }

    /// The exercise this level does in place of the listed one. A quiet workout never gets a variant
    /// that is not quiet: "no jumps" is a promise the level must not break.
    private func forLevel(workout: WorkoutDefinition, id: String, level: WorkoutLevel) -> String {
        guard let exercise = catalog.findExercise(id) else {
            return id
        }

        let wanted: String?
        switch level {
        case .beginner: wanted = exercise.easier
        case .advanced: wanted = exercise.harder
        case .intermediate: wanted = nil
        }

        guard let variantId = wanted, let variant = catalog.findExercise(variantId) else {
            return id
        }
        if workout.quiet && !variant.quiet {
            return id
        }

        // A workout that already lists the variant would do it twice.
        return workout.exercises.contains(variantId) ? id : variantId
    }

    /// A warm-up or a stretch: the block's exercises in order, round again if the block is longer
    /// than the list. The catalogue is refused when a list is empty or a block's exercise has no length.
    private func block(_ exercises: [String], rules: WorkoutTimingRules) -> [String] {
        let count = max(1, rules.blockSeconds / rules.blockSegmentSeconds)
        return (0..<count).map { exercises[$0 % exercises.count] }
    }
}
