using System;
using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Analysis;

/// <summary>What the player was doing during a stretch of a gap's timeline.</summary>
public enum TimelineKind : byte
{
    /// <summary>Casting an action, or channelling one (<see cref="ActionRecord.ChannelTime"/>).</summary>
    Cast,

    /// <summary>A cast that was cancelled, until it stopped.</summary>
    CancelledCast,

    /// <summary>The animation lock the server's answer gave (or the usual one, when there was no answer).</summary>
    AnimationLock,

    /// <summary>The time the server took to answer: the animation lock ended that much later.</summary>
    Lag,

    /// <summary>
    /// Free to act, and the GCD not ready yet: its timer still running, longer when the server restarted it
    /// (<see cref="GapRecord.RecastRestart"/>), or running for a cancelled GCD (<see cref="ActionRecord.RecastRanUntil"/>).
    /// </summary>
    Waiting,

    /// <summary>Free to act with the GCD ready, and no GCD: part of the GCD delay.</summary>
    Delay,

    /// <summary>Free to act with the GCD ready, but too late for its cast to finish before the player couldn't act.</summary>
    NoTimeToCast,

    /// <summary>An action the server refused (it didn't happen), until the player could act again.</summary>
    Refused,
}

/// <summary>A stretch of a gap's timeline, in seconds from the gap's start.</summary>
/// <param name="Action">The action it belongs to (its index in <see cref="GapRecord.Actions"/>); -1 between actions.</param>
public readonly record struct TimelineSegment(TimelineKind Kind, double Start, double End, int Action = -1)
{
    public double Duration => End - Start;
}

/// <summary>An action's stretch: from its use until the next action's, or for the last one until the end.</summary>
/// <param name="Action">Its index in <see cref="GapRecord.Actions"/>.</param>
public readonly record struct TimelineSlot(int Action, double Start, double End);

/// <summary>
/// A gap laid out in time, for the report's timeline: what each action took (cast, animation lock, lag) and the time
/// between them (waiting for the GCD, or the delay once it was ready). Times are seconds from the gap's start: the
/// leading GCD's use, or when the player could act again after downtime.
///
/// Each action's animation lock is drawn from the end of its cast (its use, if instant), and its lag after it. When the
/// game's lock was measured (<see cref="ActionRecord.LockedUntil"/>), the bar shows it: the lock up to its usual
/// length, and lag for the time it held the player beyond that (none when the answer came in time). Otherwise the lag
/// is the server's response time: in the unmodified game the lock starts when the answer arrives. An action used
/// before the previous one's lock and lag had ended (the times are measured to a frame) cuts them short.
///
/// A GCD that channelled is drawn as a cast for as long as it did; its lock and lag, at the start, are within it. As the
/// trailing GCD it is drawn as the instant it was used as: how long it went on is its own gap's.
/// </summary>
public sealed class Timeline
{
    /// <summary>Stretches shorter than this aren't kept (seconds).</summary>
    private const double Epsilon = 0.0005;

    private readonly List<TimelineSegment> segments = [];
    private readonly List<TimelineSlot> slots = [];

    /// <summary>When a GCD that is late started being late (the GCD ready), or never.</summary>
    private readonly double lateFrom;

    /// <summary>Before downtime: from then on, the last GCD's cast couldn't have finished before it.</summary>
    private readonly double noTimeToCastFrom;

    /// <summary>When a GCD can go again: the GCD ready, and later after a cancelled one whose recast went on.</summary>
    private double recastEnd;

    private Timeline(GapRecord gap)
    {
        AfterDowntime = gap.AfterDowntime;
        BeforeDowntime = gap.BeforeDowntime;
        GapEnd = Math.Max(0, gap.Between);
        Ready = recastEnd = Math.Max(0, gap.Expected);
        lateFrom = gap.Delay > Epsilon ? Ready : double.PositiveInfinity;
        noTimeToCastFrom = gap.BeforeDowntime ? Math.Max(Ready, GapEnd - gap.CastNeeded) : double.PositiveInfinity;
    }

    /// <summary>The stretches from 0 to <see cref="End"/>, in order, each starting where the one before ends.</summary>
    public IReadOnlyList<TimelineSegment> Segments => segments;

    /// <summary>The actions' stretches, in the order they were used.</summary>
    public IReadOnlyList<TimelineSlot> Slots => slots;

    /// <summary>Where the timeline ends: the end of the trailing GCD's cast, lock and lag, or the downtime.</summary>
    public double End { get; private set; }

    /// <summary>Where the gap ends: the trailing GCD's use, or the downtime.</summary>
    public double GapEnd { get; }

    /// <summary>
    /// When the GCD could be used: the leading GCD's recast (or cast and caster tax), later when the server restarted the
    /// GCD timer; or after downtime the time to target and start (<see cref="GapRecord.ReturnGrace"/>, or what was left
    /// of the recast).
    /// </summary>
    public double Ready { get; }

    /// <summary>
    /// The stretch the GCD delay covers: from the GCD ready until the next GCD (before downtime: until it was too late
    /// for the last GCD's cast to finish). Empty when the GCD wasn't late.
    /// </summary>
    public double DelayStart { get; private set; }

    /// <inheritdoc cref="DelayStart"/>
    public double DelayEnd { get; private set; }

    public bool HasDelay => DelayEnd - DelayStart > Epsilon;

    /// <summary>It starts where the player could act again.</summary>
    public bool AfterDowntime { get; }

    /// <summary>It ends where the player couldn't act any more.</summary>
    public bool BeforeDowntime { get; }

    public static Timeline Of(GapRecord gap)
    {
        var timeline = new Timeline(gap);
        timeline.Build(gap);
        return timeline;
    }

    /// <summary>The part of [<paramref name="start"/>, <paramref name="end"/>] in the GCD delay.</summary>
    public double DelayOverlap(double start, double end) =>
        HasDelay ? Math.Max(0, Math.Min(end, DelayEnd) - Math.Max(start, DelayStart)) : 0;

    private void Build(GapRecord gap)
    {
        // Nothing after downtime belongs to the gap.
        var last = BeforeDowntime ? GapEnd : double.PositiveInfinity;
        var order = Enumerable.Range(0, gap.Actions.Count).OrderBy(i => gap.Actions[i].Time).ToArray();
        var starts = order.Select(i => Math.Clamp(gap.Actions[i].Time - gap.Time, 0, last)).ToArray();

        var cursor = 0.0;
        for (var k = 0; k < order.Length; k++) {
            var start = Math.Max(starts[k], cursor);
            Idle(cursor, start);
            var limit = k + 1 < order.Length ? Math.Max(start, starts[k + 1]) : last;
            var trailing = !BeforeDowntime && k == order.Length - 1;
            cursor = Activity(order[k], gap.Actions[order[k]], start, limit, gap.Time, trailing);
            if (gap.Actions[order[k]].RecastRanUntil is { } until) {
                recastEnd = Math.Max(recastEnd, until - gap.Time);
            }

            slots.Add(new TimelineSlot(order[k], start, k + 1 < order.Length ? limit : cursor));
        }

        if (BeforeDowntime) {
            Idle(cursor, GapEnd);
            cursor = Math.Max(cursor, GapEnd);
        }

        End = cursor;
        if (slots.Count > 0) {
            slots[^1] = slots[^1] with { End = End };
        }

        if (gap.Delay > Epsilon) {
            DelayStart = Math.Min(Ready, End);
            DelayEnd = Math.Clamp(BeforeDowntime ? GapEnd - gap.CastNeeded : GapEnd, DelayStart, End);
        }
    }

    /// <summary>
    /// When the player could act again after <paramref name="action"/>, used at <paramref name="start"/>: after its
    /// cast (or channel), animation lock and lag as the timeline draws them, when a cancelled cast stopped, or after the
    /// server's refusal. Seconds from <paramref name="origin"/> (the gap's start), like <paramref name="start"/>.
    /// </summary>
    public static double FreeAfter(ActionRecord action, double start, double origin) =>
        Math.Max(UnlockedAfter(action, start, origin), action.ChannelledUntil - origin ?? double.NegativeInfinity);

    /// <summary><see cref="FreeAfter"/>, whether or not the action went on channelling.</summary>
    private static double UnlockedAfter(ActionRecord action, double start, double origin)
    {
        if (action.RejectedAt is { } refused) {
            return Math.Max(refused, action.LockedUntil ?? refused) - origin;
        }

        if (action.Cancelled) {
            return action.CancelledAt is { } at ? at - origin : start + action.CastTime;
        }

        // As the game counted the lock, when it was measured; else the lock, then the server's response time.
        var castEnd = start + action.CastTime;
        return action.LockedUntil is { } until
            ? Math.Max(until - origin, castEnd)
            : castEnd + action.LockOrDefault + (action.Response ?? 0);
    }

    /// <summary>
    /// An action's cast (or channel, but for the <paramref name="trailing"/> GCD), animation lock and lag, cut at
    /// <paramref name="limit"/>; returns where they end.
    /// </summary>
    private double Activity(int index, ActionRecord action, double start, double limit, double origin, bool trailing)
    {
        var free = UnlockedAfter(action, start, origin);
        if (action.RejectedAt is not null) {
            return Add(TimelineKind.Refused, start, free, limit, index);
        }

        if (action.Cancelled) {
            return Add(TimelineKind.CancelledCast, start, free, limit, index);
        }

        var time = Add(TimelineKind.Cast, start, start + action.CastTime, limit, index);
        var locked = time + action.LockOrDefault;
        if (!trailing && action.ChannelledUntil is { } channelled) {
            time = Add(TimelineKind.Cast, start, channelled - origin, limit, index);
        }

        if (action.LockedUntil is not null) {
            // As the game counted it: the lock up to its usual length, then lag.
            time = Add(TimelineKind.AnimationLock, time, Math.Min(locked, free), limit, index);
            return Add(TimelineKind.Lag, time, free, limit, index);
        }

        time = Add(TimelineKind.AnimationLock, time, locked, limit, index);
        return Add(TimelineKind.Lag, time, locked + (action.Response ?? 0), limit, index);
    }

    private double Add(TimelineKind kind, double start, double end, double limit, int action)
    {
        end = Math.Min(end, limit);
        if (end - start <= Epsilon) {
            return start;
        }

        segments.Add(new TimelineSegment(kind, start, end, action));
        return end;
    }

    /// <summary>Time with nothing going on: waiting for the GCD, then the delay (or, before downtime, too late).</summary>
    private void Idle(double from, double to)
    {
        if (to - from <= Epsilon) {
            Piece(TimelineKind.Waiting, from, to);
            return;
        }

        Piece(TimelineKind.Waiting, from, Math.Min(to, recastEnd));
        var ready = Math.Max(from, recastEnd);
        Piece(lateFrom <= Ready ? TimelineKind.Delay : TimelineKind.Waiting, ready, Math.Min(to, noTimeToCastFrom));
        Piece(TimelineKind.NoTimeToCast, Math.Max(ready, noTimeToCastFrom), to);
    }

    /// <summary>
    /// Adds idle time. A sliver too short to keep (the times are measured to a frame) goes to the stretch before it, so
    /// the timeline has no holes.
    /// </summary>
    private void Piece(TimelineKind kind, double start, double end)
    {
        if (end <= start) {
            return;
        }

        if (segments.Count == 0) {
            segments.Add(new TimelineSegment(kind, start, end));
            return;
        }

        var previous = segments[^1];
        if (end - start <= Epsilon) {
            if (previous.End < end && end - previous.End <= Epsilon) {
                segments[^1] = previous with { End = end };
            }

            return;
        }

        if (previous.End < start && start - previous.End <= Epsilon) {
            start = previous.End;
        }

        if (previous is { Action: -1 } && previous.Kind == kind && Math.Abs(previous.End - start) <= Epsilon) {
            segments[^1] = previous with { End = end };
            return;
        }

        segments.Add(new TimelineSegment(kind, start, end));
    }
}
