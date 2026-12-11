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

    /// Where a film stands at a moment: the frame that is on, the frame that comes after it (the
    /// film goes round), and how far in the second is shown through the first, from nought up to
    /// one. For a slow film that is how far it has come from the one to the other, so that the
    /// movement flows where its frames alone would step (the owner's word, 2026-12-11: the
    /// animation on the watch lagged badly). For a film with frames enough of its own it is
    /// nought: see `flowingFramesASecond`.
    public struct Place: Equatable, Sendable {
        public let frame: Int
        public let next: Int
        public let share: Double

        public init(frame: Int, next: Int, share: Double) {
            self.frame = frame
            self.next = next
            self.share = share
        }
    }

    /// A film with this many frames a second, or more, has frames enough of its own, and they
    /// are shown as they are. Such a film is a quick movement, and two frames of a quick
    /// movement laid over one another are two arms where there is one.
    public static let flowingFramesASecond: Double = 24

    /// Where a film of so many frames that takes so long stands, this many seconds into it.
    public static func place(at time: Double, of frames: Int, lasting seconds: Double) -> Place {
        guard frames > 1, seconds > 0, time.isFinite, time > 0 else {
            return Place(frame: 0, next: 0, share: 0)
        }

        let along = time.truncatingRemainder(dividingBy: seconds) / seconds * Double(frames)
        let frame = min(frames - 1, max(0, Int(along)))
        let next = (frame + 1) % frames
        guard Double(frames) / seconds < flowingFramesASecond else {
            return Place(frame: frame, next: next, share: 0)
        }

        return Place(frame: frame, next: next, share: min(1, max(0, along - Double(frame))))
    }

    /// Which frame a dimmed dial shows in this second of a stretch (the owner's word, 2026-12-11:
    /// the watch should not go dark in a workout). With the wrist down the system draws the
    /// screen about once a second, so a film cannot run there; what can be shown is one pose a
    /// second. A quick movement is shown as its two ends, the telling moment and the one half a
    /// turn from it. A slow one is shown as a pose for each second it takes, which is its own
    /// pace. The poses begin at the telling moment and are spread evenly over the film.
    public static func quietFrame(inSecond second: Int, of frames: Int, lasting seconds: Double, poster: Int) -> Int {
        guard frames > 1 else {
            return 0
        }

        let first = min(max(poster, 0), frames - 1)
        guard seconds.isFinite, seconds > 0 else {
            return first
        }

        let poses = min(frames, max(2, Int(min(seconds, Double(frames)).rounded())))
        let step = ((second % poses) + poses) % poses
        return (first + step * frames / poses) % frames
    }
}

/// What the dial of a stretch shows at a moment of it (the owner's word, 2026-12-10, after build
/// 66): the exercise being done stands inside the ring of the countdown from the first second; for
/// the last three seconds it is taken away, and the dial counts them: three, two, one.
public enum StretchFace: Equatable, Sendable {
    /// The exercise, this many seconds into its film.
    case film(at: Double)
    /// The last seconds of the stretch: the digit the dial shows, 3, 2 or 1.
    case finalCount(Int)

    /// How many seconds the dial counts at the end of a stretch.
    public static let finalSeconds = 3

    /// The face of a stretch of so many seconds that has run for `elapsed` of them and has
    /// `remaining` to go. The count begins when the digits read three. Only a stretch the engine
    /// counts down has one ("three, two, one" needs room): the dial and the sounds go together.
    public static func at(elapsed: Double, remaining: Double, of seconds: Int) -> StretchFace {
        guard elapsed.isFinite, remaining.isFinite else {
            return .film(at: 0)
        }

        if seconds >= WorkoutSessionEngine.countdownMinimumSeconds, remaining <= Double(finalSeconds) {
            return .finalCount(min(finalSeconds, max(1, Int(remaining.rounded(.up)))))
        }
        return .film(at: max(0, elapsed))
    }
}
