import XCTest
import simd
@testable import DiarionWatchCore

/// The figure the watch draws itself (spec 22, D12): the phone app's own model files, read from
/// the repository as they lie, with the very code the watch reads them with, and held to the
/// numbers of a second implementation (`tools/figure/watch_figure_goldens.py`, written into
/// `Diarion.Tests/Fixtures/watch-figure/figure-b.json`). That script lays its joints over frames
/// the phone's page drew, so numbers that agree with it are the page's numbers.
final class FigureModelTests: XCTestCase {
    private static let figures = Repository.root.appendingPathComponent("Resources/Raw/figure")
    private static let goldens = Repository.root.appendingPathComponent("Diarion.Tests/Fixtures/watch-figure/figure-b.json")

    /// The surfaces a figure is made of, by the names the phone's page paints them under.
    private static let surfaces: Set<String> = ["skin", "hair", "eye", "iris", "shirt", "shorts", "accent"]

    private struct Goldens: Decodable {
        struct Clip: Decodable {
            struct Moment: Decodable {
                let share: Float
                let joints: [[Float]]
            }

            let clip: String
            let duration: Float
            let sweptMin: [Float]
            let sweptMax: [Float]
            let yaw: Float
            let pitch: Float
            let cameraTarget: [Float]
            let cameraDistance: Float
            let cameraPosition: [Float]
            let moments: [Moment]
        }

        let fieldOfView: Float
        let air: Float
        let joints: [String]
        let clipCount: Int
        let clips: [Clip]
    }

    private func model(_ letter: String) throws -> FigureModel {
        try FigureModel(data: Data(contentsOf: Self.figures.appendingPathComponent("figure-\(letter).glb")))
    }

    private func goldens() throws -> Goldens {
        try JSONDecoder().decode(Goldens.self, from: Data(contentsOf: Self.goldens))
    }

    private func assertClose(_ got: SIMD3<Float>, _ wanted: [Float], _ what: String,
                             file: StaticString = #filePath, line: UInt = #line) {
        XCTAssertEqual(wanted.count, 3, what, file: file, line: line)
        guard wanted.count == 3 else {
            return
        }
        XCTAssertEqual(got.x, wanted[0], accuracy: 0.002, what + " x", file: file, line: line)
        XCTAssertEqual(got.y, wanted[1], accuracy: 0.002, what + " y", file: file, line: line)
        XCTAssertEqual(got.z, wanted[2], accuracy: 0.002, what + " z", file: file, line: line)
    }

    func testBothFiguresReadAsABodyOnASkeleton() throws {
        for letter in ["a", "b"] {
            let figure = try model(letter)
            XCTAssertEqual(figure.joints.count, figure.inverseBinds.count, letter)
            XCTAssertFalse(figure.parts.isEmpty, letter)
            XCTAssertEqual(Set(figure.clipNames).count, figure.clipNames.count, letter)

            for part in figure.parts {
                XCTAssertTrue(Self.surfaces.contains(part.surface), "\(letter): a surface named \(part.surface)")
                XCTAssertEqual(part.positions.count, part.vertexCount * 12, letter)
                XCTAssertEqual(part.normals.count, part.vertexCount * 12, letter)
                XCTAssertEqual(part.jointIndices.count, part.vertexCount * 8, letter)
                XCTAssertEqual(part.jointWeights.count, part.vertexCount * 16, letter)
                XCTAssertEqual(part.triangles.count, part.triangleCount * 12, letter)

                // Each vertex hangs on its joints with weights that make one whole.
                let weights = part.jointWeights.withUnsafeBytes { Array($0.bindMemory(to: Float.self)) }
                for vertex in 0..<part.vertexCount {
                    let sum = weights[vertex * 4] + weights[vertex * 4 + 1] + weights[vertex * 4 + 2] + weights[vertex * 4 + 3]
                    XCTAssertEqual(sum, 1, accuracy: 0.01, "\(letter): \(part.surface), vertex \(vertex)")
                }
            }
        }
    }

    func testTheBodyInOnePieceIsItsSurfacesEndToEnd() throws {
        func numbers(_ data: Data) -> [UInt32] {
            data.withUnsafeBytes { raw in
                (0..<data.count / 4).map { raw.loadUnaligned(fromByteOffset: $0 * 4, as: UInt32.self) }
            }
        }

        for letter in ["a", "b"] {
            let figure = try model(letter)
            let body = figure.body()
            XCTAssertEqual(body.vertexCount, figure.parts.reduce(0) { $0 + $1.vertexCount }, letter)
            XCTAssertEqual(body.positions.count, body.vertexCount * 12, letter)
            XCTAssertEqual(body.normals.count, body.vertexCount * 12, letter)
            XCTAssertEqual(body.jointIndices.count, body.vertexCount * 8, letter)
            XCTAssertEqual(body.jointWeights.count, body.vertexCount * 16, letter)
            XCTAssertEqual(body.surfaces.map { $0.name }, figure.parts.map { $0.surface }, letter)

            var before = 0
            for (surface, part) in zip(body.surfaces, figure.parts) {
                let what = "\(letter): \(part.surface)"
                XCTAssertEqual(surface.triangleCount, part.triangleCount, what)
                XCTAssertEqual(surface.color, part.color, what)
                // The triangles of a surface are its own, counted from where its vertices begin.
                XCTAssertEqual(numbers(surface.triangles), numbers(part.triangles).map { $0 + UInt32(before) }, what)

                // And its vertices lie in the row where its triangles look for them.
                let last = before + part.vertexCount
                XCTAssertEqual(body.positions.subdata(in: before * 12..<last * 12), part.positions, what)
                XCTAssertEqual(body.normals.subdata(in: before * 12..<last * 12), part.normals, what)
                XCTAssertEqual(body.jointIndices.subdata(in: before * 8..<last * 8), part.jointIndices, what)
                XCTAssertEqual(body.jointWeights.subdata(in: before * 16..<last * 16), part.jointWeights, what)
                before = last
            }
        }
    }

    func testEveryExerciseTheCatalogueCallsAnimatedHasItsMovementInBothFigures() throws {
        let catalog = try Repository.catalog()
        let animated = catalog.exercises.filter { $0.animated }
        XCTAssertFalse(animated.isEmpty)

        for letter in ["a", "b"] {
            let figure = try model(letter)
            for exercise in animated {
                let name = exercise.clip ?? exercise.id
                let clip = try XCTUnwrap(try figure.clip(name), "figure \(letter) has no movement \(name)")
                XCTAssertGreaterThan(clip.duration, 0.1, name)
                XCTAssertNotNil(exercise.camera, "\(exercise.id) has no camera")
            }
        }
    }

    func testTheJointsStandWhereTheSecondImplementationPutsThem() throws {
        let figure = try model("b")
        let wanted = try goldens()

        XCTAssertEqual(figure.joints.map { figure.nodes[$0].name }, wanted.joints)
        XCTAssertEqual(figure.clipNames.count, wanted.clipCount)
        XCTAssertFalse(wanted.clips.isEmpty)

        for example in wanted.clips {
            let clip = try XCTUnwrap(try figure.clip(example.clip), example.clip)
            XCTAssertEqual(clip.duration, example.duration, accuracy: 0.0005, example.clip)

            for moment in example.moments {
                let places = figure.jointPlaces(clip.pose(at: clip.duration * moment.share, over: figure.rest))
                XCTAssertEqual(places.count, moment.joints.count, example.clip)
                for (joint, place) in places.enumerated() where joint < moment.joints.count {
                    assertClose(place, moment.joints[joint], "\(example.clip) at \(moment.share), \(wanted.joints[joint])")
                }
            }
        }
    }

    func testTheCameraStandsWhereTheSecondImplementationPutsIt() throws {
        let figure = try model("b")
        let wanted = try goldens()
        XCTAssertEqual(FigureCamera.fieldOfViewDegrees, wanted.fieldOfView)
        XCTAssertEqual(FigureCamera.air, wanted.air)

        for example in wanted.clips {
            let clip = try XCTUnwrap(try figure.clip(example.clip), example.clip)
            let swept = figure.swept(by: clip)
            assertClose(swept.min, example.sweptMin, "\(example.clip): the low corner of what it sweeps")
            assertClose(swept.max, example.sweptMax, "\(example.clip): the high corner of what it sweeps")

            let camera = FigureCamera.framing(swept, yawDegrees: example.yaw, pitchDegrees: example.pitch)
            assertClose(camera.target, example.cameraTarget, "\(example.clip): what the camera looks at")
            assertClose(camera.position, example.cameraPosition, "\(example.clip): where the camera stands")
            XCTAssertEqual(camera.distance, example.cameraDistance, accuracy: 0.005, example.clip)

            // The camera looks at its target down its own negative z, upright.
            let turned = camera.transform
            let behind = SIMD3<Float>(turned.columns.2.x, turned.columns.2.y, turned.columns.2.z)
            let toTarget = simd_normalize(camera.target - camera.position)
            XCTAssertEqual(simd_dot(behind, toTarget), -1, accuracy: 0.0001, example.clip)
            XCTAssertGreaterThan(turned.columns.1.y, 0, example.clip)
        }
    }

    func testAMovementGoesRound() throws {
        let figure = try model("b")
        let clip = try XCTUnwrap(try figure.clip("squat"))
        let start = figure.jointPlaces(clip.pose(at: 0, over: figure.rest))
        let end = figure.jointPlaces(clip.pose(at: clip.duration, over: figure.rest))
        let later = figure.jointPlaces(clip.pose(at: clip.duration * 2.25, over: figure.rest))
        let quarter = figure.jointPlaces(clip.pose(at: clip.duration * 0.25, over: figure.rest))

        for joint in start.indices {
            XCTAssertLessThan(simd_distance(start[joint], end[joint]), 0.002, "its end is its beginning")
            XCTAssertLessThan(simd_distance(later[joint], quarter[joint]), 0.002, "a moment past the end is taken round")
        }
        // And it does move: the hips of a squat go down.
        XCTAssertGreaterThan(simd_distance(start[0], figure.jointPlaces(clip.pose(at: clip.duration * 0.44, over: figure.rest))[0]), 0.1)
    }

    func testBytesThatAreNotAModelAreRefused() {
        XCTAssertThrowsError(try FigureModel(data: Data()))
        XCTAssertThrowsError(try FigureModel(data: Data("DIARION-POSES 1\n{}\n".utf8)))
        XCTAssertThrowsError(try FigureModel(data: Data(repeating: 0, count: 64)))
    }

    func testADimmedDialShowsAPoseASecond() {
        // A quick movement: its two ends, turn about.
        let quick = (0..<4).map { FigureStill.quietShare(inSecond: $0, lasting: 0.8, poster: 0.25) }
        XCTAssertEqual(quick[0], 0.25, accuracy: 0.03)
        XCTAssertEqual(quick[1], 0.75, accuracy: 0.03)
        XCTAssertEqual(quick[2], quick[0])
        XCTAssertEqual(quick[3], quick[1])

        // A slow one: a pose for each second it takes, beginning at the telling moment.
        let slow = (0..<5).map { FigureStill.quietShare(inSecond: $0, lasting: 5, poster: 0.5) }
        XCTAssertEqual(slow[0], 0.5, accuracy: 0.01)
        XCTAssertEqual(Set(slow.map { Int(($0 * 1000).rounded()) }).count, 5)
        XCTAssertTrue(slow.allSatisfy { $0 >= 0 && $0 < 1 })

        XCTAssertEqual(FigureStill.quietShare(inSecond: 3, lasting: 0, poster: 0.5), 0)
    }
}
