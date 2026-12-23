using System;
using System.Collections.Generic;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// The player's lag for the server info bar: every <see cref="WindowSeconds"/>, the average lag of the actions whose
/// lag became known in that time. An action's lag is the report's (<see cref="ActionRecord.LagEffect"/>): how much
/// longer than its animation lock the game held the player, as the frames show it. It follows every action the player
/// uses, in a fight or not, with the same rules as <see cref="GcdTracker"/>; an action counts when it was used, or its
/// lag became known, while measuring (the caller's choice: in a fight the settings track, or everywhere).
/// </summary>
/// <remarks>
/// Every time is on the caller's clock (seconds). Actions refused, cancelled or never answered have no lag and don't
/// count.
/// </remarks>
public sealed class LagMeter
{
    /// <summary>How long each average covers, and how often it changes (seconds): the user's choice.</summary>
    public const double WindowSeconds = 15;

    /// <summary>Answers slower than this are not taken (as in <see cref="GcdTracker"/>): the action has no lag then.</summary>
    private const double MaxResponse = 5.0;

    /// <summary>A longer animation lock than this in an answer is not believed.</summary>
    private const double MaxLock = 5.0;

    /// <summary>A cast can't be cancelled in its last moments (a signal then is a late frame).</summary>
    private const double CancelSlack = 0.1;

    /// <summary>At most this many actions wait for their lag (they wait at most a few seconds).</summary>
    private const int MaxWaiting = 64;

    private readonly Dictionary<ushort, Entry> bySequence = [];
    private readonly Queue<ushort> sequenceOrder = new();

    /// <summary>Actions whose lag isn't known yet, oldest first.</summary>
    private readonly List<Entry> waiting = [];

    /// <summary>The last action used: the animation lock the frames show is its.</summary>
    private Entry? locker;

    private double? windowStart;
    private double sum;
    private int count;

    /// <summary>The last average (seconds); null until a window had an action.</summary>
    public double? Lag { get; private set; }

    /// <summary>
    /// The last window had actions, so <see cref="Lag"/> is its average. False: no action counted in it, and
    /// <see cref="Lag"/> is older (the user: shown in grey).
    /// </summary>
    public bool Current { get; private set; }

    /// <summary>How many actions the last window's average came from.</summary>
    public int WindowCount { get; private set; }

    /// <summary>Actions counted so far in the window under way.</summary>
    public int Counting => count;

    /// <summary>Changes each time a window ends.</summary>
    public int Version { get; private set; }

    /// <summary>An action the game executed for the player.</summary>
    /// <param name="sequence">The request's sequence number, which the server's answer carries (0 if none).</param>
    /// <param name="castTime">The cast it started (seconds), 0 if instant.</param>
    /// <param name="measuring">Whether its lag counts if it becomes known while not measuring.</param>
    public void ActionUsed(double time, uint id, ushort sequence, double castTime, bool measuring)
    {
        // Nothing can be used while casting: an action before the cast's end means the cast was cancelled. Not one only the
        // server knows of (as in GcdTracker).
        if (locker is { Record: { CastTime: > 0, Cancelled: false, CastByServerOnly: false } cast }
            && time < cast.Time + cast.CastTime - CancelSlack) {
            cast.Cancelled = true;
        }

        var entry = new Entry(new ActionRecord { Id = id, Time = time, CastTime = Math.Max(0, castTime) }, measuring);
        Remember(sequence, entry);
        waiting.Add(entry);
        if (waiting.Count > MaxWaiting) {
            waiting.RemoveAt(0);
        }

        locker = entry;
    }

    /// <summary>
    /// The server's message that a cast started. When the game used that action as an instant, it is a cast from then on
    /// (<see cref="ActionRecord.CastByServerOnly"/>): its answer comes with the cast's end, which isn't lag.
    /// </summary>
    public void CastConfirmed(double time, uint actionId, uint spellId, double castTime)
    {
        if (castTime > 0 && Latest(time, r => (r.Id == actionId || r.Id == spellId) && r is { AnsweredAt: null, Cancelled: false })
            is { CastTime: <= 0 } record) {
            record.CastTime = castTime;
            record.CastByServerOnly = true;
        }
    }

    /// <summary>The server answered the action with this sequence number (or, when that is 0 or unknown, this id).</summary>
    /// <param name="animationLock">The animation lock the answer gave (seconds), if known.</param>
    public void Answered(double time, ushort sequence, double? animationLock = null, uint actionId = 0)
    {
        if (Find(sequence, actionId, time) is not { } record || record.RejectedAt is not null) {
            return;
        }

        var response = time - record.WaitStart;
        if (record.AnsweredAt is null && time >= record.Time && response <= MaxResponse) {
            record.AnsweredAt = time;
            record.Response = Math.Max(0, response);
        }

        if (animationLock is >= 0 and <= MaxLock && record.Lock is null) {
            record.Lock = Math.Round(animationLock.Value, 3);
        }
    }

    /// <summary>The server refused an action: it didn't happen, so it has no lag.</summary>
    public void Rejected(double time, ushort sequence, uint actionId)
    {
        if (Find(sequence, actionId, time) is { RejectedAt: null, AnsweredAt: null } record) {
            record.RejectedAt = time;
            record.Cancelled = true;
        }
    }

    /// <summary>The game stopped the last cast before its end (the client gave the GCD back).</summary>
    public void CastCancelled(double time)
    {
        if (locker is { Record: { CastTime: > 0, Cancelled: false, Response: null } cast }
            && time < cast.Time + cast.CastTime - CancelSlack) {
            cast.Cancelled = true;
        }
    }

    /// <summary>The server cancelled the player's cast of this action.</summary>
    public void ServerCancelledCast(double time, uint actionId)
    {
        if (Latest(time, r => r.CastTime > 0 && r.Id == actionId && r.AnsweredAt is null && r.RejectedAt is null)
            is { } cast) {
            cast.Cancelled = true;
        }
    }

    /// <summary>A frame: the animation lock left, then the actions whose lag is now known, then the window's end.</summary>
    /// <param name="measuring">Whether an action whose lag becomes known now counts (in a tracked fight, or everywhere).</param>
    public void Frame(double time, double animationLock, bool measuring)
    {
        // When the game will let the player act again: as long as the lock lasts, the last action's (as GcdTracker).
        if (locker is { } held && animationLock > 0 && time >= held.Record.Time) {
            var until = time + animationLock;
            if (held.Record.LockedUntil is not { } known || until > known) {
                held.Record.LockedUntil = until;
            }
        }

        for (var i = 0; i < waiting.Count;) {
            var entry = waiting[i];
            var record = entry.Record;
            var gone = record.Cancelled || record.RejectedAt is not null
                || (record.AnsweredAt is null && time - record.WaitStart > MaxResponse);
            if (!gone && !Known(entry, time, animationLock)) {
                i++;
                continue;
            }

            if (!gone && (entry.Measuring || measuring) && record.LagEffect is { } lag) {
                sum += lag;
                count++;
            }

            waiting.RemoveAt(i);
        }

        windowStart ??= time;
        if (time - windowStart.Value < WindowSeconds) {
            return;
        }

        WindowCount = count;
        Current = count > 0;
        if (count > 0) {
            Lag = sum / count;
        }

        sum = 0;
        count = 0;
        Version++;

        // After a pause (no frames), the next window starts now.
        windowStart = time - windowStart.Value >= 2 * WindowSeconds ? time : windowStart.Value + WindowSeconds;
    }

    /// <summary>
    /// An answered action's lag is known once it no longer holds the lock: another action was used after it, or its lock
    /// has ended (no lock left, and past both its usual lock and the lock the frames showed).
    /// </summary>
    private bool Known(Entry entry, double time, double animationLock)
    {
        var record = entry.Record;
        if (record.AnsweredAt is null) {
            return false;
        }

        return !ReferenceEquals(entry, locker)
            || (animationLock <= 0 && time >= record.WaitStart + record.LockOrDefault
                && (record.LockedUntil is not { } until || time >= until));
    }

    /// <summary>The action a message from the server is about: by sequence number, else by action id.</summary>
    private ActionRecord? Find(ushort sequence, uint actionId, double time)
    {
        if (sequence != 0 && bySequence.TryGetValue(sequence, out var entry)) {
            return entry.Record;
        }

        return actionId == 0 ? null
            : Latest(time, r => r.Id == actionId && r.AnsweredAt is null && r.RejectedAt is null && !r.Cancelled);
    }

    /// <summary>The newest waiting action that matches, used at most <see cref="MaxResponse"/> before (after its cast).</summary>
    private ActionRecord? Latest(double time, Func<ActionRecord, bool> match)
    {
        for (var i = waiting.Count - 1; i >= 0; i--) {
            var record = waiting[i].Record;
            var since = time - record.Time;
            if (since >= 0 && since <= MaxResponse + record.CastTime && match(record)) {
                return record;
            }
        }

        return null;
    }

    private void Remember(ushort sequence, Entry entry)
    {
        if (sequence == 0) {
            return;
        }

        if (!bySequence.ContainsKey(sequence)) {
            sequenceOrder.Enqueue(sequence);
        }

        bySequence[sequence] = entry;
        while (sequenceOrder.Count > 128) {
            bySequence.Remove(sequenceOrder.Dequeue());
        }
    }

    private sealed class Entry(ActionRecord record, bool measuring)
    {
        public ActionRecord Record { get; } = record;

        /// <summary>Used while measuring.</summary>
        public bool Measuring { get; } = measuring;
    }
}
