import Foundation
import SceneKit
import SwiftUI
import UIKit
import simd
import DiarionWatchCore

/// The figure doing an exercise, drawn by the watch itself (spec 22, D12; the owner's word,
/// 2026-12-11, after builds 71 and 72: the animation on the watch still jerks all the time, there
/// is no smoothness). Until then the watch showed films: the movement drawn beforehand as a row
/// of pictures, sixty-four at most. Only a quarter of the movements had thirty pictures a second,
/// the slow ones had nine to twenty, and a picture shown by the clock comes now a moment early
/// and now a moment late. No way of playing such a film is smooth.
///
/// So the watch draws the figure as the phone does: the phone app's own model
/// (`Resources/Raw/figure/figure-b.glb`, copied into the watch app by the build), its skeleton
/// moved by the movement of the exercise, and where the skeleton stands worked out anew for
/// every frame the screen draws. The model is small: about fourteen thousand triangles on
/// twenty-seven joints (three of them in each hand, for the fingers), no textures.
///
/// One stage serves the whole app. The dial says which exercise it wants (`show`); from then on
/// SceneKit asks before each frame where the movement has come to (`renderer(_:updateAtTime:)`,
/// on its own drawing thread, so a busy main thread does not hold the figure up).
///
/// What it looks like follows the phone's page (tools/figure/web/src/viewer.js): the same angle
/// of view, the camera at the angles the catalogue names, framing the whole space the movement
/// sweeps through, light from the sky and from a lamp over the left shoulder, on black.
final class FigureStage: NSObject, SCNSceneRendererDelegate {
    /// The model in the watch app's bundle: the figure as it is before a person changes
    /// anything about it, the one the phone app calls `b`.
    static let modelFile = (name: "figure-b", kind: "glb")

    /// The telling moments of the movements, in the bundle: written by the build from the
    /// phone's page.
    static let postersFile = (name: "figure-posters", kind: "json")

    /// An exercise as the stage shows it.
    struct Movement: Equatable {
        /// The movement of the model.
        let clip: String
        /// Where the camera stands, in degrees.
        let yaw: Float
        let pitch: Float
        /// The moment that tells the exercise apart in a still picture, as a share of the movement.
        let poster: Double
    }

    /// What a dial asks of the stage.
    struct Request: Equatable {
        let movement: Movement
        /// The share of the movement the figure stands still at; nil while the movement runs.
        let held: Double?
    }

    let scene = SCNScene()
    let cameraNode = SCNNode()

    private let model: FigureModel
    private let movements: [String: Movement]

    /// One for each node of the model, in the model's order. Set once, before the stage is shown.
    private var nodes: [SCNNode] = []

    /// The movements read out of the model so far, and where the camera stands for each. Used
    /// from the main thread only.
    private var clips: [String: FigureClip] = [:]
    private var cameras: [String: FigureCamera] = [:]

    /// Guards what the drawing thread reads: the three below, and the poses of the nodes.
    private let lock = NSLock()
    private var playing: FigureClip?
    /// The drawing thread's time at which the movement began; nil until its first frame.
    private var startedAt: TimeInterval?
    private var held: Float?

    /// Nil for a model none of whose movements the catalogue shows.
    init?(model: FigureModel, catalog: WorkoutCatalog, posters: [String: Double]) {
        var movements: [String: Movement] = [:]
        for exercise in catalog.exercises where exercise.animated {
            let clip = exercise.clip ?? exercise.id
            guard model.hasClip(clip), let camera = exercise.camera else {
                continue
            }
            movements[exercise.id] = Movement(
                clip: clip, yaw: Float(camera.yaw), pitch: Float(camera.pitch),
                poster: min(1, max(0, posters[clip] ?? 0.5)))
        }
        guard !movements.isEmpty else {
            return nil
        }

        self.model = model
        self.movements = movements
        super.init()
        build()
    }

    /// The stage of the model in the bundle; nil when the model is not there or does not read.
    /// Reading it takes a moment: call it off the main thread.
    static func raise(for catalog: WorkoutCatalog) -> FigureStage? {
        guard let file = Bundle.main.url(forResource: modelFile.name, withExtension: modelFile.kind),
              let data = try? Data(contentsOf: file, options: .mappedIfSafe),
              let model = try? FigureModel(data: data) else {
            return nil
        }

        var posters: [String: Double] = [:]
        if let file = Bundle.main.url(forResource: postersFile.name, withExtension: postersFile.kind),
           let data = try? Data(contentsOf: file),
           let shares = try? JSONDecoder().decode([String: Double].self, from: data) {
            posters = shares
        }
        return FigureStage(model: model, catalog: catalog, posters: posters)
    }

    /// The movement that shows an exercise; nil for an exercise the model has no movement of.
    func movement(of exerciseId: String) -> Movement? {
        movements[exerciseId]
    }

    /// How long a movement takes once through, in seconds; nought when it does not read.
    func seconds(of movement: Movement) -> Double {
        self.clip(movement.clip).map { Double($0.duration) } ?? 0
    }

    /// Puts an exercise on the stage, or holds the one that is on at a moment of it. Asked for
    /// the movement that is already running, changes nothing: the movement runs on. Called from
    /// the main thread.
    func show(_ request: Request) {
        guard let clip = self.clip(request.movement.clip) else {
            return
        }

        let placed = self.camera(for: request.movement, doing: clip)
        lock.lock()
        let changed = playing?.name != clip.name
        if changed {
            playing = clip
            startedAt = nil
            cameraNode.simdTransform = placed.transform
        }
        held = request.held.map { Float(min(1, max(0, $0))) }
        // A figure that is held is not drawn again by itself: it is stood where it belongs now.
        // So is one that has just come on, so that its first frame is not the exercise before it.
        if changed || held != nil {
            stand(at: (held ?? 0) * clip.duration, in: clip)
        }
        lock.unlock()
    }

    /// Before each frame: the figure stands where its movement has come to by the frame's time.
    func renderer(_ renderer: SCNSceneRenderer, updateAtTime time: TimeInterval) {
        lock.lock()
        defer {
            lock.unlock()
        }

        guard let clip = playing else {
            return
        }
        if let held = held {
            stand(at: held * clip.duration, in: clip)
            return
        }

        let started = startedAt ?? time
        startedAt = started
        stand(at: Float((time - started).truncatingRemainder(dividingBy: Double(clip.duration))), in: clip)
    }

    /// Stands every node where a moment of a movement puts it. The lock is held by the caller.
    private func stand(at moment: Float, in clip: FigureClip) {
        let pose = clip.pose(at: moment, over: model.rest)
        for index in nodes.indices {
            nodes[index].simdPosition = pose.translations[index]
            nodes[index].simdOrientation = pose.rotations[index]
            nodes[index].simdScale = pose.scales[index]
        }
    }

    private func clip(_ name: String) -> FigureClip? {
        if let read = clips[name] {
            return read
        }
        guard let read = try? model.clip(name) else {
            return nil
        }
        clips[name] = read
        return read
    }

    private func camera(for movement: Movement, doing clip: FigureClip) -> FigureCamera {
        if let placed = cameras[clip.name] {
            return placed
        }
        let placed = FigureCamera.framing(model.swept(by: clip), yawDegrees: movement.yaw, pitchDegrees: movement.pitch)
        cameras[clip.name] = placed
        return placed
    }

    // MARK: - The scene

    /// How brightly the three lights shine, a thousand being full. The phone's page lights the
    /// figure from a sky that is white above and grey below, and from a lamp; here the sky is a
    /// light from all sides and one from straight above, which gives a surface that faces up,
    /// one that faces the lamp and one that stands upright the brightness the page gives them.
    private static let lightFromAllSides: CGFloat = 400
    private static let lightFromAbove: CGFloat = 270
    private static let lamp: CGFloat = 605
    /// Where the lamp stands, seen from what it lights: over the figure's left shoulder, in front.
    private static let lampPlace = SIMD3<Float>(2.2, 4.5, 3.2)

    private func build() {
        scene.background.contents = UIColor.black

        let made: [SCNNode] = model.nodes.map { source in
            let node = SCNNode()
            node.name = source.name
            node.simdPosition = source.translation
            node.simdOrientation = source.rotation
            node.simdScale = source.scale
            return node
        }
        for (index, source) in model.nodes.enumerated() {
            if let parent = source.parent {
                made[parent].addChildNode(made[index])
            } else {
                scene.rootNode.addChildNode(made[index])
            }
        }
        nodes = made

        // The body is one mesh hung on the skeleton once, its surfaces the parts of that mesh
        // that are drawn in one colour each (`FigureModel.Body`).
        let whole = model.body()
        let geometry = SCNGeometry(
            sources: [
                SCNGeometrySource(
                    data: whole.positions, semantic: .vertex, vectorCount: whole.vertexCount,
                    usesFloatComponents: true, componentsPerVector: 3, bytesPerComponent: 4,
                    dataOffset: 0, dataStride: 12),
                SCNGeometrySource(
                    data: whole.normals, semantic: .normal, vectorCount: whole.vertexCount,
                    usesFloatComponents: true, componentsPerVector: 3, bytesPerComponent: 4,
                    dataOffset: 0, dataStride: 12)
            ],
            elements: whole.surfaces.map { surface in
                SCNGeometryElement(
                    data: surface.triangles, primitiveType: .triangles,
                    primitiveCount: surface.triangleCount, bytesPerIndex: 4)
            })
        // Drawn from both sides, as on the phone: a sleeve stands off the arm, and an arm that
        // reaches for the camera shows the inside of it.
        geometry.materials = whole.surfaces.map { surface in
            let material = SCNMaterial()
            material.name = surface.name
            material.lightingModel = .lambert
            material.diffuse.contents = FigureStage.color(surface.color)
            material.isDoubleSided = true
            return material
        }

        let body = SCNNode(geometry: geometry)
        body.name = "body"
        body.skinner = SCNSkinner(
            baseGeometry: geometry,
            bones: model.joints.map { made[$0] },
            boneInverseBindTransforms: model.inverseBinds.map { NSValue(scnMatrix4: SCNMatrix4($0)) },
            boneWeights: SCNGeometrySource(
                data: whole.jointWeights, semantic: .boneWeights, vectorCount: whole.vertexCount,
                usesFloatComponents: true, componentsPerVector: 4, bytesPerComponent: 4,
                dataOffset: 0, dataStride: 16),
            boneIndices: SCNGeometrySource(
                data: whole.jointIndices, semantic: .boneIndices, vectorCount: whole.vertexCount,
                usesFloatComponents: false, componentsPerVector: 4, bytesPerComponent: 2,
                dataOffset: 0, dataStride: 8))
        // Where the body was modelled says nothing about where a plank puts it: the body is
        // never left out of a frame for standing outside the picture.
        body.boundingBox = (min: SCNVector3(x: -8, y: -8, z: -8), max: SCNVector3(x: 8, y: 8, z: 8))
        scene.rootNode.addChildNode(body)

        let allSides = SCNLight()
        allSides.type = .ambient
        allSides.color = UIColor.white
        allSides.intensity = FigureStage.lightFromAllSides
        let allSidesNode = SCNNode()
        allSidesNode.light = allSides
        scene.rootNode.addChildNode(allSidesNode)

        // A light shines down its node's negative z: turned a quarter about x, that is straight down.
        let above = SCNLight()
        above.type = .directional
        above.color = UIColor.white
        above.intensity = FigureStage.lightFromAbove
        let aboveNode = SCNNode()
        aboveNode.light = above
        aboveNode.simdEulerAngles = SIMD3<Float>(-Float.pi / 2, 0, 0)
        scene.rootNode.addChildNode(aboveNode)

        let lamp = SCNLight()
        lamp.type = .directional
        lamp.color = UIColor.white
        lamp.intensity = FigureStage.lamp
        let lampNode = SCNNode()
        lampNode.light = lamp
        lampNode.simdTransform = FigureCamera.looking(from: FigureStage.lampPlace, to: SIMD3<Float>(0, 0, 0))
        scene.rootNode.addChildNode(lampNode)

        let camera = SCNCamera()
        camera.fieldOfView = CGFloat(FigureCamera.fieldOfViewDegrees)
        camera.zNear = 0.1
        camera.zFar = 50
        camera.automaticallyAdjustsZRange = false
        cameraNode.camera = camera
        scene.rootNode.addChildNode(cameraNode)
    }

    /// A colour of the model, which is written in linear light, as the screen's colour.
    private static func color(_ linear: SIMD3<Float>) -> UIColor {
        func screen(_ value: Float) -> CGFloat {
            let light = min(1, max(0, value))
            return CGFloat(light <= 0.0031308 ? light * 12.92 : 1.055 * pow(light, 1 / 2.4) - 0.055)
        }

        return UIColor(red: screen(linear.x), green: screen(linear.y), blue: screen(linear.z), alpha: 1)
    }
}

/// The stage as a view: a square picture of the figure. Equal to itself for as long as the stage,
/// what is asked of it and whether it runs are the same, so the screen's redraws, ten a second,
/// pass it by and the drawing goes on undisturbed.
struct LiveFigure: View, Equatable {
    let stage: FigureStage
    let request: FigureStage.Request
    /// False where nothing moves: a figure that is held, or one nobody sees. The picture is then
    /// drawn only when it changes, not sixty times a second.
    let running: Bool

    static func == (lhs: LiveFigure, rhs: LiveFigure) -> Bool {
        lhs.stage === rhs.stage && lhs.request == rhs.request && lhs.running == rhs.running
    }

    var body: some View {
        SceneView(
            scene: stage.scene,
            pointOfView: stage.cameraNode,
            options: running ? [.rendersContinuously] : [],
            preferredFramesPerSecond: 60,
            antialiasingMode: .multisampling4X,
            delegate: stage,
            technique: nil)
            .onChange(of: request, initial: true) { _, wanted in
                stage.show(wanted)
            }
    }
}
