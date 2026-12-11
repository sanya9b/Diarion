import Foundation

/// The static poses of the exercises as the phone sends them (spec 22, D12), version 1: one file,
/// two lines of text and then the pictures (PNG), end to end:
///
///     DIARION-POSES 1
///     {"pack":"…","pictures":[{"id":"plank","length":812},{"id":"squat","length":790}]}
///     …the bytes of the first picture, then of the second…
///
/// The person's own figure in the person's own colours is drawn on the phone, which sends the whole
/// set as one file. The figure as it is before a person changes anything ships inside the watch app
/// as a file of the same kind (`PoseShelf`). The phone writes a pack with `WatchPosePack.Write` of
/// Diarion.Core; the two are held to the same example in `Diarion.Tests/Fixtures/watch-messages`.
///
/// The bytes are kept as they came, which may be a file mapped into memory: a picture is copied out
/// only when it is asked for.
public struct PosePack: Sendable {
    public static let header = "DIARION-POSES 1"

    /// The key the pack's name goes under beside the file, on its way from the phone.
    public static let metadataKey = "pack"

    /// The key under which the watch says which pack it holds.
    public static let contextKey = "poses"

    /// The pack's name. The phone names a pack by everything that makes it what it is, so two packs
    /// of one name hold the same pictures.
    public let name: String

    private let bytes: Data
    private let places: [String: Range<Int>]

    private struct Index: Decodable {
        struct Entry: Decodable {
            let id: String
            let length: Int
        }

        let pack: String
        let pictures: [Entry]
    }

    /// Nil for bytes that are not a pack of this version, and for a pack cut short on its way.
    public init?(data: Data) {
        let lineEnd = UInt8(ascii: "\n")
        guard let firstEnd = data.firstIndex(of: lineEnd),
              String(data: data.subdata(in: data.startIndex..<firstEnd), encoding: .ascii) == PosePack.header else {
            return nil
        }

        let indexStart = firstEnd + 1
        guard indexStart < data.endIndex,
              let secondEnd = data[indexStart...].firstIndex(of: lineEnd),
              let index = try? JSONDecoder().decode(Index.self, from: data.subdata(in: indexStart..<secondEnd)) else {
            return nil
        }

        var places: [String: Range<Int>] = [:]
        var at = secondEnd + 1
        for entry in index.pictures {
            guard entry.length > 0, entry.length <= data.endIndex - at else {
                return nil
            }
            places[entry.id] = at..<(at + entry.length)
            at += entry.length
        }

        self.name = index.pack
        self.bytes = data
        self.places = places
    }

    /// The exercises the pack has a pose of, in the order of their ids.
    public var exercises: [String] {
        places.keys.sorted()
    }

    /// The pose of an exercise as PNG; nil when the pack has none.
    public func picture(of exerciseId: String) -> Data? {
        guard let place = places[exerciseId] else {
            return nil
        }

        return bytes.subdata(in: place)
    }
}
