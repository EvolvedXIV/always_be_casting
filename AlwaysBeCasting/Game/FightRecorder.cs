using System;
using System.Collections.Generic;
using System.Diagnostics;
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

    /// <summary>The last finished fight's report, when it made one (it had a gap between GCDs).</summary>
    public string? ReportId { get; init; }

    public DateTime StartedUtc { get; init; }

    public string Duty { get; init; } = "";

    public string Job { get; init; } = "";

    public uint JobId { get; init; }

    public Role Role { get; init; }

    public int Level { get; init; }

    /// <summary>The GCD recast the player had most often (seconds).</summary>
    public double GcdRecast { get; init; }

    public int GcdCount { get; init; }

    /// <summary>Copies: safe to read from any thread.</summary>
    public IReadOnlyList<GapRecord> Gaps { get; init; } = [];

    public bool HasFight => StartedUtc != default;
}

/// <summary>
/// Runs on the framework thread: reads the game every update, feeds the current fight's <see cref="GcdTracker"/>
/// with what the hooks saw, starts and ends fights (every combat inside a duty, not PvP), and hands finished fights
/// to <see cref="FightEnded"/>.
/// </summary>
internal sealed class FightRecorder : IDisposable
{
    /// <summary>Actions this long before a fight's start still count (a precast, the opener's first GCD).</summary>
    private const double PrePullSeconds = 5;

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly GameData data;
    private readonly GameReader reader;
    private readonly ActionHooks hooks;
    private readonly Queue<GameEvent> recent = new();

    private GcdTracker? tracker;
    private FightReport? fight;
    private int publishedVersion = -1;
    private bool lastInDuty;
    private GameSnapshot previous;

    /// <summary>The last finished fight's report id, if it made one.</summary>
    private string? lastReportId;

    /// <summary>When the duty ended; set once per duty.</summary>
    private DateTime? dutyEndedUtc;

    private bool dutyEnded;
    private bool dutyEndsPending;
    private bool completionPending;
    private volatile bool dutyCompleted;

    public FightRecorder(GameData data)
    {
        this.data = data;
        reader = new GameReader(data);
        hooks = new ActionHooks(clock);
        Service.DutyState.DutyCompleted += OnDutyCompleted;
    }

    /// <summary>A fight with at least one gap between GCDs ended.</summary>
    public event Action<FightReport>? FightEnded;

    /// <summary>The latest view; replaced, never changed.</summary>
    public LiveView Live { get; private set; } = LiveView.Empty;

    public GameSnapshot Snapshot => reader.Current;

#if TESTING
    /// <summary>The last events, for the debug window.</summary>
    public DebugLog Log { get; } = new();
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

        if (tracker is null && snapshot.InFight) {
            StartFight(snapshot);
        }

        // Events happened between the last update and this one: before this frame.
        while (hooks.Events.TryDequeue(out var e)) {
            Remember(e);
            if (tracker is not null) {
                Apply(tracker, e);
            }
        }

        if (tracker is not null) {
            if (CastCancelled(previous, snapshot)) {
#if TESTING
                Log.Add(now, "cast cancelled (cast or GCD recast stopped early)");
#endif
                tracker.CastCancelled(now);
            }

            tracker.Frame(now, snapshot.AnimationLock, snapshot.Downtime != Downtime.None, snapshot.Dead, DowntimeSince(previous, snapshot));
        }

#if TESTING
        if (snapshot.Downtime != previous.Downtime) {
            Log.Add(now, $"downtime: {snapshot.Downtime}");
        }
#endif

        if (tracker is not null && !snapshot.InFight) {
            EndFight(now);
        }

        TrackDutyEnd(snapshot);
        Publish(snapshot);
        previous = snapshot;
    }

    /// <summary>
    /// When downtime that starts on this frame began: the scans that find no target or a stun run 10 times a second,
    /// so it began after the last scan that saw the player able to act. Other downtime is seen on its frame.
    /// </summary>
    private static double? DowntimeSince(GameSnapshot before, GameSnapshot now) =>
        before.Downtime == Downtime.None && now.Downtime is Downtime.NoTarget or Downtime.CantAct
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
#if TESTING
            Log.Add(snapshot.Time, completionPending ? "duty completed" : "left the duty");
#endif
            completionPending = false;
            dutyEnded = true;
            dutyEndedUtc = DateTime.UtcNow;
            dutyEndsPending = true;
        }
    }

    private void StartFight(GameSnapshot snapshot)
    {
        var (job, role) = GameData.Job(snapshot.ClassJobId);
        fight = new FightReport
        {
            StartedUtc = DateTime.UtcNow,
            Duty = GameData.DutyName(snapshot.TerritoryId),
            TerritoryId = snapshot.TerritoryId,
            JobId = snapshot.ClassJobId,
            Job = job,
            Role = role,
            Level = snapshot.Level,
        };
        tracker = new GcdTracker(snapshot.Time);
        dutyEnded = false;
        dutyEndedUtc = null;

        // The opener's first actions may come just before combat starts.
        foreach (var e in recent.Where(e => e.Time >= snapshot.Time - PrePullSeconds)) {
            Apply(tracker, e);
        }

#if TESTING
        Log.Add(snapshot.Time, $"fight started: {fight.Duty} {fight.Job} ({role})");
#endif
    }

    private void EndFight(double now)
    {
        var report = fight!;
        var done = tracker!;
        tracker = null;
        fight = null;

        report.Duration = now - done.Origin;
        report.GcdCount = done.GcdCount;
        report.GcdRecast = done.TypicalRecast;
        report.Downtime = done.Downtime;
        report.Gaps = [.. done.Gaps];
        report.Id = FightReport.NewId(report.StartedUtc);

#if TESTING
        Log.Add(now, $"fight ended: {report.Gaps.Count} gaps, {report.GcdCount} GCDs");
#endif
        lastReportId = report.Gaps.Count > 0 ? report.Id : null;
        if (report.Gaps.Count > 0) {
            FightEnded?.Invoke(report);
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
                target.CastConfirmed(confirmed.Time, confirmed.ActionId, confirmed.SpellId);
                break;

            case RejectedEvent rejected:
                target.Rejected(rejected.Time, rejected.Sequence, rejected.ActionId);
                break;

            case CastCancelledByServerEvent cancelled:
                target.ServerCancelledCast(cancelled.Time, cancelled.ActionId);
                break;

            case LogMessageEvent message when GameData.RangeMessageIds.Contains(message.MessageId):
                target.RangeRefused(message.Time, message.MessageId);
                break;
        }
    }

    /// <summary>Keeps the last few seconds of events, for a fight that starts just after them.</summary>
    private void Remember(GameEvent e)
    {
        recent.Enqueue(e);
        while (recent.Count > 0 && recent.Peek().Time < e.Time - PrePullSeconds) {
            recent.Dequeue();
        }

#if TESTING
        Log.Add(e);
#endif
    }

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

    /// <summary>The log message hook (Dalamud's <c>IChatGui.LogMessage</c>): only the id is read.</summary>
    public void OnLogMessage(uint messageId)
    {
        if (GameData.RangeMessageIds.Contains(messageId)) {
            hooks.Events.Enqueue(new LogMessageEvent(clock.Elapsed.TotalSeconds, messageId));
        }
    }

    private void Publish(GameSnapshot snapshot)
    {
        var version = tracker?.Version ?? -1;
        var inDuty = snapshot.InDuty && !snapshot.PvP;
        var fightChanged = Live.Fighting != (tracker is not null);
        if (!fightChanged && version == publishedVersion && inDuty == lastInDuty && !dutyEndsPending) {
            return;
        }

        var enteredDuty = inDuty && !lastInDuty;
        publishedVersion = version;
        lastInDuty = inDuty;
        dutyEndsPending = false;

        if (tracker is not null && fight is not null) {
            Live = new LiveView
            {
                Fighting = true,
                InDuty = inDuty,
                StartedUtc = fight.StartedUtc,
                Duty = fight.Duty,
                Job = fight.Job,
                JobId = fight.JobId,
                Role = fight.Role,
                Level = fight.Level,
                GcdRecast = tracker.TypicalRecast,
                GcdCount = tracker.GcdCount,
                Gaps = tracker.Gaps.Select(g => g.Clone()).ToList(),
            };
        }
        else if (enteredDuty || !Live.HasFight) {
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
                Job = Live.Job,
                JobId = Live.JobId,
                Role = Live.Role,
                Level = Live.Level,
                GcdRecast = Live.GcdRecast,
                GcdCount = Live.GcdCount,
                Gaps = Live.Gaps,
            };
        }
    }
}
