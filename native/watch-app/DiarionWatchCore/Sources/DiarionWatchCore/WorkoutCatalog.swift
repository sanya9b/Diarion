import Foundation

/// How an exercise treats the two sides of the body.
public enum ExerciseSides: String, Decodable, Sendable {
    /// Both sides work together.
    case none = "None"
    /// The sides take turns within the movement; nothing changes halfway.
    case alternating = "Alternating"
    /// One side is held, then the other: the segment is split in half.
    case each = "Each"
}

/// The three paces of a session (spec 22, D2).
public enum WorkoutLevel: String, Decodable, Sendable, CaseIterable {
    case beginner = "Beginner"
    case intermediate = "Intermediate"
    case advanced = "Advanced"
}

/// One exercise of the catalogue, as much of it as the watch reads. Names are not here: they come
/// from the phone app's resources, keyed by `id`.
public struct ExerciseDefinition: Decodable, Equatable, Sendable {
    public let id: String
    /// The group as the file names it ("Cardio", "Legs", …): kept as written, so that a group the
    /// file gains later does not make an old watch app refuse the whole catalogue.
    public let group: String
    public let sides: ExerciseSides
    /// The exercise a beginner does instead of this one, if there is one.
    public let easier: String?
    /// The exercise an advanced session does instead of this one, if there is one.
    public let harder: String?
    /// No jumping and no stamping.
    public let quiet: Bool
    /// The movement of the figure's model that shows the exercise; nil when the file names none.
    public let clip: String?
    /// Where the camera stands for the exercise; nil when the file does not say.
    public let camera: ExerciseCamera?
    /// True when the figure's model has the movement: only then is the figure shown doing it.
    public let animated: Bool

    private enum CodingKeys: String, CodingKey {
        case id, group, sides, easier, harder, quiet, clip, camera, animated
    }

    public init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        id = try values.decode(String.self, forKey: .id)
        group = try values.decode(String.self, forKey: .group)
        sides = try values.decodeIfPresent(ExerciseSides.self, forKey: .sides) ?? .none
        easier = try values.decodeIfPresent(String.self, forKey: .easier)
        harder = try values.decodeIfPresent(String.self, forKey: .harder)
        quiet = try values.decodeIfPresent(Bool.self, forKey: .quiet) ?? false
        clip = try values.decodeIfPresent(String.self, forKey: .clip)
        camera = try values.decodeIfPresent(ExerciseCamera.self, forKey: .camera)
        animated = try values.decodeIfPresent(Bool.self, forKey: .animated) ?? false
    }
}

/// Where the camera stands for an exercise, in degrees: yaw nought is the front of the figure and
/// ninety its left side; pitch is how far above the level of its middle.
public struct ExerciseCamera: Decodable, Equatable, Sendable {
    public let yaw: Double
    public let pitch: Double

    public init(yaw: Double, pitch: Double) {
        self.yaw = yaw
        self.pitch = pitch
    }
}

/// One row of the level table: seconds of work and of rest in the circuit.
public struct WorkoutLevelTiming: Decodable, Equatable, Sendable {
    public let level: WorkoutLevel
    public let workSeconds: Int
    public let restSeconds: Int
}

/// The numbers of a session that do not depend on the level.
public struct WorkoutTimingRules: Decodable, Equatable, Sendable {
    /// The "get ready" countdown before the first exercise.
    public let prepareSeconds: Int
    /// The length of the optional stretch; with `blockSegmentSeconds` the number of moves of either block.
    public let blockSeconds: Int
    /// How long one exercise of a stretch lasts.
    public let blockSegmentSeconds: Int
    /// How long one move of a warm-up lasts; a catalogue that names none warms up by the measure of the stretch.
    public let warmupSegmentSeconds: Int?

    /// One move of a warm-up, in seconds.
    public var warmupMoveSeconds: Int { warmupSegmentSeconds ?? blockSegmentSeconds }
}

/// A workout: exercises in the order they are done, each of them once. One with its own durations
/// keeps its pace whatever the level: one from the builder, or a catalogue program whose pace is
/// the point of it.
public struct WorkoutDefinition: Decodable, Equatable, Sendable {
    public let id: String
    public let exercises: [String]
    /// The one workout the Base tier may start (spec 22, D14).
    public let trial: Bool
    /// Promised to have no jumps: a level never swaps a jumping variant into it.
    public let quiet: Bool
    public let workSeconds: Int?
    public let restSeconds: Int?

    /// True when the workout brings its own durations instead of taking them from the level.
    public var hasOwnDurations: Bool { workSeconds != nil && restSeconds != nil }

    public init(id: String, exercises: [String], trial: Bool = false, quiet: Bool = false,
                workSeconds: Int? = nil, restSeconds: Int? = nil) {
        self.id = id
        self.exercises = exercises
        self.trial = trial
        self.quiet = quiet
        self.workSeconds = workSeconds
        self.restSeconds = restSeconds
    }

    private enum CodingKeys: String, CodingKey {
        case id, exercises, trial, quiet, workSeconds, restSeconds
    }

    public init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        id = try values.decode(String.self, forKey: .id)
        exercises = try values.decode([String].self, forKey: .exercises)
        trial = try values.decodeIfPresent(Bool.self, forKey: .trial) ?? false
        quiet = try values.decodeIfPresent(Bool.self, forKey: .quiet) ?? false
        workSeconds = try values.decodeIfPresent(Int.self, forKey: .workSeconds)
        restSeconds = try values.decodeIfPresent(Int.self, forKey: .restSeconds)
    }
}

/// Why a catalogue file was not taken.
public enum WorkoutCatalogError: Error, Equatable {
    /// Not the JSON this reader knows.
    case unreadable(String)
    /// Written for another schema: an old reader could misread it, so it does not try.
    case schema(Int)
    /// Readable, but it contradicts itself.
    case inconsistent(String)
}

/// The catalogue file (spec 22, R1): the same `workout-catalog.json` the phone app reads, so its
/// shape is a contract between C# and Swift. Keys this reader does not know are passed over.
public struct WorkoutCatalog: Sendable {
    /// The schema this reader understands; the C# side names the same number.
    public static let schemaVersion = 1

    public let timing: WorkoutTimingRules
    /// Every exercise of the file, in the file's order.
    public let exercises: [ExerciseDefinition]
    /// The exercises of the warm-up, in the order they are done.
    public let warmupExercises: [String]
    /// The exercises of the stretch, in the order they are done.
    public let stretchExercises: [String]
    public let workouts: [WorkoutDefinition]
    /// The workouts offered as ready programs, in the order of the phone app's screen.
    public let featured: [String]

    private let exercisesById: [String: ExerciseDefinition]
    private let levels: [WorkoutLevel: WorkoutLevelTiming]

    private struct File: Decodable {
        struct Blocks: Decodable {
            let warmup: [String]
            let stretch: [String]
        }

        let schemaVersion: Int
        let levels: [WorkoutLevelTiming]
        let timing: WorkoutTimingRules
        let exercises: [ExerciseDefinition]
        let blocks: Blocks
        let workouts: [WorkoutDefinition]
        let featured: [String]?
    }

    public init(data: Data) throws {
        let file: File
        do {
            file = try JSONDecoder().decode(File.self, from: data)
        } catch {
            throw WorkoutCatalogError.unreadable(String(describing: error))
        }

        guard file.schemaVersion == WorkoutCatalog.schemaVersion else {
            throw WorkoutCatalogError.schema(file.schemaVersion)
        }

        var exercises: [String: ExerciseDefinition] = [:]
        for exercise in file.exercises {
            guard exercises[exercise.id] == nil else {
                throw WorkoutCatalogError.inconsistent("the exercise '\(exercise.id)' is listed twice")
            }
            exercises[exercise.id] = exercise
        }

        var levels: [WorkoutLevel: WorkoutLevelTiming] = [:]
        for row in file.levels {
            guard row.workSeconds > 0, row.restSeconds >= 0 else {
                throw WorkoutCatalogError.inconsistent("the level \(row.level.rawValue) has no positive work time or a negative rest")
            }
            levels[row.level] = row
        }
        for level in WorkoutLevel.allCases where levels[level] == nil {
            throw WorkoutCatalogError.inconsistent("the level \(level.rawValue) has no row")
        }

        // The builder divides by the length of a block's exercise and takes a block's list round.
        guard file.timing.prepareSeconds >= 0, file.timing.blockSeconds >= 0, file.timing.blockSegmentSeconds > 0,
              (file.timing.warmupSegmentSeconds ?? 1) > 0 else {
            throw WorkoutCatalogError.inconsistent("the timing rules hold a negative or a zero length")
        }
        for (name, list) in [("warm-up", file.blocks.warmup), ("stretch", file.blocks.stretch)] {
            guard !list.isEmpty else {
                throw WorkoutCatalogError.inconsistent("the \(name) names no exercise")
            }
            for id in list where exercises[id] == nil {
                throw WorkoutCatalogError.inconsistent("the \(name) names the exercise '\(id)', which the catalogue does not have")
            }
        }

        for workout in file.workouts {
            guard !workout.exercises.isEmpty else {
                throw WorkoutCatalogError.inconsistent("the workout '\(workout.id)' has no exercises")
            }
            for id in workout.exercises where exercises[id] == nil {
                throw WorkoutCatalogError.inconsistent("the workout '\(workout.id)' names the exercise '\(id)', which the catalogue does not have")
            }
        }

        self.timing = file.timing
        self.exercises = file.exercises
        self.warmupExercises = file.blocks.warmup
        self.stretchExercises = file.blocks.stretch
        self.workouts = file.workouts
        self.featured = file.featured ?? []
        self.exercisesById = exercises
        self.levels = levels
    }

    public func findExercise(_ id: String) -> ExerciseDefinition? {
        exercisesById[id]
    }

    public func findWorkout(_ id: String) -> WorkoutDefinition? {
        workouts.first { $0.id == id }
    }

    /// Seconds of work and of rest at a level. Every level has a row: a file without one is refused.
    public func timing(for level: WorkoutLevel) -> WorkoutLevelTiming {
        guard let row = levels[level] else {
            preconditionFailure("The catalogue was read without the level \(level.rawValue)")
        }
        return row
    }
}
