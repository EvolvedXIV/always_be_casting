using System;
using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;

namespace AlwaysBeCasting.Tests;

/// <summary>
/// Plays a fight into a <see cref="GcdTracker"/> the way the game would: a frame every 1/fps s with the animation
/// lock left, and the server answering each action <see cref="Rtt"/> after it was used (after the cast for a cast).
/// An instant action locks for 0.5 s until the answer, then for <see cref="ServerLock"/> from the answer on. A cast
/// doesn't lock while casting; its answer brings the caster tax.
/// </summary>
internal sealed class TrackerSim
{
    private readonly double dt;

    private readonly List<(double Time, ushort Sequence, double Lock, double LockFrom)> answers = [];
    private readonly List<(double Start, double End)> downtime = [];
    private readonly List<(double Start, double End)> dead = [];
    private readonly List<(double Start, double End)> channelBuff = [];
    private double frame;
    private double lockEnd;
    private ushort sequence;

    public TrackerSim(double rtt = 0.15, double serverLock = 0.6, double fps = 60)
    {
        dt = 1.0 / fps;
        Rtt = rtt;
        ServerLock = serverLock;
        Tracker = new GcdTracker(0);
        Tracker.Frame(0, 0, false, false);
    }

    public GcdTracker Tracker { get; }

    /// <summary>A lag meter fed the same actions, answers and frames, if set.</summary>
    public LagMeter? Meter { get; set; }

    /// <summary>Whether the meter is measuring (a tracked fight, or everywhere).</summary>
    public bool Measuring { get; set; } = true;

    public double Rtt { get; set; }

    public double ServerLock { get; set; }

    public double LockEnd => lockEnd;

    /// <summary>
    /// The lock from an answer is counted from the use, not from the answer (what NoClippy does): lag only holds the
    /// player when the answer comes after the lock would have ended.
    /// </summary>
    public bool Compensated { get; set; }

    /// <summary>How long before the client's cast bar ends the server answers a cast (0: Rtt after it).</summary>
    public double CastAnswerEarly { get; set; }

    public void Downtime(double start, double end) => downtime.Add((start, end));

    public void Dead(double start, double end) => dead.Add((start, end));

    /// <summary>The frames show the buff of a GCD that channels on the player.</summary>
    public void ChannelBuff(double start, double end) => channelBuff.Add((start, end));

    public ActionRecord Gcd(double time, double recast = 2.5, double cast = 0, uint id = 1) =>
        Use(time, id, true, recast, cast);

    public ActionRecord Ogcd(double time, uint id = 100) => Use(time, id, false, 0, 0);

    /// <summary>The next oGCD as soon as the lock allows.</summary>
    public ActionRecord OgcdWhenFree(uint id = 100) => Ogcd(FreeAt(), id);

    /// <summary>When the player can act again, playing the answers that change the lock.</summary>
    public double FreeAt()
    {
        while (true) {
            var end = lockEnd;
            var next = answers.Count == 0 ? double.PositiveInfinity : answers.Min(a => a.Time);
            if (next > end) {
                return end;
            }

            Advance(next);
        }
    }

    public ActionRecord Use(double time, uint id, bool gcd, double recast, double cast, bool answer = true)
    {
        Advance(time);
        var seq = ++sequence;
        var record = Tracker.ActionUsed(time, 1, id, gcd, seq, recast, cast);
        Meter?.ActionUsed(time, id, seq, cast, Measuring);
        if (cast > 0) {
            lockEnd = time;
            if (answer) {
                answers.Add((time + cast + Rtt - CastAnswerEarly, seq, GcdTracker.CasterTax, time + cast));
            }
        }
        else {
            lockEnd = time + 0.5;
            if (answer) {
                answers.Add((time + Rtt, seq, ServerLock, time));
            }
        }

        return record;
    }

    /// <summary>Plays frames and answers up to <paramref name="time"/>.</summary>
    public void Advance(double time)
    {
        while (true) {
            var nextFrame = frame + dt;
            var nextAnswer = answers.Count == 0 ? double.PositiveInfinity : answers.Min(a => a.Time);
            var next = Math.Min(nextFrame, nextAnswer);
            if (next > time) {
                return;
            }

            if (nextAnswer <= nextFrame) {
                var answer = answers.First(a => a.Time == nextAnswer);
                answers.Remove(answer);
                Tracker.Answered(answer.Time, answer.Sequence, answer.Lock);
                Meter?.Answered(answer.Time, answer.Sequence, answer.Lock);
                lockEnd = Compensated ? Math.Max(answer.Time, answer.LockFrom + answer.Lock) : answer.Time + answer.Lock;
            }
            else {
                frame = nextFrame;
                Tracker.Frame(
                    frame, Math.Max(0, lockEnd - frame), In(downtime, frame), In(dead, frame), channelBuff: In(channelBuff, frame));
                Meter?.Frame(frame, Math.Max(0, lockEnd - frame), Measuring);
            }
        }
    }

    /// <summary>Drops the answer still to come for the last action (a cancelled cast gets none).</summary>
    public void DropPendingAnswers() => answers.Clear();

    private static bool In(List<(double Start, double End)> ranges, double time) =>
        ranges.Any(r => time >= r.Start && time < r.End);
}
