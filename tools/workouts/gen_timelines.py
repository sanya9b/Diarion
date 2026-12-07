"""Writes the reference timelines of spec 22 (R2) from the rules of the spec, not from the C# code.

A second implementation on purpose: the C# builder (WorkoutTimelineBuilder) and, later, the Swift one
of the watch app are both held to the files this script writes. Run it again whenever the catalogue
or a rule of the layout changes, and commit the result:

    python -I tools/workouts/gen_timelines.py Diarion.Core/Resources/Workouts/workout-catalog.json Diarion.Tests/Fixtures/workout-timelines

If the C# tests then disagree with the new files, one of the two implementations is wrong: find out
which before touching either.
"""
import json
import sys
from pathlib import Path

catalog = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
out = Path(sys.argv[2])
out.mkdir(parents=True, exist_ok=True)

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


def build(workout, level, minutes, warmup, stretch, full=False):
    own = workout.get("workSeconds") is not None and workout.get("restSeconds") is not None
    if own:
        work, rest = workout["workSeconds"], workout["restSeconds"]
        circuit = list(workout["exercises"])
    else:
        work, rest = LEVELS[level]["workSeconds"], LEVELS[level]["restSeconds"]
        lap = [for_level(workout, e, level) for e in workout["exercises"]]
        if full and workout.get("fullCircle"):
            # The full circle: every exercise once. Asked of a workout that does not offer it,
            # it is not honoured and the minutes decide, as below.
            circuit = lap
        else:
            n = 0
            while (n + 1) * work + n * rest <= minutes * 60:
                n += 1
            n = max(1, n)
            circuit = [lap[i % len(lap)] for i in range(n)]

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
        add("Work", "Warmup", e, T["blockSegmentSeconds"])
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


CASES = [
    ("classic-7-intermediate", "classic-circuit", "Intermediate", 7, False, False),
    ("classic-7-beginner", "classic-circuit", "Beginner", 7, False, False),
    ("classic-7-advanced", "classic-circuit", "Advanced", 7, False, False),
    ("classic-15-intermediate-warmup-stretch", "classic-circuit", "Intermediate", 15, True, True),
    ("easy-start-5-advanced", "easy-start", "Advanced", 5, False, False),
    ("full-body-quiet-10-beginner-warmup", "full-body-quiet", "Beginner", 10, True, False),
    ("core-5-intermediate-stretch", "core", "Intermediate", 5, False, True),
    ("cardio-10-beginner", "cardio", "Beginner", 10, False, False),
    ("custom-own-durations-warmup", {"id": "custom-a", "exercises": ["squat", "side-plank", "hip-flexor-stretch"],
                                     "workSeconds": 45, "restSeconds": 15}, "Intermediate", 7, True, False),
    ("custom-without-rest", {"id": "custom-b", "exercises": ["plank", "crunches", "leg-raises", "plank"],
                             "workSeconds": 20, "restSeconds": 0}, "Advanced", 5, False, True),
    # The full circle (owner, 2026-12-07); the last element asks for it.
    ("classic-full-intermediate", "classic-circuit", "Intermediate", 7, False, False, True),
    ("classic-full-beginner", "classic-circuit", "Beginner", 7, False, False, True),
    ("classic-full-advanced-warmup-stretch", "classic-circuit", "Advanced", 5, True, True, True),
    ("core-full-circle-not-offered", "core", "Intermediate", 5, False, False, True),
]

for name, workout, level, minutes, warmup, stretch, *asked in CASES:
    full = bool(asked and asked[0])
    definition = WORKOUTS[workout] if isinstance(workout, str) else workout
    segments, total, count = build(definition, level, minutes, warmup, stretch, full)
    fixture = {"name": name}
    if isinstance(workout, str):
        fixture["workout"] = workout
    else:
        fixture["custom"] = workout
    options = {"durationMinutes": minutes}
    if full:
        options["fullCircle"] = True
    options.update({"warmup": warmup, "stretch": stretch})
    fixture.update({
        "level": level,
        "options": options,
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
