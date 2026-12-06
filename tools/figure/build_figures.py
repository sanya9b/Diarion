"""Builds the exercise figures for the workouts module (spec 22, D6/D7, R9).

Run with Blender 4.5, never with plain Python:

    blender -b --factory-startup -P tools/figure/build_figures.py -- \
        --mh D:/WORK/tools/mpfb --out Resources/Raw/figure [--preview D:/WORK/tmp/figure-proto/preview]

What it makes:

  * two people, a man and a woman: MakeHuman's base mesh (CC0), shaped by the recipes below, in a
    T-shirt and shorts cut from MakeHuman's own "tights" shell, with its eyes and a hair cap.
    `human.py` reads the data files and stands the body in the rig's rest pose; `--mh` says where the
    unpacked MPFB add-on is;
  * an armature of 21 bones, measured from the body's own joints;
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


class Rig:
    def __init__(self, fig, arm_obj, bones, order):
        self.fig, self.arm, self.bones, self.order = fig, arm_obj, bones, order
        self.head = {n: bones[n][0] for n in order}
        self.parent = {n: bones[n][2] for n in order}
        self.rest = {n: arm_obj.data.bones[n].matrix_local.copy() for n in order}
        self.thigh_len = fig["hip_z"] - fig["knee_z"]
        self.shin_len = fig["knee_z"] - fig["ankle_z"]

    def ankle(self, sx, x=None, y=0.0):
        return Vector(((self.fig["hip_x"] if x is None else x) * sx, y, self.fig["ankle_z"]))

    def ball(self, sx):
        return Vector((self.fig["hip_x"] * sx, self.fig["ball"][0], self.fig["ball"][1]))

    def solve(self, pose):
        """pose keys: rot {bone: L()/W()}, root_loc Vector, legs {side: (ankle target, knee hint)},
        pin (bone, rest point, target). Returns ({bone: local 4x4 in armature space}, {bone: delta})."""
        rot = pose.get("rot", {})
        legs = pose.get("legs", {})
        total = {}   # world rotation of each bone relative to rest
        local = {}   # each bone's own transform about its head, parent taken as at rest
        delta = {}   # maps a rest point carried by the bone to where it ends up
        shift = Matrix.Translation(pose.get("root_loc", Vector((0, 0, 0))))
        ik = {}

        for name in self.order:
            parent = self.parent[name]
            parent_rot = total[parent] if parent else Matrix.Identity(3)
            side = name[-1]
            if name.startswith("thigh_") and side in legs:
                hip = delta[parent] @ self.head[name]
                ik[side] = self._leg_ik(hip, *legs[side])
            if name.startswith(("thigh_", "shin_")) and side in ik:
                mode, m = "world", ik[side][0 if name.startswith("thigh_") else 1]
            else:
                mode, m = rot.get(name, ("local", Matrix.Identity(3)))
            if mode == "world":
                own, total[name] = parent_rot.inverted() @ m, m
            else:
                own, total[name] = m, parent_rot @ m
            pivot = Matrix.Translation(self.head[name])
            local[name] = pivot @ own.to_4x4() @ pivot.inverted()
            if parent:
                delta[name] = delta[parent] @ local[name]
            else:
                local[name] = shift @ local[name]
                delta[name] = local[name]

        if "pin" in pose:
            bone, point, target = pose["pin"]
            move = Matrix.Translation(Vector(target) - delta[bone] @ Vector(point))
            root = self.order[0]
            local[root] = move @ local[root]
            delta = {n: move @ d for n, d in delta.items()}
        return local, delta

    def _leg_ik(self, hip, target, hint):
        l1, l2 = self.thigh_len, self.shin_len
        to = Vector(target) - hip
        dist = max(abs(l1 - l2) + 1e-4, min(l1 + l2 - 1e-4, to.length))
        along = to.normalized()
        a = (l1 * l1 - l2 * l2 + dist * dist) / (2.0 * dist)
        h = math.sqrt(max(l1 * l1 - a * a, 0.0))
        hint = Vector(hint)
        bend = (hint - along * hint.dot(along)).normalized()
        knee = hip + along * a + bend * h
        ankle = hip + along * dist
        down, forward = Vector((0, 0, -1)), Vector((0, -1, 0))
        rest = Matrix((down, forward, down.cross(forward))).transposed()

        def frame(direction):
            fwd = (bend - direction * bend.dot(direction)).normalized()
            posed = Matrix((direction, fwd, direction.cross(fwd))).transposed()
            return posed @ rest.transposed()

        return frame((knee - hip).normalized()), frame((ankle - knee).normalized())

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


EXERCISES = {"squat": squat, "plank": plank}

# what the preview renders show: (exercise, t, camera yaw in degrees; 0 is the front, 90 the figure's left side)
PREVIEWS = [("squat", 0.0, 25), ("squat", 0.44, 25), ("squat", 0.44, 90), ("squat", 0.2, 60),
            ("plank", 0.0, 90), ("plank", 0.0, 40)]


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


def slim_glb(path):
    """Drops what the exporter writes but the viewer never needs: animation channels that only
    repeat the rest pose (all scale, all translation except the root's, rotation of bones that
    stay put) and duplicate time arrays. A clip then costs what actually moves in it."""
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

    # the rest pose from the front, the side and the back, the face, then the listed moments
    shots = [("rest", None, 0.0, yaw, None) for yaw in (0, 90, 180)]
    shots += [("face", None, 0.0, yaw, ("head", 0.09, 1.15)) for yaw in (0, 40, 90, 150)]
    shots += [("shirt", None, 0.0, yaw, ("chest", 0.12, 2.3)) for yaw in (0, 60, 180)]
    shots += [("shirt", exercises["squat"], 0.44, yaw, ("chest", 0.12, 2.3)) for yaw in (25, 110)]
    shots += [(n, exercises[n], t, yaw, None) for n, t, yaw in PREVIEWS]
    for name, exercise, t, yaw, close in shots:
        delta = rig.apply(exercise[1](t) if exercise else {})
        if close:
            bone, up, distance = close
            centre, lift = delta[bone] @ (rig.head[bone] + Vector((0, 0, up))), 0.05
        else:
            # aim at the middle of the joints so floor exercises stay in frame
            points = [delta[b] @ rig.head[b] for b in rig.order]
            centre, distance, lift = sum(points, Vector()) / len(points), 4.6, 0.7
        a = math.radians(yaw)
        cam.location = centre + Vector((math.sin(a) * distance, -math.cos(a) * distance, lift))
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(folder, f"{name}_{int(t * 100):03d}_{yaw:03d}.png")
        bpy.ops.render.render(write_still=True)


def report(rig, exercises):
    """Prints how far the planted points wander, as evaluated by Blender itself (not by the solver)."""
    arm = rig.arm
    for name, (frames, pose_at) in exercises.items():
        worst, low, first = 0.0, 1e9, {}
        for frame in range(0, frames, 5):
            rig.apply(pose_at(frame / frames))
            for side, sx in (("l", 1.0), ("r", -1.0)):
                pb = arm.pose.bones[f"foot_{side}"]
                posed = pb.matrix @ pb.bone.matrix_local.inverted() @ rig.ball(sx)
                low = min(low, posed.z)
                worst = max(worst, (posed - first.setdefault(side, posed.copy())).length)
        print(f"[{name}] ball of the foot drifts {worst * 1000:.1f} mm, lowest {low * 1000:.1f} mm above the floor")


def build(recipe, args):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.render.fps = FPS

    person = human.load(args.mh, recipe)
    fig = {**recipe, **person.proportions}
    print(f"figure {fig['id']}: {fig['height']:.3f} m tall, hip joints {fig['hip_z']:.3f} m up and "
          f"{2 * fig['hip_x']:.3f} m apart, thigh {fig['hip_z'] - fig['knee_z']:.3f}, shin {fig['knee_z'] - fig['ankle_z']:.3f}, "
          f"upper arm {fig['upper_arm']:.3f}, forearm {fig['forearm']:.3f}")
    arm_obj, body, bones, order = build_objects(fig, person)
    rig = Rig(fig, arm_obj, bones, order)
    exercises = {name: make(rig) for name, make in EXERCISES.items()}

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
    channels = slim_glb(path)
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
    args = parser.parse_args(argv)
    for key in [args.figure] if args.figure else sorted(FIGURES):
        build(FIGURES[key], args)


main()
