# Always Be Casting

A Dalamud plugin for FINAL FANTASY XIV that measures the time lost between GCDs in duties. Build and test commands
are in `README.md`.

For Dalamud API knowledge, toolchain setup, gotchas and the release process, use the `dalamud-plugin` skill in
[EvolvedXIV/dalamud_reference](https://github.com/EvolvedXIV/dalamud_reference): attach that repository to the
session (it loads the skill automatically), or clone it and read `.claude/skills/dalamud-plugin/SKILL.md`.
Record what you learn here in that skill, not in this repository, following its "Adding to this skill" rules: facts
about the API in `reference/`, what this plugin built and why in `extras/`, one pull request there per session.

`scripts/make_repo_json.py` and `.github/workflows/` have template copies in that skill (`templates/`, with the
name replaced by `MyPlugin`). Keep both in step when changing either.

Releases update this plugin's entry in `repo.json` in [EvolvedXIV/releases](https://github.com/EvolvedXIV/releases).
The Release workflow does that with the `RELEASES_TOKEN` secret; without it, run the workflow with *Update repo.json*
off and update `repo.json` through a PR on that repository (see the skill's `workflow/release.md`).

## The plugin only reads the game

The user wants it 100% transparent: it must never change anything sent to or received from the server, or anything
the game does.

- Hooks only observe: call the original with the same arguments, return its result unchanged, then copy what is
  needed. Nothing on the network itself (no hooks on sending or receiving packets): only the game's own handlers of
  messages it has already received (`ActionEffectHandler.Receive`, `PacketDispatcher`'s), read after they ran.
- A hook's delegate must hand every argument back exactly: where ClientStructs' delegate has a plain `bool` argument,
  declare one with a `byte` (as for `HandleActorControlPacket`).
- Never write to game memory (no assignments to ClientStructs fields), never call `PreventOriginal()`.
- Chat output is local only (`IChatGui.Print`).

## Working with the user

- Every text players see (windows, tooltips, chat) goes to the user for review before it goes to testing. Keep it
  short and plain, about what the player sees and does, not how the plugin works.
- When the user asks whether something is possible, answer and ask what they want; don't build it yet.
- Show a filter, a column or a help text only where it can apply: the cleanses' are only in a healer's reports of a fight
  with debuffs to cleanse at once (on a DPS or a tank, the user: "unnecessary clutter").
- Never copy code from another plugin or tool (the user's rule: "I don't want any code directly copied"). cactbot,
  BossMod, XIVAnalysis, DeathRecap and the like are sources of facts only: a fight's timings, the ids of actions,
  statuses and enemies, what a number in a message means. Write the code from scratch, and check a fact against the
  user's logs where they show it.
- The manifest's `Description` (shown in Dalamud's plugin installer when the plugin is opened) stays to the point:
  80 words at most (the user's limit, room for the commands), the main functionality, not every feature (the user
  found the old feature list "a wall of text"). Don't add a line to it for each new feature.

## How it works

- **Measuring** (`Analysis/`, game-free, tested): `GcdTracker` takes, in time order, the actions the game executed,
  the server's answers (by sequence number), cancelled casts, range refusals and one frame per framework update
  (animation lock left, downtime, dead), and keeps the gaps between GCDs (`GapRecord`):
  - delay = time between − the leading GCD's recast (or cast + 0.1 s caster tax), as XIVAnalysis's "GCD Delay"
    (`src/parser/core/modules/AlwaysBeCasting/`);
  - downtime is never measured (the user's rule): it cuts the open gap (`BeforeDowntime`: no trailing GCD; its delay
    is the time the GCD had been ready, or 0, then not recorded), and when it ends a gap starts with no leading GCD
    (`AfterDowntime`), whose GCD may come `ReturnGrace` (1 s, the user's choice from 0.1.4.0; 0.5 s before, kept per gap
    in `GapRecord.ReturnGrace`, which format-3 reports get on load) after, or when the recast ends if later; a GCD used up
    to 0.5 s before the end of downtime was seen keeps its gap (`ResumeSeenLate`). Downtime seen
    by the 10 Hz scans (no target, stun) is back-dated to the last scan that saw uptime. The cut gap's delay leaves
    out the cast of the last GCD used (`CastNeeded`; the user's rule: a GCD that couldn't finish before the downtime
    isn't lost), so a cast the downtime cancels isn't idle time; if the game's cancel comes up to 0.5 s after the
    downtime is seen, the cast's gap is withdrawn and the one before it is cut instead (`Interruption`; a heal that
    keeps casting is left alone). Death resets (no gap before or after); a
    GCD within 0.5 s before the end keeps its gap. Format-1 reports (0.1.0.0) drop their gaps across downtime on load;
  - the game's GCD recast is followed each frame (`GcdTracker.GcdRecast`, tested): when its elapsed time goes back with
    no GCD used, it started again, and the next GCD can go only when it ends (the start is the frame's time less the
    elapsed time, less the offset the first reading after the use had: the recast counts from the frame after a use, for
    every GCD). The time past the leading GCD's recast is `GapRecord.RecastLag`, and when it restarted `RecastRestart`
    (from the leading GCD's use, less that offset): in `Expected`, so the GCD ready is that much later and it's Waiting
    CD on the timeline, with "GCD timer restarted by the server at x ms" on hover (the user's choice, 0.1.3.3; 0.1.3.2
    counted it as delay and lag, and format-2 reports are moved over on load). Seen in game (the user's per-frame trace,
    0.1.3.2): Hyosho Ranryu's recast started again in the frame of the server's answer, which came with the server's
    Cooldown message (ActorControlSelf 0x11: 57, 16492, 150 = group 57, the action, 1.50 s); the plugin logged "GCD
    RECAST STARTED AGAIN ... 51 ms later" (the answer 65 ms after the use, less the 14 ms the recast started after it
    anyway). Earlier logs: the next GCD 84-115 ms after Hyosho's 1.5 s, while spamming; after Raiton, none. It wasn't
    Ten's mudra charge (0.1.3.2's first try, reverted: Spinning Edge has none);
  - clipping = the part of the delay spent locked; lag = min(delay, clipping, the lag of the actions that started
    waiting on the server since the player was last free before the GCD was ready). An action's lag
    (`ActionRecord.LagEffect`) is how much longer than its animation lock the game held the player: `LockedUntil` (the
    latest frame time plus the `AnimationLock` left, over the frames while it was the last action used) minus its wait
    start (use, or cast end) and its lock (`LockOrDefault`). In the unmodified game the lock restarts when the answer
    arrives, so that's the response time; with tools that take the ping out of the lock (NoClippy-style), about 0.
    Reports from before 0.1.2.0 have no `LockedUntil` and use the response time;
  - every answer is kept (`AnsweredAt`), a cast's even when it comes before the cast bar ends (the server registers
    casts a little early; before 0.1.2.0 those were dropped, so hardcasts had no "Server answered" line, which the user
    noticed); `Response` is the wait from the use or the cast's end, 0 when the answer came before. Answers are matched
    by sequence number, or by action id when theirs is 0 or unknown (the last action with that id still waiting);
  - "Server answered" (`ActionRecord.RoundTrip`) is the round trip of the request sent at the use, never the cast (the
    user's rule): an instant action's result, a cast's start message from the server (`CastConfirmedAt`); a refusal
    counts as the reply. The user expects every action to have one ("unless I lost internet connection"); refusals and
    cancelled casts are shown as such, so "No answer from the server was seen" should only mean a real loss or a bug;
  - the server can refuse an action (`RejectedAt`; it didn't happen, the game rolls it back): a refused GCD is
    withdrawn like a cancelled cast (the gap before it is kept for every GCD until its answer, `pending`), a refused
    oGCD is no weave. The server's cancel of a cast (`ServerCancelledAt`) withdraws it even after its bar ended;
  - `ActionTrace` (tested) lists an action's moments in time order for the tooltip: pressed (`PressedAt`, `Press`:
    at once, from the queue, or placed), used (the request goes to the server), cast start confirmed, result, cast bar
    end, cancelled or refused, free to act (`LockedUntil`, not before the cast bar ends);
  - late when the delay > the role's margin (`Configuration/Settings.cs`); *late only because of lag* when delay − lag ≤
    the margin (the user's choice: lag is part of the delay, not taken out first) and the player acted in time at every
    step (the user's rule from 0.1.3.7; `GapRecord.SlowSteps`, tested), by the margin from the settings even when the
    report's filter sets another (`GapFilter.StepMargin`): a wait over the margin before an oGCD counts only if it and
    the actions after it, each with its usual lock and the row's `AverageLag`, would end more than the margin after the
    GCD ready (the user: wasted Waiting CD doesn't matter as long as the weave still fits); before the trailing GCD, or
    the downtime, only the time after both the GCD ready and the player being free counts. The waits follow the timeline
    (`Timeline.FreeAfter`). The user's example (Viper, 200 ms filter): Death Rattle 832 ms after Hindsting Strike's lock
    let them act, then Uncoiled Fury 97 ms after Death Rattle's; 279 ms late, 121 ms of it lag, so within 200 ms without
    the lag, but the player's. The Total GCD Delay's tooltip, and the timeline's Waiting CD and delay, say where the
    player could have acted sooner;
  - look-aways (the user's design, 0.1.4.0): an enemy's look-away or look-at mechanic (`GameData.IsLookAway`: the Action
    sheet's cast effect, `VFX`, is 25, the gaze eye, on about 230 enemy actions and no player's; or, from 0.1.7.0, its
    `AnimationEnd` is 2903, a petrifying shriek's, on 24, all look-aways that go off with no cast; or it is one of
    `GameData.FacingActions`, which neither tells: Kefka's statue's Ave Maria and Indolent Will, Shining Armor and
    others, found by comparing with the gazes BossMod knows) goes off when its effect comes
    (`ActionHooks`' effect hook, any caster: `LookAwayEvent`), or when its cast ends if no effect came within 1 s
    (`FightRecorder.WatchEnemyCasts`, from `GameReader`'s scans of every battle NPC but allies, targetable or not: the
    user said Kefka's look-aways come from a statue in the back; a cast gone from a scan 0.3 s or more before its end
    stopped). `GcdTracker.LookAway` keeps it once (the same action within 2 s is one) and flags the gap it falls in
    (`GapRecord.LookAways`, from the leading GCD up to the next), even a gap already closed. The report shows an Info
    flag (eye, `GapFlags.LookAway`, filterable) and the Total GCD Delay in green when the delay is at most a GCD
    (`GapRecord.GcdRecast`: the leading GCD's recast, after downtime the trailing one's, else 2.5 s) plus the margin
    (`LookAwayForgiven`). Such a GCD lost no time (the user: "it should not be considered Time Lost, but show in the
    Report"): `CategoryTotals.Of` leaves it out of every count and time (only `LookAwayCount`/`LookAwayTime`, which the
    header's (?) mentions), so the report's header and Summary, the duty list and overview, the chat summary and the
    overlay's counters skip it; its Player GCD Delay is grey, its tooltip names no slow steps, and green comes before blue.
    The overlay shows no look-aways (the user's choice): no flag, no green, and a forgiven GCD is never its last late
    one. Testing builds log every enemy cast
    (name, id, cast effect, caster, untargetable) and every look-away, to find the ones missed (the user: failing to flag
    some is fine);
  - weave category by oGCD count (3+ is Multi), or Over weaving when the leading GCD's cast plus its own and every
    oGCD's animation lock (`ActionRecord.Lock`, from the server's answer; 0.6 s, 0.1 s after a cast, until it answers)
    is longer than its recast (`GapRecord.WeaveTime` > `Expected`);
  - a GCD that channels counts as a cast for as long as its buff is on the player (0.1.8.0, the user: "we would need to
    count as GCD cast based on the flamethrower buff, as it can be interrupted at any time"): Flamethrower (`Channels`,
    tested: action 7418, status 1205, up to 10 s). `GameReader` looks for the buff every frame, and
    `GcdTracker.FollowChannel` moves the moment the next GCD is due along with it (`ActionRecord.ChannelledUntil`,
    `ChannelTime`, in `GapRecord.Expected`), never before the recast. It ends on the first frame without the buff, and
    goes on if the buff is back (the server may confirm it a moment later); or as anything else is used, whatever the
    frames still show until the server's answer, unless the buff is still there 1 s later. On the timeline it is a cast,
    but as the trailing GCD the instant it was used as; an oGCD that ends it is over weaving, as after a long cast. Of the
    GCDs, the samurai's Meditate and the blue mage's Chelonian Gate channel too (the game's texts), but hurt nothing, so
    with an enemy to attack the time in them is lost;
  - a cast GCD that is cancelled withdraws its gap and the gap before it stays open; an action during a cast, or a
    cancel signal before the cast's last 0.1 s, means cancelled (`ActionRecord.CancelledAt`, from 0.1.2.0); death
    resets the chain;
  - a cancelled cast's cause (`ActionRecord.CancelCause`, from 0.1.3.0; None means the player's doing): the fight's
    when it forced the player (`GcdTracker.Forced`: a knockback, draw-in or interrupt from the hooks, a stun when
    `CantAct` downtime starts) up to 1 s before the cancel or 0.5 s after it (`ForcedBefore`/`ForcedAfter`),
    `TargetDied` or `TargetLeft` when the cast's target was dead, gone or untargetable as the server's cancel came
    (0.1.7.0, `CastWatch`, `CastTarget`, tested), or `Downtime` when downtime is seen up to 0.5 s after it or the cancel
    came after the downtime (`Interruption`); not when the player dies. A refused action has none. The user's design: a
    cast the fight cancelled has a yellow X (the player's own, red), and for a knockback, draw-in, interrupt or stun the
    Stun status's icon (Status row 2, icon 215004, 3:4) small in the bottom right corner (`GapView.ActionIcon`); the Info
    flag is yellow when every cancel in the gap was the fight's;
  - a GCD used as an instant that the server casts (`ActionRecord.CastByServerOnly`, 0.1.7.0; seen with Lightspeed,
    which ran out on the server as the GCD was used): the game shows an instant (cast time 0) and the server's cast start
    message comes. `CastConfirmed` then gives it its cast time and takes back what was worked out from the instant. When
    that cast is cancelled the game does not give the GCD back, as it does for a cast of its own: the next one waits for
    the recast (`RecastRanUntil`), and the time is lost;
  - `Timeline` (tested) lays a gap out for the report's timeline, in seconds from its start: each action's cast, then
    its animation lock and lag as the game counted them (`LockedUntil`: the lock up to `LockOrDefault`, lag for the
    rest; nothing after a cast whose lock ended before its cast bar), in older reports the lock then the response time,
    cut short by the next action's use (the user's drawing had lock then lag). The time between actions is waiting
    until the GCD is ready (`Expected`), delay after it (when the gap is late), and before downtime, too late for the
    last GCD's cast (`CastNeeded`). A cancelled cast runs until `CancelledAt` (older reports: until the next action);
    a refused action (`Refused`, drawn like it) until the player could act again. The GCD delay is the stretch from the
    GCD ready to the next GCD.
- **Reading the game** (`Game/`): `ActionHooks` hooks `ActionManager.UseActionLocation` (every executed action, queued
  ones included; reads the GCD recast group 57, cast fields, `LastUsedActionSequence` and the player's statuses after
  the original) and `ActionEffectHandler.Receive` (the player's answers, and the game's lock after; on anyone else's
  action, an effect on the player that forces them, `EffectTypes.Forcing`, is a `ForcedEvent`; any player's attack on
  an enemy says whether it hurt it, `EffectTypes.Hurt`, a `HitEvent`; an enemy's action the fight in progress waits
  for, `Fight.WatchedActions`, is an `EnemyActionEvent`; the targets are `targetEntityIds[i].ObjectId` for `i <
  header->NumTargets`, their effects `effects[i].Effects`). `EffectTypes` (tested) has the effects' numbers: 31
  knockback and 32 to 36 draw-ins since patch 7.1, which made 29 to 51 one smaller, and 76 interrupt since 2023
  (0.1.3.0 to 0.1.5.0 had the older 32, 33 and 75; the user's logs have no such effect to check either by). Optional
  hooks (the plugin works without them; each is created in its own try/catch):
  - `ActionManager.UseAction`: the press. The `UseActionLocation` inside a call is a direct press; mode `Queue` is the
    game using the queued action, whose press is the one that put it in the queue (`QueuedActionType`/`Id` after the
    call; pressed again while it waits, the first press counts), whatever id it is used by: the queue may have the
    button's own action (Malefic) and the game use what it stands for (Malefic IV), and up to 0.1.5.0, which compared
    the ids, no queued press of such an action was found (641 of 2190 uses in the user's logs); an area-targeted
    action's press is the one that set `AreaTargetingActionId` (read before and after the call, the only read before
    an original). Stale presses are dropped each frame (`ActionHooks.Frame`) and after 5 s;
  - `PacketDispatcher.HandleActorCastPacket`: the server's message that the player's cast started (XivAlexander
    handles it for the player's own casts), the cast's round trip, its cast time and its target (`TargetEntityId`);
  - `PacketDispatcher.HandleActorControlPacket`: 0x2BC (ActorControlSelf, the action refused: arg 3 the action, arg 6
    the request's sequence, sometimes 0) and 0x0F (ActorControl, a cast cancelled: arg 3), from xivres'
    `network.h` (used by XivAlexander). Hooked with the plugin's own delegate, its last argument (a bool in
    ClientStructs' delegate) a byte, so it goes back to the game unchanged whatever the marshalling.

  The message of a cancelled cast is the same (538) whether the player moved or its target died, so `CastWatch` keeps the
  target of the cast the server started and looks at it in the object table as the cancel comes: dead, gone or no longer
  targetable, the fight cancelled it. Not for a target that wasn't there when the cast started, for the player, nor for
  a raise (`DeadTargetBehaviour` 1), whose target is dead.

  The statuses kept are those that change a cast or recast (`TimingBuffs`, tested; ids checked against the Status
  sheet by name and description: the Action sheet's `StatusGainSelf` is 0 for these actions); `FightRecorder` keeps on
  each GCD those that changed it (`TimingBuffs.Of`: haste always, a cast buff when the cast was cut to 70% or less of
  the Action sheet's). `GameReader` reads the lock, GCD recast and cast each frame, and downtime: dead, statuses with
  `LockActions`/`LockControl`, cutscene, between areas, limit break, any action punished (`Downtime.MustStop`), no
  enemy to attack in combat (hostile, targetable, and able to be hurt); its 10 Hz scan also lists every enemy's cast
  (`EnemyCast`), every enemy there to fight and whether it counts (`EnemySeen`), and, for a job with a cleanse, the
  debuffs new on the party (`DebuffsLanded`). It reads statuses in the character's own `StatusManager`, up to
  `NumValidStatuses` as Dalamud's list does. `IChatGui.LogMessage` gives the range messages (`RangeMessages`, tested).
  One about a press is flagged only when it came during a `UseAction` call or within 0.25 s after a press the game
  refused (`UseAction` returned false with nothing queued or being placed; `ActionHooks.PressBehindMessage`); a cast
  cancelled for range (543–545) always is; without the press hook, only the press errors (562, 565, 566). Seen in game
  (0.1.3.0, the user's Red Mage at a dummy, in range): 598 "Target out of range." twice with no press refused and no
  GCD late, which 0.1.3.0 flagged; likely the auto-attack's (not yet seen which). `FightRecorder` runs a tracker per
  fight (in combat, not PvP, in a duty or against a training dummy; actions from 5 s before count), only where the
  settings' Duties tab has a tick for it, Report or Overlay (`PluginConfiguration.Tracks`). The tab (the second; the
  user's request and layout, 0.1.4.1; a table with the two tick boxes a row since 0.1.9.0, "in the same order as now",
  with a line under each section's title and none between the rows, the user's correction, 0.1.9.1; `DutySettings`, all on
  by default; before, one switch for both): training dummies first, then Regular Duty (dungeons,
  trials, raids, alliance raids, other duties) and
  High-end Duty (savage raids, every one: the user didn't want only the Duty Finder's current tier; extreme and unreal
  trials; chaotic alliance raids; ultimate raids; other duties: the savage criterion dungeons, the user's choice,
  while Delubrum Reginae (Savage) and the Forked Tower stay regular), split like the Duty Finder. A place's kind
  (`GameData.DutyKindOf`, on the snapshot) comes from its Duty Finder entry (`TerritoryType.ContentFinderCondition`,
  as the duty's name; checked in the sheets: every dungeon's, trial's, raid's and ultimate's place points back to it)
  by `DutyKinds.Of` (tested): ContentType 2, 4, 5 (three parties in its ContentMemberType: an alliance raid), 28, 37
  (chaotic); a trial or one-party raid is high-end when the sheet's `HighEndDuty` mark is on (the Duty Finder's
  High-end Duty list: only the current savage tier, the unreal trial, the chaotic alliance raid and the ultimates) or
  its Duty Finder group (`ContentUICategory`, read in English whatever the game's language) is "Savage Raids
  (expansion)" or "High-end Trials (expansion)" (checked against every row: 64 savage raids, all named "(Savage)"; 47
  extreme, unreal and Minstrel's Ballad trials, none left among the trials); a variant or criterion dungeon
  (ContentType 30) whose English name has "(Savage)" is High-end Other (three: they alone need a full party of four
  with set roles); anything else is Other. Whether a fight is tracked is checked when it would start. *Report*
  (`Duties`, the name the one switch had, so its choices are kept) is looked at as the fight ends: without it nothing is
  saved, there is no line in the chat log, and the report window has no current fight; only the overlay's button opens the
  last one. *Overlay* (`OverlayDuties`, filled in from `Duties` in an older configuration by `Sanitize`; checked with
  Dalamud's serializer settings in a scratch app) is looked at every frame (`OverlayWindow.HasNumbers`, by the fight's
  `LiveView.Kind`); its column is greyed out while the overlay is off in the Overlay tab (`ShowsOverlayIn`). With the
  settings open where it isn't ticked, the overlay shows its preview. Dummy fights
  (the user wants to test on them): a battle NPC named BNpcName 541 "striking dummy" or 13078 "timeworn striking
  dummy" (`GameData.DummyNameIds`, checked in the sheet), targetable and alive, on the player's enmity list
  (`UIState.Hater`) or with the `InCombat` flag, starts one outside a duty; it counts as an enemy, so no downtime
  while it's there. Seen in game by the user: attacking a dummy puts the player in combat and the dummy on the enmity
  list, until the dummy is reset from its right-click menu, which ends the combat. So a dummy fight also ends 10 s
  after the player's last action (`FightRecorder.DummyIdleSeconds`, the user's choice; its length ends at that
  action), and the next action starts another. Its report is named "Striking dummy (place)". Each fight's `Enemy` is
  the counted enemy with the most max HP seen (`GameReader`'s scan), to tell a duty's fights apart.
- **Fight Aware** (0.1.6.0, the user: the plugin "still flags slow GCDs in fights that don't make sense", and it should
  be "as fair as possible"): time in which the fight gives the player nothing to do, or a good reason to wait, isn't
  lost.
  - *In every fight*, always on (the user: whatever can be generic, works on any fight):
    - an enemy nothing can hurt isn't one to attack (`EnemyImmunity`, tested): it has a status whose English
      description says so (`StatusRules.MakesImmune`), or every player's hits have done nothing to it for a second
      since the last that hurt it, until one hurts it again. Nor is one only others can hurt (0.1.7.0): its status names
      the one a player needs (`StatusRules.HurtOnlyBy`: a duel's Epic Villain and Epic Hero), or the player's own status
      names the enemy (0.1.8.0, `StatusRules.CantHurt`: the Omega Protocol's packet filters, M8S's wolves; the enemy found
      by its English name, or by the form a status gives it, `GameData.FormOf`: Omega-M and Omega-F trade theirs), or the
      player's last two hits or more did nothing while others' hurt it, until one of theirs hurts it. Nor is one at 1 HP
      (0.1.8.0, `EnemyImmunity.HasNothingToLose`: the fight won't let it die yet, as Nael at the end of the Unending
      Coil's P2);
    - Pyretic (`StatusRules.PunishesActing`) is downtime. So is the end of a debuff that punishes acting as it runs out
      (0.1.7.0, `StatusRules.PunishesActingAtEnd`: Acceleration Bomb, Extreme Caution, Boiling, which turns into Pyretic),
      from 1 s before, as for a fight's stops, until it is gone. And, for the roles that cast (`Categories.Casts`: healers
      and magical ranged), a debuff that freezes whoever stops moving (0.1.8.0, `StatusRules.MustMove`: Freezing Up);
    - a status that stops the player acting is downtime where the sheet has no mark for it but its text says so
      (0.1.7.0, `StatusRules.StopsActing`: a toad, a chicken, some stuns and sleeps; not Paralysis, which only does now
      and then).

    These rules read the Status sheet's English texts, and were run over every row of it (a scratch app): they match these
    and nothing else (20 rows that stop, 14 that punish as they end, 6 Pyretic, 30 immunities, 5 duels', 12 that keep the
    player from hurting an enemy they name, 2 to keep moving).
  - *In the fights it knows* (`Fights`, tested), if the Fight Aware tab has them on (`FightAwareSettings`: on by
    default, only what is turned off is saved, so a fight supported later starts on; asked when a fight starts). The
    tab lists every ultimate and every savage raid, in seven sections that open and close (0.1.8.0, the user's list and
    titles, `FightGroup`; the ultimates' open at first), a file each (`Fights.Ultimates.cs`, `Fights.SecondCoil.cs`...).
    `FightState` (tested) follows a fight from what its enemies do (a cast starting, an action going
    off, a boss there to fight), never from a clock: the user pointed out that phases come sooner when the boss dies
    faster. A phase only gives way to a later one, but for a fight that sends the group back (`FightPhase.Again`). A
    later phase seen within 5 s of the pull is the one the pull started in (a checkpoint): the report has no earlier one.
    Each gap has the phase its first GCD was in (`GapRecord.Phase`), and the report the names (`FightReport.Phases`). A
    fight can also name enemies that shouldn't be attacked, or that attacking does nothing to (`Pointless`), ones that
    mustn't die yet, once little of their HP is left (0.1.8.0, `KeepAlive`), mechanics during which any action is a
    mistake (`StopMechanic`: downtime from 1 s before the cast ends, the user's choice, until its result goes off, or 1 s
    after the cast; with `Moving`, 0.1.8.0, one that punishes standing still, only for the roles that cast), and debuffs
    to cleanse at once (`MustCleanse`).
  - *A GCD held for a cleanse* (`Cleansing`, `GcdTracker.FlagCleanse`, `GapRecord.CleanseForgiven`, tested; the user, a
    healer, waits so that the first Esuna goes off as the debuffs land), only for the debuffs a fight's `MustCleanse`
    names (`FightRecorder` hands the tracker no other): the next GCD is a cleanse, and starts at most 1 s after the first
    of them was seen on the party, or before it with the cast still going as it lands. It is forgiven like a look-away
    (`GapRecord.Forgiven`: green, no total counts it) when the debuff came less than a GCD after the GCD was ready, so
    another one wouldn't have fit, or before it was (0.1.7.0, the user agreed: the same reaction was forgiven with the
    GCD held and counted with the GCD ready just after the debuffs); else only flagged, and it counts. A row that wasn't
    late isn't flagged unless the GCD was held. The overlay shows no flag, as for look-aways.

    0.1.6.0 and 0.1.7.0 did this for any debuff a cleanse takes off, in any fight. The user: "this rule is TEA specific,
    the mechanic itself doesn't allow a lot of margin, otherwise people die. While on other fights, is not necessarily
    true." So what one fight's mechanic excuses goes in that fight's data, even where the game's data would let it work
    everywhere; only what holds whatever the fight (nothing to hurt, acting punished) is for every fight.
  - *The Epic of Alexander*: P1 the pull, P2 Limit Cut's first Hawk Blaster, P3 Temporal Stasis, P4 Perfect Alexander
    (or either boss of P2, Alexander Prime or The Final Word seen first). The True Heart, targetable for about 26 s of
    Inception Formation while Alexander isn't, takes no damage; Ordained Stillness is a stop; Ordained Motion one for
    healers and casters (0.1.8.0: each of the user's six pulls that had it lost 2.6 to 7 s around it; replayed with the
    rule, 2.3 s less a pull); Throttle (700), three for each healer in P1, must be cleansed at once.
  - *The other ultimates* (0.1.7.0, the user: "do the same for all other Ultimates"), from public timelines and
    BossMod's enemy lists, none played with it yet. The Unending Coil P1 to P5, the Weapon's Refrain P1 to P4 (P4 is
    everything after Titan; some guides call Lahabrea P4 and the Ultima Weapon P5), Dragonsong's Reprise P1 to P7 (after
    P1 a wipe restarts from P2; failing to save Haurchefant in P4 sends the group back to P2), the Omega Protocol P1 to
    P6, Futures Rewritten P1 to P5, Dancing Mad P1 to P5. Futures Rewritten's Fragment of Fate must be kept alive while
    both bosses are gone; the Weapon's Refrain's primals must awaken before they die (`KeepAlive`, 0.1.8.0: under 5% HP);
    Dancing Mad's last Blizzard III freezes whoever stands still (`Moving`, 0.1.8.0). A boss who comes back in a later
    phase (Twintania, Ser Adelphel...) can't be a cue for either. None has a debuff healers must cleanse at once, by
    their public timelines; the closest is Futures Rewritten's Quadruple Slap, whose first hit leaves a tank a Physical
    Vulnerability Up (4162) that can be cleansed before the second, 4 s later, unless that one goes to the other tank.
  - Dancing Mad's names of actions and some statuses are hidden in the sheets (`_rsv_...` placeholders) until the
    server sends them to a player in the duty, so a look-away's name is kept in the report (`LookAwayFlag.Name`), and
    `GameData` doesn't keep a hidden name it looked up. The rules don't need any of the hidden statuses.
  - *The savage raids* (0.1.8.0, the user: "implement the Fight Aware system to all the missing fights"): all 64, from the
    Second Coil of Bahamut to the Arcadion, from public timelines, BossMod's enemy lists (the newer ones) and the game's
    sheets, none played with it yet. Every public timeline was fed through `FightState` (72 runs): each phase starts
    where it should. 29 have one phase and no mechanic that needs a rule, so only the rules of every fight apply (their
    checkbox changes nothing; their (?) says so). For the rest:
    - a last raid's second boss, behind a checkpoint, is a fight of its own with its own report: a `FightPhase.OwnPull`
      puts the whole of it in its phase;
    - enemies before the boss (T6 to T8, A1S): the first phase has a cue too, so there is none until the boss is there;
    - which enemy it is (BNpcBase) isn't public for the older raids: `Cue.Named` goes by its name (BNpcName). A cue two
      phases share only counts right after the one before (`FightPhase.AfterPrevious`);
    - stops: T6's Blighted Bouquet, A10S's Gobsnick Leghops, O4S's Blizzard III (`Moving`). A3S's Throttle and M12S's Doom
      leave time for a GCD first, so no `MustCleanse`. M8S's wolves are no `KeepAlive`: killing one while a player still
      had its End debuff wiped the group only until patch 7.21 (its notes: Sand Surge and Wind Surge "dealt more damage
      than intended"; guides from before still say to hold). Check a guide's fact against the patch notes since.
  - *Every role* (0.1.8.0, the user, who plays a healer: "I fear the plugin is getting healer bias"): every role's jobs in
    the seven ultimates and the Arcadion's twelve raids were gone through (public triggers, BossMod, guides). What a
    fight forces on a role is in the data above. What it doesn't, by role: a tank's swaps and mitigation are oGCDs, and
    baits far from the boss leave a ranged GCD; a melee out of reach has one too; heals to full are GCDs; every role's
    limit break is downtime already; a cast that couldn't end before the boss leaves isn't counted (`CastNeeded`). It
    also found Flamethrower counted as lost after its first 2.5 s, in any fight: the user had it measured by its buff
    (above). Left to the user, as no fight forces them: more than 1 s to run back after downtime, the group holding damage.
  - *Another fight*: fill in its `Phases`, `Pointless`, `KeepAlive`, `Stops`, `MustCleanse` and `Notes` (a line each of
    the tab's (?), after the phases) in its tier's file. Testing builds log what that takes: every enemy cast with its
    ids, every enemy there with its base id
    and whether it counts, any debuff a cleanse takes off (the Status sheet's `CanDispel`) landing on the party when the
    player has a cleanse, the phases and stops, and every stretch of 4 s or more in which no player hurt an
    enemy (the whole group stopping may have a reason the plugin doesn't know). Checked on 14 of the user's pulls
    (0.1.5.0's logs fed back through `GcdTracker` in a scratch app, the True Heart and Throttle's landing worked out from
    the casts): each matches its report to 0.6 s with the rules off, and 905 s lost became 796 s with them on (0.1.6.0).
    0.1.7.0's corrections changed two rows in them: a cast lost at a gone target (1.1 s less) and a server's cast of an
    instant, cancelled (2.4 s more).
- **Reports** (`Reports/`), grouped by duty run (the user: a dungeon or an alliance raid made so many reports that they
  pushed the others out, and were hard to follow). A run (`FightReport.RunId`, given by `DutyRuns`, tested) is every
  fight from entering a duty to leaving it (wipes included; between areas, as on a duty's floors, doesn't end it), or
  the dummy fights in one place until the player goes elsewhere; a report from before 0.1.3.0 is a run of its own
  (`RunKey`). `ReportStore` (tested) keeps the fights of the last 20 runs in `recent/` and saved runs in `saved/`
  under the plugin's config folder, one JSON file per fight, its debug log beside it (`<id>.log`, read only when asked
  for, so twenty duties of logs aren't held in memory); a new fight of a saved run is saved. `ReportRun.Group` makes the
  list's entries. `ReportService` does the file work on a background task. The chat summary has a `[Report]` link:
  `IChatGui.AddChatLinkHandler` with one command id per report (ids start at the load time in Unix seconds, so links
  from before a reload never open another report; the last 50 work).
- **Debug logs** (testing builds only): `EventText` writes each event as a line with names (USE, ANSWER, CAST STARTED,
  REFUSED, KNOCKED BACK, LOOK AWAY...), from 0.1.7.0 with the target and the player's MP on a use and what the target
  says about a cancelled cast; a player is only "self", "a party member" or "a player", never named. `FightRecorder` adds
  its own notes (fight start and end, downtime, cast stopped, gaps closed or withdrawn, every enemy cast, the enemies
  there, debuffs landing, phases, and from 0.1.7.0 any message the game gave a press it refused, once a second) through
  `[Conditional("TESTING")]` helpers, so release builds have no call. The debug window shows the last 300
  (`DebugLog`), and each fight keeps all of its own (`FightLog`, times from the fight's start), saved in its report
  (`FightReport.DebugLog`; null in releases). The report's "Debug log" button opens them in `ReportLogWindow` (a
  filter, copy to clipboard; the live fight's so far). The user found the old window's raw ids of no use. The debug
  window's "Trace every frame" (session only, `FightRecorder.Trace`) adds a line per frame with the game's GCD recast
  and the start it implies, and every ActorControl message for the player (`ServerMessageEvent`; 0x11 named as xivres'
  Cooldown): how to check a timing for sure rather than infer it (the user asked for proof of Hyosho Ranryu's recast).
  Its "Flag GCD timer restarts in reports" (session only, `Plugin.ShowTimerRestarts`, always off in releases; the user
  wanted it only there) lists every gap with `GapRecord.TimerRestarted`, late or not (`GapFilter.ListTimerRestarts`,
  tested), with a green history icon in the Info column saying when it restarted.
- **Windows**: report (`ReportWindow`), overlay (`OverlayWindow`, below), settings, and
  `/abc debug` (`DebugWindow`, testing builds only, `#if TESTING`). The report list, the user's design: a run per
  entry on two lines (the duty's name; then date, jobs and time lost, drawn on the draw list over a `Selectable`), a
  run with several fights opening to them (number, enemy, time lost) and to its overview (`DrawRun`: the fights'
  totals added up, `CategoryTotals.Sum`, each at its role's margin, and a table of the fights). Save works on the
  whole run ("Save duty"); Delete on a fight or a run. The report's table, in the user's order: Time (after the gap's
  phase in grey, "P2 3:04", its name on hover, in a fight Fight Aware knows) | Total GCD Delay (the whole delay: white
  when late, green when a look-away or a cleanse forgives it, blue when late only because of lag) | Player GCD Delay
  (`GapRecord.PlayerDelay`, grey when not counted, the delay less the lag; the user found a 0.58s delay in orange
  misleading when 0.31s of it was lag: white under 5 times the margin, yellow from 5 to 10 times, red over,
  `Severities.OfPlayerDelay`, tested) | Lag (coloured by the server's lag, not the lag in the delay, the user's
  thresholds: `GapRecord.AverageLag`, the average `LagEffect` of the actions used before the GCD was ready, white
  under 50 ms, yellow from 50 to 150 ms, red over, `Severities.OfLag`, tested) | Info (flag icons only: a look-away, a
  cleanse, out of range, cancelled cast, late only because of lag, over weaving, idle before or slow after downtime) |
  Total (time between the GCDs) | Actions | Buffs (status icons of what changed the row's GCDs: casts made instant or
  shorter, haste; the user's examples: Lightspeed, Swiftcast, Presence of Mind); no column for the weave category (the
  user wants only over weaving flagged; the others are filters). Every header has a tooltip, and a click on one sorts
  by it (ImGui's sortable table; the order combo is gone): Time, the delays, Lag and Total by value; Info and Buffs
  put the rows with the same flags or buffs together, in any order, and those with none last (the user's request;
  `RowGroups`, `GapRecord.InfoFlags`, which the Info column draws from, and `BuffIds`, tested); not Actions. The rows'
  highlight under the mouse is fainter than Dalamud's (`Widgets.RowHighlight`), which is the grey of disabled text and
  hides it. An action's tooltip (also on the timeline's icons) gives "Server answered in X ms" (`GapView.AnswerText`),
  then the action's trace, each moment to the millisecond (`Widgets.ClockMs`). The Info column flags a refused action
  (undo icon). The user dropped the Clipping column and doesn't want the time locked called clipping (the base lock is
  part of weaving); the total's tooltip splits it into lag, over weaving (`WeaveTime` − `Expected`) and slow. The
  header, the user's layout (0.1.3.5; `ReportWindow.FlowLine` wraps each line's items in a narrow window): the duty,
  the fight, job and level, GCD recast, then the buttons; the date and length; "Total time lost: X; Player time lost:
  Y; Total lag time: Z; N late GCDs" with a grey (?) saying the margin is the configured one (and where to set it).
  Then two collapsing boxes. Summary: a table of the weave categories by Total delay, Player delay, Lag delay and
  Occurrences (`CategoryTotals`: `Time`, `PlayerTime`, `LagTime`, `Count`, tested), and one of Unable to act (the
  downtime, "not accounted for") and Out of range (the player's part of the late GCDs flagged so). Filters
  (`GapFilter`, tested): total GCD delay equal or above (the margin, for that look only: the only filter that changes
  what counts as late and the time lost), player GCD delay and lag equal or above (−/+ in 50 ms steps; the three reset
  when the window closes), the delay types, and the Info flags (`GapFlags`, with their icons, `GapView.FlagKinds`;
  over weaving is a category; cleanses only where `FightReport.ShowsCleanses`, tested: a healer's report of a followed
  fight with a `MustCleanse`, or one with a GCD held for one, as a blue mage's can have) that hide rows, then None (the
  user's request, 0.1.4.2:
  `GapFilter.ShowUnflagged`, unticked hides the rows with nothing in the Info column, `GapFilter.HasInfo`, tested
  against `GapRecord.InfoFlags`).
  The duty overview has the same header lines and Summary.
- **The report's timeline** (the user's design: icons over brackets, the bar, times under it, hover for durations): each
  row is a `Selectable` across the columns (`SpanAllColumns | AllowItemOverlap`, drawn under the cells; the arrow and
  time are drawn on the draw list), and clicking it opens a row under it (`openRows`, by the gap's time). A row the
  filters hide closes (the user saw an open timeline outlive its row's filtering, 0.1.3.6), and each row's ImGui id is
  its gap's time, not its place in the table. ImGui tables can't span columns, so the timeline is drawn from the first
  cell across the row: the right edge is the last cell's (`TableSetColumnIndex`), and the cell's clip rectangle, read
  from `ImDrawListPtr.CmdHeader.ClipRect` (its height is the scrolling rows' under the frozen header), is widened to the
  row. `TimelineLayout` places everything without ImGui (icons a row up when they would overlap, ms labels in two rows
  by importance, the rest left out, a legend of what's shown); `TimelineView` draws it and the tooltips. To check a
  layout change, draw `TimelineLayout`'s output as SVG in a scratch console app and screenshot it with Playwright
  (that's how it was designed). Colours (`TimelinePalette`): the dataviz skill's dark palette, checked with its
  validator as a set where every pair can touch: cast blue, animation lock teal, lag amber, delay red (the user's orange
  lag failed next to red), "Waiting CD" grey (the user's name: the GCD's cooldown); "couldn't act" ends hatched grey.
- **Overlay** (`OverlayWindow`; `OverlayPainter` draws it; the user's drawing and design, 0.1.10.0). It shows and counts
  only the player's part of a delay (the user: "All it matters is how much time was lost that is the player to blame and if
  part of it is lag, but using just icons"; `GapRecord.LateByPlayer`, `CategoryTotals.Of`'s `playerOnly`, tested): the lag
  is beside it, in blue in brackets with the report's Wifi icon, and a GCD late only because of lag is neither shown nor
  counted. Up to 0.1.9.1 that was two options; the report still has the whole delay. No "x s between GCDs", no "lag x, slow
  x" and no flags any more (the user), so a GCD refused for range but not late isn't its last late GCD either.
  - *Two modes* (`OverlayMode`). Detailed, in the drawing's proportions: a clock and when it was, the actions, the player's
    part of the delay, one under the other; the counters on their right. They don't move: the left side keeps its room, and
    more than two weaves are drawn smaller (`IconRow`, tested). Simplified (the user's pick of three layouts in a moving
    mock-up, "in a row, where the total is outside in FFXIV gold font"): the clock line at the top left as on the Detailed
    one (0.1.10.2, the user), then the actions and that time, big, in the damage numbers' font with a small "s" (the user),
    the lag beside it; the total over the band, like the party list's "SOLO". The time pops in like a hit (`HitPop`, tested:
    grows past its size, flashes white, settles), in the colours of the report's Player GCD Delay, and only when a new one
    comes (`LateGcdWatch`, tested): not one that was there when the overlay came up, nor the one before when a cancelled cast
    withdraws the last. It stays as bright until the next one: up to 0.1.10.1 it dimmed after 4 s ("I don't want this thing to
    be fading out after it happens").

    Both have the actions at the same size, 42 (the user, on 0.1.10.0, where the Simplified one had them at 28: "match the
    skill size on the Simplified"). The Simplified one's texts have the sizes the user worked out from 0.1.10.1's: the time
    1.4 times as big, the lag 1.2 times, the total 0.76 times. The Wifi icon is as high as the digits beside it (the user;
    drawn by hand in both modes, `OverlayPainter.Wifi`, as the clock is).
  - *Two looks* (`OverlayLook`). The party list's, the default: the game's text (Axis) with its blue glow, on a dark band
    that fades out at the sides (85% black, as in the user's screenshot; its own Background setting, `BandAlpha`). Plain:
    Dalamud's text on a flat window, the look up to 0.1.9.1.
  - *Text* is drawn from the game's own letters, sharp at any size and growing evenly with the Size slider. `GameLetters` reads
    them once from the player's install, in the background (the overlay waits for it): Axis for the text, Jupiter for the big
    time (the damage numbers' font), MiedingerMid for the total. `LetterSheet` (`Overlay/Letters.cs`, tested) makes the
    characters needed for the size drawn, and `OverlayFont` puts them on a texture and lays words out, once for each.
    - Why not Dalamud's fonts: the game's are pictures at a few sizes. Dalamud stretches one to any other size, "causing blurry
      text in general" (the user, 0.1.10.0); keeping to the closest of those sizes made text sharp but "jumping in font size,
      not smooth increase or decrease" (0.1.10.1: the total went 132, 168, 196, 253 px wide as the size went from 0.7 to 1.3).
    - Pictures come from the font's biggest size (Lanczos, a little contrast), at four places between two pixels, so letters
      stay evenly apart. At exactly one of its own sizes the font's pictures are used as they are (1.00x is the game's own
      text). Spacing is taken between the font's sizes on either side, or words would jump at those: each has its own, in whole
      pixels.
    - Text is placed by its zero, measured in its picture: Jupiter's digits are old-style figures (0, 1 and 2 low, the others
      higher or below the line).
    - A Dalamud font that isn't the game's (plain look) goes through ImGui instead (`SharpFont`: made again at each new size).
    - Measured in the offscreen preview: 0.03 to 0.05 ms a frame (0.1.10.1: 0.05 to 0.10); 4 ms when the size changes.
  - ImGui cuts what a window draws at half its padding on the left and the right, which cut the band off before it had faded
    out (seen in the same screenshots): `Background` draws it with a clip rectangle of its own.
  - With the settings open it is a preview: the drawing's numbers, or for the Simplified one a new sample every 3 s, each later
    in the fight.

  After a duty ends
  (`IDutyState.DutyCompleted`, after the fight that completed it, or leaving the duty; once per duty) it stays up
  `SummarySeconds` (30) with the last fight's numbers and a Report button, clickable even when locked. The button is
  also there between fights in the duty (the user: to open it quickly between pulls; `OverlayWindow.ShowsReportButton`), not
  during a pull, so a locked overlay still lets clicks through then. Nothing says that it was the last fight, nor which duty
  (0.1.10.2; the user: "crap text", "no point"). Where *Report* isn't ticked the button was missing (the user, after a
  dungeon): `ReportService.Unkept` now holds that last fight in memory for it, off the list and the disk, and the report has a
  Save button instead of Save duty and Delete.
- **Lag in the server info bar** (the user's design, 0.1.5.0, for Umbra's toolbar): `ServerInfoEntry` adds the entry
  "Always Be Casting" to Dalamud's server info bar (`IDtrBar`; Umbra shows it with its *Single Server Info Bar Entry*
  widget, or with the others in its *Server Info Bar* widget). It reads "Lag 87 ms": the average lag of the last 15 s
  (`LagMeter`, tested; the user changed 10 s to 15 s), each action's lag as the report's (`ActionRecord.LagEffect`, the
  same rules as `GcdTracker`; `FightRecorder` feeds it every action and frame, in a fight or not). Coloured like the
  report's Lag column (`Severities.OfLag`) with UIColor rows 25 (yellow) and 17 (red), the closest to Dalamud's; grey
  (row 3) with the last value when nothing was measured in the last window, "Lag -- ms" before the first; no count of
  actions (the user: just the value). It counts actions in the fights tracked (Report or Overlay ticked), or everywhere
  with *Ignore the Duties tab* (`OverlaySettings.ServerInfoLagEverywhere`: open world, PvP, duty types with no tick); an
  action counts when used, or its lag became known, while measuring (so the pull's). Off at first (`ServerInfoLag`).
  Left click opens the report, right click the settings. The user chose this over a native Umbra plugin, which players
  must opt in to and which Umbra refuses after each of its minor updates until rebuilt.
- **Welcome and guides** (0.1.3.8, the user's design): `WelcomeWindow`, in the user's words (grammar fixed), opens by
  itself once, in game and out of combat (`Plugin.ShowWelcomeOnce`), until it is closed
  (`PluginConfiguration.WelcomeShown`, set in `OnClose`, so players updating see it once too); `/abc welcome` opens it
  again. Its Settings and Report links open those windows and leave it open. Its feedback line has no link yet (the
  user: a Discord link eventually, once more players use it). The ? in the settings' and the report's title bars
  (Dalamud's `TitleBarButton`, `GuideWindow.OpenButton`) each open their own guide, in sections that open and close like
  the report's Summary (`GuideWindow`); the texts are in `Guides.cs`: the settings' (margins first, open: they change
  only what is flagged, every GCD is recorded) and the report's (its parts, then an FAQ). `TextPage` lays their text out
  like a web page (0.1.3.9; the user found 0.1.3.8's tight lines hard to read): lines 0.35 em apart, paragraphs 0.8 em,
  list items 0.6 em, a section's text indented under its header's title, a margin of an em around the window. FAQ
  questions are violet bars 0.3 em apart, an open one's answer under its text with a violet line down the left (the
  user's pick of three looks: a bar, a bar and that line, a bar and a box). Gaps are whole pixels: a fraction leaves a
  window sized to its text a fraction too short, which shows a scrollbar. It wraps text with coloured names and links (a
  word per item, as ImGui's wrapped text has one colour).

Seen in game (0.1.5.0, the user): the lag in the server info bar ("has been working fine").

Seen in the user's debug logs (0.1.5.0, 14 pulls of The Epic of Alexander on Astrologian, in two duty runs, wipes
grouped with their run): direct, queued and placed presses; the server's cast start message for every cast; every
hardcast's answer before its cast bar ended (685 of 685); a refusal's args (0x2BC: arg 1 the log message, 563 or 606,
arg 3 the action, arg 6 the sequence) and a cancelled cast's (0x0F: 538 or 541, 1, the action), and their gaps
withdrawn; "Target is not in range." (566) and 598 during a refused press, flagged (10), and without one, not (2);
Lightspeed and Swiftcast still listed as the action they speed up is used.

Seen in the user's debug logs (0.1.6.0, 16 pulls of The Epic of Alexander on Astrologian, 2026-12-22): Fight Aware.
- Every phase at its cue (P2 15 times, P3 9, P4 6); the True Heart (`BaseId` 11346), there for 26 s, not counted; Cruise
  Chaser immune from 2.6 s after Limit Cut's cast starts until the group breaks its shield (4 to 7 s), and Alexander Prime
  during Divine Judgment until Brute Justice, the second of the other two, is dead (the same scan in all 6 pulls, so by its
  status, not by hits); Throttle seen landing on all 6 at once; Ordained Stillness's stop (6 times, 1.3 to 1.4 s). The
  5 s forced march after The Final Word is "can't act", a healer's limit break is downtime.
- Ordained Stillness went off 0.30 to 0.41 s after the cast time the client gives (as BossMod says of all enemies'
  casts); the look-aways wait 1 s for theirs (`EffectWait`), so they have room for it.
- The first Esuna went off 0.3 to 0.9 s after the debuffs were seen; all 8 GCDs held for it were forgiven.
- Presses: 3,363 of 3,376 uses had theirs found, queued ones of replaced buttons too. The other 13 are Earthly Stars
  placed while something else still locked the player: the game uses them as the lock ends (within 11 ms), after
  `ActionHooks.Frame` has dropped the press.
- `LockedUntil`, measured from frames: 0.66 s after an instant in every pull, these and 0.1.5.0's 14, with answers in
  0.12 s, so another plugin shortens the lock (0.72 s without one). The lock read after the answer says 0.600 or 0.535 s
  by which plugin hooked last: don't conclude anything from that one.
- Fed back through `Analysis/`, the pulls give what was saved (992 s against 990 s); without Fight Aware 1,147 s, most of
  the difference (129 s) in Inception Formation. 0.1.7.0's `FightState` finds the same phases and stops in all of them,
  and its corrections (below) change only the rows they are about: four quick cleanses forgiven (1.7 s), the GCD that
  never went off counted (2.4 s).

What 0.1.6.0's report got wrong in those logs, corrected in 0.1.7.0 (the user agreed to each):
- a cast lost because its target died with another enemy still up counted as the player's (2 late GCDs, 1.0 to 1.4 s
  each). The server cancels it only when its answer would have come (0.99 to 1.07 s into Malefic's 1.44 s, 13 casts,
  whenever the target died; so up to 0.83 s after a downtime the target's death starts), with the message of a cast the
  player cancels (538). The moment alone doesn't tell: moving just before the last 0.5 s of a cast is cancelled as late;
- the first Esuna counted when the GCD came ready just after the debuffs landed (4 pulls, 0.3 to 0.6 s);
- the other way round, a GCD that never went off counted as used: as Lightspeed runs out the server casts what the game
  shows as an instant (3 times in each evening's logs), and moving then cancels it (once in each). Every other GCD of the
  3,361 in both evenings has its answer, cancel or refusal.
What those logs couldn't tell is in 0.1.7.0's: the messages to refused presses, the targets, the player's MP. One pull
has 27 s with nothing used while Alexander Prime could be hurt (9:30 of the one 15:20 long): the group had stopped to
wait for its cooldowns (the user), which the report counts as lost.

To tell a loss the fight forces from one that is the player's, compare the same moment over many pulls: where one pull gets
through it with little lost, the fight didn't force it.

Seen in game (0.1.3.6, "ok, looks good", the user): the Lag and Player GCD Delay colours, and sorting by Info and Buffs.
Seen in game (0.1.3.5): the report's new header, its lines wrapping in a narrow window, its Summary and Filters boxes,
the flag toggles ("looking good and seems to be working fine", the user), and sorting by Time, the delays, Lag and
Total.

Seen in game (0.1.1.0, the user on Astrologian): the answers' `AnimationLock` is 0.1 s after a hardcast (Fall Malefic)
and 0.6 s for instant actions, an instant GCD included (Fall Malefic under Lightspeed, Lightspeed, Lucid Dreaming);
gaps cut by downtime and casts the downtime cancels.

Seen in game (0.1.10.0, the user's screenshots of both previews): the game's fonts load and draw every character the overlay
uses (the digits from JupiterNumeric then; "+", "." and "s" from Jupiter), the glow, the band, the icons.

Seen in game (0.1.10.1, the user's screenshots): the actions the same size in both modes, the band fading out at its sides, the
overlay through a whole dungeon (0.1.10.0).

Not yet seen in game (check with `/abc debug` or a report's Debug log in a testing build): all of 0.1.10.2's (the game's
letters read from its files, checked so far on files made in their format, through Dalamud's and Lumina's readers; the text
growing with the Size slider; the new sizes; the clock on the Simplified overlay; the Report button and its Save where Report
isn't ticked); from 0.1.10.0, the number popping in during a fight, and staying still when a cast is cancelled; 0.1.9's Duties table (a duty
with only the Report ticked, only the Overlay, neither; a tick changed during a fight); all of 0.1.8.0's (the savage
raids' phases, the tab's sections, enemies the player's own status keeps them from hurting, ones at 1 HP or that mustn't
die yet, Ordained Motion and the like for healers and casters; Flamethrower's buff, "CHANNEL BUFF ON" and "GONE" in the
testing builds' logs: when it comes and goes against the use, a move and a weave); from 0.1.6.0's Fight Aware,
Pyretic, whether enemies were found immune by their hits, and its tab and flags in the report; all of 0.1.7.0's (the six
other ultimates, the debuffs that punish acting as they end, enemies only others can hurt, the shrieks, whether the
Fragment of Fate is hostile at all; a cast's target from the server's message and what it says of a cancel; the debug
log's MP, targets and messages), the effects' numbers since patch 7.1 cancelling a cast (a knockback, 31, was logged 12
times in those pulls; no cast was cancelled by one); from 0.1.3.0,
fights against a training dummy (the enmity list read, the dummy's `NameId`, the end after 10 s without an action),
whether the duty flags hold across a duty's areas, a stun cancelling a cast, and the Stun icon in the corner; from
before: `IDutyState.DutyCompleted`, the chat link, and the report's timeline (0.1.2.0: the row drawn across the table,
its tooltips, the clickable rows), and from 0.1.2.0: the Buffs column,
and the refused and cancelled actions in the report; from 0.1.3.7: an open timeline closing when the filters hide its
row, and late only because of lag needing the player in time at every step (blue and the Wifi flag gone from rows like
the user's Death Rattle one, the tooltips saying where they could have acted sooner); from 0.1.3.8: the welcome window
(opening by itself once, its links) and the guides' ? title bar buttons; from 0.1.3.9: their spacing; from 0.1.4.0:
look-aways (whether an enemy's look-away effect reaches the effect hook, the cast's end against its effect, the scans
seeing an untargetable statue's casts, which action ids Kefka's statue uses in the ultimate, and look-at mechanics
other than Ave Maria), and the second after downtime; from 0.1.4.1: each duty's kind (the debug window's first line)
and the Duties tab's toggles; from 0.1.5.0: the server info bar entry's colours in the game's bar and in Umbra, clicks
through Umbra's widget, the tooltip, and its lag against the report's Lag column.
Seen in game (0.1.3.8, the user): the welcome and the guides, their text too tight to read.

Saved settings and reports store enums by number: new `Role`, `WeaveCategory` etc. values go at the end.
