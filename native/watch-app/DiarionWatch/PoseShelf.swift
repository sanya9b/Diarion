import CoreGraphics
import Foundation
import UIKit
import DiarionWatchCore

/// A film of an exercise ready to be shown: its frames cut apart, and how they are played.
struct ShelfFilm {
    /// Never empty.
    let frames: [UIImage]
    /// How long the movement takes when it is played once.
    let seconds: Double
    /// The frame a still picture of the exercise shows, counted from nought.
    let poster: Int

    /// The frame that is on, this many seconds into the film. The film goes round.
    func frame(at time: Double) -> UIImage {
        frames[PoseFilm.frame(at: time, of: frames.count, lasting: seconds)]
    }

    /// The telling moment of the exercise, for a person who asked for less motion.
    var still: UIImage {
        frames[min(max(poster, 0), frames.count - 1)]
    }
}

/// What the shelf has of an exercise: a film, or the still pose a pack of an earlier build held.
enum ShelfPicture {
    case film(ShelfFilm)
    case still(UIImage)
}

/// What the watch shows of an exercise (spec 22, D12): the person's own figure in the person's own
/// colours doing the movement, drawn on the phone and sent as one pack of films. The pack lies in
/// the app's own folder as it came; a film is read out of it, and cut into its frames, when a
/// session first shows that exercise. Without a pack the session shows the countdown alone.
/// Used from the main thread only, except `stagingPlace`, which only names a file.
final class PoseShelf {
    private var pack: PosePack?

    /// What was shown last, newest last. Two are kept, the exercise being done and the one that
    /// comes: a film is a few megabytes of pixels once it is cut.
    private var shown: [(id: String, picture: ShelfPicture)] = []

    /// Exercises the pack has nothing usable of: not looked up again on every redraw.
    private var missing: Set<String> = []

    init() {
        pack = PoseShelf.read(PoseShelf.place(named: "poses.bin"))
    }

    /// The name of the pack on the shelf; nil when there is none. The phone is told it, and sends
    /// another pack only when this is not the one it would send.
    var packName: String? {
        pack?.name
    }

    /// The film of an exercise, or its still pose from a pack of an earlier build; nil when the
    /// phone has sent neither.
    func picture(of exerciseId: String) -> ShelfPicture? {
        #if targetEnvironment(simulator)
        if PoseShelf.showsStandIns {
            return PoseShelf.standInFilm.map { ShelfPicture.film($0) }
        }
        #endif

        if let kept = shown.first(where: { $0.id == exerciseId }) {
            return kept.picture
        }
        guard !missing.contains(exerciseId) else {
            return nil
        }
        guard let data = pack?.picture(of: exerciseId), let picture = PoseShelf.picture(from: data) else {
            missing.insert(exerciseId)
            return nil
        }

        shown.append((id: exerciseId, picture: picture))
        if shown.count > 2 {
            shown.removeFirst()
        }
        return picture
    }

    /// Takes a pack that has just arrived in place of the one on the shelf. False when the file is
    /// not a pack: it is thrown away and the shelf stays as it was.
    func take(fileAt arrived: URL) -> Bool {
        guard PoseShelf.read(arrived) != nil, let place = PoseShelf.place(named: "poses.bin") else {
            try? FileManager.default.removeItem(at: arrived)
            return false
        }

        try? FileManager.default.removeItem(at: place)
        do {
            try FileManager.default.moveItem(at: arrived, to: place)
        } catch {
            try? FileManager.default.removeItem(at: arrived)
        }

        pack = PoseShelf.read(place)
        shown = []
        missing = []
        return pack != nil
    }

    /// Where a file that has just come from the phone is put before the shelf looks at it. The
    /// system deletes what it brought as soon as its call returns, so the file is moved at once.
    static func stagingPlace() -> URL? {
        place(named: "poses.arrived")
    }

    private static func place(named name: String) -> URL? {
        guard let folder = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first else {
            return nil
        }

        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        return folder.appendingPathComponent(name)
    }

    private static func read(_ file: URL?) -> PosePack? {
        guard let file = file, let data = try? Data(contentsOf: file, options: .mappedIfSafe) else {
            return nil
        }

        return PosePack(data: data)
    }

    /// A picture of the pack as what it is: a film, or a still pose.
    private static func picture(from data: Data) -> ShelfPicture? {
        if let film = PoseFilm(data: data) {
            return cut(film).map { ShelfPicture.film($0) }
        }

        return UIImage(data: data).map { ShelfPicture.still($0) }
    }

    /// Cuts the picture of a film into its frames. The picture is unpacked once, into plain
    /// pixels: a frame cut out of those costs nothing, where a frame cut out of the JPEG itself
    /// would have it unpacked again each time the frame is drawn.
    private static func cut(_ film: PoseFilm) -> ShelfFilm? {
        guard let strip = UIImage(data: film.picture)?.cgImage else {
            return nil
        }

        let width = strip.width / film.frames
        let height = strip.height
        guard width > 0, height > 0, let pixels = plainPixels(of: strip) else {
            return nil
        }

        var frames: [UIImage] = []
        for index in 0..<film.frames {
            guard let frame = pixels.cropping(to: CGRect(x: index * width, y: 0, width: width, height: height)) else {
                return nil
            }
            frames.append(UIImage(cgImage: frame))
        }

        return ShelfFilm(frames: frames, seconds: film.seconds, poster: film.poster)
    }

    private static func plainPixels(of image: CGImage) -> CGImage? {
        guard let context = canvas(width: image.width, height: image.height) else {
            return nil
        }

        context.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        return context.makeImage()
    }

    /// Plain pixels to draw into, with no transparency: the films stand on black.
    fileprivate static func canvas(width: Int, height: Int) -> CGContext? {
        CGContext(
            data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
            space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
    }
}

#if targetEnvironment(simulator)
extension PoseShelf {
    /// For the screens CI shoots on a simulator, which has no phone to send a pack: `-poses 1` at
    /// launch puts a stand-in film where the phone's would be, to show how the screen is laid out
    /// with one. Never compiled for a watch.
    static let showsStandIns = UserDefaults.standard.bool(forKey: "poses")

    /// `-film 1` beside it: the screen shows the film whatever second of the stretch it is, and
    /// without it the countdown. A screenshot cannot wait for the right second.
    static let showsFilmFace = UserDefaults.standard.bool(forKey: "film")

    /// A plain figure on black that bends its knees and straightens again, eight frames of it,
    /// drawn here: nothing of the person's own figure exists on a simulator.
    static let standInFilm: ShelfFilm? = {
        let side = 200
        var frames: [UIImage] = []
        for step in 0..<8 {
            guard let context = PoseShelf.canvas(width: side, height: side) else {
                return nil
            }

            context.setFillColor(gray: 0, alpha: 1)
            context.fill(CGRect(x: 0, y: 0, width: side, height: side))

            // Down and up again. The drawing counts from the bottom: the feet stay where they
            // are, and everything above them comes down by as much as the knees bend.
            let bend = CGFloat(step <= 4 ? step : 8 - step) * 10
            context.setFillColor(gray: 0.92, alpha: 1)
            context.fillEllipse(in: CGRect(x: 82, y: 148 - bend, width: 36, height: 36))
            context.fill(CGRect(x: 78, y: 86 - bend, width: 44, height: 58))
            context.fill(CGRect(x: 78, y: 20, width: 16, height: 62 - bend))
            context.fill(CGRect(x: 106, y: 20, width: 16, height: 62 - bend))

            guard let frame = context.makeImage() else {
                return nil
            }
            frames.append(UIImage(cgImage: frame))
        }

        return ShelfFilm(frames: frames, seconds: 2, poster: 4)
    }()
}
#endif
