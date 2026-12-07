# Always Be Casting

See the GCD time you lose, live and after every fight.

A [Dalamud](https://github.com/goatcorp/Dalamud) plugin for FINAL FANTASY XIV that measures the time lost between
your GCDs in duties ("always be casting").

- **A report after every fight**, in the style of XIVAnalysis's *Always Be Casting*: each late GCD with its time in the
  fight, the GCD delay, the clipping, the GCDs and the oGCDs woven between them (drawn small and raised), and the time
  between the two GCDs. Summary per weave category, filter and sort.
- **Your lag is taken out.** The plugin measures how long the server takes to answer each of your actions and takes
  that out of the clipping it caused, so you see the time you could have saved. Idle time always counts.
- **A live overlay** with your last late GCD and counters (time lost and how many) for *Pure* gaps (two GCDs with
  nothing between) and *single*, *double*, *triple* and *quad* weaves. Choose which counters show; move, lock, resize.
- **Downtime is left out**: time when no enemy can be targeted, you're dead or stunned, in a cutscene, or in a limit
  break. Actions the game refused because the target was out of range or line of sight, and casts it cancelled for
  range, are flagged in the report.
- **A margin per role** (tank, healer, melee, physical ranged, magical ranged): a GCD counts as late when it's more than
  that late after lag is taken out. Defaults: 50 ms, and 100 ms for healers and magical ranged.
- **The last 20 fights are kept**, across restarts; save any report to keep it for good.

Open the reports with `/abc` (or `/alwaysbecasting`) and the settings with `/abc settings`.

**It only reads the game.** Nothing sent to or received from the server is changed, and the game behaves exactly as
without the plugin. The chat summary is only shown to you.

## How a late GCD is measured

For two GCDs in a row, the **GCD delay** is the time between them, less the first one's recast (or its cast time
plus the 0.1s caster tax, if longer), less any time after the GCD was ready when you couldn't act. **Clipping** is the
part of the delay you spent in an animation lock. Every action's animation lock also includes the time until the
server's answer; the sum of those answers, up to the clipping, is the **lag**, and the delay without it is the time
**lost**. A gap is one late GCD when the time lost is over your role's margin.

## Installing

1. In game, open `/xlsettings` → **Experimental** → **Custom Plugin Repositories**.
2. Add this URL, tick *Enabled*, and save:

   ```
   https://raw.githubusercontent.com/EvolvedXIV/releases/main/repo.json
   ```

3. Until the first stable release, Always Be Casting is a testing build: in `/xlsettings` → **Experimental**, turn on
   *Get plugin testing builds*.
4. Open `/xlplugins`, search for **Always Be Casting** and install it.

## Building

Needs the .NET 10 SDK and a Dalamud installation (`~/.xlcore/dalamud/Hooks/dev` on Linux, or set `DALAMUD_HOME`).

```bash
dotnet build AlwaysBeCasting.sln -c Release
```

```bash
dotnet test AlwaysBeCasting.Tests -c Release
```

The plugin is `AlwaysBeCasting/bin/x64/Release/AlwaysBeCasting/latest.zip`.

Releases are made with the **Release** workflow (see the comment at the top of `.github/workflows/release.yml`).
Testing builds (`-p:TestingBuild=true`, the workflow's *testing* channel) also have `/abc debug`, a window showing
what the plugin reads from the game and every action, server answer and message it saw; releases leave it out.
