using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;
using Xunit;

namespace AlwaysBeCasting.Tests;

public class TimelineTests
{
    private const int Digits = 6;

    private static ActionRecord Gcd(double time, double cast = 0, double? lockTime = null, double? response = null, double recast = 2.5) =>
        new() { Kind = 1, Id = 1, Gcd = true, Time = time, CastTime = cast, Lock = lockTime, Response = response, Recast = recast };

    private static ActionRecord Ogcd(double time, double? lockTime = 0.6, double? response = null) =>
        new() { Kind = 1, Id = 100, Time = time, Lock = lockTime, Response = response };

    private static void Expect(Timeline timeline, params (TimelineKind Kind, double Start, double End)[] expected)
    {
        Assert.Equal(expected.Select(e => e.Kind), timeline.Segments.Select(s => s.Kind));
        for (var i = 0; i < expected.Length; i++) {
            Assert.Equal(expected[i].Start, timeline.Segments[i].Start, Digits);
            Assert.Equal(expected[i].End, timeline.Segments[i].End, Digits);
        }
    }

    /// <summary>Every stretch starts where the one before ends, from 0 to the end.</summary>
    private static void AssertContinuous(Timeline timeline)
    {
        var at = 0.0;
        foreach (var segment in timeline.Segments) {
            Assert.Equal(at, segment.Start, Digits);
            Assert.True(segment.End > segment.Start);
            at = segment.End;
        }

        Assert.Equal(timeline.End, at, Digits);
    }

    [Fact]
    public void CastLockLagThenWaitingAndDelayUntilTheNextCast()
    {
        // A 1.44s cast with a 2.40s recast, answered 136 ms after the cast; the next cast 65 ms after the GCD was ready.
        var gap = new GapRecord
        {
            Time = 10, Between = 2.465, Expected = 2.40, Delay = 0.065,
            Actions = [Gcd(10, 1.44, 0.1, 0.136, 2.40), Gcd(12.465, 1.44, 0.1, 0.08, 2.40)],
        };

        var timeline = Timeline.Of(gap);

        Expect(timeline,
            (TimelineKind.Cast, 0, 1.44),
            (TimelineKind.AnimationLock, 1.44, 1.54),
            (TimelineKind.Lag, 1.54, 1.676),
            (TimelineKind.Waiting, 1.676, 2.40),
            (TimelineKind.Delay, 2.40, 2.465),
            (TimelineKind.Cast, 2.465, 3.905),
            (TimelineKind.AnimationLock, 3.905, 4.005),
            (TimelineKind.Lag, 4.005, 4.085));
        Assert.Equal(4.085, timeline.End, Digits);
        Assert.Equal(2.465, timeline.GapEnd, Digits);
        Assert.Equal(2.40, timeline.Ready, Digits);
        Assert.True(timeline.HasDelay);
        Assert.Equal(2.40, timeline.DelayStart, Digits);
        Assert.Equal(2.465, timeline.DelayEnd, Digits);
        Assert.Equal([new TimelineSlot(0, 0, 2.465), new TimelineSlot(1, 2.465, 4.085)], timeline.Slots);
        Assert.Equal(0, timeline.Segments[0].Action);
        Assert.Equal(-1, timeline.Segments[3].Action);
        Assert.Equal(1, timeline.Segments[5].Action);
    }

    [Fact]
    public void LocksAndLagPastTheGcdReadyAreInTheDelay()
    {
        // Three weaves after an instant GCD, each answered in 100 ms: the last lock and lag run 0.3s past the recast.
        var gap = new GapRecord
        {
            Time = 0, Between = 2.8, Expected = 2.5, Delay = 0.3,
            Actions = [Gcd(0, 0, 0.6, 0.1), Ogcd(0.7, 0.6, 0.1), Ogcd(1.4, 0.6, 0.1), Ogcd(2.1, 0.6, 0.1), Gcd(2.8, 0, 0.6, 0.1)],
        };

        var timeline = Timeline.Of(gap);

        Assert.DoesNotContain(timeline.Segments, s => s.Kind is TimelineKind.Waiting or TimelineKind.Delay);
        Assert.Equal(10, timeline.Segments.Count);
        Assert.Equal((TimelineKind.AnimationLock, 3), (timeline.Segments[6].Kind, timeline.Segments[6].Action));
        Assert.Equal(2.1, timeline.Segments[6].Start, Digits);
        Assert.Equal(2.7, timeline.Segments[6].End, Digits);
        Assert.Equal(2.8, timeline.Segments[7].End, Digits);
        Assert.Equal(2.5, timeline.DelayStart, Digits);
        Assert.Equal(2.8, timeline.DelayEnd, Digits);
        Assert.Equal(0.2, timeline.DelayOverlap(2.1, 2.7), Digits);
        Assert.Equal(0.1, timeline.DelayOverlap(2.7, 2.8), Digits);
        Assert.Equal(0, timeline.DelayOverlap(0.7, 1.3), Digits);
        AssertContinuous(timeline);
    }

    [Fact]
    public void BeforeDowntimeTheCastItNeededIsNotDelay()
    {
        // Ready at 2.40, downtime at 4.0, and a 1.44s cast had to start by 2.56.
        var gap = new GapRecord
        {
            Time = 0, Between = 4.0, Expected = 2.40, Delay = 0.16, BeforeDowntime = true, CastNeeded = 1.44,
            Actions = [Gcd(0, 1.44, 0.1, 0.08, 2.40)],
        };

        var timeline = Timeline.Of(gap);

        Expect(timeline,
            (TimelineKind.Cast, 0, 1.44),
            (TimelineKind.AnimationLock, 1.44, 1.54),
            (TimelineKind.Lag, 1.54, 1.62),
            (TimelineKind.Waiting, 1.62, 2.40),
            (TimelineKind.Delay, 2.40, 2.56),
            (TimelineKind.NoTimeToCast, 2.56, 4.0));
        Assert.Equal(4.0, timeline.End, Digits);
        Assert.Equal(2.56, timeline.DelayEnd, Digits);
        Assert.True(timeline.BeforeDowntime);
        Assert.Equal([new TimelineSlot(0, 0, 4.0)], timeline.Slots);
    }

    [Fact]
    public void DowntimeBeforeTheGcdWasReadyLeavesOnlyWaiting()
    {
        var gap = new GapRecord
        {
            Time = 0, Between = 1.5, Expected = 2.5, Delay = 0, BeforeDowntime = true,
            Actions = [Gcd(0, 0, 0.6, 0.05)],
            RangeFlags = [new RangeFlag { Time = 1.0, MessageId = 565 }],
        };

        var timeline = Timeline.Of(gap);

        Expect(timeline,
            (TimelineKind.AnimationLock, 0, 0.6),
            (TimelineKind.Lag, 0.6, 0.65),
            (TimelineKind.Waiting, 0.65, 1.5));
        Assert.False(timeline.HasDelay);
    }

    [Fact]
    public void AfterDowntimeTheTimeToTargetIsWaitingAndTheRestDelay()
    {
        // Could act again at 0; an oGCD at 0.3; the GCD could go at 0.5 and came at 1.2.
        var gap = new GapRecord
        {
            Time = 50, Between = 1.2, Expected = 0.5, Delay = 0.7, AfterDowntime = true,
            Actions = [Ogcd(50.3, 0.6, 0.05), Gcd(51.2, 0, 0.6, 0.05)],
        };

        var timeline = Timeline.Of(gap);

        Expect(timeline,
            (TimelineKind.Waiting, 0, 0.3),
            (TimelineKind.AnimationLock, 0.3, 0.9),
            (TimelineKind.Lag, 0.9, 0.95),
            (TimelineKind.Delay, 0.95, 1.2),
            (TimelineKind.AnimationLock, 1.2, 1.8),
            (TimelineKind.Lag, 1.8, 1.85));
        Assert.True(timeline.AfterDowntime);
        Assert.Equal(0.5, timeline.DelayStart, Digits);
        Assert.Equal(1.2, timeline.DelayEnd, Digits);
        Assert.Equal(0.3, timeline.Slots[0].Start, Digits);
    }

    [Fact]
    public void NoGcdBetweenDowntimesIsAllWaitingThenDelay()
    {
        var gap = new GapRecord { Time = 0, Between = 3.0, Expected = 0.5, Delay = 2.5, AfterDowntime = true, BeforeDowntime = true };

        var timeline = Timeline.Of(gap);

        Expect(timeline, (TimelineKind.Waiting, 0, 0.5), (TimelineKind.Delay, 0.5, 3.0));
        Assert.Empty(timeline.Slots);
    }

    [Theory]
    [InlineData(3.1, 3.1)] // stopped when the game said so
    [InlineData(null, 3.3)] // before 0.1.2.0: until the next action
    public void CancelledCastRunsUntilItStopped(double? cancelledAt, double stop)
    {
        var cancelled = Gcd(2.6, 1.5);
        cancelled.Cancelled = true;
        cancelled.CancelledAt = cancelledAt;
        var gap = new GapRecord
        {
            Time = 0, Between = 3.3, Expected = 2.5, Delay = 0.8,
            Actions = [Gcd(0, 0, 0.6, 0.05), cancelled, Gcd(3.3, 0, 0.6, 0.05)],
        };

        var timeline = Timeline.Of(gap);

        var segment = Assert.Single(timeline.Segments, s => s.Kind == TimelineKind.CancelledCast);
        Assert.Equal(2.6, segment.Start, Digits);
        Assert.Equal(stop, segment.End, Digits);
        Assert.Equal(1, segment.Action);
        Assert.DoesNotContain(timeline.Segments, s => s.Action == 1 && s.Kind != TimelineKind.CancelledCast);
        AssertContinuous(timeline);
    }

    [Fact]
    public void AnActionBeforeTheLastLockEndedCutsIt()
    {
        // Measured to a frame: the oGCD came 20 ms before the lock and lag would have ended.
        var gap = new GapRecord
        {
            Time = 0, Between = 2.5, Expected = 2.5, Delay = 0,
            Actions = [Gcd(0, 0, 0.6, 0.1), Ogcd(0.68, 0.6, 0.1), Gcd(2.5, 0, 0.6, 0.1)],
        };

        var timeline = Timeline.Of(gap);

        Assert.Equal(0.68, timeline.Segments[1].End, Digits);
        Assert.Equal(TimelineKind.Lag, timeline.Segments[1].Kind);
        Assert.Equal(0.68, timeline.Segments[2].Start, Digits);
        AssertContinuous(timeline);
    }

    [Fact]
    public void UnansweredActionsUseTheUsualLockAndNoLag()
    {
        var gap = new GapRecord
        {
            Time = 0, Between = 2.5, Expected = 2.5,
            Actions = [Gcd(0, 1.5), Ogcd(1.7, null), Gcd(2.5)],
        };

        var timeline = Timeline.Of(gap);

        Expect(timeline,
            (TimelineKind.Cast, 0, 1.5),
            (TimelineKind.AnimationLock, 1.5, 1.6), // caster tax
            (TimelineKind.Waiting, 1.6, 1.7),
            (TimelineKind.AnimationLock, 1.7, 2.3),
            (TimelineKind.Waiting, 2.3, 2.5),
            (TimelineKind.AnimationLock, 2.5, 3.1));
    }

    [Fact]
    public void TheMeasuredLockShowsTheLagThatHeldThePlayer()
    {
        // The game held the GCD 50 ms past its 600 ms lock though the server took 150 ms; the weave's answer was in time.
        var gcd = Gcd(0, 0, 0.6, 0.15);
        gcd.LockedUntil = 0.65;
        var weave = Ogcd(0.7, 0.6, 0.15);
        weave.LockedUntil = 1.3;
        var gap = new GapRecord { Time = 0, Between = 2.5, Expected = 2.5, Actions = [gcd, weave, Gcd(2.5, 0, 0.6, 0.05)] };

        var timeline = Timeline.Of(gap);

        Expect(timeline,
            (TimelineKind.AnimationLock, 0, 0.6),
            (TimelineKind.Lag, 0.6, 0.65),
            (TimelineKind.Waiting, 0.65, 0.7),
            (TimelineKind.AnimationLock, 0.7, 1.3),
            (TimelineKind.Waiting, 1.3, 2.5),
            (TimelineKind.AnimationLock, 2.5, 3.1),
            (TimelineKind.Lag, 3.1, 3.15)); // not measured: the response time
    }

    [Fact]
    public void ACastAnsweredBeforeItsEndHasNoLockAfterIt()
    {
        var cast = Gcd(0, 1.5, 0.1, 0);
        cast.AnsweredAt = 1.25;
        cast.LockedUntil = 1.35;
        var gap = new GapRecord { Time = 0, Between = 2.5, Expected = 2.5, Actions = [cast, Gcd(2.5, 0, 0.6, 0.05)] };

        var timeline = Timeline.Of(gap);

        Assert.Equal((TimelineKind.Cast, 0.0, 1.5), (timeline.Segments[0].Kind, timeline.Segments[0].Start, timeline.Segments[0].End));
        Assert.Equal(TimelineKind.Waiting, timeline.Segments[1].Kind);
        Assert.Equal(1.5, timeline.Segments[1].Start, Digits);
    }

    [Fact]
    public void GapsFromTheTrackerAreContinuous()
    {
        var sim = new TrackerSim(rtt: 0.12);
        sim.Gcd(0, recast: 2.41, cast: 1.44, id: 1);
        sim.Advance(1.44 + sim.Rtt);
        sim.OgcdWhenFree();
        sim.Gcd(2.9, recast: 2.41, id: 2);
        sim.OgcdWhenFree();
        sim.OgcdWhenFree();
        sim.OgcdWhenFree();
        sim.Gcd(sim.FreeAt() + 0.2, recast: 2.41, cast: 1.44, id: 3);
        sim.Advance(9);
        sim.Gcd(9, id: 4);

        Assert.Equal(3, sim.Tracker.Gaps.Count);
        foreach (var gap in sim.Tracker.Gaps) {
            var timeline = Timeline.Of(gap);
            AssertContinuous(timeline);
            Assert.Equal(gap.Between, timeline.GapEnd, Digits);
            Assert.Equal(gap.Actions.Count, timeline.Slots.Count);
            Assert.Equal(gap.Between, timeline.Slots[^1].Start, Digits); // the trailing GCD
            if (gap.Delay > 0) {
                Assert.Equal(gap.Between - gap.Expected, timeline.DelayEnd - timeline.DelayStart, Digits);
            }
        }
    }

    [Fact]
    public void RandomFightsGiveWholeTimelines()
    {
        var checkedGaps = 0;
        for (var seed = 0; seed < 300; seed++) {
            var rng = new System.Random(seed);
            var sim = new TrackerSim(rtt: 0.03 + rng.NextDouble() * 0.25);
            var downtime = 15 + rng.NextDouble() * 20;
            sim.Downtime(downtime, downtime + 1 + rng.NextDouble() * 5);
            var t = 0.0;
            for (var n = 0; n < 25; n++) {
                var recast = 2.3 + rng.NextDouble() * 0.3;
                var cast = rng.NextDouble() < 0.4 ? 1.3 + rng.NextDouble() * 0.6 : 0;
                if (cast > 0 && rng.NextDouble() < 0.15) {
                    sim.Use(t, 2, true, recast, cast, answer: false);
                    var stop = t + rng.NextDouble() * cast * 0.8;
                    sim.Advance(stop);
                    sim.Tracker.CastCancelled(stop);
                    t = stop + rng.NextDouble() * 0.5;
                    continue;
                }

                sim.Gcd(t, recast, cast, id: 1);
                if (cast > 0) {
                    sim.Advance(t + cast + sim.Rtt);
                }

                for (var w = rng.Next(0, 4); w > 0; w--) {
                    sim.OgcdWhenFree();
                }

                t = System.Math.Max(sim.FreeAt(), t + recast) + (rng.NextDouble() < 0.5 ? rng.NextDouble() * 0.6 : 0);
            }

            sim.Advance(t + 3);
            foreach (var gap in sim.Tracker.Gaps) {
                var timeline = Timeline.Of(gap);
                try {
                    AssertContinuous(timeline);
                }
                catch (Xunit.Sdk.XunitException e) {
                    throw new Xunit.Sdk.XunitException($"Seed {seed}, gap at {gap.Time:0.000}s: {e.Message}");
                }

                Assert.All(timeline.Segments, s => Assert.InRange(s.Action, -1, gap.Actions.Count - 1));
                Assert.Equal(gap.Actions.Count, timeline.Slots.Count);
                Assert.All(timeline.Slots, s => Assert.True(s.End >= s.Start));
                if (gap.BeforeDowntime) {
                    Assert.Equal(timeline.GapEnd, timeline.End, Digits);
                }
                else {
                    Assert.Equal(timeline.GapEnd, timeline.Slots[^1].Start, Digits);
                }

                if (timeline.HasDelay) {
                    Assert.InRange(timeline.DelayStart, 0, timeline.DelayEnd);
                    Assert.True(timeline.DelayEnd <= timeline.End + 1e-9);
                    var idleDelay = timeline.Segments.Where(s => s.Kind == TimelineKind.Delay).Sum(s => s.Duration);
                    Assert.True(idleDelay <= timeline.DelayEnd - timeline.DelayStart + 1e-6);
                }
                else {
                    Assert.DoesNotContain(timeline.Segments, s => s.Kind == TimelineKind.Delay);
                }

                checkedGaps++;
            }
        }

        Assert.True(checkedGaps > 3000);
    }

    [Fact]
    public void TheTrackerRecordsWhenACastWasCancelled()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        var cast = sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        sim.Advance(3.2);
        sim.Tracker.CastCancelled(3.2);
        sim.Gcd(3.5, id: 3);

        Assert.Equal(3.2, cast.CancelledAt!.Value, Digits);
        var timeline = Timeline.Of(Assert.Single(sim.Tracker.Gaps));
        var segment = Assert.Single(timeline.Segments, s => s.Kind == TimelineKind.CancelledCast);
        Assert.Equal(2.5, segment.Start, Digits);
        Assert.Equal(3.2, segment.End, Digits);
        Assert.Equal(TimelineKind.Delay, timeline.Segments.Single(s => s.Start >= 3.2 - 1e-9 && s.End <= 3.5 + 1e-9).Kind);
    }

    [Fact]
    public void AfterACancelledGcdWhoseRecastWentOnTheGcdIsWaitedFor()
    {
        // An instant for the game, a cast for the server, cancelled as the player moved: its recast went on until 4.79.
        var lost = Gcd(2.395, 1.437, recast: 2.395);
        lost.CastByServerOnly = true;
        lost.Cancelled = true;
        lost.CancelledAt = 3.4;
        var gap = new GapRecord
        {
            Time = 0, Between = 4.9, Expected = 2.395, Delay = 2.505,
            Actions = [Gcd(0, 1.437, 0.1, 0, 2.395), lost, Ogcd(3.764, 0.6, 0.05), Gcd(4.9, 1.437, 0.1, 0, 2.395)],
        };

        Expect(Timeline.Of(gap),
            (TimelineKind.Cast, 0, 1.437),
            (TimelineKind.AnimationLock, 1.437, 1.537),
            (TimelineKind.Waiting, 1.537, 2.395),
            (TimelineKind.CancelledCast, 2.395, 3.4),
            (TimelineKind.Waiting, 3.4, 3.764),
            (TimelineKind.AnimationLock, 3.764, 4.364),
            (TimelineKind.Lag, 4.364, 4.414),
            (TimelineKind.Waiting, 4.414, 4.79),
            (TimelineKind.Delay, 4.79, 4.9),
            (TimelineKind.Cast, 4.9, 6.337),
            (TimelineKind.AnimationLock, 6.337, 6.437));

        // The delay is still the whole of it, and the last 0.1 s the player's to save.
        Assert.Equal((2.395, 4.9), (Timeline.Of(gap).DelayStart, Timeline.Of(gap).DelayEnd));
        var step = Assert.Single(gap.SlowSteps(0.1));
        Assert.Equal((3, 0), (step.Action, step.ActionCount));
        Assert.Equal(0.11, step.Wait, Digits);

        // The game gives any other cancelled cast's GCD back.
        lost.CastByServerOnly = false;
        Assert.Contains(Timeline.Of(gap).Segments, s => s.Kind == TimelineKind.Delay && s.Start == 3.4);
    }

    [Fact]
    public void AnActionThatCancelledACastStopsIt()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        var cast = sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        sim.Gcd(3.0, id: 3);

        Assert.Equal(3.0, cast.CancelledAt!.Value, Digits);
    }

    [Fact]
    public void ReportsKeepTheCancelTime()
    {
        var gap = new GapRecord { Actions = [new ActionRecord { Cancelled = true, CancelledAt = 12.5, Time = 12 }] };
        var copy = gap.Clone();
        Assert.Equal(12.5, copy.Actions[0].CancelledAt);
        var json = System.Text.Json.JsonSerializer.Serialize(new List<GapRecord> { gap });
        var back = System.Text.Json.JsonSerializer.Deserialize<List<GapRecord>>(json)!;
        Assert.Equal(12.5, back[0].Actions[0].CancelledAt);
    }

    [Fact]
    public void ARefusedActionLastsUntilThePlayerCouldActAgain()
    {
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0);
        var weave = sim.Use(0.7, 100, false, 0, 0, answer: false);
        sim.Advance(0.75);
        sim.Tracker.Rejected(0.75, 2, 100);
        sim.Gcd(2.5);

        var timeline = Timeline.Of(Assert.Single(sim.Tracker.Gaps));
        var refused = Assert.Single(timeline.Segments, s => s.Kind == TimelineKind.Refused);
        Assert.Equal(0.7, refused.Start, 3);
        Assert.Equal(weave.LockedUntil!.Value, refused.End, 3); // the game's 0.5s lock outlasted the refusal
        AssertContinuous(timeline);
    }

    [Fact]
    public void AGcdTimerTheServerRestartedIsWaitingUntilTheGcdReady()
    {
        // Hyosho Ranryu (1.5 s): the server restarted its recast 85 ms after the use, and the next GCD came 15 ms after.
        var gap = new GapRecord
        {
            Time = 3, Between = 1.6, Expected = 1.585, Delay = 0.015, RecastLag = 0.085, RecastRestart = 0.085,
            Actions = [Gcd(3, 0, 0.6, 0.085, 1.5), Gcd(4.6, 0, 0.6, 0.05, 2.1)],
        };

        var timeline = Timeline.Of(gap);

        Expect(timeline,
            (TimelineKind.AnimationLock, 0, 0.6),
            (TimelineKind.Lag, 0.6, 0.685),
            (TimelineKind.Waiting, 0.685, 1.585),
            (TimelineKind.Delay, 1.585, 1.6),
            (TimelineKind.AnimationLock, 1.6, 2.2),
            (TimelineKind.Lag, 2.2, 2.25));
        Assert.Equal(1.585, timeline.Ready, Digits);
        Assert.Equal(1.585, timeline.DelayStart, Digits);
        AssertContinuous(timeline);
    }
}
