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
        Assert.Equal(0.5, gap.PlayerDelay, 6);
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
        Assert.Equal(0, gap.PlayerDelay, FrameTolerance);
        Assert.True(gap.IsMiss(0.05));
        Assert.True(gap.LateOnlyFromLag(0.05));
    }

    [Fact]
    public void AWeaveTooLateToFitIsThePlayersNotTheLags()
    {
        // The user's Viper log: Hindsting Strike (154 ms answer), Death Rattle 832 ms after its lock let them act
        // (121 ms answer), then Uncoiled Fury 97 ms after Death Rattle's.
        var sim = new TrackerSim(rtt: 0.154);
        sim.Gcd(0, recast: 2.125);
        sim.Rtt = 0.121;
        sim.Ogcd(1.586);
        sim.Rtt = 0.051;
        sim.Gcd(2.404, recast: 2.975);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(0.279, gap.Delay, 6);
        Assert.Equal(0.182, gap.Clipping, FrameTolerance);
        Assert.Equal(0.121, gap.Lag, FrameTolerance);
        Assert.Equal(0.158, gap.PlayerDelay, FrameTolerance);

        // Without its lag it's within the 200 ms the filter set, but at the 50 ms margin from the settings the player was
        // slow: Death Rattle, with its 600 ms lock and the row's 138 ms average lag, ends 199 ms after the GCD ready; and
        // Uncoiled Fury came 97 ms after they could use it.
        Assert.True(gap.IsMiss(0.2));
        Assert.False(gap.LateOnlyFromLag(0.2, stepMargin: 0.05));
        var steps = gap.SlowSteps(0.05);
        Assert.Equal(2, steps.Count);
        Assert.Equal((1, 1), (steps[0].Action, steps[0].ActionCount));
        Assert.Equal(0.832, steps[0].Wait, FrameTolerance);
        Assert.Equal(0.1985, steps[0].PastReady, FrameTolerance);
        Assert.Equal((2, 0), (steps[1].Action, steps[1].ActionCount));
        Assert.Equal(0.097, steps[1].Wait, FrameTolerance);

        var view = new GapFilter(0.2, StepMargin: 0.05);
        Assert.Equal(GapFlags.None, view.FlagsOf(gap));
        Assert.Equal(0, view.Totals([gap]).LagOnlyCount);

        // With a 250 ms margin in the settings both waits would be fine: Death Rattle would still fit.
        Assert.True(gap.LateOnlyFromLag(0.25));
        Assert.Equal(1, new GapFilter(0.25).Totals([gap]).LagOnlyCount);
    }

    [Fact]
    public void WaitingIsFineWhenTheWeaveStillFits()
    {
        // The player waits 0.75 s after the GCD's lock, then weaves an oGCD whose answer takes 480 ms: with its lock and
        // the row's average lag (315 ms) it would have ended 135 ms before the GCD ready, so the clip is the lag's.
        var sim = new TrackerSim(rtt: 0.15);
        sim.Gcd(0);
        sim.Rtt = 0.48;
        sim.Ogcd(1.5);
        sim.Gcd(sim.FreeAt());

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(0.08, gap.Delay, 6);
        Assert.Equal(0.08, gap.Lag, FrameTolerance);
        Assert.Empty(gap.SlowSteps(0.05));
        Assert.True(gap.LateOnlyFromLag(0.05));
    }

    [Fact]
    public void WaitingBeforeWeavesThatNoLongerFitIsThePlayers()
    {
        // The player waits 0.4 s after the GCD's lock, then double weaves at once: the two oGCDs, each 0.75 s with its lock
        // and the usual 150 ms lag, end 0.15 s after the GCD ready.
        var sim = new TrackerSim(rtt: 0.15);
        sim.Gcd(0);
        sim.Ogcd(1.15);
        sim.OgcdWhenFree();
        sim.Gcd(sim.FreeAt());

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(0.15, gap.Delay, 6);
        var step = Assert.Single(gap.SlowSteps(0.05));
        Assert.Equal((1, 2), (step.Action, step.ActionCount));
        Assert.Equal(0.4, step.Wait, FrameTolerance);
        Assert.Equal(0.15, step.PastReady, FrameTolerance);
        Assert.False(gap.LateOnlyFromLag(0.05));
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
        Assert.Equal(0.5, gap.PlayerDelay, FrameTolerance);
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
        Assert.Equal(0.5, gap.PlayerDelay, frame + 1e-6);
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
        Assert.Equal(0.70, gap.PlayerDelay, FrameTolerance);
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
        Assert.Equal(0.1, gap.PlayerDelay, FrameTolerance);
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
    public void ALookAwayFlagsTheGapItGoesOffIn()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        sim.Advance(2.0);
        sim.Tracker.LookAway(2.0, 500);
        sim.Gcd(4.0, id: 2);
        sim.Gcd(6.5, id: 3);

        Assert.Equal(2, sim.Tracker.Gaps.Count);
        var flag = Assert.Single(sim.Tracker.Gaps[0].LookAways);
        Assert.Equal((2.0, 500u), (flag.Time, flag.ActionId));
        Assert.True(sim.Tracker.Gaps[0].LookAwayForgiven(0.1)); // 1.5 s late: within a GCD and the margin
        Assert.Empty(sim.Tracker.Gaps[1].LookAways);
    }

    [Fact]
    public void ALookAwaySeenAfterItsGapClosedStillFlagsIt()
    {
        // Its cast's end, seen a moment after the next GCD.
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        sim.Gcd(3.0, id: 2);
        sim.Advance(3.4);
        var version = sim.Tracker.Version;
        sim.Tracker.LookAway(2.9, 500);

        Assert.Equal(2.9, Assert.Single(sim.Tracker.Gaps[0].LookAways).Time, 6);
        Assert.True(sim.Tracker.Version > version);

        // The gap open from 3.0 didn't take it.
        sim.Gcd(5.5, id: 3);
        Assert.Empty(sim.Tracker.Gaps[1].LookAways);
    }

    [Fact]
    public void TheSameLookAwaySeenTwiceIsOne()
    {
        // From its cast's end and from its effect, or cast by two enemies at once.
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        sim.Tracker.LookAway(2.0, 500, "Death Shriek");
        sim.Tracker.LookAway(2.3, 500);
        sim.Tracker.LookAway(2.3, 501);
        sim.Tracker.LookAway(6.0, 500); // the next one
        sim.Gcd(7.0, id: 2);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal([(2.0, 500u), (2.3, 501u), (6.0, 500u)], gap.LookAways.Select(l => (l.Time, l.ActionId)));
        Assert.Equal("Death Shriek", gap.LookAways[0].Name);
        Assert.Equal("Death Shriek", gap.Clone().LookAways[0].Name);
    }

    [Fact]
    public void ALookAwayStaysWithTheGapWhenTheGcdAfterItIsCancelled()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        sim.Tracker.LookAway(2.2, 500);
        sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        Assert.Single(Assert.Single(sim.Tracker.Gaps).LookAways);

        sim.Advance(3.2);
        sim.Tracker.CastCancelled(3.2);
        sim.Gcd(3.5, id: 3);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(3.5, gap.Between, 6);
        Assert.Equal(2.2, Assert.Single(gap.LookAways).Time, 6);
    }

    [Fact]
    public void ALookAwayDuringDowntimeFlagsNoGap()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        sim.Downtime(1.0, 10.0);
        sim.Advance(5.0);
        sim.Tracker.LookAway(5.0, 500);
        sim.Gcd(10.5, id: 2);

        Assert.NotEmpty(sim.Tracker.Gaps);
        Assert.All(sim.Tracker.Gaps, g => Assert.Empty(g.LookAways));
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
    public void WaitingBeforeDowntimeIsLateAndTheGapStopsThere()
    {
        // A 2.41s GCD, then 4s until the boss can't be targeted: 1.59s late. The gap ends at the downtime.
        var sim = new TrackerSim();
        sim.Gcd(0, recast: 2.41, id: 1);
        sim.Downtime(4.0, 24.0);
        sim.Gcd(24.3, recast: 2.41, id: 2);

        var before = Assert.Single(sim.Tracker.Gaps, g => g.BeforeDowntime);
        Assert.Equal(1.59, before.Delay, FrameTolerance);
        Assert.Equal(4.0, before.Between, FrameTolerance);
        Assert.Equal(2.41, before.Expected, 6);
        Assert.False(before.AfterDowntime);
        Assert.Equal(new uint[] { 1 }, before.Actions.Select(a => a.Id)); // no GCD closes it
        Assert.Equal(WeaveCategory.Pure, before.Category);

        // Back within a second of the boss: on time. Nothing measures across the downtime.
        var after = Assert.Single(sim.Tracker.Gaps, g => g.AfterDowntime);
        Assert.Equal(0, after.Delay, 6);
        Assert.Equal(new uint[] { 2 }, after.Actions.Select(a => a.Id));
        Assert.All(sim.Tracker.Gaps, g => Assert.True(g.Between < 5));
        Assert.Equal(20.0, sim.Tracker.Downtime, FrameTolerance);
    }

    [Fact]
    public void SlowAfterDowntimeIsLateBeyondASecond()
    {
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        sim.Downtime(1.0, 10.0);
        sim.Gcd(11.7, id: 2);

        // The GCD wasn't ready when the downtime started: no gap before it. A second to target and start (the user's).
        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.True(gap.AfterDowntime);
        Assert.False(gap.BeforeDowntime);
        Assert.Equal(10.0, gap.Time, FrameTolerance);
        Assert.Equal(1.0, gap.Expected, FrameTolerance);
        Assert.Equal(1.0, gap.ReturnGrace, 9);
        Assert.Equal(1.7, gap.Between, FrameTolerance);
        Assert.Equal(0.7, gap.Delay, FrameTolerance);
        Assert.Null(gap.Leading);
        Assert.True(gap.IsMiss(0.1));
    }

    [Fact]
    public void AfterAShortDowntimeTheRecastStillCounts()
    {
        // Stunned from 0.5 to 0.8: the GCD is ready at 2.5 as before, and a weave after the stun fits.
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0, id: 1);
        sim.Downtime(0.5, 0.8);
        sim.Ogcd(1.0);
        sim.Gcd(2.5, id: 2);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.True(gap.AfterDowntime);
        Assert.Equal(2.5, gap.Time + gap.Expected, FrameTolerance);
        Assert.Equal(0, gap.Delay, 6);
        Assert.Equal(1, gap.Weaves);
        Assert.Equal(WeaveCategory.Single, gap.Category);
    }

    [Fact]
    public void WeavingBeforeTheFirstGcdAfterDowntimeIsOverWeaving()
    {
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0);
        sim.Downtime(1.0, 10.0);
        sim.Ogcd(10.1);
        sim.OgcdWhenFree();
        sim.Gcd(sim.FreeAt());

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.True(gap.AfterDowntime);
        Assert.Equal(2, gap.Weaves);
        Assert.Equal(1.2, gap.WeaveTime, 6); // two locks, more than the second
        Assert.Equal(WeaveCategory.OverWeaving, gap.Category);
        Assert.Equal(10.1 + 2 * 0.65 - 11.0, gap.Delay, FrameTolerance);
    }

    [Fact]
    public void GcdsDuringDowntimeAreNotMeasured()
    {
        // Heals while the boss is away, then back on time.
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        sim.Downtime(3.0, 20.0);
        sim.Gcd(5.0, id: 2);
        sim.Gcd(12.0, id: 3);
        sim.Gcd(20.4, id: 4);

        var late = Assert.Single(sim.Tracker.Gaps, g => g.Delay > 0);
        Assert.True(late.BeforeDowntime);
        Assert.Equal(0.5, late.Delay, FrameTolerance);
        var after = Assert.Single(sim.Tracker.Gaps, g => g.AfterDowntime);
        Assert.Equal(new uint[] { 4 }, after.Actions.Select(a => a.Id));
        Assert.Equal(4, sim.Tracker.GcdCount);
    }

    [Fact]
    public void ACastTheDowntimeCancelledIsNotIdleTime()
    {
        // The cast starts on time and the boss leaves during it: the game cancels it, then the downtime is seen.
        var sim = new TrackerSim();
        sim.Gcd(0, id: 1);
        sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        sim.Advance(3.5);
        sim.Tracker.CastCancelled(3.5);
        sim.Downtime(3.55, 10.0);
        sim.Gcd(10.3, id: 3);

        Assert.DoesNotContain(sim.Tracker.Gaps, g => g.Delay > 0);
        Assert.DoesNotContain(sim.Tracker.Gaps, g => g.BeforeDowntime);
    }

    [Fact]
    public void ACastThatCouldNotFinishBeforeDowntimeIsNotIdle()
    {
        // Fall Malefic (1.44s cast, 2.41s GCD) at 0; the next one starts 0.27s late and the boss leaves 0.3s later.
        // Even on time it couldn't have finished: no delay. Seen in game as "ready 0.27s before" in 0.1.1.0.
        var sim = new TrackerSim();
        sim.Gcd(0, recast: 2.41, cast: 1.44, id: 1);
        sim.Use(2.68, 2, true, 2.41, 1.44, answer: false);
        sim.Advance(3.0);
        sim.Tracker.CastCancelled(3.0);
        sim.Downtime(3.02, 10.0);
        sim.Advance(9.0);

        Assert.DoesNotContain(sim.Tracker.Gaps, g => g.Delay > 0);
        Assert.Equal(1, sim.Tracker.GcdCount);
    }

    [Fact]
    public void ACastCancelledJustAfterTheDowntimeIsSeenIsNotIdle()
    {
        // The same, but the downtime is seen a frame before the game cancels the cast.
        var sim = new TrackerSim();
        sim.Gcd(0, recast: 2.41, cast: 1.44, id: 1);
        var cast = sim.Use(2.68, 2, true, 2.41, 1.44, answer: false);
        sim.Downtime(3.0, 10.0);
        sim.Advance(3.05);
        sim.Tracker.CastCancelled(3.05);
        sim.Advance(9.0);

        Assert.True(cast.Cancelled);
        Assert.Equal(1, sim.Tracker.GcdCount);
        Assert.DoesNotContain(sim.Tracker.Gaps, g => g.Delay > 0); // the 0.27s late start is withdrawn too
    }

    [Fact]
    public void IdleBeforeDowntimeLeavesTimeToFinishTheCast()
    {
        // Ready at 2.41, boss gone at 6.0: a 1.44s cast had to start by 4.56, so 2.15s were lost.
        var sim = new TrackerSim();
        sim.Gcd(0, recast: 2.41, cast: 1.44, id: 1);
        sim.Downtime(6.0, 10.0);
        sim.Advance(9.0);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.True(gap.BeforeDowntime);
        Assert.Equal(1.44, gap.CastNeeded, 6);
        Assert.Equal(6.0 - 2.41 - 1.44, gap.Delay, FrameTolerance);
    }

    [Fact]
    public void AHealThatKeepsCastingThroughDowntimeIsNotCancelled()
    {
        // A heal on an ally doesn't need the boss: it finishes, and the gap before it stays.
        var sim = new TrackerSim(rtt: 0.1);
        sim.Gcd(0, recast: 2.5, id: 1);
        var heal = sim.Gcd(2.7, recast: 2.5, cast: 1.5, id: 2);
        sim.Downtime(3.0, 10.0);
        sim.Advance(9.0);

        Assert.False(heal.Cancelled);
        Assert.Equal(2, sim.Tracker.GcdCount);
        var gap = Assert.Single(sim.Tracker.Gaps, g => !g.BeforeDowntime && !g.AfterDowntime);
        Assert.Equal(0.2, gap.Delay, 6);
    }

    [Fact]
    public void DowntimeSeenByAScanStartsAtTheLastScanThatSawATarget()
    {
        var tracker = new GcdTracker(0);
        tracker.Frame(0, 0, false, false);
        tracker.ActionUsed(0.001, 1, 1, true, 1, 2.41, 0);
        for (var t = 0.05; t < 4.0; t += 0.05) {
            tracker.Frame(t, 0, false, false);
        }

        // Seen at 4.05; the scan before (3.95) still saw the boss.
        tracker.Frame(4.05, 0, true, false, downtimeSince: 3.95);

        var gap = Assert.Single(tracker.Gaps);
        Assert.True(gap.BeforeDowntime);
        Assert.Equal(3.95 - 0.001 - 2.41, gap.Delay, 6);
    }

    [Fact]
    public void DyingLeavesNoGapBeforeOrAfter()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        sim.Downtime(4.0, 6.0);
        sim.Dead(4.0, 6.0);
        sim.Gcd(8.0);
        sim.Gcd(10.5);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(8.0, gap.Time, 6);
        Assert.False(gap.BeforeDowntime || gap.AfterDowntime);
    }

    [Fact]
    public void TheTypicalRecastIsTheMostCommon()
    {
        var sim = new TrackerSim();
        Assert.Equal(0, sim.Tracker.TypicalRecast);
        sim.Gcd(0, recast: 2.41);
        sim.Gcd(2.41, recast: 2.41);
        sim.Gcd(4.82, recast: 1.5);
        sim.Gcd(6.32, recast: 2.41);
        Assert.Equal(2.41, sim.Tracker.TypicalRecast, 6);
        Assert.Equal(2.41, sim.Tracker.Gaps[0].Actions[0].Recast!.Value, 6);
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
        var lostBefore = gap.PlayerDelay;
        var version = sim.Tracker.Version;

        sim.Advance(3.8);
        sim.Tracker.Answered(3.8, 1, 0.6);

        // The answer is the closed gap's, but it held nobody up: the lock had ended (0.5s) long before it came.
        Assert.True(sim.Tracker.Version > version);
        Assert.Equal(0.6, gap.Actions[0].Lock!.Value, 6);
        Assert.Equal(3.8, gap.Actions[0].AnsweredAt!.Value, 6);
        Assert.Equal(3.8, gap.Actions[0].Response!.Value, 6);
        Assert.Equal(0, gap.Actions[0].LagEffect!.Value, 6);
        Assert.Equal(lostBefore, gap.PlayerDelay, 6);
        sim.Tracker.Answered(3.9, 0); // sequence 0: never matched
    }

    [Fact]
    public void AnAnswerBeforeTheCastBarEndsIsKept()
    {
        // The server registers the cast 0.3s before the client's bar ends; with 50 ms ping its answer comes 250 ms early.
        var sim = new TrackerSim(rtt: 0.05) { CastAnswerEarly = 0.3 };
        var cast = sim.Gcd(0, recast: 2.5, cast: 1.5);
        sim.Gcd(2.5);
        sim.Advance(4);

        Assert.Equal(1.25, cast.AnsweredAt!.Value, 6);
        Assert.Equal(0, cast.Response!.Value, 6);
        Assert.Equal(0.1, cast.Lock!.Value, 6);
        Assert.Equal(1.35, cast.LockedUntil!.Value, 6); // the lock ran out during the cast
        Assert.Equal(0, cast.LagEffect!.Value, 6);
    }

    [Theory]
    [InlineData(false, 0.15)] // the unmodified game: the lock starts when the answer comes
    [InlineData(true, 0)] // the lock counted from the use: a 150 ms answer is inside the 600 ms lock
    public void LagIsHowMuchLongerTheGameKeptTheLock(bool compensated, double lag)
    {
        var sim = new TrackerSim(rtt: 0.15) { Compensated = compensated };
        sim.Gcd(0);
        sim.OgcdWhenFree();
        sim.OgcdWhenFree();
        sim.OgcdWhenFree();
        Assert.Empty(sim.Tracker.Gaps);
        sim.Gcd(sim.FreeAt());

        var gap = Assert.Single(sim.Tracker.Gaps);
        var weave = gap.Actions[^2];
        Assert.Equal(0.15, weave.Response!.Value, 6);
        Assert.Equal(lag, weave.LagEffect!.Value, 6);
        Assert.True(gap.Lag <= gap.Clipping + 1e-9);
        if (compensated) {
            Assert.Equal(0, gap.Lag, 6); // three weaves fit in 2.5s when the ping doesn't add to the locks
        }
        else {
            Assert.True(gap.Lag > 0);
        }
    }

    [Fact]
    public void TheLockIsMeasuredForEveryAction()
    {
        var sim = new TrackerSim(rtt: 0.08);
        var gcd = sim.Gcd(0);
        var weave = sim.OgcdWhenFree();
        var cast = sim.Gcd(2.5, cast: 1.5);
        sim.Advance(5);

        Assert.Equal(0.68, gcd.LockedUntil!.Value, 6);
        Assert.Equal(weave.Time + 0.68, weave.LockedUntil!.Value, 6);
        Assert.Equal(2.5 + 1.5 + 0.08 + 0.1, cast.LockedUntil!.Value, 6);
        Assert.Equal(0.08, gcd.LagEffect!.Value, 6);
        Assert.Equal(0.08, cast.LagEffect!.Value, 6);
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

    [Fact]
    public void ACastsRoundTripIsTheServersReplyToItsStartNotTheCast()
    {
        var sim = new TrackerSim(rtt: 0.05);
        var cast = sim.Gcd(0, recast: 2.5, cast: 1.5);
        sim.Advance(0.03);
        sim.Tracker.CastConfirmed(0.03, 999, 999); // another action's: not this cast's
        sim.Advance(0.048);
        sim.Tracker.CastConfirmed(0.048, 1, 1);
        sim.Advance(3);

        Assert.Equal(0.048, cast.CastConfirmedAt!.Value, 6);
        Assert.Equal(0.048, cast.RoundTrip!.Value, 6);
        Assert.Equal(1.55, cast.AnsweredAt!.Value, 6); // the result, at the cast's end: not the round trip
    }

    [Fact]
    public void AnInstantActionsRoundTripIsItsAnswer()
    {
        var sim = new TrackerSim(rtt: 0.07);
        var gcd = sim.Gcd(0);
        var weave = sim.OgcdWhenFree();
        sim.Advance(2);

        Assert.Equal(0.07, gcd.RoundTrip!.Value, 6);
        Assert.Equal(0.07, weave.RoundTrip!.Value, 6);
    }

    [Theory]
    [InlineData((ushort)0)]
    [InlineData((ushort)77)] // a sequence number the plugin never saw
    public void AnAnswerWithoutAKnownSequenceGoesToTheActionItNames(ushort sequence)
    {
        var sim = new TrackerSim();
        var gcd = sim.Use(0, 5, true, 2.5, 0, answer: false);
        sim.Advance(0.06);
        sim.Tracker.Answered(0.06, sequence, 0.6, actionId: 5);

        Assert.Equal(0.06, gcd.AnsweredAt!.Value, 6);
        Assert.Equal(0.6, gcd.Lock!.Value, 6);
    }

    [Fact]
    public void AFollowUpEffectDoesNotReplaceTheAnswer()
    {
        var sim = new TrackerSim(rtt: 0.05);
        var gcd = sim.Gcd(0, id: 5);
        sim.Advance(0.5);
        sim.Tracker.Answered(0.5, 0, 0.6, actionId: 5);

        Assert.Equal(0.05, gcd.AnsweredAt!.Value, 6);
    }

    [Fact]
    public void ARefusedGcdIsWithdrawnAndTheGapGoesOn()
    {
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0); // sequence 1
        var refused = sim.Use(2.5, 2, true, 2.5, 0, answer: false); // sequence 2
        sim.Advance(2.55);
        Assert.Single(sim.Tracker.Gaps);

        sim.Tracker.Rejected(2.55, 2, 2);
        Assert.Empty(sim.Tracker.Gaps);
        sim.Gcd(3.0);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(3.0, gap.Between, 6);
        Assert.Equal(0.5, gap.Delay, 6);
        Assert.Contains(refused, gap.Actions);
        Assert.True(refused.Cancelled);
        Assert.Equal(2.55, refused.RejectedAt!.Value, 6);
        Assert.Equal(0.05, refused.RoundTrip!.Value, 6);
        Assert.True(gap.HasRefusedAction);
        Assert.False(gap.HasCancelledCast);
        Assert.Equal(2, sim.Tracker.GcdCount);
    }

    [Fact]
    public void ARefusedOgcdIsNoWeave()
    {
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0);
        var weave = sim.Use(0.7, 100, false, 0, 0, answer: false);
        sim.Advance(0.75);
        sim.Tracker.Rejected(0.75, 0, 100); // no sequence: found by its action id
        sim.Gcd(2.5);

        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.True(weave.Cancelled);
        Assert.Equal(0.75, weave.RejectedAt!.Value, 6);
        Assert.Equal(0, gap.Weaves);
        Assert.Equal(WeaveCategory.Pure, gap.Category);
        Assert.True(gap.HasRefusedAction);
    }

    [Fact]
    public void TheServersCancelWithdrawsTheCastEvenAfterItsBar()
    {
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0);
        var cast = sim.Use(2.5, 2, true, 2.5, 1.5, answer: false); // the bar ends at 4.0
        sim.Advance(4.05);
        sim.Tracker.CastCancelled(4.05); // the game's own signal this late is ignored
        Assert.False(cast.Cancelled);

        sim.Tracker.ServerCancelledCast(4.05, 2);
        Assert.True(cast.Cancelled);
        Assert.Equal(4.05, cast.ServerCancelledAt!.Value, 6);
        Assert.Empty(sim.Tracker.Gaps);

        sim.Gcd(4.5);
        Assert.Contains(cast, Assert.Single(sim.Tracker.Gaps).Actions);
    }

    [Fact]
    public void TheServersCancelAfterTheGamesIsNoted()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        var cast = sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        sim.Advance(3.0);
        sim.Tracker.CastCancelled(3.0);
        sim.Advance(3.06);
        sim.Tracker.ServerCancelledCast(3.06, 2);

        Assert.Equal(3.0, cast.CancelledAt!.Value, 6);
        Assert.Equal(3.06, cast.ServerCancelledAt!.Value, 6);
        Assert.Empty(sim.Tracker.Gaps);
        sim.Gcd(3.5);
        Assert.Single(sim.Tracker.Gaps);
    }

    /// <summary>
    /// The user's log (Lightspeed running out): the game uses Malefic IV as an instant, 2.399 s after the one before, and
    /// the server's message says it is a 1.437 s cast.
    /// </summary>
    private static (TrackerSim Sim, ActionRecord First, ActionRecord Malefic) InstantTheServerCasts(bool answer)
    {
        var sim = new TrackerSim(rtt: 0.138);
        var first = sim.Gcd(0, recast: 2.395, cast: 1.437, id: 16555);
        var malefic = sim.Use(2.399, 16555, true, 2.395, 0, answer: false);
        sim.Advance(2.537);
        Assert.Same(malefic, sim.Tracker.CastConfirmed(2.537, 16555, 16555, 1.437));
        if (answer) {
            sim.Advance(3.421);
            sim.Tracker.Answered(3.421, 2, 0.1);
        }

        return (sim, first, malefic);
    }

    [Fact]
    public void AnInstantTheServerCastsIsACastFromThenOn()
    {
        var (sim, _, malefic) = InstantTheServerCasts(answer: true);
        malefic.LockedUntil = 3.528; // the game's lock, from the server's answer: over before the cast
        sim.Gcd(4.8, recast: 2.395, cast: 1.437, id: 16555);

        Assert.Equal((1.437, true, false), (malefic.CastTime, malefic.CastByServerOnly, malefic.Cancelled));
        Assert.Equal(0.138, malefic.RoundTrip!.Value, 6);

        // The answer came with the end of the cast, a second after the use: no lag.
        Assert.Equal(0, malefic.LagEffect!.Value);
        Assert.Equal(0, malefic.Response!.Value);
        Assert.Equal(0, sim.Tracker.Gaps[1].AverageLag!.Value.Average);
        Assert.Equal(0.1, malefic.LockOrDefault);
        Assert.Equal(0.006, sim.Tracker.Gaps[1].Delay, 6);

        // The one before was a cast for both, and any other action's message is not theirs.
        Assert.Null(sim.Tracker.CastConfirmed(4.93, 16555, 16555, 1.437));
        Assert.Null(sim.Tracker.CastConfirmed(4.94, 16555, 16555, 1.437));
    }

    [Fact]
    public void AnInstantTheServerCastCanBeCancelledByTheServer()
    {
        // The player moved, as one can after an instant: the server cancelled the cast a second after its use. The game
        // didn't give the GCD back: the next one had to wait for its recast.
        var (sim, first, malefic) = InstantTheServerCasts(answer: false);
        sim.Advance(3.4);
        sim.Tracker.GcdRecast(3.39, 0.991, 2.395);
        sim.Tracker.ServerCancelledCast(3.4, 16555);
        Assert.True(malefic.Cancelled);
        Assert.Equal(CancelCause.None, malefic.CancelCause);
        Assert.Empty(sim.Tracker.Gaps);
        Assert.Equal(1, sim.Tracker.GcdCount);

        // The recast that goes on is the cancelled one's, not the first's started again by the server.
        Assert.Equal(0, sim.Tracker.GcdRecast(3.41, 1.011, 2.395));
        Assert.Equal(0, sim.Tracker.GcdRecast(4.7, 2.301, 2.395));
        var draw = sim.Ogcd(3.764, 37017);
        sim.Gcd(4.797, recast: 2.395, cast: 1.437, id: 16555);

        // Its time is lost: the whole GCD.
        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal([first, malefic, draw], gap.Actions.Take(3));
        Assert.Equal((2.395, 2.402), (Math.Round(gap.Expected, 6), Math.Round(gap.Delay, 6)));
        Assert.Equal(0, gap.RecastLag);
        Assert.Equal([InfoFlag.Cancelled], gap.InfoFlags(0.1));
        Assert.Equal(WeaveCategory.Single, gap.Category);

        // The next GCD went off as soon as it could, so nothing says the player could have acted sooner.
        Assert.Equal(4.794, malefic.RecastRanUntil!.Value, 6);
        Assert.Empty(gap.SlowSteps(0.1));
    }

    [Fact]
    public void AfterDowntimeACancelledGcdWhoseRecastWentOnIsStillWaitedFor()
    {
        var (sim, _, _) = InstantTheServerCasts(answer: false);
        sim.Advance(3.0);
        sim.Tracker.ServerCancelledCast(3.0, 16555);
        sim.Downtime(3.2, 3.5);
        sim.Gcd(4.8);
        var gap = sim.Tracker.Gaps[^1];
        Assert.True(gap.AfterDowntime);
        Assert.Equal(4.794 - 3.5, gap.Expected, 0.02); // the recast from 2.399, not a second after the downtime
        Assert.Equal(0, gap.Delay, 0.02);
    }

    [Fact]
    public void WeavingDuringACastOnlyTheServerKnowsOfCancelsNothing()
    {
        // The game lets the player act; whether the cast goes on is the server's word.
        var (sim, _, malefic) = InstantTheServerCasts(answer: false);
        sim.Ogcd(3.1);
        Assert.False(malefic.Cancelled);
        sim.Advance(3.45);
        sim.Tracker.Answered(3.45, 2, 0.1);
        Assert.NotNull(malefic.AnsweredAt);
    }

    [Fact]
    public void ALongCastOnlyTheServerKnowsOfHoldsTheNextGcd()
    {
        // Swiftcast gone just before a raise: the server casts it, for longer than the GCD's recast.
        var sim = new TrackerSim();
        sim.Gcd(0);
        var raise = sim.Use(2.5, 3603, true, 2.5, 0, answer: false);
        sim.Advance(2.6);
        sim.Tracker.CastConfirmed(2.6, 3603, 3603, 7.664);
        sim.Advance(10.1);
        sim.Tracker.Answered(10.1, 2, 0.1);
        sim.Gcd(10.3);
        var gap = sim.Tracker.Gaps[1];
        Assert.Same(raise, gap.Leading);
        Assert.Equal(7.764, gap.Expected, 6);
        Assert.Equal(0.036, gap.Delay, 6);
    }

    [Fact]
    public void ACastLostWithItsTargetIsTheFights()
    {
        // The server cancels it when it would have gone off, a second into its 1.44 s.
        var sim = new TrackerSim();
        sim.Gcd(0);
        var cast = sim.Use(2.5, 2, true, 2.5, 1.437, answer: false);
        sim.Advance(3.53);
        sim.Tracker.ServerCancelledCast(3.53, 2, CancelCause.TargetDied);
        Assert.Equal((true, CancelCause.TargetDied), (cast.CancelledByFight, cast.CancelCause));

        // Its time still counts, as for a knockback.
        sim.Gcd(3.6, cast: 1.437);
        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.Equal(1.1, gap.Delay, 6);
        Assert.Equal([InfoFlag.CancelledByFight], gap.InfoFlags(0.1));
    }

    [Theory]
    [InlineData(CancelCause.TargetDied, true)]
    [InlineData(CancelCause.TargetLeft, true)]
    [InlineData(CancelCause.None, false)] // whoever cancelled it that late, the downtime didn't
    public void ACastWhoseTargetWentWithTheLastEnemyIsCancelledUntilItsEnd(CancelCause cause, bool cancelled)
    {
        // The user's log: Malefic used 2.35 s late, the last enemy gone 0.3 s in, the server's cancel 1 s in, 0.7 s after the
        // downtime.
        var sim = new TrackerSim();
        sim.Gcd(0, recast: 2.4, cast: 1.437);
        var lost = sim.Use(4.75, 2, true, 2.4, 1.437, answer: false);
        sim.Downtime(5.05, 8);
        sim.Advance(5.75);
        sim.Tracker.CastCancelled(5.75); // the game's own signal says nothing about whose doing it was
        Assert.False(lost.Cancelled);
        sim.Tracker.ServerCancelledCast(5.75, 2, cause);
        Assert.Equal((cancelled, cause), (lost.Cancelled, lost.CancelCause));
        if (!cancelled) {
            Assert.Equal(2.35, sim.Tracker.Gaps[0].Delay, 6);
            return;
        }

        // It never went off: the time lost is until its cast no longer fit before the downtime.
        var gap = Assert.Single(sim.Tracker.Gaps);
        Assert.True(gap.BeforeDowntime);
        Assert.Equal(5.05 - 1.437 - 2.4, gap.Delay, 0.02);
        Assert.Equal(1, sim.Tracker.GcdCount);
    }

    [Fact]
    public void WhatForcedThePlayerComesBeforeTheTarget()
    {
        // Knocked back, and the target died.
        var sim = new TrackerSim();
        sim.Gcd(0);
        var pushed = sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        sim.Advance(3);
        sim.Tracker.Forced(3, CancelCause.Knockback);
        sim.Tracker.ServerCancelledCast(3.05, 2, CancelCause.TargetDied);
        Assert.Equal(CancelCause.Knockback, pushed.CancelCause);

        // The game's own signal first, then the server's message, which says why.
        var lost = sim.Use(6, 2, true, 2.5, 2.0, answer: false);
        sim.Advance(7);
        sim.Tracker.CastCancelled(7);
        Assert.Equal(CancelCause.None, lost.CancelCause);
        sim.Tracker.ServerCancelledCast(7.02, 2, CancelCause.TargetLeft);
        Assert.Equal(CancelCause.TargetLeft, lost.CancelCause);
    }

    [Theory]
    [InlineData(true, true, true, CancelCause.TargetDied)]
    [InlineData(true, true, false, CancelCause.TargetDied)]
    [InlineData(true, false, false, CancelCause.TargetLeft)] // jumped away
    [InlineData(false, false, false, CancelCause.TargetLeft)] // not there any more
    [InlineData(true, false, true, CancelCause.None)] // there, and alive: the player cancelled it
    public void TheTargetSaysWhyACastWasCancelled(bool there, bool dead, bool targetable, CancelCause cause) =>
        Assert.Equal(cause, CastTarget.Cause(there, dead, targetable));

    [Fact]
    public void CancelCausesKeepTheirNumbers() => // reports store them
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], new[]
        {
            CancelCause.None, CancelCause.Knockback, CancelCause.DrawIn, CancelCause.Interrupt, CancelCause.Stun, CancelCause.Downtime,
            CancelCause.TargetDied, CancelCause.TargetLeft,
        }.Select(c => (int)c));

    [Fact]
    public void ThePressIsKeptWithTheAction()
    {
        var tracker = new GcdTracker(100);
        tracker.Frame(100, 0, false, false);
        var queued = tracker.ActionUsed(102.5, 1, 1, true, 1, 2.5, 0, pressedAt: 102.32, press: PressKind.Queued);
        var direct = tracker.ActionUsed(103.2, 1, 100, false, 2, 0, 0, pressedAt: 103.21, press: PressKind.Direct);
        var unseen = tracker.ActionUsed(103.9, 1, 101, false, 3, 0, 0);

        Assert.Equal(2.32, queued.PressedAt!.Value, 6);
        Assert.Equal(PressKind.Queued, queued.Press);
        Assert.Equal(3.2, direct.PressedAt!.Value, 6); // never after the use
        Assert.Equal(PressKind.Direct, direct.Press);
        Assert.Null(unseen.PressedAt);
        Assert.Equal(PressKind.None, unseen.Press);
    }

    [Theory]
    [InlineData(3.0, 3.05, CancelCause.Knockback)] // knocked back, then the cast stops
    [InlineData(3.2, 3.0, CancelCause.Knockback)] // the cast's stop seen first
    [InlineData(1.0, 3.0, CancelCause.None)] // a knockback long before: the player cancelled it
    [InlineData(3.6, 3.0, CancelCause.None)] // a knockback long after
    public void ACastCancelledByAKnockbackIsTheFights(double knockback, double cancel, CancelCause expected)
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        var cast = sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        foreach (var (time, isKnockback) in new[] { (knockback, true), (cancel, false) }.OrderBy(e => e.Item1)) {
            sim.Advance(time);
            if (isKnockback) {
                sim.Tracker.Forced(time, CancelCause.Knockback);
            }
            else {
                sim.Tracker.CastCancelled(time);
            }
        }

        Assert.True(cast.Cancelled);
        Assert.Equal(expected, cast.CancelCause);
        Assert.Equal(expected != CancelCause.None, cast.CancelledByFight);
    }

    [Fact]
    public void ACastTheDowntimeCancelledIsTheFights()
    {
        // The boss leaves: the game cancels the cast, then the downtime is seen.
        var sim = new TrackerSim();
        sim.Gcd(0);
        var first = sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        sim.Advance(3.5);
        sim.Tracker.CastCancelled(3.5);
        sim.Downtime(3.55, 10.0);

        // The downtime seen first, then the cancel.
        var second = sim.Use(10.3, 3, true, 2.5, 2.0, answer: false);
        sim.Downtime(11.0, 20.0);
        sim.Advance(11.2);
        sim.Tracker.CastCancelled(11.2);

        Assert.Equal(CancelCause.Downtime, first.CancelCause);
        Assert.Equal(CancelCause.Downtime, second.CancelCause);
    }

    [Fact]
    public void AStunIsTheCauseEvenThoughItIsDowntime()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        var cast = sim.Use(2.5, 2, true, 2.5, 2.0, answer: false);
        sim.Downtime(3.0, 5.0);
        sim.Advance(2.99);
        sim.Tracker.Forced(3.0, CancelCause.Stun); // the recorder, when the stun starts
        sim.Advance(3.1);
        sim.Tracker.CastCancelled(3.1);

        Assert.Equal(CancelCause.Stun, cast.CancelCause);
    }

    [Fact]
    public void ARefusedActionHasNoCancelCause()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        var refused = sim.Use(2.5, 2, true, 2.5, 0, answer: false);
        sim.Tracker.Forced(2.52, CancelCause.Knockback);
        sim.Advance(2.55);
        sim.Tracker.Rejected(2.55, 2, 2);

        Assert.True(refused.Cancelled);
        Assert.Equal(CancelCause.None, refused.CancelCause);
        Assert.False(refused.CancelledByFight);
    }

    [Fact]
    public void AGcdRecastTheServerRestartsMovesTheGcdReady()
    {
        // The user's Ninja: the server restarted Hyosho Ranryu's 1.5 s recast when it answered, 85 ms after the use;
        // Spinning Edge went off 30 ms after the game let it.
        var sim = new TrackerSim();
        sim.Gcd(0, recast: 1.5, id: 16492);

        // The frames read the game 5 ms after it counts.
        sim.Advance(0.02);
        Assert.Equal(0, sim.Tracker.GcdRecast(0.02, 0.015, 1.5));
        sim.Advance(0.05);
        Assert.Equal(0, sim.Tracker.GcdRecast(0.05, 0.045, 1.5));
        sim.Advance(0.1);
        Assert.Equal(0.085, sim.Tracker.GcdRecast(0.1, 0.01, 1.5), 6); // started again at 0.085
        sim.Advance(0.2);
        Assert.Equal(0, sim.Tracker.GcdRecast(0.2, 0.11, 1.5));
        sim.Gcd(1.615, recast: 2.1, id: 2240);

        // Waiting for the GCD until 1.585, not delay or lag.
        var gap = sim.Tracker.Gaps[0];
        Assert.Equal(1.585, gap.Expected, 6);
        Assert.Equal(0.03, gap.Delay, 6);
        Assert.Equal(0.085, gap.RecastLag, 6);
        Assert.Equal(0.085, gap.RecastRestart!.Value, 6);
        Assert.Equal(0, gap.Lag, 6);
        Assert.False(gap.IsMiss(0.05));
    }

    [Fact]
    public void AGcdRecastThatRunsOnChangesNothing()
    {
        // Raiton: the recast runs from the use; Spinning Edge 19 ms after it ended is 19 ms late, none of it lag.
        var sim = new TrackerSim();
        sim.Gcd(0, recast: 1.5, id: 2267);
        for (var t = 0.016; t < 1.5; t += 0.016) {
            sim.Advance(t);
            Assert.Equal(0, sim.Tracker.GcdRecast(t, t - 0.004, 1.5));
        }

        sim.Gcd(1.519, recast: 2.1, id: 2240);

        var gap = sim.Tracker.Gaps[0];
        Assert.Equal(1.5, gap.Expected, 6);
        Assert.Equal(0.019, gap.Delay, 6);
        Assert.Equal(0, gap.RecastLag);
        Assert.Null(gap.RecastRestart);
        Assert.Equal(0, gap.Lag);
    }
}
