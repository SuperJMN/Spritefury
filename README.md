# Spritefury

Canonical Godot 4.5 (.NET) app for running Spritefury content packs on Linux, Windows, Android, and Android TV.

The reusable battle engine stays in the `external/SuppaBattle` submodule and the pack collection that comes with the game stays in the `packs` submodule. This repository contains the playable Arena shell that loads pack folders and `.fury` archives dynamically, exposes Quick Battle, Battle Tower (with persistent saves, shop, recruitment, and multi-round training), Settings & Pack Management, and an interactive Animation Explorer.

## Projects

- `src/Spritefury.Arena.Game`: app-level orchestration for pack discovery, pack composition, normal battles, tactical rival AI, and tower runs.
- `src/Spritefury.Arena.Godot`: Godot 4.5 (.NET / C#) cross-platform host (Linux, Windows, Android, Android TV).
- `tests/Spritefury.Arena.Tests`: regression tests for pack loading, battle & tower rules, Godot rendering helpers (`GifDecoder`, `SkslTranslator`), and repository structure.
- `tools/Spritefury.Arena.Packager`: packages local pack collections into installable `.fury` archives.

## Running

After cloning:

```bash
git submodule update --init --recursive
```

Run the Godot 4.5 (.NET) host from source (requires the `.NET` build of Godot 4.5.2; the standard non-C# build cannot run this project):

```bash
~/.local/opt/godot-4.5.2-mono/Godot_v4.5.2-stable_mono_linux_x86_64/Godot_v4.5.2-stable_mono_linux.x86_64 --path src/Spritefury.Arena.Godot
```

The app reads `SPRITEFURY_PACK_ROOT` when it is set. Otherwise it loads the user-selected installed pack, falls back to the pack collection in the `packs` folder of the checkout when running from source, or to the sample packs of the engine in `external/SuppaBattle/packs` when there is none, or installs the bundled `official.fury` into `user://installed-packs` on first launch in exported builds.

Arena also reads an optional `arena.tower.json` host metadata file from the loaded pack root, intermediate bundle directories, or individual pack directories. This file is not part of the Spritefury engine pack schema; Arena uses it to theme tower floors with names, background asset ids, and per-step rival pools while falling back to procedural tower generation when it is absent.

A pack collection is a folder with an `arena.install.json` at its root and one folder for each pack. To play with another collection, set `SPRITEFURY_PACK_ROOT` to its folder, or pass it to the packager with `--source`.

Packs that declare `scripts` (bound through `invokeScript` atoms or `ruleset.scriptHooks`) run through the engine's sandboxed, deterministic Lua runtime (`SuppaBattle.Scripting`) in every battle engine Arena builds: live rounds, replacements, rival AI lookahead and replays. A pack whose scripts cannot be loaded is reported as not playable (`script-runtime-unavailable`). See `external/SuppaBattle/docs/SCRIPTING.md`.

## Packaging & Exporting

Create the installable pack archive from the pack collection:

```bash
dotnet run --project tools/Spritefury.Arena.Packager/Spritefury.Arena.Packager.csproj
```

This writes `artifacts/spritefury-official.fury` from `packs`, or from the sample packs of the engine when there is no collection. A folder with its own `arena.install.json` is a separate expansion: it is not part of that archive and gets its own in `artifacts/expansions`. The app bundles those archives too, and installs and enables each one the first time it sees it.

### Android & Android TV APK (`arm64-v8a` + `armeabi-v7a`)

```bash
./src/Spritefury.Arena.Godot/export-android.sh            # debug APK
./src/Spritefury.Arena.Godot/export-android.sh --release  # signed release APK
```

The exported APK bundles both `arm64-v8a` (phones/tablets) and `armeabi-v7a` (32-bit Android TVs), includes `LEANBACK_LAUNCHER`, marks touchscreen/faketouch/leanback as optional features, and embeds `official.fury` for first-launch installation.

### Desktop (Linux / Windows)

```bash
./src/Spritefury.Arena.Godot/export-desktop.sh --linux --release
./src/Spritefury.Arena.Godot/export-desktop.sh --windows --release
./src/Spritefury.Arena.Godot/export-desktop.sh --all --release
```

## Design Decisions

- [Decision log](docs/DECISIONS.md)
- [Godot host notes](src/Spritefury.Arena.Godot/README.md)
- [Engine versioning reference](external/SuppaBattle/docs/VERSIONING.md)

## Validation

```bash
dotnet build Spritefury.Arena.slnx -c Release --nologo
LC_ALL=C dotnet test Spritefury.Arena.slnx -c Release --nologo --no-build
```

And Godot runtime verification (shaders + animations):

```bash
~/.local/opt/godot-4.5.2-mono/Godot_v4.5.2-stable_mono_linux_x86_64/Godot_v4.5.2-stable_mono_linux.x86_64 --path src/Spritefury.Arena.Godot --check-shaders --mute
~/.local/opt/godot-4.5.2-mono/Godot_v4.5.2-stable_mono_linux_x86_64/Godot_v4.5.2-stable_mono_linux.x86_64 --path src/Spritefury.Arena.Godot --verify-animations --mute
```

## License

The code of Spritefury is available under the [MIT license](LICENSE). The bundled fonts keep the licenses next to them in `src/Spritefury.Arena.Godot/Assets/Fonts`, and the packs in the `packs` submodule are not covered by it: see their own repository.
