---
name: run-diarion
description: Launch Diarion on Windows and drive it — screenshot the window, click, scroll. Use when a change needs to be seen working in the real app rather than only in the test suite, or when asked to run, start, or screenshot Diarion.
---

# Running Diarion

The suite is fast and green and still says nothing about whether a control is on screen. Layout faults —
a button pushed past the bottom edge, a gesture that fires on the wrong surface — are only visible by
looking. This is how to look.

## Read this first: it is the user's real diary

The Windows build opens the user's actual encrypted database. Everything below is safe to do; the two
things that are not are **saving anything** and **clicking blind**.

- **Never tap Save, never create a task, never tick a mood.** Open screens, toggle controls that live in
  the ViewModel, close with ✕ or the back arrow. Nothing is written until a save.
- **Take a fresh screenshot before every click, and read it.** Both halves matter. A shot you did not
  look at is worth no more than a stale one: taking a new capture and then clicking where the control was
  *last time* has already sent a click into a browser window sitting on top of Diarion. Read the image,
  confirm Diarion is the thing in front, then click. A stale coordinate once landed on the mood row and
  wrote a mood into the user's diary.
- `SetForegroundWindow` does not always win. Windows refuses it while the user is actively typing or
  clicking somewhere else — which is often, since they are watching you work. `shot.ps1` captures the
  screen region where the Diarion window is, so whatever is on top comes back in the picture instead —
  and that is also what your click would hit. If the capture is not Diarion, stop.
- `shot.ps1 -NoRaise` asks the window to draw itself instead of copying the screen, so it captures
  Diarion even with something in front of it and without taking focus. Use it when the user is plainly
  in the middle of something. It only solves looking: clicking still needs the window in front.
- **A rect of `-32000,-32000` means the window is minimized** — usually because the user just minimized
  it. Do not restore it. Stop, and say the check is outstanding.
- **Startup applies pending migrations** to the real database. That is normally fine — it would happen on
  the user's next launch anyway — but say so in your report when the branch adds one.
- If the change to be checked cannot be seen without saving, stop and ask the user first.

## Phone first: the Android emulator

Diarion ships to phones, and the Windows build is a proxy that hides whole classes of bugs: safe-area
insets, edge-to-edge layout, touch gestures, the real pixel density. The owner's rule since 2026-10-21
is the same as in Burdock: **check UI on the emulator, and use the Windows build only for what the
emulator cannot do quickly.** The popover offset of TestFlight builds 11 and 12 was invisible on
Windows and reproduced on the emulator at once.

Everything lives on `D:` — `C:` has a few hundred megabytes free and a build that writes a temp file
there dies with "There is not enough space on the disk". Prefix every command with the temp
variables below; the folder `D:\tmp\t` exists.

```bash
export TEMP='D:\tmp\t' TMP='D:\tmp\t' JAVA_TOOL_OPTIONS='-Djava.io.tmpdir=D:\tmp\t'
A=/d/tmp/Android/Sdk/platform-tools/adb.exe

# Boot (about a minute). Redirect the output to a file: a pipe into `head` closes after a few
# lines and takes the emulator down with it. Run in the background.
ANDROID_AVD_HOME='D:\tmp\android-home\avd' /d/tmp/Android/Sdk/emulator/emulator.exe   -avd burdock_api36 -no-boot-anim -no-snapshot-save > /d/tmp/t/emulator.log 2>&1
$A devices                      # emulator-5554  device

# Build and install (Release: the Debug Android build dies in the ONNX binding; about 90 s warm).
# Deploy only this way — `adb install` of the APK breaks Fast Deployment.
dotnet build Diarion.csproj -f net10.0-android -c Release -t:Install -p:AndroidSdkDirectory='D:\tmp\Android\Sdk'

# Launch, look, drive. Coordinates are device pixels: 1080x2400 at 420 dpi.
$A shell monkey -p org.diarion.app -c android.intent.category.LAUNCHER 1
$A exec-out screencap -p > /d/WORK/tmp/emu01.png
$A shell input tap 886 974
$A shell input swipe 540 1600 540 1250 400
$A shell pidof org.diarion.app  # empty after a crash; then `adb logcat -d | grep -i diarion`
```

A fresh install shows the notification prompt (twice), onboarding and the tour; **Skip** is at the top
right of onboarding and bottom left of the tour card. Halve the screenshot with PIL before reading it;
full size is wasted context. The emulator's diary is throwaway: saving there is fine. Two warnings
`XAAADB0000`/`MSB6006` from the uninstall step before the install are noise; any other warning is yours.

### Widgets on the emulator (spec 20)

- `-t:Install` uninstalls first: data, onboarding state and every placed widget are gone each time.
  Budget a fresh onboarding (notification prompt → Skip top right → tour Skip bottom left) per install.
- Place a widget: long-press an empty spot (`input swipe x y x y 1200`), tap **Widgets** in the popup
  (its position follows the press — screenshot first), tap the search field, `input text Diarion`,
  tap the Diarion row with the keyboard still up, then `input draganddrop <preview x y> <home x y> 2000`.
  Remove one by `draganddrop` onto the top edge (`540 230`) — "Item removed" confirms.
- Never test a widget tap after `am force-stop`: Android cancels a stopped app's PendingIntents, so the
  tap does nothing until the next publish. Background the app with HOME instead; the relock grace is
  30 s, so wait that long before expecting the lock screen.
- The emulator is rooted: `MSYS_NO_PATHCONV=1 adb shell "cat /data/data/org.diarion.app/files/widget-snapshot.json"`
  shows the live snapshot (and `last-crash.log` beside it). Without `MSYS_NO_PATHCONV` Git Bash
  rewrites `/data/...` into `C:/Program Files/Git/data/...`.
- Dark theme: `adb shell cmd uimode night yes|no`; widgets repaint without a relaunch.
- Blind tap chains land on system screens (a Google sign-in once): on a cold emulator the first taps
  are slow and arrive late, so screenshot between steps.

## Launch on Windows

`WindowsPackageType` is `None`, so there is a plain executable and no packaging step.

```bash
dotnet build Diarion.csproj -f net10.0-windows10.0.19041.0
cd bin/Debug/net10.0-windows10.0.19041.0/win-x64 && ./Diarion.exe
```

Start it with `run_in_background: true` and keep the task id — you will need it to stop the app, and you
will need to stop it (see below).

## Sandbox: looking without the real diary

Debug builds honour two environment variables (`Services/DebugSandbox.cs`). `DIARION_SANDBOX_DIR`
points the database and cache at a throwaway folder: the real database is never opened, the debug
mock diary is not seeded, and saving there is allowed. `DIARION_SANDBOX_ONBOARDING=1` on top shows
onboarding again without touching the real preference. `DIARION_SANDBOX_THEME=Dark` (or `Light`, `Pink`)
forces the theme for the run, again without writing the real one. The encryption key still comes from
the real SecureStorage, so nothing new is created there either. `DIARION_SANDBOX_HEALTH=1` gives the
run a made-up Apple Health (a night and a step count for every day; the two switches are kept in
memory), so the "Apple Health" card in Settings → Data and what it feeds can be seen on Windows.
`DIARION_SANDBOX_LANGUAGE=en` (or `uk`) shows the run in that language without writing the real one.
Other MAUI `Preferences` (the language row in Settings, reminder settings) are NOT sandboxed — do not
change them in a sandbox run.

The store is not sandboxed either, and Windows has none: `DIARION_FAKE_STORE=new` (a new user with
a trial on offer) or `=legacy` (a 1.0 user in the free months) puts a pretend App Store in its place,
with the Base and Plus products at the owner's prices; nothing bought there outlives the run. That
is how the paywall, the Plus screen and the "Plus" marks of the workouts are looked at on Windows.

```bash
DIARION_SANDBOX_DIR='D:\WORK\tmp\diarion-sandbox' DIARION_SANDBOX_ONBOARDING=1 ./Diarion.exe
```

Delete the folder when done. Every rule above still applies to a run without these variables.

## Drive it

Three helpers in `scripts/`, run from the repo root. Plain `-File`, **no `-ExecutionPolicy Bypass`** —
the bypass flag is refused as an endpoint-policy override, and it is not needed.

```bash
powershell -NoProfile -File .claude/skills/run-diarion/scripts/shot.ps1 -Out shot01.png
powershell -NoProfile -File .claude/skills/run-diarion/scripts/click.ps1 -X 1141 -Y 306
powershell -NoProfile -File .claude/skills/run-diarion/scripts/scroll.ps1 -X 798 -Y 500 -Notches -5
powershell -NoProfile -File .claude/skills/run-diarion/scripts/resize.ps1 -Width 400 -Height 860
```

**Judging layout? Resize first.** Diarion ships to Android and iOS. A 1440px window answers a question
nobody asked — touch targets, reach and how much of the day fits are all phone questions. `resize.ps1`
defaults to roughly a phone. It is a proxy, not a device: DPI and text scaling still differ.

`shot.ps1` waits up to a minute for the window, brings it to the front, and prints the origin:

```
OK left=78 top=78 w=1440 h=753
```

**That origin is the whole trick.** Read a coordinate off the screenshot with the Read tool, then click
`left + x`, `top + y`. Forgetting the offset puts the cursor most of a title bar away from the target,
which on a dense screen is a different control rather than a miss.

Then `Read` the PNG. A blank or black frame means the app never painted — that is a launch failure, not a
layout result.

## Stopping it, and why you must

A running Diarion holds `Diarion.Core.dll` open, and the next build fails with MSB3021 / MSB3027 "being
used by another process". Stop the background task before rebuilding. Nothing about the failure says
"your app is still open", so it costs a confusing minute every time it is forgotten.

## Cleaning up

Screenshots are scratch. Delete the PNGs when done; they are large, and a stale one in the tree is
exactly the thing the rule above warns about.

## Worked example

Checking that the task form's Save button survives the recurrence picker being open:

1. Build, launch in the background.
2. `shot.ps1` → read it → find the **Планувальник** tab.
3. Click the tab (offset applied), `shot.ps1` again, read it.
4. Click a task row in the description column — avoid the checkbox on the left and the ✕ on the right,
   both of which act rather than navigate.
5. `shot.ps1`, read: is Save on screen with the picker expanded?
6. `scroll.ps1` over the card, `shot.ps1`, read: do the fields below reach, and does Save stay put?
7. Close with ✕. Stop the background task. Delete the PNGs.

## What this cannot check

**Swipe gestures.** `SwipeView` maps to WinUI's `SwipeControl`, which is touch-first and does not respond
to a synthetic mouse drag — `drag.ps1` moves the pointer across a row and nothing happens. That is the
tool failing, not the feature: the planner's swipe-to-delete works on Android and iOS and cannot be
exercised here at all. Say so rather than reporting it as verified.

## Two instances at once

If the owner has Diarion open while you run a sandbox copy, pin yours: `shot.ps1` and `resize.ps1`
take `-ProcessId <pid>` (find it with `tasklist`), `shot.ps1` prints `pid=` in its OK line, and
`click.ps1 -ExpectPid <pid>` refuses with `WINDOW_MISMATCH` unless that process owns the window
painted under the point. Never click without `-ExpectPid` while two instances exist: the other one is the
real diary. The owner's instance also holds `Diarion.Core.dll`, so build in a detached worktree
(`git worktree add --detach D:\WORK\SOURCE_CODE\Diarion-check HEAD`) rather than in their checkout.

## When the fallback is wrong

These helpers drive the desktop, so they assume Diarion is the foreground window and nothing else is
covering it. If the screenshots come back showing another application, the click went somewhere else too
— stop, do not retry blind, and tell the user.
