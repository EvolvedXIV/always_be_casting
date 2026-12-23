using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using AlwaysBeCasting.Analysis;
using Dalamud.Game.DutyState;

namespace AlwaysBeCasting.Game;

/// <summary>
/// The fight in progress, or the last one: between pulls, and after the duty until the next one starts. For the overlay
/// and the report window.
/// </summary>
internal sealed class LiveView
{
    public static readonly LiveView Empty = new();

    public bool Fighting { get; init; }

    public bool InDuty { get; init; }

    /// <summary>When the duty ended (completed, or left), if it has; null again once another fight starts.</summary>
    public DateTime? DutyEndedUtc { get; init; }

    /// <summary>
    /// The last report made in this duty (or, outside one, since the last duty): the last finished fight that had a gap
    /// between GCDs.
    /// </summary>
    public string? ReportId { get; init; }

    public DateTime StartedUtc { get; init; }

    public string Duty { get; init; } = "";

    /// <summary>The kind of duty the fight is in (or a training dummy): the settings may leave the overlay or reports out there.</summary>
    public DutyKind Kind { get; init; }

    /// <summary>The fight's duty run (<see cref="FightReport.RunId"/>).</summary>
    public string? RunId { get; init; }

    /// <summary>The biggest enemy fought so far (<see cref="FightReport.Enemy"/>).</summary>
    public string Enemy { get; init; } = "";

    public string Job { get; init; } = "";

    public uint JobId { get; init; }

    public Role Role { get; init; }

    public int Level { get; init; }

    /// <summary>The GCD recast the player had most often (seconds).</summary>
    public double GcdRecast { get; init; }

    public int GcdCount { get; init; }

    /// <summary>Copies: safe to read from any thread.</summary>
    public IReadOnlyList<GapRecord> Gaps { get; init; } = [];

    /// <summary>The phases reached so far, in a fight the plugin knows (<see cref="FightReport.Phases"/>).</summary>
    public IReadOnlyList<ReachedPhase>? Phases { get; init; }

    public bool HasFight => StartedUtc != default;
}

/// <summary>
/// Runs on the framework thread: reads the game every update, feeds the current fight's <see cref="GcdTracker"/>
/// with what the hooks saw, starts and ends fights (every combat inside a duty, not PvP, where its kind is tracked),
/// and hands finished fights to <see cref="FightEnded"/>.
/// </summary>
internal sealed class FightRecorder : IDisposable
{
    /// <summary>Actions this long before a fight's start still count (a precast, the opener's first GCD).</summary>
    private const double PrePullSeconds = 5;

    /// <summary>
    /// A fight at a training dummy ends this long after the player's last action (the user's choice): the dummy keeps
    /// them in combat until it is reset, and a pause would otherwise be delay. The next action starts another fight.
    /// </summary>
    public const double DummyIdleSeconds = 10;

    /// <summary>The same caster's same action seen with a start this close is the same cast (seconds).</summary>
    private const double SameCast = 0.5;

    /// <summary>A look-away cast gone from a scan this long or more before its end was cancelled (seconds).</summary>
    private const double CastEndSlack = 0.3;

    /// <summary>
    /// How long after a look-away cast's end its effect may still come; if it hasn't by then, the cast's end is when it
    /// went off (seconds).
    /// </summary>
    private const double EffectWait = 1.0;

#if TESTING
    /// <summary>The logs note when no player hurt an enemy for this long or more (seconds).</summary>
    private const double NobodyAttacksSeconds = 4;

    /// <summary>A press within this long of the last one, of the same action and with the same message, isn't noted again.</summary>
    private const double SamePressSeconds = 1;
#endif

    private static readonly IReadOnlySet<uint> NoActions = new HashSet<uint>();

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly GameData data;

    /// <summary>
    /// The settings: whether fights in a kind of duty (or at a training dummy) are tracked, for a report, the overlay or both.
    /// </summary>
    private readonly Func<DutyKind, bool> tracks;

    /// <summary>The settings: whether such a fight gets a report, looked at as it ends.</summary>
    private readonly Func<DutyKind, bool> reports;

    /// <summary>The settings: whether the server info bar's lag is measured everywhere, not only in tracked fights.</summary>
    private readonly Func<bool> lagEverywhere;

    /// <summary>The settings: whether Fight Aware is on for the fight in a place (TerritoryType row).</summary>
    private readonly Func<uint, bool> fightAware;
    private readonly GameReader reader;
    private readonly ActionHooks hooks;
    private readonly CastWatch castWatch;
    private readonly Queue<(GameEvent Event, string? Text)> recent = new();

    private GcdTracker? tracker;
    private FightReport? fight;

    /// <summary>Where the fight in progress is, when the plugin knows it and the settings let it (Fight Aware).</summary>
    private FightState? fightState;
    private int publishedVersion = -1;
    private bool lastInDuty;
    private GameSnapshot previous;

    /// <summary>The last finished fight's report id, if it made one.</summary>
    private string? lastReportId;

    /// <summary>When the duty ended; set once per duty.</summary>
    private DateTime? dutyEndedUtc;

    /// <summary>The fight in progress is against a training dummy, outside a duty.</summary>
    private bool dummyFight;

    /// <summary>Where the fight in progress is.</summary>
    private DutyKind fightKind;

    /// <summary>A dummy fight ended for lack of action: no other starts until the player acts again.</summary>
    private bool dummyIdle;

    /// <summary>When the player last used an action (any).</summary>
    private double lastActionAt = double.NegativeInfinity;

    /// <summary>The max HP of the fight's <see cref="FightReport.Enemy"/>.</summary>
    private uint enemyMaxHp;

    private readonly DutyRuns runs = new();

    /// <summary>The fight's enemy casts seen, by caster and action: when the last one started.</summary>
    private readonly Dictionary<(uint Entity, uint Action), double> castsSeen = [];

    /// <summary>Look-away casts seen, until their effect comes or they end.</summary>
    private readonly List<EnemyCast> lookAwayCasts = [];

    private double lastScanSeen = double.NegativeInfinity;
    private double lastFightScan = double.NegativeInfinity;

    /// <summary>A combat that isn't tracked was noted in the debug log (once, until it ends).</summary>
    private bool untrackedNoted;

    /// <summary>The last view was published in a duty whose kind isn't tracked.</summary>
    private bool lastUntracked;

    private bool dutyEnded;
    private bool dutyEndsPending;
    private bool completionPending;
    private volatile bool dutyCompleted;

    public FightRecorder(
        GameData data, Func<DutyKind, bool> tracks, Func<DutyKind, bool> reports, Func<bool> lagEverywhere,
        Func<uint, bool> fightAware)
    {
        this.data = data;
        this.tracks = tracks;
        this.reports = reports;
        this.lagEverywhere = lagEverywhere;
        this.fightAware = fightAware;
        reader = new GameReader(data);
        castWatch = new CastWatch(data);
        hooks = new ActionHooks(clock, data.IsLookAway);
#if TESTING
        eventText = new EventText(data);
#endif
        Service.DutyState.DutyCompleted += OnDutyCompleted;
    }

    /// <summary>A fight with at least one gap between GCDs ended, where the settings want a report.</summary>
    public event Action<FightReport>? FightEnded;

    /// <summary>The latest view; replaced, never changed.</summary>
    public LiveView Live { get; private set; } = LiveView.Empty;

    /// <summary>What the game reported in the last update, and what the fight adds to it.</summary>
    public GameSnapshot Snapshot { get; private set; }

    /// <summary>The fight in progress and its phase, when the plugin knows it (Fight Aware).</summary>
    public FightState? Known => fightState;

    /// <summary>
    /// The player's lag for the server info bar: fed every action and frame, in a fight or not, counting those in a
    /// tracked fight, or everywhere when the settings say so.
    /// </summary>
    public LagMeter Lag { get; } = new();

    /// <summary>The lag meter counts the actions now: in a tracked fight, or everywhere.</summary>
    public bool MeasuringLag { get; private set; }

#if TESTING
    private readonly EventText eventText;
    private readonly HashSet<GapRecord> loggedGaps = [];
    private int loggedVersion = -1;
    private int loggedLagVersion;
    private readonly Dictionary<uint, EnemySeen> loggedEnemies = [];

    /// <summary>When a player's attack last hurt an enemy.</summary>
    private double lastHurtAt;

    /// <summary>The last message about a press, and when (<see cref="NotePressMessage"/>).</summary>
    private (double Time, uint Message, (byte Type, uint Id) Press)? lastPressMessage;
    private FightLog? fightLog;

    /// <summary>The last events, for the debug window.</summary>
    public DebugLog Log { get; } = new();

    /// <summary>
    /// The debug window's trace (session only): during a fight, a line per frame with the game's GCD recast, and every
    /// ActorControl message for the player, to check timings (the user wanted proof of Hyosho Ranryu's recast).
    /// </summary>
    public bool Trace
    {
        get => hooks.TraceServer;
        set => hooks.TraceServer = value;
    }

    /// <summary>The fight in progress's log, for its report's Debug log button (it keeps its lines after the fight).</summary>
    public FightLog? FightLog => fightLog;
#endif

    public void Dispose()
    {
        Service.DutyState.DutyCompleted -= OnDutyCompleted;
        hooks.Dispose();
    }

    public void Update()
    {
        var now = clock.Elapsed.TotalSeconds;
        var snapshot = reader.Read(now);
        hooks.LocalEntityId = snapshot.EntityId;
        hooks.Frame();
        runs.Frame(snapshot.InDuty && !snapshot.PvP, snapshot.BetweenAreas, snapshot.TerritoryId);
        if (!snapshot.InCombat || snapshot.InDuty) {
            dummyIdle = false;
        }

        if (tracker is null && Fighting(snapshot)) {
            if (tracks(KindOf(snapshot))) {
                StartFight(snapshot);
            }
            else if (!untrackedNoted) {
                untrackedNoted = true;
                Note(now, $"NOT TRACKED: {KindOf(snapshot)} has neither a report nor the overlay in the settings");
            }
        }

        snapshot = FollowFight(snapshot, now);
        Snapshot = snapshot;

        if (fight is not null && snapshot.MainEnemyMaxHp > enemyMaxHp && !string.IsNullOrEmpty(snapshot.MainEnemy)) {
            fight.Enemy = snapshot.MainEnemy;
            enemyMaxHp = snapshot.MainEnemyMaxHp;
        }

        var measuring = MeasuringLag = tracker is not null || lagEverywhere();

        // Events happened between the last update and this one: before this frame.
        while (hooks.Events.TryDequeue(out var e)) {
            if (e is HitEvent hit) {
                if (tracker is not null) {
                    reader.Immunity.Hit(hit.Time, hit.EnemyId, hit.Hurt, hit.Own);
                    NoteHit(hit, tracker.Origin);
                }

                continue;
            }

            switch (e) {
                case ActionUsedEvent:
                    lastActionAt = e.Time;
                    dummyIdle = false;
                    break;
                case CastConfirmedEvent cast:
                    castWatch.Started(cast, snapshot.EntityId);
                    break;
                case CastCancelledByServerEvent cancel:
                    e = castWatch.Cancelled(cancel);
                    break;
            }

            ApplyToLag(e, measuring);
            var text = Remember(e);
            if (tracker is not null) {
                Apply(tracker, e);
                FightNote(e.Time, text);
            }
        }

        if (snapshot.Downtime != previous.Downtime) {
            Note(now, $"DOWNTIME {snapshot.Downtime}{StopText(snapshot, now)}");
        }

        if (snapshot.Channelling != previous.Channelling) {
            Note(now, snapshot.Channelling ? "CHANNEL BUFF ON (the GCD counts as a cast while it lasts)" : "CHANNEL BUFF GONE");
        }

        TraceFrame(snapshot, tracker?.Origin, now);

        var castCancelled = CastCancelled(previous, snapshot);
        if (castCancelled) {
            Lag.CastCancelled(now);
        }

        Lag.Frame(now, snapshot.AnimationLock, measuring);
        NoteLag(now);

        if (tracker is not null) {
            // A stun (sleep...) starting: a cast it cancels wasn't the player's doing.
            if (snapshot.Downtime == Downtime.CantAct && previous.Downtime != Downtime.CantAct) {
                tracker.Forced(now, CancelCause.Stun);
            }

            if (castCancelled) {
                Note(now, "CAST STOPPED (the cast or the GCD recast stopped early)");
                tracker.CastCancelled(now);
            }
            else if (previous.GcdActive && !snapshot.GcdActive) {
                Note(now, $"GCD RECAST ENDED ({previous.GcdTotal:0.000}s)");
            }

            // The server may restart the game's recast after the use (Hyosho Ranryu's, when it answers).
            if (snapshot.GcdActive && tracker.GcdRecast(now, snapshot.GcdElapsed, snapshot.GcdTotal) is > 0 and var later) {
                Note(now, $"GCD RECAST STARTED AGAIN ({snapshot.GcdElapsed:0.000}/{snapshot.GcdTotal:0.000}s): the GCD is ready {later * 1000:0} ms later (waiting for it, not delay)");
            }

            WatchEnemyCasts(tracker, snapshot, now);
            tracker.Frame(now, snapshot.AnimationLock, snapshot.Downtime != Downtime.None, snapshot.Dead,
                DowntimeSince(previous, snapshot), snapshot.Channelling);
            NoteGaps(tracker, now);
        }

        if (tracker is not null && dummyFight && now - lastActionAt > DummyIdleSeconds) {
            Note(now, $"NO ACTION FOR {DummyIdleSeconds:0} S: the dummy fight ends at the last action");
            dummyIdle = true;
            EndFight(now, lastActionAt);
        }
        else if (tracker is not null && !Fighting(snapshot)) {
            EndFight(now);
        }

        if (!Fighting(snapshot)) {
            untrackedNoted = false;
        }

        TrackDutyEnd(snapshot);
        Publish(snapshot);
        previous = snapshot;
    }

    /// <summary>
    /// A fight is every combat in a duty (not PvP), and outside duties a combat with a training dummy, which goes on
    /// while the player is in combat (whatever they target), until they stop acting (<see cref="DummyIdleSeconds"/>).
    /// </summary>
    /// <remarks>
    /// Only where the settings track it (<see cref="tracks"/>): checked when a fight would start, so turning a kind off
    /// lets the fight in progress go on, and turning one on during a combat starts tracking it then. Whether the overlay
    /// shows it is looked at every frame, and whether it gets a report as it ends (<see cref="reports"/>).
    /// </remarks>
    private bool Fighting(GameSnapshot snapshot) =>
        snapshot.InCombat && !snapshot.PvP
        && (snapshot.InDuty || (!dummyIdle && (snapshot.DummyFight || (tracker is not null && dummyFight))));

    /// <summary>Where a fight would be: the duty's kind, or outside duties a training dummy (the only fights there).</summary>
    private static DutyKind KindOf(GameSnapshot snapshot) => snapshot.InDuty ? snapshot.DutyKind : DutyKind.TrainingDummy;

    /// <summary>
    /// When downtime that starts on this frame began: the scans that find no target or a stun run 10 times a second,
    /// so it began after the last scan that saw the player able to act. Other downtime is seen on its frame.
    /// </summary>
    private static double? DowntimeSince(GameSnapshot before, GameSnapshot now) =>
        before.Downtime == Downtime.None && (now.Downtime is Downtime.NoTarget or Downtime.CantAct || now.Punished || now.MustMove)
            ? Math.Max(now.UptimeScanAt, before.Time - 0.2)
            : null;

    /// <summary>Dalamud's duty state: the duty was completed. Only noted here; handled on the next update.</summary>
    private void OnDutyCompleted(IDutyStateEventArgs args) => dutyCompleted = true;

    /// <summary>
    /// The duty ends when it is completed (after the fight that completed it), or when the player leaves it, whichever
    /// comes first. A new duty starts over, and so does a fight after the end.
    /// </summary>
    private void TrackDutyEnd(GameSnapshot snapshot)
    {
        var inDuty = snapshot.InDuty && !snapshot.PvP;
        if (dutyCompleted) {
            dutyCompleted = false;
            completionPending = inDuty;
        }

        if (inDuty && !lastInDuty) {
            // A new duty: nothing has ended, and the last duty's fight is no longer shown.
            dutyEnded = false;
            dutyEndedUtc = null;
            lastReportId = null;
            dutyEndsPending = true;
        }

        if (dutyEnded || tracker is not null) {
            return;
        }

        var left = !inDuty && lastInDuty;
        if (completionPending || left) {
            Note(snapshot.Time, completionPending ? "DUTY COMPLETED" : "LEFT THE DUTY");
            completionPending = false;
            dutyEnded = true;
            dutyEndedUtc = DateTime.UtcNow;
            dutyEndsPending = true;
        }
    }

    private void StartFight(GameSnapshot snapshot)
    {
        var (job, role) = GameData.Job(snapshot.ClassJobId);
        dummyFight = !snapshot.InDuty;
        fightKind = KindOf(snapshot);
        var started = DateTime.UtcNow;
        fight = new FightReport
        {
            StartedUtc = started,
            RunId = runs.FightStarted(started, dummyFight, snapshot.TerritoryId),
            Duty = dummyFight ? GameData.DummyFightName(snapshot.TerritoryId) : GameData.DutyName(snapshot.TerritoryId),
            TerritoryId = snapshot.TerritoryId,
            JobId = snapshot.ClassJobId,
            Job = job,
            Role = role,
            Level = snapshot.Level,
        };
        tracker = new GcdTracker(snapshot.Time);
        fightState = Fights.In(snapshot.TerritoryId) is { } known && fightAware(known.TerritoryId)
            ? new FightState(known, snapshot.Time, Categories.Casts(role))
            : null;
        reader.Fight = fightState;
        reader.Immunity.Clear();
        hooks.WatchedActions = fightState?.Fight.WatchedActions ?? NoActions;
        castsSeen.Clear();
        lookAwayCasts.Clear();
        dutyEnded = false;
        dutyEndedUtc = null;
        enemyMaxHp = 0;
        lastActionAt = Math.Max(lastActionAt, snapshot.Time);

#if TESTING
        fightLog = new FightLog(snapshot.Time);
        loggedGaps.Clear();
        loggedVersion = -1;
        lastHurtAt = snapshot.Time;
#endif

        // The opener's first actions may come just before combat starts.
        foreach (var (e, text) in recent.Where(r => r.Event.Time >= snapshot.Time - PrePullSeconds)) {
            Apply(tracker, e);
            FightNote(e.Time, text);
        }

        Note(snapshot.Time, $"FIGHT STARTED: {fight.Duty}, {fight.Job} ({role}) level {fight.Level}" +
            (dummyFight ? ", a training dummy outside a duty" : ""));

        if (fightState?.Phase is { } first) {
            StartPhase(new PhaseStart(snapshot.Time, first, WithPull: true));
        }
    }

    /// <summary>
    /// A fight the plugin knows: its phases and mechanics, from what the scans saw its enemies do. Returns the snapshot with
    /// what the fight adds to it: a mechanic during which the player must not act.
    /// </summary>
    private GameSnapshot FollowFight(GameSnapshot snapshot, double now)
    {
        if (snapshot.ScanAt != lastFightScan) {
            lastFightScan = snapshot.ScanAt;
            NoteEnemies(snapshot);
            foreach (var status in (snapshot.DebuffsLanded ?? []).Where(s => fightState?.MustCleanse(s) == true)) {
                tracker?.DebuffLanded(snapshot.ScanAt, status);
            }

            if (fightState is not null && snapshot is { EnemyCasts: { } casts, Enemies: { } enemies }) {
                StartPhase(fightState.Scanned(
                    snapshot.ScanAt,
                    [.. casts.Select(c => new SeenCast(c.EntityId, c.ActionId, c.Start, c.Start + c.Length))],
                    [.. enemies.Select(e => new SeenEnemy(e.BaseId, e.NameId))]));
            }
        }

        return fightState?.MustStop(now) is null ? snapshot : snapshot with { MustStop = true };
    }

    /// <summary>
    /// A phase starts: the gaps from then on are in it. The one the pull started in holds the actions from before it too, and
    /// is the report's first (from a checkpoint, the earlier ones never were).
    /// </summary>
    private void StartPhase(PhaseStart? phase)
    {
        if (phase is not { } started || tracker is null || fight is null) {
            return;
        }

        var (time, reached, withPull) = started;
        tracker.PhaseStarted(withPull ? tracker.Origin - 2 * PrePullSeconds : time, reached.Number);
        if (withPull) {
            fight.Phases = [];
        }

        (fight.Phases ??= []).Add(new ReachedPhase
        {
            Number = reached.Number, Name = reached.Name, Time = Math.Round(Math.Max(0, time - tracker.Origin), 3),
        });
        Note(time, $"PHASE {reached.Number}: {reached.Name}{(withPull ? " (the pull starts in it)" : "")}");
    }

    /// <param name="endedAt">When the fight ended, if before now (a dummy fight: the last action).</param>
    private void EndFight(double now, double? endedAt = null)
    {
        var report = fight!;
        var done = tracker!;
        tracker = null;
        fight = null;
        fightState = null;
        reader.Fight = null;
        hooks.WatchedActions = NoActions;

        report.Duration = Math.Max(0, (endedAt ?? now) - done.Origin);
        report.GcdCount = done.GcdCount;
        report.GcdRecast = done.TypicalRecast;
        report.Downtime = done.Downtime;
        report.Gaps = [.. done.Gaps];
        report.Id = FightReport.NewId(report.StartedUtc);

        Note(now, $"FIGHT ENDED: {report.Gaps.Count} gaps, {report.GcdCount} GCDs");
#if TESTING
        report.DebugLog = fightLog?.Lines;
        fightLog = null;
#endif
        // The overlay's Report button opens the last fight that made a report: with none wanted here, there is none to open.
        if (!reports(fightKind)) {
            lastReportId = null;
        }
        else if (report.Gaps.Count > 0) {
            lastReportId = report.Id;
            FightEnded?.Invoke(report);
        }
    }

    /// <summary>The events the lag meter follows: every action the player uses, in a fight or not.</summary>
    private void ApplyToLag(GameEvent e, bool measuring)
    {
        switch (e) {
            case ActionUsedEvent used when used.Kind is GameData.KindAction or GameData.KindItem or GameData.KindGeneral:
                Lag.ActionUsed(used.Time, used.Id, used.Sequence, used.CastTime, measuring);
                break;
            case CastConfirmedEvent confirmed:
                Lag.CastConfirmed(confirmed.Time, confirmed.ActionId, confirmed.SpellId, confirmed.CastTime);
                break;
            case AnswerEvent answer:
                Lag.Answered(answer.Time, answer.Sequence, answer.AnimationLock, answer.ActionId);
                break;
            case RejectedEvent rejected:
                Lag.Rejected(rejected.Time, rejected.Sequence, rejected.ActionId);
                break;
            case CastCancelledByServerEvent cancelled:
                Lag.ServerCancelledCast(cancelled.Time, cancelled.ActionId);
                break;
        }
    }

    private void Apply(GcdTracker target, GameEvent e)
    {
        switch (e) {
            case ActionUsedEvent used when used.Kind is GameData.KindAction or GameData.KindItem or GameData.KindGeneral:
                var info = data.Action(used.Kind, used.Id);
                if (info.LimitBreak) {
                    reader.LimitBreakUsed(used.Time);
                }

                var record = target.ActionUsed(
                    used.Time, used.Kind, used.Id, info.Gcd, used.Sequence, info.Gcd ? used.GcdTotal : 0, used.CastTime,
                    used.PressedAt, used.Press);
                record.LimitBreak = info.LimitBreak;
                if (info.Gcd && used.Buffs.Length > 0) {
                    record.Buffs = TimingBuffs.Of(info.BaseCast, used.CastTime, used.Buffs);
                }

                break;

            case AnswerEvent answer:
                target.Answered(answer.Time, answer.Sequence, answer.AnimationLock, answer.ActionId);
                break;

            case CastConfirmedEvent confirmed:
                if (target.CastConfirmed(confirmed.Time, confirmed.ActionId, confirmed.SpellId, confirmed.CastTime) is { Buffs: { } statuses } cast) {
                    // Not an instant after all: the buff that would have made it one had run out.
                    cast.Buffs = TimingBuffs.Of(data.Action(cast.Kind, cast.Id).BaseCast, cast.CastTime, statuses);
                }

                break;

            case RejectedEvent rejected:
                target.Rejected(rejected.Time, rejected.Sequence, rejected.ActionId);
                break;

            case CastCancelledByServerEvent cancelled:
                target.ServerCancelledCast(cancelled.Time, cancelled.ActionId, cancelled.Cause);
                break;

            case LogMessageEvent message when message.Counted:
                target.RangeRefused(message.Time, message.MessageId);
                break;

            case ForcedEvent forced:
                target.Forced(forced.Time, forced.Cause);
                break;

            case EnemyActionEvent action:
                StartPhase(fightState?.WentOff(action.Time, action.ActionId));
                break;

            case LookAwayEvent look:
                target.LookAway(look.Time, look.ActionId, data.EnemyActionName(look.ActionId));
                lookAwayCasts.RemoveAll(c => c.ActionId == look.ActionId && look.Time >= c.Start + c.Length - EffectWait);
                break;
        }
    }

    /// <summary>
    /// The enemies' casts the scans saw (every enemy, targetable or not). A look-away cast goes off when its effect comes
    /// (<see cref="LookAwayEvent"/>), or else at its cast's end, unless it stopped before. Testing builds note each cast.
    /// </summary>
    private void WatchEnemyCasts(GcdTracker current, GameSnapshot snapshot, double now)
    {
        if (snapshot.ScanAt != lastScanSeen && snapshot.EnemyCasts is { } casts) {
            lastScanSeen = snapshot.ScanAt;
            foreach (var cast in casts) {
                var key = (cast.EntityId, cast.ActionId);
                if (castsSeen.TryGetValue(key, out var start) && Math.Abs(start - cast.Start) < SameCast) {
                    continue;
                }

                castsSeen[key] = cast.Start;
                var lookAway = data.IsLookAway(cast.ActionId);
                if (lookAway) {
                    lookAwayCasts.Add(cast);
                }

                NoteCast(cast, lookAway, now);
            }

            // Gone from the scan well before its end: the cast stopped.
            foreach (var stopped in lookAwayCasts.Where(c => snapshot.ScanAt < c.Start + c.Length - CastEndSlack
                && !casts.Any(s => s.EntityId == c.EntityId && s.ActionId == c.ActionId)).ToList()) {
                lookAwayCasts.Remove(stopped);
                Note(now, $"LOOK AWAY CAST STOPPED: {data.Action(GameData.KindAction, stopped.ActionId).Name} ({stopped.Caster})");
            }
        }

        // No effect seen: it went off at the cast's end.
        foreach (var ended in lookAwayCasts.Where(c => now >= c.Start + c.Length + EffectWait).ToList()) {
            lookAwayCasts.Remove(ended);
            current.LookAway(ended.Start + ended.Length, ended.ActionId, data.EnemyActionName(ended.ActionId));
            Note(now, $"LOOK AWAY at its cast's end ({Windows.Widgets.Seconds(now - ended.Start - ended.Length)} ago; no effect seen): " +
                $"{data.Action(GameData.KindAction, ended.ActionId).Name} ({ended.Caster})");
        }
    }

    /// <summary>
    /// Keeps the last few seconds of events, for a fight that starts just after them. In testing builds, returns the
    /// event's text for the logs.
    /// </summary>
    private string? Remember(GameEvent e)
    {
        string? text = null;
#if TESTING
        text = eventText.Describe(e);
        if (text is not null) {
            Log.Add(e.Time, text);
        }
#endif
        recent.Enqueue((e, text));
        while (recent.Count > 0 && recent.Peek().Event.Time < e.Time - PrePullSeconds) {
            recent.Dequeue();
        }

        return text;
    }

    /// <summary>A line in the debug window's log and the fight's (testing builds only).</summary>
    [Conditional("TESTING")]
    private void Note(double time, string text)
    {
#if TESTING
        Log.Add(time, text);
        fightLog?.Add(time, text);
#endif
    }

    /// <summary>An enemy's cast in the logs (testing builds only).</summary>
    [Conditional("TESTING")]
    private void NoteCast(EnemyCast cast, bool lookAway, double time)
    {
#if TESTING
        var name = data.Action(GameData.KindAction, cast.ActionId).Name;
        Note(time, string.Create(CultureInfo.InvariantCulture,
            $"ENEMY CAST {name} (id {cast.ActionId}, cast effect {GameData.CastEffect(cast.ActionId)}), {cast.Length:0.00}s, " +
            $"started {Windows.Widgets.Milliseconds(time - cast.Start)} ago | {cast.Caster} ({cast.EntityId:X}" +
            $"{(cast.Targetable ? "" : ", untargetable")}){(lookAway ? " | LOOK AWAY" : "")}"));
#endif
    }

    /// <summary>
    /// The debug window's trace: the game's GCD recast this frame, when it started by it (the frame's time less its
    /// elapsed time, on the fight's clock, or the plugin's outside a fight), and the animation lock (testing builds only).
    /// </summary>
    [Conditional("TESTING")]
    private void TraceFrame(GameSnapshot snapshot, double? origin, double time)
    {
#if TESTING
        if (!Trace || !(snapshot.GcdActive || previous.GcdActive)) {
            return;
        }

        var recast = snapshot.GcdActive
            ? string.Create(CultureInfo.InvariantCulture,
                $"{snapshot.GcdElapsed:0.000}/{snapshot.GcdTotal:0.000} ({data.Action(GameData.KindAction, snapshot.GcdActionId).Name}), started {(origin is { } o ? Windows.Widgets.ClockMs(time - snapshot.GcdElapsed - o) : (time - snapshot.GcdElapsed).ToString("0.000", CultureInfo.InvariantCulture))}")
            : "ended";
        Note(time, string.Create(CultureInfo.InvariantCulture, $"FRAME GCD recast {recast} | lock {snapshot.AnimationLock:0.000}"));
#endif
    }

    /// <summary>
    /// The enemies there to fight as they come, go and change, and the debuffs that land on the party, in a tracked fight
    /// (testing builds only): what a fight's data is made from.
    /// </summary>
    [Conditional("TESTING")]
    private void NoteEnemies(GameSnapshot snapshot)
    {
#if TESTING
        if (tracker is null) {
            loggedEnemies.Clear();
            return;
        }

        var enemies = snapshot.Enemies ?? [];
        foreach (var enemy in enemies) {
            if (loggedEnemies.TryGetValue(enemy.EntityId, out var known) && known.State == enemy.State) {
                continue;
            }

            var name = Service.ObjectTable.SearchByEntityId(enemy.EntityId)?.Name.TextValue ?? "";
            var what = enemy.State switch
            {
                EnemyState.Immune => "immune: doesn't count",
                EnemyState.Pointless => "no point in attacking it in this fight: doesn't count",
                EnemyState.NotYours => "only others can hurt it: doesn't count",
                EnemyState.MustLive => "must not die yet: doesn't count",
                _ => "counts",
            };
            Note(snapshot.ScanAt, string.Create(CultureInfo.InvariantCulture,
                $"ENEMY {(known == default ? "THERE" : "NOW")} {name} ({enemy.EntityId:X}, base {enemy.BaseId}, name {enemy.NameId}), {enemy.HpShare * 100:0.0}% HP | {what}"));
            loggedEnemies[enemy.EntityId] = enemy;
        }

        foreach (var gone in loggedEnemies.Values.Where(k => !enemies.Any(e => e.EntityId == k.EntityId)).ToList()) {
            loggedEnemies.Remove(gone.EntityId);
            Note(snapshot.ScanAt, $"ENEMY GONE ({gone.EntityId:X}, base {gone.BaseId}, name {gone.NameId})");
        }

        foreach (var debuff in (snapshot.DebuffsLanded ?? []).GroupBy(s => s)) {
            Note(snapshot.ScanAt, $"DEBUFF {data.Status(debuff.Key).Name} (id {debuff.Key}) landed on {debuff.Count()} of the party");
        }
#endif
    }

    /// <summary>
    /// A stretch in which no player hurt an enemy, once one does again (testing builds only): where the whole party stops
    /// attacking, the fight may have a reason the plugin doesn't know.
    /// </summary>
    [Conditional("TESTING")]
    private void NoteHit(HitEvent hit, double origin)
    {
#if TESTING
        if (!hit.Hurt) {
            return;
        }

        if (hit.Time - lastHurtAt >= NobodyAttacksSeconds) {
            Note(hit.Time, $"NO ENEMY HURT FOR {Windows.Widgets.Seconds(hit.Time - lastHurtAt)} (since {Windows.Widgets.ClockMs(lastHurtAt - origin)})");
        }

        lastHurtAt = Math.Max(lastHurtAt, hit.Time);
#endif
    }

    /// <summary>What the player must not act for, after "DOWNTIME MustStop" in the logs.</summary>
    private string StopText(GameSnapshot snapshot, double now) =>
        snapshot.Downtime != Downtime.MustStop ? ""
        : snapshot.MustStop ? $" ({fightState?.MustStop(now)?.Name})"
        : snapshot.StopDebuff != 0 ? $" ({data.Status(snapshot.StopDebuff).Name} is about to run out)"
        : snapshot.MustMove ? " (must keep moving)"
        : " (every action hurts)";

    /// <summary>A line each time the lag meter's window ends: what the server info bar shows (testing builds only).</summary>
    [Conditional("TESTING")]
    private void NoteLag(double time)
    {
#if TESTING
        if (Lag.Version == loggedLagVersion) {
            return;
        }

        loggedLagVersion = Lag.Version;
        var shown = Lag.Lag is { } lag ? string.Create(CultureInfo.InvariantCulture, $"{lag * 1000:0} ms") : "-- ms";
        Note(time, Lag.Current
            ? $"LAG {shown}: the average of {Lag.WindowCount} actions over {LagMeter.WindowSeconds:0} s"
            : $"LAG {shown} (grey): no action measured in {LagMeter.WindowSeconds:0} s{(MeasuringLag ? "" : " (not measuring here)")}");
#endif
    }

    /// <summary>An event's line in the fight's log (testing builds only).</summary>
    [Conditional("TESTING")]
    private void FightNote(double time, string? text)
    {
#if TESTING
        if (text is not null) {
            fightLog?.Add(time, text);
        }
#endif
    }

    /// <summary>The gaps the tracker closed or withdrew since the last frame, in the fight's log (testing builds only).</summary>
    [Conditional("TESTING")]
    private void NoteGaps(GcdTracker current, double time)
    {
#if TESTING
        if (fightLog is null || current.Version == loggedVersion) {
            return;
        }

        loggedVersion = current.Version;
        var now = current.Gaps.ToHashSet();
        foreach (var gone in loggedGaps.Where(g => !now.Contains(g)).ToList()) {
            loggedGaps.Remove(gone);
            fightLog.Add(time, $"GAP WITHDRAWN (the one from {Windows.Widgets.ClockMs(gone.Time)})");
        }

        foreach (var gap in current.Gaps) {
            if (loggedGaps.Add(gap)) {
                fightLog.Add(time, GapText(gap));
            }
        }
#endif
    }

#if TESTING
    private string GapText(GapRecord gap)
    {
        var names = string.Join(", ", gap.Actions.Select(a => data.Action(a.Kind, a.Id).Name + (a.Cancelled ? " (cancelled)" : "")));
        return $"GAP from {Windows.Widgets.ClockMs(gap.Time)}: {Windows.Widgets.Seconds(gap.Between)} between, " +
            $"GCD ready after {Windows.Widgets.Seconds(gap.Expected)}" +
            (gap.RecastLag > 0 ? $" ({Windows.Widgets.Milliseconds(gap.RecastLag)} of it after the server restarted the GCD timer at " +
                $"{Windows.Widgets.Milliseconds(gap.RecastRestart ?? gap.RecastLag)})" : "") +
            $", delay {Windows.Widgets.Milliseconds(gap.Delay)}, lag {Windows.Widgets.Milliseconds(gap.Lag)}, clipping {Windows.Widgets.Milliseconds(gap.Clipping)}, " +
            $"{Categories.Name(gap.Category)}{(gap.BeforeDowntime ? ", before downtime" : "")}{(gap.AfterDowntime ? ", after downtime" : "")} | {names}";
    }
#endif

    /// <summary>
    /// A cast stopped before its end, or the GCD recast stopped before its end (the game gives the GCD back when a
    /// cast is cancelled). The tracker ignores this unless the last GCD was a cast still in progress.
    /// </summary>
    private static bool CastCancelled(GameSnapshot before, GameSnapshot now)
    {
        const float Margin = 0.25f;
        var castStopped = before.Casting && !now.Casting && before.CastTotal > 0 && before.CastElapsed < before.CastTotal - Margin;
        var recastStopped = before.GcdActive && !now.GcdActive && before.GcdTotal > 0 && before.GcdElapsed < before.GcdTotal - Margin;
        return castStopped || recastStopped;
    }

    /// <summary>
    /// The log message hook (Dalamud's <c>IChatGui.LogMessage</c>): only the id is read. A range message is flagged when
    /// it is about a press the game refused, or a cast cancelled for range (<see cref="RangeMessages.Counts"/>). Any other
    /// about a press (not enough MP, not ready yet...) only goes to the testing builds' logs.
    /// </summary>
    public void OnLogMessage(uint messageId)
    {
        var press = hooks.PressBehindMessage();
        if (!RangeMessages.All.Contains(messageId)) {
            NotePressMessage(messageId, press);
            return;
        }

        var counted = RangeMessages.Counts(messageId, hooks.HasPressHook, press is not null);
        hooks.Events.Enqueue(new LogMessageEvent(
            clock.Elapsed.TotalSeconds, messageId, counted, press?.Type ?? 0, press?.Id ?? 0));
    }

    /// <summary>
    /// What the game said to a press, as it says why it refused one (testing builds only): what kept the player from acting.
    /// Pressing the same action again at once and getting the same message is left out.
    /// </summary>
    [Conditional("TESTING")]
    private void NotePressMessage(uint messageId, (byte Type, uint Id)? press)
    {
#if TESTING
        if (press is not { } pressed) {
            return;
        }

        var now = clock.Elapsed.TotalSeconds;
        var again = lastPressMessage is { } last && last.Message == messageId && last.Press == pressed
            && now - last.Time < SamePressSeconds;
        lastPressMessage = (now, messageId, pressed);
        if (!again) {
            hooks.Events.Enqueue(new LogMessageEvent(now, messageId, Counted: false, pressed.Type, pressed.Id));
        }
#endif
    }

    private void Publish(GameSnapshot snapshot)
    {
        var version = tracker?.Version ?? -1;
        var inDuty = snapshot.InDuty && !snapshot.PvP;

        // In a duty whose kind isn't tracked (turned off, maybe during it), nothing is shown between fights.
        var untracked = inDuty && tracker is null && !tracks(snapshot.DutyKind);
        var fightChanged = Live.Fighting != (tracker is not null);
        if (!fightChanged && version == publishedVersion && inDuty == lastInDuty && !dutyEndsPending
            && untracked == lastUntracked) {
            return;
        }

        var enteredDuty = inDuty && !lastInDuty;
        publishedVersion = version;
        lastInDuty = inDuty;
        lastUntracked = untracked;
        dutyEndsPending = false;

        if (tracker is not null && fight is not null) {
            Live = new LiveView
            {
                Fighting = true,
                InDuty = inDuty,
                StartedUtc = fight.StartedUtc,
                Duty = fight.Duty,
                Kind = fightKind,
                RunId = fight.RunId,
                Enemy = fight.Enemy,
                Job = fight.Job,
                JobId = fight.JobId,
                Role = fight.Role,
                Level = fight.Level,
                GcdRecast = tracker.TypicalRecast,
                GcdCount = tracker.GcdCount,
                Gaps = tracker.Gaps.Select(g => g.Clone()).ToList(),
                Phases = fight.Phases?.ToList(),
            };
        }
        else if (enteredDuty || !Live.HasFight || untracked) {
            // A new duty starts with nothing to show.
            Live = inDuty ? new LiveView { InDuty = true } : LiveView.Empty;
        }
        else {
            // Between pulls, and after the duty (for the overlay's summary): the last fight's numbers.
            Live = new LiveView
            {
                InDuty = inDuty,
                DutyEndedUtc = dutyEndedUtc,
                ReportId = lastReportId,
                StartedUtc = Live.StartedUtc,
                Duty = Live.Duty,
                Kind = Live.Kind,
                RunId = Live.RunId,
                Enemy = Live.Enemy,
                Job = Live.Job,
                JobId = Live.JobId,
                Role = Live.Role,
                Level = Live.Level,
                GcdRecast = Live.GcdRecast,
                GcdCount = Live.GcdCount,
                Gaps = Live.Gaps,
                Phases = Live.Phases,
            };
        }
    }
}
