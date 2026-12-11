#!/usr/bin/env bash
# Builds DiarionWatch.app into build/Release-<sdk>, where Diarion.csproj (-p:DiarionWatch=true) takes
# it from to put it into Diarion.app/Watch (spec 22, phase G). The Xcode project is generated from
# project.yml when missing. Runs on the macOS runner only; there is no Mac on the team, so the script
# has to be the whole story.
#
# Usage: build-watch-app.sh <watchos|watchsimulator> [SETTING=value ...]
#   Without settings the build is unsigned (CODE_SIGNING_ALLOWED=NO): the short loop and the unsigned IPA.
#   For App Store Connect pass manual signing, e.g.
#     build-watch-app.sh watchos CODE_SIGN_STYLE=Manual 'CODE_SIGN_IDENTITY=Apple Distribution: …' \
#       'WATCH_APP_PROFILE=Diarion Watch App Store' \
#       'WATCH_WIDGETS_PROFILE=Diarion Watch Widgets App Store' DEVELOPMENT_TEAM=9XZ2FQC6B7
#   The two profiles are named apart because the app and its widget extension (the watch-face
#   complication) each have their own; project.yml gives each target its name.
#   The app that xcodebuild signed goes into the phone app as it is: MSBuild seals it inside
#   Diarion.app and does not sign it again.
set -euo pipefail

sdk="${1:?usage: build-watch-app.sh <watchos|watchsimulator> [SETTING=value ...]}"
shift
dir="$(cd "$(dirname "$0")/.." && pwd)"
cd "$dir"

companion="org.diarion.app"

case "$sdk" in
  watchos) destination="generic/platform=watchOS" ;;
  watchsimulator) destination="generic/platform=watchOS Simulator" ;;
  *) echo "Unknown SDK '$sdk'"; exit 1 ;;
esac

echo "watchOS SDKs of this Xcode:"
xcodebuild -showsdks | grep -i watch || echo "none listed"

# What the watch app takes from the phone app: the catalogue and the words (spec 22, R1). Written
# into DiarionWatch/Resources before the project is generated, because the project lists the files
# it finds; so the project is generated anew each time.
python3 --version
python3 scripts/gen-watch-resources.py
xcodegen generate

settings=("$@")
if [ ${#settings[@]} -eq 0 ]; then
  settings=(CODE_SIGNING_ALLOWED=NO)
fi

xcodebuild \
  -project DiarionWatch.xcodeproj \
  -scheme DiarionWatch \
  -configuration Release \
  -sdk "$sdk" \
  -destination "$destination" \
  SYMROOT="$dir/build" \
  OBJROOT="$dir/build/obj" \
  ONLY_ACTIVE_ARCH=NO \
  -quiet \
  "${settings[@]}" \
  build

app="$dir/build/Release-$sdk/DiarionWatch.app"
if [ ! -d "$app" ]; then
  echo "Expected $app after the build"
  find "$dir/build" -maxdepth 2 -print | head -40
  exit 1
fi

du -sh "$app"
echo "In the bundle:"
(cd "$app" && find . -maxdepth 2 -print | sort)

plist="$app/Info.plist"
print() { /usr/libexec/PlistBuddy -c "Print $1" "$plist" 2>/dev/null || true; }

failed=0
for key in CFBundleIdentifier CFBundleShortVersionString CFBundleVersion CFBundleDisplayName \
           MinimumOSVersion DTPlatformName DTSDKName; do
  echo "$key: $(print "$key")"
done
echo "UIDeviceFamily: $(print UIDeviceFamily | tr -d '\n ')"
echo "CFBundleSupportedPlatforms: $(print CFBundleSupportedPlatforms | tr -d '\n ')"
echo "CFBundleIcons: $(print CFBundleIcons | tr -d '\n ')"

# What makes it a watch app of the phone app. Without the first key the system takes the bundle for
# an old WatchKit app and looks for an extension; without the second it belongs to nobody.
if [ "$(print WKApplication)" != "true" ]; then
  echo "WKApplication is not true in $plist"
  failed=1
fi
if [ "$(print WKCompanionAppBundleIdentifier)" != "$companion" ]; then
  echo "WKCompanionAppBundleIdentifier is '$(print WKCompanionAppBundleIdentifier)', expected '$companion'"
  failed=1
fi
case "$(print CFBundleIdentifier)" in
  "$companion".*) ;;
  *) echo "The bundle id must begin with '$companion.'"; failed=1 ;;
esac

# The catalogue and the words: without the first the watch has no list of workouts, without the
# second it shows keys where words belong. And the two beeps of the last seconds of a stretch:
# without them a session is silent, and nobody would know before it is on a wrist. And the films
# of the exercises: without them no figure moves on the watch until the phone has drawn and sent
# its own. And the figure's model with the telling moments of its movements: the watch draws the
# figure itself from it, and without it falls back on the films, which jerk.
for resource in workout-catalog.json en.lproj/Localizable.strings uk.lproj/Localizable.strings \
                en.lproj/InfoPlist.strings uk.lproj/InfoPlist.strings \
                beep-short.wav beep-long.wav exercise-films.bin \
                figure-b.glb figure-posters.json; do
  if [ ! -s "$app/$resource" ]; then
    echo "$resource is missing from the bundle"
    failed=1
  fi
done
if ! cmp -s "$app/workout-catalog.json" "$dir/../../Diarion.Core/Resources/Workouts/workout-catalog.json"; then
  echo "The catalogue in the bundle is not the phone app's catalogue"
  failed=1
fi
if ! cmp -s "$app/exercise-films.bin" "$dir/DiarionWatch/Films/exercise-films.bin"; then
  echo "The films in the bundle are not the films of the repository"
  failed=1
fi
if ! cmp -s "$app/figure-b.glb" "$dir/../../Resources/Raw/figure/figure-b.glb"; then
  echo "The figure in the bundle is not the phone app's figure"
  failed=1
fi
for language in en uk; do
  strings="$app/$language.lproj/Localizable.strings"
  if [ -f "$strings" ]; then
    start="$(plutil -extract WorkoutStartButton raw -o - "$strings" 2>/dev/null || true)"
    echo "$language.lproj: $(plutil -p "$strings" | grep -c ' => ') strings, the start button says '$start'"
    if [ -z "$start" ]; then
      echo "$language.lproj/Localizable.strings does not hold the strings of the watch's screens"
      failed=1
    fi
  fi
done

# HealthKit: without the two purposes the app is killed the moment it asks, and without the
# background mode a workout session does not keep it running with the wrist down.
for key in NSHealthShareUsageDescription NSHealthUpdateUsageDescription; do
  if [ -z "$(print "$key")" ]; then
    echo "$key is missing from $plist"
    failed=1
  fi
done
echo "WKBackgroundModes: $(print WKBackgroundModes | tr -d '\n ')"
echo "UIBackgroundModes: $(print UIBackgroundModes | tr -d '\n ')"
case "$(print WKBackgroundModes)" in
  *workout-processing*) ;;
  *) echo "WKBackgroundModes does not name workout-processing"; failed=1 ;;
esac

# The icon: App Store Connect refuses a watch app without one.
if [ ! -f "$app/Assets.car" ]; then
  echo "Assets.car is missing: the icon was not compiled"
  failed=1
fi

archs="$(lipo -archs "$app/DiarionWatch")"
echo "Architectures: $archs"
if [ "$sdk" = "watchos" ]; then
  case " $archs " in
    *" arm64 "*) ;;
    *) echo "::warning::The device build has no arm64 slice ($archs); App Store Connect asks for 64-bit watch apps" ;;
  esac
fi

# The widget extension with the watch-face complication (spec 22, D15): in PlugIns, a WidgetKit
# extension of the watch app's own versions, with its words in both languages.
appex="$app/PlugIns/DiarionWatchWidgets.appex"
if [ ! -f "$appex/Info.plist" ]; then
  echo "PlugIns/DiarionWatchWidgets.appex is missing from the bundle"
  failed=1
else
  appex_print() { /usr/libexec/PlistBuddy -c "Print $1" "$appex/Info.plist" 2>/dev/null || true; }
  echo "Widget extension: $(appex_print CFBundleIdentifier) $(appex_print CFBundleShortVersionString) ($(appex_print CFBundleVersion)), $(appex_print NSExtension:NSExtensionPointIdentifier)"
  if [ "$(appex_print CFBundleIdentifier)" != "$(print CFBundleIdentifier).widgets" ]; then
    echo "The widget extension's bundle id must be the watch app's and '.widgets'"
    failed=1
  fi
  if [ "$(appex_print NSExtension:NSExtensionPointIdentifier)" != "com.apple.widgetkit-extension" ]; then
    echo "The widget extension does not say it is a WidgetKit extension"
    failed=1
  fi
  for key in CFBundleShortVersionString CFBundleVersion; do
    if [ "$(appex_print "$key")" != "$(print "$key")" ]; then
      echo "$key of the widget extension is '$(appex_print "$key")', the watch app's is '$(print "$key")'"
      failed=1
    fi
  done
  for language in en uk; do
    strings="$appex/$language.lproj/Localizable.strings"
    title="$(plutil -extract WorkoutsTitle raw -o - "$strings" 2>/dev/null || true)"
    about="$(plutil -extract WatchComplicationAbout raw -o - "$strings" 2>/dev/null || true)"
    echo "$language.lproj of the widget extension: '$title' / '$about'"
    if [ -z "$title" ] || [ -z "$about" ]; then
      echo "$language.lproj/Localizable.strings of the widget extension lacks its words: a face would show a key"
      failed=1
    fi
  done
fi

# MSBuild signs again, with the phone app's identity, the dylibs, metallibs and frameworks it
# finds in the bundle (ComputeCodesignItems of the iOS SDK); an app and an extension of plain
# SwiftUI have none. The extension itself it leaves as xcodebuild signed it.
nested="$(find "$app" \( -name '*.dylib' -o -name '*.framework' -o -name '*.metallib' \) -print)"
echo "Code MSBuild would sign again: ${nested:-none}"

# For the record of a signed build: which profile it carries and what it is entitled to.
entitlements="$dir/DiarionWatch.entitlements"
rm -f "$entitlements"
if [ -f "$app/embedded.mobileprovision" ]; then
  echo "Embedded provisioning profile: $(security cms -D -i "$app/embedded.mobileprovision" | /usr/libexec/PlistBuddy -c 'Print Name' /dev/stdin)"
  codesign -d --entitlements - --xml "$app" > "$entitlements"
  plutil -lint "$entitlements"
  echo "Entitlements the app is signed with:"
  /usr/libexec/PlistBuddy -c 'Print' "$entitlements"
  if [ "$(/usr/libexec/PlistBuddy -c 'Print :com.apple.developer.healthkit' "$entitlements" 2>/dev/null || true)" != "true" ]; then
    echo "The signed app is not entitled to HealthKit: a workout session would be refused on the watch"
    failed=1
  fi
  # The widget extension is signed for its own identifier, with its own profile.
  if [ -f "$appex/embedded.mobileprovision" ]; then
    echo "Widget extension's provisioning profile: $(security cms -D -i "$appex/embedded.mobileprovision" | /usr/libexec/PlistBuddy -c 'Print Name' /dev/stdin)"
    codesign -d --entitlements - --xml "$appex" > "$dir/DiarionWatchWidgets.entitlements"
    case "$(/usr/libexec/PlistBuddy -c 'Print :application-identifier' "$dir/DiarionWatchWidgets.entitlements" 2>/dev/null || true)" in
      *.org.diarion.app.watchkitapp.widgets) ;;
      *) echo "The widget extension is not signed for org.diarion.app.watchkitapp.widgets"; failed=1 ;;
    esac
    codesign --verify --strict -vv "$appex"
  else
    echo "The signed watch app carries a widget extension without a provisioning profile"
    failed=1
  fi
  codesign --verify --strict -vv "$app"
else
  echo "Unsigned build (no embedded provisioning profile)"
fi

exit $failed
