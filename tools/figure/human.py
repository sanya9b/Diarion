"""The body the figure wears (spec 22, D7): MakeHuman's base mesh, shaped, dressed and stood in
the rest pose the rig expects.

Nothing here needs Blender; it is numpy over three kinds of MakeHuman data files:

  * `3dobjs/base.obj`: the body plus "helper" shells MakeHuman keeps for fitting things onto it.
    The figure uses the body, the eyeballs and, for its clothes, pieces of the "tights" shell,
    which covers the body from the neck to the wrists and the toes;
  * `targets/**.target.gz`: shapes, as offsets per vertex. A figure is the base plus a few of them;
  * `rigs/standard/weights.game_engine.json`: hand-painted weights for a 53-bone rig, folded here
    onto the figure's 27 bones (the four fingers of a hand into two pieces, one that bends at the
    knuckles and one that bends in the middle of the fingers; the thumb into one; and so on).

All of it is CC0 ("All core assets are shared under Creative Commons, CC0",
https://static.makehumancommunity.org/about/license.html). The files are not copied into this
repository: they are read from an unpacked MPFB add-on (see tools/figure/README.md), and only the
finished model is committed.

MakeHuman models a person with the arms out and bent and the legs apart. The rig wants the legs
straight down under the hips and the arms straight, a fixed angle away from the body, because then
"the ankle is under the hip" is a number and not an approximation. `stand()` moves the body there
with the same weights that will animate it, so the rest pose and the skeleton agree exactly.

Axes on the way out are Blender's: Z up, the figure faces -Y, +X is the figure's left; metres.
"""

import gzip
import json
import math
import os

import numpy as np

BONES = ["hips", "spine", "chest", "neck", "head"] + [
    f"{name}_{side}" for side in ("l", "r")
    for name in ("shoulder", "upper_arm", "forearm", "hand", "fingers", "fingertips", "thumb",
                 "thigh", "shin", "foot", "toe")
]

# MakeHuman's "game engine" rig -> the figure's bones. What is not listed is a finger: see _fold().
_FOLD = {
    "Root": "hips", "pelvis": "hips", "spine_01": "spine", "spine_02": "spine", "spine_03": "chest",
    "neck_01": "neck", "head": "head",
    "clavicle": "shoulder", "upperarm": "upper_arm", "lowerarm": "forearm", "hand": "hand",
    "thigh": "thigh", "calf": "shin", "foot": "foot", "ball": "toe",
}

# base.obj lists the body first; everything after it is helper geometry
BODY = 13380

DOWN = np.array([0.0, 0.0, -1.0])
FRONT = np.array([0.0, -1.0, 0.0])


def _to_blender(points):
    """MakeHuman is Y up, facing +Z, in decimetres."""
    p = np.asarray(points, dtype=np.float64)
    return np.stack([p[..., 0], -p[..., 2], p[..., 1]], axis=-1) * 0.1


def _unit(v):
    return v / np.linalg.norm(v)


def _turn(a, b):
    """The shortest rotation that takes direction `a` to direction `b`."""
    a, b = _unit(a), _unit(b)
    axis = np.cross(a, b)
    s, c = np.linalg.norm(axis), float(np.dot(a, b))
    if s < 1e-9:
        return np.eye(3)
    k = axis / s
    K = np.array([[0, -k[2], k[1]], [k[2], 0, -k[0]], [-k[1], k[0], 0]])
    return np.eye(3) + s * K + (1 - c) * (K @ K)


def _fold(name):
    side = name[-2:] if name.endswith(("_l", "_r")) else ""
    stem = name[:-2] if side else name
    if stem in _FOLD:
        return _FOLD[stem] + side
    finger, _, segment = stem.partition("_")     # thumb_01_l, index_02_r, ...
    if finger == "thumb":
        return "thumb" + side
    # the four fingers bend together: the segments next to the palm, and the rest of each finger
    return ("fingers" if segment == "01" else "fingertips") + side


class Human:
    """What `load()` returns: vertices in the rig's rest pose, faces by part, weights, proportions."""

    def __init__(self):
        self.points = None      # (n, 3) every vertex of base.obj, in the rest pose, metres
        self.weights = None     # (n, len(BONES))
        self.groups = {}        # MakeHuman group name -> list of faces (vertex index lists)
        self.proportions = {}   # what skeleton() reads


def _read_obj(path):
    points, groups, current = [], {}, None
    with open(path, encoding="utf-8") as f:
        for line in f:
            if line.startswith("v "):
                points.append([float(v) for v in line.split()[1:4]])
            elif line.startswith("g "):
                current = groups.setdefault(line.split()[1], [])
            elif line.startswith("f "):
                current.append([int(part.split("/")[0]) - 1 for part in line.split()[1:]])
    return np.array(points), groups


def _add_target(points, path, amount):
    with gzip.open(path, "rt", encoding="utf-8") as f:
        rows = [line.split() for line in f if line.strip() and not line.startswith("#")]
    if not rows:
        return
    index = np.array([int(r[0]) for r in rows])
    points[index] += amount * np.array([[float(v) for v in r[1:4]] for r in rows])


def _read_weights(path, count):
    with open(path, encoding="utf-8") as f:
        data = json.load(f)["weights"]
    weights = np.zeros((count, len(BONES)))
    for bone, pairs in data.items():
        if not pairs:
            continue
        column = BONES.index(_fold(bone))
        pairs = np.array(pairs)
        np.add.at(weights[:, column], pairs[:, 0].astype(int), pairs[:, 1])
    total = weights.sum(axis=1, keepdims=True)
    total[total == 0] = 1.0
    return weights / total


def load(root, figure):
    """`root` is the unpacked MPFB add-on (the folder that holds `data`)."""
    data = os.path.join(root, "data")
    raw, groups = _read_obj(os.path.join(data, "3dobjs", "base.obj"))
    for name, amount in figure["shape"]:
        _add_target(raw, os.path.join(data, "targets", name + ".target.gz"), amount)
    points = _to_blender(raw)
    weights = _read_weights(os.path.join(data, "rigs", "standard", "weights.game_engine.json"), len(points))

    def joint(name):
        used = sorted({i for face in groups["joint-" + name] for i in face})
        return points[used].mean(axis=0)

    human = Human()
    human.groups = {name: faces for name, faces in groups.items() if not name.startswith("joint-")}
    human.points, human.proportions = _stand(points, weights, joint, figure)
    human.weights = weights
    return human


def _stand(points, weights, joint, figure):
    """Moves the body from MakeHuman's pose into the rig's rest pose and measures the skeleton."""
    angle = math.radians(figure["arm_angle"])
    moves = {name: (np.eye(3), np.zeros(3), np.zeros(3)) for name in BONES}   # rotation, from, to
    rest = {}

    for side, sx in (("l", 1.0), ("r", -1.0)):
        # leg: straight down from the hip joint, the foot flat and pointing ahead
        hip, knee, ankle = joint(f"{side}-upper-leg"), joint(f"{side}-knee"), joint(f"{side}-ankle")
        ball, tip = joint(f"{side}-foot-1"), joint(f"{side}-foot-2")
        thigh = _turn(knee - hip, DOWN)
        shin = _turn(thigh @ (ankle - knee), DOWN) @ thigh
        ahead = (tip - ankle) * np.array([1.0, 1.0, 0.0])
        foot = _turn(ahead, FRONT)
        knee_to = hip + DOWN * np.linalg.norm(knee - hip)
        ankle_to = knee_to + DOWN * np.linalg.norm(ankle - knee)
        ball_to = ankle_to + foot @ (ball - ankle)
        ball_to[0] = ankle_to[0]
        moves[f"thigh_{side}"] = (thigh, hip, hip)
        moves[f"shin_{side}"] = (shin, knee, knee_to)
        moves[f"foot_{side}"] = (foot, ankle, ankle_to)
        moves[f"toe_{side}"] = (foot, ball, ball_to)

        # arm: straight, `arm_angle` away from straight down, in the plane of the shoulders
        shoulder, elbow, wrist = joint(f"{side}-shoulder"), joint(f"{side}-elbow"), joint(f"{side}-hand")
        knuckle, fingertip = joint(f"{side}-finger-3-1"), joint(f"{side}-finger-3-4")
        along = np.array([math.sin(angle) * sx, 0.0, -math.cos(angle)])
        upper = _turn(elbow - shoulder, along)
        fore = _turn(upper @ (wrist - elbow), along) @ upper
        hand = _turn(fore @ (knuckle - wrist), along) @ fore
        elbow_to = shoulder + along * np.linalg.norm(elbow - shoulder)
        wrist_to = elbow_to + along * np.linalg.norm(wrist - elbow)
        moves[f"upper_arm_{side}"] = (upper, shoulder, shoulder)
        moves[f"forearm_{side}"] = (fore, elbow, elbow_to)
        for name in ("hand", "fingers", "fingertips", "thumb"):     # the fingers come along as they are
            moves[f"{name}_{side}"] = (hand, wrist, wrist_to)

        if sx > 0:
            def carried(name):
                """A joint of the hand, where the rest pose has it."""
                return hand @ (joint(f"{side}-{name}") - wrist) + wrist_to

            # MakeHuman numbers the fingers from the thumb (1) to the little finger (5), and the
            # joints of each from its root (1) to its tip (4). The four fingers bend together about
            # the line of their knuckles and again about the line of their middle joints.
            knuckles = [carried(f"finger-{n}-1") for n in (2, 3, 4, 5)]
            bends = [carried(f"finger-{n}-2") for n in (2, 3, 4, 5)]
            tips = [carried(f"finger-{n}-4") for n in (2, 3, 4, 5)]
            rest.update(hip=hip, knee=knee_to, ankle=ankle_to, ball=ball_to,
                        toe_tip=ankle_to + foot @ (tip - ankle),
                        clavicle=joint(f"{side}-clavicle"), shoulder=shoulder,
                        upper_arm=np.linalg.norm(elbow - shoulder), forearm=np.linalg.norm(wrist - elbow),
                        hand=np.linalg.norm(fingertip - wrist),
                        knuckles=np.mean(knuckles, axis=0), knuckle_axis=_unit(knuckles[0] - knuckles[3]),
                        bends=np.mean(bends, axis=0), bend_axis=_unit(bends[0] - bends[3]),
                        fingertips=np.mean(tips, axis=0),
                        thumb=carried("finger-1-1"), thumb_tip=carried("finger-1-4"))

    stood = np.zeros_like(points)
    for column, name in enumerate(BONES):
        turn, start, end = moves[name]
        stood += weights[:, column:column + 1] * ((points - start) @ turn.T + end)

    # the hip joints sit on y = 0 and the soles on z = 0: the rig counts from there
    feet = _weight_of(weights, ["foot_l", "toe_l", "foot_r", "toe_r"]) > 0.5
    shift = np.array([0.0, -rest["hip"][1], -stood[feet, 2].min()])
    stood += shift

    def at(point):
        return point + shift

    spine = {key: at(joint(name)) for key, name in (
        ("root", "pelvis"), ("waist", "spine-4"), ("chest", "spine-2"),
        ("neck", "neck"), ("head", "head"), ("top", "head-2"))}
    hip, shoulder, clavicle = at(rest["hip"]), at(rest["shoulder"]), at(rest["clavicle"])
    ball, toe_tip = at(rest["ball"]), at(rest["toe_tip"])
    proportions = {
        "spine": {key: (float(p[1]), float(p[2])) for key, p in spine.items()},
        "hip_x": float(hip[0]), "hip_z": float(hip[2]),
        "knee_z": float(at(rest["knee"])[2]), "ankle_z": float(at(rest["ankle"])[2]),
        "shoulder": tuple(float(v) for v in shoulder), "clavicle": tuple(float(v) for v in clavicle),
        "upper_arm": float(rest["upper_arm"]), "forearm": float(rest["forearm"]), "hand": float(rest["hand"]),
        # the left hand's: where the fingers bend (a point of each line and the way it runs, from the
        # little finger to the index), where they end, and the thumb from its root to its tip
        "knuckles": tuple(float(v) for v in at(rest["knuckles"])),
        "knuckle_axis": tuple(float(v) for v in rest["knuckle_axis"]),
        "bends": tuple(float(v) for v in at(rest["bends"])),
        "bend_axis": tuple(float(v) for v in rest["bend_axis"]),
        "fingertips": tuple(float(v) for v in at(rest["fingertips"])),
        "thumb": tuple(float(v) for v in at(rest["thumb"])),
        "thumb_tip": tuple(float(v) for v in at(rest["thumb_tip"])),
        "ball": (float(ball[1]), float(ball[2])), "toe_tip": (float(toe_tip[1]), float(toe_tip[2])),
        "eyes": [tuple(float(v) for v in at(joint(f"{side}-eye"))) for side in ("l", "r")],
        "height": float(stood[:BODY, 2].max()),
    }
    return stood, proportions


def _weight_of(weights, names):
    return weights[:, [BONES.index(n) for n in names]].sum(axis=1)


def _smooth(edge0, edge1, x):
    t = min(1.0, max(0.0, (x - edge0) / (edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def _between(table, x):
    """Piecewise-linear lookup in [(x, y), ...]."""
    if x <= table[0][0]:
        return table[0][1]
    for (x0, y0), (x1, y1) in zip(table, table[1:]):
        if x <= x1:
            return y0 + (y1 - y0) * (x - x0) / (x1 - x0)
    return table[-1][1]


class _Cloth:
    """Cuts faces along a line drawn on the body, so a hem is a straight edge and not a staircase
    of whole polygons. Vertices made by a cut get a position and weights between their neighbours."""

    def __init__(self, points, weights):
        self.points = [p for p in points]
        self.weights = [w for w in weights]
        self.away = [np.zeros(3) for _ in points]   # for a shell vertex: the way off the skin
        self._made = {}

    def _crossing(self, i, j, fi, fj, tag):
        key = (min(i, j), max(i, j), tag)
        if key not in self._made:
            t = fi / (fi - fj)
            self.points.append(self.points[i] + t * (self.points[j] - self.points[i]))
            self.weights.append(self.weights[i] + t * (self.weights[j] - self.weights[i]))
            self.away.append(self.away[i] + t * (self.away[j] - self.away[i]))
            self._made[key] = len(self.points) - 1
        return self._made[key]

    def keep(self, face, field, tag):
        """The part of `face` where `field` (a value per vertex) is not negative, or None.
        Returns (vertices, their field values)."""
        out, values = [], []
        for a, b in zip(face, face[1:] + face[:1]):
            fa, fb = field(a), field(b)
            if fa >= 0:
                out.append(a)
                values.append(fa)
            if (fa >= 0) != (fb >= 0):
                out.append(self._crossing(a, b, fa, fb, tag))
                values.append(0.0)
        return (out, values) if len(out) >= 3 else None

    def cut(self, faces, fields):
        """The pieces of `faces` where every one of `fields`, a list of (tag, field), is not
        negative. The values kept with a piece are those of the last field."""
        pieces = []
        for face in faces:
            piece = (face, None)
            for tag, field in fields:
                piece = self.keep(piece[0], field, tag)
                if not piece:
                    break
            if piece:
                pieces.append(piece)
        return pieces

    def lifted(self, pieces, offset):
        """Copies of the cut pieces, every vertex moved by `offset(vertex, field value)`:
        something that lies on the skin instead of being the skin."""
        copy, faces = {}, []
        for vertices, values in pieces:
            face = []
            for i, value in zip(vertices, values):
                if i not in copy:
                    self.points.append(self.points[i] + offset(i, value))
                    self.weights.append(self.weights[i])
                    self.away.append(self.away[i])
                    copy[i] = len(self.points) - 1
                face.append(copy[i])
            faces.append(face)
        return faces

    def add(self, point, weights):
        """A vertex of something built here and not cut from MakeHuman's data."""
        self.points.append(np.asarray(point, dtype=np.float64))
        self.weights.append(weights)
        self.away.append(np.zeros(3))
        return len(self.points) - 1


def _neighbours(faces):
    """({vertex: the vertices it shares an edge with}, the vertices on an open edge)."""
    used = {}
    for face in faces:
        for a, b in zip(face, face[1:] + face[:1]):
            edge = (min(a, b), max(a, b))
            used[edge] = used.get(edge, 0) + 1
    near, on_edge = {}, set()
    for (a, b), times in used.items():
        near.setdefault(a, []).append(b)
        near.setdefault(b, []).append(a)
        if times == 1:
            on_edge.update((a, b))
    return near, on_edge


def _drape(cloth, faces, rounds, most):
    """Lets cloth hang between the high points of what it covers instead of following every
    hollow. Each round moves a vertex, along its own way off the skin, towards the middle of its
    neighbours: never closer to the body than it started and never further than `most`.
    The edges stay where they were cut."""
    near, edge_of_cloth = _neighbours(faces)
    start = {v: cloth.points[v].copy() for v in near}
    out = {v: _unit(cloth.away[v]) for v in near}
    for _ in range(rounds):
        moved = {}
        for v, around in near.items():
            if v in edge_of_cloth:
                continue
            middle = sum(cloth.points[n] for n in around) / len(around)
            rise = float(np.dot(0.5 * (cloth.points[v] + middle) - start[v], out[v]))
            moved[v] = start[v] + out[v] * min(most, max(0.0, rise))
        for v, point in moved.items():
            cloth.points[v] = point


def _soften(cloth, faces, rounds):
    """Spreads the bone weights of cloth over its neighbours. Skin has to turn sharply at a joint;
    cloth laid over it with the same weights turns as sharply, and at the shoulder a sleeve then
    folds through itself when the arm is raised. Each round takes every vertex half way to the
    mean of its neighbours. The edges keep their weights, so a cuff stays on the arm it is on."""
    near, edge_of_cloth = _neighbours(faces)
    for _ in range(rounds):
        mixed = {}
        for v, around in near.items():
            if v not in edge_of_cloth:
                mixed[v] = 0.5 * cloth.weights[v] + 0.5 * sum(cloth.weights[n] for n in around) / len(around)
        for v, weights in mixed.items():
            cloth.weights[v] = weights


def dress(human, figure):
    """Chooses and cuts the faces the figure is made of.
    Returns (points, weights, {"skin": faces}, {material: faces} for what is worn or grows)."""
    p = human.proportions
    cloth = _Cloth(human.points, human.weights)
    points, weights = human.points, human.weights
    count = len(points)
    arm_columns = [BONES.index(f"{bone}_{side}") for side in "lr"
                   for bone in ("upper_arm", "forearm", "hand", "fingers", "fingertips", "thumb")]
    arms = weights[:, arm_columns].sum(axis=1)
    trunk = _weight_of(weights, ["hips", "spine", "thigh_l", "thigh_r"]) > 0.5
    torso = _weight_of(weights, ["hips", "spine", "chest", "neck", "shoulder_l", "shoulder_r"]) + arms > 0.5
    head = _weight_of(weights, ["head"]) > 0.5
    head[BODY:] = False
    worn = {name: [] for name in ("shirt", "shorts", "accent", "hair", "eye", "iris")}

    # ---- the shell the clothes are cut from: MakeHuman's "tights". `away` is the way off the skin
    # at each of its vertices: the shell's own normal, turned outwards if the faces wind inwards.
    shell = human.groups["helper-tights"]
    normals = np.zeros_like(points)
    for face in shell:
        ring = points[face]
        normals[face] += np.cross(ring - np.roll(ring, 1, axis=0), np.roll(ring, -1, axis=0) - ring).sum(axis=0)
    chest = [i for i in sorted({i for face in shell for i in face})
             if weights[i][BONES.index("chest")] > 0.9]
    spine_y = float(np.mean(points[chest, 1]))
    outwards = sum(float(np.dot(normals[i], points[i] - (0.0, spine_y, points[i][2]))) for i in chest)
    for i in {i for face in shell for i in face}:
        cloth.away[i] = _unit(normals[i]) * (1.0 if outwards >= 0 else -1.0)

    def height(i):
        return float(cloth.points[i][2])

    def is_arm(i):
        return float(cloth.weights[i][arm_columns].sum()) > 0.5

    def off_skin(i):
        return _unit(cloth.away[i])

    # ---- the T-shirt: from the hem up to a round collar, with sleeves to the middle of the upper
    # arm. The collar is cut by a ball around the base of the neck, which reaches up along the
    # neck. Where the ball only grazes the body (the breastbone, the upper back) it would leave a
    # notch, so a plane, lower at the throat than at the nape, keeps everything under it. The
    # sleeve is cut by a plane across the arm; the collar and the cuffs get a rib of the accent colour.
    cut = figure["shirt"]
    angle = math.radians(figure["arm_angle"])
    shoulder = np.array(p["shoulder"])
    sleeve = cut["sleeve"] * p["upper_arm"]
    hem = p["hip_z"] + cut["hem"]
    neck_y, neck_z = p["spine"]["neck"]
    head_y, head_z = p["spine"]["head"]
    throat = np.array([0.0, neck_y + cut["collar_back"], neck_z + cut["collar_up"]])
    up_neck = _unit(np.array([0.0, head_y - neck_y, head_z - neck_z]))

    def down_arm(point):
        """How far down the arm of its side a point is from the shoulder joint, in the rest pose."""
        sx = 1.0 if point[0] >= 0 else -1.0     # +X is the figure's left
        along = np.array([math.sin(angle) * sx, 0.0, -math.cos(angle)])
        return float(np.dot(point - shoulder * (sx, 1.0, 1.0), along))

    def below_collar(point):
        """How far outside the collar a point is: out of the ball around the neck, or under the plane."""
        along = max(0.0, float(np.dot(point - throat, up_neck)))
        out_of_ball = float(np.linalg.norm(point - throat - along * up_neck)) - cut["collar"]
        under_plane = float(neck_z + cut["plane_up"] + cut["plane_tilt"] * (point[1] - neck_y) - point[2])
        return max(out_of_ball, under_plane)

    def above_hem(i):
        return height(i) - hem

    def in_sleeve(i):
        return sleeve - down_arm(cloth.points[i]) if is_arm(i) else 1.0

    def under_collar(i):
        return below_collar(cloth.points[i])

    def shirt_ease(i, _):
        loose = cut["ease"]
        if is_arm(i):       # a sleeve stands further off the arm towards its cuff
            loose += cut["sleeve_ease"] * _smooth(0.0, sleeve, down_arm(cloth.points[i]))
        return off_skin(i) * loose

    rib = cut["rib"]
    whole = cloth.cut(shell, [("hem", above_hem), ("sleeve", in_sleeve), ("collar", under_collar)])
    plain = cloth.cut([vertices for vertices, _ in whole],
                      [("collar-rib", lambda i: under_collar(i) - rib), ("cuff-rib", lambda i: in_sleeve(i) - rib)])
    ribs = cloth.cut([vertices for vertices, _ in whole], [("collar-rib", lambda i: rib - under_collar(i))])
    ribs += cloth.cut([vertices for vertices, _ in whole], [("cuff-rib", lambda i: rib - in_sleeve(i))])
    shirt = cloth.lifted(plain + ribs, shirt_ease)
    worn["shirt"], worn["accent"] = shirt[:len(plain)], shirt[len(plain):]
    _drape(cloth, shirt, cut["drape_rounds"], cut["drape"])
    _soften(cloth, shirt, cut["soften_rounds"])

    # ---- the skin left under the T-shirt goes where the T-shirt goes. Softened cloth turns less
    # at a joint than the skin under it, and in a raised shoulder the arm would come out through
    # the top of its sleeve. Each such vertex takes the weights of the cloth nearest to it; at an
    # edge the cloth still has the weights it was cut with, so the skin that shows is not disturbed.
    lifted = sorted({i for face in shirt for i in face})
    cover = np.array([cloth.points[i] for i in lifted])
    cover_weights = np.array([cloth.weights[i] for i in lifted])
    for i in range(BODY):
        point = points[i]
        if arms[i] > 0.5:
            under = down_arm(point) < sleeve
        else:
            under = bool(torso[i]) and point[2] > hem and below_collar(point) > 0.0
        if under:
            distance = np.linalg.norm(cover - point, axis=1)
            nearest = np.argsort(distance)[:4]
            share = 1.0 / np.maximum(distance[nearest], 1e-6) ** 2
            cloth.weights[i] = (cover_weights[nearest] * share[:, None]).sum(axis=0) / share.sum()

    # ---- shorts: from under the T-shirt down to the hem on the thigh
    shorts = figure["shorts"]
    top, leg = p["hip_z"] + shorts["above_hip"], p["hip_z"] - shorts["below_hip"]
    pieces = cloth.cut([face for face in shell if not any(arms[i] > 0.5 for i in face)],    # hands hang beside the hips
                       [("top", lambda i: top - height(i)), ("leg", lambda i: height(i) - leg)])
    worn["shorts"] = cloth.lifted(pieces, lambda i, _: off_skin(i) * shorts["ease"])

    # ---- skin nobody will see: under the clothes, except a margin tucked under every edge.
    # A sleeve stands off the arm, and an arm that reaches for the camera shows what is inside it:
    # there the margin has a width of its own.
    tuck = figure["tuck"]
    assert top - hem >= tuck - 1e-9, "the T-shirt has to overlap the shorts by at least the tuck"
    hidden = np.zeros(count, dtype=bool)
    for i in range(BODY):
        point = points[i]
        if arms[i] > 0.5:
            hidden[i] = down_arm(point) < sleeve - cut["sleeve_tuck"]
        elif torso[i]:
            hidden[i] = point[2] > hem + tuck and below_collar(point) > tuck
        if trunk[i] and leg + tuck < point[2] < top:
            hidden[i] = True

    # ---- eyes: MakeHuman's eyeballs; the faces that look ahead are the iris
    for side, centre in zip(("l", "r"), p["eyes"]):
        for face in human.groups[f"helper-{side}-eye"]:
            gaze = _unit(points[face].mean(axis=0) - np.array(centre))
            ahead = float(np.dot(gaze, FRONT)) > math.cos(math.radians(figure["iris_angle"]))
            worn["iris" if ahead else "eye"].append(face)

    # ---- hair: a cap lifted off the scalp. The hairline is a height for every direction around
    # the head (0 degrees is the forehead, 90 the ear, 180 the nape), measured from the eyes in
    # units of "eyes to the top of the head", so it fits whatever the shape recipe made.
    hair = figure["hair"]
    eye_x, eye_y, eye_z = p["eyes"][0]
    crown = float(points[head, 2].max()) - eye_z
    forehead = head & (points[:, 2] > eye_z + 0.3 * crown)
    back_y, front_y = float(points[head, 1].max()), float(points[forehead, 1].min())
    middle = np.array([0.0, 0.5 * (back_y + front_y), eye_z + 0.2 * crown])
    half_width = float(np.abs(points[head & (points[:, 2] > eye_z + 0.45 * crown), 0]).max())

    def around(point):
        return math.degrees(math.atan2(abs(point[0]), -(point[1] - middle[1])))

    scalp = {}

    def scalp_value(i):
        if i not in scalp:
            point = cloth.points[i]
            if i >= count:
                scalp[i] = 0.0          # made by a cut: it lies on the hairline
            elif not head[i]:
                scalp[i] = -1.0
            elif abs(point[0]) > half_width - 0.003 and point[2] < eye_z + hair["ear_top"] * crown:
                scalp[i] = -0.01        # ears stand out past the skull below its widest ring
            else:
                scalp[i] = float(point[2] - (eye_z + crown * _between(hair["line"], around(point))))
        return scalp[i]

    def hair_offset(i, depth):
        point = cloth.points[i]
        rise = _smooth(0.0, 0.75 * crown, point[2] - eye_z)
        full = hair["thick"] + hair["top"] * rise
        return _unit(point - middle) * (hair["edge"] + (full - hair["edge"]) * _smooth(0.0, hair["fade"], depth))

    on_head = [face for face in human.groups["body"] if any(head[i] for i in face)]
    worn["hair"] = cloth.lifted(cloth.cut(on_head, [("hair", scalp_value)]), hair_offset)

    # ---- a bun, for hair that is gathered back: a ball sunk a little into the cap
    bun = hair.get("bun")
    if bun:
        rise = math.radians(bun["rise"])
        aim = np.array([0.0, math.cos(rise), math.sin(rise)])       # back and up from the middle of the head
        skull = points[head] - middle
        along = skull @ aim
        near = along > 0.95 * np.linalg.norm(skull, axis=1)
        centre = middle + aim * (float(along[near].max()) + bun["out"])
        radius, rings, segments = bun["radius"], 6, 10
        only_head = np.zeros(len(BONES))
        only_head[BONES.index("head")] = 1.0
        pole = [cloth.add(centre + (0.0, 0.0, radius * sign), only_head) for sign in (1.0, -1.0)]
        rows = []
        for ring in range(1, rings):
            polar = math.pi * ring / rings
            rows.append([cloth.add(centre + radius * np.array([
                math.sin(polar) * math.cos(2.0 * math.pi * k / segments),
                math.sin(polar) * math.sin(2.0 * math.pi * k / segments),
                math.cos(polar)]), only_head) for k in range(segments)])
        for k in range(segments):
            after = (k + 1) % segments
            worn["hair"].append([pole[0], rows[0][k], rows[0][after]])
            worn["hair"].append([pole[1], rows[-1][after], rows[-1][k]])
            for upper, lower in zip(rows, rows[1:]):
                worn["hair"].append([upper[k], lower[k], lower[after], upper[after]])

    # ---- eyebrows: two patches lifted a little off the brow
    brow = figure["brows"]
    brows = {}

    def brow_value(i):
        if i not in brows:
            point = cloth.points[i]
            if i >= count:
                brows[i] = 0.0
            elif not head[i] or point[1] > eye_y + 0.02:      # only the front of the face
                brows[i] = -1.0
            else:
                along = (abs(point[0]) - abs(eye_x) - brow["shift"]) / brow["half_length"]
                centre = eye_z + brow["above_eye"] + brow["arch"] * (1.0 - along * along) - brow["slope"] * along
                across = (point[2] - centre) / brow["half_height"]
                brows[i] = 1.0 - along * along - across * across
        return brows[i]

    worn["hair"] += cloth.lifted(cloth.cut(on_head, [("brow", brow_value)]),
                                 lambda i, _: _unit(cloth.points[i] - middle) * brow["lift"])

    # ---- the skin, without what the clothes and the hair hide
    skin = []
    for face in human.groups["body"]:
        under_hair = all(head[i] for i in face) and min(scalp_value(i) for i in face) > hair["fade"]
        if not (under_hair or all(hidden[i] for i in face)):
            skin.append(face)
    return np.array(cloth.points), np.array(cloth.weights), {"skin": skin}, worn
