# Decision Log

Durable design decisions for the Arena host, content packs, and local runtime
asset pipeline.

## 2026-12-04: Pack Scripts Run Through One Session-Owned Lua Runtime

Context:

- The engine runs `invokeScript` atoms and `ruleset.scriptHooks` only through
  an `ICustomEffectRuntime`, and `BattleEngine` throws when a script-bound
  ruleset has none. Arena built engines in four places (live round,
  replacement, and both AI lookahead sites); the AI sites swallowed that
  exception, so a scripted pack would have silently blinded the rival AI.

Decision:

- `PackLoadService` builds one `LuaScriptRuntime` per composed session when the
  pack declares `scripts` or binds script hooks, and exposes it as
  `LoadedPackSession.ScriptRuntime`. Unscripted packs keep `null`, so their
  battles, RNG draws and event logs stay identical to a host without scripting.
- A runtime that cannot be built (for example a Lua syntax error) becomes the
  blocking `script-runtime-unavailable` validation issue instead of a load
  failure.
- Every engine comes from `LoadedPackSession.CreateBattleEngine`.
- The AI scores a hypothetical line whose script fails (including budget
  aborts) like an illegal one, so it still decides in bounded time; the same
  failure in the live round surfaces as `LuaScriptException`.
- `NormalBattleService.CaptureReplay` / `RunReplay` record and check the
  runtime identity. The host `RulesetVersion` is
  `LoadedPackSession.ReplayRulesetVersion`: source packs as `id@version` in
  composition order, separated by `;`.

Consequences:

- The AI runs in `Task.Run`, off the Godot UI thread; the runtime serializes
  calls. Hook cost is paid per simulated round, so script-heavy packs make AI
  turns slower (measured by `ScriptedAiLatencyTests`).
- The runtime identity includes the engine build, so replays recorded with a
  different engine commit report `CustomEffectRuntime` drift by design.

## 2026-12-04: Delegate Pack Order and schemaVersion Rules to the Engine

Context:

- Arena kept its own copy of the engine's topological pack order
  (`PackLoadService.TryOrderTopologically`) for `assetsById`, `assetRoots`, and
  `arena.tower.json`, and re-implemented the `schemaVersion` range in
  `PackDirectoryDiscovery.InspectSchemaIssue`. Both could drift silently from
  `SuppaBattle.Content`.

Decision:

- Order source packs (session loading, installed catalog, archive installer and
  builder) with `ContentPackComposer.TryOrderForComposition`, the same
  implementation `ContentPackComposer.Compose` uses, so pack-relative files
  resolve with the same precedence as the composed content.
- Classify manifest `schemaVersion` with `ContentPackLoader.CheckSchemaVersion`;
  Arena only turns its `Status` into localized (es/en) messages at
  `packs.<label>.schemaVersion` (label: trimmed string `id`, else the pack
  folder name).

## 2026-12-03: Topological Pack Loading and Additive Overlay Packs

Context:

- `PackLoadService` previously ordered discovered source packs with a fixed
  `PackPriority` heuristic (`0..3`) instead of relying on `SuppaBattle.Content`'s
  canonical topological dependency ordering.
- `PackArchiveInstaller` previously validated every `.suppapack` archive as a
  standalone playable session, preventing additive/mod archives (such as an
  additional combatant or move expansion patching an installed base collection)
  from being installed and activated on top of an existing base pack.

Decision:

- Remove `PackLoadService.PackPriority` and compose source packs using canonical
  topological ordering by `dependencies` (matching `SuppaBattle.Content`),
  preserving per-source `assetsById`, `assetRoots`, and `arena.tower.json`
  resolution in topological order (so an overlay overriding base tower floors
  must declare a dependency on the base pack).
- Validate source packs with `ContentPackValidator.ValidateComposition` before
  composing (reporting `duplicate-pack-id`, `conflicting-base-ruleset`,
  `dependency-cycle`, `unsupported-schema-version`, and patch errors cleanly in
  `ValidationIssues`), followed by strict graph validation on the composed pack
  without duplicating source-level dependency or unapplied-patch issues.
- Extend `arena.install.json` (`ArenaInstallManifest`) with an optional `kind`
  field (`"base"` or `"overlay"`, defaulting to `"base"` when omitted). When
  omitted, packs declaring unresolved external required `dependencies` are
  classified as `InstalledPackKind.Overlay`.
- `PackArchiveInstaller` validates overlay archives in strict mode against a
  compatible installed base pack (or an explicitly supplied base root) before
  installing, records only the overlay's own `SourcePackIds`, and persists
  `"kind": "overlay"`.
- `InstalledPackCatalog`, `PackBootstrap`, `ArenaSettings`, and `SettingsScreen`
  separate base collections from additive overlays and validate composed
  sessions strictly before activating overlays.

Consequences:

- Pack composition, asset resolution, and `ContentHash` are invariant across
  folder names and input root permutations.
- Additive `.suppapack` overlays can be packaged, installed, toggled, and played
  in strict mode on top of any compatible base pack without modifying the base
  pack slot or leaking franchise-specific logic into the host.

## 2026-12-01: Arena Host Migrated from Avalonia to Godot 4.5 (.NET)

Context:

- Running real-time battle animations, multi-layer sprites, and procedural SkSL
  shaders on low-power 32-bit Android TV hardware (Mali-G52, `armeabi-v7a`) hit
  structural performance limits in Avalonia + Skia and required a build-time
  Mono.Cecil patcher (`Spritefury.Arena.Effects.Patcher`) to weave custom Skia
  effects into Avalonia internals.
- `Spritefury.Arena.Game` and the engine submodules (`Core`, `Content`,
  `Presentation`) already isolated battle rules, pack composition, tactical AI,
  and Tower progression from UI framework concerns.

Decision:

- Replace the Avalonia host (`Spritefury.Arena.App*`, `Effects`, and
  `Effects.Patcher`) with `src/Spritefury.Arena.Godot` targeting Godot 4.5
  (.NET / `net10.0`) with GL Compatibility rendering.
- Keep the content-pack contract unchanged: translate pack `.sksl` shaders to
  Godot `canvas_item` shaders at load time (`SkslTranslator`) and decode legacy
  animated GIFs with a zero-dependency pure-C# decoder (`GifDecoder`).
- Preserve Avalonia Tower save compatibility (JSON v1 schema) and Android TV
  discoverability (`LEANBACK_LAUNCHER`, optional touchscreen/faketouch/leanback
  features, universal `arm64-v8a` + `armeabi-v7a` APK via Gradle build template
  with `UseMonoRuntime=true`).
- Remove `deployer.yaml` until DotnetDeployer/Fleet gains Godot export support;
  exports are built via `export-android.sh` and `export-desktop.sh`.

Consequences:

- Smooth 60 FPS battle playback across desktop, mobile, and 32-bit Android TV
  without runtime IL weaving or external image-decoding NuGet dependencies.
- `Spritefury.Arena.slnx` builds and tests `Spritefury.Arena.Game`,
  `Spritefury.Arena.Godot`, `Spritefury.Arena.Packager`, and
  `Spritefury.Arena.Tests` with standard `dotnet` tooling.
- Automated Fleet releases are paused until Godot export packaging is integrated.

## 2026-05-31: Installed Pack Identity Is Arena Host Metadata

Context:

- Arena needs multiple installed `.suppapack` bundles on the same device.
- A bundle can contain several engine content packs, so no single `pack.json`
  id necessarily represents the installed Arena product.
- Tower progress belongs to the Arena host sandbox, not to the reusable battle
  engine schema.

Decision:

- Installable Arena bundles carry `arena.install.json` at the archive root with
  `formatVersion`, `installationId`, and `displayName`.
- The installer uses `installationId` as the managed install slot and replaces
  only that slot when the same id is installed again.
- The active pack selector lists managed install slots and persists the active
  `installationId` outside the pack data.
- Tower saves remain host persistence scoped to the installed pack sandbox; saves
  that cannot restore against a replacement pack stay visible as unavailable
  instead of being deleted.

Consequences:

- Renaming a downloaded `.suppapack` no longer creates a new install slot.
- The reusable `SuppaBattle.Content` pack schema stays independent from Arena
  installation and Tower progression concerns.
- Reinstalling an updated private pack can replace content while preserving
  compatible Tower progress.

## 2026-05-29: Tower Catalogs Are Arena Host Metadata

Context:

- The battle engine keeps tower/adventure progression outside Core.
- The reference app has a floor catalog that gives each tower floor a theme,
  background, and constrained rival pools.
- Putting that catalog into `pack.json` would extend the public content-pack
  schema with Arena-specific progression concepts.

Decision:

- Arena may load an optional `arena.tower.json` from the pack root,
  intermediate bundle directories, or individual pack directories.
- The file is host metadata consumed only by `Spritefury.Arena`; it is not a
  `SuppaBattle.Content` schema field and does not affect content-pack loading or
  composed pack hashes.
- Tower runs use catalog floor/step pools when present, then fall back to the
  existing seeded opponent selection if metadata is absent or too small.
- Tower battlefield resolution first honors a catalog `backgroundAssetId`, then
  falls back to existing tower floor asset naming conventions and finally the
  default battle background.

Consequences:

- Packs can ship tower theming without making the reusable battle kernel know
  about towers.
- Existing packs remain playable because `arena.tower.json` is optional.
- Catalog ids must refer to normal composed pack entities or assets; invalid or
  missing pool entries are ignored by tower selection fallback rather than
  changing battle rules.

## 2026-05-26: Arena Preserves Source-Pack Version Metadata

Context:

- Arena loads a container of source packs, composes them into one runtime pack,
  and exposes a single `LoadedPackSession`.
- Pack dependency metadata lives on source packs. A composed runtime pack is not
  a complete authored manifest of every child pack.
- The engine versioning rules are documented in
  `external/SuppaBattle/docs/VERSIONING.md`.

Decision:

- Arena validates source-pack dependency metadata before treating a loaded
  session as playable.
- Arena then validates the composed pack graph for executable references.
- Submodule SHAs remain repository versioning; pack `version` remains content
  compatibility metadata.

Consequences:

- A missing required pack dependency appears in
  `LoadedPackSession.ValidationIssues` and makes the session non-playable even
  if the composed graph has enough local data to run.
- Agents must not replace this with only composed-pack validation.
- Changes to versioning semantics should update the engine versioning document
  and this host decision if Arena behavior changes.

## 2026-05-24: Tactical Rival AI Uses Optional Generic Pack Hints

Context:

- Arena needs a stronger rival than "always use the first technique" so normal
  battles create pressure and tactical swings.
- Pack rules are intentionally data-driven and source-agnostic. Requiring every
  pack to ship an AI module would make basic playability depend on a new
  authoring burden.
- Encoding source-specific strategy in `SuppaBattle.Core` would weaken the
  engine boundary.
- Pure simulation handles damage and immediate outcomes, but it undervalues
  setup, hazards, protection, recovery, and control unless the pack can expose
  their strategic intent.

Decision:

- Keep the first tactical AI in `Spritefury.Arena.Game`.
- Choose rival commands with Utility AI: score legal generic battle commands
  with immediate simulation, positional evaluation, bounded lookahead, and a
  small generic memory of recent player/rival patterns.
- Allow optional technique-level `aiHints` in content packs. Hints contain
  generic `roles` and numeric `weights`; they are data, not executable strategy
  modules.
- Interpret hints only through agnostic concepts such as `setup`, `control`,
  `hazard`, `defense`, `recovery`, `pivot`, `finisher`, `risk`, `weather`,
  `utility`, opening pressure, health bands, reserve availability, and
  stack/refresh value.

Consequences:

- Existing packs get a more competent rival from simulation alone, while richer
  packs can guide long-term strategy without host-specific branches.
- The battle kernel remains deterministic and agnostic: it still executes
  choices, not strategy.
- Arena defaults to the `FairTense` profile: competent and punishing, but not a
  perfect solver. `Casual` and `Expert` profiles keep the same architecture with
  shallower or deeper lookahead.
- Strategy quality is bounded by what pack rules expose through battle state,
  calculations, resources, techniques, switches, outcomes, and optional generic
  annotations.

## 2026-05-22: Combatant Animations Use Generated Runtime Atlases

Context:

- Profiling showed that battle entry and combatant switching were blocked by
  `LoopingAssetImage` decoding animated GIF/APNG files and re-encoding every
  frame into Avalonia bitmaps on the UI path.
- Some combatant animations have more than 100 frames, so loading a single
  animated asset could take several seconds.
- A runtime disk cache would add invalidation, cleanup, file-locking, and stale
  asset risks to a local pack workflow that already has a deterministic
  generator.

Decision:

- Keep source GIF/APNG files in the pack as original assets and compatibility
  fallback.
- Generate a runtime `spriteSheetAnimation` asset for each combatant animation:
  a single `*.anim.png` atlas plus a same-name `*.anim.json` sidecar containing
  compact grid metadata, frame count, and default frame duration with sparse
  overrides.
- Prefer `*-anim-sheet` assets for combatant previews when present, then fall
  back to legacy `animatedSprite`, then static sprites.
- Load atlas animations directly in `LoopingAssetImage` and draw frame source
  rectangles from one Avalonia `Bitmap`.
- Do not add a runtime disk cache or global LRU cache for this slice. The pack
  generator owns invalidation by regenerating deterministic derived assets.

Consequences:

- Battle entry and switching avoid per-frame runtime PNG encoding.
- Original files remain inspectable and usable by older paths.
- The generated sidecar avoids per-frame rectangle objects because combatant
  atlases are uniform grids.
- Cache complexity stays low because derived runtime assets are normal pack
  files, not hidden mutable runtime state.
- If a future benchmark shows repeated active-combatant reloads still matter,
  add only a small explicit in-memory cache for currently mounted combatants.

## 2026-12-04: Match-Level Replays

Context:

- Replays were per round: `NormalBattleService.CaptureReplay` / `RunReplay`
  took one `NormalBattleTurnResult` and the caller had to supply the state
  before it. Replacements of defeated actives draw their own seed and can run
  `SwitchIn` effects and script hooks, but left no replayable trace.

Decision:

- The engine replays replacements itself (`BattleReplayStepKind.Replacement`,
  `BattleReplayManifest.CaptureReplacement`, SuperJMN/SuppaBattle#64), so Arena
  does not re-implement drift checks.
- `BattleSession.CaptureReplay()` is the single capture point: it returns a
  `NormalBattleMatchReplay` with the setup before the first round and every
  round and replacement (player and rival) in the order they were applied, each
  with its seed and the session's `ReplayRulesetVersion`, `ContentHash` and
  runtime identity. Screens do not compose manifests themselves.
- `NormalBattleService.RunMatchReplay` chains the steps, re-applies the host's
  `IBattleTurnStateEffect`s after the steps that recorded them, and stops after
  the first step whose event log drifts.

Consequences:

- Chaining lives in the host because post-turn effects (such as Tower reserve
  recovery) are host state changes the engine does not know about.
- Unscripted battles keep their content hash, events, seeds and RNG order
  (`UnscriptedBattleParityTests` pins a team-match golden captured before the
  change). Persistence and effect identities followed in
  "Persisted Match Replays".

## 2026-12-04: Persisted Match Replays

Context:

- Match replays only lived in memory and recorded where the host's post-turn
  effects ran, not which ones, so callers had to pass the same effects. Effects
  that emit no events (Tower reserve recovery) are not covered by the event-log
  hash: a different set only showed up in the final state.

Decision:

- Every `IBattleTurnStateEffect` declares a stable `Identity`: an id plus every
  parameter that changes what it does, in invariant culture, compared
  ordinally (`tower-training-reserve-recovery;divisor=32`). `BattleSession`
  rejects effects with a blank identity, and each replay step records the
  identities of the effects that ran after it, in order.
- A replay stores the match configuration (teams, seed, player carryover:
  `NormalBattleMatchConfiguration`) instead of a `BattleState`; the replay
  session rebuilds the initial setup with `NormalBattleService.CreateInitialSetup`.
  Content changes that still build the setup show as `ContentHash` drift; when
  the content can no longer build it (a team names an archetype, preset or
  technique the pack no longer defines) there is no state to replay from, so
  `RunMatchReplay` throws `InvalidOperationException` naming the recorded and
  current content hashes. A replay without steps records no manifest and so no
  content identity to compare.
- `RunMatchReplay` resolves recorded identities through a
  `BattleTurnStateEffectCatalog` (`Default` holds the host's built-in effects).
  An identity the catalog does not know (absent effect, or different
  parameters) is reported as a `NormalBattleMatchPostTurnEffectDrift`, makes
  `MatchesManifest` false and stops the replay after that step without running
  its effects.
- `NormalBattleMatchReplayJson` persists replays as JSON with
  `formatVersion: 1`. Enumerations are written by name and maps in ordinal key
  order, so a replay always serializes to the same text. Each step embeds its
  manifest in the engine's canonical shape (`BattleReplayManifestJson`, see
  `external/SuppaBattle/docs/VERSIONING.md`); Arena does not copy the manifest
  or `TurnChoice` shape. Reading is strict:
  missing or unsupported `formatVersion`, unknown, repeated or missing
  properties, wrong value types, unknown enumeration names, blank effect
  identities, invalid team setups (including both teams on the same side) and
  repeated map keys (case-insensitive, like the carryover maps) throw
  `InvalidDataException`.

Consequences:

- `formatVersion` versions only this document. It is separate from pack
  `schemaVersion`, `ContentHash`, `RulesetVersion` and `EngineVersion`
  (see `external/SuppaBattle/docs/VERSIONING.md`); replaying a saved file in a
  newer build reports `EngineVersion` (and, for scripted packs,
  `CustomEffectRuntime`) drift as usual. A breaking change to the document
  shape needs `formatVersion: 2` and an explicit decision about reading
  version 1.
- The engine owns the manifest shape and guards it with its own tests: a
  manifest or `TurnChoice` property, or a step or choice kind, that the shape
  does not persist fails the engine build. Under the engine's evolution rule a
  new manifest property is always written and read as optional (absent means
  the value that reproduces older manifests), so documents saved earlier stay
  readable as `formatVersion: 1`; a newer document read by an older build is
  rejected as having an unknown property. If the engine ever breaks the shape
  (renames, removes or re-means a property or enumeration name), the Arena must
  bump `formatVersion` and keep a reader for the documents already saved.
- Changing a post-turn effect's behaviour must change its identity; otherwise
  old replays would resolve the new behaviour silently.
- Packs, `ContentHash`, battle events, seeds and RNG order are unchanged.

## 2026-12-24: Battles Open With Entry Effects, And Speed Ties Come From The Seed

Context:

- `SwitchIn` effects only ran when a combatant entered during the battle, so
  the ones that start it never used their entry abilities.
- The engine breaks equal priority and action stat by the order in which it
  receives the choices, and Arena always sent the player's first.

Decision:

- `BattleSession` runs `NormalBattleService.PlayOpening`
  (`BattleEngine.StartBattle`) once when it starts and exposes it as
  `OpeningPlayback`; the battle screen plays it before the first choice.
- The opening depends only on the match configuration and its seed, so a match
  replay plays it again instead of recording it: no new step kind and the same
  `formatVersion: 1`.
- `ExecuteRoundDetailed` draws the order of the choices from the round seed,
  with a random source of its own. The round's draws do not move, and manifests
  record the choices in the order they were sent.

Consequences:

- Replays saved by earlier versions are read as before. One whose initial
  combatants have entry effects starts from a different state, so it reports
  event-log drift.
- Changing how either seed is derived changes the battles of existing seeds.

## 2026-12-24: The Game Is Called Spritefury, And Stored Identifiers Keep The Former Name

Context:

- SuppaBattle becomes Spritefury in the repositories, the code and the app.
- Android treats another package id as another app, so an update would install
  next to the old one and leave its data behind.
- Godot derives `user://` from the project name, and tower saves are keyed by
  the absolute path of the pack folder, so moving either one loses the saves.

Decision:

- Names that people or the code read change. Identifiers of data that is
  already installed do not: the Android id `com.superjmn.suppabattle.arena`,
  the installation ids `suppabattle-*`, `.suppabattle-install.json`, the
  `suppabattle-lua` replay identity, the desktop `user://` folder (set through
  `config/custom_user_dir_name`) and the desktop `SuppaBattle.Arena/tower-saves`
  folder.
- The `.suppapack` extension stays, because existing archives use it (replaced
  on 2026-12-26 by `.fury`).

Consequences:

- Android updates in place. The desktop packages have a new name, so an old
  `.deb` or Windows install stays until it is removed, but both use the same
  data.
- Changing one of these identifiers later needs a data migration.

## 2026-12-24: A Folder With Its Own Install Manifest Is A Separate Product

Context:

- An expansion has to be something that the player can turn off, not part of the
  base collection. The whole `packs` checkout was loaded and archived as one
  collection, and bundled content only reached installs without a base pack.

Decision:

- Pack discovery and `PackArchiveBuilder` leave out folders below the root that
  carry their own `arena.install.json`. The packager writes one archive for
  each of them in `expansions/`, next to the base archive.
- At startup, `BundledExpansionInstaller` handles each bundled archive once,
  by the SHA-256 kept in the settings: a new expansion is installed and
  enabled, and a changed one replaces the installed one.
- An expansion that the player disabled stays disabled, and one that they
  uninstalled is not installed again.

Consequences:

- Expansions reach existing installs with an app update. The bundled base still
  does not.
- An expansion that does not fit the active base is skipped with a warning and
  tried again at the next start.
- A root whose only content is one product is a wrapper around it, so archives
  with an extra folder still install.

## 2026-12-26: Pack Archives Use The `.fury` Extension

Context:

- `.suppapack` came from the former name of the game.

Decision:

- Everything that writes a pack archive names it `.fury`: the packager, the
  archives bundled in the app and the release archives of the packs.
- The content of the archive does not change, and the installer reads it
  whatever its extension. The file dialog offers both extensions, so existing
  `.suppapack` archives still install.

Consequences:

- Installed packs, settings and tower saves are not touched: they are tied to
  installation ids, not to archive names.
- A version of the app from before this change does not list `.fury` archives in
  its desktop file dialog. Android's picker lists every file.

## 2026-12-26: The Engine Is SuppaBattle And The Game Is Spritefury

Context:

- The engine and the game were both called Spritefury, but the engine can serve
  other games.

Decision:

- The engine goes back to the name `SuppaBattle`: its repository, its projects
  and the `external/SuppaBattle` submodule. The game keeps the name Spritefury
  and its projects stay `Spritefury.Arena.*`.

Consequences:

- Stored identifiers (Android id, data folders, installation ids) do not change.
