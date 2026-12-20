"""Builds the exercise figures for the workouts module (spec 22, D6/D7, R9).

Run with Blender 4.5, never with plain Python:

    blender -b --factory-startup -P tools/figure/build_figures.py -- \
        --mh D:/WORK/tools/mpfb --out Resources/Raw/figure [--preview D:/WORK/tmp/figure-proto/preview]

What it makes:

  * two people, a man and a woman: MakeHuman's base mesh (CC0), shaped by the recipes below, in a
    T-shirt and shorts cut from MakeHuman's own "tights" shell, with its eyes and a hair cap.
    `human.py` reads the data files and stands the body in the rig's rest pose; `--mh` says where the
    unpacked MPFB add-on is;
  * an armature of 27 bones, measured from the body's own joints (three of them a hand are its
    fingers: they stay as the body has them unless a movement closes the hand round something);
  * one looping action per exercise, authored as "where the hips are, what stays planted" and
    solved here (FK in world axes, two-bone IK, pins), then written as plain keyframes;
  * `figure-<id>.glb` with every action as a named clip, and optional preview renders.

`--figure a` builds one of them; without it both are built.

Axes are Blender's: Z up, the figure faces -Y, +X is the figure's left. The glTF exporter turns
that into Y up / facing +Z, which is what the viewer expects.
"""

import argparse
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import human  # noqa: E402  (the folder of this file is not on Blender's path until the line above)

FPS = 30


# --------------------------------------------------------------------------------------------
# Figures. A figure is a recipe: which MakeHuman shapes, how it is dressed, what colour it is.
# Its measurements (joint heights, limb lengths) are read off the shaped body, not written here.
# --------------------------------------------------------------------------------------------

def srgb(text):
    """'#RRGGBB' as the linear values Blender and glTF store."""
    channels = [int(text[i:i + 2], 16) / 255.0 for i in (1, 3, 5)]
    return tuple(c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in channels)


FIGURE_A = {
    "id": "a",
    # MakeHuman targets and how much of each: a young man, a little more muscle than average
    "shape": [
        ("macrodetails/caucasian-male-young", 1.0),
        ("macrodetails/universal-male-young-maxmuscle-averageweight", 0.45),
        ("macrodetails/proportions/male-young-averagemuscle-averageweight-idealproportions", 0.3),
        ("macrodetails/proportions/male-young-maxmuscle-averageweight-idealproportions", 0.25),
    ],
    "arm_angle": 30.0,  # the rest pose: degrees away from straight down
    # T-shirt: the hem in metres above the hip joints; the sleeve as a share of the upper arm; the
    # collar as a ball around the base of the neck (its radius, how far above and behind the neck
    # joint its centre is) flattened by a plane (how far above the neck joint it passes, how steeply
    # it rises towards the nape); how wide the ribs of the collar and the cuffs are; how far the
    # cloth stands off the shell, and how much further at the cuff; how much of the arm stays
    # under the sleeve (one can look into it); how far the cloth may hang off the
    # body where the body is hollow, and how many rounds of smoothing take it there; how many
    # rounds spread its bone weights, so it bends more gently than the skin under it
    "shirt": {"hem": 0.055, "sleeve": 0.56,
              "collar": 0.085, "collar_up": 0.014, "collar_back": -0.006, "plane_up": -0.034, "plane_tilt": 0.34,
              "rib": 0.011, "ease": 0.007, "sleeve_ease": 0.003, "sleeve_tuck": 0.04,
              "drape": 0.018, "drape_rounds": 8, "soften_rounds": 6},
    # shorts, in metres from the hip joints: where the top (under the T-shirt) and the hem sit,
    # and how far the cloth stands off the shell
    "shorts": {"above_hip": 0.09, "below_hip": 0.23, "ease": 0.003},
    "tuck": 0.035,  # how much skin stays under the edge of anything worn
    "iris_angle": 30.0,
    # hair: the hairline as (degrees around the head, height) pairs, see human.dress(); below
    # `ear_top` (same units) whatever stands out past the skull is an ear and stays bare; then how
    # far the cap stands off the scalp at its edge, over the sides and extra on top, and how far
    # in from the hairline it reaches that thickness (metres)
    "hair": {"line": [(0, 0.64), (35, 0.64), (55, 0.50), (70, 0.36), (82, 0.24), (92, 0.20), (120, 0.19),
                      (140, -0.20), (180, -0.40)],
             "ear_top": 0.4, "edge": 0.0012, "thick": 0.005, "top": 0.015, "fade": 0.028},
    "brows": {"shift": 0.004, "half_length": 0.027, "half_height": 0.0042, "above_eye": 0.0205,
              "arch": 0.003, "slope": 0.002, "lift": 0.0012},
    # the colours the figure comes with: its look on every theme until a person chooses others
    "colors": {"skin": "#D9A27F", "hair": "#3A2D27", "eye": "#F3EFEA", "iris": "#3B2A20",
               "shirt": "#929FA7", "shorts": "#4E5A63", "accent": "#C26D53"},
    "triangles": 14500,  # R8 allows 15 000 per figure
}

FIGURE_B = {
    "id": "b",
    # a young woman of average build, a little toned
    "shape": [
        ("macrodetails/caucasian-female-young", 1.0),
        ("macrodetails/universal-female-young-maxmuscle-averageweight", 0.3),
        ("macrodetails/proportions/female-young-averagemuscle-averageweight-idealproportions", 0.5),
    ],
    "arm_angle": 30.0,
    "shirt": {"hem": 0.05, "sleeve": 0.46,
              "collar": 0.080, "collar_up": 0.012, "collar_back": -0.006, "plane_up": -0.022, "plane_tilt": 0.34,
              "rib": 0.010, "ease": 0.006, "sleeve_ease": 0.002, "sleeve_tuck": 0.04,
              "drape": 0.018, "drape_rounds": 8, "soften_rounds": 6},
    "shorts": {"above_hip": 0.085, "below_hip": 0.17, "ease": 0.003},
    "tuck": 0.035,
    "iris_angle": 30.0,
    # hair gathered back into a bun: the cap lies close to the scalp; the bun sits `rise` degrees
    # above straight back, its centre `out` metres beyond the scalp
    "hair": {"line": [(0, 0.60), (30, 0.58), (50, 0.44), (62, 0.30), (72, 0.16), (80, 0.08), (120, 0.08),
                      (140, -0.24), (180, -0.46)],
             "ear_top": 0.24, "edge": 0.0012, "thick": 0.006, "top": 0.008, "fade": 0.028,
             "bun": {"rise": 38.0, "radius": 0.044, "out": 0.020}},
    "brows": {"shift": 0.004, "half_length": 0.025, "half_height": 0.0030, "above_eye": 0.0215,
              "arch": 0.0035, "slope": 0.002, "lift": 0.0012},
    "colors": {"skin": "#D9A27F", "hair": "#4A3226", "eye": "#F3EFEA", "iris": "#4A3524",
               "shirt": "#929FA7", "shorts": "#4E5A63", "accent": "#C26D53"},
    "triangles": 14500,
}

FIGURES = {"a": FIGURE_A, "b": FIGURE_B}
MATERIALS = ["skin", "hair", "eye", "iris", "shirt", "shorts", "accent"]


# --------------------------------------------------------------------------------------------
# Small maths
# --------------------------------------------------------------------------------------------

def rx(deg):
    return Matrix.Rotation(math.radians(deg), 3, "X")


def ry(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Y")


def rz(deg):
    return Matrix.Rotation(math.radians(deg), 3, "Z")


def about(axis, deg):
    return Matrix.Rotation(math.radians(deg), 3, Vector(axis).normalized())


def slerp(a, b, t):
    return a.to_quaternion().slerp(b.to_quaternion(), t).to_matrix()


def sstep(e0, e1, x):
    if e0 == e1:
        return 0.0 if x < e0 else 1.0
    t = max(0.0, min(1.0, (x - e0) / (e1 - e0)))
    return t * t * (3.0 - 2.0 * t)


def ease(x):
    return 0.5 - 0.5 * math.cos(math.pi * max(0.0, min(1.0, x)))


def lerp(a, b, t):
    return a + (b - a) * t


def hermite(x, y0, y1, m0, m1):
    """From y0 to y1 as x goes from 0 to 1, leaving with the slope m0 and arriving with m1.

    For joining two stretches of a movement so that the speed does not jump where they meet."""
    x = max(0.0, min(1.0, x))
    x2, x3 = x * x, x * x * x
    return (2 * x3 - 3 * x2 + 1) * y0 + (x3 - 2 * x2 + x) * m0 + (3 * x2 - 2 * x3) * y1 + (x3 - x2) * m1


def there_and_back(t, a, b, c, d):
    """0 until `a`, eased up to 1 by `b`, held, eased back down between `c` and `d`."""
    if t <= b:
        return ease((t - a) / (b - a))
    if t <= c:
        return 1.0
    return 1.0 - ease((t - c) / (d - c))


def to_and_fro(t, ramp=0.07):
    """From 0 at the start of a cycle to 1 half way through it and back to 0 at its end: at a
    steady pace both ways, slowing only to turn round, within `ramp` of the cycle either side
    of each turn. For a movement that goes round a few times one way and then as many the other."""
    turn = 2.0 * ramp / math.pi                 # what one half of a turn-round covers
    half = 0.5 - 2.0 * ramp + 2.0 * turn        # what the way there covers

    def there(u):
        if u < ramp:
            return turn * (1.0 - math.cos(math.pi * u / (2.0 * ramp)))
        if u < 0.5 - ramp:
            return turn + u - ramp
        return half - turn * (1.0 - math.sin(math.pi * (u - 0.5 + ramp) / (2.0 * ramp)))

    t = t % 1.0
    return (there(t) if t < 0.5 else half - there(t - 0.5)) / half


def through(x, knots):
    """Where a movement that goes through `knots` - (moment, value) pairs in order - is at `x`:
    eased from each knot to the next, so it turns round at every one of them without a jump in
    speed; before the first knot and after the last it stays at theirs."""
    if x <= knots[0][0]:
        return knots[0][1]
    for (x0, y0), (x1, y1) in zip(knots, knots[1:]):
        if x <= x1:
            return lerp(y0, y1, ease((x - x0) / (x1 - x0)))
    return knots[-1][1]


def in_twos(t, one, other, spring_one, spring_other):
    """A warm-up movement on a count of four, the way a class is led through it: to one side on
    "one", a part of the way back and to the same side again on "two", across to the other side
    on "three", a part of the way back and there again on "four", and across to the first side.
    Done as a pendulum - once here, once there - it reads as a body dangling, not as an exercise.

    `one` (above zero) and `other` (below it) are how far it goes to either side, `spring_one`
    and `spring_other` where it comes back to between the two goes of a pair. The four counts
    are a quarter of the cycle apart; the cycle starts where the way across to the first side
    passes zero, so count `n` falls at `(n - _middle(one, other)) / 4` of it: a poster or a
    preview of a count is taken there."""
    knots = [(0.0, other), (1.0, one), (1.5, spring_one), (2.0, one),
             (3.0, other), (3.5, spring_other), (4.0, other)]
    return through((4.0 * t + _middle(one, other)) % 4.0, knots)


def _middle(one, other):
    """How far into the way across from `other` to `one`, as a share of it, the movement of
    `in_twos` passes zero."""
    return math.acos(1.0 - 2.0 * other / (other - one)) / math.pi


def twist_about(m, axis):
    """Degrees of the turn about `axis` that the rotation `m` holds (its swing-twist split)."""
    q = m.to_quaternion()
    angle = math.degrees(2.0 * math.atan2(Vector((q.x, q.y, q.z)).dot(axis), q.w))
    return (angle + 180.0) % 360.0 - 180.0


def resample(rows, step):
    """Cubic Hermite through `rows` (first column is the parameter), sampled every ~`step`."""
    rows = sorted(rows, key=lambda r: r[0])
    n, width = len(rows), len(rows[0])
    tangents = []
    for i in range(n):
        lo, hi = rows[max(i - 1, 0)], rows[min(i + 1, n - 1)]
        span = hi[0] - lo[0]
        tangents.append([(hi[k] - lo[k]) / span for k in range(width)])
    out = []
    for i in range(n - 1):
        a, b = rows[i], rows[i + 1]
        h = b[0] - a[0]
        count = max(1, round(h / step))
        for j in range(count):
            t = j / count
            h00, h10 = 2 * t**3 - 3 * t**2 + 1, t**3 - 2 * t**2 + t
            h01, h11 = -2 * t**3 + 3 * t**2, t**3 - t**2
            row = [a[0] + h * t]
            for k in range(1, width):
                row.append(h00 * a[k] + h10 * h * tangents[i][k] + h01 * b[k] + h11 * h * tangents[i + 1][k])
            out.append(row)
    out.append(list(rows[-1]))
    return out


# --------------------------------------------------------------------------------------------
# Skeleton
# --------------------------------------------------------------------------------------------

def skeleton(fig):
    """Returns ({bone: (head, tail, parent)}, order) in armature space."""
    bones = {}
    order = []

    def add(name, head, tail, parent):
        bones[name] = (Vector(head), Vector(tail), parent)
        order.append(name)

    def mid(key):
        y, z = fig["spine"][key]
        return (0.0, y, z)

    add("hips", mid("root"), mid("waist"), None)
    add("spine", mid("waist"), mid("chest"), "hips")
    add("chest", mid("chest"), mid("neck"), "spine")
    add("neck", mid("neck"), mid("head"), "chest")
    add("head", mid("head"), mid("top"), "neck")

    for side, sx in (("l", 1.0), ("r", -1.0)):
        sh = Vector((fig["shoulder"][0] * sx, fig["shoulder"][1], fig["shoulder"][2]))
        collar = Vector((fig["clavicle"][0] * sx, fig["clavicle"][1], fig["clavicle"][2]))
        d = arm_dir(fig, sx)
        elbow = sh + d * fig["upper_arm"]
        wrist = elbow + d * fig["forearm"]
        add(f"shoulder_{side}", collar, sh, "chest")
        add(f"upper_arm_{side}", sh, elbow, f"shoulder_{side}")
        add(f"forearm_{side}", elbow, wrist, f"upper_arm_{side}")
        add(f"hand_{side}", wrist, wrist + d * fig["hand"], f"forearm_{side}")

        def of_hand(key):
            """A measure of the hand: the figure carries the left hand's."""
            x, y, z = fig[key]
            return Vector((x * sx, y, z))

        add(f"fingers_{side}", of_hand("knuckles"), of_hand("bends"), f"hand_{side}")
        add(f"fingertips_{side}", of_hand("bends"), of_hand("fingertips"), f"fingers_{side}")
        add(f"thumb_{side}", of_hand("thumb"), of_hand("thumb_tip"), f"hand_{side}")

        hx = fig["hip_x"] * sx
        ball = Vector((hx, fig["ball"][0], fig["ball"][1]))
        add(f"thigh_{side}", (hx, 0, fig["hip_z"]), (hx, 0, fig["knee_z"]), "hips")
        add(f"shin_{side}", (hx, 0, fig["knee_z"]), (hx, 0, fig["ankle_z"]), f"thigh_{side}")
        add(f"foot_{side}", (hx, 0, fig["ankle_z"]), ball, f"shin_{side}")
        add(f"toe_{side}", ball, (hx, fig["toe_tip"][0], fig["toe_tip"][1]), f"foot_{side}")
    return bones, order


def arm_dir(fig, sx):
    a = math.radians(fig["arm_angle"])
    return Vector((math.sin(a) * sx, 0.0, -math.cos(a)))


def arm_side_axis(fig, sx):
    """Perpendicular to the rest arm in the frontal plane; elbow flexion turns about it."""
    a = math.radians(fig["arm_angle"])
    return Vector((math.cos(a), 0.0, math.sin(a) * sx))


def hand_flat(fig, sx, fingers, palm):
    """The world rotation that lays a hand down: where its fingers point and what its palm faces.
    At rest the fingers go on along the arm and the palm faces the body."""
    along = arm_dir(fig, sx)
    inward = arm_side_axis(fig, sx) * -sx
    rest = Matrix((along, inward, along.cross(inward))).transposed()
    f = Vector(fingers).normalized()
    p = Vector(palm)
    p = (p - f * p.dot(f)).normalized()
    return Matrix((f, p, f.cross(p))).transposed() @ rest.transposed()


def lying_depths(fig, body):
    """How far the surface stands from the joints where a lying body meets the floor, in metres,
    read off the dressed mesh: the seat behind the hip joints and the shoulder blades (both as
    the rest pose's y), the chest in front of the shoulder joints, and the front of the pelvis
    (the rest pose's y again, forwards: what a body lying face down rests on)."""
    points = [v.co for v in body.data.vertices]

    def furthest(low, high, half_width, sign):
        return max(sign * p.y for p in points if low < p.z < high and abs(p.x) < half_width)

    sy, sz = fig["shoulder"][1], fig["shoulder"][2]
    return {
        "seat": furthest(fig["hip_z"] - 0.08, fig["hip_z"] + 0.04, 0.20, 1.0),
        "back": furthest(sz - 0.14, sz - 0.02, 0.16, 1.0),
        "chest": sy + furthest(sz - 0.22, sz - 0.06, 0.16, -1.0),
        "front": furthest(fig["hip_z"] - 0.08, fig["hip_z"] + 0.04, 0.20, -1.0),
    }


# --------------------------------------------------------------------------------------------
# Mesh
# --------------------------------------------------------------------------------------------

def make_mesh(name, points, faces_by_material, weights):
    """One object from the listed faces; vertices nobody uses are left behind."""
    used = sorted({i for faces in faces_by_material.values() for face in faces for i in face})
    index = {old: new for new, old in enumerate(used)}
    faces, slots = [], []
    for material, listed in faces_by_material.items():
        for face in listed:
            faces.append([index[i] for i in face])
            slots.append(MATERIALS.index(material))
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([tuple(points[i]) for i in used], [], faces)
    mesh.polygons.foreach_set("material_index", slots)
    mesh.polygons.foreach_set("use_smooth", [True] * len(faces))
    mesh.update()
    for material in MATERIALS:
        mesh.materials.append(bpy.data.materials[material])
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    groups = [obj.vertex_groups.new(name=bone) for bone in human.BONES]
    for new, old in enumerate(used):
        for column, value in enumerate(weights[old]):
            if value > 1e-4:
                groups[column].add([new], float(value), "REPLACE")
    return obj


def four_bones(obj):
    """glTF carries four bones per vertex. Choosing them here, once the mesh is final, means the
    previews show what ships and the exporter has nothing to drop."""
    for vertex in obj.data.vertices:
        held = sorted(vertex.groups, key=lambda g: -g.weight)
        total = sum(g.weight for g in held[:4])
        for g in held[4:]:
            obj.vertex_groups[g.group].remove([vertex.index])
        for g in held[:4]:
            g.weight = g.weight / total


def triangles(obj):
    return sum(len(p.vertices) - 2 for p in obj.data.polygons)


def decimate(obj, budget):
    """Collapses edges until the object fits; weights and materials survive, the two halves stay mirrored."""
    have = triangles(obj)
    if have <= budget:
        return
    modifier = obj.modifiers.new("Decimate", "DECIMATE")
    modifier.ratio = budget / have
    modifier.use_symmetry, modifier.symmetry_axis = True, "X"
    with bpy.context.temp_override(object=obj, active_object=obj, selected_objects=[obj]):
        bpy.ops.object.modifier_apply(modifier=modifier.name)


def make_material(name, color):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.85
    bsdf.inputs["Metallic"].default_value = 0.0
    mat.diffuse_color = (*color, 1.0)
    return mat


def build_objects(fig, person):
    bones, order = skeleton(fig)
    assert order == human.BONES

    arm_data = bpy.data.armatures.new("figure")
    arm_obj = bpy.data.objects.new("figure", arm_data)
    bpy.context.scene.collection.objects.link(arm_obj)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")
    for name in order:
        head, tail, parent = bones[name]
        eb = arm_data.edit_bones.new(name)
        eb.head, eb.tail, eb.roll = head, tail, 0.0
        if parent:
            eb.parent = arm_data.edit_bones[parent]
            eb.use_connect = False
    bpy.ops.object.mode_set(mode="OBJECT")
    for pb in arm_obj.pose.bones:
        pb.rotation_mode = "QUATERNION"

    # The colours a figure comes with, on every theme alike; the app replaces the ones a person
    # has chosen (spec 22, D17). The shorts must not be the dark theme's background.
    for material in MATERIALS:
        make_material(material, srgb(fig["colors"][material]))

    points, weights, skin, worn = human.dress(person, fig)
    body = make_mesh("body", points, skin, weights)
    extras = make_mesh("worn", points, worn, weights)
    decimate(body, fig["triangles"] - triangles(extras))
    with bpy.context.temp_override(object=body, active_object=body, selected_objects=[body, extras],
                                   selected_editable_objects=[body, extras]):
        bpy.ops.object.join()
    four_bones(body)

    body.modifiers.new("Armature", "ARMATURE").object = arm_obj
    body.parent = arm_obj
    return arm_obj, body, bones, order


# --------------------------------------------------------------------------------------------
# Poses: FK in world axes, two-bone IK, pins
# --------------------------------------------------------------------------------------------

def L(m):
    """Rotation relative to the parent, written in world axes as if the parent stood at rest."""
    return ("local", m)


def W(m):
    """Rotation relative to the rest pose, whatever the parents do."""
    return ("world", m)


def B(m, share):
    """Between following the parent (share 0) and the world rotation `m` (share 1)."""
    return ("blend", m, share)


SIDES = (("l", 1.0), ("r", -1.0))
DOWN, FORWARD, BACK = Vector((0.0, 0.0, -1.0)), Vector((0.0, -1.0, 0.0)), Vector((0.0, 1.0, 0.0))


class Rig:
    def __init__(self, fig, arm_obj, bones, order):
        self.fig, self.arm, self.bones, self.order = fig, arm_obj, bones, order
        self.head = {n: bones[n][0] for n in order}
        self.parent = {n: bones[n][2] for n in order}
        self.rest = {n: arm_obj.data.bones[n].matrix_local.copy() for n in order}
        self.thigh_len = fig["hip_z"] - fig["knee_z"]
        self.shin_len = fig["knee_z"] - fig["ankle_z"]
        self.arm_len = fig["upper_arm"] + fig["forearm"]
        self.miss = 0.0   # how far the worst target of an arm or a leg lay beyond its reach

    def ankle(self, sx, x=None, y=0.0):
        return Vector(((self.fig["hip_x"] if x is None else x) * sx, y, self.fig["ankle_z"]))

    def ball(self, sx):
        return Vector((self.fig["hip_x"] * sx, self.fig["ball"][0], self.fig["ball"][1]))

    def at(self, pose, bone, point):
        """Where a rest point carried by `bone` ends up in this pose."""
        _, delta = self.solve(pose)
        return delta[bone] @ Vector(point)

    def settled(self, pose):
        """The same pose with its plant turned into a place for the hips. A pose settled once can
        go on moving the limb it was planted on without dragging the body along."""
        bone, point, target = pose["plant"]
        rest = {key: value for key, value in pose.items() if key != "plant"}
        root_loc = Vector(pose.get("root_loc", (0.0, 0.0, 0.0)))
        _, bare = self.solve({"rot": pose.get("rot", {}), "root_loc": root_loc})
        rest["root_loc"] = root_loc + Vector(target) - bare[bone] @ Vector(point)
        return rest

    def solve(self, pose):
        """pose keys:
          rot       {bone: L() / W() / B()}
          root_loc  Vector, where the hips go
          plant     (bone, rest point, target): moves the whole figure so that the point lands on the
                    target, before arms and legs are solved, so their targets hold where they are
                    written. The bone must not hang on a solved arm or leg.
          legs      {side: (ankle target, knee hint)}
          arms      {side: (wrist target, elbow hint)}; a hand given as W() or B() shares its turn about
                    the arm with the forearm, as a wrist cannot twist
          pin       (bone, rest point, target): as plant, but after everything, moving the targets too
          turn      degrees about the vertical through the origin, applied last
        Returns ({bone: local 4x4 in armature space}, {bone: delta})."""
        rot = pose.get("rot", {})
        legs = pose.get("legs", {})
        arms = pose.get("arms", {})
        if "plant" in pose:
            return self.solve(self.settled(pose))
        root_loc = Vector(pose.get("root_loc", (0.0, 0.0, 0.0)))

        total = {}   # world rotation of each bone relative to rest
        local = {}   # each bone's own transform about its head, parent taken as at rest
        delta = {}   # maps a rest point carried by the bone to where it ends up
        shift = Matrix.Translation(root_loc)
        solved = {}

        for name in self.order:
            parent = self.parent[name]
            parent_rot = total[parent] if parent else Matrix.Identity(3)
            part, side = name[:-2], name[-1]
            if part == "thigh" and side in legs:
                hip = delta[parent] @ self.head[name]
                solved[name], solved[f"shin_{side}"] = self._two_bones(
                    hip, *legs[side], self.thigh_len, self.shin_len, DOWN, FORWARD)
            if part == "upper_arm" and side in arms:
                along = arm_dir(self.fig, 1.0 if side == "l" else -1.0)
                upper, fore = self._two_bones(
                    delta[parent] @ self.head[name], *arms[side],
                    self.fig["upper_arm"], self.fig["forearm"], along, BACK)
                hand = rot.get(f"hand_{side}")
                if hand and hand[0] != "local":
                    share = 0.6 * (hand[2] if hand[0] == "blend" else 1.0)
                    fore = fore @ about(along, share * twist_about(fore.inverted() @ hand[1], along))
                solved[name], solved[f"forearm_{side}"] = upper, fore

            given = ("world", solved[name]) if name in solved else rot.get(name, ("local", Matrix.Identity(3)))
            if given[0] == "world":
                own = parent_rot.inverted() @ given[1]
            elif given[0] == "blend":
                own = slerp(Matrix.Identity(3), parent_rot.inverted() @ given[1], given[2])
            else:
                own = given[1]
            total[name] = parent_rot @ own
            pivot = Matrix.Translation(self.head[name])
            local[name] = pivot @ own.to_4x4() @ pivot.inverted()
            if parent:
                delta[name] = delta[parent] @ local[name]
            else:
                local[name] = shift @ local[name]
                delta[name] = local[name]

        moves = []
        if "pin" in pose:
            bone, point, target = pose["pin"]
            moves.append(Matrix.Translation(Vector(target) - delta[bone] @ Vector(point)))
        if "turn" in pose:
            moves.append(rz(pose["turn"]).to_4x4())
        for move in moves:
            root = self.order[0]
            local[root] = move @ local[root]
            delta = {n: move @ d for n, d in delta.items()}
        return local, delta

    def _two_bones(self, start, target, hint, l1, l2, rest_along, rest_bend):
        """Two-bone IK. At rest the chain points along `rest_along` and its middle joint would
        bend out towards `rest_bend`; `hint` says which way that joint goes now. Returns the
        world rotations of both bones relative to rest."""
        to = Vector(target) - start
        self.miss = max(self.miss, to.length - (l1 + l2))
        dist = max(abs(l1 - l2) + 1e-4, min(l1 + l2 - 1e-4, to.length))
        along = to.normalized()
        a = (l1 * l1 - l2 * l2 + dist * dist) / (2.0 * dist)
        h = math.sqrt(max(l1 * l1 - a * a, 0.0))
        hint = Vector(hint)
        bend = (hint - along * hint.dot(along)).normalized()
        middle = start + along * a + bend * h
        end = start + along * dist
        rest = Matrix((rest_along, rest_bend, rest_along.cross(rest_bend))).transposed()

        def frame(direction):
            out = (bend - direction * bend.dot(direction)).normalized()
            posed = Matrix((direction, out, direction.cross(out))).transposed()
            return posed @ rest.transposed()

        return frame((middle - start).normalized()), frame((end - middle).normalized())

    def basis(self, local):
        return {n: self.rest[n].inverted() @ local[n] @ self.rest[n] for n in self.order}

    def write_action(self, name, frames, pose_at):
        """pose_at(t in [0, 1]) -> pose. Frame `frames` repeats frame 0, so the clip loops."""
        anim = self.arm.animation_data_create()
        action = bpy.data.actions.new(name)
        anim.action = action
        previous = {}
        for frame in range(frames + 1):
            local, _ = self.solve(pose_at((frame % frames) / frames))
            for bone, m in self.basis(local).items():
                pb = self.arm.pose.bones[bone]
                q = m.to_quaternion()
                if bone in previous and previous[bone].dot(q) < 0.0:
                    q.negate()
                previous[bone] = q.copy()
                pb.rotation_quaternion = q
                pb.keyframe_insert("rotation_quaternion", frame=frame)
                if self.parent[bone] is None:
                    pb.location = m.to_translation()
                    pb.keyframe_insert("location", frame=frame)
        for fcurve in _fcurves(action):
            for key in fcurve.keyframe_points:
                key.interpolation = "LINEAR"
        track = anim.nla_tracks.new()
        track.name = name
        track.strips.new(name, 0, action)
        anim.action = None
        return action

    def apply(self, pose):
        """Poses the armature directly (for previews)."""
        local, delta = self.solve(pose)
        for bone, m in self.basis(local).items():
            pb = self.arm.pose.bones[bone]
            pb.rotation_quaternion = m.to_quaternion()
            pb.location = m.to_translation() if self.parent[bone] is None else Vector((0, 0, 0))
        bpy.context.view_layer.update()
        return delta


def _fcurves(action):
    if hasattr(action, "layers") and len(action.layers):
        for layer in action.layers:
            for strip in layer.strips:
                for bag in strip.channelbags:
                    yield from bag.fcurves
    else:
        yield from action.fcurves


def bisect(fn, lo, hi, steps=40):
    flo = fn(lo)
    for _ in range(steps):
        mid = 0.5 * (lo + hi)
        fmid = fn(mid)
        if (fmid > 0) == (flo > 0):
            lo, flo = mid, fmid
        else:
            hi = mid
    return 0.5 * (lo + hi)


# --------------------------------------------------------------------------------------------
# Exercises
# --------------------------------------------------------------------------------------------

def squat(rig):
    """Bodyweight squat: feet planted a little wider than the hips, arms reach forward on the way down."""
    fig = rig.fig
    leg = fig["hip_z"]      # everything below is in shares of it: a shorter figure squats as deep
    stance, toes_out = 0.173 * leg, 12.0
    arm_out = fig["arm_angle"]

    def depth(t):
        if t < 0.40:
            return ease(t / 0.40)
        if t < 0.48:
            return 1.0
        if t < 0.86:
            return 1.0 - ease((t - 0.48) / 0.38)
        return 0.0

    def pose(t):
        d = depth(t)
        lean = 44.0 * d
        rot = {
            "hips": W(rx(0.36 * lean)),
            "spine": L(rx(0.32 * lean)),
            "chest": L(rx(0.32 * lean)),
            "neck": L(rx(-0.26 * lean)),
            "head": L(rx(-0.30 * lean)),
        }
        legs = {}
        for side, sx in (("l", 1.0), ("r", -1.0)):
            hang = ry(sx * (arm_out - 7.0))
            reach = rx(-84.0) @ ry(sx * (arm_out + 3.0))
            rot[f"upper_arm_{side}"] = W(slerp(hang, reach, d))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(14.0 - 8.0 * d)))
            rot[f"foot_{side}"] = W(rz(sx * toes_out))
            hint = Vector((math.sin(math.radians(toes_out + 6.0)) * sx, -1.0, 0.0))
            legs[side] = (rig.ankle(sx, x=stance), hint)
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, 0.263 * leg * d, -0.006 - 0.473 * leg * d))}

    return 75, pose


def plank(rig):
    """Forearm plank: toes and elbows on the floor, body in one line; only the breath moves."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    elbow_height = 0.040
    toe_y = 0.80

    def build(pitch, breath):
        rot = {
            "hips": W(rx(pitch)),
            "spine": L(rx(-1.2 * breath)),
            "chest": L(rx(-1.2 * breath)),
            "neck": L(rx(-10.0)),
            "head": L(rx(-8.0 + 2.0 * breath)),
        }
        for side, sx in (("l", 1.0), ("r", -1.0)):
            rot[f"upper_arm_{side}"] = W(ry(sx * arm_out))
            rot[f"forearm_{side}"] = W(rx(-90.0) @ ry(sx * arm_out))
            rot[f"foot_{side}"] = W(rx(58.0))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        ball = rig.ball(1.0)
        return {"rot": rot, "pin": ("foot_l", ball, (ball.x, toe_y, ball.z))}

    def elbow_gap(pitch, breath):
        _, delta = rig.solve(build(pitch, breath))
        return (delta["upper_arm_l"] @ rig.head["forearm_l"]).z - elbow_height

    def pose(t):
        breath = math.sin(2.0 * math.pi * t)
        pitch = bisect(lambda p: elbow_gap(p, breath), 60.0, 89.0)
        return build(pitch, breath)

    return 90, pose


PALM = 0.030     # the wrist joint above the floor when the palm lies on it
TOE_Y = 0.80     # where the balls of the feet stand in the exercises done face down
SUPINE = rx(90.0) @ rz(180.0)   # on the back, head to the front (-Y): where the prone exercises have it


# -- standing ----------------------------------------------------------------------------------

def jumping_jacks(rig):
    """Jumping jacks: two hops to a cycle. The feet land wide as the arms go up overhead, and
    together again as the arms come down. The arms swing as one wave through the whole cycle and
    turn round while the knees give: with arms that waited on the floor for the next hop, every
    landing was a stop, and the figure looked as if it stuck twice a cycle."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    arm_out = fig["arm_angle"]
    wide = 0.36 * leg            # how far each foot lands outside its hip
    hop, give, soft = 0.05, 0.03, 0.012
    low, high = 10.0, 172.0      # the arm's angle from straight down
    floor = 0.32                 # the share of a hop the feet spend on the floor

    def one_hop(u):
        """(how far the feet have got, how high they are, how much the knees give)"""
        if u < floor:
            return 0.0, 0.0, math.sin(math.pi * u / floor)
        v = (u - floor) / (1.0 - floor)
        return ease(v), math.sin(math.pi * v), 0.0

    def pose(t):
        out = t < 0.5
        travel, air, bend = one_hop(2.0 * t if out else 2.0 * t - 1.0)
        spread = travel if out else 1.0 - travel
        dx = wide * spread
        # lowest in the middle of the stay on the floor with the feet together, highest in the
        # middle of the one with the feet wide
        swing = 0.5 - 0.5 * math.cos(2.0 * math.pi * (t - 0.25 * floor))
        angle = lerp(low, high, swing)
        rot, legs = {}, {}
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(ry(-sx * 24.0 * sstep(70.0, 170.0, angle)))
            rot[f"upper_arm_{side}"] = W(ry(sx * (arm_out - angle)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -12.0))
            rot[f"foot_{side}"] = W(rz(sx * 8.0) @ rx(24.0 * air))
            legs[side] = (Vector((sx * (fig["hip_x"] + dx), 0.0, fig["ankle_z"] + hop * air)),
                          Vector((sx * 0.2, -1.0, 0.0)))
        drop = leg - math.sqrt(leg * leg - dx * dx)
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, 0.0, hop * air - drop - soft - give * bend))}

    return 34, pose


def high_knees(rig):
    """High knees: running on the spot, each knee up to the height of the hip, arms as in a run."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    hop, soft = 0.03, 0.012

    def pose(t):
        air = 0.5 + 0.5 * math.cos(4.0 * math.pi * t)     # off the floor while the legs change over
        beat = math.sin(2.0 * math.pi * t)
        up = {"l": beat * beat if t < 0.5 else 0.0, "r": beat * beat if t >= 0.5 else 0.0}
        rise = hop * air
        rot = {"hips": W(rx(3.0)), "chest": L(rx(3.0)), "neck": L(rx(-3.0)), "head": L(rx(-3.0))}
        legs = {}
        for side, sx in SIDES:
            q = up[side]
            floor = rig.ankle(sx) + Vector((0.0, 0.0, rise))
            high = Vector((sx * fig["hip_x"], -0.78 * rig.thigh_len, fig["hip_z"] - 0.93 * rig.shin_len))
            legs[side] = (floor.lerp(high, q), Vector((sx * 0.1, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(30.0 * q + 14.0 * air * (1.0 - q)))
            # the arm goes back as the knee of its own side comes up
            rot[f"upper_arm_{side}"] = W(rx(sx * 34.0 * beat) @ ry(sx * (arm_out - 7.0)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -85.0))
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, 0.0, rise - soft))}

    return 24, pose


def jump_squat(rig):
    """Jump squat: down as in a squat, then up off the floor, and a soft landing.

    The hips keep their speed through the moment the feet let go and through the landing, as a
    body in the air has to: they rise on the drive, fly a throw's curve and come down into the
    give of the knees. The legs are still a little bent when the feet let go and finish
    straightening in the air, slowing as they do, and bend the same little before the feet
    touch down. Without that the knees snapped straight in one key at the take-off and folded
    in one key at the landing, and the hips lost two thirds of their speed between two keys,
    which read as a stutter."""
    fig = rig.fig
    leg = fig["hip_z"]
    stance, toes_out = 0.173 * leg, 12.0
    arm_out = fig["arm_angle"]
    depth = 0.473 * leg           # how far the hips come down in the squat
    height = 0.17 * leg           # how high the feet get
    down, hold, off, land = 0.34, 0.37, 0.50, 0.72     # where in the cycle each stretch ends
    air = land - off
    bent = 0.12                   # the share of the squat in the legs as the feet let go and as they land
    give = 0.40                   # the share of it the landing sinks to

    # The hips in the air: up with `speed`, pulled back by `pull`, down onto the landing with the
    # same speed, and the feet `height` off the floor at the top.
    slack = depth * bent
    speed = 4.0 * (height + slack) / air
    pull = 2.0 * speed / air
    unbend = 3.0 * slack / speed  # the legs straighten in this long, the fastest way without a jolt

    def moment(t):
        """(how deep the squat is, how high the feet are, how far through the flight: 0, 1, 0)"""
        if t < down:
            return ease(t / down), 0.0, 0.0
        if t < hold:
            return 1.0, 0.0, 0.0
        if t < off:      # the drive: slow out of the bottom, at the speed of the flight as the feet let go
            return hermite((t - hold) / (off - hold), 1.0, bent, 0.0, -speed / depth * (off - hold)), 0.0, 0.0
        if t < land:
            since = t - off
            hips = -slack + speed * since - 0.5 * pull * since * since
            edge = min(since, land - t)
            d = bent * (1.0 - edge / unbend) ** 3 if edge < unbend else 0.0
            return d, max(0.0, hips + depth * d), 0.5 - 0.5 * math.cos(2.0 * math.pi * since / air)
        w = (t - land) / (1.0 - land)      # the landing gives quickly and comes back slowly
        if w < 0.3:
            return hermite(w / 0.3, bent, give, speed / depth * 0.3 * (1.0 - land), 0.0), 0.0, 0.0
        return give * (1.0 - ease((w - 0.3) / 0.7)), 0.0, 0.0

    def pose(t):
        d, h, flight = moment(t)
        lean = 44.0 * d - 5.0 * flight
        rot = {
            "hips": W(rx(0.36 * lean)),
            "spine": L(rx(0.32 * lean)),
            "chest": L(rx(0.32 * lean)),
            "neck": L(rx(-0.26 * lean)),
            "head": L(rx(-0.30 * lean)),
        }
        legs = {}
        point = 34.0 * sstep(0.0, 0.10, h)
        for side, sx in SIDES:
            hang = ry(sx * (arm_out - 7.0))
            reach = rx(-84.0) @ ry(sx * (arm_out + 3.0))
            rot[f"upper_arm_{side}"] = W(rx(26.0 * flight) @ slerp(hang, reach, d))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(14.0 - 8.0 * d)))
            rot[f"foot_{side}"] = W(rz(sx * toes_out) @ rx(point))
            hint = Vector((math.sin(math.radians(toes_out + 6.0)) * sx, -1.0, 0.0))
            legs[side] = (rig.ankle(sx, x=stance) + Vector((0.0, 0.0, h)), hint)
        return {"rot": rot, "legs": legs,
                "root_loc": Vector((0.0, 0.263 * leg * d, h - 0.006 - 0.473 * leg * d))}

    return 66, pose


def tuck_jumps(rig):
    """Tuck jumps: a short dip, a jump straight up, and in the air both knees come up towards
    the chest; then the legs reach down again and the landing is soft, on both feet.

    The hips fly as in the jump squat. The knees come up a moment after the feet let go and
    are down again well before the landing, so the legs have the last of the flight to bend
    for it at the speed of the fall. The arms and the trunk go with the whole flight: with the
    knees they made everything start and stop at once."""
    fig = rig.fig
    leg = fig["hip_z"]
    stance, toes_out = 0.13 * leg, 6.0
    arm_out = fig["arm_angle"]
    depth = 0.30 * leg            # how far the hips come down in the dip
    height = 0.22 * leg           # how high the hips fly above where they stand
    tuck = 0.40 * leg             # how much nearer the hips the feet are at the top
    ahead = 0.22 * leg            # ... and how far in front of where they stand
    down, hold, off, land = 0.25, 0.28, 0.40, 0.67     # where in the cycle each stretch ends
    air = land - off
    knees = 0.06, 0.82            # the stretch of the flight in which the knees come up and go down
    bent = 0.25                   # the share of the dip in the legs as the feet let go and as they land
    give = 0.60                   # the share of it the landing sinks to
    slack = depth * bent
    speed = 4.0 * (height + slack) / air
    pull = 2.0 * speed / air
    unbend = 3.0 * slack / speed

    def moment(t):
        """(how deep the dip is, how high the feet of straight legs are, how far through the flight: 0 to 1)"""
        if t < down:
            return ease(t / down), 0.0, 0.0
        if t < hold:
            return 1.0, 0.0, 0.0
        if t < off:
            return hermite((t - hold) / (off - hold), 1.0, bent, 0.0, -speed / depth * (off - hold)), 0.0, 0.0
        if t < land:
            since = t - off
            hips = -slack + speed * since - 0.5 * pull * since * since
            edge = min(since, land - t)
            d = bent * (1.0 - edge / unbend) ** 3 if edge < unbend else 0.0
            return d, max(0.0, hips + depth * d), since / air
        w = (t - land) / (1.0 - land)      # the landing gives quickly and comes back slowly
        if w < 0.3:
            return hermite(w / 0.3, bent, give, speed / depth * 0.3 * (1.0 - land), 0.0), 0.0, 1.0
        return give * (1.0 - ease((w - 0.3) / 0.7)), 0.0, 1.0

    def pose(t):
        d, h, through = moment(t)
        flight = 0.5 - 0.5 * math.cos(2.0 * math.pi * through)
        fold = 0.5 - 0.5 * math.cos(2.0 * math.pi * max(0.0, min(1.0, (through - knees[0]) / (knees[1] - knees[0]))))
        lean = 30.0 * d + 14.0 * flight
        rot = {
            "hips": W(rx(0.36 * lean)),
            "spine": L(rx(0.32 * lean)),
            "chest": L(rx(0.32 * lean)),
            "neck": L(rx(-0.26 * lean)),
            "head": L(rx(-0.30 * lean)),
        }
        legs = {}
        point = 34.0 * sstep(0.0, 0.25, h)                 # at the speed of this jump 10 cm go by in two keys
        for side, sx in SIDES:
            hang = ry(sx * (arm_out - 7.0))
            back = rx(22.0) @ ry(sx * (arm_out - 4.0))       # the arms go back in the dip ...
            rot[f"upper_arm_{side}"] = W(rx(-22.0 * flight) @ slerp(hang, back, d))     # ... and forward in the air
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(16.0 + 26.0 * flight)))
            rot[f"foot_{side}"] = W(rz(sx * toes_out) @ rx(point))
            hint = Vector((math.sin(math.radians(toes_out + 6.0)) * sx, -1.0, 0.0))
            legs[side] = (rig.ankle(sx, x=stance) + Vector((0.0, -ahead * fold, h + tuck * fold)), hint)
        return {"rot": rot, "legs": legs,
                "root_loc": Vector((0.0, 0.50 * depth * d, h - 0.006 - depth * d))}

    return 76, pose


def hands_on_hips(rig, pose):
    """Gives a pose that says nothing about the arms both hands on the hips."""
    fig = rig.fig
    _, delta = rig.solve(pose)
    pelvis = delta["hips"].to_3x3()
    rot, arms = dict(pose.get("rot", {})), {}
    for side, sx in SIDES:
        grip = Vector((sx * (fig["hip_x"] + 0.085), -0.035, fig["hip_z"] + 0.10))
        arms[side] = (delta["hips"] @ grip, pelvis @ Vector((sx, 0.55, 0.0)))
        rot[f"hand_{side}"] = W(pelvis @ hand_flat(fig, sx, (-sx * 0.15, -0.75, -0.65), (-sx, 0.0, 0.25)))
    return {**pose, "rot": rot, "arms": arms}


def forward_lunges(rig):
    """Forward lunges, one leg and then the other: a long step, down until the front thigh is
    nearly level and the back knee is near the floor, and back up to standing."""
    fig = rig.fig
    thigh, shin = rig.thigh_len, rig.shin_len
    leg = thigh + shin
    heel = 55.0                    # how far the heel of the back foot comes up, degrees
    above = 0.07                   # the hips stop this far above the front knee
    hips_y = -0.55 * leg           # where the hips end up, forward of where they stood
    step = hips_y - math.sqrt(thigh * thigh - above * above)    # the front shin ends upright
    drop = fig["hip_z"] - 0.006 - (fig["ankle_z"] + shin + above)

    def on_ball(sx, degrees):
        """The ankle of a foot that stays on its ball while the heel comes up."""
        ball = rig.ball(sx)
        return ball + rx(degrees) @ (rig.ankle(sx) - ball)

    def one(u, front):
        near = u if u < 0.5 else 1.0 - u      # the way back is the way there, backwards
        travel = ease((near - 0.04) / 0.28)   # the front foot
        along = ease((near - 0.04) / 0.36)    # the hips forward, the back heel up
        down = ease((near - 0.06) / 0.40)
        rot = {"hips": W(rx(5.0 * down)), "neck": L(rx(-3.0 * down))}
        legs = {}
        for side, sx in SIDES:
            if side == front:
                target = rig.ankle(sx) + Vector((0.0, step * travel, 0.06 * math.sin(math.pi * travel)))
                rot[f"foot_{side}"] = W(Matrix.Identity(3))
            else:
                target = on_ball(sx, heel * along)
                rot[f"foot_{side}"] = W(rx(heel * along))
                rot[f"toe_{side}"] = W(Matrix.Identity(3))
            legs[side] = (target, Vector((sx * 0.08, -1.0, 0.0)))
        return hands_on_hips(rig, {"rot": rot, "legs": legs,
                                   "root_loc": Vector((0.0, hips_y * along, -0.006 - drop * down))})

    def pose(t):
        return one(2.0 * t, "l") if t < 0.5 else one(2.0 * t - 1.0, "r")

    return 120, pose


def on_ball(rig, sx, degrees):
    """The ankle of a foot that stays on its ball while the heel comes up by so many degrees."""
    ball = rig.ball(sx)
    return ball + rx(degrees) @ (rig.ankle(sx) - ball)


def reverse_lunges(rig, arms=hands_on_hips):
    """Reverse lunges, one leg and then the other: a long step back onto the ball of the foot,
    down until the front thigh is nearly level and the back knee is near the floor, and back
    up to standing. The front foot never leaves its place: it is the forward lunge seen from
    its other end. `arms` gives the pose its arms: the hands on the hips unless told otherwise."""
    fig = rig.fig
    thigh, shin = rig.thigh_len, rig.shin_len
    leg = thigh + shin
    heel = 55.0                    # how far the heel of the back foot comes up, degrees
    above = 0.07                   # the hips stop this far above the front knee
    hips_y = math.sqrt(thigh * thigh - above * above)    # the hips end up this far behind the front foot: its shin stays upright
    step = hips_y + 0.55 * leg     # where the back foot would stand flat, behind the front one
    drop = fig["hip_z"] - 0.006 - (fig["ankle_z"] + shin + above)

    def one(u, back):
        near = u if u < 0.5 else 1.0 - u      # the way back is the way there, backwards
        travel = ease((near - 0.04) / 0.28)   # the back foot
        along = ease((near - 0.04) / 0.36)    # the hips back
        down = ease((near - 0.06) / 0.40)
        rot = {"hips": W(rx(5.0 * down)), "neck": L(rx(-3.0 * down))}
        legs = {}
        for side, sx in SIDES:
            if side == back:
                # off the floor, back, and down onto the ball of the foot with the heel up
                landed = on_ball(rig, sx, heel) + Vector((0.0, step, 0.0))
                target = rig.ankle(sx).lerp(landed, travel) + Vector((0.0, 0.0, 0.05 * math.sin(math.pi * travel)))
                rot[f"foot_{side}"] = W(rx(heel * travel))
                rot[f"toe_{side}"] = W(Matrix.Identity(3))
            else:
                target = rig.ankle(sx)
                rot[f"foot_{side}"] = W(Matrix.Identity(3))
            legs[side] = (target, Vector((sx * 0.08, -1.0, 0.0)))
        return arms(rig, {"rot": rot, "legs": legs,
                          "root_loc": Vector((0.0, hips_y * along, -0.006 - drop * down))})

    def pose(t):
        return one(2.0 * t, "l") if t < 0.5 else one(2.0 * t - 1.0, "r")

    return 120, pose


def side_lunges(rig):
    """Side lunges, to one side and then to the other: a wide step to the side, the hips go
    back and down over the bent knee while the other leg stays straight, both feet flat and
    pointing forward; a push off the bent leg brings the feet together again."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    straight = 0.985       # of its full length: the leg that stays straight
    step = 0.86 * leg      # how far the foot goes out
    over = 0.66 * leg      # how far the hips follow it
    back = 0.16 * leg      # and how far back they sit
    lean = 34.0            # the trunk forward over the bent knee, degrees

    def one(u, bent):
        way = 1.0 if bent == "l" else -1.0
        other = "r" if bent == "l" else "l"
        near = u if u < 0.5 else 1.0 - u
        travel = ease((near - 0.04) / 0.30)   # the foot going out
        along = ease((near - 0.04) / 0.34)    # the hips after it
        rot = {"hips": W(rx(0.60 * lean * along)), "spine": L(rx(0.22 * lean * along)),
               "chest": L(rx(0.18 * lean * along)),
               "neck": L(rx(-0.25 * lean * along)), "head": L(rx(-0.25 * lean * along))}
        legs = {}
        for side, sx in SIDES:
            if side == bent:
                target = rig.ankle(sx) + Vector((sx * step * travel, 0.0, 0.05 * math.sin(math.pi * travel)))
                # the knee goes out over the toes as the foot goes out; standing, both knees point the same way
                legs[side] = (target, Vector((sx * (0.1 + 0.25 * travel), -1.0, 0.0)))
            else:
                legs[side] = (rig.ankle(sx), Vector((sx * 0.1, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(Matrix.Identity(3))
        # The straight leg keeps its length and swings about its ankle like a post: that is
        # what sets the height of the hips, at every moment of the way.
        level = Vector((way * over * along, back * along, 0.0))
        joint = rig.at({"rot": rot, "root_loc": level}, "hips", rig.head[f"thigh_{other}"])
        reach = joint - rig.ankle(-way)
        height = math.sqrt((straight * leg) ** 2 - reach.x ** 2 - reach.y ** 2)
        return hands_on_hips(rig, {"rot": rot, "legs": legs,
                                   "root_loc": level + Vector((0.0, 0.0, height - reach.z))})

    def pose(t):
        return one(2.0 * t, "l") if t < 0.5 else one(2.0 * t - 1.0, "r")

    return 120, pose


def sumo_squat(rig):
    """Sumo squat: the feet far apart with the toes turned out, the hands on the hips. The hips
    go down between the feet while the knees go out over the toes, and the trunk stays nearly
    upright: with the feet this wide there is little to lean over."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    wide, toes_out = 0.36 * leg, 40.0      # each foot this far outside its hip; degrees
    top = math.sqrt((0.985 * leg) ** 2 - wide ** 2) - leg      # the hips standing, the legs all but straight
    low, back, lean = -0.47 * leg, 0.13 * leg, 22.0            # the hips at the bottom: down, back; the trunk forward
    out = math.radians(toes_out)

    def depth(t):
        if t < 0.40:
            return ease(t / 0.40)
        if t < 0.48:
            return 1.0
        if t < 0.86:
            return 1.0 - ease((t - 0.48) / 0.38)
        return 0.0

    def pose(t):
        d = depth(t)
        rot = {"hips": W(rx(0.36 * lean * d)), "spine": L(rx(0.32 * lean * d)), "chest": L(rx(0.32 * lean * d)),
               "neck": L(rx(-0.26 * lean * d)), "head": L(rx(-0.30 * lean * d))}
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * toes_out))
            # the knee goes where the toes point
            legs[side] = (rig.ankle(sx, x=fig["hip_x"] + wide), Vector((sx * math.sin(out), -math.cos(out), 0.0)))
        return hands_on_hips(rig, {"rot": rot, "legs": legs,
                                   "root_loc": Vector((0.0, back * d, lerp(top, low, d)))})

    return 75, pose


def split_squat(rig):
    """Split squat, the left leg in front (the page mirrors the other side): the feet stay
    where a long step put them, the back one on its ball, the hands on the hips. Both knees
    bend and the hips go straight down until the front thigh is nearly level and the back knee
    is near the floor, and straight up again."""
    fig = rig.fig
    thigh, shin = rig.thigh_len, rig.shin_len
    leg = thigh + shin
    heel_top, heel_low = 42.0, 55.0     # how far the heel of the back foot is up, degrees: standing, at the bottom
    above = 0.08                   # the hips stop this far above the front knee
    front_y = -math.sqrt(thigh * thigh - above * above)     # the front shin stands upright at the bottom
    back_y = 0.60 * leg            # the ball of the back foot, behind where it stands at rest
    tall = fig["ankle_z"] + math.sqrt((0.975 * leg) ** 2 - front_y ** 2)    # the hips with the front leg all but straight
    depth = tall - (fig["ankle_z"] + shin + above)

    def pose(t):
        d = there_and_back(t, 0.04, 0.42, 0.50, 0.92)
        heel = lerp(heel_top, heel_low, d)
        rot = {"hips": W(rx(2.0 + 5.0 * d)), "chest": L(rx(3.0 * d)), "neck": L(rx(-3.0 * d)),
               "foot_l": W(Matrix.Identity(3)), "foot_r": W(rx(heel)), "toe_r": W(Matrix.Identity(3))}
        legs = {"l": (rig.ankle(1.0) + Vector((0.0, front_y, 0.0)), Vector((0.08, -1.0, 0.0))),
                "r": (on_ball(rig, -1.0, heel) + Vector((0.0, back_y, 0.0)), Vector((-0.08, -1.0, 0.0)))}
        return hands_on_hips(rig, {"rot": rot, "legs": legs,
                                   "root_loc": Vector((0.0, 0.0, tall - depth * d - fig["hip_z"]))})

    return 66, pose


def calf_raises(rig):
    """Calf raises: standing with the hands on the hips; up onto the balls of the feet as high
    as the heels go, a short hold, and slowly down again."""
    soft = 0.012
    heel = 40.0          # how far the heels come up, degrees

    def pose(t):
        up = there_and_back(t, 0.04, 0.34, 0.50, 0.92)
        rot, legs = {}, {}
        for side, sx in SIDES:
            legs[side] = (on_ball(rig, sx, heel * up), Vector((sx * 0.1, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(heel * up))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        # the body goes where the ankles go: up, and a little forward over the balls of the feet
        rise = on_ball(rig, 1.0, heel * up) - rig.ankle(1.0)
        return hands_on_hips(rig, {"rot": rot, "legs": legs, "root_loc": Vector((0.0, rise.y, rise.z - soft))})

    return 66, pose


def butt_kicks(rig):
    """Butt kicks: running on the spot with the knees pointing down; each heel in turn is
    thrown up behind towards the seat, arms as in a run."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    hop, soft = 0.03, 0.012
    fold = math.radians(138.0)      # the lower leg at the top, from straight down round to the back

    def pose(t):
        air = 0.5 + 0.5 * math.cos(4.0 * math.pi * t)     # off the floor while the legs change over
        beat = math.sin(2.0 * math.pi * t)
        up = {"l": beat * beat if t < 0.5 else 0.0, "r": beat * beat if t >= 0.5 else 0.0}
        rise = hop * air
        rot = {"hips": W(rx(5.0)), "chest": L(rx(4.0)), "neck": L(rx(-4.0)), "head": L(rx(-4.0))}
        legs = {}
        for side, sx in SIDES:
            q = up[side]
            floor = rig.ankle(sx) + Vector((0.0, 0.0, rise))
            # the thigh hangs straight down and the lower leg folds up behind it
            high = Vector((sx * fig["hip_x"], rig.shin_len * math.sin(fold),
                           fig["hip_z"] - rig.thigh_len - rig.shin_len * math.cos(fold)))
            legs[side] = (floor.lerp(high, q), Vector((sx * 0.1, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(152.0 * q + 14.0 * air * (1.0 - q)))
            # the arm comes forward as the heel of its own side goes up, as in a run
            rot[f"upper_arm_{side}"] = W(rx(-sx * 30.0 * beat) @ ry(sx * (arm_out - 7.0)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -85.0))
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, 0.0, rise - soft))}

    return 24, pose


def jog_in_place(rig):
    """Jogging in place: an easy run on the spot with the trunk upright. Each foot in turn
    comes off the floor a little, its knee going forward and its heel up behind; the arms are
    bent and swing less than in a run."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    hop, soft = 0.022, 0.012
    thigh_up, shin_back = math.radians(32.0), math.radians(44.0)

    def pose(t):
        air = 0.5 + 0.5 * math.cos(4.0 * math.pi * t)     # off the floor while the legs change over
        beat = math.sin(2.0 * math.pi * t)
        up = {"l": beat * beat if t < 0.5 else 0.0, "r": beat * beat if t >= 0.5 else 0.0}
        rise = hop * air
        rot = {"hips": W(rx(2.0)), "chest": L(rx(2.0)), "neck": L(rx(-2.0)), "head": L(rx(-2.0))}
        legs = {}
        for side, sx in SIDES:
            q = up[side]
            floor = rig.ankle(sx) + Vector((0.0, 0.0, rise))
            high = Vector((sx * fig["hip_x"],
                           -rig.thigh_len * math.sin(thigh_up) + rig.shin_len * math.sin(shin_back),
                           fig["hip_z"] - soft - rig.thigh_len * math.cos(thigh_up) - rig.shin_len * math.cos(shin_back)))
            legs[side] = (floor.lerp(high, q), Vector((sx * 0.1, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(50.0 * q + 14.0 * air * (1.0 - q)))
            # the arm goes back as the knee of its own side comes forward
            rot[f"upper_arm_{side}"] = W(rx(sx * 20.0 * beat) @ ry(sx * (arm_out - 7.0)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -80.0))
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, 0.0, rise - soft))}

    return 26, pose


def hops(rig):
    """Hops in place: small springy jumps on both feet, as with a skipping rope but without
    one. The feet stay together and leave the floor at the same moment; the heels never quite
    come down, the knees give a little on every landing, and the elbows stay by the sides.

    Everything goes with one wave: the heels, the knees and the hips are at their lowest
    together and at their highest together, and the toes leave the floor as the square of it,
    so they are down for near half of each hop. Made of a flight and a landing joined at the
    floor, the feet and the knees took the whole speed of the fall in one key: a jolt."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    heel_low, heel_high = 8.0, 40.0     # how far the heels are up, degrees: at the lowest, and at the top of the hop
    clear = 0.06                        # the balls of the feet above the floor at the top
    bent, straight = 0.035, 0.012       # how much shorter than straight the legs are: at the lowest, and at the top
    close = 0.42 * fig["hip_x"]         # each foot this far in from under its hip

    def tiptoe(degrees):
        """The ankle of a foot on its ball with the heel up by so many degrees, from where it stands flat."""
        return on_ball(rig, 1.0, degrees) - rig.ankle(1.0)

    over = 0.5 * (tiptoe(heel_low) + tiptoe(heel_high)).y      # the hips stay over the balls of the feet

    def pose(t):
        w = 0.5 - 0.5 * math.cos(2.0 * math.pi * (t - 0.25))      # 0 at the lowest, 1 at the top
        point = lerp(heel_low, heel_high, w)
        up = clear * w * w
        rise = tiptoe(point).z + up        # the ankles above where they stand flat
        rot = {"hips": W(rx(6.0 - 3.0 * w)), "chest": L(rx(2.0)),
               "neck": L(rx(-3.0)), "head": L(rx(-5.0 + 3.0 * w))}
        legs = {}
        for side, sx in SIDES:
            legs[side] = (on_ball(rig, sx, point) + Vector((-sx * close, 0.0, up)), Vector((sx * 0.1, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(point))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - 0.6 * w * w)
            # the elbows by the sides and the forearms forward: they give with the knees
            rot[f"upper_arm_{side}"] = W(rx(2.0 + 4.0 * w) @ ry(sx * (arm_out - 9.0)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(48.0 - 6.0 * w)))
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, over, rise - lerp(bent, straight, w)))}

    return 16, pose


def in_the_air(u):
    """How far through its way a foot is that goes from one place to another during a hop whose
    wave is 0.5 - 0.5 cos(2 pi u): its speed goes as the square of the wave, as its height does,
    so it travels while it is up and stands still while it is down."""
    a = 2.0 * math.pi * u
    return (0.375 * u - math.sin(a) / (4.0 * math.pi) + math.sin(2.0 * a) / (32.0 * math.pi)) / 0.375


def ski_jumps(rig):
    """Side-to-side jumps: the feet together and the hands on the hips; a jump on both feet to
    one side and a jump back, as over a line on the floor. The hips go less far than the feet,
    so the legs lean in towards the line at every landing and the trunk stays near upright.

    One wave carries a jump, as in the hops: the heels, the knees and the hips are at their
    lowest together and at their highest together. The feet go sideways as its square, like
    their height, so they cross the line in the air and do not slide while they are down."""
    fig = rig.fig
    heel_low, heel_high = 6.0, 38.0     # how far the heels are up, degrees: at the lowest, and at the top of the jump
    clear = 0.10                        # the balls of the feet above the floor at the top
    bent, straight = 0.075, 0.015       # how much shorter than straight the legs are: at the lowest, and at the top
    close = 0.42 * fig["hip_x"]         # each foot this far in from under its hip
    reach = 0.20                        # the feet land this far to the side of the line
    follow = 0.60                       # the share of that the hips go
    lean = 5.0                          # degrees the pelvis leans with the legs

    def tiptoe(degrees):
        """The ankle of a foot on its ball with the heel up by so many degrees, from where it stands flat."""
        return on_ball(rig, 1.0, degrees) - rig.ankle(1.0)

    over = 0.5 * (tiptoe(heel_low) + tiptoe(heel_high)).y      # the hips stay over the balls of the feet

    def one(u, way):
        w = 0.5 - 0.5 * math.cos(2.0 * math.pi * u)        # 0 on the floor, 1 at the top
        aside = way * (2.0 * in_the_air(u) - 1.0)          # -1 where the jump leaves from, 1 where it lands
        point = lerp(heel_low, heel_high, w)
        up = clear * w * w
        rise = tiptoe(point).z + up
        rot = {"hips": W(rx(7.0 - 4.0 * w) @ ry(-lean * aside)), "spine": L(ry(lean * aside)), "chest": L(rx(2.0)),
               "neck": L(rx(-3.0)), "head": L(rx(-5.0 + 3.0 * w))}
        legs = {}
        for side, sx in SIDES:
            legs[side] = (on_ball(rig, sx, point) + Vector((reach * aside - sx * close, 0.0, up)),
                          Vector((sx * 0.1, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(point))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - 0.6 * w * w)
        return hands_on_hips(rig, {"rot": rot, "legs": legs,
                                   "root_loc": Vector((follow * reach * aside, over, rise - lerp(bent, straight, w)))})

    def pose(t):
        return one(2.0 * t, 1.0) if t < 0.5 else one(2.0 * t - 1.0, -1.0)

    return 36, pose


def cross_country_skier(rig):
    """Cross-country skier: small jumps in place with one foot in front and the other behind.
    In the air the feet change places, and the arms go the other way round, each forward with
    the leg of the other side, as with ski poles. Both knees give a little on every landing.

    One wave carries a jump, as in the hops; the feet change places as its square, so they pass
    each other in the air and stand still while they are down."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    stride = 0.20                                         # each foot this far in front of, or behind, where it stands at rest
    heel_front, heel_back, heel_high = 5.0, 26.0, 36.0    # how far a heel is up, degrees: in front, behind, at the top
    clear = 0.05                                          # the balls of the feet above the floor at the top
    bent, straight = 0.045, 0.015                         # how much shorter than straight the longer leg is
    long_leg = fig["hip_z"] - fig["ankle_z"]

    def one(u, front):
        w = 0.5 - 0.5 * math.cos(2.0 * math.pi * u)       # 0 on the floor, 1 at the top
        swap = in_the_air(u)                              # how far the feet have changed places
        up = clear * w * w
        short = lerp(bent, straight, w)
        rot = {"hips": W(rx(5.0 - 2.0 * w)), "chest": L(rx(2.0)), "neck": L(rx(-3.0)), "head": L(rx(-3.0 + 2.0 * w))}
        legs, places = {}, {}
        for side, sx in SIDES:
            ahead = 1.0 - swap if side == front else swap
            point = lerp(lerp(heel_back, heel_front, ahead), heel_high, w)
            places[side] = on_ball(rig, sx, point) + Vector((0.0, stride * (1.0 - 2.0 * ahead), up))
            legs[side] = (places[side], Vector((sx * 0.08, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(point))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - 0.6 * w * w)
            # the arm is back while the leg of its own side is in front
            own = 2.0 * ahead - 1.0
            rot[f"upper_arm_{side}"] = W(rx(30.0 * own) @ ry(sx * (arm_out - 7.0)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(55.0 - 22.0 * own)))
        # the hips stand over the middle of the two feet, as high as the leg that has further to reach allows
        over = 0.5 * (places["l"].y + places["r"].y)
        high = min(place.z - fig["ankle_z"] - long_leg + math.sqrt((long_leg - short) ** 2 - (place.y - over) ** 2)
                   for place in places.values())
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, over, high))}

    def pose(t):
        return one(2.0 * t, "l") if t < 0.5 else one(2.0 * t - 1.0, "r")

    return 32, pose


def march_high_knees(rig):
    """High-knee march: a walk on the spot with the hands on the hips. Each knee comes up in
    front until the thigh is level, and its foot is back on the floor before the other one
    leaves it: there is no hop in it."""
    fig = rig.fig
    soft, sway = 0.012, 0.022     # the knees a little bent; the hips go over the standing foot by this much
    thigh_up, shin_back = math.radians(88.0), math.radians(4.0)

    def pose(t):
        beat = math.sin(2.0 * math.pi * t)       # above zero while the left knee is up
        rot = {"hips": W(rz(-2.0 * beat)), "spine": L(rz(1.5 * beat)), "chest": L(rz(1.5 * beat))}
        legs = {}
        for side, sx in SIDES:
            u = 2.0 * t if side == "l" else 2.0 * t - 1.0
            # both feet stand for a moment between two steps
            q = math.sin(math.pi * min(1.0, max(0.0, (u - 0.05) / 0.90))) ** 2 if 0.0 <= u <= 1.0 else 0.0
            high = Vector((sx * fig["hip_x"],
                           -rig.thigh_len * math.sin(thigh_up) + rig.shin_len * math.sin(shin_back),
                           fig["hip_z"] - soft - rig.thigh_len * math.cos(thigh_up) - rig.shin_len * math.cos(shin_back)))
            legs[side] = (rig.ankle(sx).lerp(high, q), Vector((sx * 0.1, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(26.0 * q))
        return hands_on_hips(rig, {"rot": rot, "legs": legs, "root_loc": Vector((-sway * beat, 0.0, -soft))})

    return 44, pose


def standing_knee_to_elbow(rig):
    """Standing knee to elbow: the hands behind the head, the elbows wide. One knee comes up in
    front, higher than the hip, while the trunk bends and turns towards it and the opposite
    elbow comes down to the knee; the body straightens, the foot is back on the floor, and then
    the other knee and the other elbow go.

    An elbow whose hand lies on the back of the head cannot get far below its shoulder, so it is
    the knee that comes up to it and the trunk that bends, as far as it takes."""
    fig = rig.fig
    tall = fig["height"]
    soft, sway = 0.012, 0.024     # the knees a little bent; the hips go over the standing foot by this much
    turn = 18.0                   # degrees the shoulders turn towards the knee: more, and the elbow goes past it
    near = 0.17                   # from the joint of the elbow to the joint of the knee, the two all but touching

    def one(q, knee, bend):
        """The knee `q` of the way up (0 to 1), the trunk `bend` degrees forward at the top."""
        way = 1.0 if knee == "l" else -1.0
        rot = {"hips": W(rx(0.25 * bend * q)),
               "spine": L(rz(0.4 * way * turn * q) @ rx(0.35 * bend * q)),
               "chest": L(rz(0.6 * way * turn * q) @ rx(0.40 * bend * q)),
               "neck": L(rx(-0.2 * bend * q)), "head": L(rx(-0.2 * bend * q))}
        legs = {}
        for side, sx in SIDES:
            if side == knee:
                # up in front, higher than the hip, and in towards the middle: where the elbow comes down to
                high = Vector((sx * 0.25 * fig["hip_x"], -0.84 * rig.thigh_len,
                               fig["hip_z"] - soft - 0.50 * rig.shin_len))
                legs[side] = (rig.ankle(sx).lerp(high, q), Vector((sx * (0.1 - 0.25 * q), -1.0, 0.5 * q)))
                rot[f"foot_{side}"] = W(rx(26.0 * q * q))
            else:
                legs[side] = (rig.ankle(sx), Vector((sx * 0.1, -1.0, 0.0)))
                rot[f"foot_{side}"] = W(Matrix.Identity(3))
        made = {"rot": rot, "legs": legs, "root_loc": Vector((-way * sway * q, 0.0, -soft))}
        # the hands lie on the back of the head and go where it goes; the elbows are wide, and the
        # one that goes to the knee turns to point at it
        _, delta = rig.solve(made)
        head = delta["head"].to_3x3()
        at = delta[f"thigh_{knee}"] @ rig.head[f"shin_{knee}"]
        made["arms"] = {}
        for side, sx in SIDES:
            wrist = delta["head"] @ Vector((sx * (0.045 * tall + 0.045), 0.045, 0.920 * tall - 0.01))
            hint = head @ Vector((sx, -0.35, 0.15))
            if side != knee:
                # round the line from the shoulder to the wrist, which is all an elbow can do, and at an
                # even pace: mixing the two directions made it whip round half way up
                shoulder = delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
                line = (wrist - shoulder).normalized()
                wide, towards = hint - line * hint.dot(line), (at - shoulder) - line * (at - shoulder).dot(line)
                angle = math.degrees(math.atan2(wide.cross(towards).dot(line), wide.dot(towards)))
                hint = about(line, angle * q) @ wide
            made["arms"][side] = (wrist, hint)
            rot[f"hand_{side}"] = W(head @ hand_flat(fig, sx, (-sx, 0.15, 0.25), FORWARD))
        return made

    def gap(bend):
        _, delta = rig.solve(one(1.0, "l", bend))
        return (delta["upper_arm_r"] @ rig.head["forearm_r"] - delta["thigh_l"] @ rig.head["shin_l"]).length

    # the trunk bends as far as it takes for the elbow to get to the knee, and no further than a body does
    bend = bisect(lambda b: gap(b) - near, 20.0, 60.0)

    def pose(t):
        u, knee = (2.0 * t, "l") if t < 0.5 else (2.0 * t - 1.0, "r")
        return one(there_and_back(u, 0.04, 0.44, 0.54, 0.96), knee, bend)

    return 96, pose      # slowly: the whole trunk is on its way, and on one leg


# -- warming up --------------------------------------------------------------------------------

def march_arm_swings(rig):
    """March in place with arm swings: a walk on the spot. Each knee comes up in turn, half as
    high as in a run, and its foot is back on the floor before the other one leaves it; the
    arms swing from the shoulders, long and loose, the arm forward with the opposite knee."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    soft, sway = 0.012, 0.014     # the knees a little bent; the hips go over the standing foot by this much
    thigh_up, shin_back = math.radians(60.0), math.radians(6.0)

    def pose(t):
        beat = math.sin(2.0 * math.pi * t)       # above zero while the left knee is up
        rot = {"hips": W(rz(-2.5 * beat)), "spine": L(rz(2.5 * beat)), "chest": L(rz(4.0 * beat)),
               "neck": L(rz(-2.0 * beat)), "head": L(rz(-2.0 * beat))}
        legs = {}
        for side, sx in SIDES:
            u = 2.0 * t if side == "l" else 2.0 * t - 1.0
            # both feet stand for a moment between two steps
            q = math.sin(math.pi * min(1.0, max(0.0, (u - 0.05) / 0.90))) ** 2 if 0.0 <= u <= 1.0 else 0.0
            high = Vector((sx * fig["hip_x"],
                           -rig.thigh_len * math.sin(thigh_up) + rig.shin_len * math.sin(shin_back),
                           fig["hip_z"] - soft - rig.thigh_len * math.cos(thigh_up) - rig.shin_len * math.cos(shin_back)))
            legs[side] = (rig.ankle(sx).lerp(high, q), Vector((sx * 0.1, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(24.0 * q))
            # the arm is forward while the knee of the other side is up
            rot[f"upper_arm_{side}"] = W(rx(sx * 38.0 * beat - 10.0) @ ry(sx * (arm_out - 6.0)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(16.0 - sx * 9.0 * beat)))
        return {"rot": rot, "legs": legs, "root_loc": Vector((-sway * beat, 0.0, -soft))}

    return 36, pose


def arm_circles(rig):
    """Arm circles: standing, the straight arms held out to the sides at the height of the
    shoulders, palms down. The hands draw circles the size of a ball: a few rounds forward,
    then as many backward. Nothing else moves, so the clip holds the arms alone."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    rounds, cone = 3, 22.0       # each way; how far the arm leans out of the level, degrees

    def pose(t):
        angle = 2.0 * math.pi * rounds * to_and_fro(t)
        up, forward = math.cos(angle), math.sin(angle)       # from the top of the circle forward
        rot = {}
        for side, sx in SIDES:
            lean = about((0.0, -sx * up, -sx * forward), cone)
            rot[f"shoulder_{side}"] = L(ry(-sx * 24.0 * sstep(70.0, 170.0, 90.0 + cone * up)))
            rot[f"upper_arm_{side}"] = W(lean @ ry(sx * (arm_out - 90.0)))
        return {"rot": rot}

    return 210, pose


def torso_twists(rig):
    """Torso twists: standing with the feet a little wider than the hips, the hands in front of
    the chest and the elbows out. The shoulders turn to one side as far as they go with the
    feet where they are, come most of the way back and turn there again; then the same to
    the other side - "one, two" this way, "three, four" that way. The hips follow only a
    little. Seen from the front: from a camera to one side the turn towards it is the mirror
    of the figure standing, and reads as no turn at all."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    arm_out = fig["arm_angle"]
    wide = 0.07 * leg            # each foot this far outside its hip
    soft = 0.014
    drop = leg - math.sqrt(leg * leg - wide * wide)

    def arms(bend):
        rot = {}
        for side, sx in SIDES:
            # the elbow out and a little down from the shoulder, the upper arm half way round to the front
            rot[f"upper_arm_{side}"] = L(rz(-sx * 40.0) @ ry(sx * (arm_out - 78.0)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -bend))
        return rot

    # the elbows bend until the fingertips of the two hands meet in front of the breastbone
    tip = rig.head["hand_l"] + arm_dir(fig, 1.0) * fig["hand"]
    bend = bisect(lambda a: rig.at({"rot": arms(a)}, "hand_l", tip).x - 0.01, 60.0, 150.0)

    def pose(t):
        turn = in_twos(t, 1.0, -1.0, 0.3, -0.3)
        rot = arms(bend)
        rot.update({"hips": W(rz(9.0 * turn)), "spine": L(rz(16.0 * turn)), "chest": L(rz(20.0 * turn)),
                    "neck": L(rz(4.0 * turn)), "head": L(rz(4.0 * turn))})
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * 8.0))
            legs[side] = (rig.ankle(sx, x=fig["hip_x"] + wide), Vector((sx * 0.15, -1.0, 0.0)))
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, 0.0, -drop - soft))}

    return 108, pose


def hip_circles(rig):
    """Hip circles: standing with the feet wider than the hips, the knees soft and the hands on
    the hips. The pelvis goes round a level circle - forward, to the side, back, to the other
    side - and the trunk leans the other way, so the head stays over the feet. A couple of
    rounds one way, then as many the other."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    wide = 0.09 * leg            # each foot this far outside its hip
    radius = 0.15 * leg          # of the circle the pelvis goes round
    rounds = 2                   # each way
    # the lean that keeps the base of the neck where it was while the pelvis is a radius away
    lean = math.degrees(math.atan2(radius, fig["spine"]["neck"][1] - fig["hip_z"]))
    # low enough for the leg the pelvis is furthest from
    drop = leg - math.sqrt((0.975 * leg) ** 2 - (wide + radius) ** 2)

    def pose(t):
        angle = 2.0 * math.pi * rounds * to_and_fro(t)
        out = Vector((math.sin(angle), -math.cos(angle), 0.0))      # where the pelvis is: forward first
        away = (out.y, -out.x, 0.0)                                  # turning about it leans the top the other way
        rot = {"hips": W(about(away, 0.45 * lean)), "spine": L(about(away, 0.32 * lean)),
               "chest": L(about(away, 0.23 * lean)),
               "neck": L(about(away, -0.40 * lean)), "head": L(about(away, -0.40 * lean))}
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * 10.0))
            legs[side] = (rig.ankle(sx, x=fig["hip_x"] + wide), Vector((sx * 0.2, -1.0, 0.0)))
        return hands_on_hips(rig, {"rot": rot, "legs": legs,
                                   "root_loc": radius * out + Vector((0.0, 0.0, -drop))})

    return 216, pose


def hips_height(rig, rot, x, y, feet, straight=0.992):
    """How far the hips come down from where they stand at rest when they are over (x, y), the
    trunk is turned as `rot` says and the feet stay on the ankles in `feet`: as little as leaves
    the leg that has furthest to go just short of straight."""
    leg = rig.thigh_len + rig.shin_len
    _, delta = rig.solve({"rot": rot, "root_loc": Vector((x, y, 0.0))})
    lows = []
    for side, _ in SIDES:
        name = f"thigh_{side}"
        hip = delta[rig.parent[name]] @ rig.head[name]
        flat = (hip.x - feet[side].x) ** 2 + (hip.y - feet[side].y) ** 2
        lows.append(feet[side].z + math.sqrt((straight * leg) ** 2 - flat) - hip.z)
    return min(lows)


def shoulder_circles(rig):
    """Shoulder circles: standing, the arms hanging loose. The shoulders alone go round - up
    towards the ears, back, down and forward again - a couple of rounds, then as many the other
    way. The arms hang loose and ride along: back as the shoulders go back, the elbows a little
    more bent as they come up; the chest opens as they pass the back. On a small figure the
    shoulders alone would read as a person standing still."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    rounds = 2                               # each way
    middle, lift, sweep = 9.0, 16.0, 18.0    # of the collarbone, degrees: where it circles about, how far up and down, how far back and forward

    def pose(t):
        angle = 2.0 * math.pi * rounds * to_and_fro(t)
        up, back = math.cos(angle), math.sin(angle)       # from the top of the circle backward
        rot = {"spine": L(rx(-1.5 * back)), "chest": L(rx(-4.0 * back)), "neck": L(rx(3.0 * back)),
               "head": L(rx(1.5 * back))}
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(rz(sx * sweep * back) @ ry(-sx * (middle + lift * up)))
            rot[f"upper_arm_{side}"] = W(rx(11.0 * back) @ ry(sx * (arm_out - 7.0 - 3.0 * up)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(14.0 + 10.0 * up)))
        return {"rot": rot}

    return 180, pose


def side_bends(rig):
    """Side bends: standing with the feet as wide as the shoulders and the hands on the hips.
    The trunk leans over to one side in its own plane - no turn, no fold - comes a part of the
    way up and leans there again; then the same to the other side: "one, two" this way,
    "three, four" that way. The hips go a little the other way."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    wide = 0.07 * leg                    # each foot this far outside its hip
    bend, shift = 34.0, 0.04 * leg       # how far the trunk leans, degrees; how far the hips go the other way
    feet = {side: rig.ankle(sx, x=fig["hip_x"] + wide) for side, sx in SIDES}

    def trunk(s):
        return {"hips": W(ry(0.14 * bend * s)), "spine": L(ry(0.42 * bend * s)), "chest": L(ry(0.44 * bend * s)),
                "neck": L(ry(0.10 * bend * s)), "head": L(ry(0.06 * bend * s))}

    low = hips_height(rig, trunk(1.0), -shift, 0.0, feet)     # low enough for the leg the hips are furthest from

    def pose(t):
        s = in_twos(t, 1.0, -1.0, 0.55, -0.55)   # above zero while the trunk leans to the figure's left
        rot = trunk(s)
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * 8.0))
            legs[side] = (feet[side], Vector((sx * 0.15, -1.0, 0.0)))
        return hands_on_hips(rig, {"rot": rot, "legs": legs, "root_loc": Vector((-shift * s, 0.0, low))})

    return 108, pose


def forward_back_bends(rig):
    """Forward and back bends: standing with the hands on the hips and the legs straight. On
    "one" the trunk folds forward from the hips with a long back while the hips go back; it
    comes a part of the way up and folds again on "two"; on "three" it comes up and leans back
    a little, the hips going forward under it, comes nearly upright and leans back again on
    "four". The lean back is small, so the way out of it between the two is most of it: with
    less, the two read as one lean held."""
    leg = rig.thigh_len + rig.shin_len
    fold, arch = 64.0, 24.0              # degrees forward and back
    feet = {side: rig.ankle(sx) for side, sx in SIDES}

    def pose(t):
        lean = in_twos(t, fold, -arch, 0.62 * fold, -0.2 * arch)      # degrees: forward above zero
        # forward the trunk folds mostly at the hips, backward mostly in the back itself; near
        # upright the two are mixed, so no joint changes its speed at once on the way through
        forward = sstep(-10.0, 10.0, lean)

        def share(back, front):
            return lerp(back, front, forward) * lean

        rot = {"hips": W(rx(share(0.30, 0.60))), "spine": L(rx(share(0.35, 0.21))),
               "chest": L(rx(share(0.35, 0.19))),
               "neck": L(rx(share(0.15, -0.10))), "head": L(rx(share(0.20, -0.10)))}
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(Matrix.Identity(3))
            legs[side] = (feet[side], Vector((sx * 0.1, -1.0, 0.0)))
        y = share(0.05 / arch, 0.10 / fold) * leg
        return hands_on_hips(rig, {"rot": rot, "legs": legs,
                                   "root_loc": Vector((0.0, y, hips_height(rig, rot, 0.0, y, feet, 0.995)))})

    return 120, pose


def half_squat(rig):
    """Half squat: the squat taken to half its depth - the hips go back and down until the knees
    are bent about half way to the level thigh, the back stays long, the feet flat; the arms
    come forward to the height of the shoulders for balance."""
    fig = rig.fig
    leg = fig["hip_z"]
    stance, toes_out = 0.173 * leg, 12.0
    arm_out = fig["arm_angle"]
    share = 0.5                  # of the depth of the squat

    def pose(t):
        down = there_and_back(t, 0.0, 0.40, 0.48, 0.86)
        d = share * down
        lean = 44.0 * d
        rot = {
            "hips": W(rx(0.36 * lean)),
            "spine": L(rx(0.32 * lean)),
            "chest": L(rx(0.32 * lean)),
            "neck": L(rx(-0.26 * lean)),
            "head": L(rx(-0.30 * lean)),
        }
        legs = {}
        for side, sx in SIDES:
            hang = ry(sx * (arm_out - 7.0))
            reach = rx(-84.0) @ ry(sx * (arm_out + 3.0))
            rot[f"upper_arm_{side}"] = W(slerp(hang, reach, down))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(14.0 - 8.0 * down)))
            rot[f"foot_{side}"] = W(rz(sx * toes_out))
            hint = Vector((math.sin(math.radians(toes_out + 6.0)) * sx, -1.0, 0.0))
            legs[side] = (rig.ankle(sx, x=stance), hint)
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, 0.263 * leg * d, -0.006 - 0.473 * leg * d))}

    return 60, pose


def windmill(rig):
    """Windmill: standing with the feet well apart and the straight arms out to the sides. The
    trunk folds forward and turns, so that one hand comes down to the shin of the opposite leg
    and the other arm points up; back up to standing, and the same to the other leg. The legs
    stay straight; the arms stay in one line as nearly as the reach allows."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    arm_out = fig["arm_angle"]
    stance = 0.36 * leg          # each foot this far from the middle
    back = 0.10 * leg            # how far the hips go back at the bottom
    around = 84.0                # how far round the shoulders are at the bottom: the hips about the upright, plus the trunk about itself
    reach = 0.999 * rig.arm_len  # the elbows are never quite locked
    feet = {side: rig.ankle(sx, x=stance) for side, sx in SIDES}

    def trunk(d, to, fold, yaw):
        """The body `d` of the way down towards the foot of the side `to` (+1 is the left one),
        the arms still straight out of the shoulders."""
        twist = around - yaw
        rot = {"hips": W(rz(to * yaw * d) @ rx(0.62 * fold * d) @ rz(to * 0.16 * twist * d)),
               "spine": L(rx(0.20 * fold * d) @ rz(to * 0.40 * twist * d)),
               "chest": L(rx(0.18 * fold * d) @ rz(to * 0.44 * twist * d)),
               "neck": L(rx(-5.0 * d)), "head": L(rx(-5.0 * d))}
        legs = {}
        for side, sx in SIDES:
            rot[f"upper_arm_{side}"] = L(ry(sx * (arm_out - 90.0)))
            rot[f"foot_{side}"] = W(rz(sx * 15.0))
            legs[side] = (feet[side], Vector((sx * 0.3, -1.0, 0.0)))
        return {"rot": rot, "legs": legs,
                "root_loc": Vector((0.0, back * d, hips_height(rig, rot, 0.0, back * d, feet)))}

    def joints(pose):
        """The shoulder and the wrist of each side, which way the back of the chest faces, and the rest."""
        _, delta = rig.solve(pose)
        return ({side: (delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"],
                        delta[f"forearm_{side}"] @ rig.head[f"hand_{side}"]) for side, _ in SIDES},
                delta["chest"].to_3x3() @ BACK, delta)

    def fitted(wrist):
        """How far to fold and to turn the hips for the right arm to reach `wrist` just short of
        straight, and of all such ways the one in which it leaves the line of the shoulders least."""
        best = None
        for yaw in range(8, 53, 2):
            fold = bisect(lambda a, yaw=yaw: (wrist - joints(trunk(1.0, 1.0, a, yaw))[0]["r"][0]).length - reach,
                          40.0, 100.0, 24)
            off = (joints(trunk(1.0, 1.0, fold, yaw))[0]["r"][1] - wrist).length
            if best is None or off < best[0]:
                best = (off, fold, float(yaw))
        return best[1], best[2]

    # the right hand comes to the left shin: its fingertips on the front of it, two fifths of the way up
    fold, yaw, goal = 76.0, 26.0, None
    for _ in range(2):
        sides, _, delta = joints(trunk(1.0, 1.0, fold, yaw))
        knee = delta["thigh_l"] @ rig.head["shin_l"]
        touch = feet["l"].lerp(knee, 0.42) + Vector((0.0, -0.055, 0.0))
        goal = touch - (touch - sides["r"][0]).normalized() * fig["hand"]
        fold, yaw = fitted(goal)

    def one(u, to):
        d = there_and_back(u, 0.04, 0.42, 0.52, 0.92)
        pose = trunk(d, to, fold, yaw)
        sides, elbow, _ = joints(pose)
        low = "r" if to > 0.0 else "l"
        near = sstep(0.3, 1.0, d)
        arms = {}
        for side, _ in SIDES:
            shoulder, wrist = sides[side]
            along = (wrist - shoulder).normalized()
            if side == low:
                # the arm keeps its length and only turns towards the shin: a wrist led straight
                # to it would cut the corner and fold the elbow on the way
                there = (Vector((to * goal.x, goal.y, goal.z)) - shoulder).normalized()
                along = along.lerp(there, near).normalized()
            arms[side] = (shoulder + along * reach, elbow)
        return {**pose, "arms": arms}

    def pose(t):
        return one(2.0 * t, 1.0) if t < 0.5 else one(2.0 * t - 1.0, -1.0)

    return 150, pose


def overhead_reach_breath(rig):
    """Overhead reach with the breath: standing. The straight arms come up in front all the way
    overhead as the breath comes in, the palms turn outward at the top, and the arms come down
    through the sides as it goes out. The shoulders rise with the arms and the chest opens."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    side_top = 166.0             # from hanging out through the side to where the arm in front ends up

    def pose(t):
        rise = ease(t / 0.40)                     # up in front
        fall = ease((t - 0.50) / 0.44)            # down through the sides
        roll = 180.0 * ease((t - 0.26) / 0.38)    # the arm about itself: the palms from facing each other to facing out
        height = 180.0 * rise if t < 0.45 else 7.0 + side_top * (1.0 - fall)
        open_ = sstep(40.0, 175.0, height)
        rot = {"spine": L(rx(-2.5 * open_)), "chest": L(rx(-4.0 * open_)),
               "neck": L(rx(-3.0 * open_)), "head": L(rx(-5.0 * open_))}
        for side, sx in SIDES:
            hang = ry(sx * (arm_out - 7.0))
            if t < 0.45:
                base, turn = rx(-180.0 * rise) @ hang, roll
            else:
                # at the top the two ways up differ by half a turn of the arm about itself
                base, turn = ry(-sx * side_top * (1.0 - fall)) @ hang, roll - 180.0
            along = base @ arm_dir(fig, sx)
            rot[f"upper_arm_{side}"] = W(about(along, sx * turn) @ base)
            rot[f"shoulder_{side}"] = L(ry(-sx * 24.0 * sstep(70.0, 170.0, height)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -6.0))
        return {"rot": rot}

    return 150, pose


def tiptoe_squat(rig):
    """Squat on the toes: standing with the heels together, the toes and the knees turned out
    and the hands on the hips. Up onto the balls of the feet; on them, down into a deep squat
    with the back upright, the seat nearly on the heels; up again, still on the toes; and the
    heels come down."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    apart, out = 0.062, 28.0         # each ankle this far from the middle; the feet turned out, degrees
    tall, low = 38.0, 58.0           # how far the heels are up, degrees: standing on the toes, at the bottom
    fold = 0.36                      # from hip to ankle at the bottom, of the leg's length
    behind = 0.05 * leg              # the hips behind the ankles at the bottom
    knees = math.radians(40.0)       # which way the knees go: this far out of straight ahead

    def ankle(sx, heel):
        """The ankle of a turned-out foot that stays on its ball while the heel comes up."""
        spin = rz(sx * out)
        ball = Vector((sx * apart, 0.0, fig["ankle_z"])) + spin @ (rig.ball(sx) - rig.ankle(sx))
        return ball + spin @ rx(heel) @ (rig.ankle(sx) - rig.ball(sx))

    def pose(t):
        up = ease(t / 0.14) - ease((t - 0.86) / 0.12)       # on the toes
        d = there_and_back(t, 0.12, 0.50, 0.56, 0.88)
        heel = tall * up + (low - tall) * d
        rot = {"hips": W(rx(9.0 * d)), "spine": L(rx(1.0 * d)), "neck": L(rx(-5.0 * d)), "head": L(rx(-3.0 * d))}
        feet, legs = {}, {}
        for side, sx in SIDES:
            feet[side] = ankle(sx, heel)
            rot[f"foot_{side}"] = W(rz(sx * out) @ rx(heel))
            rot[f"toe_{side}"] = W(rz(sx * out))
            legs[side] = (feet[side], Vector((sx * math.sin(knees), -math.cos(knees), 0.0)))
        y = feet["l"].y + behind * d
        z = hips_height(rig, rot, 0.0, y, feet, lerp(0.992, fold, d))
        return hands_on_hips(rig, {"rot": rot, "legs": legs, "root_loc": Vector((0.0, y, z))})

    return 96, pose


def big_arm_circles(rig):
    """Big arm circles: standing, both straight arms draw the biggest circles they can past the
    head - up in front, over and down behind for a couple of rounds, then as many the other way.
    Behind the body the arms pass out to the sides, as a shoulder lets them; the shoulders rise
    as the arms pass the top and the chest opens as they pass the back."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    rounds = 2                       # each way
    beside, wide = 7.0, 46.0         # the arm out of the plane it circles in, degrees: hanging and in front; level behind

    def pose(t):
        angle = 2.0 * math.pi * rounds * to_and_fro(t)      # from hanging, up through the front
        behind = max(0.0, -math.sin(angle)) ** 2            # 1 where the arm is level behind the body
        out = beside + (wide - beside) * behind
        raised = math.degrees(math.acos(max(-1.0, min(1.0, math.cos(math.radians(out)) * math.cos(angle)))))
        over = sstep(40.0, 175.0, raised)
        rot = {"spine": L(rx(-2.0 * over - 2.0 * behind)), "chest": L(rx(-3.0 * over - 4.0 * behind)),
               "neck": L(rx(-1.5 * over + 2.0 * behind)), "head": L(rx(-2.5 * over + 2.0 * behind))}
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(rz(sx * 12.0 * behind) @ ry(-sx * 24.0 * sstep(70.0, 170.0, raised)))
            rot[f"upper_arm_{side}"] = W(rx(-math.degrees(angle)) @ ry(sx * (arm_out - out)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -6.0))
        return {"rot": rot}

    return 210, pose


def woodchopper(rig):
    """Woodchopper: standing with the feet wide and the straight arms overhead, the hands
    together. The trunk folds forward, the knees bend and the arms come down in front as one,
    like an axe, and pass between the legs; then the body straightens and the arms go back up
    overhead. The knees never bend past a right angle and nothing springs at the bottom."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    wide, toes_out = 0.15 * leg, 14.0    # each foot this far outside its hip
    fold = 86.0                          # how far the trunk folds, degrees
    top, bottom = -172.0, 40.0           # the arms from straight down, degrees: overhead and a little forward; between the legs
    back, bent = 0.15 * leg, 0.88        # how far the hips go back; from hip to ankle at the bottom, of the leg's length
    reach = 0.985 * rig.arm_len
    half = 0.035                         # each wrist this far from the middle: the hands lie together
    feet = {side: rig.ankle(sx, x=fig["hip_x"] + wide) for side, sx in SIDES}

    def pose(t):
        d = there_and_back(t, 0.05, 0.42, 0.48, 0.90)
        tall = 1.0 - d
        rot = {"hips": W(rx(0.58 * fold * d)),
               "spine": L(rx(0.22 * fold * d - 2.0 * tall)),
               "chest": L(rx(0.20 * fold * d - 3.0 * tall)),
               "neck": L(rx(4.0 * d - 2.0 * tall)), "head": L(rx(4.0 * d - 3.0 * tall))}
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * toes_out))
            legs[side] = (feet[side], Vector((math.sin(math.radians(toes_out + 8.0)) * sx, -1.0, 0.0)))
        y = back * d
        made = {"rot": rot, "legs": legs,
                "root_loc": Vector((0.0, y, hips_height(rig, rot, 0.0, y, feet, lerp(0.992, bent, d))))}
        # the arms swing in the plane that cuts the body in two, straight all the way
        swing = rx(lerp(top, bottom, d))
        along = swing @ DOWN
        _, delta = rig.solve(made)
        raised = math.degrees(along.angle(delta["chest"].to_3x3() @ DOWN))
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(ry(-sx * 24.0 * sstep(70.0, 170.0, raised)))
        _, delta = rig.solve(made)
        joints = {side: delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"] for side, _ in SIDES}
        span = 0.5 * (joints["l"] - joints["r"]).length - half
        grip = 0.5 * (joints["l"] + joints["r"]) + along * math.sqrt(reach * reach - span * span)
        made["arms"] = {side: (grip + Vector((sx * half, 0.0, 0.0)), swing @ BACK) for side, sx in SIDES}
        for side, sx in SIDES:      # palm to palm, the fingers on along the swing
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, along, (-sx, 0.0, 0.0)))
        return made

    return 90, pose


def squat_calf_raise(rig):
    """Squat with a calf raise: the squat, and out of it, as the legs come straight, up onto the
    balls of the feet as high as the heels go, the arms going on from in front to overhead; a
    short hold up there, long from the toes to the fingers; and the heels and the arms come
    back down."""
    fig = rig.fig
    leg = fig["hip_z"]
    stance, toes_out = 0.173 * leg, 12.0
    arm_out = fig["arm_angle"]
    heel_up = 40.0                   # how far the heels come up, degrees
    front, overhead = 84.0, 172.0    # the arms, degrees: in front at the bottom of the squat, beside the head on the toes

    def ankle(sx, heel):
        """The ankle of a turned-out foot that stays on its ball while the heel comes up."""
        spin = rz(sx * toes_out)
        ball = Vector((sx * stance, 0.0, fig["ankle_z"])) + spin @ (rig.ball(sx) - rig.ankle(sx))
        return ball + spin @ rx(heel) @ (rig.ankle(sx) - rig.ball(sx))

    def pose(t):
        d = there_and_back(t, 0.02, 0.32, 0.37, 0.62)        # the squat
        up = there_and_back(t, 0.54, 0.74, 0.82, 0.98)       # on the toes: the heels leave the floor before the legs are straight
        heel = heel_up * up
        arms_up = front * ease((t - 0.02) / 0.30) + (overhead - front) * ease((t - 0.40) / 0.34)
        raised = arms_up * (1.0 - ease((t - 0.82) / 0.16))
        tall = sstep(100.0, overhead, raised)
        lean = 44.0 * d
        rot = {
            "hips": W(rx(0.36 * lean)),
            "spine": L(rx(0.32 * lean - 1.5 * tall)),
            "chest": L(rx(0.32 * lean - 3.0 * tall)),
            "neck": L(rx(-0.26 * lean)),
            "head": L(rx(-0.30 * lean - 3.0 * tall)),
        }
        legs = {}
        for side, sx in SIDES:
            beside = lerp(-7.0, 3.0, sstep(0.0, front, raised)) - 6.0 * sstep(front, overhead, raised)
            rot[f"shoulder_{side}"] = L(ry(-sx * 22.0 * sstep(70.0, 170.0, raised)))
            rot[f"upper_arm_{side}"] = W(rx(-raised) @ ry(sx * (arm_out + beside)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(14.0 - 8.0 * sstep(0.0, front, raised))))
            rot[f"foot_{side}"] = W(rz(sx * toes_out) @ rx(heel))
            rot[f"toe_{side}"] = W(rz(sx * toes_out))
            hint = Vector((math.sin(math.radians(toes_out + 6.0)) * sx, -1.0, 0.0))
            legs[side] = (ankle(sx, heel), hint)
        # the body goes where the ankles go: up, and a little forward over the balls of the feet
        rise = ankle(1.0, heel) - ankle(1.0, 0.0)
        return {"rot": rot, "legs": legs,
                "root_loc": Vector((0.0, 0.263 * leg * d + rise.y, -0.006 - 0.473 * leg * d + rise.z))}

    return 108, pose


def side_leg_swings(rig):
    """Side leg swings with the left leg (the page mirrors the other side): standing on the
    right leg, the hands on the hips, the hips over the standing foot. The straight left leg
    swings out to the side as high as it goes with the trunk all but upright, falls back,
    passes in front of the standing leg and swings out again, loose, like a pendulum; the
    trunk leans a little away from the leg as it goes up."""
    leg = rig.thigh_len + rig.shin_len
    out, across = 44.0, 12.0         # degrees: out to the side; past the standing leg, in front of it
    front = 13.0                     # the leg this far forward where it passes the standing one, degrees
    over = 0.080 * leg               # the hips this far towards the standing foot
    lean = 7.0                       # the trunk away from the leg at the top of the swing, degrees
    foot = rig.ankle(-1.0)

    def pose(t):
        q = 0.5 - 0.5 * math.cos(2.0 * math.pi * t)          # 0 in front of the standing leg, 1 out to the side
        side = lerp(-across, out, q)
        rot = {"hips": W(ry(-0.5 * lean * q)), "spine": L(ry(-0.3 * lean * q)), "chest": L(ry(-0.2 * lean * q)),
               "neck": L(ry(0.5 * lean * q)), "head": L(ry(0.5 * lean * q)),
               "thigh_l": W(ry(-side) @ rx(-lerp(front, 3.0, q))), "shin_l": L(rx(6.0)),
               # the foot hangs loose and all but level: pointed, its toes would brush the floor
               "foot_l": L(rx(2.0)), "foot_r": W(Matrix.Identity(3))}
        # as high as leaves the standing leg just short of straight
        _, delta = rig.solve({"rot": rot, "root_loc": Vector((-over, 0.0, 0.0))})
        hip = delta["hips"] @ rig.head["thigh_r"]
        z = foot.z + math.sqrt((0.992 * leg) ** 2 - (hip.x - foot.x) ** 2 - (hip.y - foot.y) ** 2) - hip.z
        legs = {"r": (foot, Vector((-0.1, -1.0, 0.0)))}
        return hands_on_hips(rig, {"rot": rot, "legs": legs, "root_loc": Vector((-over, 0.0, z))})

    return 42, pose


def high_jumper(rig):
    """High jumper: from a half squat with the trunk leaning forward and the straight arms
    back - a small hop as the arms swing forward, a small hop as they swing back, a high jump
    as they swing up overhead, a landing on bent knees, and one more small hop as the arms go
    back again.

    Every hop is one wave, as in the hops in place: the heels, the knees and the hips are at
    their lowest together and at their highest together, and the feet leave the floor as the
    square of it. The waves meet where each of them is at rest, so a small hop goes over into
    the high jump without a jolt."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    arm_out = fig["arm_angle"]
    wide = 0.04 * leg                       # each foot this far outside its hip
    counts = (14, 14, 26, 16)               # frames: two small hops, the high jump, a small hop out of its landing
    clear = (0.05, 0.05, 0.22, 0.05)        # the balls of the feet above the floor at the top of each
    # with the feet down, before each hop and after the last: how far the legs are short of
    # straight and how far the trunk leans; the jump starts deeper and lands deeper than a hop
    crouch = (0.07 * leg, 0.06 * leg, 0.13 * leg, 0.10 * leg, 0.07 * leg)
    lean = (26.0, 20.0, 32.0, 24.0, 26.0)
    straight, upright = 0.012, 4.0          # ... and both at the top of every hop
    heel_low, heel_high = 5.0, 40.0
    back, forward, overhead = 38.0, -62.0, -172.0       # the arms from straight down, degrees
    total = float(sum(counts))
    edges = [sum(counts[:i]) / total for i in range(5)]
    # the arms: back at the start, forward as the first hop lands, back as the second lands,
    # overhead at the top of the jump, and back again by the end of the last hop
    swing = [(edges[0], back), (edges[1], forward), (edges[2], back),
             (0.5 * (edges[2] + edges[3]), overhead), (edges[4], back)]

    def tiptoe(degrees):
        """The ankle of a foot on its ball with the heel up by so many degrees, from where it stands flat."""
        return on_ball(rig, 1.0, degrees) - rig.ankle(1.0)

    over = 0.5 * (tiptoe(heel_low) + tiptoe(heel_high)).y      # the hips stay over the balls of the feet

    def arms_at(t):
        for (t0, a0), (t1, a1) in zip(swing, swing[1:]):
            if t <= t1:
                return lerp(a0, a1, ease((t - t0) / (t1 - t0)))
        return back

    def pose(t):
        i = max(k for k in range(4) if t >= edges[k] - 1e-9)
        u = max(0.0, min(1.0, (t - edges[i]) / (edges[i + 1] - edges[i])))
        w = 0.5 - 0.5 * math.cos(2.0 * math.pi * u)      # 0 with the feet down, 1 at the top
        e = ease(u)
        deep = lerp(lerp(crouch[i], crouch[i + 1], e), straight, w)
        bend = lerp(lerp(lean[i], lean[i + 1], e), upright, w)
        point = lerp(heel_low, heel_high, w)
        up = clear[i] * w * w
        rise = tiptoe(point).z + up        # the ankles above where they stand flat
        swung = arms_at(t)
        high = max(0.0, -swung)
        rot = {"hips": W(rx(0.50 * bend)), "spine": L(rx(0.25 * bend)), "chest": L(rx(0.25 * bend)),
               "neck": L(rx(-0.20 * bend)), "head": L(rx(-0.25 * bend))}
        legs = {}
        for side, sx in SIDES:
            legs[side] = (on_ball(rig, sx, point) + Vector((sx * wide, 0.0, up)), Vector((sx * 0.12, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(point))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - 0.6 * w * w)
            rot[f"shoulder_{side}"] = L(ry(-sx * 22.0 * sstep(70.0, 170.0, high)))
            rot[f"upper_arm_{side}"] = W(rx(swung) @ ry(sx * (arm_out - 7.0 + 4.0 * sstep(60.0, 170.0, high))))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -10.0))
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, over + 0.45 * deep, rise - deep))}

    return int(total), pose


def squat_toe_touch(rig):
    """Squat and toe touch: the squat with the arms reaching forward, and up; then, the legs
    straight, the trunk folds forward from the hips and hangs until the fingers touch the floor
    in front of the toes; and up again. The squat stops where the app's squat does, at about a
    right angle in the knees: the later edition of the source asks for no deeper."""
    fig = rig.fig
    leg = fig["hip_z"]
    stance, toes_out = 0.173 * leg, 12.0
    arm_out = fig["arm_angle"]
    back = 0.15 * leg                 # how far the hips go back in the fold
    above = 0.02                      # the fingertips this far above the floor at the bottom of it
    feet = {side: rig.ankle(sx, x=stance) for side, sx in SIDES}

    def trunk(d, f, fold):
        lean = 44.0 * d
        return {"hips": W(rx(0.36 * lean + 0.60 * fold * f)),
                "spine": L(rx(0.32 * lean + 0.21 * fold * f)),
                "chest": L(rx(0.32 * lean + 0.19 * fold * f)),
                "neck": L(rx(-0.26 * lean + 0.04 * fold * f)),
                "head": L(rx(-0.30 * lean + 0.03 * fold * f))}

    def folded(f, fold):
        rot = trunk(0.0, f, fold)
        y = back * f
        return {"rot": rot, "root_loc": Vector((0.0, y, hips_height(rig, rot, 0.0, y, feet)))}

    def gap(fold):
        """The shoulder joints above where they have to be for the hanging fingers to reach the floor."""
        _, delta = rig.solve(folded(1.0, fold))
        shoulder = delta["shoulder_l"] @ rig.head["upper_arm_l"]
        return shoulder.z - (0.99 * rig.arm_len + fig["hand"] + above)

    fold = bisect(gap, 60.0, 150.0)
    base = hips_height(rig, trunk(0.0, 0.0, fold), 0.0, 0.0, feet)

    def pose(t):
        d = there_and_back(t, 0.02, 0.19, 0.23, 0.42)
        f = there_and_back(t, 0.50, 0.72, 0.79, 0.98)
        rot = trunk(d, f, fold)
        legs = {}
        for side, sx in SIDES:
            hang = ry(sx * (arm_out - 7.0))
            reach = rx(-84.0) @ ry(sx * (arm_out + 3.0))
            down = rx(-5.0) @ ry(sx * (arm_out - 2.0))       # hanging from the shoulders of the folded trunk
            rot[f"upper_arm_{side}"] = W(slerp(slerp(hang, reach, d), down, f))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -(14.0 - 8.0 * d - 10.0 * f)))
            rot[f"foot_{side}"] = W(rz(sx * toes_out))
            hint = Vector((math.sin(math.radians(toes_out + 6.0)) * sx, -1.0, 0.0))
            legs[side] = (feet[side], hint)
        if d > 0.0:
            where = Vector((0.0, 0.263 * leg * d, base - 0.473 * leg * d))
        else:
            y = back * f
            where = Vector((0.0, y, hips_height(rig, rot, 0.0, y, feet)))
        return {"rot": rot, "legs": legs, "root_loc": where}

    return 150, pose


def standing_knee_hug(rig):
    """Standing knee hug: one knee comes up in front as high as it goes, both hands take the
    shin just under it and draw the leg to the body; a moment there; the hands let go, the foot
    goes back to the floor, and the other knee comes up. The back stays long, the standing leg
    all but straight, and the hips go a little over the standing foot."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    soft, sway = 0.012, 0.045         # the knees a little bent; the hips go over the standing foot by this much
    tuck = 8.0                        # the shin hangs this far back from upright under the knee, degrees
    under, beside, front = 0.10, 0.050, 0.040     # where on the shin the hands lie: below the knee joint, to each side, in front
    bent = 0.82                       # of the arm's length, from the shoulder to the wrist: the elbows are bent
    closer = 6.0                      # the hands draw the thigh this much closer, degrees

    def trunk(q, pull):
        return {"hips": W(rx(-2.0 * q)), "spine": L(rx(4.0 * q + 2.0 * pull)),
                "chest": L(rx(6.0 * q + 3.0 * pull)), "neck": L(rx(-4.0 * q)), "head": L(rx(-4.0 * q))}

    def top(knee, flex, pull):
        """The figure with the thigh of `knee` `flex` degrees forward of hanging, without its
        arms: every bone's place, and the joints of that knee and that ankle."""
        way = 1.0 if knee == "l" else -1.0
        rot = trunk(1.0, pull)
        rot[f"thigh_{knee}"] = W(rx(-flex))
        rot[f"shin_{knee}"] = L(rx(flex + tuck))
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(rz(-sx * 12.0))      # the shoulders come forward to reach
        _, at = rig.solve({"rot": rot, "root_loc": Vector((-way * sway, 0.0, -soft))})
        return at, at[f"thigh_{knee}"] @ rig.head[f"shin_{knee}"], at[f"shin_{knee}"] @ rig.head[f"foot_{knee}"]

    def grip(knee, flex, pull, side, sx):
        """The shoulder joint of one arm, and where its wrist goes for the hand to lie on the shin."""
        at, kneecap, ankle = top(knee, flex, pull)
        point = kneecap + (ankle - kneecap).normalized() * under + Vector((sx * beside, -front, 0.0))
        shoulder = at[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
        return shoulder, point - (point - shoulder).normalized() * 0.5 * fig["hand"]

    def short(flex):
        """How far the arm that has further to go is from holding the shin with its elbow bent."""
        gaps = []
        for side, sx in SIDES:
            shoulder, wrist = grip("l", flex, 0.0, side, sx)
            gaps.append((wrist - shoulder).length)
        return max(gaps) - bent * rig.arm_len

    # the knee comes up as far as it takes for both hands to hold it with the elbows bent
    deep = bisect(short, 70.0, 135.0)

    loose = {}
    for side, sx in SIDES:
        loose[f"upper_arm_{side}"] = W(ry(sx * (arm_out - 7.0)))
        loose[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -14.0))
    _, stand = rig.solve({"rot": loose, "root_loc": Vector((0.0, 0.0, -soft))})
    hang = {side: stand[f"forearm_{side}"] @ rig.head[f"hand_{side}"] for side, _ in SIDES}

    def pose(t):
        u, knee = (2.0 * t, "l") if t < 0.5 else (2.0 * t - 1.0, "r")
        way = 1.0 if knee == "l" else -1.0
        other = "r" if knee == "l" else "l"
        q = there_and_back(u, 0.04, 0.34, 0.68, 0.96)
        # the hands set off after the knee and get to it just after it has come up; on the way
        # back they let go first
        hold = there_and_back(u, 0.10, 0.38, 0.64, 0.90)
        pull = there_and_back(u, 0.40, 0.47, 0.57, 0.64)
        flex = deep + closer * pull
        _, _, ankle = top(knee, flex, pull)
        rot = trunk(q, pull)
        legs = {knee: (rig.ankle(way).lerp(ankle, q), Vector((0.0, -1.0, 0.3))),
                other: (rig.ankle(-way), Vector((-way * 0.1, -1.0, 0.0)))}
        rot[f"foot_{knee}"] = W(rx(24.0 * q * q))
        rot[f"foot_{other}"] = W(Matrix.Identity(3))
        arms = {}
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(rz(-sx * 12.0 * hold))
            _, held = grip(knee, flex, pull, side, sx)
            start = hang[side] + Vector((-way * sway * q, 0.0, 0.0))
            # a little round the straight way there: the hand clears the thigh it passes
            wrist = start.lerp(held, hold) + Vector((sx * 0.04, -0.04, 0.0)) * math.sin(math.pi * hold)
            arms[side] = (wrist, Vector((sx * 0.25, 1.0, 0.0)).lerp(Vector((sx, 0.35, -0.5)), hold))
        return {"rot": rot, "legs": legs, "arms": arms, "root_loc": Vector((-way * sway * q, 0.0, -soft))}

    return 120, pose      # slowly: on one leg, and with a moment at the top


# -- on the back -------------------------------------------------------------------------------

def lying(rig):
    """What lying on the back takes: the two rest points that touch the floor (between the
    shoulder blades, under the seat) and the tilt of the trunk that puts both of them on it."""
    fig = rig.fig
    blades = Vector((0.0, fig["lie"]["back"], fig["shoulder"][2] - 0.08))
    seat = Vector((0.0, fig["lie"]["seat"], fig["hip_z"]))
    tilt = math.degrees(math.atan2(seat.y - blades.y, blades.z - seat.z))
    return blades, seat, tilt


def glute_bridge(rig):
    """Glute bridge: on the back with the knees bent; the hips rise until knees, hips and
    shoulders are in one line, and come back down."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    arm_out = fig["arm_angle"]
    blades, _, tilt = lying(rig)
    lift = 26.0
    # the body turns about the top of the shoulders: about the shoulder blades, the neck would sink
    # into the floor as the hips rise
    rests = Vector((0.0, blades.y, fig["spine"]["neck"][1] - 0.02))
    floor_at = Vector((0.0, -0.40, 0.0))               # where that point lies
    hips_y = floor_at.y + rests.z - fig["hip_z"]       # the hip joints, lying flat
    feet_y = hips_y + 0.52 * leg

    def pose(t):
        up = there_and_back(t, 0.04, 0.36, 0.56, 0.88)
        angle = tilt + lift * up
        rot = {"hips": W(rx(angle) @ SUPINE), "neck": W(rx(0.5 * angle) @ SUPINE), "head": W(SUPINE)}
        legs = {}
        for side, sx in SIDES:
            # the figure lies turned round: its left is on the world's -X side
            rot[f"upper_arm_{side}"] = W(rx(-5.0) @ SUPINE @ ry(sx * (arm_out - 13.0)))
            rot[f"foot_{side}"] = W(rz(180.0))
            legs[side] = (Vector((-sx * 1.2 * fig["hip_x"], feet_y, fig["ankle_z"])), Vector((-sx * 0.12, 0.0, 1.0)))
        return {"rot": rot, "legs": legs, "plant": ("chest", rests, floor_at)}

    return 90, pose


def single_leg_glute_bridge(rig):
    """Glute bridge on one leg, the left one (the page mirrors the other side): on the back,
    the left knee bent and its foot on the floor, the right leg held out straight along the
    left thigh. The hips rise until knee, hips and shoulders are in one line, and come back
    down; the straight leg goes with them."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    arm_out = fig["arm_angle"]
    blades, _, tilt = lying(rig)
    lift = 26.0
    # as the glute bridge: the body turns about the top of the shoulders
    rests = Vector((0.0, blades.y, fig["spine"]["neck"][1] - 0.02))
    floor_at = Vector((0.0, -0.40, 0.0))
    hips_y = floor_at.y + rests.z - fig["hip_z"]
    feet_y = hips_y + 0.52 * leg

    def body(up, held):
        angle = tilt + lift * up
        rot = {"hips": W(rx(angle) @ SUPINE), "neck": W(rx(0.5 * angle) @ SUPINE), "head": W(SUPINE),
               "foot_l": W(rz(180.0)),
               "thigh_r": W(rx(held) @ SUPINE @ ry(-2.0)), "shin_r": L(rx(3.0)), "foot_r": L(rx(10.0))}
        for side, sx in SIDES:
            rot[f"upper_arm_{side}"] = W(rx(-5.0) @ SUPINE @ ry(sx * (arm_out - 13.0)))
        # the figure lies turned round: its left is on the world's -X side
        legs = {"l": (Vector((-1.1 * fig["hip_x"], feet_y, fig["ankle_z"])), Vector((-0.12, 0.0, 1.0)))}
        return {"rot": rot, "legs": legs, "plant": ("chest", rests, floor_at)}

    def pose(t):
        up = there_and_back(t, 0.04, 0.36, 0.56, 0.88)
        # the straight leg lies along the thigh of the leg that stands
        _, delta = rig.solve(body(up, 0.0))
        hip, knee = delta["hips"] @ rig.head["thigh_l"], delta["thigh_l"] @ rig.head["shin_l"]
        return body(up, math.degrees(math.atan2(knee.z - hip.z, knee.y - hip.y)))

    return 90, pose


def crunches(rig):
    """Crunches: on the back with the knees bent; the shoulder blades peel off the floor while
    the hands slide up the thighs towards the knees."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    arm_out = fig["arm_angle"]
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, 0.14, 0.0))
    feet_y = seat_at.y + 0.60 * leg

    def pose(t):
        curl = there_and_back(t, 0.04, 0.40, 0.50, 0.92)
        rot = {
            "hips": W(rx(tilt - 3.0 * curl) @ SUPINE),
            "spine": L(rx(7.0 * curl)),
            "chest": L(rx(21.0 * curl)),
            "neck": L(rx(12.0 * curl)),
            "head": L(rx(6.0 * curl)),
        }
        legs = {}
        for side, sx in SIDES:
            rot[f"upper_arm_{side}"] = W(rx(19.0 + 6.0 * curl) @ SUPINE @ ry(sx * (arm_out + 6.0)))
            rot[f"foot_{side}"] = W(rz(180.0))
            legs[side] = (Vector((-sx * 1.2 * fig["hip_x"], feet_y, fig["ankle_z"])), Vector((-sx * 0.12, 0.0, 1.0)))
        return {"rot": rot, "legs": legs, "plant": ("hips", seat, seat_at)}

    return 66, pose


def sit_up(rig):
    """Sit-up: on the back with the knees bent and the feet on the floor, the hands behind the
    head. The shoulders peel off the floor first and the whole trunk follows them up to
    sitting, the elbows towards the knees; then it rolls back down, the lower back first,
    until the shoulder blades lie on the floor again. The feet and the seat stay where they are."""
    fig = rig.fig
    tall = fig["height"]
    leg = rig.thigh_len + rig.shin_len
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, 0.16, 0.0))
    feet_y = seat_at.y + 0.60 * leg
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    rise = 66.0            # degrees the pelvis turns up from lying
    sitting = 0.072        # the hip joints above the floor once the trunk is up
    lain = rig.at({"rot": {"hips": W(rx(tilt) @ SUPINE)}, "plant": ("hips", seat, seat_at)}, "hips", centre)

    def pose(t):
        up = there_and_back(t, 0.04, 0.44, 0.52, 0.94)
        curl = ease(up / 0.40)                 # the shoulders lead ...
        turn = ease((up - 0.10) / 0.90)        # ... and the pelvis follows
        rot = {
            "hips": W(rx(tilt - rise * turn) @ SUPINE),
            "spine": L(rx(11.0 * curl)),
            "chest": L(rx(18.0 * curl)),
            "neck": L(rx(12.0 - 6.0 * turn)),      # lying, the head rests in the hands, not on the floor
            "head": L(rx(6.0 - 3.0 * turn)),
        }
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(180.0))
            legs[side] = (Vector((-sx * 1.2 * fig["hip_x"], feet_y, fig["ankle_z"])), Vector((-sx * 0.12, 0.0, 1.0)))
        # sitting, the body rests on less of the seat than lying: the hip joints come down a little
        made = {"rot": rot, "legs": legs,
                "plant": ("hips", centre, lain + Vector((0.0, 0.0, (sitting - lain.z) * turn)))}
        # the hands lie on the back of the head and go where it goes
        _, delta = rig.solve(made)
        head = delta["head"].to_3x3()
        made["arms"] = {}
        for side, sx in SIDES:
            wrist = Vector((sx * (0.045 * tall + 0.045), 0.045, 0.920 * tall - 0.01))
            made["arms"][side] = (delta["head"] @ wrist, head @ Vector((sx, -0.35, 0.15)))
            rot[f"hand_{side}"] = W(head @ hand_flat(fig, sx, (-sx, 0.15, 0.25), FORWARD))
        return made

    return 90, pose


def palms_beside(rig, flat, out):
    """For a figure lying on its back in the solved pose `flat`: where the wrists go for the
    arms to lie along the body with the palms on the floor, `out` metres outside the shoulders,
    as {side: (wrist, elbow hint)}."""
    wrists = {}
    for side, _ in SIDES:
        shoulder = flat[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
        way = math.copysign(1.0, shoulder.x)
        along = math.sqrt((0.97 * rig.arm_len) ** 2 - out ** 2 - (shoulder.z - PALM) ** 2)
        wrists[side] = (Vector((shoulder.x + way * out, shoulder.y + along, PALM)), Vector((way * 0.07, 0.0, 0.03)))
    return wrists


def leg_raises(rig):
    """Leg raises: on the back with the arms along the body, palms on the floor. The straight
    legs rise together until they stand upright, come down slowly and stop just above the
    floor; the back and the head stay where they lie."""
    fig = rig.fig
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, -0.12, 0.0))
    upright = 88.0       # the legs at the top, degrees above the floor
    hover = 0.13         # the ankle joints above the floor at the bottom: the heels do not touch
    together = 3.5       # each leg this far inwards, so the feet meet

    def body(angle):
        rot = {"hips": W(rx(tilt) @ SUPINE), "neck": W(rx(0.5 * tilt) @ SUPINE), "head": W(SUPINE)}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = W(rx(angle) @ SUPINE @ ry(sx * together))
            rot[f"shin_{side}"] = L(rx(3.0))       # a knee that is straight, not locked
            rot[f"foot_{side}"] = L(rx(14.0))      # the toes point a little
        return {"rot": rot, "plant": ("hips", seat, seat_at)}

    low = bisect(lambda a: rig.at(body(a), "shin_l", rig.head["foot_l"]).z - hover, -15.0, 45.0)

    # the arms lie beside the hips, a little out from the shoulders, the palms flat on the floor
    _, flat = rig.solve(body(low))
    wrists = palms_beside(rig, flat, 0.07)

    def pose(t):
        up = there_and_back(t, 0.03, 0.37, 0.42, 0.95)      # down takes half as long again as up
        made = body(lerp(low, upright, up))
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = wrists[side]
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, BACK, DOWN))
        return made

    return 114, pose


def reverse_crunch(rig):
    """Reverse crunch: on the back, the knees bent square over the hips, the arms along the
    body with the palms on the floor. The knees come towards the chest and the seat peels off
    the floor as the lower back rounds; then the pelvis goes back down. The upper back, the
    head and the hands stay where they lie."""
    fig = rig.fig
    blades, _, tilt = lying(rig)
    blades_at = Vector((0.0, -0.18, 0.0))
    curl = 28.0                    # degrees the pelvis turns up off the floor
    over, drawn = 90.0, 126.0      # the thighs above the floor: over the hips, and drawn in
    flat = rx(tilt) @ SUPINE       # the chest stays down: the bend is all below it

    def body(c):
        rot = {"hips": W(rx(tilt + curl * c) @ SUPINE), "spine": B(flat, 0.5), "chest": W(flat),
               "neck": W(rx(0.5 * tilt) @ SUPINE), "head": W(SUPINE)}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = W(rx(lerp(over, drawn, c)) @ SUPINE @ ry(sx * 3.0))
            rot[f"shin_{side}"] = L(rx(90.0 + 8.0 * c))
            rot[f"foot_{side}"] = L(rx(14.0))
        return {"rot": rot, "plant": ("chest", blades, blades_at)}

    _, lain = rig.solve(body(0.0))
    wrists = palms_beside(rig, lain, 0.07)

    def pose(t):
        made = body(there_and_back(t, 0.04, 0.40, 0.50, 0.92))
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = wrists[side]
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, BACK, DOWN))
        return made

    return 72, pose


def flutter_kicks(rig):
    """Flutter kicks: on the back, the hands by the seat with the palms on the floor, both
    legs straight and off the floor. The legs go up and down past each other in short strokes
    and neither comes to rest on the floor; the back and the head stay where they lie."""
    fig = rig.fig
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, -0.12, 0.0))
    hover, stroke = 0.12, 22.0     # the ankle joint above the floor at its lowest; degrees from the lowest to the highest

    def body(angles):
        rot = {"hips": W(rx(tilt) @ SUPINE), "neck": W(rx(0.5 * tilt) @ SUPINE), "head": W(SUPINE)}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = W(rx(angles[side]) @ SUPINE @ ry(sx * 2.0))
            rot[f"shin_{side}"] = L(rx(3.0))       # a knee that is straight, not locked
            rot[f"foot_{side}"] = L(rx(28.0))      # the toes point
        return {"rot": rot, "plant": ("hips", seat, seat_at)}

    low = bisect(lambda a: rig.at(body({"l": a, "r": a}), "shin_l", rig.head["foot_l"]).z - hover, -15.0, 45.0)
    _, lain = rig.solve(body({"l": low, "r": low}))
    wrists = palms_beside(rig, lain, 0.0)      # by the seat: closer in than for the leg raises

    def pose(t):
        beat = 0.5 * stroke * math.sin(2.0 * math.pi * t)
        made = body({"l": low + 0.5 * stroke + beat, "r": low + 0.5 * stroke - beat})
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = wrists[side]
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, BACK, DOWN))
        return made

    return 30, pose


def leg_wipers(rig):
    """Windshield wipers: on the back, the arms out to the sides with the palms on the floor,
    the straight legs together and upright. Both legs go down to one side until they are just
    above the floor, come back up and go down to the other side. The pelvis rolls with them and
    the lower back takes the twist: the shoulder blades, the arms and the head stay where they
    lie.

    A pelvis that rolls onto its side stands higher than one that lies flat, as anything wider
    than it is deep does. The seat comes off the floor by that much; without it the hip
    underneath would go into the floor."""
    fig = rig.fig
    blades, _, tilt = lying(rig)
    blades_at = Vector((0.0, -0.20, 0.0))
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    upright = 88.0                    # the legs at the top, degrees above the floor
    hover = 0.14                      # the ankle joint of the leg underneath above the floor, at the side
    share = 0.62                      # of the legs' way to the side, how much the pelvis rolls: the hips do the rest
    together = 3.5                    # each leg this far inwards, so the feet meet
    wide = fig["hip_x"] + 0.075       # half the width of the pelvis, with what covers it
    flat = rx(tilt) @ SUPINE          # the chest stays down: the twist is all below it

    def body(angle, curl):
        """The legs `angle` degrees off upright to one side, the pelvis turned up off the floor by `curl`."""
        rot = {"hips": W(ry(share * angle) @ rx(tilt + curl) @ SUPINE), "spine": B(flat, 0.5), "chest": W(flat),
               "neck": W(rx(0.5 * tilt) @ SUPINE), "head": W(SUPINE)}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = W(ry(angle) @ rx(upright) @ SUPINE @ ry(sx * together))
            rot[f"shin_{side}"] = L(rx(3.0))       # a knee that is straight, not locked
            rot[f"foot_{side}"] = L(rx(14.0))      # the toes point a little
        return {"rot": rot, "plant": ("chest", blades, blades_at)}

    deep = rig.at(body(0.0, 0.0), "hips", centre).z      # the hip joints above the floor, lying flat

    def rolled(angle):
        turn = math.radians(share * angle)
        want = math.sqrt((wide * math.sin(turn)) ** 2 + (deep * math.cos(turn)) ** 2)
        curl = bisect(lambda c: rig.at(body(angle, c), "hips", centre).z - want, 0.0, 30.0, steps=18)
        return body(angle, curl)

    def underneath(angle):
        made = rolled(angle)
        return min(rig.at(made, f"shin_{side}", rig.head[f"foot_{side}"]).z for side, _ in SIDES)

    far = bisect(lambda a: underneath(a) - hover, 40.0, 100.0, steps=18)

    # the arms lie out to the sides, a little towards the feet, the palms flat on the floor
    _, lain = rig.solve(body(0.0, 0.0))
    wrists = {}
    for side, _ in SIDES:
        shoulder = lain[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
        way = math.copysign(1.0, shoulder.x)
        along = math.sqrt((0.97 * rig.arm_len) ** 2 - (shoulder.z - PALM) ** 2)
        spread = math.radians(12.0)
        wrists[side] = (Vector((shoulder.x + way * along * math.cos(spread), shoulder.y + along * math.sin(spread), PALM)),
                        Vector((0.0, 0.06, 0.03)), way)

    def pose(t):
        swing = math.sin(2.0 * math.pi * t)
        made = rolled(far * swing * (1.5 - 0.5 * swing * swing))      # lingering at both sides
        made["arms"] = {}
        for side, sx in SIDES:
            wrist, hint, way = wrists[side]
            made["arms"][side] = (wrist, hint)
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, (way, 0.0, 0.0), DOWN))
        return made

    return 120, pose


def v_up(rig):
    """V-up: on the back with the legs straight and the palms on the floor beside the hips. The
    trunk and the straight legs come up together until the body is folded in a V and rests on
    the seat alone; then both go down again, slowly, and the legs stop just above the floor.
    The hands stay on the floor all the way and help to keep the balance."""
    fig = rig.fig
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, 0.0, 0.0))
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    rise = 38.0            # degrees the pelvis turns up from lying
    legs_up = 46.0         # the legs at the top, degrees above the floor
    hover = 0.12           # the ankle joints above the floor, lying: the heels do not touch
    sitting = 0.080        # the hip joints above the floor at the top
    together = 3.5         # each leg this far inwards, so the feet meet
    out = 0.09             # the wrists this far outside the shoulders
    lain = rig.at({"rot": {"hips": W(rx(tilt) @ SUPINE)}, "plant": ("hips", seat, seat_at)}, "hips", centre)

    def body(up, low):
        curl = ease(up / 0.5)                  # the shoulders lead a little ...
        nod = ease(up / 0.3)                   # ... and the head is off the floor before them
        rot = {
            "hips": W(rx(tilt - rise * up) @ SUPINE),
            "spine": L(rx(6.0 * curl)),
            "chest": L(rx(10.0 * curl)),
            "neck": L(rx(lerp(0.5 * tilt, 6.0, nod))),
            "head": L(rx(lerp(0.5 * tilt, 4.0, nod))),
        }
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = W(rx(lerp(low, legs_up, up)) @ SUPINE @ ry(sx * together))
            rot[f"shin_{side}"] = L(rx(3.0))       # a knee that is straight, not locked
            rot[f"foot_{side}"] = L(rx(14.0))      # the toes point a little
        # folded, the body rests on less of the seat than lying: the hip joints come down a little
        return {"rot": rot, "plant": ("hips", centre, lain + Vector((0.0, 0.0, (sitting - lain.z) * up)))}

    low = bisect(lambda a: rig.at(body(0.0, a), "shin_l", rig.head["foot_l"]).z - hover, -15.0, 45.0)

    # the palms lie beside the hips, as far towards the feet as the arms reach both lying and folded
    _, flat = rig.solve(body(0.0, low))
    _, folded = rig.solve(body(1.0, low))
    reach = 0.97 * rig.arm_len
    wrists = {}
    for side, _ in SIDES:
        joints = [made[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"] for made in (flat, folded)]
        way = math.copysign(1.0, joints[0].x)
        furthest = min(joint.y + math.sqrt(reach * reach - out * out - (joint.z - PALM) ** 2) for joint in joints)
        wrists[side] = (Vector((joints[0].x + way * out, furthest, PALM)), Vector((way * 0.07, 0.0, 0.03)))

    def pose(t):
        made = body(there_and_back(t, 0.05, 0.40, 0.50, 0.93), low)      # down takes a little longer than up
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = wrists[side]
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, BACK, DOWN))
        return made

    return 96, pose


def roll_up(rig):
    """Roll-up: on the back with the legs straight and together and the straight arms on the
    floor beyond the head. The arms come up and over, the head and the shoulders peel off the
    floor after them and the whole trunk rolls up to sitting and on, forward over the legs,
    until the hands reach the toes; then it rolls back down, the lower back first, and the arms
    go back beyond the head. The legs stay on the floor all the way."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, 0.10, 0.0))
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    sitting = 0.084                              # the hip joints above the floor once the trunk is up
    heel_up = 0.32 * abs(fig["toe_tip"][0])      # the ankle joints above the floor, the legs lying
    together = 0.6 * fig["hip_x"]                # each ankle this far from the middle
    spine_bend, chest_bend = 17.0, 20.0          # degrees, rolled up
    deepest = 42.0                               # the pelvis leans no further than this beyond upright, degrees
    reach = 0.985 * rig.arm_len
    rest_up = 0.045                              # the wrists above the floor, the arms lying beyond the head
    lain = rig.at({"rot": {"hips": W(rx(tilt) @ SUPINE)}, "plant": ("hips", seat, seat_at)}, "hips", centre)
    # the heels lie where the legs are all but straight
    feet_y = lain.y + math.sqrt((0.996 * leg) ** 2 - (lain.z - heel_up) ** 2 - (fig["hip_x"] - together) ** 2)

    def body(up, lean):
        """The figure without its arms; `lean` is how far the pelvis ends up beyond upright."""
        curl = ease(up / 0.40)                 # the shoulders lead ...
        turn = ease((up - 0.08) / 0.92)        # ... and the pelvis follows
        nod = ease(up / 0.25)                  # the head is off the floor before them
        rot = {
            "hips": W(rx(tilt - (90.0 + tilt + lean) * turn) @ SUPINE),
            "spine": L(rx(spine_bend * curl)),
            "chest": L(rx(chest_bend * curl)),
            "neck": L(rx(lerp(0.5 * tilt, 9.0, nod))),
            "head": L(rx(lerp(0.5 * tilt, 6.0, nod))),
        }
        legs = {}
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(ry(-sx * 20.0))     # the arms are overhead, as the chest sees it, all the way
            rot[f"foot_{side}"] = L(rx(8.0))
            # the figure lies turned round: its left is on the world's -X side
            legs[side] = (Vector((-sx * together, feet_y, heel_up)), Vector((-sx * 0.05, 0.0, 1.0)))
        # sitting, the body rests on less of the seat than lying: the hip joints come down a little
        return {"rot": rot, "legs": legs,
                "plant": ("hips", centre, lain + Vector((0.0, 0.0, (sitting - lain.z) * turn)))}

    def hold(lean, slide, side):
        """Rolled all the way up: the shoulder joint, and where the wrist goes for the fingers
        to lie over the toes (`slide` 0) or as far back from them towards the knee as `slide` says."""
        _, at = rig.solve(body(1.0, lean))
        shoulder = at[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
        toes = at[f"toe_{side}"] @ rig.bones[f"toe_{side}"][1] + Vector((0.0, -0.02, 0.04))
        knee = at[f"thigh_{side}"] @ rig.head[f"shin_{side}"] + Vector((0.0, 0.0, 0.09))
        goal = toes.lerp(knee, slide)
        return shoulder, goal - (goal - shoulder).normalized() * 0.6 * fig["hand"]

    def short(lean, slide):
        shoulder, wrist = hold(lean, slide, "l")
        return (wrist - shoulder).length - reach

    # the trunk folds as far as takes the hands to the toes; a figure whose arms are too short
    # for that folds as far as it may and holds the shins
    if short(0.0, 0.0) <= 0.0:
        lean, slide = 0.0, 0.0
    elif short(deepest, 0.0) <= 0.0:
        lean, slide = bisect(lambda a: short(a, 0.0), 0.0, deepest), 0.0
    else:
        lean, slide = deepest, bisect(lambda s: short(deepest, s), 0.0, 1.0)

    # the arms swing in the plane that cuts the body in two: from lying beyond the head (0),
    # over the top (90), to pointing at the feet (180) and a little further down
    _, flat = rig.solve(body(0.0, lean))
    ends = {}
    for side, _ in SIDES:
        start = flat[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
        shoulder, wrist = hold(lean, slide, side)
        to = wrist - shoulder
        ends[side] = (math.degrees(math.asin((rest_up - start.z) / reach)),
                      math.degrees(math.atan2(to.z, -to.y)) % 360.0,
                      math.copysign(0.02, start.x), to.x)

    def pose(t):
        up = there_and_back(t, 0.04, 0.46, 0.54, 0.96)
        over = ease(up / 0.70)                 # the arms lead the trunk
        made = body(up, lean)
        _, delta = rig.solve(made)
        side_axis = delta["chest"].to_3x3() @ Vector((1.0, 0.0, 0.0))
        made["arms"] = {}
        for side, _ in SIDES:
            first, last, beside, inward = ends[side]
            angle = math.radians(lerp(first, last, over))
            across = lerp(beside, inward, over)
            flat_reach = math.sqrt(reach * reach - across * across)
            along = Vector((across, -math.cos(angle) * flat_reach, math.sin(angle) * flat_reach))
            shoulder = delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
            made["arms"][side] = (shoulder + along, about(side_axis, 90.0) @ along)
        return made

    return 120, pose


def rower_sit_up(rig):
    """Rower: on the back with the legs straight and together and the straight arms on the floor
    beyond the head. The arms swing up and over and the trunk comes up to sitting while the
    knees bend and come to the chest, the feet sliding in until they stand on the floor near
    the seat; the arms end level, reaching forward past the knees, as at the start of a stroke
    in a boat. Then the trunk rolls back down, the legs slide out straight and the arms go back
    beyond the head."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, 0.10, 0.0))
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    sitting = 0.084                              # the hip joints above the floor once the trunk is up
    heel_up = 0.32 * abs(fig["toe_tip"][0])      # the ankle joints above the floor, the legs lying
    together = 0.6 * fig["hip_x"]                # each ankle this far from the middle
    drawn = 0.38 * leg                           # from the hip joints to the ankles, the feet drawn in
    back = 6.0                                   # the pelvis stops this far short of upright, degrees
    reach = 0.985 * rig.arm_len
    rest_up = 0.045                              # the wrists above the floor, the arms lying beyond the head
    level = 182.0                                # where the arms end: pointing at the feet, all but level
    lain = rig.at({"rot": {"hips": W(rx(tilt) @ SUPINE)}, "plant": ("hips", seat, seat_at)}, "hips", centre)
    # the heels lie where the legs are all but straight
    feet_y = lain.y + math.sqrt((0.996 * leg) ** 2 - (lain.z - heel_up) ** 2 - (fig["hip_x"] - together) ** 2)

    def body(up):
        """The figure without its arms."""
        curl = ease(up / 0.40)                 # the shoulders lead ...
        turn = ease((up - 0.08) / 0.92)        # ... the pelvis follows, and the knees come with it
        nod = ease(up / 0.25)                  # the head is off the floor before them
        tall = ease((up - 0.55) / 0.45)        # sitting, the back comes straight again
        flat = ease((turn - 0.10) / 0.50)      # the soles lie on the floor once the shins stand steep enough for it
        over = ease(up / 0.75)                 # the arms lead the trunk
        rot = {
            "hips": W(rx(tilt - (90.0 + tilt - back) * turn) @ SUPINE),
            "spine": L(rx(13.0 * curl - 8.0 * tall)),
            "chest": L(rx(18.0 * curl - 11.0 * tall)),
            "neck": L(rx(lerp(0.5 * tilt, 9.0, nod) - 5.0 * tall)),
            "head": L(rx(lerp(0.5 * tilt, 6.0, nod) - 4.0 * tall)),
        }
        legs = {}
        for side, sx in SIDES:
            # overhead, as the chest sees it, while the arms lie beyond the head; in front of it at the end
            rot[f"shoulder_{side}"] = L(ry(-sx * 20.0 * (1.0 - 0.8 * over)))
            rot[f"foot_{side}"] = B(rz(180.0), flat)
            # the figure lies turned round: its left is on the world's -X side
            ankle = Vector((-sx * together, lerp(feet_y, lain.y + drawn, turn), lerp(heel_up, fig["ankle_z"], flat)))
            legs[side] = (ankle, Vector((-sx * 0.05, 0.0, 1.0)))
        # sitting, the body rests on less of the seat than lying: the hip joints come down a little
        return {"rot": rot, "legs": legs,
                "plant": ("hips", centre, lain + Vector((0.0, 0.0, (sitting - lain.z) * turn)))}

    # the arms swing in the plane that cuts the body in two: from lying beyond the head (0),
    # over the top (90), to pointing at the feet (180)
    _, flat = rig.solve(body(0.0))
    starts = {}
    for side, _ in SIDES:
        start = flat[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
        starts[side] = (math.degrees(math.asin((rest_up - start.z) / reach)), math.copysign(0.02, start.x))

    def pose(t):
        up = there_and_back(t, 0.04, 0.44, 0.52, 0.96)
        over = ease(up / 0.75)
        made = body(up)
        _, delta = rig.solve(made)
        side_axis = delta["chest"].to_3x3() @ Vector((1.0, 0.0, 0.0))
        made["arms"] = {}
        for side, _ in SIDES:
            first, across = starts[side]
            angle = math.radians(lerp(first, level, over))
            flat_reach = math.sqrt(reach * reach - across * across)
            along = Vector((across, -math.cos(angle) * flat_reach, math.sin(angle) * flat_reach))
            shoulder = delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
            made["arms"][side] = (shoulder + along, about(side_axis, 90.0) @ along)
        return made

    return 108, pose


def lying_hamstring_stretch(rig):
    """Hamstring stretch on the back, the left leg (the page mirrors the other side): the right
    knee bent with its foot on the floor, the arms along the body. The straight left leg comes
    up until it stands about upright; both hands take it behind the thigh, just short of the
    knee, and draw it a little closer; a long breath there; then the hands let go, and the leg
    and the arms go back down. The head and the shoulders stay on the floor: the arms of a
    trunk that lies flat do not reach the shin, so the hands hold the thigh."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, 0.14, 0.0))
    feet_y = seat_at.y + 0.60 * leg
    heel_up = 0.32 * abs(fig["toe_tip"][0])      # the ankle joint above the floor, the leg lying
    above = 0.09                                 # the hands hold the thigh this far short of the knee joint
    beside = 0.075                               # ... each this far to its side of the middle of the thigh
    closer = 7.0                                 # the hands draw the leg this much closer, degrees
    out = 0.09                                   # the wrists this far outside the shoulders, lying

    def body(angle, pull, hold):
        """The figure without its arms: the left leg `angle` degrees up from the floor."""
        rot = {"hips": W(rx(tilt - 2.0 * pull) @ SUPINE), "neck": L(rx(0.5 * tilt)), "head": L(rx(0.5 * tilt)),
               "thigh_l": W(rx(angle) @ SUPINE @ ry(2.0)), "shin_l": L(rx(5.0)), "foot_l": L(rx(-10.0 * hold)),
               "foot_r": W(rz(180.0))}
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(rz(-sx * 14.0 * hold))      # the shoulders come forward to reach
        # the figure lies turned round: its right is on the world's +X side
        legs = {"r": (Vector((1.2 * fig["hip_x"], feet_y, fig["ankle_z"])), Vector((0.12, 0.0, 1.0)))}
        return {"rot": rot, "legs": legs, "plant": ("hips", seat, seat_at)}

    low = bisect(lambda a: rig.at(body(a, 0.0, 0.0), "shin_l", rig.head["foot_l"]).z - heel_up, -15.0, 45.0)

    def grip(angle, pull, side, sx):
        """With the leg at `angle`: the shoulder joint, and where the wrist goes for the hand to
        lie on the side of the thigh, the fingers round the back of it."""
        _, at = rig.solve(body(angle, pull, 1.0))
        hip, knee = at["hips"] @ rig.head["thigh_l"], at["thigh_l"] @ rig.head["shin_l"]
        # the figure lies turned round: its left hand is on the world's -X side of the leg
        point = knee + (hip - knee).normalized() * above + Vector((-sx * beside, 0.0, 0.0))
        shoulder = at[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
        return shoulder, point - (point - shoulder).normalized() * 0.5 * fig["hand"]

    def short(angle):
        """How far the arm that has further to go is from reaching the leg at `angle`."""
        gaps = []
        for side, sx in SIDES:
            shoulder, wrist = grip(angle, 0.0, side, sx)
            gaps.append((wrist - shoulder).length)
        return max(gaps) - 0.975 * rig.arm_len

    # the leg comes up as far as it takes for both hands to get to it
    deep = bisect(short, 60.0, 120.0)

    _, flat = rig.solve(body(low, 0.0, 0.0))
    floor = palms_beside(rig, flat, out)

    def pose(t):
        rise = there_and_back(t, 0.04, 0.28, 0.75, 0.96)
        # the hands set off after the leg and get to it just after it has come up; on the way
        # back they let go first
        way = there_and_back(t, 0.08, 0.30, 0.73, 0.94)
        pull = there_and_back(t, 0.33, 0.45, 0.62, 0.71)
        made = body(lerp(low, deep, rise) + closer * pull, pull, way)
        made["arms"] = {}
        for side, sx in SIDES:
            _, held = grip(deep + closer * pull, pull, side, sx)
            lain, hint = floor[side]
            outward = math.copysign(1.0, lain.x)
            # a little over the straight way there: the hand clears the hip it passes
            wrist = lain.lerp(held, way) + Vector((0.0, -0.03, 0.05)) * math.sin(math.pi * way)
            made["arms"][side] = (wrist, hint.lerp(Vector((outward, 0.35, -0.35)), way))
            made["rot"][f"hand_{side}"] = B(hand_flat(fig, sx, BACK, DOWN), 1.0 - way)
        return made

    return 165, pose


def lying_twist(rig):
    """Lying twist, the left leg (the page mirrors the other side): on the back, the arms out to
    the sides with the palms on the floor. The left knee comes up over the hip, bent to a right
    angle, and goes across the body to the other side while the pelvis rolls after it; a long
    breath there, the knee low over the floor; and back the same way. The right leg lies
    straight and both shoulder blades stay down: the twist is all in the waist.

    The pelvis rolls as in the windshield wipers, and comes off the floor by as much as a
    pelvis on its side stands higher than one that lies flat."""
    fig = rig.fig
    blades, _, tilt = lying(rig)
    blades_at = Vector((0.0, -0.20, 0.0))
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    heel_up = 0.32 * abs(fig["toe_tip"][0])      # the ankle joint above the floor, the leg lying
    hover = 0.17                      # the joint of the knee above the floor on the far side
    share = 0.55                      # of the thigh's way across, how much the pelvis rolls: the hip does the rest
    wide = fig["hip_x"] + 0.075       # half the width of the pelvis, with what covers it
    flat = rx(tilt) @ SUPINE          # the chest stays down: the twist is all below it

    def body(up, angle, curl, right):
        """The left thigh `up` of the way from lying to upright and `angle` degrees across the
        body; the pelvis turned up off the floor by `curl`; the right leg `right` degrees
        above the floor."""
        rot = {"hips": W(ry(share * angle) @ rx(tilt + curl) @ SUPINE), "spine": B(flat, 0.5), "chest": W(flat),
               "neck": W(rx(0.5 * tilt) @ SUPINE), "head": W(SUPINE),
               "thigh_l": W(ry(angle) @ rx(lerp(low, 90.0, up)) @ SUPINE @ ry(2.0)),
               "shin_l": L(rx(3.0 + 87.0 * up)), "foot_l": L(rx(12.0)),
               # the right leg rolls a little with the pelvis and stays on the floor
               "thigh_r": W(ry(0.35 * angle) @ rx(right) @ SUPINE @ ry(-2.0)),
               "shin_r": L(rx(3.0)), "foot_r": L(rx(8.0))}
        return {"rot": rot, "plant": ("chest", blades, blades_at)}

    low = 0.0
    low = bisect(lambda a: rig.at(body(0.0, 0.0, 0.0, a), "shin_r", rig.head["foot_r"]).z - heel_up, -15.0, 45.0)
    deep = rig.at(body(0.0, 0.0, 0.0, low), "hips", centre).z      # the hip joints above the floor, lying flat

    def rolled(up, angle):
        turn = math.radians(share * angle)
        want = math.sqrt((wide * math.sin(turn)) ** 2 + (deep * math.cos(turn)) ** 2)
        curl = bisect(lambda c: rig.at(body(up, angle, c, low), "hips", centre).z - want, 0.0, 30.0, steps=18)
        right = bisect(lambda a: rig.at(body(up, angle, curl, a), "shin_r", rig.head["foot_r"]).z - heel_up,
                       -30.0, 45.0, steps=18)
        return body(up, angle, curl, right)

    def knee(angle):
        return rig.at(rolled(1.0, angle), "thigh_l", rig.head["shin_l"]).z

    far = bisect(lambda a: knee(a) - hover, 30.0, 110.0, steps=18)

    # the arms lie out to the sides, a little towards the feet, the palms flat on the floor
    _, lain = rig.solve(body(0.0, 0.0, 0.0, low))
    wrists = {}
    for side, _ in SIDES:
        shoulder = lain[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
        way = math.copysign(1.0, shoulder.x)
        along = math.sqrt((0.97 * rig.arm_len) ** 2 - (shoulder.z - PALM) ** 2)
        spread = math.radians(12.0)
        wrists[side] = (Vector((shoulder.x + way * along * math.cos(spread), shoulder.y + along * math.sin(spread), PALM)),
                        Vector((0.0, 0.06, 0.03)), way)

    def pose(t):
        up = there_and_back(t, 0.03, 0.22, 0.80, 0.97)
        over = there_and_back(t, 0.17, 0.42, 0.62, 0.85)
        made = rolled(up, far * over)
        made["arms"] = {}
        for side, sx in SIDES:
            wrist, hint, way = wrists[side]
            made["arms"][side] = (wrist, hint)
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, (way, 0.0, 0.0), DOWN))
        return made

    return 165, pose


def floor_dips(rig):
    """Dips from the floor: sitting with the hands behind the hips and the seat just off the
    floor; the elbows bend straight back, the body sinks, and the arms press it up again."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    recline_top, recline_low = 52.0, 58.0
    hips_low = fig["lie"]["seat"] + 0.03          # the hip joints with the seat just clear of the floor
    centre = Vector((0.0, 0.0, fig["hip_z"]))     # between the hip joints
    place_y = -0.05
    out = 0.03                                    # the hands this far outside the shoulders

    def body(recline, hips_z):
        rot = {"hips": W(rx(-recline)), "neck": L(rx(10.0)), "head": L(rx(10.0))}
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(Matrix.Identity(3))
            legs[side] = (Vector((sx * 1.1 * fig["hip_x"], place_y - 0.60 * leg, fig["ankle_z"])),
                          Vector((sx * 0.1, 0.0, 1.0)))
        return {"rot": rot, "legs": legs, "plant": ("hips", centre, (0.0, place_y, hips_z))}

    def shoulder(recline, hips_z):
        return rig.at(body(recline, hips_z), "shoulder_l", rig.head["upper_arm_l"])

    top_z = PALM + math.sqrt((0.975 * rig.arm_len) ** 2 - out ** 2)
    hips_top = bisect(lambda z: shoulder(recline_top, z).z - top_z, 0.0, 0.8)
    at_top = shoulder(recline_top, hips_top)
    wrists = {side: Vector((sx * (at_top.x + out), at_top.y, PALM)) for side, sx in SIDES}

    def pose(t):
        down = there_and_back(t, 0.03, 0.40, 0.46, 0.86)
        made = body(lerp(recline_top, recline_low, down), lerp(hips_top, hips_low, down))
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (wrists[side], Vector((0.0, 1.0, 0.25)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return made

    return 60, pose


def dead_bug(rig):
    """Dead bug: on the back, the arms straight up and the knees over the hips, bent square.
    One arm goes down past the head while the opposite leg stretches out to just above the
    floor; both come back, and then the other pair goes. The back stays on the floor."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, 0.05, 0.0))
    heel_over, hand_over = 0.12, 0.20      # the ankle joint and the wrist above the floor at the far end

    def body(thighs, knees, arms):
        """Each a pair of degrees by side: the thigh above the floor, the bend of the knee, the
        arm from along the body round to past the head."""
        rot = {"hips": W(rx(tilt) @ SUPINE), "neck": W(rx(0.5 * tilt) @ SUPINE), "head": W(SUPINE)}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = W(rx(thighs[side]) @ SUPINE @ ry(sx * 2.0))
            rot[f"shin_{side}"] = L(rx(knees[side]))
            rot[f"foot_{side}"] = L(rx(8.0))
            rot[f"upper_arm_{side}"] = W(SUPINE @ rx(-arms[side]) @ ry(sx * arm_out))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -6.0))
        return {"rot": rot, "plant": ("hips", seat, seat_at)}

    square = {"l": 90.0, "r": 90.0}
    low = bisect(lambda a: rig.at(body({"l": a, "r": 90.0}, {"l": 4.0, "r": 90.0}, square),
                                  "shin_l", rig.head["foot_l"]).z - heel_over, -10.0, 60.0)
    far = bisect(lambda a: rig.at(body(square, square, {"l": a, "r": 90.0}),
                                  "forearm_l", rig.head["hand_l"]).z - hand_over, 100.0, 185.0)

    def pose(t):
        # the right arm goes with the left leg in the first half, the left arm with the right leg in the second
        first = there_and_back(2.0 * t, 0.04, 0.40, 0.55, 0.96) if t < 0.5 else 0.0
        second = there_and_back(2.0 * t - 1.0, 0.04, 0.40, 0.55, 0.96) if t >= 0.5 else 0.0
        leg = {"l": first, "r": second}
        arm = {"l": second, "r": first}
        return body({s: lerp(90.0, low, leg[s]) for s in leg},
                    {s: lerp(90.0, 4.0, leg[s]) for s in leg},
                    {s: lerp(90.0, far, arm[s]) for s in arm})

    return 150, pose


def bicycle_crunches(rig):
    """Bicycle crunches: on the back, the hands behind the head with the elbows wide and the
    shoulder blades off the floor. The legs pedal: one knee comes in over the body while the
    other leg stretches out above the floor, and the trunk turns so that the opposite elbow
    goes towards the knee that comes in."""
    fig = rig.fig
    tall = fig["height"]
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, 0.05, 0.0))
    turn = 26.0                    # degrees the shoulders turn each way
    knee_in, bend_in = 102.0, 96.0 # the thigh above the floor and the bend of the knee, come in
    bend_out, heel_over = 8.0, 0.16
    lead = 0.07                    # of a round: the knee bends and opens ahead of the thigh, so the foot goes
                                   # round as on a pedal: out high, back in low

    def trunk(twist):
        return {"hips": W(rx(tilt - 3.0) @ SUPINE),
                "spine": L(rz(0.4 * twist) @ rx(8.0)), "chest": L(rz(0.6 * twist) @ rx(22.0)),
                "neck": L(rx(12.0)), "head": L(rx(6.0))}

    def leg(rot, side, sx, thigh, knee):
        rot[f"thigh_{side}"] = W(rx(thigh) @ SUPINE @ ry(sx * 2.0))
        rot[f"shin_{side}"] = L(rx(knee))
        rot[f"foot_{side}"] = L(rx(14.0))

    def lowest(thigh):
        rot = trunk(0.0)
        leg(rot, "l", 1.0, thigh, bend_out)
        return rig.at({"rot": rot, "plant": ("hips", seat, seat_at)}, "shin_l", rig.head["foot_l"]).z - heel_over

    knee_out = bisect(lowest, -10.0, 60.0)

    def pose(t):
        def come_in(u):
            return 0.5 - 0.5 * math.cos(2.0 * math.pi * u)

        rot = trunk(-turn * math.cos(2.0 * math.pi * t))     # towards the left when the left knee is in
        for side, sx in SIDES:
            u = t if side == "l" else t + 0.5
            leg(rot, side, sx, lerp(knee_out, knee_in, come_in(u)), lerp(bend_out, bend_in, come_in(u + lead)))
        made = {"rot": rot, "plant": ("hips", seat, seat_at)}
        # the hands lie on the back of the head and go where it goes
        _, delta = rig.solve(made)
        head = delta["head"].to_3x3()
        made["arms"] = {}
        for side, sx in SIDES:
            wrist = Vector((sx * (0.045 * tall + 0.045), 0.045, 0.920 * tall - 0.01))
            made["arms"][side] = (delta["head"] @ wrist, head @ Vector((sx, -0.35, 0.15)))
            rot[f"hand_{side}"] = W(head @ hand_flat(fig, sx, (-sx, 0.15, 0.25), FORWARD))
        return made

    return 72, pose


# -- face down ---------------------------------------------------------------------------------

def straight_body(rig, pitch, pike=0.0):
    """Face down in one line from heels to head, standing on the balls of the feet. With `pike`
    the line breaks at the hips by that many degrees and the hips stand higher."""
    rot = {"hips": W(rx(pitch)), "spine": L(rx(0.5 * pike)), "chest": L(rx(0.5 * pike)),
           "neck": L(rx(-12.0)), "head": L(rx(-10.0))}
    for side, _ in SIDES:
        rot[f"foot_{side}"] = L(rx(-22.0))
        rot[f"toe_{side}"] = W(Matrix.Identity(3))
    ball = rig.ball(1.0)
    return {"rot": rot, "plant": ("foot_l", ball, (ball.x, TOE_Y, ball.z))}


def press(rig, body, wide, behind, clearance):
    """The arms of a push-up, whatever the legs do. `body(pitch)` is the figure without arms,
    already standing on the floor. The hands lie `wide` outside the shoulders and `behind` them
    (towards the feet), measured where the shoulders are with the arms straight; at the bottom
    the chest stops `clearance` above the floor. Returns (pitch at the top, pitch at the bottom,
    {side: wrist}, a function that gives a body its arms)."""
    fig = rig.fig

    def shoulder(pitch):
        return rig.at(body(pitch), "shoulder_l", rig.head["upper_arm_l"])

    top_z = PALM + math.sqrt((0.975 * rig.arm_len) ** 2 - wide ** 2 - behind ** 2)
    low_z = fig["lie"]["chest"] + clearance
    top = bisect(lambda p: shoulder(p).z - top_z, 30.0, 95.0)
    low = bisect(lambda p: shoulder(p).z - low_z, 30.0, 95.0)
    at_top = shoulder(top)
    wrists = {side: Vector((sx * (at_top.x + wide), at_top.y + behind, PALM)) for side, sx in SIDES}

    def with_arms(pose):
        rot, arms = dict(pose["rot"]), {}
        for side, sx in SIDES:
            arms[side] = (wrists[side], Vector((sx, 0.9, 0.3)))
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return {**pose, "rot": rot, "arms": arms}

    return top, low, wrists, with_arms


def push_up(rig):
    """Push-up: hands a little wider than the shoulders, body in one line; the chest goes down
    to just above the floor and the arms press it back up."""
    fig = rig.fig
    top, low, _, with_arms = press(rig, lambda pitch: straight_body(rig, pitch),
                                   wide=0.42 * fig["upper_arm"], behind=0.04, clearance=0.07)

    def pose(t):
        down = there_and_back(t, 0.03, 0.42, 0.47, 0.86)
        return with_arms(straight_body(rig, lerp(top, low, down)))

    return 60, pose


def knee_push_up(rig):
    """Knee push-up: the same press with the knees on the floor, one line from knees to head."""
    fig = rig.fig
    knee_up = 0.055      # the knee joint above the floor it rests on

    def body(pitch):
        rot = {"hips": W(rx(pitch)), "neck": L(rx(-12.0)), "head": L(rx(-10.0))}
        for side, _ in SIDES:
            rot[f"shin_{side}"] = W(rx(104.0))      # the lower legs lie back, toes tucked under
            rot[f"foot_{side}"] = W(rx(90.0))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        knee = rig.head["shin_l"]
        return {"rot": rot, "plant": ("thigh_l", knee, (knee.x, 0.42, knee_up))}

    top, low, _, with_arms = press(rig, body, wide=0.42 * fig["upper_arm"], behind=0.04, clearance=0.07)

    def pose(t):
        down = there_and_back(t, 0.03, 0.42, 0.47, 0.86)
        return with_arms(body(lerp(top, low, down)))

    return 60, pose


def bird_dog(rig):
    """Bird dog: on all fours, the hands under the shoulders and the knees under the hips. One
    arm reaches forward while the opposite leg goes straight back, both to the height of the
    trunk; a hold, back down, and then the other pair. The trunk does not move: holding it
    still is the exercise."""
    fig = rig.fig
    knee_up = 0.055              # the knee joint above the floor it rests on
    held, reached = 0.975, 0.99  # of the arm's full length: resting on the hand, reaching forward
    arm_to, leg_to = 91.0, 90.0  # degrees from straight down: the arm ahead, the leg behind

    def body(pitch, shin):
        rot = {"hips": W(rx(pitch)), "neck": L(rx(-7.0)), "head": L(rx(-5.0))}
        for side, _ in SIDES:
            rot[f"thigh_{side}"] = W(Matrix.Identity(3))     # straight down from the hips
            rot[f"shin_{side}"] = W(rx(shin))                # the lower legs lie back, toes tucked under
            rot[f"foot_{side}"] = W(rx(90.0))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        knee = rig.head["shin_l"]
        return {"rot": rot, "plant": ("thigh_l", knee, (knee.x, 0.30, knee_up))}

    # the lower leg lies at the angle that puts the ball of the foot on the floor
    ball = rig.ball(1.0)
    shin = bisect(lambda a: rig.at(body(90.0, a), "foot_l", ball).z - ball.z, 90.0, 125.0)
    # and the trunk at the one that puts the shoulders an arm's length above it
    pitch = bisect(lambda p: rig.at(body(p, shin), "shoulder_l", rig.head["upper_arm_l"]).z
                   - (PALM + held * rig.arm_len), 60.0, 110.0)

    # the body stays where the knees put it: the knee it was planted on is about to leave the floor
    base = rig.settled(body(pitch, shin))
    _, at = rig.solve(base)
    shoulders = {side: at[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"] for side, _ in SIDES}

    def pose(t):
        # the right arm goes with the left leg in the first half, the left arm with the right leg in the second
        first = there_and_back(2.0 * t, 0.04, 0.33, 0.70, 0.97) if t < 0.5 else 0.0
        second = there_and_back(2.0 * t - 1.0, 0.04, 0.33, 0.70, 0.97) if t >= 0.5 else 0.0
        made = {**base, "rot": dict(base["rot"]), "arms": {}}
        # a breath to each side, so the holds are held by somebody alive. It lifts the shoulders by
        # a few millimetres: the hands stay where they are and the elbows give
        breath = math.sin(4.0 * math.pi * t)
        made["rot"]["spine"] = L(rx(-1.0 * breath))
        made["rot"]["chest"] = L(rx(-1.0 * breath))
        made["rot"]["head"] = L(rx(-5.0 + 1.5 * breath))
        for side, sx in SIDES:
            arm, leg = (first, second) if side == "r" else (second, first)
            # the hand swings forward about the shoulder, the arm straightening a little on the way:
            # it never comes near its full length, where an elbow snaps straight within one key
            swing = math.radians(arm_to * arm)
            length = lerp(held, reached, arm) * rig.arm_len
            wrist = shoulders[side] + length * Vector((0.0, -math.sin(swing), -math.cos(swing)))
            made["arms"][side] = (wrist, Vector((sx, 0.9, -0.25)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
            # the thigh swings back and the knee opens with it, later than the thigh: opening as
            # early, the foot would dip into the floor it has just left
            made["rot"][f"thigh_{side}"] = W(rx(leg_to * leg))
            made["rot"][f"shin_{side}"] = W(rx(lerp(shin, leg_to + 2.0, leg * leg)))
            made["rot"][f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - leg)
        return made

    return 210, pose


def mountain_climbers(rig):
    """Mountain climbers: in the top of a push-up the knees go to the chest in turn, at a run.
    The knee comes under the chest with that foot on its toes below the hips, and goes back.

    The legs take turns rather than mirror each other in time: the one in front kicks back
    first, and the other knee comes through as it lands, so one leg is always straight behind.
    Legs that pass each other half way have both thighs straight down and both shins along the
    floor for a moment, and a figure drawn like that is crawling on its knees."""
    fig = rig.fig
    pike = 45.0      # hips level with the shoulders, so the knee passes clear of the floor
    tiptoe = 62.0    # the foot in front stands on its toes, the heel this far up
    drive, kick = 0.28, 0.32     # of the round: the knee coming to the chest, the leg going back
    straight = 0.8   # of the way back: by here the leg is straight and as high as it goes
    over = 6.5       # degrees the straight leg is above its place before it comes down
    top, _, _, with_arms = press(rig, lambda pitch: straight_body(rig, pitch, pike),
                                 wide=0.30 * fig["upper_arm"], behind=0.02, clearance=0.07)
    # the body stays where the top of the push-up puts it: the feet it stood on are about to run
    base = rig.settled(straight_body(rig, top, pike))
    _, at_top = rig.solve(base)
    back = {side: at_top[f"shin_{side}"] @ rig.head[f"foot_{side}"] for side, _ in SIDES}
    hips = {side: at_top["hips"] @ rig.head[f"thigh_{side}"] for side, _ in SIDES}
    front = {}
    for side, sx in SIDES:
        # forward, the ball of the foot stands under the hip and the knee is under the chest
        ball = rx(tiptoe) @ (rig.ball(sx) - rig.head[f"foot_{side}"])
        front[side] = Vector((back[side].x, hips[side].y - 0.02 - ball.y, rig.ball(sx).z - ball.z))

    def coming(side, q):
        """The ankle of the leg coming forward: the heel is tucked up and the knee leads."""
        return back[side].lerp(front[side], q) + Vector((0.0, 0.0, 0.06 * math.sin(math.pi * q)))

    def going(side, s):
        """The ankle of the leg going back. It swings back about the hip as it straightens, is
        straight a little above the floor and puts the toes down from above. A foot that slides
        to its place along the floor keeps its knee bent to the last, hanging over the floor."""
        hip = hips[side]
        a, b = front[side] - hip, back[side] - hip
        place = math.atan2(-b.z, b.y)
        high = place - math.radians(over)
        if s >= straight:
            swing, length = lerp(high, place, sstep(straight, 1.0, s)), b.length
        else:
            # the swing ends as flat as a fourth power. The knee opens in step with it and so
            # slows into the straight leg; ending like a square, it stops there within one key
            way = 1.0 - (1.0 - sstep(0.0, straight, s)) ** 2
            swing = lerp(math.atan2(-a.z, a.y), high, way)
            # bent, the foot travels level, rising to where the straight leg will hold it
            length = lerp(-a.z, b.length * math.sin(high), way) / math.sin(swing)
        return hip + Vector((lerp(a.x, b.x, s), length * math.cos(swing), -length * math.sin(swing)))

    def pose(t):
        made = with_arms(base)
        made["legs"] = {}
        for side, _ in SIDES:
            u = (t + (0.0 if side == "l" else 0.5)) % 1.0
            if u < 0.5:
                # leaving as flat as a fourth power: a straight leg that starts to bend any
                # sharper has its knee at full speed within one key
                q = sstep(0.5 - drive, 0.5, u) ** 2
                target, flick = coming(side, q), 12.0
            else:
                s = min(1.0, (u - 0.5) / kick)
                q, target, flick = 1.0 - sstep(0.0, 1.0, s), going(side, s), 0.0
            air = math.sin(math.pi * q)
            made["legs"][side] = (target, Vector((0.0, -1.0, 0.2)))
            made["rot"][f"foot_{side}"] = W(rx(lerp(top - 22.0, tiptoe, q) + flick * air))
            made["rot"][f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - 0.6 * air)
        return made

    return 36, pose


def push_up_rotation(rig):
    """Push-up with rotation: a push-up, then the body turns onto one hand and the other arm
    goes up to the ceiling; after the next push-up it turns the other way."""
    fig = rig.fig
    top, low, wrists, _ = press(rig, lambda pitch: straight_body(rig, pitch),
                                wide=0.30 * fig["upper_arm"], behind=0.03, clearance=0.07)
    full = 86.0      # how far the body turns, degrees

    def body(pitch, turned, way, yaw):
        """`turned` goes from 0 to 1; `way` +1 rests on the right hand and -1 on the left."""
        under = "r" if way > 0 else "l"
        rot = {"hips": W(rz(yaw) @ rx(pitch) @ rz(way * full * turned)),
               "neck": L(rx(-12.0 * (1.0 - turned))), "head": L(rx(-10.0 * (1.0 - turned)))}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = L(ry(sx * 3.5 * turned))      # the feet come together
            rot[f"foot_{side}"] = L(rx(-22.0))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - turned)
        ball = rig.ball(-way)
        return {"rot": rot, "plant": (f"foot_{under}", ball, (ball.x, TOE_Y, ball.z))}

    def slack(pitch, turned, way, yaw):
        """How far the arm the body rests on is from straight."""
        under = "r" if way > 0 else "l"
        shoulder = rig.at(body(pitch, turned, way, yaw), f"shoulder_{under}", rig.head[f"upper_arm_{under}"])
        return (shoulder - wrists[under]).length - 0.975 * rig.arm_len

    def tilt(turned, way, yaw):
        return bisect(lambda p: slack(p, turned, way, yaw), 30.0, 92.0)

    def side_shoulder(pitch, yaw):
        return rig.at(body(pitch, 1.0, 1.0, yaw), "shoulder_r", rig.head["upper_arm_r"])

    # turned onto the right hand, the body has swung round its feet until the shoulder is over the hand
    yaw = 0.0
    for _ in range(3):
        pitch_side = tilt(1.0, 1.0, yaw)
        yaw = bisect(lambda a: side_shoulder(pitch_side, a).x - wrists["r"].x, -35.0, 35.0)

    def pose(t):
        way = 1.0 if t < 0.5 else -1.0
        u = 2.0 * t if t < 0.5 else 2.0 * t - 1.0
        down = there_and_back(u, 0.02, 0.19, 0.21, 0.40)
        turned = there_and_back(u, 0.44, 0.62, 0.80, 0.98)
        swung = way * yaw * turned
        made = body(tilt(turned, way, swung) if turned > 0.0 else lerp(top, low, down), turned, way, swung)
        _, delta = rig.solve(made)
        under = "r" if way > 0 else "l"
        made["arms"] = {}
        for side, sx in SIDES:
            flat = hand_flat(fig, sx, FORWARD, DOWN)
            elbow = Vector((sx, 0.9, 0.3))
            if side == under or turned == 0.0:
                made["arms"][side] = (wrists[side], elbow)
                made["rot"][f"hand_{side}"] = W(flat)
            else:
                shoulder = delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
                sky = shoulder + Vector((0.0, 0.0, 0.97 * rig.arm_len))
                made["arms"][side] = (wrists[side].lerp(sky, turned), elbow.lerp(BACK, turned))
                made["rot"][f"hand_{side}"] = B(flat, 1.0 - turned)
        return made

    return 180, pose


def side_plank(rig):
    """Side plank on the forearm, facing the front: the elbow under the shoulder, the feet one
    on the other, the body in one line; only the breath moves."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    elbow_up, edge = 0.045, 0.045      # the elbow joint and the ball of the lower foot above the floor

    def body(pitch, breath):
        rot = {"hips": W(rx(pitch) @ rz(86.0)),
               "spine": L(rx(-1.0 * breath)), "chest": L(rx(-1.0 * breath)),
               "upper_arm_l": L(ry(arm_out - 5.0)),      # the upper arm rests along the body
               "forearm_l": L(about(arm_side_axis(fig, 1.0), -10.0))}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = L(ry(sx * 4.0))
            rot[f"foot_{side}"] = L(rx(-8.0))
        return {"rot": rot, "plant": ("foot_r", rig.ball(-1.0), (0.0, TOE_Y, edge))}

    def shoulder(pitch):
        return rig.at(body(pitch, 0.0), "shoulder_r", rig.head["upper_arm_r"])

    pitch = bisect(lambda p: shoulder(p).z - (elbow_up + 0.995 * fig["upper_arm"]), 30.0, 92.0)
    under = shoulder(pitch)
    lay = math.sqrt(fig["forearm"] ** 2 - (elbow_up - PALM) ** 2)
    wrist = Vector((under.x + lay, under.y, PALM))      # the forearm lies the way the figure faces

    def pose(t):
        made = body(pitch, math.sin(2.0 * math.pi * t))
        made["arms"] = {"r": (wrist, Vector((-1.0, 0.0, -1.0)))}
        made["rot"]["hand_r"] = W(hand_flat(fig, -1.0, (1.0, 0.0, 0.0), DOWN))
        made["turn"] = -90.0      # built lying along the room, shown lying across it
        return made

    return 90, pose


def side_plank_hip_raise(rig):
    """Side plank with the hips going down and up, on the right forearm (the page mirrors the
    other side): from the side plank the hips sink until the lower one is just above the floor
    and come back up into one line. The feet, the elbow and the forearm stay where they are;
    the bend is all in the waist, and the upper hand lies on the hip."""
    fig = rig.fig
    elbow_up, edge = 0.045, 0.045      # as the side plank: the elbow joint and the ball of the lower foot above the floor
    hip_low = 0.110                    # the lower hip joint above the floor at the bottom: the hip all but touches
    reach = 0.995 * fig["upper_arm"]

    def body(pitch, bend):
        rot = {"hips": W(rx(pitch) @ rz(86.0)),
               "spine": L(ry(0.5 * bend)), "chest": L(ry(0.5 * bend)), "neck": L(ry(-0.3 * bend))}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = L(ry(sx * 4.0))
            rot[f"foot_{side}"] = L(rx(-8.0))
        return {"rot": rot, "plant": ("foot_r", rig.ball(-1.0), (0.0, TOE_Y, edge))}

    def shoulder(pitch, bend):
        return rig.at(body(pitch, bend), "shoulder_r", rig.head["upper_arm_r"])

    # the side plank itself: the shoulder straight above the elbow
    top = bisect(lambda p: shoulder(p, 0.0).z - (elbow_up + reach), 30.0, 92.0)
    under = shoulder(top, 0.0)
    elbow = Vector((under.x, under.y, elbow_up))
    lay = math.sqrt(fig["forearm"] ** 2 - (elbow_up - PALM) ** 2)
    wrist = Vector((under.x + lay, under.y, PALM))      # the forearm lies the way the figure faces
    low = bisect(lambda p: rig.at(body(p, 0.0), "hips", rig.head["thigh_r"]).z - hip_low, top, 100.0)

    def bend_for(pitch):
        """How far the waist bends for the shoulder to stay an upper arm away from the elbow."""
        if pitch - top < 1e-4:
            return 0.0
        return bisect(lambda b: (shoulder(pitch, b) - elbow).length - reach, 0.0, 70.0)

    def pose(t):
        down = there_and_back(t, 0.04, 0.40, 0.50, 0.92)
        pitch = lerp(top, low, down)
        bend = bend_for(pitch)
        made = body(pitch, bend)
        # the elbow joint stays on its spot: the hint lies in the plane of the shoulder, that spot and the wrist
        made["arms"] = {"r": (wrist, elbow - 0.5 * (shoulder(pitch, bend) + wrist))}
        made["rot"]["hand_r"] = W(hand_flat(fig, -1.0, (1.0, 0.0, 0.0), DOWN))
        # the upper hand on the hip
        _, delta = rig.solve(made)
        pelvis = delta["hips"].to_3x3()
        grip = Vector((fig["hip_x"] + 0.085, -0.035, fig["hip_z"] + 0.10))
        made["arms"]["l"] = (delta["hips"] @ grip, pelvis @ Vector((1.0, 0.55, 0.0)))
        made["rot"]["hand_l"] = W(pelvis @ hand_flat(fig, 1.0, (-0.15, -0.75, -0.65), (-1.0, 0.0, 0.25)))
        made["turn"] = -90.0      # built lying along the room, shown lying across it
        return made

    return 78, pose


def side_plank_leg_raise(rig):
    """Side plank with the upper leg rising, on the right forearm (the page mirrors the other
    side): the side plank, and in it the upper leg comes up sideways, straight, and goes slowly
    back down onto the lower one. The body keeps its line and nothing else moves; the upper
    hand lies on the hip."""
    fig = rig.fig
    elbow_up, edge = 0.045, 0.045      # as the side plank: the elbow joint and the ball of the lower foot above the floor
    reach = 0.995 * fig["upper_arm"]
    top = 32.0                         # degrees the upper leg comes up by

    def body(pitch, raised):
        rot = {"hips": W(rx(pitch) @ rz(86.0)),
               "thigh_l": L(ry(4.0 - raised)), "thigh_r": L(ry(-4.0))}
        for side, _ in SIDES:
            rot[f"foot_{side}"] = L(rx(-8.0))
        return {"rot": rot, "plant": ("foot_r", rig.ball(-1.0), (0.0, TOE_Y, edge))}

    def shoulder(pitch):
        return rig.at(body(pitch, 0.0), "shoulder_r", rig.head["upper_arm_r"])

    # the side plank itself: the shoulder straight above the elbow
    pitch = bisect(lambda p: shoulder(p).z - (elbow_up + reach), 30.0, 92.0)
    under = shoulder(pitch)
    elbow = Vector((under.x, under.y, elbow_up))
    lay = math.sqrt(fig["forearm"] ** 2 - (elbow_up - PALM) ** 2)
    wrist = Vector((under.x + lay, under.y, PALM))      # the forearm lies the way the figure faces

    def pose(t):
        up = there_and_back(t, 0.06, 0.36, 0.50, 0.94)      # down more slowly than up
        made = body(pitch, top * up)
        made["arms"] = {"r": (wrist, elbow - 0.5 * (under + wrist))}
        made["rot"]["hand_r"] = W(hand_flat(fig, -1.0, (1.0, 0.0, 0.0), DOWN))
        # the upper hand on the hip
        _, delta = rig.solve(made)
        pelvis = delta["hips"].to_3x3()
        grip = Vector((fig["hip_x"] + 0.085, -0.035, fig["hip_z"] + 0.10))
        made["arms"]["l"] = (delta["hips"] @ grip, pelvis @ Vector((1.0, 0.55, 0.0)))
        made["rot"]["hand_l"] = W(pelvis @ hand_flat(fig, 1.0, (-0.15, -0.75, -0.65), (-1.0, 0.0, 0.25)))
        made["turn"] = -90.0      # built lying along the room, shown lying across it
        return made

    return 78, pose


def superman(rig):
    """Superman: lying face down with the arms stretched out past the head, palms down. The
    arms, the chest and the straight legs come off the floor together, a hold, and slowly
    down again; the pelvis stays on the floor."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    sy, sz = fig["shoulder"][1], fig["shoulder"][2]
    belly = Vector((0.0, -fig["lie"]["front"], fig["hip_z"]))       # the front of the pelvis: what the body lies on
    breast = Vector((0.0, sy - fig["lie"]["chest"], sz - 0.14))      # and the front of the chest
    place = Vector((0.0, 0.20, 0.0))
    arch, legs_up, reach = 26.0, 14.0, 176.0     # degrees: the back, the thighs, the arms from straight down
    instep = 0.05                                # the ankle joint above the floor with the foot lying on its instep

    def body(pitch, up, arm, thigh):
        chest = pitch - 0.70 * arch * up         # how the chest lies once the back has arched
        rot = {"hips": W(rx(pitch)),
               "spine": L(rx(-0.30 * arch * up)), "chest": L(rx(-0.40 * arch * up)),
               "neck": L(rx(-8.0 - 0.25 * arch * up)), "head": L(rx(-6.0))}
        for side, sx in SIDES:
            # up past the head half way between forward and sideways, which turns the palms down
            rot[f"shoulder_{side}"] = L(ry(-sx * 24.0))
            rot[f"upper_arm_{side}"] = W(rx(chest) @ about((-1.0, -sx, 0.0), arm) @ ry(sx * arm_out))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -8.0))
            rot[f"thigh_{side}"] = L(rx(thigh))
            rot[f"shin_{side}"] = L(rx(3.0))
            rot[f"foot_{side}"] = L(rx(58.0))
        return {"rot": rot, "plant": ("hips", belly, place)}

    # lying: the chest on the floor, the hands and the insteps just on it
    pitch = bisect(lambda p: rig.at(body(p, 0.0, 170.0, 0.0), "chest", breast).z, 60.0, 95.0)
    arm_low = bisect(lambda a: rig.at(body(pitch, 0.0, a, 0.0), "forearm_l", rig.head["hand_l"]).z - (PALM + 0.01),
                     130.0, 185.0)
    thigh_low = bisect(lambda a: rig.at(body(pitch, 0.0, arm_low, a), "shin_l", rig.head["foot_l"]).z - instep,
                       -25.0, 25.0)

    def pose(t):
        up = there_and_back(t, 0.04, 0.30, 0.60, 0.92)
        return body(pitch, up, lerp(arm_low, reach, up), lerp(thigh_low, thigh_low + legs_up, up))

    return 120, pose


def plank_shoulder_taps(rig):
    """Plank shoulder taps: in the top of a push-up with the feet apart. One hand leaves the
    floor, touches the opposite shoulder and goes back, then the other. The hips and the
    shoulders stay level and still: keeping them so is the exercise."""
    fig = rig.fig
    spread = 7.0     # each leg out by this many degrees: the feet stand wider than the hips

    def body(pitch):
        rot = dict(straight_body(rig, pitch)["rot"])
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = L(ry(-sx * spread))
        ball = rig.ball(1.0)
        out = rig.at({"rot": rot}, "foot_l", ball).x     # where the left foot is with the hips in the middle
        return {"rot": rot, "plant": ("foot_l", ball, (out, TOE_Y, ball.z))}

    top, _, wrists, with_arms = press(rig, body, wide=0.30 * fig["upper_arm"], behind=0.02, clearance=0.07)
    base = rig.settled(body(top))
    _, at = rig.solve(base)
    shoulders = {side: at[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"] for side, _ in SIDES}

    def pose(t):
        made = with_arms(base)
        for side, sx in SIDES:
            u = 2.0 * t if side == "l" else 2.0 * t - 1.0
            if not 0.0 <= u < 1.0:
                continue
            # off the floor and back onto it as flat as a fourth power: a straight arm that starts
            # to bend any sharper has its elbow at full speed within one key
            way = there_and_back(u, 0.05, 0.40, 0.55, 0.92) ** 2
            other = "r" if side == "l" else "l"
            # the wrist stops short of the shoulder, under its front: the hand lies on it
            touch = shoulders[other] + Vector((sx * 0.6 * fig["hand"], -0.03, -0.10))
            wrist = wrists[side].lerp(touch, way) + Vector((0.0, 0.0, 0.04 * math.sin(math.pi * way)))
            made["arms"][side] = (wrist, Vector((sx, 0.9, 0.3)).lerp(Vector((0.0, 0.4, -1.0)), way))
            made["rot"][f"hand_{side}"] = B(hand_flat(fig, sx, FORWARD, DOWN), 1.0 - way)
        return made

    return 72, pose


def plank_leg_raise(rig):
    """Forearm plank with leg raises: the plank holds still while one straight leg comes up off
    the floor behind, no higher than the hips let it without turning, and goes back onto its
    toes; then the other leg."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    elbow_height = 0.040
    lift = 15.0            # degrees the leg comes up from where it stands

    def build(pitch):
        rot = {"hips": W(rx(pitch)), "neck": L(rx(-10.0)), "head": L(rx(-8.0))}
        for side, sx in SIDES:
            rot[f"upper_arm_{side}"] = W(ry(sx * arm_out))
            rot[f"forearm_{side}"] = W(rx(-90.0) @ ry(sx * arm_out))
            rot[f"foot_{side}"] = W(rx(58.0))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        ball = rig.ball(1.0)
        return {"rot": rot, "plant": ("foot_l", ball, (ball.x, TOE_Y, ball.z))}

    pitch = bisect(lambda p: rig.at(build(p), "upper_arm_l", rig.head["forearm_l"]).z - elbow_height, 60.0, 89.0)
    base = rig.settled(build(pitch))

    def pose(t):
        rot = dict(base["rot"])
        for side, sx in SIDES:
            u = 2.0 * t if side == "l" else 2.0 * t - 1.0
            if not 0.0 <= u < 1.0:
                continue
            up = there_and_back(u, 0.06, 0.42, 0.56, 0.94)
            rot[f"thigh_{side}"] = L(rx(lift * up))
            # off the floor the foot lets go: the toes point back and no longer lie flat
            rot[f"foot_{side}"] = W(rx(lerp(58.0, pitch + lift + 12.0, up)))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - up)
        return {**base, "rot": rot}

    return 84, pose


def plank_arm_leg_raise(rig):
    """Forearm plank with an arm and the opposite leg raised: out of the plank one arm leaves
    the floor and reaches forward, level, while the opposite straight leg comes up behind; a
    short hold on the forearm and the foot that are left; both go back down, and then it is the
    other arm and the other leg. The trunk neither turns nor sags: keeping it so is the exercise."""
    fig = rig.fig
    arm_out = fig["arm_angle"]
    elbow_height = 0.040
    lift = 15.0            # degrees the leg comes up from where it stands
    forward = 86.0         # degrees the upper arm swings forward from under the shoulder

    def build(pitch):
        rot = {"hips": W(rx(pitch)), "neck": L(rx(-10.0)), "head": L(rx(-8.0))}
        for side, sx in SIDES:
            rot[f"upper_arm_{side}"] = W(ry(sx * arm_out))
            rot[f"forearm_{side}"] = W(rx(-90.0) @ ry(sx * arm_out))
            rot[f"foot_{side}"] = W(rx(58.0))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        ball = rig.ball(1.0)
        return {"rot": rot, "plant": ("foot_l", ball, (ball.x, TOE_Y, ball.z))}

    pitch = bisect(lambda p: rig.at(build(p), "upper_arm_l", rig.head["forearm_l"]).z - elbow_height, 60.0, 89.0)
    base = rig.settled(build(pitch))

    def pose(t):
        u, arm, sx = (2.0 * t, "l", 1.0) if t < 0.5 else (2.0 * t - 1.0, "r", -1.0)
        other = "r" if arm == "l" else "l"
        up = there_and_back(u, 0.06, 0.38, 0.62, 0.94)
        rot = dict(base["rot"])
        # the forearm stays level as it lay: the elbow goes forward and up, and the arm ends straight
        rot[f"upper_arm_{arm}"] = W(rx(-forward * up) @ ry(sx * arm_out))
        rot[f"thigh_{other}"] = L(rx(lift * up))
        # off the floor the foot lets go: the toes point back and no longer lie flat
        rot[f"foot_{other}"] = W(rx(lerp(58.0, pitch + lift + 12.0, up)))
        rot[f"toe_{other}"] = B(Matrix.Identity(3), 1.0 - up)
        return {**base, "rot": rot}

    return 108, pose


# -- the 11-minute plan and the nine whole-body exercises -----------------------------------

def burpee_no_push_up(rig):
    """Burpee without the push-up: from standing down into a crouch with the hands on the floor,
    the feet jump back into the top of a push-up and forward again, and the body goes straight
    up off the floor with the arms overhead.

    The hands lie where they were put for as long as they are on the floor, and so do the feet
    while they stand. On the hands the movement is written as where the shoulders are, on the
    feet as where the hips are, and the arms and the legs are solved to their places. An arm
    off the floor is written from its shoulder (how long, how far out, how far forward), and it
    leaves the floor and comes back to it with exactly what the crouch gives it, while the body
    stands still for that moment: so nothing jumps where the two ways of writing meet."""
    fig = rig.fig
    leg, arm = rig.thigh_len + rig.shin_len, rig.arm_len
    centre = Vector((0.0, 0.0, fig["hip_z"]))      # between the hip joints
    joint = rig.head["upper_arm_l"]                # the left shoulder joint
    stance = 1.15 * fig["hip_x"]
    heel = 32.0           # the heels come up by this much in the crouch, degrees
    fold = 0.36           # of the leg's length: from the hip to the ankle in the crouch
    curl = 8.0            # the back rounds by twice this in the crouch
    set_back = 0.10       # the shoulders are this far behind the hands in the crouch
    straight = 0.995      # of the leg's length, in the top of the push-up
    hop = 36.0            # degrees the hips kick up by while the feet are in the air: the thighs pass through
                          # upright on the way, and with the hips any lower the knees are on the floor then
    arc = 0.28 * leg      # how high the feet fly on the way: lower, the shins lie along the floor and it is a crawl
    height = 0.17 * leg   # how high the feet get in the jump
    bent, give = 0.12, 0.40    # the share of the crouch in the legs at the take-off, and at the lowest of the landing
    # where in the cycle each stretch ends: the hands touch, the feet leave, they land behind,
    # they leave again, they land under the hips, the body starts up, the feet let go, they land
    touch, back, behind, forth, under, rise, off, land = 0.185, 0.205, 0.325, 0.395, 0.515, 0.525, 0.625, 0.765

    # the top of the push-up
    top, _, wrists, _ = press(rig, lambda pitch: straight_body(rig, pitch),
                              wide=0.30 * fig["upper_arm"], behind=0.02, clearance=0.07)
    _, at = rig.solve(straight_body(rig, top))
    plank_shoulder = at["shoulder_l"] @ joint
    hip = at["hips"] @ rig.head["thigh_l"]
    plank_ankle = hip + straight * (at["shin_l"] @ rig.head["foot_l"] - hip)
    plank_foot = top - 22.0                        # how the feet stand there

    def trunk(pitch, rounded, floor):
        return {"hips": W(rx(pitch)), "spine": L(rx(rounded)), "chest": L(rx(rounded)),
                "neck": L(rx(-12.0 * floor)), "head": L(rx(-10.0 * floor))}

    # the crouch: the shoulders a little behind the hands, the hips over the heels
    wide = wrists["l"].x - plank_shoulder.x
    crouch_shoulder = Vector((plank_shoulder.x, wrists["l"].y + set_back,
                              PALM + math.sqrt((0.93 * arm) ** 2 - wide ** 2 - set_back ** 2)))
    on_toes = on_ball(rig, 1.0, heel)

    def crouched(pitch):
        return {"rot": trunk(pitch, curl, 1.0), "plant": ("shoulder_l", joint, crouch_shoulder)}

    crouch_pitch = bisect(lambda p: rig.at(crouched(p), "hips", centre).z - (on_toes.z + fold * leg), 40.0, 125.0)
    crouch_hips = rig.at(crouched(crouch_pitch), "hips", centre)
    spot = crouch_hips.y - on_toes.y               # where the figure stands: its ankles, the heels down
    stand_hips = Vector((0.0, spot, fig["hip_z"] - 0.006))
    depth = stand_hips.z - crouch_hips.z

    # an arm off the floor, from its shoulder: (length, degrees out to the side, degrees forward)
    to_floor = wrists["l"] - crouch_shoulder
    reaching = (to_floor.length, math.degrees(math.asin(to_floor.x / to_floor.length)),
                math.degrees(math.atan2(-to_floor.y, -to_floor.z)))
    hanging = (0.99 * arm, 5.0, 4.0)
    overhead = (0.99 * arm, 7.0, 172.0)

    def standing_foot(sx, lift):
        ankle = on_ball(rig, sx, lift)
        return Vector((sx * stance, ankle.y + spot, ankle.z))

    def on_feet(d, h, flight):
        """On the feet: `d` of the way down into the crouch, the feet `h` off the floor."""
        lift = heel * sstep(0.45, 1.0, d)
        rot = trunk(crouch_pitch * d * (0.4 + 0.6 * d) - 5.0 * flight, curl * d, d)
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rx(lift + 34.0 * sstep(0.0, 0.10, h)))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - sstep(0.0, 0.06, h))
            legs[side] = (standing_foot(sx, lift) + Vector((0.0, 0.0, h)), Vector((sx * 0.3, -1.0, -0.3)))
        # the hips go back on the way, as in a squat, and come over the heels at the bottom
        hips = stand_hips.lerp(crouch_hips, d) + Vector((0.0, 0.08 * leg * math.sin(math.pi * d), h))
        return {"rot": rot, "legs": legs, "plant": ("hips", centre, hips)}

    def on_hands(e, dip):
        """On the hands: `e` of the way from the crouch to the top of the push-up."""
        air = math.sin(math.pi * e)
        rot = trunk(lerp(crouch_pitch, top, e) + hop * air, curl * (1.0 - e), 1.0)
        legs = {}
        for side, sx in SIDES:
            there = Vector((sx * stance, plank_ankle.y, plank_ankle.z))
            legs[side] = (standing_foot(sx, heel).lerp(there, e) + Vector((0.0, 0.0, arc * air)),
                          Vector((sx * 0.3 * (1.0 - e), -1.0, -0.3)))
            rot[f"foot_{side}"] = W(rx(lerp(heel, plank_foot, e) + 25.0 * air))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - 0.6 * air)
        shoulder = crouch_shoulder.lerp(plank_shoulder, e) - Vector((0.0, 0.0, dip))
        return {"rot": rot, "legs": legs, "plant": ("shoulder_l", joint, shoulder)}

    def swinging(pose, length, out, forward, flat):
        """The arms off the floor. `flat` is how far the hands still lie as they do on it."""
        rot, arms = dict(pose["rot"]), {}
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(ry(-sx * 22.0 * sstep(70.0, 170.0, forward)))
        _, delta = rig.solve({**pose, "rot": rot})
        swing = rx(-forward)
        for side, sx in SIDES:
            down = Vector((sx * math.sin(math.radians(out)), 0.0, -math.cos(math.radians(out))))
            wrist = delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"] + swing @ (length * down)
            arms[side] = (wrist, (swing @ Vector((sx * 0.35, 1.0, 0.0))).lerp(Vector((sx, 0.9, 0.3)), flat))
            rot[f"hand_{side}"] = B(hand_flat(fig, sx, FORWARD, DOWN), flat)
        return {**pose, "rot": rot, "arms": arms}

    def settling(x):
        """From 0 to 1, arriving as flat as a fourth power: the legs come to their length at the end
        of it, and a knee that straightens any sharper stops within one key."""
        return 1.0 - (1.0 - ease(x)) ** 2

    def between(a, b, share):
        return tuple(lerp(x, y, share) for x, y in zip(a, b))

    # The hips in the air, as in the jump squat: up with `speed`, pulled back by `pull`, down onto
    # the landing with the same speed; the legs finish straightening after the feet let go.
    air = land - off
    slack = depth * bent
    speed = 4.0 * (height + slack) / air
    pull = 2.0 * speed / air
    unbend = 3.0 * slack / speed

    def jump(t):
        """(how deep in the crouch, how high the feet are, how far through the flight: 0, 1, 0)"""
        if t < off:
            return hermite((t - rise) / (off - rise), 1.0, bent, 0.0, -speed / depth * (off - rise)), 0.0, 0.0
        if t < land:
            since = t - off
            hips = -slack + speed * since - 0.5 * pull * since * since
            edge = min(since, land - t)
            d = bent * (1.0 - edge / unbend) ** 3 if edge < unbend else 0.0
            return d, max(0.0, hips + depth * d), 0.5 - 0.5 * math.cos(2.0 * math.pi * since / air)
        w = (t - land) / (1.0 - land)
        if w < 0.3:
            return hermite(w / 0.3, bent, give, speed / depth * 0.3 * (1.0 - land), 0.0), 0.0, 0.0
        return give * (1.0 - ease((w - 0.3) / 0.7)), 0.0, 0.0

    def on_floor(pose):
        return swinging(pose, *reaching, 1.0)

    def pose(t):
        if t < touch:        # down, the arms reaching for the floor ahead of the knees
            e = ease(t / touch)
            length, out, forward = between(hanging, reaching, e)
            return swinging(on_feet(e, 0.0, 0.0), length, out, forward + 24.0 * math.sin(math.pi * e),
                            sstep(0.55, 1.0, e))
        if t < back:
            return on_floor(on_hands(0.0, 0.0))
        if t < behind:       # the feet jump back
            return on_floor(on_hands(settling((t - back) / (behind - back)), 0.0))
        if t < forth:        # the top of the push-up takes the landing
            return on_floor(on_hands(1.0, 0.02 * math.sin(math.pi * (t - behind) / (forth - behind)) ** 2))
        if t < under:        # the feet jump in
            return on_floor(on_hands(settling((under - t) / (under - forth)), 0.0))
        if t < rise:
            return on_floor(on_hands(0.0, 0.0))
        d, h, flight = jump(t)
        highest = 0.5 * (off + land)
        if t < highest:      # the arms swing up through the front and are overhead at the top
            e = ease((t - rise) / (highest - rise))
            return swinging(on_feet(d, h, flight), *between(reaching, overhead, e), 1.0 - sstep(0.0, 0.6, e))
        e = ease((t - highest) / (1.0 - highest))
        return swinging(on_feet(d, h, flight), *between(overhead, hanging, e), 0.0)

    return 105, pose


def split_squat_jumps(rig):
    """Split squat jumps: from the bottom of a lunge straight up off the floor, the legs change
    places in the air, and down into the lunge on the other leg. The arms go as in a run: the
    one opposite the front leg is forward.

    The hips fly as in the jump squat; the feet change places only once they are clear of the
    floor and are in their new places before they come down."""
    fig = rig.fig
    thigh, shin = rig.thigh_len, rig.shin_len
    leg = thigh + shin
    arm_out = fig["arm_angle"]
    heel = 55.0                    # how far the heel of the back foot is up, degrees
    above = 0.08                   # the hips stop this far above the front knee
    front_y = -math.sqrt(thigh * thigh - above * above)     # the front shin stands upright at the bottom
    back_y = 0.60 * leg            # the ball of the back foot, behind where it stands at rest
    tall = fig["ankle_z"] + math.sqrt((0.975 * leg) ** 2 - front_y ** 2)    # the hips with the front leg all but straight
    depth = tall - (fig["ankle_z"] + shin + above)
    height = 0.16 * leg            # how high the feet get
    hang = 0.055 * leg             # the feet hang this much lower as they pass under the hips
    hold, off, land = 0.06, 0.30, 0.72     # of one jump: where the drive starts, the feet let go, they land
    bent = 0.12                    # the share of the lunge in the legs as the feet let go and as they land
    air = land - off
    slack = depth * bent
    speed = 4.0 * (height + slack) / air
    pull = 2.0 * speed / air
    unbend = 3.0 * slack / speed

    def moment(u):
        """(how deep the lunge is, how high the feet are, how far through the flight)"""
        if u < hold:
            return 1.0, 0.0, 0.0
        if u < off:
            return hermite((u - hold) / (off - hold), 1.0, bent, 0.0, -speed / depth * (off - hold)), 0.0, 0.0
        if u < land:
            since = u - off
            hips = -slack + speed * since - 0.5 * pull * since * since
            edge = min(since, land - u)
            d = bent * (1.0 - edge / unbend) ** 3 if edge < unbend else 0.0
            return d, max(0.0, hips + depth * d), since / air
        return hermite((u - land) / (1.0 - land), bent, 1.0, speed / depth * (1.0 - land), 0.0), 0.0, 1.0

    def one(u, front):
        d, h, flight = moment(u)
        swap = sstep(0.08, 0.92, flight)             # how far the legs have changed places
        cross = math.sin(math.pi * flight) ** 2
        swing = 1.0 - 2.0 * ease((u - hold) / (land - hold))
        rot = {"hips": W(rx(2.0 + 5.0 * d)), "chest": L(rx(3.0 * d)), "neck": L(rx(-3.0 * d))}
        legs = {}
        for side, sx in SIDES:
            ahead = 1.0 - swap if side == front else swap
            behind = on_ball(rig, sx, heel) + Vector((0.0, back_y, 0.0))
            place = behind.lerp(rig.ankle(sx) + Vector((0.0, front_y, 0.0)), ahead)
            legs[side] = (place + Vector((0.0, 0.0, h - hang * cross)), Vector((sx * 0.08, -1.0, 0.0)))
            rot[f"foot_{side}"] = W(rx(heel * (1.0 - ahead) + 14.0 * cross))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - 0.7 * cross)
            # the arm is back while the leg of its own side is in front
            own = swing if side == front else -swing
            rot[f"upper_arm_{side}"] = W(rx(34.0 * own) @ ry(sx * (arm_out - 7.0)))
            rot[f"forearm_{side}"] = L(about(arm_side_axis(fig, sx), -80.0))
        return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, 0.0, tall - depth * d + h - fig["hip_z"]))}

    def pose(t):
        return one(2.0 * t, "l") if t < 0.5 else one(2.0 * t - 1.0, "r")

    return 66, pose


def wide_push_up(rig):
    """Wide push-up: the hands about one and a half shoulder widths apart and level with the
    chest, the elbows going out to the sides; the body in one line, down to just above the
    floor and up."""
    fig = rig.fig
    top, low, wrists, _ = press(rig, lambda pitch: straight_body(rig, pitch),
                                wide=0.70 * fig["upper_arm"], behind=0.06, clearance=0.07)

    def pose(t):
        down = there_and_back(t, 0.03, 0.42, 0.47, 0.86)
        made = straight_body(rig, lerp(top, low, down))
        rot, arms = dict(made["rot"]), {}
        for side, sx in SIDES:
            arms[side] = (wrists[side], Vector((sx, 0.1, 0.25)))      # the elbows out to the sides, not back
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, (sx * 0.3, -1.0, 0.0), DOWN))
        return {**made, "rot": rot, "arms": arms}

    return 60, pose


def close_grip_push_up(rig):
    """Close-grip push-up: the hands closer together than the shoulders and under the chest,
    the elbows going back along the ribs; the body in one line, down to just above the floor
    and up."""
    fig = rig.fig
    top, low, wrists, _ = press(rig, lambda pitch: straight_body(rig, pitch),
                                wide=-0.30 * fig["upper_arm"], behind=0.10, clearance=0.07)

    def pose(t):
        down = there_and_back(t, 0.03, 0.42, 0.47, 0.86)
        made = straight_body(rig, lerp(top, low, down))
        rot, arms = dict(made["rot"]), {}
        for side, sx in SIDES:
            arms[side] = (wrists[side], Vector((sx * 0.25, 1.0, 0.35)))      # the elbows back, close to the ribs
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, (-sx * 0.12, -1.0, 0.0), DOWN))
        return {**made, "rot": rot, "arms": arms}

    return 60, pose


def push_up_leg_raise(rig):
    """Push-up with a leg raise: the push-up, and with every bend of the arms one straight leg
    comes up off the floor behind, a little above the line of the body, and is back on its toes
    as the arms come straight; the next time it is the other leg."""
    fig = rig.fig
    lift = 17.0            # degrees the leg comes up from the line of the body
    top, low, _, with_arms = press(rig, lambda pitch: straight_body(rig, pitch),
                                   wide=0.42 * fig["upper_arm"], behind=0.04, clearance=0.07)

    def pose(t):
        u, side = (2.0 * t, "l") if t < 0.5 else (2.0 * t - 1.0, "r")
        down = there_and_back(u, 0.03, 0.42, 0.47, 0.86)
        up = there_and_back(u, 0.05, 0.42, 0.47, 0.84)
        # settled first: the body stays where both feet put it while one of them leaves the floor
        made = rig.settled(straight_body(rig, lerp(top, low, down)))
        made["rot"][f"thigh_{side}"] = L(rx(lift * up))
        # off the floor the foot lets go: the toes point back and no longer lie flat
        made["rot"][f"foot_{side}"] = L(rx(lerp(-22.0, 12.0, up)))
        made["rot"][f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - up)
        return with_arms(made)

    return 120, pose


def dive_bomber_push_up(rig):
    """Dive bomber push-up: from a pike (the hips high, arms and legs straight, the feet a little
    apart, the shoulders behind the hands) the chest dives down and forward to the floor between
    the hands and comes up in front of them, the hips low and the arms straight; and the same
    way back, without a stop.

    Hands and toes stay where they are. The body is written from the toes up: how the straight
    legs lean, how the pelvis lies, how the back bends, at three moments (the pike, the chest
    at its lowest, up in front), and in between each of them goes through its three values in
    one sweep. The pelvis is found for each moment: in the pike it puts the arms in line with
    the trunk and the hands on the floor, at the lowest it puts the chest just above the floor,
    in front it brings the shoulders to an arm's length from the hands."""
    fig = rig.fig
    arm = rig.arm_len
    joint, centre, ball = rig.head["upper_arm_l"], Vector((0.0, 0.0, fig["hip_z"])), rig.ball(1.0)
    spread = 5.0                       # each leg out by this many degrees
    wide = 0.25 * fig["upper_arm"]     # the hands outside the shoulders
    held = 0.975                       # of the arm's length, when it is straight
    reach = math.sqrt((held * arm) ** 2 - wide ** 2)
    # the legs from straight down (backwards), the heels, the spine, the chest, the neck, the head
    pike, lowest, front = (43.0, 16.0, 4.0, 4.0, 6.0, 4.0), (69.0, 40.0, -2.0, -5.0, -14.0, -10.0), \
                          (83.0, 61.0, -14.0, -16.0, -12.0, -8.0)

    def body(pelvis, legs, heels, spine, chest, neck, head):
        rot = {"hips": W(rx(pelvis)), "spine": L(rx(spine)), "chest": L(rx(chest)),
               "neck": L(rx(neck)), "head": L(rx(head))}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = W(rx(legs) @ ry(-sx * spread))
            rot[f"foot_{side}"] = W(rx(heels))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        out = rig.at({"rot": rot}, "foot_l", ball).x      # where the left foot is with the hips in the middle
        return {"rot": rot, "plant": ("foot_l", ball, (out, TOE_Y, ball.z))}

    def trunk(pose):
        """(the left shoulder, the middle of the hips)"""
        _, delta = rig.solve(pose)
        return delta["shoulder_l"] @ joint, delta["hips"] @ centre

    def hand(pelvis):
        """The wrist of an arm that goes on in the line of the trunk, in the pike."""
        shoulder, hips = trunk(body(pelvis, *pike))
        along = shoulder - hips
        along.x = 0.0
        return shoulder + reach * along.normalized()

    pelvis_pike = bisect(lambda p: hand(p).z - PALM, 100.0, 165.0)
    place = hand(pelvis_pike)
    wrists = {side: Vector((sx * (place.x + wide), place.y, PALM)) for side, sx in SIDES}
    pelvis_lowest = bisect(lambda p: trunk(body(p, *lowest))[0].z - (fig["lie"]["chest"] + 0.08), 85.0, 150.0)
    pelvis_front = bisect(lambda p: (trunk(body(p, *front))[0] - wrists["l"]).length - held * arm, 40.0, 95.0)
    keys = ((pelvis_pike,) + pike, (pelvis_lowest,) + lowest, (pelvis_front,) + front)

    def through(u):
        """Each number through its three values: at u = 0, 0.5 and 1."""
        return [a + (4.0 * b - 3.0 * a - c) * u + (2.0 * a - 4.0 * b + 2.0 * c) * u * u for a, b, c in zip(*keys)]

    def pose(t):
        made = body(*through(there_and_back(t, 0.02, 0.47, 0.50, 0.96)))
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (wrists[side], Vector((sx * 0.45, 1.0, 0.35)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return made

    return 120, pose


def all_fours(rig):
    """On all fours as the bird dog has it: the hands under the shoulders, the knees under the
    hips, the toes tucked under. Returns the pose, settled where the knees put it (so a knee may
    leave the floor), the angle the lower legs lie at, and a function that gives a pose its arms."""
    fig = rig.fig
    knee_up, held = 0.055, 0.975     # the knee joint above the floor; of the arm's length, resting on the hand

    def body(pitch, shin):
        rot = {"hips": W(rx(pitch)), "neck": L(rx(-7.0)), "head": L(rx(-5.0))}
        for side, _ in SIDES:
            rot[f"thigh_{side}"] = W(Matrix.Identity(3))
            rot[f"shin_{side}"] = W(rx(shin))
            rot[f"foot_{side}"] = W(rx(90.0))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        knee = rig.head["shin_l"]
        return {"rot": rot, "plant": ("thigh_l", knee, (knee.x, 0.30, knee_up))}

    ball = rig.ball(1.0)
    shin = bisect(lambda a: rig.at(body(90.0, a), "foot_l", ball).z - ball.z, 90.0, 125.0)
    pitch = bisect(lambda p: rig.at(body(p, shin), "shoulder_l", rig.head["upper_arm_l"]).z
                   - (PALM + held * rig.arm_len), 60.0, 110.0)
    base = rig.settled(body(pitch, shin))
    _, at = rig.solve(base)
    wrists = {side: at[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"] - Vector((0.0, 0.0, held * rig.arm_len))
              for side, _ in SIDES}

    def with_arms(pose, breath):
        rot, arms = dict(pose["rot"]), {}
        # a breath, so that what is held is held by somebody alive: the hands stay, the elbows give
        rot["spine"], rot["chest"], rot["head"] = L(rx(-1.0 * breath)), L(rx(-1.0 * breath)), L(rx(-5.0 + 1.5 * breath))
        for side, sx in SIDES:
            arms[side] = (wrists[side], Vector((sx, 0.9, -0.25)))
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return {**pose, "rot": rot, "arms": arms}

    return base, shin, with_arms


def donkey_kicks(rig):
    """Donkey kicks as the source card has them, the left leg (the page mirrors the other
    side): on hands and knees, the leg kicks back and up, the knee straightening, until it is
    straight behind at the height of the hip; then the knee and the hip bend and the knee comes
    in under the chest; and again with the same leg. The back does not arch: the trunk stays
    where it is, only the head follows the knee a little."""
    base, _, with_arms = all_fours(rig)
    behind, straight = 86.0, 3.0     # degrees: the thigh from straight down, backwards; the knee, all but straight
    tucked, folded = -48.0, 135.0    # the thigh forward under the chest; the knee bent there

    def pose(t):
        kick = there_and_back(t, 0.03, 0.44, 0.52, 0.95)     # 0: the knee at the chest, 1: the leg out behind
        made = with_arms(base, 0.0)
        rot = made["rot"]
        rot["head"] = L(rx(-5.0 + 7.0 * (1.0 - kick)))
        thigh = lerp(tucked, behind, kick)
        rot["thigh_l"] = W(rx(thigh))
        # the knee opens after the thigh has started back, slowly at first: the knee passes the floor still
        # bent and the heel goes back and up all the way, it does not slide out along the floor and then rise
        rot["shin_l"] = W(rx(thigh + lerp(folded, straight, max(0.0, (kick - 0.2) / 0.8) ** 1.5)))
        rot["foot_l"] = L(rx(lerp(70.0, 40.0, kick)))      # the toes point away, the heel leads the kick
        rot.pop("toe_l", None)
        return made

    return 60, pose


def fire_hydrant(rig):
    """Fire hydrant (the card's "dirty dogs"), the left leg (the page mirrors the other side): on
    hands and knees, the leg lifts out to the side with the knee kept bent, to the height of the
    hip, and comes down again. The leg turns as one piece about the line of the trunk; the trunk
    does not move."""
    base, shin, with_arms = all_fours(rig)
    top = 76.0                   # degrees the thigh comes out by

    def pose(t):
        up = there_and_back(t, 0.05, 0.42, 0.52, 0.92)
        out = ry(-top * up)
        made = with_arms(base, math.sin(2.0 * math.pi * t))
        rot = made["rot"]
        rot["thigh_l"] = W(out)
        rot["shin_l"] = W(out @ rx(shin))
        rot["foot_l"] = L(rx((90.0 - shin) * (1.0 - sstep(0.0, 0.5, up))))
        rot["toe_l"] = B(Matrix.Identity(3), 1.0 - sstep(0.0, 0.3, up))
        return made

    return 66, pose


def on_the_side(rig):
    """Lying on the left side as the side crunch has it: the legs straight and together, the
    lower shoulder and the lower ankle just off the floor, the upper ankle on the lower one.
    Returns two functions. The first gives the pose with the upper body and both legs `up` (0 to
    1) of the way the side crunch lifts them and the upper leg `raised` more degrees on top of
    that; the second lays the lower hand on the chest in a pose so made."""
    fig = rig.fig
    sy, sz = fig["shoulder"][1], fig["shoulder"][2]
    half = fig["hip_x"] + 0.075      # from the middle of the pelvis to the side it lies on
    bend, lift = 26.0, 13.0          # degrees: the trunk bends sideways by this; the legs come up by this
    shoulder_up, ankle_up, apart = 0.06, 0.04, 0.085     # the lower shoulder and ankle joints above the floor; ankle over ankle
    side = Vector((half, 0.0, fig["hip_z"]))             # what the pelvis lies on

    def body(lying, up, low, high, raised=0.0):
        # sideways towards the figure's right is up: the trunk by ry(-), the legs by ry(+)
        trunk = lying + bend * up
        rot = {"hips": W(ry(90.0)),      # on the left side, facing the front, the head to the figure's left
               "spine": L(ry(-0.45 * trunk)), "chest": L(ry(-0.55 * trunk)), "neck": L(ry(10.0 - 18.0 * up)),
               "thigh_l": L(ry(low + lift * up) @ rx(-5.0)), "thigh_r": L(ry(high + lift * up + raised) @ rx(-5.0))}
        for leg, _ in SIDES:
            rot[f"shin_{leg}"] = L(rx(4.0))
            rot[f"foot_{leg}"] = L(rx(25.0))
        return {"rot": rot, "plant": ("hips", side, (0.0, 0.0, 0.0))}

    # lying: the lower shoulder and the lower ankle on the floor, the upper ankle on the lower one
    lying = bisect(lambda a: rig.at(body(a, 0.0, 0.0, 0.0), "shoulder_l", rig.head["upper_arm_l"]).z - shoulder_up,
                   -25.0, 25.0)
    low = bisect(lambda a: rig.at(body(lying, 0.0, a, 0.0), "shin_l", rig.head["foot_l"]).z - ankle_up, -20.0, 20.0)
    high = bisect(lambda a: rig.at(body(lying, 0.0, low, a), "shin_r", rig.head["foot_r"]).z - (ankle_up + apart),
                  -30.0, 20.0)

    def lower_hand(made, delta):
        """The lower hand lies on the chest, towards the upper shoulder; its elbow in front of the body."""
        chest = delta["chest"].to_3x3()
        across = Vector((-0.04, sy - fig["lie"]["chest"] - 0.025, sz - 0.09))
        made.setdefault("arms", {})["l"] = (delta["chest"] @ across, chest @ Vector((-0.2, -1.0, -0.5)))
        made["rot"]["hand_l"] = W(chest @ hand_flat(fig, 1.0, (-1.0, 0.0, 0.45), (0.0, 1.0, 0.0)))

    return (lambda up, raised=0.0: body(lying, up, low, high, raised)), lower_hand


def straight_leg_kickback(rig):
    """Straight-leg kickback, the left leg (the page mirrors the other side): on hands and
    knees with the leg stretched out behind, its toes on the floor. The straight leg rises to
    a little above the hip and comes down until the toes touch again. The trunk does not move
    and the back does not arch."""
    base, _, with_arms = all_fours(rig)
    top = 98.0                   # degrees: the leg from straight down, backwards, at its highest
    flexed, eased = 22.0, 10.0   # the ankle: with the toes on the floor, and at the top, the heel leading

    def body(angle, up, breath):
        made = with_arms(base, breath)
        rot = made["rot"]
        rot["thigh_l"] = W(rx(angle))
        rot["shin_l"] = W(rx(angle + 3.0))       # a knee that is straight, not locked
        rot["foot_l"] = L(rx(lerp(flexed, eased, up)))
        rot["toe_l"] = B(Matrix.Identity(3), 1.0 - sstep(0.0, 0.3, up))
        return made

    ball = rig.ball(1.0)
    low = bisect(lambda a: rig.at(body(a, 0.0, 0.0), "foot_l", ball).z - ball.z, 40.0, 88.0)

    def pose(t):
        up = there_and_back(t, 0.04, 0.40, 0.52, 0.92)
        return body(lerp(low, top, up), up, math.sin(2.0 * math.pi * t))

    return 60, pose


def side_crunch(rig):
    """Side crunch as the source card has it, lying on the left side (the page mirrors the
    other): the legs straight and together, the lower arm across the chest, the upper arm along
    the body. The upper body and both feet come off the floor together while the upper hand
    slides down the thigh, and they go back down. The pelvis lies still: the trunk bends
    sideways at the waist and the legs lift from the hips."""
    fig = rig.fig
    arm = rig.arm_len
    held = 0.95                      # of the arm's length: the upper arm along the body
    body, lower_hand = on_the_side(rig)

    def on_thigh(z):
        return Vector((-(fig["hip_x"] + 0.095), -0.03, z))

    def slide(up):
        """How far down the thigh the upper hand lies, with the arm at its held length."""
        _, delta = rig.solve(body(up))
        shoulder = delta["shoulder_r"] @ rig.head["upper_arm_r"]
        return bisect(lambda z: (delta["thigh_r"] @ on_thigh(z) - shoulder).length - held * arm,
                      fig["hip_z"] - 0.35, fig["hip_z"] + 0.25)

    hand_low, hand_high = slide(0.0), slide(1.0)

    def pose(t):
        up = there_and_back(t, 0.05, 0.38, 0.50, 0.90)
        made = body(up)
        _, delta = rig.solve(made)
        lower_hand(made, delta)
        made["arms"]["r"] = (delta["thigh_r"] @ on_thigh(lerp(hand_low, hand_high, up)), Vector((0.0, 1.0, 0.4)))
        return made

    return 66, pose


def side_lying_leg_raise(rig):
    """Side-lying leg raise, lying on the left side (the page mirrors the other): the body in
    one line, the lower arm across the chest, the upper hand on the hip. The upper leg rises
    sideways, straight, with the toes pointing forward, and comes down onto the lower one.
    Nothing else moves: the pelvis stands upright and does not roll back."""
    fig = rig.fig
    top = 40.0                       # degrees the upper leg comes up by
    body, lower_hand = on_the_side(rig)

    def pose(t):
        up = there_and_back(t, 0.05, 0.40, 0.50, 0.92)
        made = body(0.0, top * up)
        _, delta = rig.solve(made)
        lower_hand(made, delta)
        # the upper hand on the hip, as standing with the hands on the hips: the elbow points up and back
        pelvis = delta["hips"].to_3x3()
        grip = Vector((-(fig["hip_x"] + 0.085), -0.035, fig["hip_z"] + 0.10))
        made["arms"]["r"] = (delta["hips"] @ grip, pelvis @ Vector((-1.0, 0.55, 0.0)))
        made["rot"]["hand_r"] = W(pelvis @ hand_flat(fig, -1.0, (0.15, -0.75, -0.65), (1.0, 0.0, 0.25)))
        return made

    return 60, pose


def side_lying_quad_stretch(rig):
    """Quad stretch lying on the left side (the page mirrors the other): the body in one line,
    the lower arm across the chest, the upper hand on the hip. The upper knee bends and the
    heel comes towards the seat; the upper hand reaches back, takes the foot and draws it in a
    little further while the thigh goes back behind the line of the body; a long breath there;
    the hand lets go and the leg straightens. The trunk lies still and the back does not arch."""
    fig = rig.fig
    body, lower_hand = on_the_side(rig)
    behind = 10.0        # the thigh goes behind the line of the body by this much at the pull, degrees
    closer = 8.0         # ... and the knee bends this much more
    ankle, ball = rig.head["foot_r"], rig.ball(-1.0)
    instep = ankle.lerp(ball, 0.55) + Vector((0.0, -0.01, 0.03))      # the top of the foot, where the hand takes it

    def lain(bend, pull, hold):
        """The figure without its upper arm: the upper knee bent by `bend` degrees."""
        made = body(0.0)
        rot = made["rot"]
        rot["thigh_r"] = L(rot["thigh_r"][1] @ rx(behind * pull))
        rot["shin_r"] = L(rx(4.0 + bend))
        rot["foot_r"] = L(rx(25.0 + 10.0 * hold))
        rot["shoulder_r"] = L(rz(-12.0 * hold) @ ry(-6.0 * hold))      # the shoulder goes back and down to reach
        return made

    def grip(bend, pull):
        """The shoulder joint, and where the wrist goes for the hand to lie over the top of the foot."""
        _, at = rig.solve(lain(bend, pull, 1.0))
        point = at["foot_r"] @ instep
        shoulder = at["shoulder_r"] @ rig.head["upper_arm_r"]
        return shoulder, point - (point - shoulder).normalized() * 0.5 * fig["hand"]

    def short(bend):
        """How far the hand is from the foot, the knee bent by `bend`: before the pull or after it,
        whichever is further."""
        gaps = []
        for pull in (0.0, 1.0):
            shoulder, wrist = grip(bend + closer * pull, pull)
            gaps.append((wrist - shoulder).length)
        return max(gaps) - 0.985 * rig.arm_len

    # the knee bends as far as it takes for the hand to get to the foot
    deep = bisect(short, 70.0, 150.0)

    def pose(t):
        bent = there_and_back(t, 0.04, 0.28, 0.75, 0.96)
        # the hand sets off after the foot and gets to it just after it has come up; on the way
        # back it lets go first
        way = there_and_back(t, 0.10, 0.32, 0.72, 0.92)
        pull = there_and_back(t, 0.35, 0.46, 0.60, 0.70)
        made = lain(deep * bent + closer * pull, pull, way)
        _, delta = rig.solve(made)
        lower_hand(made, delta)
        pelvis = delta["hips"].to_3x3()
        on_hip = delta["hips"] @ Vector((-(fig["hip_x"] + 0.085), -0.035, fig["hip_z"] + 0.10))
        _, held = grip(deep + closer * pull, pull)
        # a little over the straight way there: the hand clears the seat it passes
        wrist = on_hip.lerp(held, way) + Vector((0.0, 0.03, 0.05)) * math.sin(math.pi * way)
        hint = (pelvis @ Vector((-1.0, 0.55, 0.0))).lerp(Vector((0.3, 0.4, 1.0)), way)
        made["arms"]["r"] = (wrist, hint)
        made["rot"]["hand_r"] = B(pelvis @ hand_flat(fig, -1.0, (0.15, -0.75, -0.65), (1.0, 0.0, 0.25)), 1.0 - way)
        return made

    return 150, pose


def back_extension(rig):
    """Back extension as the source card has it: lying face down with the hands behind the
    head and the elbows out to the sides. The upper body and the straight legs come off the
    floor together, a short hold, and down again; the pelvis stays on the floor. (The superman
    is the same lift with the arms stretched out past the head.)"""
    fig = rig.fig
    tall = fig["height"]
    sy, sz = fig["shoulder"][1], fig["shoulder"][2]
    belly = Vector((0.0, -fig["lie"]["front"], fig["hip_z"]))       # the front of the pelvis: what the body lies on
    breast = Vector((0.0, sy - fig["lie"]["chest"], sz - 0.14))      # and the front of the chest
    place = Vector((0.0, 0.20, 0.0))
    arch, legs_up = 28.0, 14.0                   # degrees: the back, the thighs
    instep = 0.05                                # the ankle joint above the floor with the foot lying on its instep

    def body(pitch, up, thigh):
        rot = {"hips": W(rx(pitch)),
               "spine": L(rx(-0.30 * arch * up)), "chest": L(rx(-0.40 * arch * up)),
               "neck": L(rx(-8.0 - 0.25 * arch * up)), "head": L(rx(-6.0))}
        for side, _ in SIDES:
            rot[f"thigh_{side}"] = L(rx(thigh))
            rot[f"shin_{side}"] = L(rx(3.0))
            rot[f"foot_{side}"] = L(rx(58.0))
        return {"rot": rot, "plant": ("hips", belly, place)}

    # lying: the chest on the floor and the insteps just on it
    pitch = bisect(lambda p: rig.at(body(p, 0.0, 0.0), "chest", breast).z, 60.0, 95.0)
    thigh_low = bisect(lambda a: rig.at(body(pitch, 0.0, a), "shin_l", rig.head["foot_l"]).z - instep, -25.0, 25.0)

    def pose(t):
        up = there_and_back(t, 0.05, 0.36, 0.52, 0.92)
        made = body(pitch, up, lerp(thigh_low, thigh_low + legs_up, up))
        # the hands lie on the back of the head and go where it goes; the elbows stay out, level with the shoulders
        _, delta = rig.solve(made)
        head, chest = delta["head"].to_3x3(), delta["chest"].to_3x3()
        made["arms"] = {}
        for side, sx in SIDES:
            wrist = Vector((sx * (0.045 * tall + 0.045), 0.045, 0.920 * tall - 0.01))
            made["arms"][side] = (delta["head"] @ wrist, chest @ Vector((sx, 0.3, 0.1)))
            made["rot"][f"hand_{side}"] = W(head @ hand_flat(fig, sx, (-sx, 0.15, 0.25), FORWARD))
        return made

    return 90, pose


def piked(rig, spread):
    """On the toes with the hips up and the legs straight, written from the toes up as the dive
    bomber has it. Returns a function that builds the body from the angles of the pelvis, the
    legs (from straight down, backwards), the heels and the back; one that says where the left
    shoulder and the middle of the hips are; and one that says where the wrist lies of an arm
    that goes on in the line of the trunk."""
    fig = rig.fig
    joint, centre, ball = rig.head["upper_arm_l"], Vector((0.0, 0.0, fig["hip_z"])), rig.ball(1.0)

    def body(pelvis, legs, heels, spine, chest, neck, head):
        rot = {"hips": W(rx(pelvis)), "spine": L(rx(spine)), "chest": L(rx(chest)),
               "neck": L(rx(neck)), "head": L(rx(head))}
        for side, sx in SIDES:
            rot[f"thigh_{side}"] = W(rx(legs) @ ry(-sx * spread))
            rot[f"foot_{side}"] = W(rx(heels))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        out = rig.at({"rot": rot}, "foot_l", ball).x      # where the left foot is with the hips in the middle
        return {"rot": rot, "plant": ("foot_l", ball, (out, TOE_Y, ball.z))}

    def trunk(pose):
        _, delta = rig.solve(pose)
        return delta["shoulder_l"] @ joint, delta["hips"] @ centre

    def hand(pose, reach):
        shoulder, hips = trunk(pose)
        along = shoulder - hips
        along.x = 0.0
        return shoulder + reach * along.normalized()

    return body, trunk, hand


def downward_dog(rig):
    """Downward dog, held: hands and toes on the floor, the hips high, arms and legs straight,
    the arms in one line with the trunk and the head between them. With every breath out the
    heels sink towards the floor and the hips go back and up; with every breath in they come
    back. Hands and toes stay where they are.

    The body is written from the toes up, as in the dive bomber. For three moments of the
    breath the pelvis and the lean of the legs are found that keep the straight line of trunk
    and arm on the hands; in between each angle goes through its three values in one sweep."""
    fig = rig.fig
    arm = rig.arm_len
    spread, wide, held = 5.0, 0.25 * fig["upper_arm"], 0.975
    reach = math.sqrt((held * arm) ** 2 - wide ** 2)
    body, _, hand = piked(rig, spread)
    lean = 43.0                                       # the legs from straight down with the breath in
    # the heels, the spine, the chest, the neck, the head: breathed in, breathed out
    high, sunk = (27.0, 6.0, 6.0, 5.0, 4.0), (4.0, 0.0, -2.0, 9.0, 6.0)
    middle = tuple(0.5 * (a + b) for a, b in zip(high, sunk))

    pelvis_high = bisect(lambda p: hand(body(p, lean, *high), reach).z - PALM, 100.0, 165.0)
    place = hand(body(pelvis_high, lean, *high), reach)
    wrists = {side: Vector((sx * (place.x + wide), place.y, PALM)) for side, sx in SIDES}

    def fitted(rest):
        """(the pelvis, the legs) that keep the line of trunk and arm on the hands."""
        def pelvis_for(legs):
            return bisect(lambda p: hand(body(p, legs, *rest), reach).z - PALM, 100.0, 165.0, 26)
        legs = bisect(lambda a: hand(body(pelvis_for(a), a, *rest), reach).y - place.y, lean - 14.0, lean + 10.0, 26)
        return pelvis_for(legs), legs

    keys = ((pelvis_high, lean) + high, fitted(middle) + middle, fitted(sunk) + sunk)

    def through(u):
        return [a + (4.0 * b - 3.0 * a - c) * u + (2.0 * a - 4.0 * b + 2.0 * c) * u * u for a, b, c in zip(*keys)]

    def pose(t):
        made = body(*through(0.5 - 0.5 * math.cos(2.0 * math.pi * t)))
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (wrists[side], Vector((sx * 0.45, 1.0, 0.35)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return made

    return 135, pose


def pike_push_up(rig):
    """Pike push-up: from a pike (the hips high, arms and legs straight, on the toes) the elbows
    bend and the head comes down to the floor a little in front of the hands, the hips staying
    high; the arms press the body back up into the pike.

    Hands and toes stay where they are. The pike is the dive bomber's with the feet nearer the
    hands; for the bottom the pelvis and the lean of the legs are found that bring the shoulders
    down to a little behind the hands, which puts the head just above the floor in front of them.
    The elbows go out to the sides."""
    fig = rig.fig
    arm = rig.arm_len
    spread, wide, held = 5.0, 0.32 * fig["upper_arm"], 0.975
    reach = math.sqrt((held * arm) ** 2 - wide ** 2)
    body, trunk, hand = piked(rig, spread)
    behind, above = 0.22 * arm, 0.57 * arm     # the shoulders behind the hands and above them, at the bottom
    # the legs from straight down, the heels, the spine, the chest, the neck, the head: in the pike
    top = (39.0, 24.0, 4.0, 4.0, 6.0, 4.0)
    rest = (33.0, 2.0, 2.0, -3.0, -4.0)   # the same without the legs, at the bottom

    pelvis_top = bisect(lambda p: hand(body(p, *top), reach).z - PALM, 100.0, 165.0)
    place = hand(body(pelvis_top, *top), reach)
    wrists = {side: Vector((sx * (place.x + wide), place.y, PALM)) for side, sx in SIDES}

    def shoulder(pelvis, legs):
        return trunk(body(pelvis, legs, *rest))[0]

    def legs_for(pelvis):
        return bisect(lambda a: shoulder(pelvis, a).z - (PALM + above), top[0] - 6.0, 75.0, 26)

    pelvis_low = bisect(lambda p: shoulder(p, legs_for(p)).y - (place.y + behind), pelvis_top - 25.0, 172.0, 26)
    high, low = (pelvis_top,) + top, (pelvis_low, legs_for(pelvis_low)) + rest

    def pose(t):
        down = there_and_back(t, 0.03, 0.42, 0.47, 0.86)
        made = body(*[lerp(a, b, down) for a, b in zip(high, low)])
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (wrists[side], Vector((sx * 0.8, 1.0, 0.25)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return made

    return 60, pose


def cat_cow(rig):
    """Cat-cow: on hands and knees. With the breath out the back rounds up towards the ceiling,
    the tail tucks under and the head hangs (the cat); with the breath in the belly sinks, the
    tail and the head come up (the cow). Hands and knees stay where they are and the arms stay
    straight: for every moment the pelvis is found that keeps the shoulders an arm's length
    above the hands."""
    fig = rig.fig
    base, _, with_arms = all_fours(rig)
    held = 0.975
    still = with_arms(base, 0.0)
    wrists = {side: still["arms"][side][0] for side, _ in SIDES}
    knee = rig.head["shin_l"]
    knee_at = rig.at(base, "thigh_l", knee)
    joint = rig.head["upper_arm_l"]
    # the spine and the chest (each), the neck, the head: the cat, the cow
    cat, cow = (23.0, 26.0, 20.0), (-13.0, -26.0, -16.0)

    def body(pelvis, bend, neck, head):
        rot = dict(base["rot"])
        rot.update({"hips": W(rx(pelvis)), "spine": L(rx(bend)), "chest": L(rx(bend)),
                    "neck": L(rx(neck)), "head": L(rx(head))})
        return {"rot": rot, "plant": ("thigh_l", knee, knee_at)}

    def pose(t):
        swing = math.sin(2.0 * math.pi * t)
        share = 0.5 + 0.5 * swing * (1.5 - 0.5 * swing * swing)      # 1: the cat, 0: the cow; it lingers at both
        bend, neck, head = (lerp(b, a, share) for a, b in zip(cat, cow))
        pelvis = bisect(lambda p: (rig.at(body(p, bend, neck, head), "shoulder_l", joint) - wrists["l"]).length
                        - held * rig.arm_len, 25.0, 125.0, 30)
        made = body(pelvis, bend, neck, head)
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (wrists[side], Vector((sx, 0.9, -0.25)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return made

    return 120, pose


def childs_pose(rig):
    """Child's pose, held: kneeling with the seat on the heels and the insteps on the floor, the
    trunk folded forward over the thighs, the forehead on the floor and the arms stretched out
    in front, palms down. Only the breath moves: the back rises and sinks, the forehead and the
    hands stay where they are."""
    fig = rig.fig
    arm, tall = rig.arm_len, fig["height"]
    knee_up, instep = 0.055, 0.05         # the knee joint and the ankle joint above the floor
    fold = 28.0                           # degrees between the thigh and the lower leg
    rounded = 13.0                        # the spine and the chest, each
    wide, held = 0.02, 0.975
    knee, joint = rig.head["shin_l"], rig.head["upper_arm_l"]
    brow = Vector((0.0, fig["spine"]["head"][0] - 0.054 * tall, fig["spine"]["top"][1] - 0.050 * tall))
    lie = 90.0 - math.degrees(math.asin((knee_up - instep) / rig.shin_len))

    def body(pelvis, breath):
        rot = {"hips": W(rx(pelvis)), "spine": L(rx(rounded + 1.6 * breath)), "chest": L(rx(rounded + 1.6 * breath)),
               "neck": L(rx(6.0)), "head": L(rx(4.0))}
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(ry(-sx * 18.0))
            rot[f"thigh_{side}"] = W(rx(fold - 90.0))
            rot[f"shin_{side}"] = W(rx(lie))
            rot[f"foot_{side}"] = L(rx(68.0))
        return {"rot": rot, "plant": ("thigh_l", knee, (knee.x, 0.10, knee_up))}

    def folded(breath):
        pelvis = bisect(lambda p: rig.at(body(p, breath), "head", brow).z - 0.004, 60.0, 130.0, 30)
        return body(pelvis, breath)

    shoulder = rig.at(folded(0.0), "shoulder_l", joint)
    ahead = math.sqrt((held * arm) ** 2 - (shoulder.z - PALM) ** 2 - wide ** 2)
    wrists = {side: Vector((sx * (shoulder.x + wide), shoulder.y - ahead, PALM)) for side, sx in SIDES}

    def pose(t):
        made = folded(math.sin(2.0 * math.pi * t))
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (wrists[side], Vector((sx, 0.0, 0.45)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return made

    return 135, pose


def cobra(rig):
    """Cobra: lying face down with the hands on the floor by the shoulders and the elbows close
    to the ribs. The arms press the chest up and the back arches while the pelvis and the legs
    stay on the floor, the elbows still a little bent at the top; a breath there, and slowly
    down again. The hands stay where they are."""
    fig = rig.fig
    sy, sz = fig["shoulder"][1], fig["shoulder"][2]
    belly = Vector((0.0, -fig["lie"]["front"], fig["hip_z"]))       # the front of the pelvis: what the body lies on
    breast = Vector((0.0, sy - fig["lie"]["chest"], sz - 0.14))      # and the front of the chest
    centre, joint = Vector((0.0, 0.0, fig["hip_z"])), rig.head["upper_arm_l"]
    place = Vector((0.0, 0.20, 0.0))
    instep = 0.05                    # the ankle joint above the floor with the foot lying on its instep
    rock, arch = 6.0, 27.0           # degrees: the pelvis rolls back by this much; the spine and the chest, each
    out, ahead = 0.03, 0.03          # the hands outside the shoulders and in front of them, lying

    def lying_down(pitch, thigh):
        rot = {"hips": W(rx(pitch))}
        for side, _ in SIDES:
            rot[f"thigh_{side}"] = L(rx(thigh))
            rot[f"shin_{side}"] = L(rx(3.0))
        return {"rot": rot, "plant": ("hips", belly, place)}

    # lying: the chest on the floor and the insteps just on it
    pitch = bisect(lambda p: rig.at(lying_down(p, 0.0), "chest", breast).z, 60.0, 95.0)
    thigh_low = bisect(lambda a: rig.at(lying_down(pitch, a), "shin_l", rig.head["foot_l"]).z - instep, -25.0, 25.0)
    hips_at = rig.at(lying_down(pitch, thigh_low), "hips", centre)

    def body(up, breath):
        # the pelvis rolls about the hip joints, so the legs lie still
        rot = {"hips": W(rx(pitch - rock * up)),
               "spine": L(rx(-arch * up - 0.8 * breath)), "chest": L(rx(-arch * up - 0.8 * breath)),
               "neck": L(rx(-8.0 - 6.0 * up)), "head": L(rx(-6.0 - 6.0 * up))}
        for side, _ in SIDES:
            rot[f"thigh_{side}"] = W(rx(pitch + thigh_low))
            rot[f"shin_{side}"] = L(rx(3.0))
            rot[f"foot_{side}"] = L(rx(58.0))
        return {"rot": rot, "plant": ("hips", centre, hips_at)}

    flat = rig.at(body(0.0, 0.0), "shoulder_l", joint)
    wrists = {side: Vector((sx * (flat.x + out), flat.y - ahead, PALM)) for side, sx in SIDES}

    def pose(t):
        up = there_and_back(t, 0.05, 0.33, 0.66, 0.93)
        held = sstep(0.33, 0.40, t) * (1.0 - sstep(0.59, 0.66, t))
        made = body(up, held * math.sin(2.0 * math.pi * (t - 0.33) / 0.33))
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (wrists[side], Vector((sx * 0.3, 1.0, 0.7)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return made

    return 150, pose


def seated_forward_fold(rig):
    """Seated forward fold: sitting with the legs straight out in front and the toes up, the
    hands on the thighs. The trunk folds forward from the hips over the legs and the hands slide
    down the shins towards the feet, the arms straight; a breath there, and back up to sitting
    tall. The seat and the legs stay where they are."""
    fig = rig.fig
    thigh, shin, arm = rig.thigh_len, rig.shin_len, rig.arm_len
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    # the joints above the floor, sitting: under the seat, behind the calf, behind the heel
    seat_up, knee_up, heel_up = 0.086, 0.21 * shin, 0.32 * abs(fig["toe_tip"][0])
    place = Vector((0.0, 0.30, seat_up))
    lean, bend = 34.0, 17.0          # degrees at the deepest: the pelvis forward; the spine and the chest, each
    held = 0.96                      # of the arm's length
    slope_thigh = math.degrees(math.asin((seat_up - knee_up) / thigh))
    slope_shin = math.degrees(math.asin((knee_up - heel_up) / shin))

    def body(fold):
        rot = {"hips": W(rx(lean * fold)), "spine": L(rx(2.0 + bend * fold)), "chest": L(rx(2.0 + bend * fold)),
               "neck": L(rx(9.0 * fold)), "head": L(rx(7.0 * fold))}
        for side, _ in SIDES:
            rot[f"thigh_{side}"] = W(rx(slope_thigh - 90.0))
            rot[f"shin_{side}"] = W(rx(slope_shin - 90.0))
            rot[f"foot_{side}"] = L(rx(14.0))
        return {"rot": rot, "plant": ("hips", centre, place)}

    # the top of the leg, where a hand lies on it: over the hip, the knee and the ankle
    _, at = rig.solve(body(0.0))
    knee, ankle = at["thigh_l"] @ rig.head["shin_l"], at["shin_l"] @ rig.head["foot_l"]
    line = [Vector((0.0, place.y - 0.10, seat_up + 0.105)), Vector((0.0, knee.y, knee.z + 0.070)),
            Vector((0.0, ankle.y + 0.04, ankle.z + 0.060))]
    lengths = [(line[1] - line[0]).length, (line[2] - line[1]).length]

    def on_leg(s, x):
        """The point `s` metres down the top of the leg from the hip."""
        if s < lengths[0]:
            p = line[0].lerp(line[1], s / lengths[0])
        else:
            p = line[1].lerp(line[2], min(1.0, (s - lengths[0]) / lengths[1]))
        return Vector((x, p.y, p.z))

    def beyond(s, x, shoulder):
        """How much further than a straight arm that point of the leg is from the shoulder."""
        return (on_leg(s, x) - shoulder).length - held * arm

    far = lengths[0] + lengths[1]

    def pose(t):
        fold = there_and_back(t, 0.06, 0.38, 0.68, 0.94)
        settled = sstep(0.38, 0.45, t) * (1.0 - sstep(0.61, 0.68, t))
        made = body(fold + 0.035 * settled * math.sin(2.0 * math.pi * (t - 0.38) / 0.30))
        _, delta = rig.solve(made)
        made["arms"] = {}
        for side, sx in SIDES:
            shoulder = delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"]
            x = sx * fig["hip_x"]
            # the hand lies on the leg where a straight arm reaches it, and no further than the ankle
            reached = far if beyond(far, x, shoulder) < 0.0 else bisect(lambda s: beyond(s, x, shoulder), 0.0, far, 30)
            made["arms"][side] = (on_leg(reached, x), Vector((sx, 0.3, 0.5)))
            made["rot"][f"hand_{side}"] = B(hand_flat(fig, sx, FORWARD, DOWN), 0.85)
        return made

    return 150, pose


def butterfly_stretch(rig):
    """Butterfly stretch: sitting tall with the knees bent and fallen out to the sides, the
    soles of the feet together and drawn in, the hands holding the ankles. The knees sink
    towards the floor and the trunk leans a little forward over the feet; a breath there, and
    the knees come up again. The seat and the feet stay where they are."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    place = Vector((0.0, 0.22, 0.086))           # the hip joints, sitting
    turned = math.radians(70.0)                  # how far each sole is turned to face the other
    drawn = 0.36 * leg                           # the ankles in front of the hip joints
    high, low = 40.0, 13.0                       # the knees above the floor, degrees about the line from hip to ankle
    upright, deeper = 4.0, 9.0                   # the pelvis forward, degrees: sitting tall at the least; more in the stretch

    def ankle(sx):
        """The ankle of a foot that lies on its outer edge, the sole at the middle line."""
        return Vector((sx * (fig["ankle_z"] * math.sin(turned) + 0.004), place.y - drawn,
                       0.045 + fig["ankle_z"] * math.cos(turned)))

    def grip(sx):
        return ankle(sx) + Vector((sx * 0.030, 0.035, 0.070))

    def body(lean, knees):
        # the lean comes from the hips: the back stays long and the head up
        rot = {"hips": W(rx(lean)), "spine": L(rx(1.0 + 0.10 * lean)), "chest": L(rx(1.0 + 0.10 * lean)),
               "neck": L(rx(-0.30 * lean)), "head": L(rx(-0.25 * lean))}
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(ry(sx * math.degrees(turned)))
            legs[side] = (ankle(sx), Vector((sx * math.cos(math.radians(knees)), 0.0, math.sin(math.radians(knees)))))
        return {"rot": rot, "legs": legs, "plant": ("hips", centre, place)}

    def beyond(lean):
        shoulder = rig.at(body(lean, high), "shoulder_l", rig.head["upper_arm_l"])
        return (grip(1.0) - shoulder).length - 0.97 * rig.arm_len

    # sitting as tall as lets the hands hold the ankles
    tall = upright if beyond(upright) < 0.0 else bisect(beyond, upright, 45.0)

    def pose(t):
        into = there_and_back(t, 0.06, 0.36, 0.68, 0.94)
        settled = sstep(0.36, 0.43, t) * (1.0 - sstep(0.61, 0.68, t))
        breath = settled * math.sin(2.0 * math.pi * (t - 0.36) / 0.32)
        made = body(tall + deeper * into + 0.8 * breath, lerp(high, low, into) - 1.5 * breath)
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (grip(sx), Vector((sx, 0.35, 0.25)))
            made["rot"][f"hand_{side}"] = B(hand_flat(fig, sx, (-sx * 0.5, -0.6, -0.6), (-sx * 0.3, 0.2, -1.0)), 0.85)
        return made

    return 150, pose


def russian_twists(rig, apart=0.03, raised=0.0, closed=0.0):
    """Russian twists: sitting with the knees bent and the feet on the floor, the trunk leaning
    back with the back straight and the hands together in front of the belly. The shoulders turn
    to one side and to the other, and the hands go round with them to beside the hip; the seat
    and the legs stay where they are. `apart` is how far either wrist is from the middle: the
    hands together, or with something between them; then `raised` holds them that much higher,
    clear of the thighs, and `closed` bends the fingers round what they hold (`fists`)."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    seat_up = 0.070                               # the hip joints above the floor, sitting back
    place = Vector((0.0, 0.25, seat_up))
    recline = 36.0
    sy, sz = fig["shoulder"][1], fig["shoulder"][2]
    # where the hands are held, as the chest carries them: in front of the belly
    grip = Vector((0.0, sy - 0.50 * rig.arm_len, sz - 0.58 * rig.arm_len + raised))

    def pose(t):
        swing = math.sin(2.0 * math.pi * t)
        turn = swing * (1.5 - 0.5 * swing * swing)          # -1 to 1, lingering at both ends
        rot = {"hips": W(rx(-recline)),
               "spine": L(rx(5.0) @ rz(19.0 * turn)), "chest": L(rx(5.0) @ rz(27.0 * turn)),
               "neck": L(rx(10.0) @ rz(8.0 * turn)), "head": L(rx(8.0) @ rz(8.0 * turn))}
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(Matrix.Identity(3))
            legs[side] = (Vector((sx * 1.1 * fig["hip_x"], place.y - 0.64 * leg, fig["ankle_z"])),
                          Vector((sx * 0.1, 0.0, 1.0)))
        made = {"rot": rot, "legs": legs, "plant": ("hips", centre, place)}
        _, delta = rig.solve(made)
        chest = delta["chest"].to_3x3()
        made["arms"] = {}
        # the hands sink a little as they come round to the side
        low = Vector((0.0, 0.04, -0.07)) * abs(turn)
        for side, sx in SIDES:
            made["arms"][side] = (delta["chest"] @ (grip + low + Vector((sx * apart, 0.0, 0.0))),
                                  chest @ Vector((sx, 0.3, -0.5)))
            rot[f"hand_{side}"] = W(chest @ hand_flat(fig, sx, (0.0, -1.0, -0.25), (-sx, 0.0, 0.0)))
        if closed:
            fists(rig, rot, closed)
        return made

    return 66, pose


def hip_flexor_stretch(rig):
    """Hip flexor stretch, the left hip (the page mirrors the other side): kneeling on the left
    knee with the right foot flat on the floor well in front and the hands on the hips. The hips
    go forward and down until the left thigh slopes back from the hip and the right shin stands
    upright, the trunk staying upright; a breath there, and back up to kneeling tall. The knee
    and the front foot stay where they are."""
    fig = rig.fig
    thigh, shin = rig.thigh_len, rig.shin_len
    knee_up, instep = 0.055, 0.05     # the knee joint and the ankle joint of the kneeling leg above the floor
    tall, deep = 4.0, 29.0            # degrees the kneeling thigh slopes back by: kneeling tall, in the stretch
    knee = rig.head["shin_l"]
    lie = 90.0 - math.degrees(math.asin((knee_up - instep) / shin))
    knee_at = Vector((knee.x, 0.22, knee_up))
    # the front foot stands where its shin is upright at the deepest
    hips_deep = knee_up + thigh * math.cos(math.radians(deep))
    stride = thigh * math.sin(math.radians(deep)) + math.sqrt(thigh ** 2 - (fig["ankle_z"] + shin - hips_deep) ** 2)
    foot_at = Vector((-1.05 * fig["hip_x"], knee_at.y - stride, fig["ankle_z"]))

    def pose(t):
        into = there_and_back(t, 0.06, 0.36, 0.68, 0.94)
        settled = sstep(0.36, 0.43, t) * (1.0 - sstep(0.61, 0.68, t))
        breath = settled * math.sin(2.0 * math.pi * (t - 0.36) / 0.32)
        slope = lerp(tall, deep, into) + 1.2 * breath
        rot = {"hips": W(rx(-4.0 * into)), "spine": L(rx(-2.0 * into)), "chest": L(rx(-2.0 * into - 1.0 * breath)),
               "neck": L(rx(3.0 * into)), "head": L(rx(2.0 * into)),
               "thigh_l": W(rx(slope)), "shin_l": W(rx(lie)), "foot_l": L(rx(68.0)),
               "foot_r": W(Matrix.Identity(3))}
        legs = {"r": (foot_at, Vector((-0.08, -1.0, 0.4)))}
        return hands_on_hips(rig, {"rot": rot, "legs": legs, "plant": ("thigh_l", knee, knee_at)})

    return 150, pose


def skater_jumps(rig):
    """Skater jumps: a bound sideways from one foot onto the other, landing on a bent knee with
    the trunk leaning forward; the free leg swings across behind the standing one, its foot off
    the floor, and the arms swing across the body, the one opposite the standing leg in front.
    And the same back the other way.

    The hips go from side to side and are lowest over the standing foot, highest half way
    across. A foot stands still from the moment it lands until it pushes off; in between it
    goes behind the other leg and out again, and while the hips are further from where it is
    going than the leg is long, it trails after them at the leg's length."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    arm_out = fig["arm_angle"]
    centre = Vector((0.0, 0.0, fig["hip_z"]))
    half = 0.46 * leg                  # a foot lands this far from the middle
    sway = half - fig["hip_x"] - 0.02  # the hips go this far either side: the standing hip all but over its foot
    sit = 0.08 * leg                   # and this far back, at the lowest
    bent, straight = 0.80, 0.985       # of the leg's length: the standing leg at the lowest; a leg at its longest
    high = fig["hip_z"] - 0.005        # the hips half way across: the body stays low
    low = fig["ankle_z"] + math.sqrt((bent * leg) ** 2 - sit ** 2 - 0.02 ** 2)
    # of a foot's own cycle: it lands, it pushes off, it is behind the other leg, it starts out again
    lands, leaves, behind, out = 0.10, 0.40, 0.72, 0.80
    push, touch = 26.0, 16.0           # degrees the heel is up as the foot pushes off, and as it lands

    def standing(sx, lift):
        return on_ball(rig, sx, lift) + Vector((sx * (half - fig["hip_x"]), 0.0, 0.0))

    def foot(u, sx):
        """(the ankle, how far the heel is up, how far behind the other leg the foot is, whether it
        stands) for the foot of this side, `u` through its own cycle: it stands around a quarter."""
        crossed = Vector((-sx * (half + 0.15 * leg), 0.36 * leg, fig["ankle_z"] + 0.15 * leg))
        if lands <= u < leaves:
            lift = push * sstep(leaves - 0.08, leaves, u) + touch * (1.0 - sstep(lands, lands + 0.06, u))
            return standing(sx, lift), lift, 0.0, True
        if leaves <= u < behind:
            e = ease((u - leaves) / (behind - leaves)) ** 1.5       # it trails behind the hips at first
            return (standing(sx, push).lerp(crossed, e) + Vector((0.0, 0.0, 0.05 * leg * math.sin(math.pi * e))),
                    lerp(push, 42.0, e), e, False)
        if behind <= u < out:
            return crossed, 42.0, 1.0, False
        e = 1.0 - (1.0 - ease(((u - out) % 1.0) / (1.0 + lands - out))) ** 1.5      # and leads them out to the side
        return (crossed.lerp(standing(sx, touch), e) + Vector((0.0, 0.0, 0.07 * leg * math.sin(math.pi * e))),
                lerp(42.0, touch, e), 1.0 - e, False)

    def pose(t):
        side = math.sin(2.0 * math.pi * t)                   # 1: over the left foot, -1: over the right
        deep = 0.5 - 0.5 * math.cos(4.0 * math.pi * t)       # 1 over either foot, 0 half way across
        lean = 18.0 + 18.0 * deep
        rot = {"hips": W(ry(5.0 * side) @ rz(9.0 * side) @ rx(0.5 * lean)),
               "spine": L(rx(0.25 * lean)), "chest": L(rx(0.25 * lean) @ rz(6.0 * side)),
               "neck": L(rx(-0.25 * lean) @ rz(-7.0 * side)), "head": L(rx(-0.20 * lean) @ rz(-6.0 * side))}
        for name, sx in SIDES:
            own = side * sx                                  # 1: standing on the leg of this arm's side
            ahead = sstep(0.0, 1.0, -own)
            rot[f"upper_arm_{name}"] = W(rz(-sx * 34.0 * ahead) @ rx(-5.0 + 38.0 * own) @ ry(sx * (arm_out - 9.0)))
            rot[f"forearm_{name}"] = L(about(arm_side_axis(fig, sx), -(35.0 + 30.0 * ahead)))
        made = {"rot": rot, "plant": ("hips", centre, Vector((sway * side, sit * deep, lerp(high, low, deep))))}
        _, delta = rig.solve(made)
        legs = {}
        for name, sx in SIDES:
            ankle, lift, across, stands = foot(t if name == "l" else (t + 0.5) % 1.0, sx)
            hip = delta["hips"] @ rig.head[f"thigh_{name}"]
            if not stands and (ankle - hip).length > straight * leg:
                ankle = hip + (ankle - hip).normalized() * (straight * leg)
            # the toes lie flat while the ball of the foot is on the floor and go with the foot once it is off
            ball = ankle + rx(lift) @ (rig.ball(sx) - rig.ankle(sx))
            rot[f"foot_{name}"] = W(rx(lift))
            rot[f"toe_{name}"] = B(Matrix.Identity(3), 1.0 - 0.7 * sstep(0.02, 0.09, ball.z - rig.ball(sx).z))
            # the knee of the leg that goes behind points down, under the standing leg
            legs[name] = (ankle, Vector((sx * 0.15, -1.0, 0.0)).lerp(Vector((0.0, -0.15, -1.0)), across))
        made["legs"] = legs
        return made

    return 50, pose


def burpee_with_push_up(rig, quiet):
    """The burpee with a push-up in it, and its quiet variant. From standing down into a crouch
    with the hands on the floor; the feet go back into the top of a push-up; the chest goes down
    to just above the floor and the arms press it up; the feet come in under the hips again;
    and up. In the burpee the feet jump back and in together and the body goes straight up off
    the floor with the arms overhead. In the quiet variant nothing leaves the floor at once:
    the feet step back and in one after the other and the body stands up with the arms reaching
    overhead.

    It is made of the same pieces as the burpee without the push-up: on the hands the movement
    is written as where the shoulders are, on the feet as where the hips are. Here the hands are
    held by where they lie on the floor, not by how the arm leaves the shoulder, so they stay
    exactly where they were put while the shoulders travel over them; an arm off the floor is
    written from its shoulder, and it leaves the floor and comes back to it with what the crouch
    gives it, while the body stands still for that moment."""
    fig = rig.fig
    leg, arm = rig.thigh_len + rig.shin_len, rig.arm_len
    centre = Vector((0.0, 0.0, fig["hip_z"]))      # between the hip joints
    joint = rig.head["upper_arm_l"]                # the left shoulder joint
    stance = 1.15 * fig["hip_x"]
    heel = 32.0           # the heels come up by this much in the crouch, degrees
    fold = 0.36           # of the leg's length: from the hip to the ankle in the crouch
    curl = 8.0            # the back rounds by twice this in the crouch
    set_back = 0.10       # the shoulders are this far behind the hands in the crouch
    straight = 0.995      # of the leg's length, in the push-up
    hop = 36.0            # degrees the hips kick up by while the feet are on their way: the thighs pass through
                          # upright then, and with the hips any lower the knees are on the floor
    arc = 0.28 * leg      # how high the feet fly on the way when they jump
    step = 0.07 * leg     # and how high a foot is lifted when it steps
    lifted = 12.0         # degrees the hips come up by while the feet step: any higher, and the foot that
                          # is already behind is further away than the leg is long
    height = 0.17 * leg   # how high the feet get in the jump
    bent, give = 0.12, 0.40    # the share of the crouch in the legs at the take-off, and at the lowest of the landing

    # the push-up: its top and its bottom
    top, low, wrists, _ = press(rig, lambda pitch: straight_body(rig, pitch),
                                wide=0.30 * fig["upper_arm"], behind=0.02, clearance=0.07)

    def lying(pitch):
        """(the left shoulder, the left ankle with the leg all but straight) of a straight body."""
        _, at = rig.solve(straight_body(rig, pitch))
        hip = at["hips"] @ rig.head["thigh_l"]
        return at["shoulder_l"] @ joint, hip + straight * (at["shin_l"] @ rig.head["foot_l"] - hip)

    plank_shoulder, plank_ankle = lying(top)

    def trunk(pitch, rounded, floor):
        return {"hips": W(rx(pitch)), "spine": L(rx(rounded)), "chest": L(rx(rounded)),
                "neck": L(rx(-12.0 * floor)), "head": L(rx(-10.0 * floor))}

    # the crouch: the shoulders a little behind the hands, the hips over the heels
    wide = wrists["l"].x - plank_shoulder.x
    crouch_shoulder = Vector((plank_shoulder.x, wrists["l"].y + set_back,
                              PALM + math.sqrt((0.93 * arm) ** 2 - wide ** 2 - set_back ** 2)))
    on_toes = on_ball(rig, 1.0, heel)

    def crouched(pitch):
        return {"rot": trunk(pitch, curl, 1.0), "plant": ("shoulder_l", joint, crouch_shoulder)}

    crouch_pitch = bisect(lambda p: rig.at(crouched(p), "hips", centre).z - (on_toes.z + fold * leg), 40.0, 125.0)
    crouch_hips = rig.at(crouched(crouch_pitch), "hips", centre)
    spot = crouch_hips.y - on_toes.y               # where the figure stands: its ankles, the heels down
    stand_hips = Vector((0.0, spot, fig["hip_z"] - 0.006))
    depth = stand_hips.z - crouch_hips.z

    # an arm off the floor, from its shoulder: (length, degrees out to the side, degrees forward)
    to_floor = wrists["l"] - crouch_shoulder
    reaching = (to_floor.length, math.degrees(math.asin(to_floor.x / to_floor.length)),
                math.degrees(math.atan2(-to_floor.y, -to_floor.z)))
    hanging = (0.99 * arm, 5.0, 4.0)
    overhead = (0.99 * arm, 7.0, 172.0)

    def standing_foot(sx, lift):
        ankle = on_ball(rig, sx, lift)
        return Vector((sx * stance, ankle.y + spot, ankle.z))

    def on_feet(d, h, flight):
        """On the feet: `d` of the way down into the crouch, the feet `h` off the floor."""
        lift = heel * sstep(0.45, 1.0, d)
        rot = trunk(crouch_pitch * d * (0.4 + 0.6 * d) - 5.0 * flight, curl * d, d)
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rx(lift + 34.0 * sstep(0.0, 0.10, h)))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - sstep(0.0, 0.06, h))
            legs[side] = (standing_foot(sx, lift) + Vector((0.0, 0.0, h)), Vector((sx * 0.3, -1.0, -0.3)))
        # the hips go back on the way, as in a squat, and come over the heels at the bottom
        hips = stand_hips.lerp(crouch_hips, d) + Vector((0.0, 0.08 * leg * math.sin(math.pi * d), h))
        return {"rot": rot, "legs": legs, "plant": ("hips", centre, hips)}

    def on_floor(pose):
        """The hands where they lie."""
        rot, arms = dict(pose["rot"]), {}
        for side, sx in SIDES:
            arms[side] = (wrists[side], Vector((sx, 0.9, 0.3)))
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, FORWARD, DOWN))
        return {**pose, "rot": rot, "arms": arms}

    def on_hands(e, far, pike, lift):
        """On the hands: the body `e` of the way from the crouch to the top of the push-up, the foot
        of each side `far` of the way back to its place there and `lift` off the floor at the most
        on the way, the hips kicked up by `pike` degrees."""
        rot = trunk(lerp(crouch_pitch, top, e) + pike, curl * (1.0 - e), 1.0)
        legs = {}
        for side, sx in SIDES:
            gone = far[side]
            air = math.sin(math.pi * gone)
            there = Vector((sx * stance, plank_ankle.y, plank_ankle.z))
            legs[side] = (standing_foot(sx, heel).lerp(there, gone) + Vector((0.0, 0.0, lift * air)),
                          Vector((sx * 0.3 * (1.0 - gone), -1.0, -0.3)))
            rot[f"foot_{side}"] = W(rx(lerp(heel, top - 22.0, gone) + 25.0 * air))
            rot[f"toe_{side}"] = B(Matrix.Identity(3), 1.0 - 0.6 * air)
        return on_floor({"rot": rot, "legs": legs,
                         "plant": ("shoulder_l", joint, crouch_shoulder.lerp(plank_shoulder, e))})

    def pressing(down):
        """The push-up: `down` of the way from its top to its bottom, turning about the toes."""
        pitch = lerp(top, low, down)
        shoulder, ankle = lying(pitch)
        rot = trunk(pitch, 0.0, 1.0)
        legs = {}
        for side, sx in SIDES:
            legs[side] = (Vector((sx * stance, ankle.y, ankle.z)), Vector((0.0, -1.0, -0.3)))
            rot[f"foot_{side}"] = W(rx(pitch - 22.0))
            rot[f"toe_{side}"] = W(Matrix.Identity(3))
        return on_floor({"rot": rot, "legs": legs, "plant": ("shoulder_l", joint, shoulder)})

    def swinging(pose, length, out, forward, flat):
        """The arms off the floor. `flat` is how far the hands still lie as they do on it."""
        rot, arms = dict(pose["rot"]), {}
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(ry(-sx * 22.0 * sstep(70.0, 170.0, forward)))
        _, delta = rig.solve({**pose, "rot": rot})
        swing = rx(-forward)
        for side, sx in SIDES:
            down = Vector((sx * math.sin(math.radians(out)), 0.0, -math.cos(math.radians(out))))
            wrist = delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"] + swing @ (length * down)
            arms[side] = (wrist, (swing @ Vector((sx * 0.35, 1.0, 0.0))).lerp(Vector((sx, 0.9, 0.3)), flat))
            rot[f"hand_{side}"] = B(hand_flat(fig, sx, FORWARD, DOWN), flat)
        return {**pose, "rot": rot, "arms": arms}

    def settling(x):
        """From 0 to 1, arriving as flat as a fourth power: the legs come to their length at the end
        of it, and a knee that straightens any sharper stops within one key."""
        return 1.0 - (1.0 - ease(x)) ** 2

    def between(a, b, share):
        return tuple(lerp(x, y, share) for x, y in zip(a, b))

    def going_down(e):
        """From standing into the crouch, the arms reaching for the floor ahead of the knees."""
        length, out, forward = between(hanging, reaching, e)
        return swinging(on_feet(e, 0.0, 0.0), length, out, forward + 24.0 * math.sin(math.pi * e),
                        sstep(0.55, 1.0, e))

    both = {"l": 0.0, "r": 0.0}
    frames = 132 if quiet else 129
    # where in the cycle each stretch ends: the hands touch, the feet leave, they are behind, the chest is
    # down, it starts up, the arms are straight, the feet leave again, they are under the hips, the body starts up
    touch, back, behind, lowered, lowest, pressed, forth, under, rise = (
        f / frames for f in ((19, 21, 43, 56, 58, 71, 73, 95, 96) if quiet else (19, 21, 34, 47, 49, 62, 64, 77, 78)))

    def to_the_plank(u):
        """The feet on their way back, `u` of the way there."""
        if not quiet:      # both at once, off the floor
            e = settling(u)
            return on_hands(e, {"l": e, "r": e}, hop * math.sin(math.pi * e), arc)
        # one after the other, the hips up for as long as a knee has to pass under them
        far = {"l": ease(u / 0.56), "r": ease((u - 0.44) / 0.56)}
        return on_hands(ease(u), far, lifted * math.sin(math.pi * u) ** 0.7, step)

    def on_the_floor(t):
        """From the hands touching the floor until the body starts up."""
        if t < back:
            return on_hands(0.0, both, 0.0, 0.0)
        if t < behind:
            return to_the_plank((t - back) / (behind - back))
        if t < lowered:
            return pressing(ease((t - behind) / (lowered - behind)))
        if t < lowest:
            return pressing(1.0)
        if t < pressed:
            return pressing(1.0 - ease((t - lowest) / (pressed - lowest)))
        if t < forth:
            return pressing(0.0)
        if t < under:
            return to_the_plank((under - t) / (under - forth))
        return on_hands(0.0, both, 0.0, 0.0)

    if quiet:
        up = 116 / frames      # standing, the arms overhead

        def pose(t):
            if t < touch:
                return going_down(ease(t / touch))
            if t < rise:
                return on_the_floor(t)
            if t < up:         # standing up, the arms swinging up through the front
                e = ease((t - rise) / (up - rise))
                return swinging(on_feet(1.0 - e, 0.0, 0.0), *between(reaching, overhead, e), 1.0 - sstep(0.0, 0.6, e))
            return swinging(on_feet(0.0, 0.0, 0.0), *between(overhead, hanging, ease((t - up) / (1.0 - up))), 0.0)

        return frames, pose

    # The hips in the air, as in the jump squat: up with `speed`, pulled back by `pull`, down onto
    # the landing with the same speed; the legs finish straightening after the feet let go.
    off, land = 89 / frames, 104 / frames
    air = land - off
    slack = depth * bent
    speed = 4.0 * (height + slack) / air
    pull = 2.0 * speed / air
    unbend = 3.0 * slack / speed

    def jump(t):
        """(how deep in the crouch, how high the feet are, how far through the flight: 0, 1, 0)"""
        if t < off:
            return hermite((t - rise) / (off - rise), 1.0, bent, 0.0, -speed / depth * (off - rise)), 0.0, 0.0
        if t < land:
            since = t - off
            hips = -slack + speed * since - 0.5 * pull * since * since
            edge = min(since, land - t)
            d = bent * (1.0 - edge / unbend) ** 3 if edge < unbend else 0.0
            return d, max(0.0, hips + depth * d), 0.5 - 0.5 * math.cos(2.0 * math.pi * since / air)
        w = (t - land) / (1.0 - land)
        if w < 0.3:
            return hermite(w / 0.3, bent, give, speed / depth * 0.3 * (1.0 - land), 0.0), 0.0, 0.0
        return give * (1.0 - ease((w - 0.3) / 0.7)), 0.0, 0.0

    def pose(t):
        if t < touch:
            return going_down(ease(t / touch))
        if t < rise:
            return on_the_floor(t)
        d, h, flight = jump(t)
        highest = 0.5 * (off + land)
        if t < highest:      # the arms swing up through the front and are overhead at the top
            e = ease((t - rise) / (highest - rise))
            return swinging(on_feet(d, h, flight), *between(reaching, overhead, e), 1.0 - sstep(0.0, 0.6, e))
        e = ease((t - highest) / (1.0 - highest))
        return swinging(on_feet(d, h, flight), *between(overhead, hanging, e), 0.0)

    return frames, pose


def burpee(rig):
    """Burpee: from standing down into a crouch with the hands on the floor, the feet jump back
    into the top of a push-up, the chest goes down to just above the floor and the arms press it
    up, the feet jump in under the hips again, and the body goes straight up off the floor with
    the arms overhead."""
    return burpee_with_push_up(rig, quiet=False)


def burpee_no_jump(rig):
    """No-jump burpee, the quiet one: the same without anything leaving the floor at once. Down
    into a crouch with the hands on the floor, the feet step back one after the other into the
    top of a push-up, the push-up, the feet step in again, and the body stands up with the arms
    reaching overhead instead of jumping."""
    return burpee_with_push_up(rig, quiet=True)


# -- on the bar and on the dip bars ------------------------------------------------------------
#
# The second kind of workouts (spec 22): what a person does hanging on a bar or holding
# themselves up between two bars. The apparatus is not part of the figure: where it stands for
# this figure is worked out here, the movements hold on to it, and the model carries it beside
# the clip as a few rods (APPARATUS, `slim_glb`), for whoever draws the figure to draw.

BAR_RADIUS = 0.017    # a bar a hand closes around
POST_RADIUS = 0.026   # what the bars stand on
POINTED = 32.0        # the feet of a body that hangs: the toes down
UP = Vector((0.0, 0.0, 1.0))


def hanging(rig, lean, shoulder_yz, knees=0.0):
    """The body of someone who hangs or holds themselves up on their hands, without the arms:
    leaning back by `lean` degrees (forward when negative), the shoulder joints at the given
    depth and height, the shoulder girdle up by the share `shoulder_yz[2]` of a full reach, the
    shins folded back by `knees` degrees, the feet hanging."""
    y, z, girdle = shoulder_yz
    rot = {"hips": W(rx(-lean))}
    for side, sx in SIDES:
        rot[f"shoulder_{side}"] = L(ry(-sx * 24.0 * girdle))
        rot[f"foot_{side}"] = L(rx(POINTED))
        if knees:
            rot[f"thigh_{side}"] = W(Matrix.Identity(3))
            rot[f"shin_{side}"] = W(rx(knees))
    joint = rig.head["upper_arm_l"]
    centred = rig.at({"rot": rot}, "shoulder_l", joint)
    return {"rot": rot, "plant": ("shoulder_l", joint, (centred.x, y, z))}


def round_a_bar(rig, fingers, palm, radius=BAR_RADIUS):
    """From the wrist joint of a hand that holds a bar to the middle line of that bar, for a hand
    whose fingers start out the way `fingers` says and whose palm faces `palm`. The bar crosses
    the palm where the handle of a dumbbell does (`grip`), a thicker one that much further off
    the palm; the fingers close round it (`fists`)."""
    centre, along, inward = grip(rig, 1.0)
    held = centre - rig.head["hand_l"]
    f = Vector(fingers).normalized()
    p = Vector(palm)
    p = (p - f * p.dot(f)).normalized()
    return f * held.dot(along) + p * (held.dot(inward) + radius - HANDLE_RADIUS)


def pull_up_bar(rig):
    """Where the pull-up bar is for this figure: {wrists, hands (by side: the way the fingers
    start out, what the palm faces), bar (centre y, centre z), half its width, the shoulders of
    the hang (y, z)}. The hands hold it from behind, a little wider than the shoulders, the
    fingers over the top of it; hanging on straight arms the figure has its feet clear of the
    floor."""
    lift = 0.20                                    # how far the hang lifts the standing figure
    at_rest = rig.at({"rot": {f"shoulder_{s}": L(ry(-sx * 24.0)) for s, sx in SIDES}},
                     "shoulder_l", rig.head["upper_arm_l"])
    grip = at_rest.x + 0.085
    reach = math.sqrt((0.985 * rig.arm_len) ** 2 - (grip - at_rest.x) ** 2)
    wrist_z = at_rest.z + lift + reach
    wrists = {side: Vector((sx * grip, at_rest.y, wrist_z)) for side, sx in SIDES}
    to_bar = round_a_bar(rig, UP, FORWARD)
    return {"wrists": wrists, "hands": {side: (UP, FORWARD) for side, _ in SIDES},
            "bar": (at_rest.y + to_bar.y, wrist_z + to_bar.z),
            "half": grip + 0.26, "hang": (at_rest.y, at_rest.z + lift)}


def on_the_bar(rig, pose, bar, elbows):
    """Gives a hanging body its arms: the hands closed round the bar, the elbows the way
    `elbows` says."""
    rot, arms = dict(pose["rot"]), {}
    for side, sx in SIDES:
        arms[side] = (bar["wrists"][side], Vector((sx * elbows[0], elbows[1], elbows[2])))
        rot[f"hand_{side}"] = W(hand_flat(rig.fig, sx, *bar["hands"][side]))
    return {**pose, "rot": fists(rig, rot, radius=BAR_RADIUS), "arms": arms}


def dead_hang(rig):
    """Hang: on the bar with straight arms, the body long and still; only the breath moves."""
    bar = pull_up_bar(rig)
    y, z = bar["hang"]

    def pose(t):
        breath = math.sin(2.0 * math.pi * t)
        body = hanging(rig, 0.5 * breath, (y, z + 0.004 * breath, 1.0))
        body["rot"]["chest"] = L(rx(-1.5 * breath))
        return on_the_bar(rig, body, bar, (1.0, 0.2, -0.3))

    return 90, pose


def pull_up(rig):
    """Pull-up: from a hang on straight arms the elbows go down and out and the body rises
    until the chin is over the bar, leaning back a little to pass it; then down under control
    to straight arms."""
    bar = pull_up_bar(rig)
    y, z = bar["hang"]
    lean_top, behind = 11.0, 0.115

    def chin(height):
        made = hanging(rig, lean_top, (y + behind, height, 0.45))
        return rig.at(made, "head", rig.head["head"]).z

    over = bar["bar"][1] + BAR_RADIUS + 0.035       # the joint under the skull this far over the bar
    z_top = bisect(lambda h: chin(h) - over, z, z + 0.8)

    def pose(t):
        up = there_and_back(t, 0.04, 0.42, 0.50, 0.94)
        body = hanging(rig, lerp(0.0, lean_top, up),
                       (y + behind * up, lerp(z, z_top, up), lerp(1.0, 0.45, up)))
        body["rot"]["neck"] = L(rx(-6.0 * up))
        body["rot"]["head"] = L(rx(-8.0 * up))
        return on_the_bar(rig, body, bar, (1.0, 0.25, -0.5))

    return 75, pose


def hanging_knee_raise(rig):
    """Hanging knee raise: from a hang on straight arms the knees come up in front until the
    thighs are level, the pelvis tucking under; then the legs go down long again, without a
    swing."""
    bar = pull_up_bar(rig)
    y, z = bar["hang"]

    def pose(t):
        up = there_and_back(t, 0.05, 0.40, 0.50, 0.90)
        body = hanging(rig, 13.0 * up, (y, z, 1.0))
        rot = body["rot"]
        rot["spine"] = L(rx(7.0 * up))               # the pelvis tucks, the chest stays where it hangs
        rot["chest"] = L(rx(6.0 * up))
        for side, _ in SIDES:
            rot[f"thigh_{side}"] = W(rx(-96.0 * up))
            rot[f"shin_{side}"] = W(rx(10.0 * up))
        return on_the_bar(rig, body, bar, (1.0, 0.2, -0.3))

    return 66, pose


ON_A_BAR = 55.0       # a hand that presses down on a bar: its fingers go out and this far down round it


def dip_bars(rig):
    """Where the dip bars are for this figure: {wrists, hands (by side: the way the fingers
    start out, what the palm faces), bars (how far each is from the middle, centre z), the
    shoulders at the top (y, z)}. The heel of each hand is on its bar, the fingers go down the
    outside of it and close under it. On straight arms between the bars the figure stands off
    the floor with its shins folded back."""
    lift = 0.30
    at_rest = Vector(rig.head["upper_arm_l"])
    half = at_rest.x + 0.055
    reach = math.sqrt((0.985 * rig.arm_len) ** 2 - (half - at_rest.x) ** 2)
    wrist_z = at_rest.z + lift - reach
    wrists = {side: Vector((sx * half, at_rest.y, wrist_z)) for side, sx in SIDES}
    a = math.radians(ON_A_BAR)
    hands = {side: (Vector((sx * math.cos(a), 0.0, -math.sin(a))), Vector((-sx * math.sin(a), 0.0, -math.cos(a))))
             for side, sx in SIDES}
    to_bar = round_a_bar(rig, *hands["l"])
    return {"wrists": wrists, "hands": hands, "bars": (half + to_bar.x, wrist_z + to_bar.z),
            "up": (at_rest.y, at_rest.z + lift)}


def bar_dip(rig):
    """Dip: between two bars on straight arms, the shins folded back. The elbows bend straight
    back, the body sinks leaning a little forward until the shoulders are level with the
    elbows, and the arms press it up again."""
    fig = rig.fig
    bars = dip_bars(rig)
    y, z = bars["up"]
    sink = 0.80 * fig["upper_arm"]
    lean_top, lean_low, forward = -6.0, -17.0, 0.07

    def pose(t):
        down = there_and_back(t, 0.03, 0.42, 0.48, 0.88)
        body = hanging(rig, lerp(lean_top, lean_low, down), (y - forward * down, z - sink * down, 0.0), knees=78.0)
        body["rot"]["neck"] = L(rx(-6.0 * down))
        return on_the_bar(rig, body, bars, (0.12, 1.0, 0.1))

    return 66, pose


def inverted_row(rig):
    """Row under the bars: face up under the dip bars, a hand round each from outside, the heels
    on the floor and the body in one line. From straight arms the elbows go down past the ribs
    and the chest comes up to the bars; then down under control to straight arms."""
    fig = rig.fig
    bars = dip_bars(rig)
    hands = {side: (UP, Vector((-sx, 0.0, 0.0))) for side, sx in SIDES}   # the palms face each other
    to_bar = round_a_bar(rig, *hands["l"])
    y0 = bars["wrists"]["l"].y
    grip_z = bars["bars"][1] - to_bar.z            # the wrists hang under the bars
    heel = Vector((fig["hip_x"], 0.045, 0.004))    # the back of the heel, at rest

    def body(recline, heel_y=0.0):
        rot = {"hips": W(rx(-recline)), "neck": L(rx(8.0)), "head": L(rx(6.0))}
        for side, _ in SIDES:
            rot[f"foot_{side}"] = L(rx(-6.0))
        return {"rot": rot, "plant": ("foot_l", heel, (heel.x, heel_y, 0.0))}

    def shoulder(recline, heel_y=0.0):
        return rig.at(body(recline, heel_y), "shoulder_l", rig.head["upper_arm_l"])

    wrist_x = bars["bars"][0] - to_bar.x           # ... and a little outside them
    across = wrist_x - shoulder(60.0).x
    low_z = grip_z - math.sqrt((0.985 * rig.arm_len) ** 2 - across ** 2)
    top_z = grip_z - 0.125                         # the chest at the bars
    low = bisect(lambda r: low_z - shoulder(r).z, 20.0, 88.0)
    top = bisect(lambda r: top_z - shoulder(r).z, 5.0, 88.0)
    heel_y = y0 - shoulder(low).y                  # at the bottom the shoulders are right under the hands
    wrists = {side: Vector((sx * wrist_x, y0, grip_z)) for side, sx in SIDES}

    def pose(t):
        up = there_and_back(t, 0.04, 0.40, 0.48, 0.90)
        made = body(lerp(low, top, up), heel_y)
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (wrists[side], Vector((sx * 0.35, 0.1, -1.0)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, *hands[side]))
        fists(rig, made["rot"], radius=BAR_RADIUS)
        return made

    return 66, pose


def bar_rods(rig):
    """The pull-up bar on its two posts, as (start, end, radius) rows."""
    bar = pull_up_bar(rig)
    y, z = bar["bar"]
    half = bar["half"]
    return [((-half, y, z), (half, y, z), BAR_RADIUS),
            ((half, y, 0.0), (half, y, z + 0.06), POST_RADIUS),
            ((-half, y, 0.0), (-half, y, z + 0.06), POST_RADIUS)]


def dip_rods(rig):
    """The two dip bars, each on two posts, as (start, end, radius) rows."""
    bars = dip_bars(rig)
    z = bars["bars"][1]
    y0 = bars["wrists"]["l"].y
    rows = []
    for _, sx in SIDES:
        x = sx * bars["bars"][0]
        rows.append(((x, y0 - 0.32, z), (x, y0 + 0.34, z), BAR_RADIUS))
        rows.append(((x, y0 - 0.26, 0.0), (x, y0 - 0.26, z), POST_RADIUS))
        rows.append(((x, y0 + 0.28, 0.0), (x, y0 + 0.28, z), POST_RADIUS))
    return rows


# What an exercise is done on; most are done on the floor and are not here.
APPARATUS = {
    "pull-up": bar_rods,
    "dead-hang": bar_rods,
    "hanging-knee-raise": bar_rods,
    "bar-dip": dip_rods,
    "inverted-row": dip_rods,
}


def rod_object(start, end, radius, material):
    """A rod of the apparatus as an object, for the preview renders."""
    start, end = Vector(start), Vector(end)
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=radius, depth=(end - start).length)
    obj = bpy.context.active_object
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = UP.rotation_difference((end - start).normalized())
    obj.location = (start + end) / 2.0
    obj.data.materials.append(material)
    return obj


# -- with dumbbells ------------------------------------------------------------------------------
#
# The third kind of workouts (spec 22): what a person does with dumbbells. A dumbbell stands
# nowhere: a bone carries it. Where it lies in the hand is worked out here, in the rest pose
# (HELD); the movements turn the hands the way a hand holds it, and the model carries it beside
# the clip as a few rods tied to a bone (`slim_glb`), for whoever draws the figure to draw.
# The hand closes round it (`fists`): the fingers bend at the knuckles and again in the middle.

HANDLE_RADIUS = 0.013   # what a hand closes around
HANDLE_HALF = 0.066     # half the handle: the palm and the thumb beside it fit between the heads
HEAD_RADIUS = 0.044
HEAD_LENGTH = 0.046
BEHIND_KNUCKLES = 0.026 # the handle crosses the palm this far short of the knuckles
GRIP_OFF = 0.026        # ... and this far off the middle of the hand, on the side of the palm
GRIP_ALONG = 0.085      # the middle of the palm from the wrist joint: what a flat hand presses with
CLOSED = (62.0, 56.0)   # how far the fingers bend round a handle, degrees: at the knuckles, in the middle
BESIDE = 0.168          # a wrist this far outside its hip joint: the dumbbell it holds hangs clear of the thigh
ON_THE_PALM = 0.014     # the wrist joint off something that the flat of the palm presses on
HALF_APART = HANDLE_HALF + HEAD_LENGTH + ON_THE_PALM   # a wrist from the middle of a dumbbell held by its ends


def dumbbell(centre, axis):
    """A dumbbell as (start, end, radius) rows: the handle and a head on each end of it."""
    centre, axis = Vector(centre), Vector(axis).normalized()
    inner, outer = axis * HANDLE_HALF, axis * (HANDLE_HALF + HEAD_LENGTH)
    return [(centre - inner, centre + inner, HANDLE_RADIUS),
            (centre + inner, centre + outer, HEAD_RADIUS),
            (centre - outer, centre - inner, HEAD_RADIUS)]


def grip(rig, sx):
    """The hand of that side at rest, as a hand that holds a handle: (the middle of the handle,
    the way the fingers go, what the palm faces). The handle lies across the palm just short of
    the knuckles, under the middle of them: where the fingers close round it."""
    fig = rig.fig
    along, inward = arm_dir(fig, sx), arm_side_axis(fig, sx) * -sx
    across = along.cross(inward)
    wrist = rig.head["hand_l" if sx > 0.0 else "hand_r"]
    knuckles = Vector((fig["knuckles"][0] * sx, fig["knuckles"][1], fig["knuckles"][2])) - wrist
    centre = (wrist + along * (knuckles.dot(along) - BEHIND_KNUCKLES) + inward * GRIP_OFF
              + across * knuckles.dot(across))
    return centre, along, inward


def mirrored(m):
    """A turn of the left side as the right side makes it."""
    flip = Matrix.Diagonal((-1.0, 1.0, 1.0))
    return flip @ m @ flip


def fists(rig, rot, closed=1.0, radius=HANDLE_RADIUS):
    """Closes both hands of `rot` round a handle that lies where `grip` puts it: the fingers bend
    at the knuckles and again in the middle, the thumb comes over the handle beside the index
    finger. `closed` below 1 closes them a part of the way: a hand that cups something. A bar
    thicker than a handle (`radius`) lies that much further off the palm (`round_a_bar`)."""
    fig = rig.fig
    centre, along, inward = grip(rig, 1.0)
    centre = centre + inward * (radius - HANDLE_RADIUS)
    across = along.cross(inward)                      # towards the little finger

    def hinge(axis, degrees):
        axis = Vector(axis)
        if axis.cross(along).dot(inward) < 0.0:       # the way that takes the fingers towards the palm
            degrees = -degrees
        return about(axis, degrees)

    root, tip = Vector(fig["thumb"]), Vector(fig["thumb_tip"])
    over = centre + inward * (radius + 0.010) - across * (HANDLE_HALF - 0.0095)
    thumb = (tip - root).rotation_difference(over - root).to_matrix()
    left = {"fingers": hinge(fig["knuckle_axis"], CLOSED[0] * closed),
            "fingertips": hinge(fig["bend_axis"], CLOSED[1] * closed),
            "thumb": slerp(Matrix.Identity(3), thumb, closed)}
    for bone, turn in left.items():
        rot[f"{bone}_l"] = L(turn)
        rot[f"{bone}_r"] = L(mirrored(turn))
    return rot


def in_each_hand(rig):
    """A dumbbell in each hand, the handle across the palm: (bone, rows) pairs, the rows between
    rest points that the bone carries."""
    held = []
    for side, sx in SIDES:
        centre, along, inward = grip(rig, sx)
        held.append((f"hand_{side}", dumbbell(centre, along.cross(inward))))
    return held


def between_the_palms(rig):
    """One dumbbell held by its ends between the two palms; the left hand carries it."""
    centre, _, inward = grip(rig, 1.0)
    return [("hand_l", dumbbell(centre + inward * (HALF_APART - GRIP_OFF), inward))]


def goblet(rig):
    """A dumbbell held upright in front of the chest, under the chin, as the chest carries it
    at rest: (its middle, then by side the wrists, the way the fingers go and what the palms
    face). The heels of the hands are together under its upper head, the fingers lie up the
    sides of the head and close over it."""
    fig = rig.fig
    sy, sz = fig["shoulder"][1], fig["shoulder"][2]
    middle = Vector((0.0, sy - fig["lie"]["chest"] - HEAD_RADIUS - 0.05, sz - 0.13))
    # a smaller hand reaches the head from nearer to it
    wrists = {side: middle + Vector((sx * 0.030, 0.012, -0.34 * fig["hand"])) for side, sx in SIDES}
    fingers = {side: Vector((sx * 0.30, -0.10, 0.95)) for side, sx in SIDES}
    palms = {side: Vector((-sx * 0.95, 0.0, 0.30)) for side, sx in SIDES}
    return middle, wrists, fingers, palms


def at_the_chest(rig):
    """The dumbbell of the goblet hold; the chest carries it."""
    return [("chest", dumbbell(goblet(rig)[0], UP))]


def shoulder_joints(rig, pose):
    """The shoulder joints of a pose, by side: what its arms hang from. And where each bone of
    the pose carries its rest points."""
    _, delta = rig.solve(pose)
    return {side: delta[f"shoulder_{side}"] @ rig.head[f"upper_arm_{side}"] for side, _ in SIDES}, delta


def stood(rig, wide=0.05):
    """The body of someone who stands under a weight while the arms work, without the arms: each
    foot `wide` of a leg outside its hip, the toes a little out, the knees soft."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    out = wide * leg
    drop = leg - math.sqrt(leg * leg - out * out)
    rot, legs = {}, {}
    for side, sx in SIDES:
        rot[f"foot_{side}"] = W(rz(sx * 8.0))
        legs[side] = (rig.ankle(sx, x=fig["hip_x"] + out), Vector((sx * 0.15, -1.0, 0.0)))
    return {"rot": rot, "legs": legs, "root_loc": Vector((0.0, 0.0, -drop - 0.014))}


def on_the_back(rig):
    """The body of someone who lies on the back with the knees bent and the feet on the floor,
    without the arms. The figure lies turned round: its left is on the world's -X side, its
    head to the front."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    _, seat, tilt = lying(rig)
    seat_at = Vector((0.0, 0.14, 0.0))
    rot = {"hips": W(rx(tilt) @ SUPINE), "neck": W(rx(0.5 * tilt) @ SUPINE), "head": W(SUPINE)}
    legs = {}
    for side, sx in SIDES:
        rot[f"foot_{side}"] = W(rz(180.0))
        legs[side] = (Vector((-sx * 1.2 * fig["hip_x"], seat_at.y + 0.60 * leg, fig["ankle_z"])),
                      Vector((-sx * 0.12, 0.0, 1.0)))
    return {"rot": rot, "legs": legs, "plant": ("hips", seat, seat_at)}


def weights_beside(rig, pose):
    """Gives a pose that says nothing about the arms a dumbbell in each hand, hanging beside
    the thighs on straight arms, the palms towards the legs."""
    fig = rig.fig
    joints, _ = shoulder_joints(rig, pose)
    out = max(0.02, fig["hip_x"] + BESIDE - rig.head["upper_arm_l"].x)
    drop = math.sqrt((0.975 * rig.arm_len) ** 2 - out * out)
    rot, arms = dict(pose.get("rot", {})), {}
    for side, sx in SIDES:
        hang = Vector((sx * out, 0.0, -drop))
        arms[side] = (joints[side] + hang, Vector((sx * 0.2, 1.0, 0.0)))
        rot[f"hand_{side}"] = W(hand_flat(fig, sx, hang, (-sx, 0.0, 0.0)))
    return {**pose, "rot": fists(rig, rot), "arms": arms}


def goblet_squat(rig):
    """Goblet squat: one dumbbell held upright against the chest in both hands, the elbows
    down. The squat of the app with the trunk more upright: the weight in front lets it."""
    fig = rig.fig
    leg = fig["hip_z"]
    stance, toes_out = 0.19 * leg, 14.0
    _, wrists, fingers, palms = goblet(rig)

    def pose(t):
        d = there_and_back(t, 0.0, 0.40, 0.48, 0.86)
        lean = 36.0 * d
        rot = {"hips": W(rx(0.36 * lean)), "spine": L(rx(0.32 * lean)), "chest": L(rx(0.32 * lean)),
               "neck": L(rx(-0.26 * lean)), "head": L(rx(-0.30 * lean))}
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * toes_out))
            hint = Vector((math.sin(math.radians(toes_out + 6.0)) * sx, -1.0, 0.0))
            legs[side] = (rig.ankle(sx, x=stance), hint)
        made = {"rot": rot, "legs": legs,
                "root_loc": Vector((0.0, 0.263 * leg * d, -0.006 - 0.473 * leg * d))}
        _, delta = rig.solve(made)
        chest = delta["chest"].to_3x3()
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (delta["chest"] @ wrists[side], chest @ Vector((sx * 0.45, 0.2, -1.0)))
            rot[f"hand_{side}"] = W(chest @ hand_flat(fig, sx, fingers[side], palms[side]))
        fists(rig, rot, 0.4)
        return made

    return 75, pose


def dumbbell_row(rig):
    """Bent-over row, a dumbbell in each hand: the trunk folded forward from the hips with the
    back flat and the knees soft, the arms hanging. The elbows go back and up past the ribs
    until the hands are beside the waist; then down under control to straight arms."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    upper, fore = fig["upper_arm"], fig["forearm"]
    hinge, back = 58.0, 0.20 * leg
    feet = {side: rig.ankle(sx, x=fig["hip_x"] + 0.05 * leg) for side, sx in SIDES}
    trunk = {"hips": W(rx(0.86 * hinge)), "spine": L(rx(0.08 * hinge)), "chest": L(rx(0.06 * hinge)),
             "neck": L(rx(-0.24 * hinge)), "head": L(rx(-0.22 * hinge))}
    height = hips_height(rig, trunk, 0.0, back, feet) - 0.06 * leg      # the knees stay bent

    def pose(t):
        up = there_and_back(t, 0.04, 0.38, 0.50, 0.90)
        rot = dict(trunk)
        rot["chest"] = L(rx(0.06 * hinge - 4.0 * up))                   # the chest opens as the elbows go back
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * 8.0))
            legs[side] = (feet[side], Vector((sx * 0.15, -1.0, 0.0)))
        made = {"rot": rot, "legs": legs, "root_loc": Vector((0.0, back, height))}
        joints, _ = shoulder_joints(rig, made)
        made["arms"] = {}
        for side, sx in SIDES:
            hang = Vector((sx * 0.03, -0.02, -0.975 * rig.arm_len))
            pulled = upper * Vector((sx * 0.29, 0.90, -0.34)) + fore * Vector((0.0, -0.20, -0.98))
            made["arms"][side] = (joints[side] + hang.lerp(pulled, up), Vector((sx * 0.3, 1.0, 0.35)))
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, (0.0, -0.20 * up, -1.0), (-sx, 0.0, 0.0)))
        fists(rig, rot)
        return made

    return 75, pose


def dumbbell_floor_press(rig):
    """Floor press: on the back with the knees bent, a dumbbell in each hand. From the elbows on
    the floor, out from the body, and the forearms upright, the arms press the weights straight
    up over the shoulders; then down until the upper arms lie on the floor again."""
    fig = rig.fig
    upper, fore = fig["upper_arm"], fig["forearm"]
    elbow_up = 0.045               # the elbow joint above the floor when the upper arm lies on it

    def pose(t):
        up = there_and_back(t, 0.04, 0.40, 0.50, 0.92)
        made = on_the_back(rig)
        joints, _ = shoulder_joints(rig, made)
        made["arms"] = {}
        for side, sx in SIDES:
            joint = joints[side]
            dip = math.asin(max(-1.0, min(1.0, (joint.z - elbow_up) / upper)))
            flat = math.cos(dip)
            elbow = joint + upper * Vector((-sx * 0.72 * flat, 0.69 * flat, -math.sin(dip)))
            low = elbow + Vector((0.0, 0.0, fore))
            top = joint + Vector((sx * 0.03, 0.02, 0.985 * rig.arm_len))
            made["arms"][side] = (low.lerp(top, up), Vector((-sx, 0.9, -0.5)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, UP, BACK))
        fists(rig, made["rot"])
        return made

    return 75, pose


def dumbbell_shoulder_press(rig):
    """Shoulder press, standing, a dumbbell in each hand: from beside the ears, the elbows out
    and under the wrists, the weights go up until the arms are straight overhead; then down."""
    fig = rig.fig
    upper, fore = fig["upper_arm"], fig["forearm"]

    def pose(t):
        up = there_and_back(t, 0.04, 0.40, 0.50, 0.92)
        made = stood(rig)
        rot = made["rot"]
        rot["chest"] = L(rx(-3.0 * up))
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(ry(-sx * 24.0 * lerp(0.2, 0.85, up)))
        joints, _ = shoulder_joints(rig, made)
        made["arms"] = {}
        for side, sx in SIDES:
            low = upper * Vector((sx * 0.85, -0.40, -0.34)) + Vector((0.0, 0.0, fore))
            top = Vector((-sx * 0.02, -0.03, 0.985 * rig.arm_len))
            made["arms"][side] = (joints[side] + low.lerp(top, up), Vector((sx, -0.45, -0.3)))
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, UP, FORWARD))
        fists(rig, rot)
        return made

    return 75, pose


def dumbbell_deadlift(rig):
    """Romanian deadlift, a dumbbell in each hand in front of the thighs: the hips go back and
    the trunk folds forward with the back flat, the knees only soft, and the weights go down
    close to the legs to below the knees; then the hips come forward and the body stands up."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    hinge, back = 66.0, 0.26 * leg
    feet = {side: rig.ankle(sx, x=fig["hip_x"] + 0.04 * leg) for side, sx in SIDES}
    # standing, the weights lie in front of the thighs: their middle this far in front of the hip joints
    in_front = 0.085 + HEAD_RADIUS + 0.012
    ahead_top = rig.head["upper_arm_l"].y + in_front + GRIP_OFF      # the wrists in front of the shoulders, standing

    def trunk(fold):
        return {"hips": W(rx(0.84 * fold)), "spine": L(rx(0.09 * fold)), "chest": L(rx(0.07 * fold)),
                "neck": L(rx(-0.22 * fold)), "head": L(rx(-0.18 * fold))}

    def pose(t):
        down = there_and_back(t, 0.04, 0.42, 0.50, 0.92)
        rot = trunk(hinge * down)
        y = back * down
        height = hips_height(rig, rot, 0.0, y, feet) - (0.014 + 0.045 * leg * down)
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * 8.0))
            legs[side] = (feet[side], Vector((sx * 0.15, -1.0, 0.0)))
        made = {"rot": rot, "legs": legs, "root_loc": Vector((0.0, y, height))}
        joints, _ = shoulder_joints(rig, made)
        # as the trunk folds the shoulders come forward of the legs, and the arms hang straight down
        ahead = ahead_top * (1.0 - sstep(0.0, 0.6, down))
        made["arms"] = {}
        for side, sx in SIDES:
            hang = Vector((sx * 0.03, -ahead, -math.sqrt((0.975 * rig.arm_len) ** 2 - ahead * ahead - 0.03 * 0.03)))
            made["arms"][side] = (joints[side] + hang, Vector((sx * 0.4, 1.0, 0.0)))
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, hang, BACK))
        fists(rig, rot)
        return made

    return 90, pose


def dumbbell_curl(rig):
    """Biceps curl, standing, a dumbbell in each hand, the palms forward: the elbows stay at
    the sides and bend until the weights are in front of the shoulders; then down under control."""
    fig = rig.fig
    upper, fore = fig["upper_arm"], fig["forearm"]
    out = math.radians(8.0)            # the upper arms hang this far out of the vertical
    low, high = 20.0, 130.0            # the bend of the elbow, degrees

    def pose(t):
        up = there_and_back(t, 0.04, 0.40, 0.50, 0.92)
        made = stood(rig)
        joints, _ = shoulder_joints(rig, made)
        ahead = math.radians(lerp(4.0, 12.0, up))           # the elbows come a little forward as the weights rise
        a = ahead + math.radians(lerp(low, high, up))       # the forearm from straight down round to the front
        fingers = Vector((0.0, -math.sin(a), -math.cos(a)))
        palm = Vector((0.0, -math.cos(a), math.sin(a)))
        made["arms"] = {}
        for side, sx in SIDES:
            elbow = upper * Vector((sx * math.sin(out), -math.sin(ahead) * math.cos(out),
                                    -math.cos(ahead) * math.cos(out)))
            made["arms"][side] = (joints[side] + elbow + fore * fingers, elbow)
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, fingers, palm))
        fists(rig, made["rot"])
        return made

    return 75, pose


def dumbbell_triceps_extension(rig):
    """Lying triceps extension: on the back with the knees bent, a dumbbell in each hand, the
    arms straight up and the palms facing each other. The elbows stay where they are and bend
    until the weights are beside the head; then the arms straighten again."""
    fig = rig.fig
    upper, fore = fig["upper_arm"], fig["forearm"]
    tilt = math.radians(14.0)          # the upper arms lean this far from upright towards the head
    straight, folded = 8.0, 94.0       # the bend of the elbow, degrees

    def pose(t):
        down = there_and_back(t, 0.04, 0.40, 0.48, 0.90)
        made = on_the_back(rig)
        joints, _ = shoulder_joints(rig, made)
        a = tilt + math.radians(lerp(straight, folded, down))
        fingers = Vector((0.0, -math.sin(a), math.cos(a)))
        made["arms"] = {}
        for side, sx in SIDES:
            elbow = joints[side] + upper * Vector((0.0, -math.sin(tilt), math.cos(tilt)))
            made["arms"][side] = (elbow + fore * fingers, Vector((0.0, 0.5, 1.0)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, fingers, (sx, 0.0, 0.0)))
        fists(rig, made["rot"])
        return made

    return 75, pose


def dumbbell_lunge(rig):
    """Reverse lunges with a dumbbell in each hand: the app's reverse lunge, the weights hanging
    beside the thighs on straight arms."""
    return reverse_lunges(rig, weights_beside)


def dumbbell_russian_twist(rig):
    """Russian twists with one dumbbell held by its ends between the palms: the app's Russian
    twist, the weight going round with the shoulders."""
    return russian_twists(rig, HALF_APART, raised=0.10, closed=0.7)


# -- with a barbell --------------------------------------------------------------------------------
#
# The other half of the third kind (spec 22): what a person does with a barbell. One bar goes
# through both hands, so the two wrists stand where the bar is: at one height, at one depth and
# at one distance from the middle of the body all the way through a movement (a hand does not
# slide along a bar). A bone carries the bar: the left hand, or the chest or the hips when the
# bar lies on the body and the hands only steady it.

BAR_HALF = 0.80         # half the bar
PLATE_AT = 0.56         # a plate begins this far from the middle of the bar: outside the widest grip
PLATE_WIDTH = 0.045
PLATE_RADIUS = 0.20
BACK_GRIP = 0.20        # the hands on a bar that lies on the back: this far outside the shoulder joints


def bar_rests(fig, body):
    """Where a bar lies against the standing body, read off the dressed mesh: the (y, z) of its
    axis across the upper back under the neck, against the collarbones and across the fold of
    the hips; and how far in front of the body's middle the face ends, which a bar on its way
    up from the collarbones has to pass."""
    points = [v.co for v in body.data.vertices]
    r = HANDLE_RADIUS

    def against(height, half_width, sign):
        # the axis of a bar pushed against the body at this height: from behind (+1) or from in front (-1)
        reach = max(sign * p.y + math.sqrt(max(0.0, r * r - (p.z - height) ** 2))
                    for p in points if abs(p.z - height) < r + 0.008 and abs(p.x) < half_width)
        return (sign * reach, height)

    neck = fig["spine"]["neck"][1]
    return {
        "yoke": against(neck - 0.030, 0.12, 1.0),
        "collar": against(neck - 0.045, 0.12, -1.0),
        "lap": against(fig["hip_z"] + 0.030, 0.16, -1.0),
        "face": max(-p.y for p in points if p.z > neck + 0.04 and abs(p.x) < 0.08),
    }


def barbell(middle, axis):
    """A barbell as (start, end, radius) rows: the bar and a plate towards each end of it."""
    middle, axis = Vector(middle), Vector(axis).normalized()
    rows = [(middle - axis * BAR_HALF, middle + axis * BAR_HALF, HANDLE_RADIUS)]
    for way in (1.0, -1.0):
        rows.append((middle + axis * way * PLATE_AT, middle + axis * way * (PLATE_AT + PLATE_WIDTH), PLATE_RADIUS))
    return rows


def bar_in_hands(rig, wide, under=False):
    """A barbell in both hands, the left one carrying it: (bone, rows) pairs. The left wrist is
    `wide` from the middle of the body. Over the bar (the thumbs towards each other) the middle
    of the bar lies on the thumb's side of the left hand; `under` it (the palms up, the little
    fingers towards each other), on the other side."""
    centre, along, inward = grip(rig, 1.0)
    across = along.cross(inward)                      # towards the little finger
    level = centre - across * (centre - rig.head["hand_l"]).dot(across)   # the bar's axis beside the wrist joint
    return [("hand_l", barbell(level + across * (wide if under else -wide), across))]


def beside_shoulders(rig, out):
    """A wrist this far outside the shoulder joint, measured from the middle of the body."""
    return rig.head["upper_arm_l"].x + out


def bar_on_the_back(rig):
    """A barbell across the upper back, as the chest carries it at rest: (its middle, the wrists
    by side, the way the fingers start out, what the palms face). The hands hold it from below
    and behind, outside the shoulders."""
    fig = rig.fig
    middle = Vector((0.0, fig["bar"]["yoke"][0] - 0.004, fig["bar"]["yoke"][1]))
    fingers, palm = Vector((0.0, -0.22, 1.0)), FORWARD
    to_bar = round_a_bar(rig, fingers, palm, HANDLE_RADIUS)
    wrists = {side: middle + Vector((sx * beside_shoulders(rig, BACK_GRIP), 0.0, 0.0)) - to_bar for side, sx in SIDES}
    return middle, wrists, fingers, palm


def shouldered(rig, pose):
    """Gives a pose that says nothing about the arms a barbell on the upper back: the hands on
    it outside the shoulders, the elbows down and back."""
    fig = rig.fig
    _, wrists, fingers, palm = bar_on_the_back(rig)
    _, delta = rig.solve(pose)
    chest = delta["chest"].to_3x3()
    rot, arms = dict(pose.get("rot", {})), {}
    for side, sx in SIDES:
        arms[side] = (delta["chest"] @ wrists[side], chest @ Vector((sx * 0.30, 0.75, -1.0)))
        rot[f"hand_{side}"] = W(chest @ hand_flat(fig, sx, fingers, palm))
    return {**pose, "rot": fists(rig, rot), "arms": arms}


def on_the_upper_back(rig):
    """The barbell of a squat or a lunge; the chest carries it."""
    return [("chest", barbell(bar_on_the_back(rig)[0], (1.0, 0.0, 0.0)))]


def bar_on_the_hips(rig):
    """A barbell across the fold of the hips, as the hips carry it at rest: (its middle, the
    wrists by side, the way the fingers start out, what the palms face). The hands lie on it
    from in front, as on a bar that hangs before the thighs."""
    fig = rig.fig
    middle = Vector((0.0, fig["bar"]["lap"][0], fig["bar"]["lap"][1]))
    fingers, palm = Vector((0.0, -0.30, -1.0)), BACK
    to_bar = round_a_bar(rig, fingers, palm, HANDLE_RADIUS)
    wrists = {side: middle + Vector((sx * beside_shoulders(rig, 0.07), 0.0, 0.0)) - to_bar for side, sx in SIDES}
    return middle, wrists, fingers, palm


def across_the_hips(rig):
    """The barbell of a bridge; the hips carry it."""
    return [("hips", barbell(bar_on_the_hips(rig)[0], (1.0, 0.0, 0.0)))]


def barbell_squat(rig):
    """Squat with a barbell on the upper back: the app's squat with the hands on the bar and the
    trunk a little more upright, the bar staying over the middle of the feet."""
    fig = rig.fig
    leg = fig["hip_z"]
    stance, toes_out = 0.19 * leg, 14.0

    def pose(t):
        d = there_and_back(t, 0.0, 0.40, 0.48, 0.86)
        lean = 40.0 * d
        rot = {"hips": W(rx(0.36 * lean)), "spine": L(rx(0.32 * lean)), "chest": L(rx(0.32 * lean)),
               "neck": L(rx(-0.26 * lean)), "head": L(rx(-0.30 * lean))}
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * toes_out))
            hint = Vector((math.sin(math.radians(toes_out + 6.0)) * sx, -1.0, 0.0))
            legs[side] = (rig.ankle(sx, x=stance), hint)
        return shouldered(rig, {"rot": rot, "legs": legs,
                                "root_loc": Vector((0.0, 0.263 * leg * d, -0.006 - 0.473 * leg * d))})

    return 75, pose


def barbell_lunge(rig):
    """Reverse lunges with a barbell on the upper back: the app's reverse lunge, the hands on
    the bar."""
    return reverse_lunges(rig, shouldered)


def barbell_deadlift(rig):
    """Romanian deadlift with a barbell held over the bar in front of the thighs: the hips go
    back and the trunk folds forward with the back flat, the knees only soft, and the bar goes
    down close to the legs to below the knees; then the hips come forward and the body stands up."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    hinge, back = 66.0, 0.26 * leg
    feet = {side: rig.ankle(sx, x=fig["hip_x"] + 0.04 * leg) for side, sx in SIDES}
    wide = beside_shoulders(rig, 0.03)
    out = 0.03
    # the bar stays against the legs: standing, its axis is this far in front of the hip joints,
    # against the thighs; at the bottom the legs lean back and it is this far in front of the ankles
    near_top = fig["lie"]["front"] + HANDLE_RADIUS + 0.004
    near_low = 0.060

    def trunk(fold):
        return {"hips": W(rx(0.84 * fold)), "spine": L(rx(0.09 * fold)), "chest": L(rx(0.07 * fold)),
                "neck": L(rx(-0.22 * fold)), "head": L(rx(-0.18 * fold))}

    def pose(t):
        down = there_and_back(t, 0.04, 0.42, 0.50, 0.92)
        rot = trunk(hinge * down)
        y = back * down
        height = hips_height(rig, rot, 0.0, y, feet) - (0.014 + 0.045 * leg * down)
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * 8.0))
            legs[side] = (feet[side], Vector((sx * 0.15, -1.0, 0.0)))
        made = {"rot": rot, "legs": legs, "root_loc": Vector((0.0, y, height))}
        joints, _ = shoulder_joints(rig, made)
        # as the trunk folds the shoulders come forward of the legs; the arms keep the bar by the legs
        wrist_y = -lerp(near_top, near_low, down) - GRIP_OFF
        made["arms"] = {}
        for side, sx in SIDES:
            joint = joints[side]
            ahead = joint.y - wrist_y
            drop = math.sqrt((0.975 * rig.arm_len) ** 2 - ahead * ahead - out * out)
            made["arms"][side] = (Vector((sx * wide, wrist_y, joint.z - drop)), Vector((sx * 0.4, 1.0, 0.0)))
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, (0.0, -ahead, -drop), BACK))
        fists(rig, rot)
        return made

    return 90, pose


def barbell_row(rig):
    """Bent-over row with a barbell held over the bar: the trunk folded forward from the hips
    with the back flat and the knees soft, the arms hanging. The elbows go back and up, a little
    out, until the bar is at the lower ribs; then down under control to straight arms."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    upper, fore = fig["upper_arm"], fig["forearm"]
    hinge, back = 58.0, 0.20 * leg
    feet = {side: rig.ankle(sx, x=fig["hip_x"] + 0.05 * leg) for side, sx in SIDES}
    trunk = {"hips": W(rx(0.86 * hinge)), "spine": L(rx(0.08 * hinge)), "chest": L(rx(0.06 * hinge)),
             "neck": L(rx(-0.24 * hinge)), "head": L(rx(-0.22 * hinge))}
    height = hips_height(rig, trunk, 0.0, back, feet) - 0.06 * leg      # the knees stay bent
    out = 0.08
    wide = beside_shoulders(rig, out)

    def pose(t):
        up = there_and_back(t, 0.04, 0.38, 0.50, 0.90)
        rot = dict(trunk)
        rot["chest"] = L(rx(0.06 * hinge - 4.0 * up))                   # the chest opens as the elbows go back
        legs = {}
        for side, sx in SIDES:
            rot[f"foot_{side}"] = W(rz(sx * 8.0))
            legs[side] = (feet[side], Vector((sx * 0.15, -1.0, 0.0)))
        made = {"rot": rot, "legs": legs, "root_loc": Vector((0.0, back, height))}
        joints, _ = shoulder_joints(rig, made)
        hang = Vector((0.0, -0.02, -math.sqrt((0.975 * rig.arm_len) ** 2 - out * out - 0.02 * 0.02)))
        pulled = Vector((0.0, 0.50 * upper, -0.50 * upper - 0.52 * fore))
        reach = hang.lerp(pulled, up)
        made["arms"] = {}
        for side, sx in SIDES:
            joint = joints[side]
            made["arms"][side] = (Vector((sx * wide, joint.y + reach.y, joint.z + reach.z)), Vector((sx * 0.8, 1.0, 0.3)))
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, (0.0, -0.20 * up, -1.0), BACK))
        fists(rig, rot)
        return made

    return 75, pose


def barbell_floor_press(rig):
    """Floor press with a barbell: on the back with the knees bent, the hands over the bar wider
    than the shoulders. From the upper arms on the floor, out from the body, and the forearms
    upright, the arms press the bar up until it is over the shoulders; then down until the upper
    arms lie on the floor again."""
    fig = rig.fig
    upper, fore = fig["upper_arm"], fig["forearm"]
    elbow_up = 0.045               # the elbow joint above the floor when the upper arm lies on it

    def pose(t):
        up = there_and_back(t, 0.04, 0.40, 0.50, 0.92)
        made = on_the_back(rig)
        joints, _ = shoulder_joints(rig, made)
        joint = joints["l"]
        dip = math.asin(max(-1.0, min(1.0, (joint.z - elbow_up) / upper)))
        flat = math.cos(dip)
        out = 0.72 * flat * upper                        # the elbows this far outside the shoulders: the hands stay over them
        low = Vector((0.0, 0.69 * flat * upper, elbow_up + fore - joint.z))
        top = Vector((0.0, 0.02, math.sqrt((0.985 * rig.arm_len) ** 2 - out * out)))
        reach = low.lerp(top, up)
        made["arms"] = {}
        for side, sx in SIDES:
            joint = joints[side]
            # the figure lies turned round: its left is on the world's -X side
            made["arms"][side] = (Vector((joint.x - sx * out, joint.y + reach.y, joint.z + reach.z)),
                                  Vector((-sx, 0.9, -0.5)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, UP, BACK))
        fists(rig, made["rot"])
        return made

    return 75, pose


def floor_press_wide(rig):
    """How far from the middle of the body the wrists of the floor press are."""
    fig = rig.fig
    made = on_the_back(rig)
    joints, _ = shoulder_joints(rig, made)
    joint = joints["l"]
    dip = math.asin(max(-1.0, min(1.0, (joint.z - 0.045) / fig["upper_arm"])))
    return abs(joint.x) + 0.72 * math.cos(dip) * fig["upper_arm"]


def barbell_overhead_press(rig):
    """Overhead press, standing: from the bar against the collarbones, the hands over it just
    outside the shoulders and the elbows under the wrists, the bar goes out round the chin, up
    past the face and then back over the head until the arms are straight; then down the same way."""
    fig = rig.fig
    out = 0.10
    wide = beside_shoulders(rig, out)
    to_bar = round_a_bar(rig, UP, FORWARD, HANDLE_RADIUS)          # from a wrist to the bar's axis
    collar_y, collar_z = fig["bar"]["collar"]
    past_face = -(fig["bar"]["face"] + HANDLE_RADIUS + 0.015)      # the bar's axis clear of the nose
    neck, crown = fig["spine"]["neck"][1], fig["height"]

    def pose(t):
        up = there_and_back(t, 0.04, 0.40, 0.50, 0.92)
        made = stood(rig)
        rot = made["rot"]
        rot["chest"] = L(rx(-3.0 * up))
        for side, sx in SIDES:
            rot[f"shoulder_{side}"] = L(ry(-sx * 24.0 * lerp(0.1, 0.85, up)))
        joints, _ = shoulder_joints(rig, made)
        joint = joints["l"]
        sunk = made["root_loc"].z                                      # the soft knees lower the whole body
        top = joint.z + math.sqrt((0.985 * rig.arm_len) ** 2 - out * out - 0.02 * 0.02) + to_bar.z
        z = lerp(collar_z + sunk, top, up)
        y = lerp(collar_y - 0.004, past_face, sstep(collar_z + sunk, neck + sunk + 0.05, z))
        y = lerp(y, joint.y + 0.02 + to_bar.y, sstep(crown + sunk - 0.06, crown + sunk + 0.08, z))
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (Vector((sx * wide, y - to_bar.y, z - to_bar.z)), Vector((sx * 0.5, -1.0, -0.6)))
            rot[f"hand_{side}"] = W(hand_flat(fig, sx, UP, FORWARD))
        fists(rig, rot)
        return made

    return 75, pose


def curl_wide(rig):
    """How far from the middle of the body the wrists of the curl are: the upper arms hang a
    little out of the vertical."""
    return rig.head["upper_arm_l"].x + rig.fig["upper_arm"] * math.sin(math.radians(8.0))


def barbell_curl(rig):
    """Biceps curl with a barbell held from under it, the palms forward: the elbows stay at the
    sides and bend until the bar is in front of the shoulders; then down under control."""
    fig = rig.fig
    upper, fore = fig["upper_arm"], fig["forearm"]
    out = math.radians(8.0)            # the upper arms hang this far out of the vertical
    low, high = 20.0, 130.0            # the bend of the elbow, degrees
    wide = curl_wide(rig)

    def pose(t):
        up = there_and_back(t, 0.04, 0.40, 0.50, 0.92)
        made = stood(rig)
        joints, _ = shoulder_joints(rig, made)
        ahead = math.radians(lerp(4.0, 12.0, up))           # the elbows come a little forward as the bar rises
        a = ahead + math.radians(lerp(low, high, up))       # the forearm from straight down round to the front
        fingers = Vector((0.0, -math.sin(a), -math.cos(a)))
        palm = Vector((0.0, -math.cos(a), math.sin(a)))
        made["arms"] = {}
        for side, sx in SIDES:
            joint = joints[side]
            elbow = upper * Vector((sx * math.sin(out), -math.sin(ahead) * math.cos(out),
                                    -math.cos(ahead) * math.cos(out)))
            reach = elbow + fore * fingers
            made["arms"][side] = (Vector((sx * wide, joint.y + reach.y, joint.z + reach.z)), elbow)
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, fingers, palm))
        fists(rig, made["rot"])
        return made

    return 75, pose


def barbell_triceps_extension(rig):
    """Lying triceps extension with a barbell: on the back with the knees bent, the hands over
    the bar at the width of the shoulders, the arms straight up. The elbows stay where they are
    and bend until the bar is over the top of the head; then the arms straighten again."""
    fig = rig.fig
    upper, fore = fig["upper_arm"], fig["forearm"]
    tilt = math.radians(14.0)          # the upper arms lean this far from upright towards the head
    straight, folded = 8.0, 94.0       # the bend of the elbow, degrees

    def pose(t):
        down = there_and_back(t, 0.04, 0.40, 0.48, 0.90)
        made = on_the_back(rig)
        joints, _ = shoulder_joints(rig, made)
        a = tilt + math.radians(lerp(straight, folded, down))
        fingers = Vector((0.0, -math.sin(a), math.cos(a)))
        palm = Vector((0.0, math.cos(a), math.sin(a)))      # towards the feet while the arms are up
        made["arms"] = {}
        for side, sx in SIDES:
            elbow = joints[side] + upper * Vector((0.0, -math.sin(tilt), math.cos(tilt)))
            made["arms"][side] = (elbow + fore * fingers, Vector((0.0, 0.5, 1.0)))
            made["rot"][f"hand_{side}"] = W(hand_flat(fig, sx, fingers, palm))
        fists(rig, made["rot"])
        return made

    return 75, pose


def triceps_wide(rig):
    """How far from the middle of the body the wrists of the lying extension are: over the
    shoulder joints of the body that lies."""
    joints, _ = shoulder_joints(rig, on_the_back(rig))
    return abs(joints["l"].x)


def barbell_glute_bridge(rig):
    """Glute bridge with a barbell across the hips: the app's bridge, the hands on the bar
    beside the hips to keep it where it lies."""
    fig = rig.fig
    leg = rig.thigh_len + rig.shin_len
    blades, _, tilt = lying(rig)
    lift = 26.0
    rests = Vector((0.0, blades.y, fig["spine"]["neck"][1] - 0.02))
    floor_at = Vector((0.0, -0.40, 0.0))
    hips_y = floor_at.y + rests.z - fig["hip_z"]
    feet_y = hips_y + 0.52 * leg
    _, wrists, fingers, palm = bar_on_the_hips(rig)

    def pose(t):
        up = there_and_back(t, 0.04, 0.36, 0.56, 0.88)
        angle = tilt + lift * up
        rot = {"hips": W(rx(angle) @ SUPINE), "neck": W(rx(0.5 * angle) @ SUPINE), "head": W(SUPINE)}
        legs = {}
        for side, sx in SIDES:
            # the figure lies turned round: its left is on the world's -X side
            rot[f"foot_{side}"] = W(rz(180.0))
            legs[side] = (Vector((-sx * 1.2 * fig["hip_x"], feet_y, fig["ankle_z"])), Vector((-sx * 0.12, 0.0, 1.0)))
        made = {"rot": rot, "legs": legs, "plant": ("chest", rests, floor_at)}
        _, delta = rig.solve(made)
        hips = delta["hips"].to_3x3()
        made["arms"] = {}
        for side, sx in SIDES:
            made["arms"][side] = (delta["hips"] @ wrists[side], Vector((-sx, 0.0, -0.25)))
            rot[f"hand_{side}"] = W(hips @ hand_flat(fig, sx, fingers, palm))
        fists(rig, rot)
        return made

    return 90, pose


# What an exercise is done with, in the hands: by clip, what gives the (bone, rows) pairs.
HELD = {
    "goblet-squat": at_the_chest,
    "dumbbell-row": in_each_hand,
    "dumbbell-floor-press": in_each_hand,
    "dumbbell-shoulder-press": in_each_hand,
    "dumbbell-deadlift": in_each_hand,
    "dumbbell-curl": in_each_hand,
    "dumbbell-triceps-extension": in_each_hand,
    "dumbbell-lunge": in_each_hand,
    "dumbbell-russian-twist": between_the_palms,
    "barbell-squat": on_the_upper_back,
    "barbell-row": lambda rig: bar_in_hands(rig, beside_shoulders(rig, 0.08)),
    "barbell-floor-press": lambda rig: bar_in_hands(rig, floor_press_wide(rig)),
    "barbell-overhead-press": lambda rig: bar_in_hands(rig, beside_shoulders(rig, 0.10)),
    "barbell-deadlift": lambda rig: bar_in_hands(rig, beside_shoulders(rig, 0.03)),
    "barbell-curl": lambda rig: bar_in_hands(rig, curl_wide(rig), under=True),
    "barbell-triceps-extension": lambda rig: bar_in_hands(rig, triceps_wide(rig)),
    "barbell-lunge": on_the_upper_back,
    "barbell-glute-bridge": across_the_hips,
}


# Named after the exercises of the catalogue (workout-catalog.json): the clip is the exercise's id.
EXERCISES = {
    "squat": squat,
    "plank": plank,
    "jumping-jacks": jumping_jacks,
    "high-knees": high_knees,
    "jump-squat": jump_squat,
    "forward-lunges": forward_lunges,
    "glute-bridge": glute_bridge,
    "crunches": crunches,
    "floor-dips": floor_dips,
    "push-up": push_up,
    "knee-push-up": knee_push_up,
    "mountain-climbers": mountain_climbers,
    "push-up-rotation": push_up_rotation,
    "side-plank": side_plank,
    "bird-dog": bird_dog,
    "leg-raises": leg_raises,
    "march-arm-swings": march_arm_swings,
    "arm-circles": arm_circles,
    "torso-twists": torso_twists,
    "hip-circles": hip_circles,
    "butt-kicks": butt_kicks,
    "calf-raises": calf_raises,
    "reverse-lunges": reverse_lunges,
    "side-lunges": side_lunges,
    "superman": superman,
    "plank-shoulder-taps": plank_shoulder_taps,
    "dead-bug": dead_bug,
    "bicycle-crunches": bicycle_crunches,
    "burpee-no-push-up": burpee_no_push_up,
    "split-squat-jumps": split_squat_jumps,
    "wide-push-up": wide_push_up,
    "dive-bomber-push-up": dive_bomber_push_up,
    "donkey-kicks": donkey_kicks,
    "fire-hydrant": fire_hydrant,
    "side-crunch": side_crunch,
    "back-extension": back_extension,
    "downward-dog": downward_dog,
    "pike-push-up": pike_push_up,
    "cat-cow": cat_cow,
    "childs-pose": childs_pose,
    "cobra": cobra,
    "seated-forward-fold": seated_forward_fold,
    "russian-twists": russian_twists,
    "hip-flexor-stretch": hip_flexor_stretch,
    "skater-jumps": skater_jumps,
    "burpee": burpee,
    "burpee-no-jump": burpee_no_jump,
    "reverse-crunch": reverse_crunch,
    "flutter-kicks": flutter_kicks,
    "side-lying-leg-raise": side_lying_leg_raise,
    "single-leg-glute-bridge": single_leg_glute_bridge,
    "split-squat": split_squat,
    "sumo-squat": sumo_squat,
    "straight-leg-kickback": straight_leg_kickback,
    "march-high-knees": march_high_knees,
    "standing-knee-to-elbow": standing_knee_to_elbow,
    "sit-up": sit_up,
    "side-plank-hip-raise": side_plank_hip_raise,
    "plank-leg-raise": plank_leg_raise,
    "jog-in-place": jog_in_place,
    "hops": hops,
    "leg-wipers": leg_wipers,
    "v-up": v_up,
    "ski-jumps": ski_jumps,
    "cross-country-skier": cross_country_skier,
    "tuck-jumps": tuck_jumps,
    "shoulder-circles": shoulder_circles,
    "side-bends": side_bends,
    "forward-back-bends": forward_back_bends,
    "half-squat": half_squat,
    "windmill": windmill,
    "overhead-reach-breath": overhead_reach_breath,
    "tiptoe-squat": tiptoe_squat,
    "big-arm-circles": big_arm_circles,
    "woodchopper": woodchopper,
    "close-grip-push-up": close_grip_push_up,
    "roll-up": roll_up,
    "butterfly-stretch": butterfly_stretch,
    "squat-calf-raise": squat_calf_raise,
    "push-up-leg-raise": push_up_leg_raise,
    "rower-sit-up": rower_sit_up,
    "plank-arm-leg-raise": plank_arm_leg_raise,
    "side-leg-swings": side_leg_swings,
    "lying-hamstring-stretch": lying_hamstring_stretch,
    "high-jumper": high_jumper,
    "squat-toe-touch": squat_toe_touch,
    "side-plank-leg-raise": side_plank_leg_raise,
    "standing-knee-hug": standing_knee_hug,
    "side-lying-quad-stretch": side_lying_quad_stretch,
    "lying-twist": lying_twist,
    "pull-up": pull_up,
    "dead-hang": dead_hang,
    "hanging-knee-raise": hanging_knee_raise,
    "bar-dip": bar_dip,
    "inverted-row": inverted_row,
    "goblet-squat": goblet_squat,
    "dumbbell-row": dumbbell_row,
    "dumbbell-floor-press": dumbbell_floor_press,
    "dumbbell-shoulder-press": dumbbell_shoulder_press,
    "dumbbell-deadlift": dumbbell_deadlift,
    "dumbbell-curl": dumbbell_curl,
    "dumbbell-triceps-extension": dumbbell_triceps_extension,
    "dumbbell-lunge": dumbbell_lunge,
    "dumbbell-russian-twist": dumbbell_russian_twist,
    "barbell-squat": barbell_squat,
    "barbell-row": barbell_row,
    "barbell-floor-press": barbell_floor_press,
    "barbell-overhead-press": barbell_overhead_press,
    "barbell-deadlift": barbell_deadlift,
    "barbell-curl": barbell_curl,
    "barbell-triceps-extension": barbell_triceps_extension,
    "barbell-lunge": barbell_lunge,
    "barbell-glute-bridge": barbell_glute_bridge,
}

# what the preview renders show: (exercise, t, camera yaw in degrees; 0 is the front, 90 the figure's left side)
PREVIEWS = [("squat", 0.0, 25), ("squat", 0.44, 25), ("squat", 0.44, 90), ("squat", 0.2, 60),
            ("leg-wipers", 0.0, 60), ("leg-wipers", 0.125, 60), ("leg-wipers", 0.25, 60), ("leg-wipers", 0.25, 0),
            ("leg-wipers", 0.75, 60), ("leg-wipers", 0.75, 0),
            ("v-up", 0.0, 60), ("v-up", 0.2, 60), ("v-up", 0.45, 60), ("v-up", 0.45, 90), ("v-up", 0.45, 20),
            ("ski-jumps", 0.0, 20), ("ski-jumps", 0.25, 20), ("ski-jumps", 0.4, 20), ("ski-jumps", 0.5, 20),
            ("ski-jumps", 0.25, 90),
            ("cross-country-skier", 0.0, 60), ("cross-country-skier", 0.12, 60), ("cross-country-skier", 0.25, 60),
            ("cross-country-skier", 0.5, 60), ("cross-country-skier", 0.0, 20),
            ("tuck-jumps", 0.0, 40), ("tuck-jumps", 0.26, 40), ("tuck-jumps", 0.4, 40), ("tuck-jumps", 0.46, 40),
            ("tuck-jumps", 0.52, 40), ("tuck-jumps", 0.52, 90), ("tuck-jumps", 0.6, 40), ("tuck-jumps", 0.67, 40),
            ("tuck-jumps", 0.74, 40),
            ("shoulder-circles", 0.0, 20), ("shoulder-circles", 0.07, 20), ("shoulder-circles", 0.13, 20),
            ("shoulder-circles", 0.0, 70), ("shoulder-circles", 0.07, 70), ("shoulder-circles", 0.13, 70),
            ("shoulder-circles", 0.19, 70),
            # the three on a count of four: upright, "one", between the two, "three", between the two
            ("torso-twists", 0.0, 0), ("torso-twists", 0.125, 0), ("torso-twists", 0.25, 0),
            ("torso-twists", 0.625, 0), ("torso-twists", 0.75, 0),
            ("side-bends", 0.0, 10), ("side-bends", 0.125, 10), ("side-bends", 0.25, 10), ("side-bends", 0.625, 10),
            ("side-bends", 0.75, 10), ("side-bends", 0.125, 60),
            ("forward-back-bends", 0.0, 60), ("forward-back-bends", 0.16, 60), ("forward-back-bends", 0.29, 60),
            ("forward-back-bends", 0.41, 60), ("forward-back-bends", 0.66, 60), ("forward-back-bends", 0.79, 60),
            ("forward-back-bends", 0.16, 90), ("forward-back-bends", 0.66, 90), ("forward-back-bends", 0.16, 20),
            ("half-squat", 0.44, 25), ("half-squat", 0.44, 90), ("half-squat", 0.2, 60),
            ("windmill", 0.0, 10), ("windmill", 0.12, 10), ("windmill", 0.235, 10), ("windmill", 0.235, 50),
            ("windmill", 0.235, 90), ("windmill", 0.235, 180), ("windmill", 0.235, 300), ("windmill", 0.735, 10),
            ("windmill", 0.17, 50),
            ("overhead-reach-breath", 0.2, 30), ("overhead-reach-breath", 0.33, 30),
            ("overhead-reach-breath", 0.45, 30), ("overhead-reach-breath", 0.45, 90),
            ("overhead-reach-breath", 0.57, 30), ("overhead-reach-breath", 0.68, 30),
            ("overhead-reach-breath", 0.8, 30),
            ("tiptoe-squat", 0.0, 25), ("tiptoe-squat", 0.14, 25), ("tiptoe-squat", 0.33, 60),
            ("tiptoe-squat", 0.53, 25), ("tiptoe-squat", 0.53, 90), ("tiptoe-squat", 0.53, 0),
            ("tiptoe-squat", 0.53, 180),
            ("big-arm-circles", 0.03, 50), ("big-arm-circles", 0.06, 50), ("big-arm-circles", 0.09, 50),
            ("big-arm-circles", 0.11, 50), ("big-arm-circles", 0.13, 50), ("big-arm-circles", 0.15, 50),
            ("big-arm-circles", 0.11, 0), ("big-arm-circles", 0.13, 0), ("big-arm-circles", 0.13, 180),
            ("big-arm-circles", 0.09, 0), ("big-arm-circles", 0.17, 50), ("big-arm-circles", 0.19, 50),
            ("big-arm-circles", 0.21, 50), ("big-arm-circles", 0.23, 50), ("big-arm-circles", 0.19, 0),
            ("big-arm-circles", 0.19, 180), ("big-arm-circles", 0.17, 90), ("big-arm-circles", 0.21, 90),
            ("woodchopper", 0.0, 30), ("woodchopper", 0.0, 0), ("woodchopper", 0.2, 60), ("woodchopper", 0.3, 60),
            ("woodchopper", 0.45, 60), ("woodchopper", 0.45, 0), ("woodchopper", 0.45, 90), ("woodchopper", 0.45, 180),
            ("close-grip-push-up", 0.0, 50), ("close-grip-push-up", 0.2, 50), ("close-grip-push-up", 0.44, 50),
            ("close-grip-push-up", 0.44, 0), ("close-grip-push-up", 0.44, 90), ("close-grip-push-up", 0.44, 130),
            ("close-grip-push-up", 0.0, 0),
            ("roll-up", 0.0, 60), ("roll-up", 0.12, 60), ("roll-up", 0.2, 60), ("roll-up", 0.28, 60),
            ("roll-up", 0.36, 60), ("roll-up", 0.5, 60), ("roll-up", 0.5, 90), ("roll-up", 0.5, 20),
            ("butterfly-stretch", 0.0, 20), ("butterfly-stretch", 0.5, 20), ("butterfly-stretch", 0.5, 70),
            ("butterfly-stretch", 0.5, 0), ("butterfly-stretch", 0.0, 70), ("butterfly-stretch", 0.5, 180),
            ("squat-calf-raise", 0.34, 25), ("squat-calf-raise", 0.34, 90), ("squat-calf-raise", 0.5, 25),
            ("squat-calf-raise", 0.62, 25), ("squat-calf-raise", 0.78, 25), ("squat-calf-raise", 0.78, 90),
            ("squat-calf-raise", 0.9, 25),
            ("push-up-leg-raise", 0.0, 50), ("push-up-leg-raise", 0.11, 50), ("push-up-leg-raise", 0.22, 50),
            ("push-up-leg-raise", 0.22, 90), ("push-up-leg-raise", 0.72, 50), ("push-up-leg-raise", 0.72, 90),
            ("push-up-leg-raise", 0.22, 180),
            ("rower-sit-up", 0.0, 60), ("rower-sit-up", 0.14, 60), ("rower-sit-up", 0.24, 60),
            ("rower-sit-up", 0.34, 60), ("rower-sit-up", 0.48, 60), ("rower-sit-up", 0.48, 90),
            ("rower-sit-up", 0.48, 20), ("rower-sit-up", 0.48, 0),
            ("plank-arm-leg-raise", 0.0, 60), ("plank-arm-leg-raise", 0.1, 60), ("plank-arm-leg-raise", 0.25, 60),
            ("plank-arm-leg-raise", 0.25, 90), ("plank-arm-leg-raise", 0.25, 0), ("plank-arm-leg-raise", 0.75, 60),
            ("plank-arm-leg-raise", 0.75, 90),
            ("side-leg-swings", 0.0, 10), ("side-leg-swings", 0.12, 10), ("side-leg-swings", 0.25, 10),
            ("side-leg-swings", 0.5, 10), ("side-leg-swings", 0.5, 90), ("side-leg-swings", 0.0, 90),
            ("side-leg-swings", 0.5, 180),
            ("lying-hamstring-stretch", 0.0, 60), ("lying-hamstring-stretch", 0.16, 60),
            ("lying-hamstring-stretch", 0.24, 60), ("lying-hamstring-stretch", 0.3, 60),
            ("lying-hamstring-stretch", 0.5, 60), ("lying-hamstring-stretch", 0.5, 90),
            ("lying-hamstring-stretch", 0.5, 0), ("lying-hamstring-stretch", 0.5, 300),
            ("lying-hamstring-stretch", 0.5, 180),
            ("high-jumper", 0.0, 60), ("high-jumper", 0.1, 60), ("high-jumper", 0.2, 60), ("high-jumper", 0.3, 60),
            ("high-jumper", 0.4, 60), ("high-jumper", 0.5, 60), ("high-jumper", 0.59, 60), ("high-jumper", 0.68, 60),
            ("high-jumper", 0.77, 60), ("high-jumper", 0.89, 60), ("high-jumper", 0.59, 10), ("high-jumper", 0.4, 10),
            ("squat-toe-touch", 0.0, 60), ("squat-toe-touch", 0.21, 60), ("squat-toe-touch", 0.6, 60),
            ("squat-toe-touch", 0.75, 60), ("squat-toe-touch", 0.75, 90), ("squat-toe-touch", 0.75, 20),
            ("squat-toe-touch", 0.9, 60),
            ("side-plank-leg-raise", 0.0, 0), ("side-plank-leg-raise", 0.2, 0), ("side-plank-leg-raise", 0.43, 0),
            ("side-plank-leg-raise", 0.43, 40), ("side-plank-leg-raise", 0.43, 320), ("side-plank-leg-raise", 0.7, 0),
            ("standing-knee-hug", 0.0, 40), ("standing-knee-hug", 0.08, 40), ("standing-knee-hug", 0.14, 40),
            ("standing-knee-hug", 0.25, 40), ("standing-knee-hug", 0.25, 90), ("standing-knee-hug", 0.25, 0),
            ("standing-knee-hug", 0.4, 40), ("standing-knee-hug", 0.75, 40),
            ("side-lying-quad-stretch", 0.0, 40), ("side-lying-quad-stretch", 0.15, 40),
            ("side-lying-quad-stretch", 0.3, 40), ("side-lying-quad-stretch", 0.5, 40),
            ("side-lying-quad-stretch", 0.5, 0), ("side-lying-quad-stretch", 0.5, 140),
            ("side-lying-quad-stretch", 0.5, 180), ("side-lying-quad-stretch", 0.5, 220),
            ("lying-twist", 0.0, 60), ("lying-twist", 0.12, 60), ("lying-twist", 0.2, 60), ("lying-twist", 0.3, 60),
            ("lying-twist", 0.5, 60), ("lying-twist", 0.5, 0), ("lying-twist", 0.5, 120), ("lying-twist", 0.5, 300),
            ("lying-twist", 0.5, 180),
            ("dead-hang", 0.0, 25), ("dead-hang", 0.0, 90),
            ("pull-up", 0.0, 25), ("pull-up", 0.22, 25), ("pull-up", 0.46, 25), ("pull-up", 0.46, 90),
            ("pull-up", 0.46, 160),
            ("hanging-knee-raise", 0.2, 40), ("hanging-knee-raise", 0.45, 40), ("hanging-knee-raise", 0.45, 90),
            ("bar-dip", 0.0, 30), ("bar-dip", 0.45, 30), ("bar-dip", 0.45, 90), ("bar-dip", 0.22, 60),
            ("inverted-row", 0.0, 60), ("inverted-row", 0.0, 90), ("inverted-row", 0.44, 60),
            ("inverted-row", 0.44, 90), ("inverted-row", 0.44, 20), ("inverted-row", 0.22, 60),
            ("goblet-squat", 0.0, 25), ("goblet-squat", 0.0, 90), ("goblet-squat", 0.44, 25),
            ("goblet-squat", 0.44, 90), ("goblet-squat", 0.2, 60),
            ("dumbbell-row", 0.0, 60), ("dumbbell-row", 0.0, 90), ("dumbbell-row", 0.44, 60),
            ("dumbbell-row", 0.44, 90), ("dumbbell-row", 0.44, 0), ("dumbbell-row", 0.44, 150),
            ("dumbbell-floor-press", 0.0, 60), ("dumbbell-floor-press", 0.0, 0), ("dumbbell-floor-press", 0.45, 60),
            ("dumbbell-floor-press", 0.45, 0), ("dumbbell-floor-press", 0.22, 90),
            ("dumbbell-shoulder-press", 0.0, 0), ("dumbbell-shoulder-press", 0.0, 60),
            ("dumbbell-shoulder-press", 0.45, 0), ("dumbbell-shoulder-press", 0.45, 60),
            ("dumbbell-shoulder-press", 0.22, 25),
            ("dumbbell-deadlift", 0.0, 25), ("dumbbell-deadlift", 0.0, 90), ("dumbbell-deadlift", 0.15, 90),
            ("dumbbell-deadlift", 0.25, 90), ("dumbbell-deadlift", 0.46, 90), ("dumbbell-deadlift", 0.46, 40),
            ("dumbbell-curl", 0.0, 25), ("dumbbell-curl", 0.0, 90), ("dumbbell-curl", 0.45, 25),
            ("dumbbell-curl", 0.45, 90), ("dumbbell-curl", 0.22, 60),
            ("dumbbell-triceps-extension", 0.0, 60), ("dumbbell-triceps-extension", 0.44, 60),
            ("dumbbell-triceps-extension", 0.44, 90), ("dumbbell-triceps-extension", 0.44, 0),
            ("dumbbell-triceps-extension", 0.22, 60),
            ("dumbbell-lunge", 0.0, 25), ("dumbbell-lunge", 0.25, 25), ("dumbbell-lunge", 0.25, 90),
            ("dumbbell-lunge", 0.75, 60),
            ("dumbbell-russian-twist", 0.0, 0), ("dumbbell-russian-twist", 0.25, 0),
            ("dumbbell-russian-twist", 0.25, 60), ("dumbbell-russian-twist", 0.75, 60),
            ("dumbbell-russian-twist", 0.0, 90), ("dumbbell-russian-twist", 0.12, 40),
            ("barbell-squat", 0.0, 30), ("barbell-squat", 0.44, 30), ("barbell-squat", 0.44, 90), ("barbell-squat", 0.44, 160),
            ("barbell-row", 0.0, 62), ("barbell-row", 0.44, 62), ("barbell-row", 0.44, 20), ("barbell-row", 0.2, 90),
            ("barbell-floor-press", 0.0, 58), ("barbell-floor-press", 0.45, 58), ("barbell-floor-press", 0.2, 0),
            ("barbell-floor-press", 0.45, 100),
            ("barbell-overhead-press", 0.0, 15), ("barbell-overhead-press", 0.0, 90), ("barbell-overhead-press", 0.22, 90),
            ("barbell-overhead-press", 0.45, 15), ("barbell-overhead-press", 0.45, 90),
            ("barbell-deadlift", 0.0, 65), ("barbell-deadlift", 0.46, 65), ("barbell-deadlift", 0.46, 20),
            ("barbell-deadlift", 0.25, 90),
            ("barbell-curl", 0.0, 40), ("barbell-curl", 0.25, 40), ("barbell-curl", 0.45, 40), ("barbell-curl", 0.45, 90),
            ("barbell-triceps-extension", 0.0, 58), ("barbell-triceps-extension", 0.44, 58),
            ("barbell-triceps-extension", 0.44, 100), ("barbell-triceps-extension", 0.22, 20),
            ("barbell-lunge", 0.0, 58), ("barbell-lunge", 0.25, 58), ("barbell-lunge", 0.25, 100), ("barbell-lunge", 0.75, 58),
            ("barbell-glute-bridge", 0.0, 58), ("barbell-glute-bridge", 0.45, 58), ("barbell-glute-bridge", 0.45, 100),
            ("barbell-glute-bridge", 0.45, 10)]

# the hand on what it holds, from near: (exercise, t, camera yaw)
GRIPS = [("dumbbell-curl", 0.0, 20), ("dumbbell-curl", 0.0, 110), ("dumbbell-curl", 0.45, 70),
         ("dumbbell-lunge", 0.0, 60), ("dumbbell-lunge", 0.0, 150),
         ("dumbbell-shoulder-press", 0.0, 40), ("goblet-squat", 0.0, 50), ("dumbbell-russian-twist", 0.0, 30),
         ("pull-up", 0.0, 10), ("pull-up", 0.0, 100), ("pull-up", 0.0, 190), ("pull-up", 0.46, 70),
         ("bar-dip", 0.0, 10), ("bar-dip", 0.0, 100), ("bar-dip", 0.0, 200), ("bar-dip", 0.45, 70),
         ("inverted-row", 0.0, 10), ("inverted-row", 0.0, 110), ("inverted-row", 0.44, 70),
         ("barbell-squat", 0.0, 150), ("barbell-squat", 0.0, 60), ("barbell-deadlift", 0.0, 20),
         ("barbell-curl", 0.45, 60), ("barbell-overhead-press", 0.0, 50), ("barbell-floor-press", 0.45, 30),
         ("barbell-glute-bridge", 0.45, 50)]


# --------------------------------------------------------------------------------------------
# Output
# --------------------------------------------------------------------------------------------

def export_glb(path, objects):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objects:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    wanted = {
        "filepath": path, "export_format": "GLB", "use_selection": True, "export_yup": True,
        "export_apply": False, "export_skins": True, "export_animations": True,
        "export_animation_mode": "NLA_TRACKS", "export_force_sampling": True,
        "export_optimize_animation_size": False,
        "export_morph": False, "export_texcoords": False, "export_tangents": False,
        "export_materials": "EXPORT", "export_cameras": False, "export_lights": False,
        "export_extras": False, "export_def_bones": False, "export_rest_position_armature": True,
        "export_anim_slide_to_zero": True, "export_bake_animation": False,
    }
    known = bpy.ops.export_scene.gltf.get_rna_type().properties.keys()
    skipped = sorted(k for k in wanted if k not in known)
    if skipped:
        print("exporter does not know:", ", ".join(skipped))
    bpy.ops.export_scene.gltf(**{k: v for k, v in wanted.items() if k in known})


def slim_glb(path, apparatus=None, held=None):
    """Drops what the exporter writes but the viewer never needs: animation channels that only
    repeat the rest pose (all scale, all translation except the root's, rotation of bones that
    stay put) and duplicate time arrays. A clip then costs what actually moves in it.

    What an exercise is done on goes in beside its clip, as the clip's `extras`: `rods`, each
    [start x, y, z, end x, y, z, radius] in metres, in the axes of the model (Y up). What it is
    done with, in the hands, goes there as `held`: each [bone, start x, y, z, end x, y, z,
    radius], the ends being points of the rest pose that the bone takes along, as it takes the
    skin."""
    import json
    import struct

    raw = open(path, "rb").read()
    json_len = struct.unpack_from("<I", raw, 12)[0]
    doc = json.loads(raw[20:20 + json_len])
    bin_len = struct.unpack_from("<I", raw, 20 + json_len)[0]
    blob = raw[28 + json_len:28 + json_len + bin_len]
    width = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}
    size = {5120: 1, 5121: 1, 5122: 2, 5123: 2, 5125: 4, 5126: 4}

    def span(index):
        acc = doc["accessors"][index]
        view = doc["bufferViews"][acc["bufferView"]]
        start = view.get("byteOffset", 0) + acc.get("byteOffset", 0)
        return start, acc["count"] * width[acc["type"]] * size[acc["componentType"]]

    def floats(index):
        acc = doc["accessors"][index]
        start, length = span(index)
        n = width[acc["type"]]
        values = struct.unpack_from(f"<{length // 4}f", blob, start)
        return [values[i * n:(i + 1) * n] for i in range(acc["count"])]

    rest = {"translation": (0, 0, 0), "rotation": (0, 0, 0, 1), "scale": (1, 1, 1)}
    for anim in doc.get("animations", []):
        kept = []
        for channel in anim["channels"]:
            what = channel["target"]["path"]
            base = doc["nodes"][channel["target"]["node"]].get(what, rest[what])
            keys = floats(anim["samplers"][channel["sampler"]]["output"])
            idle = all(max(abs(a - b) for a, b in zip(k, base)) < 1e-5 for k in keys)
            if what == "rotation" and not idle:   # q and -q are the same rotation
                idle = all(max(abs(a + b) for a, b in zip(k, base)) < 1e-5 for k in keys)
            if not idle:
                kept.append(channel)
        used = sorted({c["sampler"] for c in kept})
        anim["samplers"] = [anim["samplers"][i] for i in used]
        for c in kept:
            c["sampler"] = used.index(c["sampler"])
        anim["channels"] = kept
        def row(a, b, radius):
            return [round(v, 4) for v in (a[0], a[2], -a[1], b[0], b[2], -b[1], radius)]

        extras = {}
        rods = (apparatus or {}).get(anim["name"])
        if rods:
            extras["rods"] = [row(*rod) for rod in rods]
        carried = (held or {}).get(anim["name"])
        if carried:
            extras["held"] = [[bone] + row(*rod) for bone, rows in carried for rod in rows]
        if extras:
            anim["extras"] = extras

    # rebuild the buffer from the accessors still referenced, sharing identical ones
    refs = []   # (container, key) pairs that hold an accessor index
    for mesh in doc["meshes"]:
        for prim in mesh["primitives"]:
            refs += [(prim["attributes"], k) for k in prim["attributes"]]
            if "indices" in prim:
                refs.append((prim, "indices"))
    for skin in doc.get("skins", []):
        if "inverseBindMatrices" in skin:
            refs.append((skin, "inverseBindMatrices"))
    for anim in doc.get("animations", []):
        for sampler in anim["samplers"]:
            refs += [(sampler, "input"), (sampler, "output")]

    accessors, views, chunks, seen, offset = [], [], [], {}, 0
    for container, key in refs:
        old = container[key]
        acc = dict(doc["accessors"][old])
        start, length = span(old)
        payload = blob[start:start + length]
        target = doc["bufferViews"][acc["bufferView"]].get("target")
        ident = (acc["type"], acc["componentType"], acc["count"], target, payload)
        if ident not in seen:
            view = {"buffer": 0, "byteOffset": offset, "byteLength": length}
            if target is not None:
                view["target"] = target
            pad = (-length) % 4
            chunks.append(payload + b"\0" * pad)
            offset += length + pad
            acc["bufferView"] = len(views)
            acc.pop("byteOffset", None)
            views.append(view)
            seen[ident] = len(accessors)
            accessors.append(acc)
        container[key] = seen[ident]
    doc["accessors"], doc["bufferViews"] = accessors, views
    blob = b"".join(chunks)
    doc["buffers"] = [{"byteLength": len(blob)}]

    text = json.dumps(doc, separators=(",", ":")).encode("utf-8")
    text += b" " * ((-len(text)) % 4)
    out = struct.pack("<4sII", b"glTF", 2, 28 + len(text) + len(blob))
    out += struct.pack("<I4s", len(text), b"JSON") + text + struct.pack("<I4s", len(blob), b"BIN\0") + blob
    open(path, "wb").write(out)
    return {a["name"]: len(a["channels"]) for a in doc.get("animations", [])}


def render_previews(folder, rig, exercises):
    os.makedirs(folder, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x = scene.render.resolution_y = 640
    scene.render.film_transparent = False
    shading = scene.display.shading
    shading.light, shading.color_type = "STUDIO", "MATERIAL"
    shading.show_cavity, shading.show_shadows = True, False   # a hard shadow reads as a hole in the cloth
    shading.background_type, shading.background_color = "VIEWPORT", (0.96, 0.94, 0.90)
    scene.view_settings.view_transform = "Standard"   # colours as written, not graded like film
    scene.world = bpy.data.worlds.new("w")
    scene.world.color = (0.96, 0.94, 0.90)

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 70
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    floor = bpy.data.meshes.new("floor")
    floor.from_pydata([(-3, -3, 0), (3, -3, 0), (3, 3, 0), (-3, 3, 0)], [], [(0, 1, 2, 3)])
    floor.materials.append(make_material("floor", (0.90, 0.87, 0.82)))
    scene.collection.objects.link(bpy.data.objects.new("floor", floor))

    # the rest pose from the front, the side and the back, the face, then the listed moments;
    # with only some of the exercises asked for (--only), their moments alone
    shots = []
    if len(exercises) == len(EXERCISES):
        shots += [("rest", None, 0.0, yaw, None) for yaw in (0, 90, 180)]
        shots += [("face", None, 0.0, yaw, ("head", 0.09, 1.15)) for yaw in (0, 40, 90, 150)]
        shots += [("shirt", None, 0.0, yaw, ("chest", 0.12, 2.3)) for yaw in (0, 60, 180)]
        shots += [("shirt", exercises["squat"], 0.44, yaw, ("chest", 0.12, 2.3)) for yaw in (25, 110)]
    shots += [(n, exercises[n], t, yaw, None) for n, t, yaw in PREVIEWS if n in exercises]
    shots += [(n, exercises[n], t, yaw, ("hand_l", -0.06, 1.25)) for n, t, yaw in GRIPS if n in exercises]
    metal = make_material("apparatus", (0.42, 0.46, 0.49))
    for name, exercise, t, yaw, close in shots:
        delta = rig.apply(exercise[1](t) if exercise else {})
        rods = [rod_object(*row, metal) for row in APPARATUS[name](rig)] if name in APPARATUS else []
        stands = bool(rods)       # an apparatus that stands on the floor has to fit into the picture
        for bone, rows in HELD[name](rig) if name in HELD else []:
            rods += [rod_object(delta[bone] @ a, delta[bone] @ b, radius, metal) for a, b, radius in rows]
        if close:
            bone, up, distance = close
            centre, lift = delta[bone] @ (rig.head[bone] + Vector((0, 0, up))), 0.05
        else:
            # aim at the middle of the joints so floor exercises stay in frame
            points = [delta[b] @ rig.head[b] for b in rig.order]
            centre, distance, lift = sum(points, Vector()) / len(points), 6.2 if stands else 4.6, 0.7
        a = math.radians(yaw)
        cam.location = centre + Vector((math.sin(a) * distance, -math.cos(a) * distance, lift))
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(folder, f"{name}_{int(t * 100):03d}_{yaw:03d}.png")
        bpy.ops.render.render(write_still=True)
        for made in rods:
            bpy.data.objects.remove(made, do_unlink=True)


def report(rig, exercises):
    """Prints, for each exercise: how far the balls of the feet travel and how low they get, as
    evaluated by Blender itself (not by the solver); the lowest joint of the whole clip; and how
    far the worst target of an arm or a leg lay beyond its reach (it should not)."""
    arm = rig.arm
    for name, (frames, pose_at) in exercises.items():
        worst, low, first = 0.0, 1e9, {}
        rig.miss, floor = -1.0, (1e9, "")
        for frame in range(frames):
            _, delta = rig.solve(pose_at(frame / frames))
            floor = min(floor, min(((delta[b] @ rig.head[b]).z, b) for b in rig.order))
        missed = max(rig.miss, 0.0)
        for frame in range(0, frames, 5):
            rig.apply(pose_at(frame / frames))
            for side, sx in (("l", 1.0), ("r", -1.0)):
                pb = arm.pose.bones[f"foot_{side}"]
                posed = pb.matrix @ pb.bone.matrix_local.inverted() @ rig.ball(sx)
                low = min(low, posed.z)
                worst = max(worst, (posed - first.setdefault(side, posed.copy())).length)
        print(f"[{name}] ball of the foot drifts {worst * 1000:.1f} mm, lowest {low * 1000:.1f} mm above the floor; "
              f"lowest joint {floor[1]} at {floor[0] * 1000:.0f} mm; reach missed by {missed * 1000:.1f} mm")


def build(recipe, args):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.render.fps = FPS

    person = human.load(args.mh, recipe)
    fig = {**recipe, **person.proportions}
    print(f"figure {fig['id']}: {fig['height']:.3f} m tall, hip joints {fig['hip_z']:.3f} m up and "
          f"{2 * fig['hip_x']:.3f} m apart, thigh {fig['hip_z'] - fig['knee_z']:.3f}, shin {fig['knee_z'] - fig['ankle_z']:.3f}, "
          f"upper arm {fig['upper_arm']:.3f}, forearm {fig['forearm']:.3f}")
    arm_obj, body, bones, order = build_objects(fig, person)
    fig["lie"] = lying_depths(fig, body)
    fig["bar"] = bar_rests(fig, body)
    print(f"figure {fig['id']} under a bar: on the upper back {fig['bar']['yoke']}, at the collarbones {fig['bar']['collar']}, "
          f"in the fold of the hips {fig['bar']['lap']}, the face {fig['bar']['face']:.3f} m in front; "
          f"neck {fig['spine']['neck']}, front of the pelvis {fig['lie']['front']:.3f}")
    print(f"figure {fig['id']} lying: seat {fig['lie']['seat']:.3f} and shoulder blades {fig['lie']['back']:.3f} m "
          f"behind the joints, chest {fig['lie']['chest']:.3f} m in front of the shoulders; "
          f"shoulder joint at {tuple(round(v, 3) for v in fig['shoulder'])}, ball of the foot {fig['ball']}, "
          f"ankle {fig['ankle_z']:.3f}, hand {fig['hand']:.3f}")
    rig = Rig(fig, arm_obj, bones, order)
    wanted = args.only.split(",") if args.only else list(EXERCISES)
    exercises = {name: EXERCISES[name](rig) for name in wanted}

    # Checks and previews pose the armature by hand, so they run before any action exists:
    # once the NLA tracks are there, every frame change puts the top track back on the bones.
    report(rig, exercises)
    if args.preview:
        render_previews(os.path.join(args.preview, fig["id"]), rig, exercises)
    rig.apply({})

    for name, (frames, pose_at) in exercises.items():
        rig.write_action(name, frames, pose_at)

    os.makedirs(args.out, exist_ok=True)
    path = os.path.join(args.out, f"figure-{fig['id']}.glb")
    export_glb(path, [arm_obj, body])
    exported = os.path.getsize(path)
    channels = slim_glb(path, {name: APPARATUS[name](rig) for name in exercises if name in APPARATUS},
                        {name: HELD[name](rig) for name in exercises if name in HELD})
    tris = triangles(body)
    print(f"wrote {path}: {os.path.getsize(path) / 1024:.0f} KB (exporter gave {exported / 1024:.0f} KB), "
          f"{len(body.data.vertices)} vertices, {tris} triangles, channels per clip {channels}")


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--mh", required=True, help="the unpacked MPFB add-on: the folder that holds `data`")
    parser.add_argument("--out", required=True)
    parser.add_argument("--preview")
    parser.add_argument("--figure", choices=sorted(FIGURES), help="one figure only; all of them when left out")
    parser.add_argument("--only", help="exercises by name, comma-separated: a model with these clips alone, for trying "
                                       "a motion out (give it an --out of its own, never the app's folder)")
    args = parser.parse_args(argv)
    for key in [args.figure] if args.figure else sorted(FIGURES):
        build(FIGURES[key], args)


main()
