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

    /// The film this many seconds into it: the frame that is on, the one that comes after it, and
    /// how far the film has come from the first to the second, from nought up to one. The film
    /// goes round.
    func moment(at time: Double) -> (on: UIImage, next: UIImage, share: Double) {
        let place = PoseFilm.place(at: time, of: frames.count, lasting: seconds)
        return (frames[place.frame], frames[place.next], place.share)
    }

    /// The telling moment of the exercise, for a person who asked for less motion.
    var still: UIImage {
        frames[min(max(poster, 0), frames.count - 1)]
    }
}

/// What the shelf has of an exercise: a film, or the still pose a pack of an early build held.
enum ShelfPicture {
    case film(ShelfFilm)
    case still(UIImage)
}

/// What the watch shows of an exercise (spec 22, D12): a figure doing the movement. Two packs of
/// films stand behind it. One ships inside the app: every exercise, done by the figure as it is
/// before a person has changed anything about it, so the movement is there from the first launch
/// and with no phone in reach. The other is the person's own figure in the person's own colours,
/// drawn on the phone and sent as one file; it lies in the app's own folder as it came, and once
/// it is there its films are the ones shown. A film is read out of its pack, and cut into its
/// frames, when a session first shows that exercise.
/// Used from the main thread only, except `stagingPlace`, which only names a file.
final class PoseShelf {
    /// The pack inside the app: `Films/exercise-films.bin` of the project.
    static let shippedPack = (name: "exercise-films", kind: "bin")

    /// The pack the phone sent; nil until one has come.
    private var pack: PosePack?

    /// The pack that ships with the app.
    private let shipped: PosePack?

    /// What was shown last, newest last. Two are kept, the exercise being done and the one that
    /// comes: a film is a few megabytes of pixels once it is cut.
    private var shown: [(id: String, picture: ShelfPicture)] = []

    /// Exercises the pack has nothing usable of: not looked up again on every redraw.
    private var missing: Set<String> = []

    init() {
        pack = PoseShelf.read(PoseShelf.place(named: "poses.bin"))
        shipped = PoseShelf.read(
            Bundle.main.url(forResource: PoseShelf.shippedPack.name, withExtension: PoseShelf.shippedPack.kind))
    }

    /// The name of the pack the phone sent; nil when none has come. The phone is told it, and
    /// sends another pack only when this is not the one it would send. The pack that ships with
    /// the app has no say here: the phone is to send the person's own figure all the same.
    var packName: String? {
        pack?.name
    }

    /// The film of an exercise; nil for an exercise neither pack has anything of.
    func picture(of exerciseId: String) -> ShelfPicture? {
        if let kept = shown.first(where: { $0.id == exerciseId }) {
            return kept.picture
        }
        guard !missing.contains(exerciseId) else {
            return nil
        }
        guard let picture = find(exerciseId) else {
            missing.insert(exerciseId)
            return nil
        }

        shown.append((id: exerciseId, picture: picture))
        if shown.count > 2 {
            shown.removeFirst()
        }
        return picture
    }

    /// The person's own film when the phone has sent one; else the film that ships with the app;
    /// else the still pose that a pack of an early build held.
    private func find(_ exerciseId: String) -> ShelfPicture? {
        let own = PoseShelf.picture(of: exerciseId, in: pack)
        if case .film? = own {
            return own
        }

        return PoseShelf.picture(of: exerciseId, in: shipped) ?? own
    }

    private static func picture(of exerciseId: String, in pack: PosePack?) -> ShelfPicture? {
        guard let data = pack?.picture(of: exerciseId) else {
            return nil
        }

        return picture(from: data)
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
    /// pixels, and each frame is copied out of those into a small picture of its own. A frame
    /// that is only a window into the strip keeps the whole strip behind it, ten megabytes of a
    /// long film, and what the drawing system then holds for each frame shown is its own affair;
    /// a frame of its own is its two hundred pixels square and nothing more.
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
        frames.reserveCapacity(film.frames)
        for index in 0..<film.frames {
            guard let window = pixels.cropping(to: CGRect(x: index * width, y: 0, width: width, height: height)),
                  let frame = plainPixels(of: window) else {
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
    private static func canvas(width: Int, height: Int) -> CGContext? {
        CGContext(
            data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
            space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
    }
}

#if targetEnvironment(simulator)
extension PoseShelf {
    /// For the screens CI shoots on a simulator: `-film 1.5` at launch holds every film at that
    /// many seconds into it, wherever the clock has come to. A screenshot cannot wait for the
    /// right moment of a movement. Nought when not asked for. Never compiled for a watch.
    static let heldFilmTime = UserDefaults.standard.double(forKey: "film")
}
#endif
