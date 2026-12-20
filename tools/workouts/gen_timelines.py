"""Writes the reference timelines of spec 22 (R2) from the rules of the spec, not from the C# code.

A second implementation on purpose: the C# builder (WorkoutTimelineBuilder) and, later, the Swift one
of the watch app are both held to the files this script writes. Run it again whenever the catalogue
or a rule of the layout changes, and commit the result:

    python -I tools/workouts/gen_timelines.py Diarion.Core/Resources/Workouts/workout-catalog.json Diarion.Tests/Fixtures/workout-timelines

The folder is emptied first: a file left from an older set of rules would be a reference nobody wrote.

If the C# tests then disagree with the new files, one of the two implementations is wrong: find out
which before touching either.

The rules (owner, 2026-12-08): a session is the workout's exercises once, in the workout's order,
with a rest between two and none after the last. There is no time budget and no second lap. The
level gives the seconds and may put the easier or the harder form of an exercise in its place; a
workout with seconds of its own keeps them whatever the level.
"""
import json
import sys
from pathlib import Path

catalog = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
out = Path(sys.argv[2])
out.mkdir(parents=True, exist_ok=True)
for stale in out.glob("*.json"):
    stale.unlink()

EX = {e["id"]: e for e in catalog["exercises"]}
WORKOUTS = {w["id"]: w for w in catalog["workouts"]}
LEVELS = {row["level"]: row for row in catalog["levels"]}
T = catalog["timing"]


def for_level(workout, ex_id, level):
    key = {"Beginner": "easier", "Advanced": "harder"}.get(level)
    variant = EX[ex_id].get(key) if key else None
    if not variant:
        return ex_id
    if workout.get("quiet") and not EX[variant]["quiet"]:
        return ex_id
    if variant in workout["exercises"]:
        return ex_id
    return variant


def block(ids):
    n = max(1, T["blockSeconds"] // T["blockSegmentSeconds"])
    return [ids[i % len(ids)] for i in range(n)]


def build(workout, level, warmup, stretch):
    own = workout.get("workSeconds") is not None and workout.get("restSeconds") is not None
    if own:
        # Its own seconds whatever the level, its exercises exactly as listed.
        work, rest = workout["workSeconds"], workout["restSeconds"]
        circuit = list(workout["exercises"])
    else:
        work, rest = LEVELS[level]["workSeconds"], LEVELS[level]["restSeconds"]
        circuit = [for_level(workout, e, level) for e in workout["exercises"]]

    warm = block(catalog["blocks"]["warmup"]) if warmup else []
    cool = block(catalog["blocks"]["stretch"]) if stretch else []
    segments, clock = [], 0

    def add(kind, part, ex_id, duration):
        nonlocal clock
        seg = {"kind": kind, "part": part, "exercise": ex_id, "start": clock, "duration": duration}
        if kind == "Work" and EX[ex_id]["sides"] == "Each":
            seg["switchSideAt"] = duration // 2
        segments.append(seg)
        clock += duration

    add("Prepare", "Warmup" if warm else "Circuit", warm[0] if warm else circuit[0], T["prepareSeconds"])
    for e in warm:
        add("Work", "Warmup", e, T.get("warmupSegmentSeconds", T["blockSegmentSeconds"]))
    for i, e in enumerate(circuit):
        if (i > 0 or warm) and rest > 0:
            add("Rest", "Circuit", e, rest)
        add("Work", "Circuit", e, work)
    if cool:
        if rest > 0:
            add("Rest", "Stretch", cool[0], rest)
        for e in cool:
            add("Work", "Stretch", e, T["blockSegmentSeconds"])
    return segments, clock, len(circuit)


# name, workout (an id of the catalogue, or a definition of the person's own), level, warm-up, stretch
CASES = [
    ("classic-beginner", "classic-circuit", "Beginner", False, False),
    ("classic-intermediate", "classic-circuit", "Intermediate", False, False),
    ("classic-advanced", "classic-circuit", "Advanced", False, False),
    ("classic-intermediate-warmup-stretch", "classic-circuit", "Intermediate", True, True),
    ("classic-advanced-stretch", "classic-circuit", "Advanced", False, True),
    ("easy-start-advanced", "easy-start", "Advanced", False, False),
    ("full-body-quiet-beginner-warmup", "full-body-quiet", "Beginner", True, False),
    ("core-intermediate-stretch", "core", "Intermediate", False, True),
    ("cardio-beginner", "cardio", "Beginner", False, False),
    ("legs-glutes-advanced", "legs-glutes", "Advanced", False, False),
    ("core-stability-beginner", "core-stability", "Beginner", False, False),
    ("core-stability-advanced", "core-stability", "Advanced", False, False),
    # Seconds of its own: the level changes nothing, which is why the same workout is here twice.
    ("intervals-intermediate", "intervals-20-10", "Intermediate", False, False),
    ("intervals-beginner-is-the-same", "intervals-20-10", "Beginner", False, False),
    ("intervals-advanced-warmup-stretch", "intervals-20-10", "Advanced", True, True),
    ("custom-own-durations-warmup", {"id": "custom-a", "exercises": ["squat", "side-plank", "hip-flexor-stretch"],
                                     "workSeconds": 45, "restSeconds": 15}, "Intermediate", True, False),
    # A workout the person builds may list an exercise twice; it is still done exactly as listed.
    ("custom-without-rest", {"id": "custom-b", "exercises": ["plank", "crunches", "leg-raises", "plank"],
                             "workSeconds": 20, "restSeconds": 0}, "Advanced", False, True),
]

for name, workout, level, warmup, stretch in CASES:
    definition = WORKOUTS[workout] if isinstance(workout, str) else workout
    segments, total, count = build(definition, level, warmup, stretch)
    fixture = {"name": name}
    if isinstance(workout, str):
        fixture["workout"] = workout
    else:
        fixture["custom"] = workout
    fixture.update({
        "level": level,
        "options": {"warmup": warmup, "stretch": stretch},
        "totalSeconds": total,
        "circuitExercises": count,
        "segments": segments,
    })
    lines = ["{"]
    head = [(k, v) for k, v in fixture.items() if k != "segments"]
    for k, v in head:
        lines.append(f"  {json.dumps(k)}: {json.dumps(v, ensure_ascii=False)},")
    lines.append('  "segments": [')
    lines += ["    " + json.dumps(s) + ("," if i < len(segments) - 1 else "") for i, s in enumerate(segments)]
    lines += ["  ]", "}"]
    (out / f"{name}.json").write_bytes(("\n".join(lines) + "\n").encode("utf-8"))
    print(f"{name}: {count} exercises, {total} s, {len(segments)} segments")
