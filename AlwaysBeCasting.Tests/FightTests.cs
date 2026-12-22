using System;
using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class FightTests
{
    private const uint Alexander = 887;

    // The Epic of Alexander's enemies and actions, as the test needs them.
    private const uint LivingLiquid = 0x2C47;
    private const uint BruteJustice = 0x2C4C;
    private const uint CruiseChaser = 0x2C4E;
    private const uint TrueHeart = 0x2C52;
    private const uint AlexanderPrime = 0x2C53;
    private const uint PerfectAlexander = 0x2C55;
    private const uint Cascade = 18470;
    private const uint HawkBlaster = 18480;
    private const uint TemporalStasis = 18522;
    private const uint OrdainedStillness = 18559;
    private const uint StoodStill = 19040;

    private static FightState State() => new(Fights.In(Alexander)!);

    private static (double, int)? Scan(FightState state, double time, uint[] enemies, params SeenCast[] casts) =>
        state.Scanned(time, casts, enemies) is { } started ? (started.Time, started.Phase.Number) : null;

    [Fact]
    public void EveryUltimateAndArcadionSavageIsListed()
    {
        Assert.Equal(7, Fights.All.Count(f => f.Group == FightGroup.Ultimate));
        foreach (var tier in new[] { FightGroup.Heavyweight, FightGroup.Cruiserweight, FightGroup.LightHeavyweight }) {
            Assert.Equal(4, Fights.All.Count(f => f.Group == tier));
        }

        Assert.Equal(Fights.All.Count, Fights.All.Select(f => f.TerritoryId).Distinct().Count());
        Assert.Null(Fights.In(129)); // Limsa
        Assert.False(Fights.In(1363)!.Supported);
    }

    [Fact]
    public void AKnownFightsDataHoldsTogether()
    {
        foreach (var fight in Fights.All.Where(f => f.Supported)) {
            Assert.Equal(Enumerable.Range(1, fight.Phases.Count), fight.Phases.Select(p => p.Number));
            Assert.Empty(fight.Phases[0].Starts); // the pull starts it
            Assert.All(fight.Phases.Skip(1), p => Assert.NotEmpty(p.Starts));
            Assert.All(fight.Phases, p => Assert.NotEqual("", p.Name));
            Assert.NotEqual("", fight.About);
            var wanted = fight.Phases.SelectMany(p => p.Starts).Where(c => c.Kind == CueKind.GoesOff).Select(c => c.Id)
                .Concat(fight.Stops.SelectMany(s => s.Resolves));
            Assert.All(wanted, id => Assert.Contains(id, fight.WatchedActions));
        }
    }

    [Fact]
    public void ThePhasesFollowWhatTheBossesDo()
    {
        var state = State();
        Assert.Equal(1, state.Phase.Number);
        Assert.Null(Scan(state, 14.4, [LivingLiquid], new SeenCast(1, Cascade, 14.3, 18.0)));

        // Living Liquid is dead: Limit Cut's first Hawk Blaster, with nothing to attack.
        Assert.Null(state.WentOff(100, Cascade));
        Assert.Equal((123.4, 2), state.WentOff(123.4, HawkBlaster) is { } p2 ? (p2.Time, p2.Phase.Number) : default);
        Assert.Null(state.WentOff(125.6, HawkBlaster));
        Assert.Null(Scan(state, 151.9, [BruteJustice, CruiseChaser]));

        // The cast's start counts, not the scan that saw it.
        Assert.Equal((332.25, 3), Scan(state, 332.33, [], new SeenCast(2, TemporalStasis, 332.25, 339.95)));

        // The third phase brings the second's bosses back: it goes on.
        Assert.Null(Scan(state, 547.5, [BruteJustice, CruiseChaser, AlexanderPrime]));
        Assert.Equal((691.3, 4), Scan(state, 691.3, [PerfectAlexander]));
        Assert.Equal("Perfect Alexander", state.Phase.Name);
    }

    [Fact]
    public void APhaseSkippedOrMissedDoesNotHoldTheNextOneBack()
    {
        var state = State();
        Assert.Equal((60.0, 3), Scan(state, 60.0, [AlexanderPrime]));
        Assert.Null(state.WentOff(61, HawkBlaster)); // never back
        Assert.Equal(3, state.Phase.Number);
    }

    [Fact]
    public void AttackingTheTrueHeartIsPointless()
    {
        var state = State();
        Assert.True(state.IsPointless(TrueHeart));
        Assert.False(state.IsPointless(AlexanderPrime));
    }

    [Fact]
    public void ThePlayerMustStopAsOrdainedStillnessEnds()
    {
        var state = State();
        var cast = new SeenCast(3, OrdainedStillness, 100, 103.7);
        Scan(state, 100.1, [PerfectAlexander], cast);
        Assert.Null(state.MustStop(102.6)); // still time for a GCD
        Assert.Equal("Ordained Stillness", state.MustStop(102.8)!.Name);
        Scan(state, 103.6, [PerfectAlexander], cast);

        // The cast is gone from the scans at its end; it goes off a moment later.
        Scan(state, 103.8, [PerfectAlexander]);
        Assert.NotNull(state.MustStop(103.9));
        state.WentOff(104.05, StoodStill);
        Assert.Null(state.MustStop(104.1));
    }

    [Fact]
    public void AStopMechanicNotSeenGoingOffIsOverSoonAfterItsCast()
    {
        var state = State();
        Scan(state, 100.1, [PerfectAlexander], new SeenCast(3, OrdainedStillness, 100, 103.7));
        Assert.NotNull(state.MustStop(104.6));
        Assert.Null(state.MustStop(104.8));
    }

    [Fact]
    public void ACastTheBossGivesUpIsNothingToStopFor()
    {
        var state = State();
        Scan(state, 100.1, [PerfectAlexander], new SeenCast(3, OrdainedStillness, 100, 103.7));
        Scan(state, 101.5, []);
        Assert.Null(state.MustStop(103));
    }

    [Fact]
    public void TheGapsKnowTheirPhase()
    {
        var sim = new TrackerSim(rtt: 0.05);
        sim.Tracker.PhaseStarted(-10, 1);
        sim.Gcd(0);
        sim.Gcd(3);
        sim.Gcd(6);
        sim.Tracker.PhaseStarted(5.5, 2);
        sim.Gcd(9);
        sim.Gcd(12);

        // Seen a little late: a gap that started after it is moved to it.
        sim.Tracker.PhaseStarted(8.9, 3);
        sim.Gcd(15);
        Assert.Equal([1, 1, 2, 3, 3], sim.Tracker.Gaps.Select(g => g.Phase));
        Assert.Equal(3, sim.Tracker.Gaps[^1].Clone().Phase);
    }

    [Fact]
    public void WithoutAKnownFightThereIsNoPhase()
    {
        var sim = new TrackerSim();
        sim.Gcd(0);
        sim.Gcd(3);
        Assert.Equal(0, Assert.Single(sim.Tracker.Gaps).Phase);
    }

    [Fact]
    public void FightAwareIsOnUntilTurnedOff()
    {
        var settings = new FightAwareSettings();
        Assert.True(settings.IsOn(Alexander));
        settings.Set(Alexander, false);
        settings.Set(Alexander, false);
        Assert.False(settings.IsOn(Alexander));
        Assert.True(settings.IsOn(1363)); // only that one
        settings.Set(Alexander, true);
        Assert.True(settings.IsOn(Alexander));
        Assert.Empty(settings.Off);

        settings.Enabled = false; // the main switch
        Assert.False(settings.IsOn(Alexander));
    }

    /// <summary>
    /// Inception as it went in one of the user's pulls: Alexander gone for a minute, and the True Heart, which takes no
    /// damage, there to be targeted for 26 s in the middle of it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InceptionIsMeasuredOnlyWhenTheTrueHeartCounts(bool aware)
    {
        var sim = new TrackerSim(rtt: 0.05);
        if (aware) {
            sim.Downtime(4.0, 63.7);
        }
        else {
            sim.Downtime(4.0, 21.9);
            sim.Downtime(48.1, 63.7);
        }

        sim.Gcd(0);
        sim.Gcd(2.5);
        sim.Gcd(29.1);
        sim.Gcd(32.0);
        sim.Gcd(41.6);
        sim.Gcd(64.2);
        sim.Gcd(66.7);
        sim.Advance(68);
        var lost = CategoryTotals.Of(sim.Tracker.Gaps, 0.1).TotalTime;
        if (aware) {
            Assert.Equal(0, lost, 3);
        }
        else {
            Assert.InRange(lost, 13, 18);
        }
    }
}
