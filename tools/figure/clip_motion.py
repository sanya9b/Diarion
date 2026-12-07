"""How the movements of a built figure run in time: key rate, loop seam, stalls and jolts.

    python -I tools/figure/clip_motion.py Resources/Raw/figure/figure-b.glb            every clip, one line each
    python -I tools/figure/clip_motion.py Resources/Raw/figure/figure-b.glb jump-squat  one clip, key by key

For every clip: the number of keys and their rate; how far the last key is from the first (a loop
that does not close jumps once a cycle); the speed of the whole body from key to key (the angles
turned by all the bones, added up, and the travel of the hips); how long it stands still; and the
sharpest change of that speed between two neighbouring keys. A change of more than about 50
degrees is a jolt the eye takes for a stutter: before it was smoothed, the jump squat had 230.

Needs numpy (Blender's own Python has it).
"""
import json
import struct
import sys

import numpy as np

TYPES = {"SCALAR": 1, "VEC3": 3, "VEC4": 4}


def load(path):
    raw = open(path, "rb").read()
    if raw[:4] != b"glTF":
        raise SystemExit(f"{path} is not a binary glTF file")
    json_len = struct.unpack("<I", raw[12:16])[0]
    return json.loads(raw[20:20 + json_len]), raw[20 + json_len + 8:]


def reader(doc, blob):
    def accessor(index):
        a = doc["accessors"][index]
        view = doc["bufferViews"][a["bufferView"]]
        count, width = a["count"], TYPES[a["type"]]
        offset = view.get("byteOffset", 0) + a.get("byteOffset", 0)
        return np.frombuffer(blob, dtype="<f4", count=count * width, offset=offset).reshape(count, width).astype(np.float64)
    return accessor


def measure(doc, accessor, anim):
    """Per bone: degrees turned in each key interval; per moving bone: millimetres travelled."""
    names = [node.get("name", "?") for node in doc["nodes"]]
    turns, moves, seam_turn, seam_move, times, kinds = {}, {}, 0.0, 0.0, None, set()
    for channel in anim["channels"]:
        sampler = anim["samplers"][channel["sampler"]]
        kinds.add(sampler.get("interpolation", "LINEAR"))
        t = accessor(sampler["input"])[:, 0]
        v = accessor(sampler["output"])
        if times is None or len(t) > len(times):
            times = t
        if len(t) < 2:
            continue
        bone = names[channel["target"]["node"]]
        if channel["target"]["path"] == "rotation":
            dots = np.abs(np.sum(v[1:] * v[:-1], axis=1)).clip(0, 1)
            turns[bone] = 2 * np.degrees(np.arccos(dots))
            seam_turn = max(seam_turn, 2 * np.degrees(np.arccos(min(1.0, abs(float(np.dot(v[0], v[-1])))))))
        elif channel["target"]["path"] == "translation":
            moves[bone] = np.linalg.norm(v[1:] - v[:-1], axis=1) * 1000
            seam_move = max(seam_move, float(np.linalg.norm(v[0] - v[-1]) * 1000))
    length = max(len(d) for d in turns.values())
    speed = sum(d for d in turns.values() if len(d) == length)
    return times, kinds, speed, turns, moves, seam_turn, seam_move


def summary(name, times, kinds, speed, seam_turn, seam_move):
    rate = 1.0 / np.diff(times).mean()
    mean = speed.mean()
    still = speed < 0.02 * max(mean, 1e-9)
    run = longest = 0
    for s in still:
        run = run + 1 if s else 0
        longest = max(longest, run)
    change = np.abs(np.diff(np.concatenate([speed, speed[:1]])))
    return (f"  {name:<18} {len(times):>3} keys at {rate:4.1f}/s, {times[-1] - times[0]:4.2f} s, {'/'.join(sorted(kinds))}"
            f" | seam {seam_turn:4.2f} deg {seam_move:3.1f} mm"
            f" | speed mean {mean:5.1f} max {speed.max():5.1f} deg/key"
            f" | still {int(still.sum()):>2} (longest {longest:>2})"
            f" | sharpest change {change.max():5.1f} at key {int(np.argmax(change))}")


def main():
    path = sys.argv[1]
    doc, blob = load(path)
    accessor = reader(doc, blob)
    wanted = sys.argv[2] if len(sys.argv) > 2 else None
    print(path)
    for anim in doc["animations"]:
        if wanted and anim["name"] != wanted:
            continue
        times, kinds, speed, turns, moves, seam_turn, seam_move = measure(doc, accessor, anim)
        print(summary(anim["name"], times, kinds, speed, seam_turn, seam_move))
        if not wanted:
            continue
        print("  deg/key:", " ".join(f"{s:.0f}" for s in speed))
        for bone, travel in moves.items():
            if travel.max() > 0.5:
                print(f"  mm/key, {bone}:", " ".join(f"{s:.0f}" for s in travel))
        worst = int(np.argmax(speed))
        print(f"  fastest between keys {worst} and {worst + 1}:")
        for bone, d in sorted(turns.items(), key=lambda kv: -kv[1][worst])[:6]:
            print(f"    {bone:<20} {d[worst]:5.1f} deg  (before {d[worst - 1]:.1f}, after {d[(worst + 1) % len(d)]:.1f})")


if __name__ == "__main__":
    main()
