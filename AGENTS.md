# Agent Notes

This repository is the Arena host (Godot 4.5 .NET / C#). The reusable battle
engine lives in the `external/SuppaBattle` submodule. The public pack
collection lives in the `packs` submodule.

## Versioning

Before changing pack loading, pack composition, pack packaging, replay behavior,
or generated pack output, read
`external/SuppaBattle/docs/VERSIONING.md`.

Key rules for agents:

- Pack `version` and `dependencies` are content-pack metadata. They are not the
  same as NuGet/package versions, Git tags, replay `RulesetVersion`, or
  `ContentHash`.
- Arena validates source-pack composition (`ContentPackValidator.ValidateComposition(sourcePacks)` — dependencies, cycles, base-ruleset policy conflicts, patches, and `schemaVersion`) before composing, and then validates the composed pack graph strictly. Do not bypass this by validating only the composed pack.
- `ContentHash` is deterministic replay identity derived from pack JSON content;
  it is not a semantic version and should not be hand-authored.
- Pack manifest `schemaVersion` (v1) is implemented in `SuppaBattle` (`ContentPackDefinition.CurrentSchemaVersion = 1`, defaulting to `1` when omitted in `pack.json` and rejecting unsupported versions). Schema snapshots and multi-generation migration rules remain planned; when introducing a future breaking schema generation (`schemaVersion: 2`), update the roadmap, registry, docs, and tests together.
- Submodule SHAs are part of the superproject state. If changes touch
  `external/SuppaBattle` or `packs`, commit and publish those submodules before
  publishing an Arena commit that points at them.

## Godot UI & Runtime Validation

The host lives in `src/Spritefury.Arena.Godot` and requires the `.NET` build of
Godot 4.5.2 (`~/.local/opt/godot-4.5.2-mono/Godot_v4.5.2-stable_mono_linux_x86_64/Godot_v4.5.2-stable_mono_linux.x86_64`).
The plain non-C# system `godot` binary cannot run this project.

For any Godot UI, shader, sprite, or battle presentation change:

- Build the solution cleanly (`dotnet build Spritefury.Arena.slnx -c Release --nologo`)
  and run tests (`LC_ALL=C dotnet test Spritefury.Arena.slnx -c Release --nologo --no-build`).
- Run `--check-shaders --mute` whenever `.sksl` translation or shader uniforms change.
- Run `--verify-animations --mute` whenever battle animation steps, visual attachments,
  or actor transforms change.
- Visually verify screen layout changes by capturing PNGs with `--capture-screens`,
  `--capture-tower`, `--capture-phase45`, or `--shot-dir=<dir>` and inspecting the
  rendered screenshots directly.
- Do not add brittle UI/layout tests that pin pixel positions, control hierarchies,
  or styling internals. Keep automated tests focused on durable contracts: game/pack/tower
  domain logic, pure C# rendering helpers (`GifDecoder`, `SkslTranslator`), and
  repository/export invariants.

<!-- batch-flow:begin -->
## Working in this repository

The live user request or issue defines the task. Current source and
executable tests describe implemented behaviour.

Before choosing or starting an issue, follow `docs/workflow/Claiming.md`
"Choosing and claiming work": other sessions share this machine, and
`tools/agent/issue.py` claims, publishes and cleans up an issue's work. Put
scratch files in a fresh directory of your own (`mktemp -d -p <session temp
dir>`, inside `$TMP` once claimed). In a worktree, run `git` as a plain
command with literal paths and write scripts or message bodies as files
rather than inline shell text.

Report to the user briefly, in the user's language and plain words; commits,
pull requests, issues and their comments are in Spanish. Credit no AI agent
in anything published. `docs/AgentWorkflow.md` is the index of the workflow:
it holds what every session needs and names the document under
`docs/workflow/` to read when an activity applies. Change the rules of those
documents, of the agents in `.claude/agents/` and of the skills in
`.claude/skills/` in a change of their own, not inside a feature change.
Keep the rules few and short: a change of rules adds one only for a failure
that neither review nor a tool catches, and removes what it replaces.
<!-- batch-flow:end -->
