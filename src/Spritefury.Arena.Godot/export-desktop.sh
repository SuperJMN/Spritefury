#!/usr/bin/env bash
# Builds standalone desktop exports (Linux x86_64 by default; pass --windows or --all, and optionally --release).
set -euo pipefail
cd "$(dirname "$0")"

TARGET="linux"
MODE="debug"
for arg in "$@"; do
  case "$arg" in
    --linux) TARGET="linux" ;;
    --windows) TARGET="windows" ;;
    --all) TARGET="all" ;;
    --release) MODE="release" ;;
    --debug) MODE="debug" ;;
    *) echo "Unknown option: $arg (supported: --linux, --windows, --all, --debug, --release)" >&2; exit 2 ;;
  esac
done

GODOT="${GODOT:-$HOME/.local/opt/godot-4.5.2-mono/Godot_v4.5.2-stable_mono_linux_x86_64/Godot_v4.5.2-stable_mono_linux.x86_64}"
EXPORT_FLAG="--export-debug"
[[ "$MODE" == "release" ]] && EXPORT_FLAG="--export-release"

dotnet run --project ../../tools/Spritefury.Arena.Packager/Spritefury.Arena.Packager.csproj -- --output "$PWD/official.fury"
"$GODOT" --headless --path . --import --quit

if [[ "$TARGET" == "linux" || "$TARGET" == "all" ]]; then
  mkdir -p build/linux
  "$GODOT" --headless --path . "$EXPORT_FLAG" Linux build/linux/spritefury.x86_64
  ls -lh build/linux/spritefury.x86_64
fi

if [[ "$TARGET" == "windows" || "$TARGET" == "all" ]]; then
  mkdir -p build/windows
  "$GODOT" --headless --path . "$EXPORT_FLAG" Windows build/windows/spritefury.exe
  ls -lh build/windows/spritefury.exe
fi
