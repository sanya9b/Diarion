#!/usr/bin/env python3
"""Reference numbers for the figure the Apple Watch draws itself (spec 22, D12).

The watch app reads the phone app's own model (Resources/Raw/figure/figure-b.glb) and moves it
with code of its own: Swift, in native/watch-app/DiarionWatchCore (FigureModel, FigureCamera).
This script is a second implementation of the same reading and the same arithmetic, in plain
Python, written to say what the page of the phone app does (tools/figure/web/src/viewer.js):
a clip sampled at a moment, the joints placed in the world, the space a clip sweeps through,
and where the camera stands to frame it. Its numbers go into

  Diarion.Tests/Fixtures/watch-figure/figure-b.json

and `swift test` holds the Swift side to them. Run it again when the model or a motion changes:

  python -I tools/figure/watch_figure_goldens.py

With --films <pack> it also lays the joints over the frames of a pack of watch films drawn by the
page itself (native/watch-app/DiarionWatch/Films/exercise-films.bin) and says how many joints
land on the figure: the check that this arithmetic is the page's arithmetic. Needs Pillow.
"""

import json
import math
import struct
import sys
from pathlib import Path

REPOSITORY = Path(__file__).resolve().parent.parent.parent
MODEL = REPOSITORY / "Resources" / "Raw" / "figure" / "figure-b.glb"
CATALOG = REPOSITORY / "Diarion.Core" / "Resources" / "Workouts" / "workout-catalog.json"
GOLDENS = REPOSITORY / "Diarion.Tests" / "Fixtures" / "watch-figure" / "figure-b.json"

# What viewer.js draws a film with: the angle of view, a square picture, a little air.
FOV_DEGREES = 30.0
FILM_AIR = 1.02
# measure() of viewer.js: this many moments of a clip, and this much around the joints.
SWEEP_SAMPLES = 12
SWEEP_MARGIN = 0.14
# ...and without the joints of the fingers: a hand is measured by its wrist.
FINGER_JOINTS = ("fingers_", "fingertips_", "thumb_")
# ...and with what is held far out of the hands' reach, a barbell's bar and its plates: a rod
# this long from end to end, or thicker than the margin. The page makes room for them. The watch
# draws nothing that is held and measures without it (FigureModel.swept), so the examples below
# are clips that hold nothing of the kind.
LONG_ROD = 0.6

# The clips the examples are taken from: standing, lying, one done on each side, a quick one,
# a slow one, and one whose hips travel.
EXAMPLES = ["squat", "plank", "side-plank", "jumping-jacks", "arm-circles", "burpee", "windmill", "push-up"]
# Shares of a clip the joints are written down at.
MOMENTS = [0.0, 0.13, 0.5, 0.77]

COMPONENTS = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}
FORMATS = {5120: "b", 5121: "B", 5122: "h", 5123: "H", 5125: "I", 5126: "f"}


class Glb:
    def __init__(self, path):
        data = Path(path).read_bytes()
        magic, version, length = struct.unpack_from("<4sII", data, 0)
        if magic != b"glTF" or version != 2:
            raise ValueError("not a glTF 2 binary")
        at = 12
        self.doc = None
        self.bin = b""
        while at < length:
            size, kind = struct.unpack_from("<I4s", data, at)
            body = data[at + 8:at + 8 + size]
            if kind == b"JSON":
                self.doc = json.loads(body)
            elif kind == b"BIN\x00":
                self.bin = body
            at += 8 + size

    def accessor(self, index):
        accessor = self.doc["accessors"][index]
        view = self.doc["bufferViews"][accessor["bufferView"]]
        components = COMPONENTS[accessor["type"]]
        fmt = FORMATS[accessor["componentType"]]
        size = struct.calcsize(fmt)
        stride = view.get("byteStride") or components * size
        start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
        values = []
        for i in range(accessor["count"]):
            values.append(struct.unpack_from("<" + fmt * components, self.bin, start + i * stride))
        return values


# ---- arithmetic -------------------------------------------------------------------------------

def quat_matrix(q):
    x, y, z, w = q
    return [
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ]


def local_matrix(t, r, s):
    m = quat_matrix(r)
    return [
        [m[0][0] * s[0], m[0][1] * s[1], m[0][2] * s[2], t[0]],
        [m[1][0] * s[0], m[1][1] * s[1], m[1][2] * s[2], t[1]],
        [m[2][0] * s[0], m[2][1] * s[1], m[2][2] * s[2], t[2]],
        [0.0, 0.0, 0.0, 1.0],
    ]


def multiply(a, b):
    return [[sum(a[i][k] * b[k][j] for k in range(4)) for j in range(4)] for i in range(4)]


def apply(m, point):
    return tuple(m[i][0] * point[0] + m[i][1] * point[1] + m[i][2] * point[2] + m[i][3] for i in range(3))


def slerp(a, b, t):
    dot = sum(x * y for x, y in zip(a, b))
    if dot < 0:
        b = tuple(-x for x in b)
        dot = -dot
    if dot > 0.9995:
        q = tuple(x + (y - x) * t for x, y in zip(a, b))
    else:
        angle = math.acos(dot)
        sa = math.sin(angle)
        wa = math.sin((1 - t) * angle) / sa
        wb = math.sin(t * angle) / sa
        q = tuple(x * wa + y * wb for x, y in zip(a, b))
    length = math.sqrt(sum(x * x for x in q))
    return tuple(x / length for x in q)


def lerp(a, b, t):
    return tuple(x + (y - x) * t for x, y in zip(a, b))


class Figure:
    def __init__(self, path):
        glb = Glb(path)
        doc = glb.doc
        self.nodes = doc["nodes"]
        self.parents = [None] * len(self.nodes)
        for index, node in enumerate(self.nodes):
            for child in node.get("children", []):
                self.parents[child] = index
        skin = doc["skins"][0]
        self.joints = skin["joints"]
        # where each joint stands at rest, undone: a rest point times this, times where the joint
        # stands now, is where the joint has taken the point (a glTF matrix is written by columns)
        self.inverse_binds = [[[flat[column * 4 + line] for column in range(4)] for line in range(4)]
                              for flat in glb.accessor(skin["inverseBindMatrices"])]
        names = [self.nodes[joint].get("name", "") for joint in self.joints]
        self.rest = []
        for node in self.nodes:
            if "matrix" in node:
                raise ValueError("a node with a matrix: the figure's nodes are written as T, R, S")
            self.rest.append((
                tuple(node.get("translation", (0.0, 0.0, 0.0))),
                tuple(node.get("rotation", (0.0, 0.0, 0.0, 1.0))),
                tuple(node.get("scale", (1.0, 1.0, 1.0))),
            ))
        self.clips = {}
        self.far = {}   # by clip: (place of the bone among the joints, start, end, radius) of what is held far out
        for animation in doc.get("animations", []):
            rods = []
            for name, ax, ay, az, bx, by, bz, radius in (animation.get("extras") or {}).get("held", []):
                long = math.dist((ax, ay, az), (bx, by, bz)) > LONG_ROD
                if (long or radius > SWEEP_MARGIN) and name in names:
                    rods.append((names.index(name), (ax, ay, az), (bx, by, bz), radius))
            self.far[animation["name"]] = rods
            tracks = []
            for channel in animation["channels"]:
                sampler = animation["samplers"][channel["sampler"]]
                if sampler.get("interpolation", "LINEAR") != "LINEAR":
                    raise ValueError("a track that is not linear")
                times = [value[0] for value in glb.accessor(sampler["input"])]
                tracks.append((channel["target"]["node"], channel["target"]["path"], times, glb.accessor(sampler["output"])))
            self.clips[animation["name"]] = tracks

    def duration(self, clip):
        return max(track[2][-1] for track in self.clips[clip])

    def pose(self, clip, time):
        """T, R, S of every node at a moment of a clip: the rest pose where the clip says nothing."""
        pose = [list(rest) for rest in self.rest]
        for node, path, times, values in self.clips[clip]:
            if time <= times[0]:
                value = values[0]
            elif time >= times[-1]:
                value = values[-1]
            else:
                low, high = 0, len(times) - 1
                while high - low > 1:
                    middle = (low + high) // 2
                    if times[middle] <= time:
                        low = middle
                    else:
                        high = middle
                share = (time - times[low]) / (times[high] - times[low])
                value = slerp(values[low], values[high], share) if path == "rotation" else lerp(values[low], values[high], share)
            if path == "translation":
                pose[node][0] = tuple(value)
            elif path == "rotation":
                pose[node][1] = tuple(value)
            elif path == "scale":
                pose[node][2] = tuple(value)
        return pose

    def world(self, pose):
        done = [None] * len(self.nodes)

        def of(index):
            if done[index] is None:
                local = local_matrix(*pose[index])
                parent = self.parents[index]
                done[index] = local if parent is None else multiply(of(parent), local)
            return done[index]

        return [of(index) for index in range(len(self.nodes))]

    def joint_positions(self, clip, time):
        world = self.world(self.pose(clip, time))
        return [(world[j][0][3], world[j][1][3], world[j][2][3]) for j in self.joints]

    def swept(self, clip):
        """measure() of viewer.js: the box the joints sweep through, with a margin, down to the floor,
        and what is held far out of the hands' reach with it."""
        duration = self.duration(clip)
        low = [math.inf] * 3
        high = [-math.inf] * 3
        measured = [place for place, joint in enumerate(self.joints)
                    if not self.nodes[joint].get("name", "").startswith(FINGER_JOINTS)]
        for i in range(SWEEP_SAMPLES):
            world = self.world(self.pose(clip, duration * i / SWEEP_SAMPLES))
            points = [(world[j][0][3], world[j][1][3], world[j][2][3]) for j in self.joints]
            for point in (points[place] for place in measured):
                for axis in range(3):
                    low[axis] = min(low[axis], point[axis])
                    high[axis] = max(high[axis], point[axis])
            for place, start, end, radius in self.far[clip]:
                carried = multiply(world[self.joints[place]], self.inverse_binds[place])
                a, b = apply(carried, start), apply(carried, end)
                length = math.dist(a, b)
                out = max(0.0, radius - SWEEP_MARGIN)   # the margin covers a thin rod already
                for axis in range(3):
                    # a disc across the rod reaches this far along the axis
                    wide = out * math.sqrt(max(0.0, 1.0 - ((b[axis] - a[axis]) / length) ** 2))
                    low[axis] = min(low[axis], a[axis] - wide, b[axis] - wide)
                    high[axis] = max(high[axis], a[axis] + wide, b[axis] + wide)
        low = [value - SWEEP_MARGIN for value in low]
        high = [value + SWEEP_MARGIN for value in high]
        low[1] = 0.0
        return low, high


def orbit(target, yaw, pitch, distance):
    return (
        target[0] + distance * math.sin(yaw) * math.cos(pitch),
        target[1] + distance * math.sin(pitch),
        target[2] + distance * math.cos(yaw) * math.cos(pitch),
    )


def camera_axes(position, target):
    forward = [t - p for p, t in zip(position, target)]
    length = math.sqrt(sum(x * x for x in forward))
    forward = [x / length for x in forward]
    right = [forward[1] * 0 - forward[2] * 1, forward[2] * 0 - forward[0] * 0, forward[0] * 1 - forward[1] * 0]
    length = math.sqrt(sum(x * x for x in right))
    right = [x / length for x in right]
    up = [
        right[1] * forward[2] - right[2] * forward[1],
        right[2] * forward[0] - right[0] * forward[2],
        right[0] * forward[1] - right[1] * forward[0],
    ]
    return right, up, forward


def fit(box, yaw_degrees, pitch_degrees, air=FILM_AIR, aspect=1.0):
    """fit() of viewer.js: where to look and from how far, so that the whole box is in the picture."""
    low, high = box
    yaw = math.radians(yaw_degrees)
    pitch = math.radians(pitch_degrees)
    target = tuple((a + b) / 2 for a, b in zip(low, high))
    probe = 10.0
    position = orbit(target, yaw, pitch, probe)
    right, up, forward = camera_axes(position, target)
    tan_v = math.tan(math.radians(FOV_DEGREES) / 2)
    tan_h = tan_v * aspect
    extra = -math.inf
    for i in range(8):
        corner = (high[0] if i & 1 else low[0], high[1] if i & 2 else low[1], high[2] if i & 4 else low[2])
        offset = [c - p for c, p in zip(corner, position)]
        x = sum(a * b for a, b in zip(offset, right))
        y = sum(a * b for a, b in zip(offset, up))
        depth = sum(a * b for a, b in zip(offset, forward))
        extra = max(extra, abs(x) / tan_h - depth, abs(y) / tan_v - depth)
    distance = (probe + extra) * air
    return target, distance, orbit(target, yaw, pitch, distance)


def project(point, position, target, pixels, aspect=1.0):
    right, up, forward = camera_axes(position, target)
    offset = [c - p for c, p in zip(point, position)]
    x = sum(a * b for a, b in zip(offset, right))
    y = sum(a * b for a, b in zip(offset, up))
    depth = sum(a * b for a, b in zip(offset, forward))
    tan_v = math.tan(math.radians(FOV_DEGREES) / 2)
    return ((x / (depth * tan_v * aspect) + 1) / 2 * pixels, (1 - y / (depth * tan_v)) / 2 * pixels)


def rounded(values, digits=5):
    return [round(float(value), digits) for value in values]


def cameras():
    catalog = json.loads(CATALOG.read_text(encoding="utf-8"))
    return {exercise.get("clip", exercise["id"]): exercise["camera"] for exercise in catalog["exercises"] if "camera" in exercise}


def goldens(figure):
    views = cameras()
    clips = []
    for name in EXAMPLES:
        duration = figure.duration(name)
        low, high = figure.swept(name)
        view = views[name]
        target, distance, position = fit((low, high), view["yaw"], view["pitch"])
        clips.append({
            "clip": name,
            "duration": round(duration, 5),
            "sweptMin": rounded(low),
            "sweptMax": rounded(high),
            "yaw": view["yaw"],
            "pitch": view["pitch"],
            "cameraTarget": rounded(target),
            "cameraDistance": round(distance, 5),
            "cameraPosition": rounded(position),
            "moments": [
                {"share": share, "joints": [rounded(point) for point in figure.joint_positions(name, duration * share)]}
                for share in MOMENTS
            ],
        })
    return {
        "model": "Resources/Raw/figure/figure-b.glb",
        "writtenBy": "tools/figure/watch_figure_goldens.py",
        "fieldOfView": FOV_DEGREES,
        "air": FILM_AIR,
        "joints": [figure.nodes[j].get("name", "") for j in figure.joints],
        "clipCount": len(figure.clips),
        "clips": clips,
    }


def films(path):
    data = Path(path).read_bytes()
    first = data.index(b"\n")
    second = data.index(b"\n", first + 1)
    index = json.loads(data[first + 1:second])
    at = second + 1
    for entry in index["pictures"]:
        yield entry["id"], data[at:at + entry["length"]]
        at += entry["length"]


def check_against_films(figure, pack):
    """Lays the joints over the frames the page drew: how many of them land on the figure."""
    import io

    from PIL import Image

    views = cameras()
    total = 0
    landed = 0
    worst = (1.0, "")
    for name, blob in films(pack):
        if name not in figure.clips or name not in views:
            continue
        end = blob.index(b"\n")
        _, _, count, _, _ = blob[:end].decode("ascii").split(" ")
        count = int(count)
        strip = Image.open(io.BytesIO(blob[end + 1:])).convert("L")
        pixels = strip.height
        duration = figure.duration(name)
        target, _, position = fit(figure.swept(name), views[name]["yaw"], views[name]["pitch"])
        mine = 0
        on = 0
        for frame in range(0, count, max(1, count // 6)):
            for point in figure.joint_positions(name, duration * frame / count):
                x, y = project(point, position, target, pixels)
                mine += 1
                if 0 <= x < pixels and 0 <= y < pixels:
                    # a joint lies inside a limb: the frame is lit there, on a black ground
                    box = strip.crop((frame * pixels + max(0, int(x) - 2), max(0, int(y) - 2),
                                      frame * pixels + min(pixels, int(x) + 3), min(pixels, int(y) + 3)))
                    if box.getextrema()[1] > 40:
                        on += 1
        total += mine
        landed += on
        share = on / mine if mine else 0
        if share < worst[0]:
            worst = (share, name)
    print("joints on the figure: %d of %d (%.1f%%); the worst clip is %s with %.0f%%" % (
        landed, total, 100.0 * landed / max(1, total), worst[1], 100 * worst[0]))


def main():
    figure = Figure(MODEL)
    if len(sys.argv) > 2 and sys.argv[1] == "--films":
        check_against_films(figure, sys.argv[2])
        return 0

    GOLDENS.parent.mkdir(parents=True, exist_ok=True)
    with open(GOLDENS, "w", encoding="utf-8", newline="\n") as file:
        json.dump(goldens(figure), file, indent=1)
        file.write("\n")
    print("%d clips in the model, %d written down -> %s" % (len(figure.clips), len(EXAMPLES), GOLDENS))
    return 0


if __name__ == "__main__":
    sys.exit(main())
