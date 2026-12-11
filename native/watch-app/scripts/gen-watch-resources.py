#!/usr/bin/env python3
"""Makes the resources of the watch app that have their source elsewhere (spec 22, R1).

The watch app shows the same workouts under the same names as the phone app, and there is one
dictionary: the phone app's .resx files. This script, run by build-watch-app.sh before the Xcode
project is generated, writes into DiarionWatch/Resources (never committed):

  workout-catalog.json            the phone app's catalogue, byte for byte
  figure-b.glb                    the phone app's figure, byte for byte: the watch draws it itself
  figure-posters.json             the telling moment of each movement, from the phone's page
  en.lproj/Localizable.strings    the neutral .resx
  uk.lproj/Localizable.strings    the Ukrainian .resx
  en.lproj/InfoPlist.strings      what the system's Health sheet says the app wants
  uk.lproj/InfoPlist.strings

and into DiarionWatchWidgets/Resources (never committed either) the few strings the widget
extension shows on a watch face, which it looks up in its own bundle:

  en.lproj/Localizable.strings
  uk.lproj/Localizable.strings

A name of an exercise or a workout goes under "exercise.<id>" / "workout.<id>", so the watch needs
no copy of the rule that turns an id into a resource key. The strings of the watch's own screens,
listed in strings-keys.txt, keep their .resx names. A catalogue id without a name in either
language, or a listed key missing from either file, stops the build: the watch must not show an id
where a word belongs.

Usage: gen-watch-resources.py [output directory [the widget extension's output directory]]
"""

import json
import re
import shutil
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

WATCH_APP = Path(__file__).resolve().parent.parent
REPOSITORY = WATCH_APP.parent.parent
KEYS = WATCH_APP / "strings-keys.txt"
CATALOG = REPOSITORY / "Diarion.Core" / "Resources" / "Workouts" / "workout-catalog.json"
LOCALIZATION = REPOSITORY / "Diarion.Core" / "Resources" / "Localization"
LANGUAGES = {"en": LOCALIZATION / "AppResources.resx", "uk": LOCALIZATION / "AppResources.uk.resx"}

# The figure the watch draws itself (spec 22, D12): the model of the figure as it is before a
# person changes anything about it, and the page that says which moment of a movement tells the
# exercise apart in a still picture.
FIGURE = REPOSITORY / "Resources" / "Raw" / "figure" / "figure-b.glb"
FIGURE_PAGE = REPOSITORY / "tools" / "figure" / "web" / "src" / "viewer.js"
# Fewer telling moments than this is not the table of the page but a page this script misreads.
FEWEST_POSTERS = 60

EXERCISE_PREFIX = "WorkoutCatalogExercise"
WORKOUT_PREFIX = "WorkoutCatalogWorkout"

# Keys of Info.plist the system shows to the person, and the strings of the dictionary that say them.
# The English ones are also the values in project.yml: an Info.plist without them is refused.
INFO_PLIST = {
    "NSHealthShareUsageDescription": "HealthShareUsage",
    "NSHealthUpdateUsageDescription": "HealthUpdateUsage",
}


# The listed strings the widget extension shows: the complication's name and word, and what the
# list of complications says it is for (spec 22, D15).
WIDGET_KEYS = ("WorkoutsTitle", "WatchComplicationAbout")


def listed_keys():
    lines = (line.strip() for line in KEYS.read_text(encoding="utf-8").splitlines())
    return [line for line in lines if line and not line.startswith("#")]


def resource_key(prefix, identifier):
    """WorkoutText.ResourceKey of the phone app: jumping-jacks -> WorkoutCatalogExerciseJumpingJacks."""
    words = [word for word in identifier.split("-") if word]
    return prefix + "".join(word[0].upper() + word[1:] for word in words)


def read_resx(path):
    values = {}
    for data in ET.parse(path).getroot().iter("data"):
        value = data.find("value")
        values[data.get("name")] = "" if value is None or value.text is None else value.text
    return values


def figure_posters():
    """The POSTERS table of the phone's page: for a movement, the share of it a still picture shows."""
    page = FIGURE_PAGE.read_text(encoding="utf-8")
    start = page.index("const POSTERS = {")
    table = page[start:page.index("\n};", start)]
    shares = {}
    for line in table.splitlines()[1:]:
        entry = re.match(r"\s*(?:'([^']+)'|([A-Za-z][A-Za-z0-9]*))\s*:\s*([0-9]+(?:\.[0-9]+)?)\s*,", line)
        if entry:
            shares[entry.group(1) or entry.group(2)] = float(entry.group(3))
    return shares


def strings_literal(text):
    return text.replace("\\", "\\\\").replace('"', '\\"').replace("\r\n", "\n").replace("\n", "\\n")


def main():
    output = Path(sys.argv[1]) if len(sys.argv) > 1 else WATCH_APP / "DiarionWatch" / "Resources"
    widgets = Path(sys.argv[2]) if len(sys.argv) > 2 else WATCH_APP / "DiarionWatchWidgets" / "Resources"
    catalog = json.loads(CATALOG.read_text(encoding="utf-8"))

    wanted = [(key, key) for key in listed_keys()]
    wanted += [("exercise." + exercise["id"], resource_key(EXERCISE_PREFIX, exercise["id"])) for exercise in catalog["exercises"]]
    wanted += [("workout." + workout["id"], resource_key(WORKOUT_PREFIX, workout["id"])) for workout in catalog["workouts"]]

    wanted += list(INFO_PLIST.items())

    names = [name for name, _ in wanted]
    twice = sorted({name for name in names if names.count(name) > 1})
    if twice:
        print("Listed twice: " + ", ".join(twice), file=sys.stderr)
        return 1

    unlisted = [key for key in WIDGET_KEYS if key not in names]
    if unlisted:
        print("The widget extension shows strings that strings-keys.txt does not list: " + ", ".join(unlisted), file=sys.stderr)
        return 1

    missing = []
    tables = {}
    for language, path in LANGUAGES.items():
        values = read_resx(path)
        table = []
        for name, key in wanted:
            text = values.get(key, "").strip()
            if text:
                table.append((name, text))
            else:
                missing.append(f"{path.name}: {key} (for {name})")
        tables[language] = table

    if missing:
        print("Strings the watch needs and the dictionary does not have:", file=sys.stderr)
        for line in missing:
            print("  " + line, file=sys.stderr)
        return 1

    posters = figure_posters()
    wrong = sorted(name for name, share in posters.items() if not 0 <= share <= 1)
    if len(posters) < FEWEST_POSTERS or wrong:
        print(f"The telling moments of the figure's movements do not read from {FIGURE_PAGE.name}: "
              f"{len(posters)} found, out of range: {', '.join(wrong) or 'none'}", file=sys.stderr)
        return 1

    output.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(CATALOG, output / "workout-catalog.json")
    shutil.copyfile(FIGURE, output / "figure-b.glb")
    with open(output / "figure-posters.json", "w", encoding="utf-8", newline="\n") as file:
        json.dump(posters, file, indent=1, sort_keys=True)
        file.write("\n")
    print(f"figure: {FIGURE.stat().st_size} bytes of model, {len(posters)} telling moments")
    for language, table in tables.items():
        folder = output / f"{language}.lproj"
        folder.mkdir(exist_ok=True)
        header = ["/* Generated by scripts/gen-watch-resources.py from the phone app's .resx. Not edited by hand. */", ""]
        for file, mine in (("Localizable.strings", False), ("InfoPlist.strings", True)):
            lines = [f'"{strings_literal(name)}" = "{strings_literal(text)}";' for name, text in table if (name in INFO_PLIST) == mine]
            # open(), not Path.write_text(newline=...): the python3 that comes with Xcode is 3.9.
            with open(folder / file, "w", encoding="utf-8", newline="\n") as strings:
                strings.write("\n".join(header + lines) + "\n")
            print(f"{language}: {len(lines)} strings in {file}")

        # The widget extension looks its words up in its own bundle.
        folder = widgets / f"{language}.lproj"
        folder.mkdir(parents=True, exist_ok=True)
        lines = [f'"{strings_literal(name)}" = "{strings_literal(text)}";' for name, text in table if name in WIDGET_KEYS]
        with open(folder / "Localizable.strings", "w", encoding="utf-8", newline="\n") as strings:
            strings.write("\n".join(header + lines) + "\n")
        print(f"{language}: {len(lines)} strings for the widget extension")

    print(f"catalogue: {len(catalog['exercises'])} exercises, {len(catalog['workouts'])} workouts -> {output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
