using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class LagMeterTests
{
    private const double Ms = 0.0005;

    private static TrackerSim Sim(double rtt = 0.15) => new(rtt) { Meter = new LagMeter() };

    /// <summary>A GCD and two weaves every 2.5 s, as fast as the lock allows.</summary>
    private static List<ActionRecord> Rotation(TrackerSim sim, double from, double until)
    {
        var actions = new List<ActionRecord>();
        for (var t = from; t < until; t += 2.5) {
            actions.Add(sim.Gcd(t));
            actions.Add(sim.OgcdWhenFree(100));
            actions.Add(sim.OgcdWhenFree(101));
        }

        return actions;
    }

    [Fact]
    public void ItsLagIsTheReportsLag()
    {
        var sim = Sim(rtt: 0.15);
        var actions = Rotation(sim, 0.1, 12);
        sim.Advance(LagMeter.WindowSeconds + 0.1);

        var meter = sim.Meter!;
        Assert.Equal(1, meter.Version);
        Assert.True(meter.Current);
        Assert.Equal(actions.Count, meter.WindowCount);
        Assert.Equal(actions.Average(a => a.LagEffect!.Value), meter.Lag!.Value, Ms);
        // The unmodified game: the lock restarts when the answer comes, so the lag is the response time.
        Assert.Equal(0.15, meter.Lag!.Value, Ms);
    }

    [Fact]
    public void ToolsThatTakeThePingOutOfTheLockLeaveNoLag()
    {
        var sim = Sim(rtt: 0.15);
        sim.Compensated = true;
        Rotation(sim, 0.1, 12);
        sim.Advance(LagMeter.WindowSeconds + 0.1);

        Assert.Equal(0, sim.Meter!.Lag!.Value, Ms);
    }

    [Fact]
    public void EachWindowAveragesItsOwnActions()
    {
        var sim = Sim(rtt: 0.05);
        sim.Gcd(1);
        sim.Rtt = 0.25;
        sim.Gcd(3.5);
        sim.Advance(LagMeter.WindowSeconds + 0.1);
        Assert.Equal(0.15, sim.Meter!.Lag!.Value, Ms);

        sim.Rtt = 0.1;
        sim.Gcd(20);
        sim.Advance(2 * LagMeter.WindowSeconds + 0.1);
        Assert.Equal(2, sim.Meter.Version);
        Assert.Equal(0.1, sim.Meter.Lag!.Value, Ms);
        Assert.Equal(1, sim.Meter.WindowCount);
    }

    [Fact]
    public void NoValueBeforeTheFirstAction()
    {
        var sim = Sim();
        sim.Advance(2 * LagMeter.WindowSeconds + 0.1);

        Assert.Equal(2, sim.Meter!.Version);
        Assert.Null(sim.Meter.Lag);
        Assert.False(sim.Meter.Current);
    }

    [Fact]
    public void AWindowWithNoActionKeepsTheLastValueAsOld()
    {
        var sim = Sim(rtt: 0.08);
        sim.Gcd(1);
        sim.Advance(LagMeter.WindowSeconds + 0.1);
        Assert.True(sim.Meter!.Current);

        sim.Advance(2 * LagMeter.WindowSeconds + 0.1);
        Assert.False(sim.Meter.Current);
        Assert.Equal(0.08, sim.Meter.Lag!.Value, Ms);
        Assert.Equal(0, sim.Meter.WindowCount);
    }

    [Fact]
    public void ACastsLagCountsFromTheEndOfItsCast()
    {
        var sim = Sim(rtt: 0.08);
        sim.Gcd(1, cast: 2.0);
        sim.Advance(LagMeter.WindowSeconds + 0.1);

        // The caster tax isn't lag: only the wait for the answer after the cast bar.
        Assert.Equal(0.08, sim.Meter!.Lag!.Value, Ms);
    }

    [Fact]
    public void AnAnswerBeforeTheCastBarEndsIsNoLag()
    {
        var sim = Sim(rtt: 0.05);
        sim.CastAnswerEarly = 0.1;
        sim.Gcd(1, cast: 2.0);
        sim.Advance(LagMeter.WindowSeconds + 0.1);

        Assert.Equal(1, sim.Meter!.WindowCount);
        Assert.Equal(0, sim.Meter.Lag!.Value, Ms);
    }

    [Fact]
    public void AnInstantTheServerCastHasNoLag()
    {
        // The user's log, as Lightspeed ran out: an instant for the game, answered a second later, at the end of the server's
        // cast. Without the server's word that it was one, that second would be lag.
        var meter = Play(confirmed: true);
        Assert.Equal((1, 0.0), (meter.WindowCount, meter.Lag!.Value));
        Assert.Equal(1.022, Play(confirmed: false).Lag!.Value, 0.02);

        static LagMeter Play(bool confirmed)
        {
            var meter = new LagMeter();
            meter.ActionUsed(1, 16555, 680, 0, true);
            for (var t = 1.0; t < LagMeter.WindowSeconds + 1.1; t += 0.016) {
                if (confirmed && t is >= 1.12 and < 1.136) {
                    meter.CastConfirmed(t, 16555, 16555, 1.437);
                }

                if (t is >= 2.022 and < 2.038) {
                    meter.Answered(t, 680, 0.1, 16555);
                }

                var lockEnd = t < 2.022 ? 1.5 : 2.122;
                meter.Frame(t, System.Math.Max(0, lockEnd - t), true);
            }

            return meter;
        }
    }

    [Fact]
    public void ACastOnlyTheServerKnewOfCanBeCancelled()
    {
        var meter = new LagMeter();
        meter.Frame(0, 0, true);
        meter.ActionUsed(1, 16555, 1, 0, true);
        meter.CastConfirmed(1.12, 16555, 16555, 1.437);
        meter.ActionUsed(1.7, 7439, 2, 0, true); // the game lets the player weave during it: that alone cancels nothing
        meter.Answered(1.8, 2, 0.6, 7439);
        meter.ServerCancelledCast(2, 16555);
        for (var t = 2.0; t < LagMeter.WindowSeconds + 0.1; t += 0.016) {
            meter.Frame(t, System.Math.Max(0, 2.4 - t), true);
        }

        Assert.Equal(1, meter.WindowCount);
        Assert.Equal(0.1, meter.Lag!.Value, 0.001);
    }

    [Fact]
    public void RefusedCancelledAndUnansweredActionsHaveNoLag()
    {
        var sim = Sim(rtt: 0.1);
        sim.Gcd(1);

        // Never answered.
        sim.Use(3, 100, false, 0, 0, answer: false);

        // Refused by the server.
        sim.Use(5, 101, false, 0, 0, answer: false);
        sim.Meter!.Rejected(5.1, 0, 101);

        // A cast cancelled by the next action, before the end of its cast bar.
        sim.Gcd(7, cast: 2.0);
        sim.DropPendingAnswers();
        sim.Use(8, 102, false, 0, 0, answer: false);
        sim.Meter.Rejected(8.1, 0, 102);

        sim.Advance(LagMeter.WindowSeconds + 0.1);
        Assert.Equal(1, sim.Meter.WindowCount);
        Assert.Equal(0.1, sim.Meter.Lag!.Value, Ms);
    }

    [Fact]
    public void ACastTheGameStoppedHasNoLag()
    {
        var sim = Sim(rtt: 0.1);
        sim.Gcd(1, cast: 2.0);
        sim.DropPendingAnswers();
        sim.Advance(2.0);
        sim.Meter!.CastCancelled(2.0);

        sim.Advance(LagMeter.WindowSeconds + 0.1);
        Assert.Equal(0, sim.Meter.WindowCount);
        Assert.Null(sim.Meter.Lag);
    }

    [Fact]
    public void OnlyActionsWhileMeasuringCount()
    {
        var sim = Sim(rtt: 0.1);
        sim.Measuring = false;
        sim.Gcd(1);
        sim.Advance(3);

        // The pull: used just before the fight was tracked, its lag known once it was.
        sim.Rtt = 0.2;
        sim.Gcd(5);
        sim.Advance(5.05);
        sim.Measuring = true;

        sim.Advance(LagMeter.WindowSeconds + 0.1);
        Assert.Equal(1, sim.Meter!.WindowCount);
        Assert.Equal(0.2, sim.Meter.Lag!.Value, Ms);
    }

    [Fact]
    public void AnswersByActionIdWhenTheSequenceIsUnknown()
    {
        var meter = new LagMeter();
        meter.Frame(0, 0, true);
        meter.ActionUsed(1, 500, 0, 0, true);
        meter.Frame(1.01, 0.49, true);
        meter.Answered(1.12, 0, 0.6, 500);
        for (var t = 1.13; t < LagMeter.WindowSeconds + 0.1; t += 0.01) {
            meter.Frame(t, System.Math.Max(0, 1.72 - t), true);
        }

        Assert.Equal(1, meter.WindowCount);
        Assert.Equal(0.12, meter.Lag!.Value, 0.011);
    }
}
