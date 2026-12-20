import Foundation
import simd

/// The figure's model as the phone app ships it (spec 22, D6 and D12): `figure-a.glb` and
/// `figure-b.glb`, glTF 2 in one binary file, the body in a few surfaces of one colour each, a
/// skeleton, and every exercise as a movement of that skeleton. The phone shows it with a page of
/// three.js; the watch reads the very same file and draws the figure itself, so the movement on
/// the wrist is the movement on the phone, at every frame the screen draws and not at the frames
/// of a film (the owner's word, 2026-12-11: the animation on the watch jerks all the time).
///
/// What is read here is what such a file from Blender holds and no more: plain accessors, nodes
/// written as translation, rotation and scale, one skin, linear tracks. A file that holds
/// anything else is refused, and the watch falls back on the films.
///
/// The same reading and arithmetic exist a second time in Python
/// (`tools/figure/watch_figure_goldens.py`), which also lays its joints over frames the phone's
/// page drew; the tests hold this code to that script's numbers.
public struct FigureModel: @unchecked Sendable {
    /// One node of the model's tree, as it stands when no movement says otherwise.
    public struct Node: Sendable {
        public let name: String
        /// The node this one hangs on; nil for a root.
        public let parent: Int?
        public let translation: SIMD3<Float>
        public let rotation: simd_quatf
        public let scale: SIMD3<Float>
    }

    /// A surface of the body: what is drawn in one colour.
    public struct Part: @unchecked Sendable {
        /// The name the model gives the surface: skin, hair, eye, iris, shirt, shorts, accent.
        public let surface: String
        /// The colour the model comes with, red, green and blue in linear light.
        public let color: SIMD3<Float>
        public let vertexCount: Int
        /// Three floats a vertex.
        public let positions: Data
        /// Three floats a vertex.
        public let normals: Data
        /// Four 16-bit numbers a vertex: places in `FigureModel.joints`.
        public let jointIndices: Data
        /// Four floats a vertex.
        public let jointWeights: Data
        /// 32-bit numbers, three a triangle.
        public let triangles: Data
        public let triangleCount: Int
    }

    /// The whole body as one mesh: the vertices of every surface in one row, and each surface's
    /// triangles counting the vertices of that row. It is what a renderer is given, so that the
    /// body hangs on the skeleton once and not surface by surface: drawn as seven meshes of
    /// their own, the two smallest, every vertex of which hangs on one joint, came out of
    /// SceneKit with threads drawn from the eyes to the middle of the floor.
    public struct Body: @unchecked Sendable {
        /// What is drawn in one colour.
        public struct Surface: @unchecked Sendable {
            public let name: String
            /// Red, green and blue in linear light.
            public let color: SIMD3<Float>
            /// 32-bit numbers, three a triangle: places in the body's row of vertices.
            public let triangles: Data
            public let triangleCount: Int
        }

        public let vertexCount: Int
        /// Three floats a vertex.
        public let positions: Data
        /// Three floats a vertex.
        public let normals: Data
        /// Four 16-bit numbers a vertex: places in `FigureModel.joints`.
        public let jointIndices: Data
        /// Four floats a vertex.
        public let jointWeights: Data
        public let surfaces: [Surface]
    }

    public let nodes: [Node]
    /// The nodes that are joints of the skeleton, in the order the surfaces count them.
    public let joints: [Int]
    /// For each joint, what takes a vertex from where the body was modelled into the joint's own space.
    public let inverseBinds: [simd_float4x4]
    public let parts: [Part]
    /// The movements the model has, in the file's order.
    public let clipNames: [String]
    /// Every node as it stands at rest.
    public let rest: FigurePose

    private let document: Document
    private let buffer: Data
    private let clipPlaces: [String: Int]
    /// The nodes, parents before children.
    private let order: [Int]

    public init(data: Data) throws {
        let (document, buffer) = try FigureModel.open(data)
        self.document = document
        self.buffer = buffer
        let reader = Reader(document: document, buffer: buffer)

        var parents = [Int?](repeating: nil, count: document.nodes.count)
        for (index, node) in document.nodes.enumerated() {
            for child in node.children ?? [] {
                guard parents.indices.contains(child), child != index else {
                    throw FigureModelError.damaged("a node names a child that is not there")
                }
                parents[child] = index
            }
        }

        var nodes: [Node] = []
        for (index, node) in document.nodes.enumerated() {
            guard node.matrix == nil else {
                throw FigureModelError.damaged("a node written as a matrix")
            }
            nodes.append(Node(
                name: node.name ?? "",
                parent: parents[index],
                translation: try FigureModel.vector(node.translation, or: SIMD3<Float>(0, 0, 0)),
                rotation: try FigureModel.quaternion(node.rotation),
                scale: try FigureModel.vector(node.scale, or: SIMD3<Float>(1, 1, 1))))
        }
        self.nodes = nodes
        self.order = try FigureModel.parentsFirst(parents)
        self.rest = FigurePose(
            translations: nodes.map { $0.translation },
            rotations: nodes.map { $0.rotation },
            scales: nodes.map { $0.scale })

        guard let skin = document.skins?.first, !skin.joints.isEmpty,
              skin.joints.allSatisfy({ nodes.indices.contains($0) }) else {
            throw FigureModelError.damaged("no skeleton")
        }
        self.joints = skin.joints
        if let binds = skin.inverseBindMatrices {
            let values = try reader.floats(binds, components: 16)
            guard values.count == skin.joints.count * 16 else {
                throw FigureModelError.damaged("the skeleton's matrices do not match its joints")
            }
            self.inverseBinds = (0..<skin.joints.count).map { joint in
                let at = joint * 16
                return simd_float4x4(columns: (
                    SIMD4<Float>(values[at], values[at + 1], values[at + 2], values[at + 3]),
                    SIMD4<Float>(values[at + 4], values[at + 5], values[at + 6], values[at + 7]),
                    SIMD4<Float>(values[at + 8], values[at + 9], values[at + 10], values[at + 11]),
                    SIMD4<Float>(values[at + 12], values[at + 13], values[at + 14], values[at + 15])))
            }
        } else {
            self.inverseBinds = [simd_float4x4](repeating: matrix_identity_float4x4, count: skin.joints.count)
        }

        var parts: [Part] = []
        for mesh in document.meshes ?? [] {
            for primitive in mesh.primitives {
                parts.append(try FigureModel.part(primitive, of: document, read: reader, joints: skin.joints.count))
            }
        }
        guard !parts.isEmpty else {
            throw FigureModelError.damaged("no body")
        }
        self.parts = parts

        var names: [String] = []
        var places: [String: Int] = [:]
        for (index, animation) in (document.animations ?? []).enumerated() {
            guard let name = animation.name, !name.isEmpty, places[name] == nil else {
                continue
            }
            names.append(name)
            places[name] = index
        }
        self.clipNames = names
        self.clipPlaces = places
    }

    /// The surfaces put end to end as one mesh.
    public func body() -> Body {
        var positions = Data()
        var normals = Data()
        var jointIndices = Data()
        var jointWeights = Data()
        var surfaces: [Body.Surface] = []
        var before = 0
        for part in parts {
            positions.append(part.positions)
            normals.append(part.normals)
            jointIndices.append(part.jointIndices)
            jointWeights.append(part.jointWeights)

            let shift = UInt32(before)
            let places: [UInt32] = part.triangles.withUnsafeBytes { raw in
                (0..<part.triangleCount * 3).map { place in
                    raw.loadUnaligned(fromByteOffset: place * 4, as: UInt32.self) + shift
                }
            }
            surfaces.append(Body.Surface(
                name: part.surface, color: part.color,
                triangles: FigureModel.bytes(of: places), triangleCount: part.triangleCount))
            before += part.vertexCount
        }
        return Body(
            vertexCount: before, positions: positions, normals: normals,
            jointIndices: jointIndices, jointWeights: jointWeights, surfaces: surfaces)
    }

    /// True when the model has a movement of this name.
    public func hasClip(_ name: String) -> Bool {
        clipPlaces[name] != nil
    }

    /// A movement, read out of the file; nil when the model has none of this name. Reading one is
    /// a few thousand numbers: whoever shows movements keeps the ones it has read.
    public func clip(_ name: String) throws -> FigureClip? {
        guard let place = clipPlaces[name], let animation = document.animations?[place] else {
            return nil
        }

        let reader = Reader(document: document, buffer: buffer)
        var tracks: [FigureClip.Track] = []
        var duration: Float = 0
        for channel in animation.channels {
            guard let node = channel.target.node, nodes.indices.contains(node),
                  animation.samplers.indices.contains(channel.sampler) else {
                throw FigureModelError.damaged("a track of \(name) moves nothing")
            }
            let sampler = animation.samplers[channel.sampler]
            guard (sampler.interpolation ?? "LINEAR") == "LINEAR" else {
                throw FigureModelError.damaged("a track of \(name) is not linear")
            }

            let kind: FigureClip.Kind
            switch channel.target.path {
            case "translation": kind = .translation
            case "rotation": kind = .rotation
            case "scale": kind = .scale
            default: throw FigureModelError.damaged("a track of \(name) moves \(channel.target.path)")
            }

            let times = try reader.floats(sampler.input, components: 1)
            let values = try reader.floats(sampler.output, components: kind.components)
            guard !times.isEmpty, values.count == times.count * kind.components,
                  zip(times, times.dropFirst()).allSatisfy({ $0 < $1 }) else {
                throw FigureModelError.damaged("a track of \(name) has no keys in order")
            }
            duration = max(duration, times[times.count - 1])
            tracks.append(FigureClip.Track(node: node, kind: kind, times: times, values: values))
        }

        guard !tracks.isEmpty, duration > 0 else {
            throw FigureModelError.damaged("\(name) does not move")
        }
        return FigureClip(name: name, duration: duration, tracks: tracks)
    }

    /// Where every node stands in the world in a pose: column three of each is its place.
    public func world(_ pose: FigurePose) -> [simd_float4x4] {
        var placed = [simd_float4x4](repeating: matrix_identity_float4x4, count: nodes.count)
        for index in order {
            var local = simd_matrix4x4(pose.rotations[index])
            local.columns.0 *= pose.scales[index].x
            local.columns.1 *= pose.scales[index].y
            local.columns.2 *= pose.scales[index].z
            let at = pose.translations[index]
            local.columns.3 = SIMD4<Float>(at.x, at.y, at.z, 1)
            if let parent = nodes[index].parent {
                placed[index] = placed[parent] * local
            } else {
                placed[index] = local
            }
        }
        return placed
    }

    /// Where the joints stand in the world in a pose, in the order of `joints`.
    public func jointPlaces(_ pose: FigurePose) -> [SIMD3<Float>] {
        let placed = world(pose)
        return joints.map { joint in
            let column = placed[joint].columns.3
            return SIMD3<Float>(column.x, column.y, column.z)
        }
    }

    /// The space a movement sweeps through, from the joints, with room for the limbs around them
    /// and down to the floor: what the camera frames, so that it shows the whole movement from
    /// one place and does not chase the figure. `measure()` of the phone's page, number for number:
    /// the joints of the fingers are left out there too, so a hand is measured by its wrist.
    /// One thing the page adds: room for a barbell in the hands. The watch draws nothing that is
    /// held, so it measures without it.
    public func swept(by clip: FigureClip) -> FigureBox {
        var low = SIMD3<Float>(repeating: .infinity)
        var high = SIMD3<Float>(repeating: -.infinity)
        let measured = joints.indices.filter { FigureBox.measures(nodes[joints[$0]].name) }
        for sample in 0..<FigureBox.sweepSamples {
            let moment = clip.duration * Float(sample) / Float(FigureBox.sweepSamples)
            let places = jointPlaces(clip.pose(at: moment, over: rest))
            for index in measured {
                low = pointwiseMin(low, places[index])
                high = pointwiseMax(high, places[index])
            }
        }
        low -= SIMD3<Float>(repeating: FigureBox.sweepMargin)
        high += SIMD3<Float>(repeating: FigureBox.sweepMargin)
        low.y = 0
        return FigureBox(min: low, max: high)
    }

    // MARK: - Reading the file

    private static let magic: UInt32 = 0x4654_6C67       // "glTF"
    private static let jsonChunk: UInt32 = 0x4E4F_534A   // "JSON"
    private static let binaryChunk: UInt32 = 0x004E_4942 // "BIN\0"

    private static func open(_ data: Data) throws -> (Document, Data) {
        guard data.count >= 20,
              number(in: data, at: 0) == magic,
              number(in: data, at: 4) == 2 else {
            throw FigureModelError.notAModel
        }

        let length = min(Int(number(in: data, at: 8)), data.count)
        var at = 12
        var document: Document?
        var buffer: Data?
        while at + 8 <= length {
            let size = Int(number(in: data, at: at))
            let kind = number(in: data, at: at + 4)
            let start = at + 8
            guard size >= 0, start + size <= length else {
                throw FigureModelError.damaged("a chunk runs past the end of the file")
            }
            let body = data.subdata(in: (data.startIndex + start)..<(data.startIndex + start + size))
            if kind == jsonChunk, document == nil {
                do {
                    document = try JSONDecoder().decode(Document.self, from: body)
                } catch {
                    throw FigureModelError.damaged("the description of the model does not read")
                }
            } else if kind == binaryChunk, buffer == nil {
                buffer = body
            }
            at = start + size
        }

        guard let document, let buffer else {
            throw FigureModelError.notAModel
        }
        return (document, buffer)
    }

    private static func number(in data: Data, at offset: Int) -> UInt32 {
        data.withUnsafeBytes { raw in
            UInt32(littleEndian: raw.loadUnaligned(fromByteOffset: offset, as: UInt32.self))
        }
    }

    private static func vector(_ values: [Float]?, or fallback: SIMD3<Float>) throws -> SIMD3<Float> {
        guard let values else {
            return fallback
        }
        guard values.count == 3 else {
            throw FigureModelError.damaged("a node's place is not three numbers")
        }
        return SIMD3<Float>(values[0], values[1], values[2])
    }

    private static func quaternion(_ values: [Float]?) throws -> simd_quatf {
        guard let values else {
            return simd_quatf(ix: 0, iy: 0, iz: 0, r: 1)
        }
        guard values.count == 4 else {
            throw FigureModelError.damaged("a node's turn is not four numbers")
        }
        return simd_quatf(ix: values[0], iy: values[1], iz: values[2], r: values[3])
    }

    /// The nodes in an order where each comes after the node it hangs on.
    private static func parentsFirst(_ parents: [Int?]) throws -> [Int] {
        var order: [Int] = []
        var placed = [Bool](repeating: false, count: parents.count)
        // A tree as deep as its node count is a chain; a pass that places nothing is a loop.
        while order.count < parents.count {
            let before = order.count
            for index in parents.indices where !placed[index] {
                if let parent = parents[index], !placed[parent] {
                    continue
                }
                placed[index] = true
                order.append(index)
            }
            guard order.count > before else {
                throw FigureModelError.damaged("the nodes hang on one another in a ring")
            }
        }
        return order
    }

    private static func part(_ primitive: Document.Primitive, of document: Document, read reader: Reader,
                             joints: Int) throws -> Part {
        guard (primitive.mode ?? 4) == 4,
              let positionsAt = primitive.attributes["POSITION"],
              let normalsAt = primitive.attributes["NORMAL"],
              let jointsAt = primitive.attributes["JOINTS_0"],
              let weightsAt = primitive.attributes["WEIGHTS_0"],
              let trianglesAt = primitive.indices else {
            throw FigureModelError.damaged("a surface that is not skinned triangles")
        }

        let positions = try reader.floats(positionsAt, components: 3)
        let normals = try reader.floats(normalsAt, components: 3)
        let indices = try reader.unsigned(jointsAt, components: 4)
        let weights = try reader.floats(weightsAt, components: 4)
        let triangles = try reader.unsigned(trianglesAt, components: 1)
        let count = positions.count / 3
        guard count > 0, normals.count == count * 3, indices.count == count * 4, weights.count == count * 4,
              triangles.count >= 3, triangles.count % 3 == 0,
              indices.allSatisfy({ $0 < UInt32(joints) }),
              triangles.allSatisfy({ $0 < UInt32(count) }) else {
            throw FigureModelError.damaged("a surface whose numbers do not match")
        }

        var surface = "skin"
        var color = SIMD3<Float>(0.8, 0.8, 0.8)
        if let place = primitive.material, let materials = document.materials, materials.indices.contains(place) {
            let material = materials[place]
            surface = material.name ?? surface
            if let factor = material.pbrMetallicRoughness?.baseColorFactor, factor.count >= 3 {
                color = SIMD3<Float>(factor[0], factor[1], factor[2])
            }
        }

        return Part(
            surface: surface,
            color: color,
            vertexCount: count,
            positions: bytes(of: positions),
            normals: bytes(of: normals),
            jointIndices: bytes(of: indices.map { UInt16($0) }),
            jointWeights: bytes(of: weights),
            triangles: bytes(of: triangles),
            triangleCount: triangles.count / 3)
    }

    private static func bytes<Value>(of values: [Value]) -> Data {
        values.withUnsafeBufferPointer { Data(buffer: $0) }
    }

    /// The numbers of the file, by the places its description names.
    private struct Reader {
        let document: Document
        let buffer: Data

        private static let componentCounts = ["SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16]

        /// Where an accessor's numbers lie: the first byte, the step from one element to the
        /// next, and how many elements there are.
        private func span(_ index: Int, components: Int, bytes: Int) throws -> (start: Int, stride: Int, count: Int) {
            guard document.accessors.indices.contains(index) else {
                throw FigureModelError.damaged("an accessor that is not there")
            }
            let accessor = document.accessors[index]
            guard Reader.componentCounts[accessor.type] == components,
                  let viewAt = accessor.bufferView, document.bufferViews.indices.contains(viewAt) else {
                throw FigureModelError.damaged("an accessor of another shape than asked for")
            }

            let view = document.bufferViews[viewAt]
            let size = components * bytes
            let stride = view.byteStride ?? size
            let start = (view.byteOffset ?? 0) + (accessor.byteOffset ?? 0)
            guard accessor.count >= 0, stride >= size, start >= 0,
                  accessor.count == 0 || start + (accessor.count - 1) * stride + size <= buffer.count else {
                throw FigureModelError.damaged("an accessor runs past the end of the file")
            }
            return (start, stride, accessor.count)
        }

        func floats(_ index: Int, components: Int) throws -> [Float] {
            guard document.accessors.indices.contains(index), document.accessors[index].componentType == 5126 else {
                throw FigureModelError.damaged("numbers that are not floats")
            }
            let place = try span(index, components: components, bytes: 4)
            var values = [Float](repeating: 0, count: place.count * components)
            buffer.withUnsafeBytes { raw in
                for element in 0..<place.count {
                    let at = place.start + element * place.stride
                    for component in 0..<components {
                        let bits = raw.loadUnaligned(fromByteOffset: at + component * 4, as: UInt32.self)
                        values[element * components + component] = Float(bitPattern: UInt32(littleEndian: bits))
                    }
                }
            }
            return values
        }

        func unsigned(_ index: Int, components: Int) throws -> [UInt32] {
            guard document.accessors.indices.contains(index) else {
                throw FigureModelError.damaged("an accessor that is not there")
            }
            let bytes: Int
            switch document.accessors[index].componentType {
            case 5121: bytes = 1
            case 5123: bytes = 2
            case 5125: bytes = 4
            default: throw FigureModelError.damaged("numbers that are not whole and unsigned")
            }

            let place = try span(index, components: components, bytes: bytes)
            var values = [UInt32](repeating: 0, count: place.count * components)
            buffer.withUnsafeBytes { raw in
                for element in 0..<place.count {
                    let at = place.start + element * place.stride
                    for component in 0..<components {
                        let offset = at + component * bytes
                        let value: UInt32
                        switch bytes {
                        case 1: value = UInt32(raw.load(fromByteOffset: offset, as: UInt8.self))
                        case 2: value = UInt32(UInt16(littleEndian: raw.loadUnaligned(fromByteOffset: offset, as: UInt16.self)))
                        default: value = UInt32(littleEndian: raw.loadUnaligned(fromByteOffset: offset, as: UInt32.self))
                        }
                        values[element * components + component] = value
                    }
                }
            }
            return values
        }
    }

    /// The description at the head of the file, as much of it as is used.
    private struct Document: Decodable {
        struct Accessor: Decodable {
            let bufferView: Int?
            let byteOffset: Int?
            let componentType: Int
            let count: Int
            let type: String
        }

        struct BufferView: Decodable {
            let byteOffset: Int?
            let byteStride: Int?
        }

        struct Node: Decodable {
            let name: String?
            let children: [Int]?
            let translation: [Float]?
            let rotation: [Float]?
            let scale: [Float]?
            let matrix: [Float]?
        }

        struct Skin: Decodable {
            let joints: [Int]
            let inverseBindMatrices: Int?
        }

        struct Primitive: Decodable {
            let attributes: [String: Int]
            let indices: Int?
            let material: Int?
            let mode: Int?
        }

        struct Mesh: Decodable {
            let primitives: [Primitive]
        }

        struct Material: Decodable {
            struct Surface: Decodable {
                let baseColorFactor: [Float]?
            }

            let name: String?
            let pbrMetallicRoughness: Surface?
        }

        struct Animation: Decodable {
            struct Channel: Decodable {
                struct Target: Decodable {
                    let node: Int?
                    let path: String
                }

                let sampler: Int
                let target: Target
            }

            struct Sampler: Decodable {
                let input: Int
                let output: Int
                let interpolation: String?
            }

            let name: String?
            let channels: [Channel]
            let samplers: [Sampler]
        }

        let accessors: [Accessor]
        let bufferViews: [BufferView]
        let nodes: [Node]
        let skins: [Skin]?
        let meshes: [Mesh]?
        let materials: [Material]?
        let animations: [Animation]?
    }
}

public enum FigureModelError: Error, Equatable {
    /// Not a glTF 2 binary file at all.
    case notAModel
    /// A model, but not one this code reads; the text says what stood in the way.
    case damaged(String)
}

/// Where every node of the model stands relative to the node it hangs on.
public struct FigurePose: Sendable {
    public var translations: [SIMD3<Float>]
    public var rotations: [simd_quatf]
    public var scales: [SIMD3<Float>]

    public init(translations: [SIMD3<Float>], rotations: [simd_quatf], scales: [SIMD3<Float>]) {
        self.translations = translations
        self.rotations = rotations
        self.scales = scales
    }
}

/// One movement of the model: for some of its nodes, where they stand at a row of moments. Between
/// two moments a node goes the straight way from the one to the other, a turn by the short arc.
public struct FigureClip: @unchecked Sendable {
    enum Kind: Sendable {
        case translation, rotation, scale

        var components: Int {
            self == .rotation ? 4 : 3
        }
    }

    struct Track: Sendable {
        let node: Int
        let kind: Kind
        /// Seconds, rising.
        let times: [Float]
        /// Three or four numbers for each of `times`.
        let values: [Float]
    }

    public let name: String
    /// How long the movement takes once through, in seconds. It goes round: its end is its beginning.
    public let duration: Float
    let tracks: [Track]

    /// The pose at a moment of the movement: the pose given, with what the movement says laid
    /// over it. A moment past the end is taken round to the beginning.
    public func pose(at time: Float, over rest: FigurePose) -> FigurePose {
        var pose = rest
        var moment = time.isFinite ? time.truncatingRemainder(dividingBy: duration) : 0
        if moment < 0 {
            moment += duration
        }

        for track in tracks {
            let key = FigureClip.key(at: moment, in: track.times)
            switch track.kind {
            case .translation:
                pose.translations[track.node] = FigureClip.vector(track.values, key)
            case .scale:
                pose.scales[track.node] = FigureClip.vector(track.values, key)
            case .rotation:
                let from = FigureClip.turn(track.values, key.low)
                pose.rotations[track.node] = key.share > 0
                    ? simd_slerp(from, FigureClip.turn(track.values, key.high), key.share)
                    : from
            }
        }
        return pose
    }

    /// The two keys a moment lies between, and how far it has come from the first to the second.
    private static func key(at moment: Float, in times: [Float]) -> (low: Int, high: Int, share: Float) {
        let last = times.count - 1
        if last <= 0 || moment <= times[0] {
            return (0, 0, 0)
        }
        if moment >= times[last] {
            return (last, last, 0)
        }

        var low = 0
        var high = last
        while high - low > 1 {
            let middle = (low + high) / 2
            if times[middle] <= moment {
                low = middle
            } else {
                high = middle
            }
        }
        return (low, high, (moment - times[low]) / (times[high] - times[low]))
    }

    private static func vector(_ values: [Float], _ key: (low: Int, high: Int, share: Float)) -> SIMD3<Float> {
        let from = SIMD3<Float>(values[key.low * 3], values[key.low * 3 + 1], values[key.low * 3 + 2])
        guard key.share > 0 else {
            return from
        }
        let to = SIMD3<Float>(values[key.high * 3], values[key.high * 3 + 1], values[key.high * 3 + 2])
        return from + (to - from) * key.share
    }

    private static func turn(_ values: [Float], _ key: Int) -> simd_quatf {
        simd_quatf(ix: values[key * 4], iy: values[key * 4 + 1], iz: values[key * 4 + 2], r: values[key * 4 + 3])
    }
}

/// A box in the world, its sides along the axes.
public struct FigureBox: Equatable, Sendable {
    /// At how many moments of a movement the joints are looked at for the space it sweeps.
    public static let sweepSamples = 12
    /// Limbs have thickness, and the head is wider than its joint: this much around the joints, in metres.
    public static let sweepMargin: Float = 0.14

    /// Whether a joint of this name takes part in measuring the space of a movement. Those of
    /// the fingers do not: the frame of a movement stayed where it was when the fingers got
    /// joints of their own.
    public static func measures(_ joint: String) -> Bool {
        !(joint.hasPrefix("fingers_") || joint.hasPrefix("fingertips_") || joint.hasPrefix("thumb_"))
    }

    public let min: SIMD3<Float>
    public let max: SIMD3<Float>

    public init(min: SIMD3<Float>, max: SIMD3<Float>) {
        self.min = min
        self.max = max
    }

    public var center: SIMD3<Float> {
        (min + max) / 2
    }
}
