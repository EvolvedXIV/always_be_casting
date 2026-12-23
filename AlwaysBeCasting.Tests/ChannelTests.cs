using System;
using System.IO;
using System.Linq;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Reports;
using Xunit;

namespace AlwaysBeCasting.Tests;

/// <summary>
/// Flamethrower: a GCD that goes on until the player moves or uses anything else, 10 s at most. It counts as a cast for as
/// long as its buff is on them (the user's rule).
/// </summary>
public class ChannelTests
{
    private const uint Flamethrower = 7418;

    /// <summary>One frame of slack: the buff is seen once a frame.</summary>
    private const double Frame = 1.0 / 60 + 1e-6;

    /// <summary>Uses it at 0; its buff comes with the server's answer and is on the player until <paramref name="until"/>.</summary>
    private static TrackerSim Used(double until, double rtt = 0.05)
    {
        var sim = new TrackerSim(rtt);
        sim.ChannelBuff(rtt, until);
        sim.Gcd(0, id: Flamethrower);
        return sim;
    }

    [Fact]
    public void TheNextGcdIsDueWhenItsBuffIsGone()
    {
        // The player moved after 6.2 s, and the next GCD came 0.35 s later.
        var sim = Used(until: 6.2);
        sim.Gcd(6.55);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(6.2, gap.Expected, Frame);
        Assert.Equal(0.35, gap.Delay, Frame);
        Assert.Equal(6.2, gap.Leading!.ChannelTime, Frame);
        Assert.Equal(0, gap.Leading.CastTime);
        Assert.Equal(WeaveCategory.Pure, gap.Category);

        var step = Assert.Single(gap.SlowSteps(0.05));
        Assert.Equal(1, step.Action);
        Assert.Equal(0.35, step.Wait, Frame);
    }

    [Fact]
    public void UsingTheNextGcdEndsItWithNothingLost()
    {
        // The frames show the buff a little longer, until the server's answer: it isn't the next GCD's.
        var sim = Used(until: 5.05);
        sim.Gcd(5);
        sim.Gcd(7.5);

        Assert.Equal(2, sim.Tracker.Gaps.Count);
        Assert.Equal(5, sim.Tracker.Gaps[0].Expected, 6);
        Assert.Equal(0, sim.Tracker.Gaps[0].Delay, 6);
        Assert.Equal(5, sim.Tracker.Gaps[0].Leading!.ChannelTime, 6);
        Assert.Equal(2.5, sim.Tracker.Gaps[1].Expected, 6);
        Assert.Equal(0, sim.Tracker.Gaps[1].Delay, 6);
        Assert.Null(sim.Tracker.Gaps[1].Leading!.ChannelledUntil);
    }

    [Fact]
    public void EndedSoonTheRecastIsWaitedFor()
    {
        var sim = Used(until: 1);
        sim.Gcd(2.6);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(2.5, gap.Expected, 6);
        Assert.Equal(0.1, gap.Delay, 6);
        Assert.Equal(1, gap.Leading!.ChannelTime, Frame);
    }

    [Fact]
    public void AnOgcdEndsItAndMakesTheNextGcdWait()
    {
        var sim = Used(until: 5.05);
        sim.Ogcd(5);
        sim.Gcd(sim.FreeAt());

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(5, gap.Expected, 6);
        Assert.Equal(0.65, gap.Delay, 6);
        Assert.Equal(5.6, gap.WeaveTime, 6);
        Assert.Equal(WeaveCategory.OverWeaving, gap.Category);
        Assert.Equal(0.05, gap.Lag, Frame);
    }

    [Fact]
    public void WeavesInsideItsRecastStillFit()
    {
        // Cut short by the first weave: the two oGCDs fit before the GCD, as after any instant.
        var sim = Used(until: 0.75);
        sim.Ogcd(0.7);
        sim.OgcdWhenFree();
        sim.Gcd(2.5);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(WeaveCategory.Double, gap.Category);
        Assert.Equal(0, gap.Delay, 6);
    }

    [Fact]
    public void ABuffThatFlickersIsStillThere()
    {
        // Gone for a few frames while the server confirms it: the channel goes on.
        var sim = new TrackerSim(0.05);
        sim.ChannelBuff(0.05, 0.6);
        sim.ChannelBuff(0.7, 6.2);
        sim.Gcd(0, id: Flamethrower);
        sim.Gcd(6.55);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(6.2, gap.Expected, Frame);
        Assert.Equal(6.2, gap.Leading!.ChannelTime, Frame);
    }

    [Fact]
    public void TheBuffDecidesWhetherAnOgcdEndedIt()
    {
        // Still on well after the oGCD: that didn't end it, so the next GCD is due when the buff goes.
        var sim = Used(until: 8);
        sim.Ogcd(4);
        sim.Gcd(8.2);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(8, gap.Expected, Frame);
        Assert.Equal(0.2, gap.Delay, Frame);
        Assert.Equal(WeaveCategory.Single, gap.Category);
    }

    [Fact]
    public void WithoutItsBuffItIsAnInstant()
    {
        var sim = new TrackerSim(0.05);
        sim.Gcd(0, id: Flamethrower);
        sim.Gcd(4);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(2.5, gap.Expected, 6);
        Assert.Equal(1.5, gap.Delay, 6);
        Assert.Null(gap.Leading!.ChannelledUntil);
    }

    [Fact]
    public void ABuffWithNoChannelBehindItMeansNothing()
    {
        var sim = new TrackerSim(0.05);
        sim.ChannelBuff(0, 10);
        sim.Gcd(0);
        sim.Gcd(4);

        Assert.Equal(1.5, Assert.Single(sim.Tracker.Gaps).Delay, 6);
    }

    [Fact]
    public void DowntimeDuringItIsNoIdleTime()
    {
        // The boss leaves 4 s in and is back at 6 s, the player still at it until 10 s: the GCD due then came 0.1 s late.
        var sim = Used(until: 10);
        sim.Downtime(4, 6);
        sim.Gcd(10.1);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.True(gap.AfterDowntime);
        Assert.Equal(10.1 - 6, gap.Between, Frame);
        Assert.Equal(0.1, gap.Delay, Frame);
    }

    [Fact]
    public void EndedDuringDowntimeTheSecondToTargetCounts()
    {
        var sim = Used(until: 5);
        sim.Downtime(4, 6);
        sim.Gcd(7.2);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.True(gap.AfterDowntime);
        Assert.Equal(GcdTracker.ReturnGrace, gap.Expected, 6);
        Assert.Equal(0.2, gap.Delay, Frame);
    }

    [Fact]
    public void DyingEndsIt()
    {
        var sim = Used(until: 10);
        sim.Dead(3, 5);
        sim.Gcd(8);
        sim.Gcd(11);

        // No gap from before the death; the buff the frames still show isn't the new GCD's.
        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(8, gap.Time, 6);
        Assert.Equal(0.5, gap.Delay, 6);
    }

    [Fact]
    public void RefusedByTheServerItWasNoChannel()
    {
        var sim = new TrackerSim(0.05);
        sim.Gcd(0);
        sim.Use(2.5, Flamethrower, true, 2.5, 0, answer: false);
        sim.Advance(2.6);
        sim.Tracker.Rejected(2.6, 2, Flamethrower);
        sim.Gcd(3);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(0.5, gap.Delay, 6);
        Assert.True(gap.HasRefusedAction);
        Assert.All(gap.Actions, a => Assert.Null(a.ChannelledUntil));
    }

    [Fact]
    public void OnTheTimelineItIsACast()
    {
        var sim = Used(until: 6.2);
        sim.Gcd(6.55);
        sim.Advance(8);

        var timeline = Timeline.Of(sim.Tracker.Gaps[0]);
        Assert.Equal(
            [TimelineKind.Cast, TimelineKind.Delay, TimelineKind.AnimationLock, TimelineKind.Lag],
            timeline.Segments.Select(s => s.Kind));
        Assert.Equal(0, timeline.Segments[0].Start);
        Assert.Equal(6.2, timeline.Segments[0].End, Frame);
        Assert.Equal(timeline.Ready, timeline.Segments[0].End, 6);
        Assert.Equal(6.55, timeline.Segments[1].End, 6);
    }

    [Fact]
    public void EndedBeforeItsLockTheRestOfTheLockShows()
    {
        var sim = Used(until: 0.3);
        sim.Gcd(2.5);

        var segments = Timeline.Of(sim.Tracker.Gaps[0]).Segments;
        Assert.Equal(
            [TimelineKind.Cast, TimelineKind.AnimationLock, TimelineKind.Lag, TimelineKind.Waiting],
            segments.Take(4).Select(s => s.Kind));
        Assert.Equal(0.3, segments[0].End, Frame);
        Assert.Equal(0.6, segments[1].End, 6);
        Assert.Equal(0.65, segments[2].End, 6);
        Assert.Equal(2.5, segments[3].End, 6);
    }

    [Fact]
    public void AsTheNextGcdItIsTheInstantItWasUsedAs()
    {
        // How long it went on is its own row's: the row before ends with its lock and lag.
        var sim = new TrackerSim(0.05);
        sim.ChannelBuff(2.85, 9);
        sim.Gcd(0);
        sim.Gcd(2.8, id: Flamethrower);
        sim.Gcd(9);

        var timeline = Timeline.Of(sim.Tracker.Gaps[0]);
        Assert.DoesNotContain(timeline.Segments, s => s.Kind == TimelineKind.Cast);
        Assert.Equal(2.8 + 0.65, timeline.End, 6);
        Assert.Equal(TimelineKind.Cast, Timeline.Of(sim.Tracker.Gaps[1]).Segments[0].Kind);
        Assert.Equal(0, sim.Tracker.Gaps[1].Delay, 6);
    }

    [Fact]
    public void ItsTraceSaysWhenItEnded()
    {
        var sim = Used(until: 6.2);
        sim.Gcd(6.55);

        var trace = ActionTrace.Of(sim.Tracker.Gaps[0].Leading!);
        Assert.Equal([TraceKind.Used, TraceKind.Answered, TraceKind.Unlocked, TraceKind.ChannelEnded], trace.Select(e => e.Kind));
        Assert.Equal(6.2, trace[^1].Time, Frame);
    }

    [Fact]
    public void ReportsKeepIt()
    {
        var folder = Path.Combine(Path.GetTempPath(), "abc-tests-" + Guid.NewGuid().ToString("N"));
        try {
            var sim = Used(until: 6.2);
            sim.Gcd(6.55);
            var report = new FightReport { Id = FightReport.NewId(DateTime.UtcNow), StartedUtc = DateTime.UtcNow, Gaps = [.. sim.Tracker.Gaps] };
            new ReportStore(folder).Add(report);

            var read = new ReportStore(folder);
            read.Load();
            var gap = Assert.Single(Assert.Single(read.Recent).Report.Gaps);
            Assert.Equal(6.2, gap.Leading!.ChannelTime, Frame);
            Assert.Equal(report.Gaps[0].Expected, gap.Expected, 6);

            // Only where there is one: a report has thousands of actions.
            var json = Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories).Select(File.ReadAllText).Single();
            Assert.Equal(2, json.Split("\"ChannelledUntil\"").Length);
        }
        finally {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void RandomChannelsAreNeverLateWhileTheyLast()
    {
        for (var seed = 0; seed < 400; seed++) {
            var rng = new Random(seed);
            var sim = new TrackerSim(rtt: 0.02 + rng.NextDouble() * 0.2);
            var start = 2.5 + rng.NextDouble() * 0.3;
            var buffEnds = start + sim.Rtt + rng.NextDouble() * 10;
            var weave = rng.NextDouble() < 0.4 ? start + 0.9 + rng.NextDouble() * 9 : (double?)null;

            // The server takes the buff off when it hears of the oGCD.
            sim.ChannelBuff(start + sim.Rtt, Math.Min(buffEnds, (weave ?? buffEnds) + sim.Rtt));
            sim.Gcd(0);
            sim.Gcd(start, id: Flamethrower);
            if (weave is { } at) {
                sim.Ogcd(at);
            }

            var next = Math.Max(start + 2.5, (weave ?? start) + 1) + rng.NextDouble() * 9;
            sim.Gcd(next);
            sim.Advance(next + 2);

            var gap = sim.Tracker.Gaps[1];
            var ended = new[] { buffEnds, weave ?? double.PositiveInfinity, next }.Min();
            var due = Math.Max(start + 2.5, ended);
            Assert.True(Math.Abs(gap.Delay - Math.Max(0, next - due)) <= Frame, $"seed {seed}: {gap.Delay} for {next - due}");
            Assert.True(gap.Expected >= 2.5 - 1e-9 && gap.WeaveTime >= gap.Leading!.ChannelTime);
            var from = 0.0;
            foreach (var segment in Timeline.Of(gap).Segments) {
                Assert.Equal(from, segment.Start, 6);
                from = segment.End;
            }
        }
    }
}
