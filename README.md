# Always Be Casting

See the GCD time you lose, live and after every fight.

A [Dalamud](https://github.com/goatcorp/Dalamud) plugin for FINAL FANTASY XIV that measures the time lost between
your GCDs in duties and against training dummies ("always be casting").

- **A report after every fight**, in the style of XIVAnalysis's *Always Be Casting*: each late GCD with its time in
  the fight (and its phase, in the fights **Fight Aware** knows), the total GCD delay (in blue when only lag made it
  late, in green when it isn't time lost: an enemy's look-away, or a cleanse that couldn't wait), your part of it (the
  player GCD delay: the total less the lag, yellow from 5 times your margin, red over 10 times) and the lag (coloured
  by the server's lag: the average lag of the actions up to the GCD ready, yellow from 50 ms, red over 150 ms), flags
  for an enemy's look-away, a cleanse that couldn't wait, out of range, a cancelled cast, an action the server refused,
  late only because of lag, over weaving, and idle before or slow after downtime, the total time between the two GCDs,
  the GCDs and the oGCDs woven between them (drawn small and raised), and the buffs that changed their cast or recast
  (Swiftcast, Lightspeed, Presence of Mind, Ley Lines...). Hover an action for how long the server took to answer it,
  then everything that happened to it, to the millisecond: when you pressed it (and how long it waited in the queue),
  when the game used it and sent it to the server, the server's reply, its cast and result, and when you could act
  again. A cancelled cast is crossed out: in red when you cancelled it, in yellow when the fight did (its target died,
  for one), with a small stun icon in the corner when a knockback, draw-in, interrupt or stun did it. The header has
  the duty, the fight, your job, level and GCD recast, the date, and the time lost: in total, yours (the lag left out),
  and the lag. Open the **Summary** for a table per weave category (total delay, your part, the lag, and how many) and
  the time you couldn't act or were out of range; open the **Filters** to try another margin, show only rows with at
  least some player delay or lag (− and + change them by 50 ms), or hide delay types and flags (or the rows with no
  flag), without touching the settings. Click a column's header to sort by it (Info and Buffs put the rows with the
  same flags or buffs together). **Click a row for its timeline**, opened under it: each action's icon over its stretch,
  then a bar with its cast, animation lock and lag in order, the wait for the GCD's cooldown, the moment the GCD was
  ready and the delay after it, with the times in milliseconds. Hover any part to see how long it took.
- **Weave categories**: *Pure* (two GCDs with nothing between), *single*, *double* and *multi* (three or more) weaves,
  and **over weaving**: more oGCDs than fit before the next GCD even with no lag. That is worked out from the GCD's real
  cast and each action's animation lock, so a double weave after a Swiftcast or Lightspeed is fine, and one after a
  hardcast is over weaving.
- **Your lag is measured**: how much longer than its animation lock the game held you after each action, waiting on the
  server's answer, frame by frame. A GCD that would be within your margin without its lag is marked as *late only
  because of lag*, if you acted in time at every step: each action within your margin of when you could, or, when you
  waited for the GCD, early enough that your weave (with its animation lock and the row's average lag) still fit before
  the GCD was ready. If not, the tooltip says where you could have acted sooner. The overlay leaves those out; the
  report shows the total delay, your part and the lag side by side.
- **A live overlay** in two modes: *Detailed*, your last late GCD beside counters (time lost and how many) per weave
  category, and *Simplified*, the time lost in your last late GCD, big and popping in like a damage number, with the
  total. Its times are your part of each delay; the lag is beside it, in blue. It looks like the game's party list, or
  plain; choose the counters, move, lock, resize. Between fights in a duty, and for 30 seconds after it (adjustable), it
  keeps the last fight's numbers, with a **Report** button to that fight's report.
- **Your lag in the server info bar** (off at first; the settings' Overlay tab): "Lag 87 ms", your average lag over
  the last 15 seconds, coloured like the report's Lag column (yellow from 50 ms, red over 150 ms), grey when nothing was
  measured since. It's measured in the fights you track, or everywhere you use actions if you choose. Umbra can show it
  on its toolbar (its *Single Server Info Bar Entry* widget). Left click opens the report, right click the settings.
- **Downtime isn't measured**: time when there's no enemy you can target and hurt, you're dead or stunned, in a
  cutscene or a limit break, or must not act (Pyretic, or the last second of a debuff like Acceleration Bomb). Waiting
  before it (the GCD was ready, and none came before it) and after it (more than a second to target and start a GCD)
  is. Actions the game refused because the target was out of range or line of sight, and casts it cancelled for range,
  are flagged in the report.
- **Look-aways are forgiven**: when an enemy's look-away mechanic (a gaze, or Kefka's statue's look at it or look away)
  goes off between two GCDs, the report flags the row, and when its delay is no more than one GCD plus your margin it is
  green and not counted in the time lost (nor in the overlay's counters or the chat summary). Any enemy counts,
  targetable or not. The overlay shows no look-aways. Not every look-away is caught: those the game marks as gazes or
  shrieks, and the others the plugin knows.
- **Fight Aware** (its own tab in the settings): in the fights it knows, the plugin follows the phases and mechanics
  from what the bosses do, never from a clock, so a phase you cut short changes nothing. The report shows the phase of
  each GCD (P1, P2...), and the time a mechanic leaves you nothing to attack, or during which you must not act, isn't
  counted. Nor is what a mechanic asks of one role: a GCD a healer holds to cleanse debuffs that kill quickly
  (Throttle, in The Epic of Alexander), or the moment healers and casters must be moving (Ordained Motion, there too).
  It knows every ultimate and every savage raid, from The Second Coil of Bahamut to The Arcadion. Each fight can be
  turned off.
- **A margin per role** (tank, healer, melee, physical ranged, magical ranged): a GCD counts as late when it's more than
  that late. Defaults: 50 ms, and 100 ms for healers and magical ranged.
- **Practice on a training dummy**: outside a duty, a fight against a striking dummy is recorded too, from when you
  attack it until 10 seconds pass without an action (or you leave combat: reset the dummy from its right-click menu).
  Your next action starts another fight.
- **Reports grouped by duty**: each duty is one entry in the list (its name, then the date, job and time lost),
  holding all its fights, trash pulls and bosses, wipes included, each named after the biggest enemy in it. Click a
  duty for its overview (its fights added up, and a table of them), or one of its fights for its report. Fights at
  the dummies in one place are grouped the same way.
- **The last 20 duties are kept**, across restarts; save a duty to keep it for good. The chat summary after each
  fight has a **[Report]** link that opens it.
- **Choose where you want what** (the settings' Duties tab): a table with a row for each type of duty, and a tick box for
  its **Report** and one for the **Overlay**. The types are split like the Duty Finder: training dummies; Regular Duty
  (dungeons, normal and hard trials, normal raids, alliance raids, and other duties: guildhests, deep dungeons, variant
  and criterion dungeons that aren't savage, field operations, treasure dungeons, quest battles, the Masked
  Carnivale...); High-end Duty (every savage raid, the older ones too, extreme and unreal trials, chaotic alliance
  raids, ultimate raids, and other duties: savage criterion dungeons). Everything is ticked at first. With only the
  Overlay, nothing is kept and there's no line in the chat log, but the overlay's button still opens the last fight's
  report. PvP is never tracked.
- **A welcome window** the first time, with links to the settings and the reports, and a **?** at the top of the
  report and the settings that opens a guide to each.

Open the reports with `/abc` (or `/alwaysbecasting`), the settings with `/abc settings` and the welcome window
with `/abc welcome`.

**It only reads the game.** Nothing sent to or received from the server is changed, and the game behaves exactly as
without the plugin. The chat summary is only shown to you.

## How a late GCD is measured

For two GCDs in a row, the **GCD delay** is the time between them, less the first one's recast (or its cast time
plus the 0.1s caster tax, if longer). The GCD is **late** when the delay is over your role's margin. Flamethrower counts
as a cast for as long as its buff is on you: the next GCD is due when it ends, because you moved, used something else or
it ran out.

When you can't act (downtime), nothing is measured. A gap that downtime interrupts ends there: if the GCD had been ready
long enough to cast one more and none came, that time is its delay (idle before downtime), with only the GCD before it
in the row. The cast time of your last GCD is left out (a cast that couldn't finish before the downtime is no loss), so
a cast the downtime cancels isn't idle time. When you can act again, the first GCD may take a second (to target and
start), or what's left of the recast if that's longer; beyond that it's late (slow after downtime).

**Look-aways**: an enemy's action with the game's gaze cast effect (the eye over the caster while it casts; Mortal Gaze,
Petrifaction, Demon Eye and some 230 others), or Kefka's statue's Ave Maria and Indolent Will, goes off when its effect
comes, or when its cast ends if no effect is seen. The row it goes off in is flagged, and when its delay is at most a GCD
(the first GCD's recast) plus your margin it is green and lost no time: it stays in the report, but no total counts it.

**A cleanse that couldn't wait**: some debuffs kill quickly, so a healer who sees them coming holds the GCD to cleanse
them as they land. Where Fight Aware knows such a debuff (Throttle, in The Epic of Alexander), the row is flagged when
the next GCD is Esuna (or Exuviation) and starts within a second of the debuff landing on the party. When the debuff
landed less than a GCD after the GCD was ready, so another one wouldn't have fit, or just before it was, the row is green
and lost no time. In any other fight, a GCD held for a cleanse is time lost.

**An enemy you can't hurt** is no enemy to attack: one with a status that makes it take no damage (Invincibility and the
like), or that everyone's attacks have done nothing to for over a second, until one hurts it again. With no other enemy
there, it's downtime.

Each action locks you for a moment (its animation lock, 0.6s for most). A lock is no problem while it fits before the
GCD is ready. The **lag** is how much longer than that the game kept you locked, waiting on the server's answer,
measured frame by frame: in the unmodified game the lock only starts when the answer arrives, so it's about your ping
(tools that take the ping out of the lock leave little or none). It counts toward the delay only where the lock ran
past the moment the GCD was ready. A late GCD whose delay without the lag is within the margin is **late only because
of lag**: with 70 ms of lag and a 100 ms margin, a GCD 120 ms late is, one 220 ms late is not (it would be 150 ms late
anyway). The report splits each delay into lag, over weaving and slow (the rest: the GCD or a weave came late).

The GCD's timer is followed as the game runs it. For a few actions the server restarts it when it answers (a Ninja's
Hyosho Ranryu), so the next GCD can only go that much later: that time is waiting for the GCD, not delay. On the
timeline it's part of Waiting CD, whose tooltip says when the server restarted the timer.

**Over weaving**: the first GCD's cast and the animation locks of it and every oGCD after it (as the server gave them;
0.6s, or 0.1s after a cast, until it answers) take longer than the first GCD's recast.

**The timeline** draws each action's animation lock from the end of its cast (from its use if it's instant) and its
lag right after, as the game counted them (in reports from before 0.1.2.0, the lag is the server's response time).
A cast's answer can come before its cast bar ends; then there's no lock after the cast. Time
with nothing going on is *Waiting CD* (the GCD's cooldown) until the GCD is ready and *delay* after; everything from
the GCD ready line to the next GCD is the GCD delay, edged in red.

**The server's answer** is the round trip of the request the game sends when it uses an action: for an instant action,
until its result comes back; for a cast, until the server's reply that the cast started. It never counts the cast. The
times are taken where the game handles them, so they include up to a frame of the game's own work. An action the server
refuses didn't happen: the game takes it back, and the report marks it.

**When Lightspeed or Swiftcast runs out as you use a GCD**, the game can show an instant that the server casts. The report
then shows the cast. Moving cancels it, and the game doesn't give that GCD back, so its time is lost.

## Installing

1. In game, open `/xlsettings` → **Experimental** → **Custom Plugin Repositories**.
2. Add this URL, tick *Enabled*, and save:

   ```
   https://raw.githubusercontent.com/EvolvedXIV/releases/main/repo.json
   ```

3. Open `/xlplugins`, search for **Always Be Casting** and install it.

To get new versions before everyone else, turn on *Get plugin testing builds* in `/xlsettings` → **Experimental**, then
opt Always Be Casting in to testing builds in `/xlplugins`.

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
what the plugin reads from the game and every action, server answer and message it saw, and a **Debug log** button in
each report with everything seen during that fight; releases leave both out. The debug window's *Trace every frame*
adds the game's GCD timer on every frame and every message the server sends about you, to check a timing. Its *Flag
GCD timer restarts in reports* lists every gap whose GCD timer the server restarted, late or not, with a flag in the
Info column that says when. Both are off again when the plugin reloads.
