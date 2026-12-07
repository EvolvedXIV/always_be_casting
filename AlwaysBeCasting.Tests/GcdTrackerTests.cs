using System;
using System.Linq;
using AlwaysBeCasting.Analysis;
using Xunit;

namespace AlwaysBeCasting.Tests;

public class GcdTrackerTests
{
    // One frame of slack: the tracker sees the game once a frame.
    private const double FrameTolerance = 0.02;

    [Fact]
    public void GcdRightOnTimeLosesNothing()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        sim.Gcd(2.5);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(2.5, gap.Between, 6);
        Assert.Equal(2.5, gap.Expected, 6);
        Assert.Equal(0, gap.Delay, 6);
        Assert.Equal(WeaveCategory.Pure, gap.Category);
        Assert.False(gap.IsMiss(0.05));
    }

    [Fact]
    public void IdleTimeIsLostEvenWithLag()
    {
        var sim = new TrackerSim(rtt: 0.15);
        sim.Gcd(0);
        sim.Gcd(3.0);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(0.5, gap.Delay, 6);
        Assert.Equal(0, gap.Clipping, 6);
        Assert.Equal(0, gap.Lag, 6);
        Assert.Equal(0.5, gap.DelayWithoutLag, 6);
        Assert.True(gap.IsMiss(0.05));
        Assert.False(gap.LateOnlyFromLag(0.05));
        Assert.Equal(WeaveCategory.Pure, gap.Category);
    }

    [Fact]
    public void DoubleWeaveThatFitsLosesNothing()
    {
        var sim = new TrackerSim(rtt: 0.1);
        sim.Gcd(0);
        sim.OgcdWhenFree();
        sim.OgcdWhenFree();
        sim.Gcd(2.5);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(WeaveCategory.Double, gap.Category);
        Assert.Equal(2, gap.Weaves);
        Assert.Equal(0, gap.Delay, 6);
        Assert.Equal(1.8, gap.WeaveTime, 6);
        Assert.False(gap.IsOverWoven);
    }

    [Fact]
    public void TripleWeaveClippedByLagIsLateOnlyFromLag()
    {
        // 4 locks of 0.6 s fit a 2.5 s GCD at no ping; at 150 ms each takes 0.75 s and the GCD is 0.5 s late.
        var sim = new TrackerSim(rtt: 0.15);
        sim.Gcd(0);
        sim.OgcdWhenFree();
        sim.OgcdWhenFree();
        sim.OgcdWhenFree();
        sim.Gcd(sim.FreeAt());

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(WeaveCategory.Multi, gap.Category);
        Assert.False(gap.IsOverWoven);
        Assert.Equal(0.5, gap.Delay, 6);
        Assert.Equal(0.5, gap.Clipping, FrameTolerance);
        Assert.Equal(0.5, gap.Lag, FrameTolerance);
        Assert.Equal(0, gap.DelayWithoutLag, FrameTolerance);
        Assert.True(gap.IsMiss(0.05));
        Assert.True(gap.LateOnlyFromLag(0.05));
    }

    [Fact]
    public void FourWeavesAreOverWeavingAndKeepTheClipThatHappensWithoutLag()
    {
        // 5 locks of 0.6 s are 0.5 s too long even at no ping; at 150 ms the GCD is 1.25 s late.
        var sim = new TrackerSim(rtt: 0.15);
        sim.Gcd(0);
        for (var i = 0; i < 4; i++) {
            sim.OgcdWhenFree();
        }

        sim.Gcd(sim.FreeAt());

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(WeaveCategory.OverWeaving, gap.Category);
        Assert.Equal(3.0, gap.WeaveTime, 6);
        Assert.Equal(1.25, gap.Delay, 6);
        Assert.Equal(1.25, gap.Clipping, FrameTolerance);
        Assert.Equal(0.75, gap.Lag, FrameTolerance);
        Assert.Equal(0.5, gap.DelayWithoutLag, FrameTolerance);
        Assert.True(gap.IsMiss(0.05));
        Assert.False(gap.LateOnlyFromLag(0.05));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(57)]
    [InlineData(144)]
    public void ClippingAndLagHoldAtAnyFrameRate(double fps)
    {
        var sim = new TrackerSim(rtt: 0.137, fps: fps);
        sim.Gcd(0.003);
        for (var i = 0; i < 4; i++) {
            sim.OgcdWhenFree();
        }

        sim.Gcd(sim.FreeAt());

        // 5 locks of 0.737 s from 0.003: the GCD comes at 3.688, 1.185 s after it was ready; 0.685 s is lag.
        var gap = Assert.Single(sim.Tracker.Gaps);
        var frame = 1.0 / fps;
        Assert.Equal(1.185, gap.Delay, 6);
        Assert.Equal(1.185, gap.Clipping, frame + 1e-6);
        Assert.Equal(0.685, gap.Lag, frame + 1e-6);
        Assert.Equal(0.5, gap.DelayWithoutLag, frame + 1e-6);
    }

    [Fact]
    public void FourWeavesThatFitALongGcdAreMulti()
    {
        // A 4 s GCD (Six-sided Star): 5 locks of 0.6 s fit.
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0, recast: 4.0);
        for (var i = 0; i < 4; i++) {
            sim.OgcdWhenFree();
        }

        sim.Gcd(4.0);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(4, gap.Weaves);
        Assert.Equal(WeaveCategory.Multi, gap.Category);
        Assert.Equal(0, gap.Delay, 6);
    }

    [Theory]
    [InlineData(1.5, WeaveCategory.OverWeaving)] // 1.5 cast + 0.1 tax + 2 locks of 0.6 = 2.8 > 2.5
    [InlineData(0, WeaveCategory.Double)] // instant (Swiftcast, Lightspeed): 3 locks of 0.6 = 1.8
    public void TwoWeavesFitAfterAnInstantCastButNotAfterAHardcast(double cast, WeaveCategory expected)
    {
        var sim = new TrackerSim(rtt: 0.1);
        sim.Gcd(0, cast: cast);
        if (cast > 0) {
            sim.Advance(cast + sim.Rtt); // nothing can be used before the cast is done and answered
        }

        sim.OgcdWhenFree();
        sim.OgcdWhenFree();
        sim.Gcd(Math.Max(2.5, sim.FreeAt()));

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(2, gap.Weaves);
        Assert.Equal(expected, gap.Category);
        Assert.Equal(cast > 0 ? 0.1 : 0.6, gap.Actions[0].Lock!.Value, 6);
        if (cast > 0) {
            // 1.5 + 0.1 (answered at 1.6, free at 1.7), weaves at 1.7 and 2.4: the GCD at 3.1.
            Assert.Equal(0.6, gap.Delay, 6);
        }
        else {
            Assert.Equal(0, gap.Delay, 6);
        }
    }

    [Fact]
    public void TripleWeaveOnAFastGcdIsOverWeaving()
    {
        // 4 locks of 0.6 s don't fit a 2.12 s GCD.
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0, recast: 2.12);
        for (var i = 0; i < 3; i++) {
            sim.OgcdWhenFree();
        }

        sim.Gcd(sim.FreeAt(), recast: 2.12);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(WeaveCategory.OverWeaving, gap.Category);
        Assert.Equal(2.4, gap.WeaveTime, 6);
    }

    [Fact]
    public void ShorterLocksFromTheServerLeaveMoreRoom()
    {
        // The same triple weave on a 2.12 s GCD fits when every lock is 0.5 s.
        var sim = new TrackerSim(rtt: 0.02, serverLock: 0.5);
        sim.Gcd(0, recast: 2.12);
        for (var i = 0; i < 3; i++) {
            sim.OgcdWhenFree();
        }

        sim.Gcd(2.12, recast: 2.12);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(2.0, gap.WeaveTime, 6);
        Assert.Equal(WeaveCategory.Multi, gap.Category);
    }

    [Fact]
    public void UnansweredActionsUseTheUsualLock()
    {
        var sim = new TrackerSim(rtt: 0.05);
        sim.Use(0, 1, true, 2.5, 0, answer: false);
        sim.Use(0.6, 100, false, 0, 0, answer: false);
        sim.Use(1.2, 100, false, 0, 0, answer: false);
        sim.Use(2.5, 1, true, 2.5, 1.0, answer: false);
        sim.Gcd(5.0);

        Assert.Equal(2, sim.Tracker.Gaps.Count);
        var first = sim.Tracker.Gaps[0];
        Assert.Null(first.Actions[1].Lock);
        Assert.Equal(1.8, first.WeaveTime, 6); // 3 × 0.6
        var cast = sim.Tracker.Gaps[1].Actions[0];
        Assert.Equal(GcdTracker.CasterTax, cast.LockOrDefault, 6);
    }

    [Fact]
    public void WeavingAfterTheGcdIsReadyOnlyForgivesThatWeavesLag()
    {
        var sim = new TrackerSim(rtt: 0.15);
        sim.Gcd(0);
        sim.Ogcd(2.6);
        sim.Gcd(sim.FreeAt()); // 2.6 + 0.15 + 0.6 = 3.35

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(3.35, gap.Between, 6);
        Assert.Equal(0.85, gap.Delay, 6);
        Assert.Equal(0.75, gap.Clipping, FrameTolerance);
        Assert.Equal(0.15, gap.Lag, FrameTolerance);
        Assert.Equal(0.70, gap.DelayWithoutLag, FrameTolerance);
        Assert.Equal(WeaveCategory.Single, gap.Category);
    }

    [Fact]
    public void LagAbsorbedByIdleTimeIsNotForgiven()
    {
        // The GCD's own answer came long before the weave: idling in between, then a late weave.
        var sim = new TrackerSim(rtt: 0.3);
        sim.Gcd(0);
        sim.Ogcd(2.0);
        sim.Gcd(sim.FreeAt()); // 2.0 + 0.3 + 0.6 = 2.9

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(0.4, gap.Delay, 6);
        Assert.Equal(0.4, gap.Clipping, FrameTolerance);
        Assert.Equal(0.3, gap.Lag, FrameTolerance); // only the weave's 0.3 s, not the GCD's
        Assert.Equal(0.1, gap.DelayWithoutLag, FrameTolerance);
    }

    [Fact]
    public void CastAsLongAsTheGcdAddsCasterTax()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, recast: 2.5, cast: 2.5);
        sim.Gcd(2.8, recast: 2.5, cast: 2.5);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(2.6, gap.Expected, 6);
        Assert.Equal(0.2, gap.Delay, 6);
    }

    [Fact]
    public void ShortCastUsesTheRecast()
    {
        Assert.Equal(2.5, GcdTracker.Expected(2.5, 1.5), 6);
        Assert.Equal(2.6, GcdTracker.Expected(2.5, 2.5), 6);
        Assert.Equal(3.6, GcdTracker.Expected(2.5, 3.5), 6);
        Assert.Equal(2.5, GcdTracker.Expected(2.5, 0), 6);
    }

    [Fact]
    public void MissingRecastFallsBackToTheLastOne()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, recast: 2.0);
        sim.Gcd(2.0, recast: 0);
        sim.Gcd(4.5, recast: 2.0);

        Assert.Equal(2, sim.Tracker.Gaps.Count);
        Assert.Equal(2.0, sim.Tracker.Gaps[1].Expected, 6);
        Assert.Equal(0.5, sim.Tracker.Gaps[1].Delay, 6);
    }

    [Fact]
    public void CancelledCastWithdrawsItsGapAndTheGapGoesOn()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        var cast = sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        Assert.Single(sim.Tracker.Gaps);
        var versionBefore = sim.Tracker.Version;

        sim.Advance(3.2);
        sim.Tracker.CastCancelled(3.2);

        Assert.Empty(sim.Tracker.Gaps);
        Assert.True(cast.Cancelled);
        Assert.True(sim.Tracker.Version > versionBefore);
        Assert.Equal(1, sim.Tracker.GcdCount);

        sim.Gcd(3.5, id: 3);
        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(3.5, gap.Between, 6);
        Assert.Equal(1.0, gap.Delay, 6);
        Assert.Equal(new uint[] { 1, 2, 3 }, gap.Actions.Select(a => a.Id));
        Assert.True(gap.HasCancelledCast);
        Assert.Equal(WeaveCategory.Pure, gap.Category);
        Assert.Equal(2, sim.Tracker.GcdCount);
    }

    [Fact]
    public void ActionDuringACastMeansTheCastWasCancelled()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        sim.Gcd(3.0, id: 3); // the cast would have ended at 4.5

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(0.5, gap.Delay, 6);
        Assert.True(gap.Actions[1].Cancelled);
    }

    [Fact]
    public void AnsweredCastCannotBeCancelled()
    {
        var sim = new TrackerSim(rtt: 0.1);
        sim.Gcd(0, id: 1);
        sim.Gcd(2.5, cast: 1.5, id: 2);
        sim.Advance(4.2); // answered at 4.1
        sim.Tracker.CastCancelled(4.2);

        Assert.Single(sim.Tracker.Gaps);
        Assert.False(sim.Tracker.Gaps[0].Actions[1].Cancelled);
    }

    [Fact]
    public void CancelSignalAtTheCastsEndIsIgnored()
    {
        // A long frame at the end of a cast looks like the cast stopping early; it had completed.
        var sim = new TrackerSim(rtt: 0.5);
        sim.Gcd(0, id: 1);
        sim.Gcd(2.5, cast: 2.0, id: 2);
        sim.Advance(4.45);
        sim.Tracker.CastCancelled(4.45);

        Assert.Single(sim.Tracker.Gaps);
        Assert.False(sim.Tracker.Gaps[0].Actions[1].Cancelled);
        Assert.Equal(2, sim.Tracker.GcdCount);
    }

    [Fact]
    public void CancelledFirstCastStartsNoChain()
    {
        var sim = new TrackerSim();
        sim.Use(0, 1, true, 2.5, 2.0, answer: false);
        sim.Advance(0.5);
        sim.Tracker.CastCancelled(0.5);
        sim.Gcd(1.0);
        sim.Gcd(3.5);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(1.0, gap.Time, 6);
        Assert.Equal(0, gap.Delay, 6);
    }

    [Fact]
    public void DeathStartsTheChainAgain()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        sim.Dead(1.0, 2.0);
        sim.Gcd(5.0);
        sim.Gcd(7.5);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(5.0, gap.Time, 6);
        Assert.Equal(0, gap.Delay, 6);
    }

    [Fact]
    public void DowntimeAfterTheGcdIsReadyIsLeftOut()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        sim.Downtime(1.0, 8.0);
        sim.Gcd(10.0);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(5.5, gap.Downtime, FrameTolerance);
        Assert.Equal(2.0, gap.Delay, FrameTolerance);
    }

    [Fact]
    public void DowntimeBeforeTheGcdIsReadyChangesNothing()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        sim.Downtime(0.5, 2.0);
        sim.Gcd(3.0);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(0, gap.Downtime, 6);
        Assert.Equal(0.5, gap.Delay, 6);
    }

    [Fact]
    public void RangeRefusalFlagsTheOpenGapEvenWhenItIsNoMiss()
    {
        var sim = new TrackerSim();
        sim.Tracker.RangeRefused(0, 565); // before the first GCD: nothing to flag
        sim.Gcd(0);
        sim.Advance(2.45);
        sim.Tracker.RangeRefused(2.45, 566);
        sim.Gcd(2.5);

        var gap = Assert.Single(sim.Tracker.Gaps);
        var flag = Assert.Single(gap.RangeFlags);
        Assert.Equal(566u, flag.MessageId);
        Assert.Equal(2.45, flag.Time, 6);
        Assert.False(gap.IsMiss(0.05));
        Assert.True(gap.IsListed(0.05));
    }

    [Fact]
    public void RangeCancelBeforeTheCancelStaysWithTheReopenedGap()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        sim.Advance(3.0);
        sim.Tracker.RangeRefused(3.0, 543);
        sim.Tracker.CastCancelled(3.0);
        sim.Gcd(3.6);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(543u, Assert.Single(gap.RangeFlags).MessageId);
    }

    [Fact]
    public void LateAnswerUpdatesTheClosedGap()
    {
        var sim = new TrackerSim(rtt: 0.15);
        sim.Use(0, 1, true, 2.5, 0, answer: false); // sequence 1, answered below
        for (var i = 0; i < 4; i++) {
            sim.OgcdWhenFree();
        }

        sim.Gcd(sim.FreeAt());
        var gap = Assert.Single(sim.Tracker.Gaps);
        var lostBefore = gap.DelayWithoutLag;
        var version = sim.Tracker.Version;

        sim.Advance(3.8);
        sim.Tracker.Answered(3.8, 1, 0.6);

        Assert.True(sim.Tracker.Version > version);
        Assert.True(gap.DelayWithoutLag < lostBefore - 0.1);
        Assert.Equal(0.6, gap.Actions[0].Lock!.Value, 6);
        sim.Tracker.Answered(3.9, 0); // sequence 0: never matched
    }

    [Fact]
    public void ResponseTimesAreMeasuredFromTheWaitStart()
    {
        var sim = new TrackerSim(rtt: 0.2);
        var instant = sim.Gcd(0);
        var cast = sim.Gcd(2.5, cast: 1.5);
        sim.Advance(5);

        Assert.Equal(0.2, instant.Response!.Value, 6);
        Assert.Equal(0.2, cast.Response!.Value, 6);
    }

    [Fact]
    public void GcdCountLeavesOutCancelledCasts()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        sim.Ogcd(1);
        sim.Gcd(2.5);
        sim.Gcd(5.0);
        Assert.Equal(3, sim.Tracker.GcdCount);
        Assert.Equal(2, sim.Tracker.Gaps.Count);
    }
}
