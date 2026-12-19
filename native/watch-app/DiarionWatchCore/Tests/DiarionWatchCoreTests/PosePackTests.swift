import XCTest
@testable import DiarionWatchCore

/// The pack of static poses the phone sends (spec 22, D12). The example is shared with the phone's
/// tests (`Diarion.Tests/WatchPosesTests.cs`), which hold the phone to writing exactly it.
final class PosePackTests: XCTestCase {
    /// The first bytes of any PNG: line ends in the signature, zero bytes in the first chunk.
    private let png: [UInt8] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52]

    private func example() throws -> Data {
        try Data(contentsOf: Repository.root.appendingPathComponent("Diarion.Tests/Fixtures/watch-messages/poses-v1.bin"))
    }

    private func picture(_ text: String) -> Data {
        Data(png + Array(text.utf8))
    }

    /// The example with one piece of its text changed for another; the pictures are left as they are.
    private func changed(_ old: String, _ new: String) throws -> Data {
        let text = try XCTUnwrap(String(data: try example(), encoding: .isoLatin1))
        XCTAssertTrue(text.contains(old), "the example has no \(old)")
        return try XCTUnwrap(text.replacingOccurrences(of: old, with: new).data(using: .isoLatin1))
    }

    func testTheSharedExampleIsRead() throws {
        let pack = try XCTUnwrap(PosePack(data: try example()))

        XCTAssertEqual(pack.name, "3f9a1c0e5b7d2468")
        XCTAssertEqual(pack.exercises, ["plank", "squat"])
        XCTAssertEqual(pack.picture(of: "plank"), picture("plank-pose"), "line ends inside a picture are the picture's own")
        XCTAssertEqual(pack.picture(of: "squat"), picture("squat"))
        XCTAssertNil(pack.picture(of: "push-up"), "an exercise the pack has no pose of")
    }

    func testAPackCutOutOfLargerBytesIsReadTheSame() throws {
        // Bytes that do not begin at nought: a part of something larger.
        let larger = Data([1, 2, 3]) + (try example())
        let pack = try XCTUnwrap(PosePack(data: larger[3...]))

        XCTAssertEqual(pack.name, "3f9a1c0e5b7d2468")
        XCTAssertEqual(pack.picture(of: "plank"), picture("plank-pose"))
        XCTAssertEqual(pack.picture(of: "squat"), picture("squat"))
    }

    func testAPictureIsItsOwnBytesCountedFromNought() throws {
        let pack = try XCTUnwrap(PosePack(data: try example()))
        let squat = try XCTUnwrap(pack.picture(of: "squat"))

        XCTAssertEqual(squat.startIndex, 0)
        XCTAssertEqual(squat.count, 21)
        XCTAssertEqual(squat.first, 0x89)
    }

    func testWhatIsNotAPackIsNotRead() throws {
        XCTAssertNil(PosePack(data: Data()))
        XCTAssertNil(PosePack(data: Data("DIARION-POSES 1".utf8)), "no index")
        XCTAssertNil(PosePack(data: Data("DIARION-POSES 1\n".utf8)), "nothing after the first line")
        XCTAssertNil(PosePack(data: Data("DIARION-POSES 1\n{\"pack\":\"a\",\"pictures\":[]}".utf8)), "the index has no end")
        XCTAssertNil(PosePack(data: try changed("DIARION-POSES 1", "DIARION-POSES 2")), "a version not known here")
        XCTAssertNil(PosePack(data: try changed("{\"pack\"", "[\"pack\"")), "the index is not what it should be")
        XCTAssertNil(PosePack(data: try changed("\"pack\":\"3f9a1c0e5b7d2468\",", "")), "a pack without a name")
        XCTAssertNil(PosePack(data: try changed("\"length\":26", "\"length\":-26")))
        XCTAssertNil(PosePack(data: try changed("\"length\":26", "\"length\":\"26\"")))
        XCTAssertNil(PosePack(data: try changed("\"length\":21", "\"length\":22")), "the last picture would run past the end")
        XCTAssertNil(PosePack(data: try example().dropLast(3)), "cut short on the way")
    }

    func testAPackWithNoPicturesIsAPackAllTheSame() throws {
        let pack = try XCTUnwrap(PosePack(data: Data("DIARION-POSES 1\n{\"pack\":\"a\",\"pictures\":[]}\n".utf8)))

        XCTAssertEqual(pack.name, "a")
        XCTAssertTrue(pack.exercises.isEmpty)
    }
}
