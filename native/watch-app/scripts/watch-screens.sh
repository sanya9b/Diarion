#!/usr/bin/env bash
# Shoots the screens of the watch app on a watch simulator (spec 22, phase G). There is no Mac on the
# team and nobody sees the watch app before it is on a wrist; these pictures are the look in between.
# The simulator build opens a named screen when launched with `-screen <name>` (AppModel.swift); a
# build for a watch has no such door.
#
# Usage: watch-screens.sh <DiarionWatch.app built for the simulator> <output folder>
#   WATCH_DEVICE="Apple Watch SE" picks a simulator by a part of its name; without it the smallest
#   screen there is, where a layout breaks first.
#   WATCH_SCREENS="film|dimmed" shoots only the screens whose name matches (grep -E): a look at
#   one thing costs a few minutes then, not the whole set.
set -euo pipefail

app="${1:?usage: watch-screens.sh <DiarionWatch.app> <output folder>}"
out="${2:?usage: watch-screens.sh <DiarionWatch.app> <output folder>}"
bundle="org.diarion.app.watchkitapp"
mkdir -p "$out"

echo "Watch simulators of this Xcode:"
xcrun simctl list devices available | grep -i "watch" || echo "none"

udid="$(xcrun simctl list devices available -j | WATCH_DEVICE="${WATCH_DEVICE:-}" python3 -c '
import json, os, re, sys

wanted = os.environ.get("WATCH_DEVICE", "").lower()
found = []
for runtime, devices in json.load(sys.stdin)["devices"].items():
    if "watchos" not in runtime.lower():
        continue
    version = [int(part) for part in re.findall(r"\d+", runtime.rsplit(".", 1)[-1])]
    for device in devices:
        if not device.get("isAvailable", True):
            continue
        name = device["name"]
        size = re.search(r"(\d+)\s*mm", name)
        found.append((version, int(size.group(1)) if size else 99, name, device["udid"]))

if wanted:
    found = [device for device in found if wanted in device[2].lower()]
if found:
    newest = max(device[0] for device in found)
    smallest = min((device for device in found if device[0] == newest), key=lambda device: device[1])
    print(smallest[3] + " " + smallest[2], file=sys.stderr)
    print(smallest[3])
')"

if [ -z "$udid" ]; then
  echo "::warning::No watch simulator on this runner: no screens were shot"
  exit 0
fi

xcrun simctl boot "$udid"
xcrun simctl bootstatus "$udid" -b
xcrun simctl install "$udid" "$app"

# within <seconds> <command...>: the command, given up (124) when it has not ended in that time.
# macOS has no `timeout`. A screenshot of the simulator has hung for seven minutes on a runner,
# and the step's time ran out with a third of the screens unshot.
within() {
  local seconds="$1"
  shift
  "$@" &
  local pid=$!
  local waited=0
  while kill -0 "$pid" 2>/dev/null; do
    if [ "$waited" -ge "$seconds" ]; then
      kill -9 "$pid" 2>/dev/null || true
      wait "$pid" 2>/dev/null || true
      return 124
    fi
    sleep 1
    waited=$((waited + 1))
  done
  wait "$pid"
}

# what_went_down: the newest crash reports of the runner. A simulator that goes down in the middle
# of the set says nothing itself (two runs of 2026-12-11 lost every screen after the twenty-second
# that way); the report of the process that died is the only trace there is.
what_went_down() {
  local reports="$HOME/Library/Logs/DiagnosticReports"
  echo "The newest crash reports on the runner:"
  ls -t "$reports" 2>/dev/null | head -8 || true
  local newest
  newest="$(ls -t "$reports"/*.ips 2>/dev/null | head -1 || true)"
  if [ -n "$newest" ]; then
    echo "--- the beginning of $newest"
    head -c 2500 "$newest" || true
    echo
  fi
}

# revive: says what went down, and boots the simulator again when it is no longer up.
revive() {
  what_went_down
  local state
  state="$(xcrun simctl list devices | grep "$udid" | head -1 || true)"
  echo "The simulator now: $state"
  case "$state" in
    *"(Booted)"*) ;;
    *)
      within 120 xcrun simctl boot "$udid" || true
      within 240 xcrun simctl bootstatus "$udid" -b || true
      ;;
  esac
}

# shoot_once <file name> <launch arguments...>: fails when the screen was not shot.
shoot_once() {
  local name="$1"
  shift
  if ! within 60 xcrun simctl launch "$udid" "$bundle" "$@"; then
    echo "$name: the app did not launch"
    return 1
  fi
  sleep 7
  local shot=0
  if ! within 40 xcrun simctl io "$udid" screenshot "$out/$name.png"; then
    echo "$name: the screenshot did not come"
    rm -f "$out/$name.png"
    shot=1
  fi
  within 30 xcrun simctl terminate "$udid" "$bundle" || true
  sleep 1
  return "$shot"
}

# film <file name> <seconds> <launch arguments...>: a recording of the screen while the figure
# moves, the only look at the movement itself there is before a wrist. The simulator writes a
# frame whenever the screen changes, so the frames of the file say how often the figure moved.
# A recording that does not come is passed over: the screens after it are still worth having.
film() {
  local name="$1"
  local seconds="$2"
  shift 2
  if [ -n "${WATCH_SCREENS:-}" ] && ! printf '%s\n' "$name" | grep -Eq "${WATCH_SCREENS}"; then
    return 0
  fi
  if ! within 60 xcrun simctl launch "$udid" "$bundle" "$@"; then
    echo "::warning::$name: the app did not launch, nothing was recorded"
    revive
    return 0
  fi
  sleep 5
  xcrun simctl io "$udid" recordVideo --codec h264 --force "$out/$name.mov" &
  local recorder=$!
  sleep "$seconds"
  # An interrupt is how the recorder is told to finish the file.
  kill -INT "$recorder" 2>/dev/null || true
  local waited=0
  while kill -0 "$recorder" 2>/dev/null; do
    if [ "$waited" -ge 30 ]; then
      kill -9 "$recorder" 2>/dev/null || true
      echo "::warning::$name: the recording did not finish"
      break
    fi
    sleep 1
    waited=$((waited + 1))
  done
  wait "$recorder" 2>/dev/null || true
  within 30 xcrun simctl terminate "$udid" "$bundle" || true
  sleep 1
}

# shoot <file name> <launch arguments...>
# A screen that was not shot is tried once more, after the simulator has been looked at and, where
# it went down, booted again. One that fails twice is passed over with a warning: the screens after
# it are still worth having.
shoot() {
  local name="$1"
  shift
  if [ -n "${WATCH_SCREENS:-}" ] && ! printf '%s\n' "$name" | grep -Eq "${WATCH_SCREENS}"; then
    return 0
  fi
  if shoot_once "$name" "$@"; then
    return 0
  fi
  revive
  if shoot_once "$name" "$@"; then
    return 0
  fi
  echo "::warning::$name: the screen was not shot"
  revive
}

for language in uk en; do
  locale=(-AppleLanguages "($language)")
  shoot "$language-1-list" "${locale[@]}"
  shoot "$language-2-start" "${locale[@]}" -screen start
  shoot "$language-3-exercise" "${locale[@]}" -screen session
  shoot "$language-4-rest" "${locale[@]}" -screen session -skips 1
  # The ninth exercise of the first program has the longest name of it.
  shoot "$language-5-long-name" "${locale[@]}" -screen session -skips 16
  shoot "$language-6-paused" "${locale[@]}" -screen paused
  shoot "$language-7-controls" "${locale[@]}" -screen controls
  shoot "$language-8-summary" "${locale[@]}" -screen summary
  # Health: the app's own question, and a session with a heart rate the simulator does not have.
  shoot "$language-9-health" "${locale[@]}" -screen consent
  shoot "$language-10-heart-rate" "${locale[@]}" -screen vitals -skips 16
  shoot "$language-11-measured" "${locale[@]}" -screen vitals-summary -skips 4
  # What the phone's access rule looks like on the wrist: a list where only the trial workout
  # starts, a workout that needs Plus, and a diary that is read-only.
  shoot "$language-12-plus-list" "${locale[@]}" -phoneAccess TrialOnly
  shoot "$language-13-needs-plus" "${locale[@]}" -phoneAccess TrialOnly -screen start -program 1
  shoot "$language-14-read-only" "${locale[@]}" -phoneAccess ReadOnly -screen start
  # What comes from the phone: the plan's day on top of the list with the workouts from the builder
  # under it, a workout from the builder before its start, and the plan's workout before its start.
  shoot "$language-16-plan-and-own" "${locale[@]}" -phonePlan core -phoneBuilt 1
  shoot "$language-17-own-start" "${locale[@]}" -phoneBuilt 1 -own 1 -screen start
  shoot "$language-18-plan-start" "${locale[@]}" -phonePlan classic-circuit -screen start
  # The figure doing the exercise inside the ring of the countdown, drawn by the watch itself
  # from the phone app's model; the session screens above show it too, at whatever moment the
  # clock had come to (two of them shot at different moments show that it moves).
  # `-film <seconds>` holds the movement that far into it: the jumping jack at its tallest, arms
  # up, where the ring would cut a figure first; then the push-up and the plank, done lying, the
  # widest figures there are; then the side plank on its second side, which is the first one
  # mirrored (`-mirrored 1`), and the same on its first side to tell the two apart.
  shoot "$language-19-film-arms-up" "${locale[@]}" -film 0.66 -screen session
  shoot "$language-20-film-floor" "${locale[@]}" -film 1 -screen session -skips 4
  shoot "$language-22-film-plank" "${locale[@]}" -film 1 -screen session -skips 14
  shoot "$language-26-film-side" "${locale[@]}" -film 1 -screen session -skips 22
  shoot "$language-27-film-second-side" "${locale[@]}" -film 1 -screen session -skips 22 -mirrored 1
  # The figure in motion, recorded: the jumping jack, the quickest movement of the first program.
  if [ "$language" = "uk" ]; then
    film "$language-28-moving" 6 "${locale[@]}" -screen session
  fi
  # The last three seconds of a stretch: the figure is gone, the ring is three arcs in the accent
  # and the digit stands inside. `-final 3` holds the count at three; at one, two arcs are out.
  shoot "$language-23-final-three" "${locale[@]}" -screen session -final 3
  shoot "$language-24-final-one" "${locale[@]}" -screen session -skips 1 -final 1
  # The dial as a dimmed screen has it, with the wrist down: the seconds of the countdown inside
  # the ring, where the figure moves on a lit screen (the owner's word, 2026-12-12). The simulator
  # does not dim; `-dimmed 1` only takes that road through the code.
  shoot "$language-25-dimmed" "${locale[@]}" -screen session -skips 4 -dimmed 1
  # A session the phone leads (spec 22, R17), as its word would have brought it: the same dial,
  # at the place the phone says, running and paused. The words come from the phone, so one
  # language is enough.
  if [ "$language" = "uk" ]; then
    shoot "$language-29-led" "${locale[@]}" -screen led
    shoot "$language-30-led-paused" "${locale[@]}" -screen led-paused
  fi
  # What the watch-face complication is made of, on a screen of the app: nothing can put a
  # complication on a simulator's face from a script.
  shoot "$language-21-complication" "${locale[@]}" -screen complication
done

# A watch in English whose phone app speaks Ukrainian: the watch app follows the phone app.
shoot "en-15-phone-language" -AppleLanguages "(en)" -phoneLanguage uk -screen start

xcrun simctl shutdown "$udid" || true
ls -la "$out"
