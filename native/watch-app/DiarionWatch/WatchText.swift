import Foundation
import DiarionWatchCore

/// The words on the watch's screens. All of them come from the phone app's dictionary: the build
/// writes them into Localizable.strings (scripts/gen-watch-resources.py), in English and Ukrainian.
/// The watch speaks the language chosen in the phone app once the phone has said which; until then
/// the one its own language asks for, English for any other.
enum WatchText {
    /// The language of the phone app, "uk" or "en"; nil for the watch's own. Set from the main thread.
    static var language: String? = nil {
        didSet {
            words = WatchText.bundle(of: language)
        }
    }

    /// Where the words are looked up: the folder of one language, or the app's own choice.
    private static var words = Bundle.main

    private static func bundle(of language: String?) -> Bundle {
        guard let language = language,
              let folder = Bundle.main.path(forResource: language, ofType: "lproj"),
              let found = Bundle(path: folder) else {
            return Bundle.main
        }

        return found
    }

    /// A string of the watch's own screens, by its name in the dictionary.
    static func string(_ key: String) -> String {
        words.localizedString(forKey: key, value: nil, table: nil)
    }

    /// A string with places for arguments, filled.
    static func format(_ key: String, _ arguments: String...) -> String {
        WorkoutWording.fill(string(key), arguments)
    }

    /// The name of an exercise; its id when the dictionary has none, as on the phone.
    static func exercise(_ id: String) -> String {
        words.localizedString(forKey: "exercise." + id, value: id, table: nil)
    }

    /// The name of a workout the app ships with.
    static func workout(_ id: String) -> String {
        words.localizedString(forKey: "workout." + id, value: id, table: nil)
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
        (language ?? Bundle.main.preferredLocalizations.first) == "uk"
    }
}
