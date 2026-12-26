# Agent Workflow

This index holds what every session needs and names the workflow document to
read when an activity applies; read only those your task touches. `AGENTS.md`
owns the project's principles. Each rule lives in one document, and the
others point to it.

| Read when you | Document |
| --- | --- |
| choose, claim, publish or clean up an issue, run batch, carry a roadmap, or need the labels | `docs/workflow/Claiming.md` |

## Code navigation

- Find definitions, literals, every spelling of a name, tests and
  documentation with `git grep`, bounded: `git grep -n -m <n> <pattern> --
  <path>`.
- `src/Spritefury.Arena.Game` holds the host's domain (battle, packs,
  tower) and `src/Spritefury.Arena.Godot` the Godot 4.5 .NET host; their
  tests are in `tests/Spritefury.Arena.Tests/`, and the packager in
  `tools/Spritefury.Arena.Packager`.
- The engine is the `external/SuppaBattle` submodule (SuperJMN/SuppaBattle)
  and the packs are the `packs` submodule (SuperJMN/Spritefury.Packs). A
  change either needs is made and merged in that repository, through an issue
  of its own; Arena then moves the submodule to a commit on its `master`, never to an unpublished one.

## Testing

- Focused run while developing: `dotnet test tests/Spritefury.Arena.Tests/Spritefury.Arena.Tests.csproj
  --filter "FullyQualifiedName~<Class>" --blame-hang-timeout 60s
  --blame-hang-dump-type none`.
- The merge gate, which `issue.py` runs: `dotnet build Spritefury.Arena.slnx
  -c Release --nologo && dotnet test Spritefury.Arena.slnx -c Release
  --nologo --no-build --blame-hang-timeout 5m --blame-hang-dump-type none`,
  with `LC_ALL=C`.
- Tests use xUnit and FluentAssertions, by Khorikov's principles (the
  `dotnet-testing-khorikov` skill): domain and pack logic and pure rendering
  helpers, never views, layout or pixel positions. A Godot UI, shader,
  sprite or animation change is checked by running the host as AGENTS.md
  "Godot UI & Runtime Validation" says, and looking at its captures.

## Mechanisms

Recovering by reading text, or by guessing, a datum the system already had is
a defect, however small the patch that does it: an exception's message,
generated code or names parsed back, a heuristic such as "the first match".
The datum travels as data instead. For a new mechanism, look first at how a
well-established reference in the same domain does it; a design that departs
from it is justified in the issue. Existing code is not precedent: a
mechanism a change extends is judged as a new one.


## Reporting

A report says what changed, what was verified and what the user must decide,
naming issues, pull requests and files, in the user's language. Commits, pull
requests, issues and their comments are in Spanish. A subagent's brief
repeats those rules, because its report reaches the user through its parent.

A defect or test gap that review finds within the issue's scope is fixed in
the same pull request. A finding within the scope of another open issue goes
to that issue with `python3 $TMP/issue.py note <issue> --from <n> --body-file
<file>`, never into its body. Outside both, a follow-up issue takes only a
regression of an earlier change; data loss, corruption or a crash; a defect
that a user, a sample or a test of the repository shows; two internal paths
that do the same thing (name both), a path nothing uses or a mechanism that
"Mechanisms" calls a defect; or a product question for the owner. It says why
in one sentence and, for a defect, how it reproduces, and gets a `priority:*`
label. Any other defect outside the scope gets one line in the pull request
body under "Not filed", where a later change to that code finds it.
