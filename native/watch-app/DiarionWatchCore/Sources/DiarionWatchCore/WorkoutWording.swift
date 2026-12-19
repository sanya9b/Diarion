import Foundation

/// The small rules of wording behind the watch's screens, kept here so that `swift test` holds them
/// to what the phone app says (`WorkoutText` in Diarion.Core). The words themselves come from the
/// phone app's dictionary; these are only the rules for putting them together.
public enum WorkoutWording {
    /// Which form of "N exercises" a count takes.
    public enum CountForm: Equatable, Sendable {
        case one
        case few
        case many
    }

    /// Ukrainian has three forms (1 вправа, 3 вправи, 12 вправ) and picks by the last digits; any
    /// other language gets the singular for one only.
    public static func countForm(_ count: Int, ukrainian: Bool) -> CountForm {
        guard ukrainian else {
            return count == 1 ? .one : .many
        }

        let lastDigit = count % 10
        let lastTwo = count % 100
        if lastDigit == 1 && lastTwo != 11 {
            return .one
        }
        if (2...4).contains(lastDigit) && !(12...14).contains(lastTwo) {
            return .few
        }
        return .many
    }

    /// A length of time as a clock shows it: 480 seconds are "8:00". A second that has begun counts.
    public static func clock(_ seconds: Double) -> String {
        let whole = Int(max(0, seconds).rounded(.up))
        let rest = whole % 60
        return "\(whole / 60):" + (rest < 10 ? "0" : "") + "\(rest)"
    }

    /// Puts the arguments where a string of the dictionary marks their places: {0}, {1} and so on.
    public static func fill(_ template: String, _ arguments: [String]) -> String {
        var text = template
        for (index, argument) in arguments.enumerated() {
            text = text.replacingOccurrences(of: "{\(index)}", with: argument)
        }
        return text
    }
}

public extension WorkoutCatalog {
    /// The workouts offered as ready programs, in the order of the phone app's screen. A file that
    /// names none offers every workout it has.
    var programs: [WorkoutDefinition] {
        let named = featured.compactMap { findWorkout($0) }
        return named.isEmpty ? workouts : named
    }
}

public extension WorkoutTimeline {
    /// How many exercises the session holds, the warm-up and the stretch counted.
    var exerciseCount: Int {
        segments.filter { $0.kind == .work }.count
    }

    /// Which exercise of the session a segment is, counted from one; nil for a segment that is not work.
    func exerciseNumber(atSegment index: Int) -> Int? {
        guard segments.indices.contains(index), segments[index].kind == .work else {
            return nil
        }
        return segments[...index].filter { $0.kind == .work }.count
    }
}
