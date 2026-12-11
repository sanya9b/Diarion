import Foundation
import simd

/// Where the camera stands to show a movement of the figure (spec 22, D12): at the angles the
/// catalogue names for the exercise, looking at the middle of the space the movement sweeps
/// through, from the closest place where all of that space is in the picture. It stands there for
/// the whole movement: the figure moves, the picture around it does not. `fit()` and `orbit()` of
/// the phone's page (tools/figure/web/src/viewer.js), number for number.
public struct FigureCamera: Equatable, Sendable {
    /// The angle of view, top to bottom, in degrees: the phone's page has the same.
    public static let fieldOfViewDegrees: Float = 30

    /// How much further than the closest place the camera stands, for a little air around the
    /// figure: what the page draws a film for the watch with.
    public static let air: Float = 1.02

    /// The point looked at.
    public let target: SIMD3<Float>
    /// How far from that point the camera stands.
    public let distance: Float
    /// Where the camera stands.
    public let position: SIMD3<Float>

    public init(target: SIMD3<Float>, distance: Float, position: SIMD3<Float>) {
        self.target = target
        self.distance = distance
        self.position = position
    }

    /// The camera that frames a box at these angles, for a picture so many times as wide as it
    /// is high.
    public static func framing(_ box: FigureBox, yawDegrees: Float, pitchDegrees: Float,
                               air: Float = FigureCamera.air, aspect: Float = 1) -> FigureCamera {
        let yaw = yawDegrees * .pi / 180
        let pitch = pitchDegrees * .pi / 180
        let target = box.center
        // From far away on the line of sight, how much nearer or further must the camera be for
        // each corner of the box to lie just inside the picture.
        let probe: Float = 10
        let from = orbit(target, yaw: yaw, pitch: pitch, distance: probe)
        let axes = FigureCamera.axes(from: from, to: target)
        let tanV = tan(fieldOfViewDegrees * .pi / 360)
        let tanH = tanV * aspect

        var extra = -Float.infinity
        for corner in 0..<8 {
            let point = SIMD3<Float>(
                corner & 1 != 0 ? box.max.x : box.min.x,
                corner & 2 != 0 ? box.max.y : box.min.y,
                corner & 4 != 0 ? box.max.z : box.min.z)
            let offset = point - from
            let x = simd_dot(offset, axes.right)
            let y = simd_dot(offset, axes.up)
            let depth = simd_dot(offset, axes.forward)
            extra = Swift.max(extra, abs(x) / tanH - depth, abs(y) / tanV - depth)
        }

        let distance = (probe + extra) * air
        return FigureCamera(target: target, distance: distance,
                            position: orbit(target, yaw: yaw, pitch: pitch, distance: distance))
    }

    /// The camera's place and turn in the world, as a matrix: its right, its up and the way
    /// behind it in the first three columns (a camera looks down its own negative z), and where
    /// it stands in the fourth.
    public var transform: simd_float4x4 {
        FigureCamera.looking(from: position, to: target)
    }

    /// The matrix of something that stands at one point and looks at another, the world's up
    /// being up: a camera, or a lamp that shines the way it looks.
    public static func looking(from position: SIMD3<Float>, to target: SIMD3<Float>) -> simd_float4x4 {
        let axes = FigureCamera.axes(from: position, to: target)
        return simd_float4x4(columns: (
            SIMD4<Float>(axes.right.x, axes.right.y, axes.right.z, 0),
            SIMD4<Float>(axes.up.x, axes.up.y, axes.up.z, 0),
            SIMD4<Float>(-axes.forward.x, -axes.forward.y, -axes.forward.z, 0),
            SIMD4<Float>(position.x, position.y, position.z, 1)))
    }

    /// The point at a distance from a target, round it by yaw and above it by pitch (radians).
    static func orbit(_ target: SIMD3<Float>, yaw: Float, pitch: Float, distance: Float) -> SIMD3<Float> {
        SIMD3<Float>(
            target.x + distance * sin(yaw) * cos(pitch),
            target.y + distance * sin(pitch),
            target.z + distance * cos(yaw) * cos(pitch))
    }

    /// Right, up and forward of a look from one point at another. A look straight up or down has
    /// no right of its own; the world's x stands in for it.
    private static func axes(from position: SIMD3<Float>, to target: SIMD3<Float>)
        -> (right: SIMD3<Float>, up: SIMD3<Float>, forward: SIMD3<Float>) {
        let gap = target - position
        let forward = simd_length(gap) > 0 ? simd_normalize(gap) : SIMD3<Float>(0, 0, -1)
        var right = simd_cross(forward, SIMD3<Float>(0, 1, 0))
        right = simd_length(right) > 1e-6 ? simd_normalize(right) : SIMD3<Float>(1, 0, 0)
        return (right, simd_cross(right, forward), forward)
    }
}

/// Which moment of a movement the figure is held at, where it does not run (spec 22, D12).
public enum FigureStill {
    /// How many moments a second a movement is thought of as having, for the poses of a dimmed
    /// dial: the films the watch showed before it drew the figure had as many frames.
    private static let momentsASecond: Double = 30

    /// The share of a movement a dimmed dial shows in this second of a stretch, from nought up
    /// to one (the owner's word, 2026-12-11: the watch should not go dark in a workout). With
    /// the wrist down the system draws the screen about once a second, so nothing can move
    /// there; what can be shown is one pose a second. The poses are those of `PoseFilm.quietFrame`:
    /// a quick movement as its two ends, a slow one as a pose for each second it takes, beginning
    /// at the telling moment.
    public static func quietShare(inSecond second: Int, lasting seconds: Double, poster: Double) -> Double {
        guard seconds.isFinite, seconds > 0 else {
            return 0
        }

        let moments = Swift.max(2, Int((seconds * momentsASecond).rounded()))
        let telling = Swift.min(moments - 1, Swift.max(0, Int(((poster.isFinite ? poster : 0.5) * Double(moments)).rounded())))
        let moment = PoseFilm.quietFrame(inSecond: second, of: moments, lasting: seconds, poster: telling)
        return Double(moment) / Double(moments)
    }
}
