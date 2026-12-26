#!/usr/bin/env bash
# Builds an Android APK (debug by default, or --release when signed keystore env vars are provided)
# targeting both arm64-v8a (phones/tablets) and armeabi-v7a (32-bit Android TVs) with Leanback support.
set -euo pipefail
cd "$(dirname "$0")"

MODE="debug"
if [[ "${1:-}" == "--release" ]]; then
  MODE="release"
fi

GODOT="${GODOT:-$HOME/.local/opt/godot-4.5.2-mono/Godot_v4.5.2-stable_mono_linux_x86_64/Godot_v4.5.2-stable_mono_linux.x86_64}"
TEMPLATES="${GODOT_TEMPLATES:-$HOME/.local/share/godot/export_templates/4.5.2.stable.mono}"
export ANDROID_HOME="${ANDROID_HOME:-$HOME/Android/Sdk}"
export JAVA_HOME="${JAVA_HOME:-$(ls -d "$HOME"/.dotnet-android-jdk/jdk-17* 2>/dev/null | head -n1)}"
export GODOT_ANDROID_KEYSTORE_DEBUG_PATH="${GODOT_ANDROID_KEYSTORE_DEBUG_PATH:-$HOME/.android/debug.keystore}"
export GODOT_ANDROID_KEYSTORE_DEBUG_USER="${GODOT_ANDROID_KEYSTORE_DEBUG_USER:-androiddebugkey}"
export GODOT_ANDROID_KEYSTORE_DEBUG_PASSWORD="${GODOT_ANDROID_KEYSTORE_DEBUG_PASSWORD:-android}"
# The engine libraries are plain net10.0 projects; without this they ask for a CoreCLR
# linux-bionic-arm runtime pack that does not exist when publishing for 32-bit Android.
export UseMonoRuntime=true

# The prebuilt Android template only accepts net9.0, so net10.0 needs the Gradle build template.
if [ ! -f android/.build_version ]; then
  mkdir -p android/build
  unzip -q -o "$TEMPLATES/android_source.zip" -d android/build
  cp "$TEMPLATES/version.txt" android/.build_version
  touch android/build/.gdignore
fi

# Ensure Android TV Leanback launcher & optional-touchscreen features are present in the Gradle manifest
# so the APK is installable and discoverable on both phones/tablets and Android TVs.
python3 - <<'PY'
import xml.etree.ElementTree as ET
from pathlib import Path

manifest_path = Path("android/build/AndroidManifest.xml")
ANDROID_NS = "http://schemas.android.com/apk/res/android"
TOOLS_NS = "http://schemas.android.com/tools"
ET.register_namespace("android", ANDROID_NS)
ET.register_namespace("tools", TOOLS_NS)

tree = ET.parse(manifest_path)
root = tree.getroot()

desired_features = [
    "android.hardware.touchscreen",
    "android.hardware.faketouch",
    "android.software.leanback",
]
existing_features = {
    el.attrib.get(f"{{{ANDROID_NS}}}name")
    for el in root.findall("uses-feature")
}
for feat in desired_features:
    if feat not in existing_features:
        el = ET.Element("uses-feature", {
            f"{{{ANDROID_NS}}}name": feat,
            f"{{{ANDROID_NS}}}required": "false",
        })
        root.insert(1, el)

app = root.find("application")
if app is not None:
    for activity in app.findall("activity"):
        for intent in activity.findall("intent-filter"):
            cats = {c.attrib.get(f"{{{ANDROID_NS}}}name") for c in intent.findall("category")}
            if "android.intent.category.LAUNCHER" in cats and "android.intent.category.LEANBACK_LAUNCHER" not in cats:
                ET.SubElement(intent, "category", {
                    f"{{{ANDROID_NS}}}name": "android.intent.category.LEANBACK_LAUNCHER",
                })

ET.indent(tree, space="    ")
tree.write(manifest_path, encoding="utf-8", xml_declaration=True)
PY

# Package all local packs into one archive installed into user:// on first launch.
dotnet run --project ../../tools/Spritefury.Arena.Packager/Spritefury.Arena.Packager.csproj -- --output "$PWD/official.fury"

# Ensure imported textures (icon.png, tower.png) exist before export.
"$GODOT" --headless --path . --import --quit

mkdir -p build
if [[ "$MODE" == "release" ]]; then
  TEMP_KEYSTORE=""
  if [[ -z "${GODOT_ANDROID_KEYSTORE_RELEASE_PATH:-}" && -n "${ANDROID_KEYSTORE_BASE64:-}" ]]; then
    TEMP_KEYSTORE="$(mktemp --suffix=.keystore)"
    trap 'rm -f "$TEMP_KEYSTORE"' EXIT
    printf '%s' "$ANDROID_KEYSTORE_BASE64" | base64 -d > "$TEMP_KEYSTORE"
    export GODOT_ANDROID_KEYSTORE_RELEASE_PATH="$TEMP_KEYSTORE"
  fi
  export GODOT_ANDROID_KEYSTORE_RELEASE_USER="${GODOT_ANDROID_KEYSTORE_RELEASE_USER:-${ANDROID_SIGNING_KEY_ALIAS:-android}}"
  export GODOT_ANDROID_KEYSTORE_RELEASE_PASSWORD="${GODOT_ANDROID_KEYSTORE_RELEASE_PASSWORD:-${ANDROID_SIGNING_STORE_PASS:-}}"
  OUTPUT="build/spritefury-release.apk"
  "$GODOT" --headless --path . --export-release Android "$OUTPUT"
else
  OUTPUT="build/spritefury.apk"
  "$GODOT" --headless --path . --export-debug Android "$OUTPUT"
fi

ls -lh "$OUTPUT"
