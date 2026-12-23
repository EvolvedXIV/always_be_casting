using System;
using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// Turns what the player does during one fight into the gaps between their GCDs.
///
/// Feed it, in time order, the actions the game executed (<see cref="ActionUsed"/>), the server's answers
/// (<see cref="Answered"/>), cancelled casts, refusals for range, and one <see cref="Frame"/> per framework update with
/// the animation lock and whether the player can act. Times are seconds on any clock that only moves forward.
///
/// A gap closes when the next GCD is used. If that GCD was a cast and the cast is cancelled, the gap is withdrawn
/// and stays open until the next GCD. A late answer from the server updates the gap it belongs to.
///
/// Time the player can't act (no target, stunned, cutscene...) is never measured. Downtime cuts the open gap: if the
/// GCD was ready before it started, that time is a delay (<see cref="GapRecord.BeforeDowntime"/>). When the player
/// can act again, a gap starts that the first GCD closes; it is late after <see cref="ReturnGrace"/>, or the GCD's
/// recast if that runs longer (<see cref="GapRecord.AfterDowntime"/>).
///
/// Enemies' look-aways (<see cref="LookAway"/>) flag the gap they go off in (<see cref="GapRecord.LookAways"/>).
///
/// A GCD that channels (<see cref="Channels"/>) counts as a cast for as long as its buff is on the player: the next GCD is
/// due when it ends, however early or late that is, but never before the recast.
/// </summary>
public sealed class GcdTracker
{
    /// <summary>The animation lock after a cast as long as the GCD (as XIVAnalysis counts it).</summary>
    public const double CasterTax = 0.1;

    /// <summary>The recast to assume if the game reported none.</summary>
    public const double DefaultRecast = 2.5;

    /// <summary>
    /// After downtime, the time to target again and start a GCD before it is late (the user's choice: a second from
    /// 0.1.4.0, half a second before).
    /// </summary>
    public const double ReturnGrace = 1.0;

    /// <summary>
    /// A GCD used this long before the end of downtime was seen was used as it ended (the scans see it a little late):
    /// its gap goes on.
    /// </summary>
    private const double ResumeSeenLate = 0.5;

    /// <summary>
    /// Two look-aways of the same action this close together are one (seen from its cast and from its effect, or cast by
    /// several enemies at once).
    /// </summary>
    private const double SameLookAway = 2.0;

    /// <summary>
    /// A cast still going when downtime starts may be cancelled by it (the target went away): a cancel up to this long after
    /// the downtime was seen is taken as its doing. When the target says so itself (<see cref="CastTarget"/>), any before the
    /// cast's end is: the server cancels such a cast only when it would have gone off.
    /// </summary>
    private const double CancelAfterDowntime = 0.5;

    /// <summary>A cancel (or an action) this long or more before a cast's end means that cast was cancelled.</summary>
    private const double CancelSlack = 0.1;

    /// <summary>How long after a cast's end the gap before it is kept, in case its answer is late.</summary>
    private const double CancelWindow = 1.0;

    /// <summary>A cast cancelled this long after the fight forced the player was cancelled by it.</summary>
    public const double ForcedBefore = 1.0;

    /// <summary>A forcing seen this long after a cast's cancel still explains it (the cancel was seen first).</summary>
    public const double ForcedAfter = 0.5;

    /// <summary>Answers slower than this are not taken as the action's response time.</summary>
    private const double MaxResponse = 5.0;

    /// <summary>The game's GCD recast's elapsed time going back this much means it started again (seconds).</summary>
    private const double RecastRestartMin = 0.001;

    /// <summary>A longer animation lock than this in an answer is not believed.</summary>
    private const double MaxLock = 5.0;

    /// <summary>
    /// A channel's buff still on the player this long after they used something else (seconds) means that didn't end it.
    /// </summary>
    private const double ChannelCutSeen = 1.0;

    private readonly double origin;
    private readonly List<GapRecord> gaps = [];
    private readonly Dictionary<ushort, ActionRecord> bySequence = [];
    private readonly Queue<ushort> sequenceOrder = new();

    /// <summary>The last actions used, newest last: for messages from the server that name the action, not the request.</summary>
    private readonly List<ActionRecord> recentActions = [];

    /// <summary>GCDs per recast, in hundredths of a second.</summary>
    private readonly Dictionary<int, int> recasts = [];

    /// <summary>The fight's look-aways, in the order they came; times from the fight's start.</summary>
    private readonly List<LookAwayFlag> lookAways = [];

    /// <summary>The debuffs to cleanse at once that landed on the party, in time order; times from the fight's start.</summary>
    private readonly List<CleanseFlag> debuffs = [];

    /// <summary>When each phase of a known fight started, in time order; times from the fight's start.</summary>
    private readonly List<(double Start, int Number)> phases = [];

    private Chain? open;
    private Chain? pending;
    private double lastRecast = DefaultRecast;

    /// <summary>During downtime: when the GCD cut by it would have been ready.</summary>
    private double? resumeAvailable;

    /// <summary>The cast time of the last GCD the player used (cancelled or not): what a GCD needs to finish.</summary>
    private double lastGcdCast;

    /// <summary>A cast that was still going when downtime started, until the game cancels it or not.</summary>
    private Interruption? interrupted;

    /// <summary>The last action used: the animation lock the frames show is its (<see cref="ActionRecord.LockedUntil"/>).</summary>
    private ActionRecord? locker;

    /// <summary>The last time the fight forced the player (knockback, stun...), and how.</summary>
    private (double Time, CancelCause Cause)? lastForced;

    /// <summary>The last cast cancelled, for a forcing seen just after its cancel.</summary>
    private ActionRecord? lastCancelled;

    /// <summary>The last GCD, when it is one that channels (<see cref="FollowChannel"/>).</summary>
    private ActionRecord? channel;

    /// <summary>It is channelling: its buff was on the player at the last frame, and nothing was used since.</summary>
    private bool channelling;

    /// <summary>When something else was last used after it, which ends it: the server takes the buff off a moment later.</summary>
    private double channelCut;

    private bool hasFrame;
    private double prevTime;
    private double prevLock;
    private bool prevDowntime;

    /// <param name="origin">The fight's start on the same clock as every time passed in.</param>
    public GcdTracker(double origin)
    {
        this.origin = origin;
    }

    /// <summary>Changes whenever a gap is added, withdrawn or updated, or the open gap changes.</summary>
    public int Version { get; private set; }

    /// <summary>Every closed gap, oldest first. Their records may still change (late answers).</summary>
    public IReadOnlyList<GapRecord> Gaps => gaps;

    /// <summary>GCDs used in the fight, not counting cancelled casts.</summary>
    public int GcdCount { get; private set; }

    /// <summary>The fight's start on the tracker's clock.</summary>
    public double Origin => origin;

    /// <summary>The GCD that leads the gap still open, if any.</summary>
    public ActionRecord? OpenLeading => open?.Leading;

    /// <summary>Seconds of downtime in the fight so far.</summary>
    public double Downtime { get; private set; }

    /// <summary>The GCD recast the player had most often (seconds), 0 before the first GCD.</summary>
    public double TypicalRecast =>
        recasts.Count == 0 ? 0 : recasts.OrderByDescending(r => r.Value).ThenBy(r => r.Key).First().Key / 100.0;

    /// <summary>Records an action the game executed.</summary>
    /// <param name="recast">For a GCD, the recast the game started (seconds).</param>
    /// <param name="castTime">The cast time, 0 for an instant action.</param>
    /// <param name="pressedAt">When the player pressed the button that used it, if seen.</param>
    /// <param name="press">How that press went.</param>
    public ActionRecord ActionUsed(
        double time, byte kind, uint id, bool gcd, ushort sequence, double recast, double castTime,
        double? pressedAt = null, PressKind press = PressKind.None)
    {
        // Events come between frames; never before the last one.
        if (hasFrame && time < prevTime) {
            time = prevTime;
        }

        var record = new ActionRecord
        {
            Kind = kind,
            Id = id,
            Gcd = gcd,
            Time = time - origin,
            CastTime = Math.Max(0, castTime),
            PressedAt = pressedAt is { } pressed ? Math.Min(pressed, time) - origin : null,
            Press = pressedAt is null ? PressKind.None : press,
        };
        Remember(sequence, record);
        locker = record;
        recentActions.Add(record);
        if (recentActions.Count > 32) {
            recentActions.RemoveAt(0);
        }

        // Nothing can be used while casting: an action before the cast's end means the cast was cancelled. Not one only the
        // server knows of: the game lets the player act during it.
        if (open is { Leading: { CastTime: > 0, Cancelled: false, CastByServerOnly: false } cast } current
            && time < current.LeadingTime + cast.CastTime - CancelSlack) {
            CastCancelled(time);
        }

        // Using anything ends a channel, whatever the frames still show of its buff.
        if (channelling) {
            channelling = false;
            ChannelledTo(time);
            Version++;
        }

        channelCut = time;
        if (gcd) {
            channel = Channels.Is(kind, id) ? record : null;
            channelCut = double.NegativeInfinity;
        }

        AccumulateUntil(open, time);
        AccumulateUntil(pending, time);

        if (!gcd) {
            if (open is not null) {
                open.Between.Add(record);
                open.LastActionTime = time;
                Version++;
            }

            return record;
        }

        GcdCount++;
        if (recast > 0) {
            lastRecast = recast;
        }
        else {
            recast = lastRecast;
        }

        record.Recast = Math.Round(recast, 3);
        CountRecast(recast, 1);
        lastGcdCast = record.CastTime;

        if (open is not null) {
            var gap = Close(open, record, time);
            gaps.Add(gap);
            open.Closed = gap;
        }

        // The GCD may still not happen (a cast cancelled, or the server refusing it): keep the gap before it until the
        // server's answer.
        pending = open;
        open = new Chain(record, time, time + Expected(recast, record.CastTime));
        Version++;
        return record;
    }

    /// <summary>The server answered the action with this sequence number.</summary>
    /// <param name="animationLock">The animation lock the answer gave (seconds), if known.</param>
    /// <param name="actionId">
    /// The action the answer names: when its sequence number is 0 or none the plugin saw, the answer goes to the last
    /// action with that id still waiting for one.
    /// </param>
    public void Answered(double time, ushort sequence, double? animationLock = null, uint actionId = 0)
    {
        if (Find(sequence, actionId, time) is not { } record || record.RejectedAt is not null) {
            return;
        }

        // Kept for every action. A cast's answer can come before the client's cast bar ends (the server registers it
        // a little early): no wait after the cast, then.
        var at = time - origin;
        var response = at - record.WaitStart;
        if (record.AnsweredAt is null && at >= record.Time && response <= MaxResponse) {
            record.AnsweredAt = at;
            record.Response = Math.Max(0, response);
            Version++;
        }

        // The lock decides whether the weaves fit (over weaving); kept to the millisecond.
        if (animationLock is >= 0 and <= MaxLock && record.Lock is null) {
            record.Lock = Math.Round(animationLock.Value, 3);
            Version++;
        }

        // A cast is answered when it completes: it can't be cancelled any more.
        if (open is not null && ReferenceEquals(open.Leading, record)) {
            pending = null;
        }
    }

    /// <summary>The cast of the last GCD was cancelled: the game gave the GCD back.</summary>
    public void CastCancelled(double time)
    {
        if (open is null && interrupted is { } stopped && time <= stopped.SeenAt + CancelAfterDowntime) {
            interrupted = null;
            CancelledByDowntime(stopped, time);
            return;
        }

        if (open is not { } current) {
            return;
        }

        // Only a cast still in progress: the server answers a cast when it completes, and a cast can't be cancelled
        // in its last moments (a signal then is a late frame, not a cancel).
        if (current.Leading is not { } cast || cast.CastTime <= 0 || cast.Cancelled || cast.Response is not null
            || time >= current.LeadingTime + cast.CastTime - CancelSlack) {
            return;
        }

        Withdraw(current, cast, time);
    }

    /// <summary>
    /// The server's message that the player's cast started: its reply to the request sent at the use. Goes to the last
    /// cast with that action (or spell) id, or to the last such action the game used as an instant and the server casts
    /// (<see cref="ActionRecord.CastByServerOnly"/>), which is a cast from then on.
    /// </summary>
    /// <param name="castTime">The cast time in the message (seconds).</param>
    /// <returns>The action, when it was thought an instant until then.</returns>
    public ActionRecord? CastConfirmed(double time, uint actionId, uint spellId, double castTime = 0)
    {
        if (Latest(time, r => r.CastConfirmedAt is null && (r.Id == actionId || r.Id == spellId)
            && (r.CastTime > 0 || (castTime > 0 && r is { AnsweredAt: null, Cancelled: false }))) is not { } cast) {
            return null;
        }

        cast.CastConfirmedAt = time - origin;
        Version++;
        if (cast.CastTime > 0) {
            return null;
        }

        cast.CastTime = Math.Round(castTime, 3);
        cast.CastByServerOnly = true;
        if (open is { } current && ReferenceEquals(current.Leading, cast)) {
            // The next GCD waits for its cast too, where that's longer than its recast, and most likely has one itself.
            current.Available = Math.Max(current.Available, current.LeadingTime + Expected(cast.Recast ?? 0, cast.CastTime));
            lastGcdCast = cast.CastTime;
        }

        return cast;
    }

    /// <summary>
    /// The server refused an action (by sequence number, or by action id when that is 0 or unknown): it didn't happen,
    /// and the game took it back. A GCD's gap is withdrawn and the one before it goes on, as for a cancelled cast.
    /// </summary>
    public void Rejected(double time, ushort sequence, uint actionId)
    {
        if (Find(sequence, actionId, time) is not { } record || record.RejectedAt is not null
            || record.AnsweredAt is not null) {
            return;
        }

        record.RejectedAt = time - origin;
        Version++;
        if (record.Cancelled) {
            return;
        }

        if (record.Gcd && open is { } current && ReferenceEquals(current.Leading, record)) {
            Withdraw(current, record, time);
        }
        else if (record.Gcd) {
            MarkCancelled(record, time);
        }
        else {
            record.Cancelled = true;
            record.CancelledAt = record.RejectedAt;
        }
    }

    /// <summary>
    /// The server cancelled the player's cast of this action (an interrupt, the target gone, or the player's own
    /// cancel): the cast didn't happen, even when the client hadn't noticed.
    /// </summary>
    /// <param name="cause">What the cast's target says about it (<see cref="CastTarget"/>), if nothing forced the player.</param>
    public void ServerCancelledCast(double time, uint actionId, CancelCause cause = CancelCause.None)
    {
        if (Latest(time, r => r.CastTime > 0 && r.Id == actionId && r.AnsweredAt is null && r.RejectedAt is null)
            is not { } cast) {
            return;
        }

        if (!cast.Cancelled) {
            if (open is { } current && ReferenceEquals(current.Leading, cast)) {
                Withdraw(current, cast, time);
            }
            else if (open is null && interrupted is { } stopped && ReferenceEquals(stopped.Cast.Leading, cast)
                && (cause != CancelCause.None || time <= stopped.SeenAt + CancelAfterDowntime)) {
                interrupted = null;
                CancelledByDowntime(stopped, time);
            }
        }

        if (cast.Cancelled && cast.ServerCancelledAt is null) {
            cast.ServerCancelledAt = time - origin;
            if (cause != CancelCause.None && cast.CancelCause is CancelCause.None or CancelCause.Downtime) {
                cast.CancelCause = cause;
            }

            Version++;
        }
    }

    /// <summary>
    /// The fight forced the player (a knockback, a draw-in, an interrupt, a stun): a cast cancelled about now wasn't
    /// their doing.
    /// </summary>
    public void Forced(double time, CancelCause cause)
    {
        lastForced = (time, cause);

        // The cancel may have been seen first.
        if (lastCancelled is { CancelCause: CancelCause.None or CancelCause.Downtime, CancelledAt: { } at } cast
            && time - origin - at is >= 0 and <= ForcedAfter) {
            cast.CancelCause = cause;
            Version++;
        }
    }

    /// <summary>
    /// The GCD that opened the open chain didn't happen (a cancelled cast, or one the server refused): its gap is
    /// withdrawn and the gap before it goes on, with the GCD shown in it.
    /// </summary>
    private void Withdraw(Chain current, ActionRecord gcd, double time)
    {
        MarkCancelled(gcd, time);

        if (pending is not { } previous) {
            // The GCD started the chain: there is no gap before it to reopen.
            open = null;
            return;
        }

        AccumulateUntil(previous, time);
        if (previous.Closed is { } withdrawn) {
            gaps.Remove(withdrawn);
            previous.Closed = null;
        }

        previous.Between.Add(gcd);
        if (current.Between.Count > 0) {
            previous.Between.AddRange(current.Between);
            previous.LastActionTime = Math.Max(previous.LastActionTime, current.LastActionTime);
        }

        previous.Flags.AddRange(current.Flags);
        previous.OtherRecastEnds = gcd.RecastRanUntil + origin ?? previous.OtherRecastEnds;
        open = previous;
        pending = null;
    }

    /// <summary>The action a message from the server is about: by sequence number, else by action id.</summary>
    private ActionRecord? Find(ushort sequence, uint actionId, double time)
    {
        if (sequence != 0 && bySequence.TryGetValue(sequence, out var record)) {
            return record;
        }

        return actionId == 0 ? null
            : Latest(time, r => r.Id == actionId && r.AnsweredAt is null && r.RejectedAt is null && !r.Cancelled);
    }

    /// <summary>The newest recent action that matches, used at most <see cref="MaxResponse"/> before.</summary>
    private ActionRecord? Latest(double time, Func<ActionRecord, bool> match)
    {
        for (var i = recentActions.Count - 1; i >= 0; i--) {
            var record = recentActions[i];
            var since = time - origin - record.Time;
            if (since >= 0 && since <= MaxResponse + record.CastTime && match(record)) {
                return record;
            }
        }

        return null;
    }

    /// <summary>
    /// An enemy's look-away (or look-at) mechanic went off (its cast ended, or its effect came): the gap it falls in is
    /// flagged, even one already closed (the time may be a little in the past); the open gap takes it when it closes.
    /// The same action again within <see cref="SameLookAway"/> is the same mechanic.
    /// </summary>
    /// <param name="name">The action's name, to keep (<see cref="LookAwayFlag.Name"/>).</param>
    public void LookAway(double time, uint actionId, string? name = null)
    {
        var at = Math.Round(time - origin, 3);
        if (lookAways.Exists(l => l.ActionId == actionId && Math.Abs(l.Time - at) < SameLookAway)) {
            return;
        }

        var flag = new LookAwayFlag { Time = at, ActionId = actionId, Name = name };
        lookAways.Add(flag);
        foreach (var gap in gaps) {
            if (at >= gap.Time - 1e-9 && at < gap.Time + gap.Between) {
                gap.LookAways.Add(flag);
                gap.LookAways.Sort((a, b) => a.Time.CompareTo(b.Time));
                Version++;
            }
        }
    }

    /// <summary>
    /// A debuff to cleanse at once (<see cref="Fight.MustCleanse"/>) landed on someone in the party. The GCD held for it may be
    /// the open gap's, or one just closed: the cleanse can start before them, its cast ending as they land, and the party's
    /// debuffs are looked at a few times a second (<see cref="Cleansing.SeenLate"/>).
    /// </summary>
    public void DebuffLanded(double time, uint statusId)
    {
        debuffs.Add(new CleanseFlag { Time = Math.Round(time - origin, 3), StatusId = statusId });
        foreach (var gap in gaps.Where(g => g.Cleanse is null)) {
            FlagCleanse(gap);
        }
    }

    /// <summary>
    /// Flags a gap whose next GCD was a cleanse, when debuffs to cleanse landed shortly before it or during its cast
    /// (<see cref="GapRecord.CleanseForgiven"/> says whether that forgives it): the GCD was held for them, or was ready just
    /// after them, while the player reacted. An older debuff was no reason to be late.
    /// </summary>
    private void FlagCleanse(GapRecord gap)
    {
        if (gap.BeforeDowntime || gap.Actions.Count == 0 || gap.Actions[^1] is not { } cleanse || !Cleansing.IsCleanse(cleanse)) {
            return;
        }

        var used = gap.Time + gap.Between;
        var first = debuffs.Find(d => d.Time >= used - Cleansing.ReactionSeconds - Cleansing.SeenLate - 1e-9
            && d.Time <= used + cleanse.CastTime + Cleansing.SeenLate + 1e-9);
        if (first is not null) {
            gap.Cleanse = new CleanseFlag { Time = first.Time, StatusId = first.StatusId };
            Version++;
        }
    }

    /// <summary>A phase of the fight started (<see cref="FightState"/>): the gaps from then on are in it.</summary>
    public void PhaseStarted(double time, int number)
    {
        var at = Math.Round(time - origin, 3);
        phases.Add((at, number));
        foreach (var gap in gaps.Where(g => g.Time >= at - 1e-9)) {
            gap.Phase = number;
        }

        Version++;
    }

    private int PhaseAt(double time) => phases.FindLast(p => p.Start <= time + 1e-9).Number;

    /// <summary>The look-aways from <paramref name="start"/> up to <paramref name="end"/> (fight times), in time order.</summary>
    private List<LookAwayFlag> LookAwaysIn(double start, double end) =>
        lookAways.Where(l => l.Time >= start - 1e-9 && l.Time < end).OrderBy(l => l.Time).ToList();

    /// <summary>The game refused an action, or cancelled a cast, for range or line of sight.</summary>
    public void RangeRefused(double time, uint messageId)
    {
        if (open is null) {
            return;
        }

        open.Flags.Add(new RangeFlag { Time = time - origin, MessageId = messageId });
        Version++;
    }

    /// <summary>
    /// The game's GCD recast as a frame shows it, while it runs. When its elapsed time goes back without a GCD being
    /// used, it started again, and the next GCD can go only when it ends. Seen with Hyosho Ranryu: the server restarts
    /// its recast when it answers, so the GCD is ready that much later: waiting for the GCD, not delay
    /// (<see cref="GapRecord.RecastLag"/>, <see cref="GapRecord.RecastRestart"/>).
    /// The start is taken as the frame's time less the elapsed time, less how far the first reading after the use was
    /// from the use (the frames read the game a little after it counts). Returns how much later the GCD is ready, or 0.
    /// </summary>
    public double GcdRecast(double time, double elapsed, double total)
    {
        if (open is not { Leading: not null, OtherRecastEnds: null } chain || total <= 0) {
            return 0;
        }

        var started = time - elapsed;
        if (chain.RecastElapsed is not { } last) {
            chain.RecastOffset = started - chain.LeadingTime;
            chain.RecastElapsed = elapsed;
            return 0;
        }

        chain.RecastElapsed = elapsed;
        if (elapsed >= last - RecastRestartMin) {
            return 0;
        }

        var later = started - chain.RecastOffset + total - chain.Available;
        if (later <= 0.001) {
            return 0;
        }

        chain.Available += later;
        chain.RecastLag += later;
        chain.RecastRestart = started - chain.RecastOffset - chain.LeadingTime;
        Version++;
        return later;
    }

    /// <summary>One framework update.</summary>
    /// <param name="animationLock">Seconds of animation lock left.</param>
    /// <param name="downtime">The player can't act, or there is nothing to attack.</param>
    /// <param name="dead">The player is dead: the chain of GCDs starts again after, with no gap before or after.</param>
    /// <param name="downtimeSince">
    /// For downtime that starts on this frame, when it started if earlier (it was seen by a scan that runs less often
    /// than frames: the last scan that saw the player able to act).
    /// </param>
    /// <param name="channelBuff">The player has the buff of a GCD that channels (<see cref="Channels.IsBuff"/>).</param>
    public void Frame(
        double time, double animationLock, bool downtime, bool dead, double? downtimeSince = null, bool channelBuff = false)
    {
        if (dead) {
            Reset();
        }

        FollowChannel(time, channelBuff);
        if (hasFrame && time > prevTime) {
            Accumulate(open, time);
            Accumulate(pending, time);
            if (prevDowntime) {
                Downtime += time - prevTime;
            }
        }

        if (hasFrame && downtime != prevDowntime) {
            if (downtime) {
                DowntimeStarted(time, Math.Min(downtimeSince ?? time, time));
            }
            else {
                DowntimeEnded(time);
            }
        }

        if (pending is not null && open is { Leading: { } leading } current
            && time > current.LeadingTime + leading.CastTime + CancelWindow) {
            pending = null;
        }

        if (interrupted is { Cast: { Leading: { } cut } } stopped && time > stopped.Cast.LeadingTime + cut.CastTime) {
            interrupted = null;
        }

        // When the game will let the player act again: as long as the lock lasts, the last action's.
        if (locker is { } held && animationLock > 0 && time - origin >= held.Time) {
            var until = time - origin + animationLock;
            if (held.LockedUntil is not { } known || until > known) {
                held.LockedUntil = until;
            }
        }

        hasFrame = true;
        prevTime = time;
        prevLock = Math.Max(0, animationLock);
        prevDowntime = downtime;
    }

    /// <summary>Drops the open gap: the chain of GCDs starts again with the next one (after a death).</summary>
    public void Reset()
    {
        // A cast cancelled as the player died isn't the downtime's doing.
        lastCancelled = null;
        channel = null;
        channelling = false;
        if (open is null && pending is null && resumeAvailable is null && interrupted is null) {
            return;
        }

        open = null;
        pending = null;
        resumeAvailable = null;
        interrupted = null;
        Version++;
    }

    /// <summary>
    /// Follows the last GCD when it is one that channels: while its buff is on the player (it comes with the server's answer)
    /// the next GCD isn't due, as during a cast. It ends on the first frame without the buff (the player moved, or it ran
    /// out), and goes on if the buff is back; or it ended as something else was used.
    /// </summary>
    private void FollowChannel(double time, bool buff)
    {
        if (channel is null || (buff && time < channelCut + ChannelCutSeen)) {
            return;
        }

        if (buff || channelling) {
            ChannelledTo(time);
        }

        if (channelling && !buff) {
            Version++;
        }

        channelling = buff;
    }

    /// <summary>
    /// The channel lasted at least until then: the next GCD wasn't due before. (One that ends during downtime delays nothing:
    /// <see cref="ReturnGrace"/> after it is later still.)
    /// </summary>
    private void ChannelledTo(double time)
    {
        channel!.ChannelledUntil = time - origin;
        if (open is not null) {
            open.Available = Math.Max(open.Available, time);
        }
    }

    /// <summary>The least time a GCD needs before the next: its recast, or its cast time and caster tax.</summary>
    public static double Expected(double recast, double castTime) =>
        Math.Max(recast, castTime > 0 ? castTime + CasterTax : 0);

    private void Remember(ushort sequence, ActionRecord record)
    {
        if (sequence == 0) {
            return;
        }

        if (!bySequence.ContainsKey(sequence)) {
            sequenceOrder.Enqueue(sequence);
        }

        bySequence[sequence] = record;
        while (sequenceOrder.Count > 128) {
            bySequence.Remove(sequenceOrder.Dequeue());
        }
    }

    /// <summary>The player can't act from <paramref name="since"/> on: the open gap ends there.</summary>
    private void DowntimeStarted(double time, double since)
    {
        // A cast the game cancelled just before the downtime was seen: the downtime did it (the boss left).
        if (lastCancelled is { CancelCause: CancelCause.None, CancelledAt: { } at } cancelled
            && time - origin - at is >= 0 and <= ForcedAfter) {
            cancelled.CancelCause = CancelCause.Downtime;
            Version++;
        }

        var previous = pending;
        pending = null;
        interrupted = null;
        if (open is not { } chain) {
            return;
        }

        resumeAvailable = chain.ReadyAgain;
        open = null;
        Version++;
        var cut = Cut(chain, since);

        // A cast still going may be cancelled because of the downtime (the target went away); the game says so a moment
        // later. Keep what's needed to treat it as cancelled then.
        if (chain.Leading is { CastTime: > 0, Cancelled: false, Response: null } cast && previous is not null
            && time < chain.LeadingTime + cast.CastTime - CancelSlack) {
            interrupted = new Interruption(chain, previous, since, time, cut);
        }
    }

    /// <summary>
    /// Ends a gap at downtime. Its delay is the time the GCD was ready in which a GCD could still have been finished:
    /// less the cast of the last GCD used (a cast the downtime cancels couldn't have finished anyway).
    /// </summary>
    private GapRecord? Cut(Chain chain, double since)
    {
        var gap = Build(chain, null, Math.Max(chain.LeadingTime, since), lastGcdCast);
        if (gap.Delay <= 0 && gap.RangeFlags.Count == 0) {
            return null;
        }

        gaps.Add(gap);
        return gap;
    }

    /// <summary>The cast that downtime interrupted was cancelled: the gap before it is the one downtime cut.</summary>
    private void CancelledByDowntime(Interruption stopped, double time)
    {
        var cast = stopped.Cast.Leading!;
        if (cast.Response is not null || time >= stopped.Cast.LeadingTime + cast.CastTime - CancelSlack) {
            return;
        }

        MarkCancelled(cast, time);
        if (cast.CancelCause == CancelCause.None) {
            cast.CancelCause = CancelCause.Downtime;
        }

        if (stopped.CutGap is { } cutGap) {
            gaps.Remove(cutGap);
        }

        var previous = stopped.Previous;
        if (previous.Closed is { } withdrawn) {
            gaps.Remove(withdrawn);
            previous.Closed = null;
        }

        previous.Between.Add(cast);
        previous.Flags.AddRange(stopped.Cast.Flags);
        previous.OtherRecastEnds = cast.RecastRanUntil + origin ?? previous.OtherRecastEnds;
        resumeAvailable = previous.ReadyAgain;
        Cut(previous, stopped.Since);
    }

    private void MarkCancelled(ActionRecord cast, double time)
    {
        cast.Cancelled = true;
        cast.CancelledAt = Math.Max(cast.Time, time - origin);
        if (ReferenceEquals(channel, cast)) {
            channel = null;
            channelling = false;
        }

        if (cast.RejectedAt is null) {
            cast.CancelCause = lastForced is { } forced && time - forced.Time is >= 0 and <= ForcedBefore
                ? forced.Cause
                : CancelCause.None;
            lastCancelled = cast;
        }

        GcdCount--;
        if (cast.Recast is { } recast) {
            CountRecast(recast, -1);
        }

        Version++;
    }

    /// <summary>The player can act again: a gap starts that the first GCD closes.</summary>
    private void DowntimeEnded(double time)
    {
        var resume = resumeAvailable;
        resumeAvailable = null;
        interrupted = null;

        // A GCD used as the downtime ended (before that was seen): its gap goes on as usual.
        if (open is { Leading: not null } recent && recent.LeadingTime >= time - ResumeSeenLate) {
            return;
        }

        // Nothing to come back to: the fight's start, or after a death.
        if (resume is null && open is null) {
            return;
        }

        var available = Math.Max(time + ReturnGrace,
            Math.Max(resume ?? double.NegativeInfinity, open?.ReadyAgain ?? double.NegativeInfinity));
        open = new Chain(null, time, available) { AfterDowntime = true, LastActionTime = double.NegativeInfinity };
        pending = null;
        Version++;
    }

    private GapRecord Close(Chain chain, ActionRecord trailing, double time) => Build(chain, trailing, time);

    /// <summary>The gap from the chain's start to <paramref name="end"/>: the trailing GCD, or downtime if none.</summary>
    /// <param name="castNeeded">At downtime: the cast a GCD needed to finish before it.</param>
    private GapRecord Build(Chain chain, ActionRecord? trailing, double end, double castNeeded = 0)
    {
        var between = Math.Max(0, end - chain.LeadingTime);

        // When the game let the next GCD go: the leading GCD's recast, and longer if the server restarted it or it channelled.
        var expected = chain.Available - chain.LeadingTime;
        castNeeded = trailing is null ? castNeeded : 0;
        var delay = Math.Max(0, between - expected - chain.Downtime - castNeeded);
        var actions = new List<ActionRecord>(chain.Between.Count + 2);
        if (chain.Leading is { } leading) {
            actions.Add(leading);
        }

        actions.AddRange(chain.Between);
        if (trailing is not null) {
            actions.Add(trailing);
        }

        var gap = new GapRecord
        {
            Time = chain.LeadingTime - origin,
            Between = between,
            Expected = expected,
            Downtime = chain.Downtime,
            Delay = delay,
            Clipping = Math.Min(chain.Clipping, delay),
            LagFrom = chain.LagFrom - origin,
            Actions = actions,
            RangeFlags = [.. chain.Flags],
            BeforeDowntime = trailing is null,
            AfterDowntime = chain.AfterDowntime,
            CastNeeded = Math.Round(castNeeded, 3),
            RecastLag = Math.Round(chain.RecastLag, 3),
            RecastRestart = chain.RecastRestart is { } restart ? Math.Round(restart, 3) : null,
            ReturnGrace = chain.AfterDowntime ? ReturnGrace : 0,
            LookAways = LookAwaysIn(chain.LeadingTime - origin, end - origin),
            Phase = PhaseAt(chain.LeadingTime - origin),
        };
        FlagCleanse(gap);
        return gap;
    }

    private void CountRecast(double recast, int change)
    {
        var key = (int)Math.Round(recast * 100);
        var count = recasts.GetValueOrDefault(key) + change;
        if (count > 0) {
            recasts[key] = count;
        }
        else {
            recasts.Remove(key);
        }
    }

    private void AccumulateUntil(Chain? chain, double time)
    {
        if (chain is not null && hasFrame && time > prevTime) {
            Accumulate(chain, time);
        }
    }

    /// <summary>
    /// Adds the time from the chain's last update to <paramref name="until"/>, which lies within the frame that
    /// started at <see cref="prevTime"/> with <see cref="prevLock"/> and <see cref="prevDowntime"/>.
    /// </summary>
    private void Accumulate(Chain? chain, double until)
    {
        if (chain is null) {
            return;
        }

        var from = Math.Max(prevTime, chain.AccumulatedTo);
        if (until <= from) {
            return;
        }

        // Locked: what was left of the lock at the frame's start, and from an action used within the frame on.
        var lockEnd = prevTime + prevLock;
        var actionStart = chain.LastActionTime >= prevTime ? chain.LastActionTime : double.PositiveInfinity;

        var available = chain.Available;
        if (prevDowntime) {
            chain.Downtime += Overlap(from, until, available, double.PositiveInfinity);
        }
        else {
            var lockedA = Overlap(from, Math.Min(until, lockEnd), available, double.PositiveInfinity);
            var lockedB = Overlap(Math.Max(from, Math.Max(actionStart, lockEnd)), until, available, double.PositiveInfinity);
            chain.Clipping += lockedA + lockedB;
        }

        // The latest moment the player was free to act, up to the GCD being ready.
        var freeStart = Math.Max(from, lockEnd);
        var freeEnd = Math.Min(until, actionStart);
        if (freeEnd > freeStart && freeStart <= available) {
            chain.LagFrom = Math.Max(chain.LagFrom, Math.Min(freeEnd, available));
        }

        chain.AccumulatedTo = until;
    }

    private static double Overlap(double start, double end, double windowStart, double windowEnd) =>
        Math.Max(0, Math.Min(end, windowEnd) - Math.Max(start, windowStart));

    /// <summary>The time from a GCD (or the end of downtime) until the next GCD (or downtime) closes it.</summary>
    private sealed class Chain(ActionRecord? leading, double leadingTime, double available)
    {
        /// <summary>The GCD that opened it; none after downtime.</summary>
        public ActionRecord? Leading { get; } = leading;

        /// <summary>When it opened: the GCD's use, or the end of downtime.</summary>
        public double LeadingTime { get; } = leadingTime;

        /// <summary>
        /// When the next GCD could be used: later when the game's recast started again (<see cref="RecastLag"/>), or while the
        /// last one channels (<see cref="FollowChannel"/>).
        /// </summary>
        public double Available { get; set; } = available;

        /// <summary>How much later than its recast the game's GCD recast let the next GCD go.</summary>
        public double RecastLag { get; set; }

        /// <summary>The game's GCD recast's elapsed time at the last frame that read it (null before the first).</summary>
        public double? RecastElapsed { get; set; }

        /// <summary>
        /// The game's GCD recast is no longer the leading GCD's: it runs on until then for one after it that was cancelled
        /// (<see cref="ActionRecord.RecastRanUntil"/>).
        /// </summary>
        public double? OtherRecastEnds { get; set; }

        /// <summary>When a GCD could go again: <see cref="Available"/>, or when that recast ends.</summary>
        public double ReadyAgain => Math.Max(Available, OtherRecastEnds ?? Available);

        /// <summary>How far after the leading GCD's use the first reading put the recast's start.</summary>
        public double RecastOffset { get; set; }

        /// <summary>When the recast last started again, in seconds from the leading GCD's use (less <see cref="RecastOffset"/>).</summary>
        public double? RecastRestart { get; set; }

        public bool AfterDowntime { get; init; }

        public List<ActionRecord> Between { get; } = [];

        public List<RangeFlag> Flags { get; } = [];

        public double Downtime { get; set; }

        public double Clipping { get; set; }

        public double LagFrom { get; set; } = leadingTime;

        public double LastActionTime { get; set; } = leadingTime;

        public double AccumulatedTo { get; set; } = leadingTime;

        /// <summary>The gap this chain produced, while it can still be withdrawn.</summary>
        public GapRecord? Closed { get; set; }

    }

    /// <summary>A cast GCD still going when downtime started, kept until the cast's end.</summary>
    /// <param name="Cast">Its chain: the one downtime cut.</param>
    /// <param name="Previous">The chain before it, which the cast closed.</param>
    /// <param name="Since">When the downtime started.</param>
    /// <param name="SeenAt">The frame it was seen on.</param>
    /// <param name="CutGap">The gap the cut made, if it made one.</param>
    private sealed record Interruption(Chain Cast, Chain Previous, double Since, double SeenAt, GapRecord? CutGap);
}
