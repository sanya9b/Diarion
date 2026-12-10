import Foundation
import UIKit
import DiarionWatchCore

/// The static poses the watch shows beside the countdown (spec 22, D12): the person's own figure in
/// the person's own colours, drawn on the phone and sent as one pack. The pack lies in the app's
/// own folder as it came; a picture is read out of it when a session first shows that exercise.
/// Without a pack the session shows the countdown alone, as it did before there were poses.
/// Used from the main thread only, except `stagingPlace`, which only names a file.
final class PoseShelf {
    private var pack: PosePack?
    private var images: [String: UIImage] = [:]

    init() {
        pack = PoseShelf.read(PoseShelf.place(named: "poses.bin"))
    }

    /// The name of the pack on the shelf; nil when there is none. The phone is told it, and sends
    /// another pack only when this is not the one it would send.
    var packName: String? {
        pack?.name
    }

    /// The pose of an exercise; nil when the phone has sent none.
    func image(of exerciseId: String) -> UIImage? {
        #if targetEnvironment(simulator)
        if PoseShelf.showsStandIns {
            return PoseShelf.standIn
        }
        #endif

        if let kept = images[exerciseId] {
            return kept
        }
        guard let data = pack?.picture(of: exerciseId), let image = UIImage(data: data) else {
            return nil
        }

        images[exerciseId] = image
        return image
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
        images = [:]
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
}

#if targetEnvironment(simulator)
extension PoseShelf {
    /// For the screens CI shoots on a simulator, which has no phone to send a pack: `-poses 1` at
    /// launch puts a stand-in picture where a pose would be, to show how the screen is laid out
    /// with one. Never compiled for a watch.
    static let showsStandIns = UserDefaults.standard.bool(forKey: "poses")

    /// A plain figure on black as PNG, read the way a pose from the phone is read. (A system symbol
    /// stood here first and drew black on black: the screen showed room for a pose and no pose.)
    static let standIn: UIImage? = Data(base64Encoded: standInPNG).flatMap { UIImage(data: $0) }

    private static let standInPNG = "iVBORw0KGgoAAAANSUhEUgAAAFAAAABQAQMAAAC032DuAAAABlBMVEXs7OwAAAC1bLZoAAAA5klEQVR42s2SMW4EIRAEazDSEW7sxPsUnuKn8DJrzy/hMocEDgjwtoNjZy+1ZEsmKo166J4BE8cJ/DZ+rQBIUrtIUgBoYwpE3dkgwF6AV4gwNpMaBIgV9gUChAZjhQD2CR/5bvEGt3LHl2zv061lu0y3VC3NOLGFZWIYcQUiYH3kI2RBkpCk+uR5l+gDpeQY/2hn/wzHQ7U79rPqrwnsjvWhTY4bACbAisohyNsUyLxtD2v1G5Y2cZxb7yl1F8QxsS2n8Rr2iRU7qltG55il3B+yyNuuM4+km1TnJ3gGO6JDT44/Xeo3DhdplUGqL88AAAAASUVORK5CYII="
}
#endif
