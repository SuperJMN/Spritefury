# Spritefury Arena (Godot 4 .NET)

Godot 4.5 (.NET) host for Spritefury Arena reusing `Spritefury.Arena.Game` (`Core`, `Content`, `Presentation`, `Arena.Game`) unchanged on `net10.0`.

## Included features

- **Full animation & visual parity:** all 43 pack `AnimationStep` types (including `BurrowActor`, `EmergeActor`, `ArcProjectile`, `ArcProjectileBarrage`, `ProjectileFlock`, `ConvergeSpritePair`, `RisingParticles`, `OrbitSprites`, `Trail`), runtime `.sksl` → Godot shader translation (scene-wide and per-particle shaders), Skia-aligned tint/flash shading, and persistent `BattleVisualAttachment` rendering (`Asset`, `Shield`, `Animation`, `SpriteCluster`).
- **Navigation, Quick Battle & Battle HUD:** Main menu with contextual pack music, Quick Battle (`3 vs 3` / `6 vs 6` + random match), searchable Team Selection with presets, and full 16:9 Battle screen with dynamic HP/status/team-pip cards, live move details, reserve switches, collapsible combat log and gamepad/TV focus support.
- **Battle Tower:** Avalonia-compatible JSON v1 saves, 20-floor progress map, Team/Shop/Recruitment/History management, floor battlefields, live difficulty switching, and multi-round Training mode with carryover, reserve recovery and checkpoints.
- **Settings & Pack Management:** persistent audio/graphics settings (music/SFX volumes, mute, shader resolution scale, 720p viewport stretch), `.fury` installation/switching/removal, content browser and validation diagnostics.
- **Animation Explorer:** interactive previewer for all pack animations, persistent attachments and primitives with selectable player/rival and attacker inversion.

## Running

Needs the .NET build of Godot 4.5.2 (the standard build cannot run C#).

```bash
~/.local/opt/godot-4.5.2-mono/Godot_v4.5.2-stable_mono_linux_x86_64/Godot_v4.5.2-stable_mono_linux.x86_64 --path src/Spritefury.Arena.Godot
```

Diagnostic arguments after `--`:
- `--screen=home|quick|team|battle|tower|settings|explorer`
- `--auto`, `--perf`, `--seed=N`, `--mute`, `--player=ID`, `--rival=ID`
- `--stretch=viewport|canvas_items`, `--shader-scale=0.5`
- `--check-shaders`: compiles every translated `.sksl` pack shader on the renderer and exits.
- `--verify-animations`: exercises all animation step types, per-particle shaders and persistent visual attachments (`--shot-dir=DIR` saves captures).
- `--capture-screens`, `--capture-tower`, `--capture-phase45` (`--shot-dir=DIR`).

## Exporting

### Android & Android TV (universal `arm64-v8a` + `armeabi-v7a` APK)

```bash
./src/Spritefury.Arena.Godot/export-android.sh            # debug APK
./src/Spritefury.Arena.Godot/export-android.sh --release  # signed release APK
```

- Uses Godot's Gradle build template (required for `net10.0`) and `UseMonoRuntime=true` (required for 32-bit ARM).
- Patches `AndroidManifest.xml` with `LEANBACK_LAUNCHER` and optional touchscreen/faketouch/leanback features so the APK installs and appears cleanly on both phones/tablets and Android TVs.
- Bundles `official.fury` and installs it once into `user://` via `PackArchiveInstaller`.
- Bundles `expansions/*.fury`; `BundledExpansionInstaller` installs and enables the new ones and updates the installed ones.
- `addons/pack_file_picker` compiles `PackFilePicker.java` into the APK. It reads the chosen `.fury` through its document URI and gives the game a private copy: Android denies the `/storage/…` path that Godot's own picker returns.

### Desktop (Linux / Windows)

```bash
./src/Spritefury.Arena.Godot/export-desktop.sh                     # Linux x86_64 debug
./src/Spritefury.Arena.Godot/export-desktop.sh --linux --release   # Linux x86_64 release
./src/Spritefury.Arena.Godot/export-desktop.sh --windows --release # Windows x86_64 release
./src/Spritefury.Arena.Godot/export-desktop.sh --all --release     # Linux + Windows release
```
