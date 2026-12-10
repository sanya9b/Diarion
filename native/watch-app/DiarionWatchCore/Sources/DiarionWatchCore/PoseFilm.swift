import Foundation

/// A film of an exercise as the phone draws it (spec 22, D12): the movement gone through once, its
/// frames side by side in one picture (JPEG), and before the picture one line of text that says how
/// to play it:
///
///     DIARION-FILM 1 16 2000 7
///     …the bytes of the picture…
///
/// sixteen frames, two seconds for the whole movement, and frame seven (counted from nought) is the
/// moment a still picture of the exercise shows. A film is what a pack of poses (`PosePack`) holds
/// for an exercise, where a still picture used to be. The phone writes it with `WatchFilm.Wrap` of
/// Diarion.Core; the two are held to the same example in `Diarion.Tests/Fixtures/watch-messages`.
public struct PoseFilm: Sendable, Equatable {
    public static let header = "DIARION-FILM 1"

    /// More frames than this is not a film the phone draws; a number like that is a damaged line.
    public static let mostFrames = 64

    /// A movement shorter than a tenth of a second or longer than a minute is not one.
    public static let leastMilliseconds = 100
    public static let mostMilliseconds = 60_000

    public let frames: Int
    /// How long the movement takes when it is played once.
    public let seconds: Double
    /// The frame a still picture of the exercise shows, counted from nought.
    public let poster: Int
    /// The frames side by side in one picture.
    public let picture: Data

    /// Nil for bytes that are not a film: a still picture from a pack of an earlier build is one
    /// such, and is shown as the still it is.
    public init?(data: Data) {
        // The line is short: bytes whose first hundred hold no line end are not a film.
        guard let lineEnd = data.prefix(100).firstIndex(of: UInt8(ascii: "\n")),
              let line = String(data: data.subdata(in: data.startIndex..<lineEnd), encoding: .ascii),
              line.hasPrefix(PoseFilm.header + " ") else {
            return nil
        }

        let numbers = line.dropFirst(PoseFilm.header.count + 1).split(separator: " ", omittingEmptySubsequences: false)
        guard numbers.count == 3,
              let frames = PoseFilm.number(numbers[0]),
              let milliseconds = PoseFilm.number(numbers[1]),
              let poster = PoseFilm.number(numbers[2]),
              (1...PoseFilm.mostFrames).contains(frames),
              (PoseFilm.leastMilliseconds...PoseFilm.mostMilliseconds).contains(milliseconds),
              poster < frames else {
            return nil
        }

        let pictureStart = lineEnd + 1
        guard pictureStart < data.endIndex else {
            return nil
        }

        self.frames = frames
        self.seconds = Double(milliseconds) / 1000
        self.poster = poster
        self.picture = data.subdata(in: pictureStart..<data.endIndex)
    }

    /// Digits and nothing else: no sign, no space, no more of them than a number here can have.
    private static func number(_ text: Substring) -> Int? {
        guard !text.isEmpty, text.count <= 6, text.allSatisfy({ $0.isASCII && $0.isNumber }) else {
            return nil
        }
        return Int(text)
    }

    /// Which frame is on, this many seconds into a film of so many frames that takes so long. The
    /// film goes round: after its last frame comes its first.
    public static func frame(at time: Double, of frames: Int, lasting seconds: Double) -> Int {
        guard frames > 1, seconds > 0, time.isFinite, time > 0 else {
            return 0
        }

        let turn = time.truncatingRemainder(dividingBy: seconds) / seconds
        return min(frames - 1, max(0, Int(turn * Double(frames))))
    }

    public func frame(at time: Double) -> Int {
        PoseFilm.frame(at: time, of: frames, lasting: seconds)
    }
}

/// What the screen of a stretch shows at a moment of it (the owner's word, 2026-12-10): the
/// countdown for the first three seconds and for the last three, and between them the exercise
/// being done.
public enum StretchFace: Equatable, Sendable {
    case countdown
    /// The film, this many seconds into it.
    case film(at: Double)

    /// How long the countdown stands at each end of a stretch.
    public static let edgeSeconds = 3.0

    /// Less film than this between the two countdowns is not worth the change of picture: such a
    /// stretch shows the countdown all the way.
    public static let leastFilmSeconds = 2.0

    /// The face of a stretch that has run for `elapsed` seconds and has `remaining` to go. The last
    /// countdown begins when the digits read three.
    public static func at(elapsed: Double, remaining: Double) -> StretchFace {
        guard elapsed.isFinite, remaining.isFinite else {
            return .countdown
        }

        // A hair of give: the two numbers come from a clock, and eight seconds must not come out
        // as a hair less than eight.
        let between = elapsed + remaining - 2 * edgeSeconds
        guard between >= leastFilmSeconds - 0.05, elapsed >= edgeSeconds, remaining > edgeSeconds else {
            return .countdown
        }
        return .film(at: elapsed - edgeSeconds)
    }
}
