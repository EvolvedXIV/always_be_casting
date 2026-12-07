# Always Be Casting

A Dalamud plugin for FINAL FANTASY XIV that measures the time lost between GCDs in duties. Build and test commands
are in `README.md`.

For Dalamud API knowledge, toolchain setup, gotchas and the release process, use the `dalamud-plugin` skill in
[EvolvedXIV/dalamud_reference](https://github.com/EvolvedXIV/dalamud_reference): attach that repository to the
session (it loads the skill automatically), or clone it and read `.claude/skills/dalamud-plugin/SKILL.md`.
Record what you learn here in that skill, not in this repository.

`scripts/make_repo_json.py` and `.github/workflows/` have template copies in that skill (`templates/`, with the
name replaced by `MyPlugin`). Keep both in step when changing either.

Releases update this plugin's entry in `repo.json` in [EvolvedXIV/releases](https://github.com/EvolvedXIV/releases).
The Release workflow does that with the `RELEASES_TOKEN` secret; without it, run the workflow with *Update repo.json*
off and update `repo.json` through a PR on that repository (see the skill's `reference/release.md`).

## The plugin only reads the game

The user wants it 100% transparent: it must never change anything sent to or received from the server, or anything
the game does.

- Hooks only observe: call the original with the same arguments, return its result unchanged, then copy what is
  needed. No packet hooks.
- Never write to game memory (no assignments to ClientStructs fields), never call `PreventOriginal()`.
- Chat output is local only (`IChatGui.Print`).
