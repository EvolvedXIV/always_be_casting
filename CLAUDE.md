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

## How it works

- **Measuring** (`Analysis/`, game-free, tested): `GcdTracker` takes, in time order, the actions the game executed,
  the server's answers (by sequence number), cancelled casts, range refusals and one frame per framework update
  (animation lock left, downtime, dead), and keeps the gaps between GCDs (`GapRecord`):
  - delay = time between − the leading GCD's recast (or cast + 0.1 s caster tax) − downtime after the GCD was ready,
    as XIVAnalysis's "GCD Delay" (`src/parser/core/modules/AlwaysBeCasting/`), but downtime only after the GCD was ready;
  - clipping = the part of the delay spent locked; lag = min(clipping, the response times of actions that started
    waiting on the server since the player was last free before the GCD was ready);
  - late when the delay > the role's margin (`Configuration/Settings.cs`); *late only because of lag* when
    delay − lag ≤ the margin (the user's choice: lag is part of the delay, not taken out first);
  - weave category by oGCD count (3+ is Multi), or Over weaving when the leading GCD's cast plus its own and every
    oGCD's animation lock (`ActionRecord.Lock`, from the server's answer; 0.6 s, 0.1 s after a cast, until it answers)
    is longer than its recast (`GapRecord.WeaveTime` > `Expected`);
  - a cast GCD that is cancelled withdraws its gap and the gap before it stays open; an action during a cast, or a
    cancel signal before the cast's last 0.1 s, means cancelled; death resets the chain.
- **Reading the game** (`Game/`): `ActionHooks` hooks `ActionManager.UseActionLocation` (every executed action,
  queued ones included; reads the GCD recast group 57, cast fields and `LastUsedActionSequence` after the original)
  and `ActionEffectHandler.Receive` (the player's answers). `GameReader` reads the lock, GCD recast and cast each frame,
  and downtime: dead, statuses with `LockActions`/`LockControl`, cutscene, between areas, limit break, no targetable
  hostile enemy in combat. `IChatGui.LogMessage` gives the range messages (ids in `GameData.RangeMessageIds`).
  `FightRecorder` runs a tracker per fight (in combat, in a duty, not PvP; actions from 5 s before count).
- **Reports** (`Reports/`): `ReportStore` (tested) keeps `recent/` (20) and `saved/` JSON files under the plugin's
  config folder; `ReportService` does the file work on a background task. The chat summary has a `[Report]` link:
  `IChatGui.AddChatLinkHandler` with one command id per report (ids start at the load time in Unix seconds, so links
  from before a reload never open another report; the last 50 work).
- **Windows**: report (`ReportWindow`), overlay (`OverlayWindow`, preview while the settings are open), settings, and
  `/abc debug` (`DebugWindow`, testing builds only, `#if TESTING`). The report's table: Time | Weaving | GCD Delay |
  Lag | Actions | Total (time between the GCDs) | Info (flag icons only: out of range, cancelled cast, late only
  because of lag, over weaving, downtime). The user dropped the Clipping column (it matches the delay whenever the GCD
  was queued behind locks); the delay's tooltip still splits it into locked and not locked. Its filters (`GapFilter`,
  tested): a margin and a lag minimum (−/+ in 50 ms steps, for that look only, reset when it closes), weave
  categories, and hiding GCDs late only because of lag (they then leave the summary too).
- **Overlay options** (the overlay only; the report shows everything): leave GCDs late only because of lag out of the
  counts (and the last late GCD), and lag out of the times (`CategoryTotals.Of`, tested). After a duty ends
  (`IDutyState.DutyCompleted`, after the fight that completed it, or leaving the duty; once per duty) it stays up
  `SummarySeconds` (30) with the last fight's numbers and a Report button, clickable even when locked.

Not yet seen in game (check with `/abc debug` in a testing build): GCD recast and cast time read right after
`UseActionLocation`, the answer's sequence matching, cancel detection, the range message ids arriving through
`IChatGui.LogMessage`, the enemy scan for downtime, and which `BoundByDuty` flags a duty sets. Since 0.1.1.0: the
answers' `AnimationLock` values (0.6 s for most actions, 0.1 s after a cast, as assumed), `IDutyState.DutyCompleted`,
and the chat link.

Saved settings and reports store enums by number: new `Role`, `WeaveCategory` etc. values go at the end.
