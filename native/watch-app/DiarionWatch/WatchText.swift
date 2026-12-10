import Foundation
import DiarionWatchCore

/// The words on the watch's screens. All of them come from the phone app's dictionary: the build
/// writes them into Localizable.strings (scripts/gen-watch-resources.py), in English and Ukrainian,
/// and the watch shows the one its own language asks for, English for any other.
enum WatchText {
    /// A string of the watch's own screens, by its name in the dictionary.
    static func string(_ key: String) -> String {
        Bundle.main.localizedString(forKey: key, value: nil, table: nil)
    }

    /// A string with places for arguments, filled.
    static func format(_ key: String, _ arguments: String...) -> String {
        WorkoutWording.fill(string(key), arguments)
    }

    /// The name of an exercise; its id when the dictionary has none, as on the phone.
    static func exercise(_ id: String) -> String {
        Bundle.main.localizedString(forKey: "exercise." + id, value: id, table: nil)
    }

    /// The name of a workout the app ships with.
    static func workout(_ id: String) -> String {
        Bundle.main.localizedString(forKey: "workout." + id, value: id, table: nil)
    }

    static func level(_ level: WorkoutLevel) -> String {
        string("WorkoutLevel" + level.rawValue)
    }

    /// "12 exercises", the noun in the form the number asks for.
    static func exerciseCount(_ count: Int) -> String {
        let key: String
        switch WorkoutWording.countForm(count, ukrainian: isUkrainian) {
        case .one: key = "WorkoutExercisesOne"
        case .few: key = "WorkoutExercisesFew"
        case .many: key = "WorkoutExercisesMany"
        }
        return format(key, String(count))
    }

    /// "8:00 · 12 exercises": how long a session takes and how much is in it.
    static func detail(of timeline: WorkoutTimeline) -> String {
        WorkoutWording.clock(Double(timeline.totalSeconds)) + " · " + exerciseCount(timeline.exerciseCount)
    }

    private static var isUkrainian: Bool {
        Bundle.main.preferredLocalizations.first == "uk"
    }
}
