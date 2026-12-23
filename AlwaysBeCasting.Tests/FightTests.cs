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
    private const uint UnendingCoil = 733;
    private const uint Dragonsong = 968;
    private const uint FuturesRewritten = 1238;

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

    private static FightState State(uint fight = Alexander, double start = 0) => new(Fights.In(fight)!, start);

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

        // The savage raids come later.
        Assert.All(Fights.All, f => Assert.Equal(f.Group == FightGroup.Ultimate, f.Supported));
    }

    [Fact]
    public void AKnownFightsDataHoldsTogether()
    {
        foreach (var fight in Fights.All.Where(f => f.Supported)) {
            Assert.Equal(Enumerable.Range(1, fight.Phases.Count), fight.Phases.Select(p => p.Number));
            Assert.Empty(fight.Phases[0].Starts); // the pull starts it
            Assert.All(fight.Phases.Skip(1), p => Assert.NotEmpty(p.Starts));
            Assert.All(fight.Phases, p => Assert.NotEqual("", p.Name));
            Assert.StartsWith($"The report shows the phase of each GCD, P1 to P{fight.Phases.Count}", fight.About);

            // A cue of two phases would only ever tell the later one.
            var starts = fight.Phases.SelectMany(p => p.Starts).ToList();
            Assert.Equal(starts.Count, starts.Distinct().Count());
            var wanted = fight.Phases.SelectMany(p => p.Starts.Concat(p.Again)).Where(c => c.Kind == CueKind.GoesOff).Select(c => c.Id)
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

    /// <summary>Any one of a phase's cues starts it, whether the phase before it was seen or not.</summary>
    [Fact]
    public void EveryCueStartsItsPhase()
    {
        foreach (var fight in Fights.All.Where(f => f.Supported)) {
            foreach (var phase in fight.Phases.Skip(1)) {
                foreach (var cue in phase.Starts) {
                    var fromTheFirst = new FightState(fight, 0);
                    Assert.Equal(phase, Show(fromTheFirst, cue, 100)?.Phase);
                    Assert.Null(Show(fromTheFirst, cue, 101)); // once

                    var fromTheOneBefore = new FightState(fight, 0);
                    foreach (var earlier in fight.Phases.Skip(1).TakeWhile(p => p != phase)) {
                        Show(fromTheOneBefore, earlier.Starts[0], 50);
                    }

                    Assert.Equal(phase.Number - 1, fromTheOneBefore.Phase.Number);
                    Assert.Equal(new PhaseStart(100, phase, WithPull: false), Show(fromTheOneBefore, cue, 100));
                }
            }
        }
    }

    private static PhaseStart? Show(FightState state, Cue cue, double time) => cue.Kind switch
    {
        CueKind.GoesOff => state.WentOff(time, cue.Id),
        CueKind.CastStarts => state.Scanned(time, [new SeenCast(9, cue.Id, time, time + 5)], []),
        _ => state.Scanned(time, [], [cue.Id]),
    };

    [Fact]
    public void ABossWhoComesBackLaterDoesNotTellThePhase()
    {
        // Twintania and Nael deus Darnus are the fourth phase's too: the third starts with Bahamut Prime, the fourth when
        // his favor goes off.
        const uint twintania = 0x1FDF, nael = 0x1FE1, bahamutPrime = 0x1FE8, bahamutsFavor = 9960;
        var state = State(UnendingCoil);
        Assert.Null(Scan(state, 1, [twintania]));
        Assert.Equal((150.0, 2), Scan(state, 150, [nael]));
        Assert.Equal((300.0, 3), Scan(state, 300, [bahamutPrime]));
        Assert.Null(Scan(state, 500, [twintania, nael]));
        Assert.Equal(4, state.WentOff(501, bahamutsFavor)!.Value.Phase.Number);
    }

    [Fact]
    public void APullFromACheckpointStartsInItsPhase()
    {
        const uint serAdelphel = 0x3139, kingThordan = 0x313C;
        var state = State(Dragonsong, start: 200);
        Assert.Equal(new PhaseStart(200, state.Fight.Phases[1], WithPull: true), state.Scanned(200.1, [], [kingThordan]));

        // From the start, he comes after minutes.
        state = State(Dragonsong, start: 200);
        Assert.Null(state.Scanned(200.1, [], [serAdelphel]));
        Assert.Equal(new PhaseStart(340, state.Fight.Phases[1], WithPull: false), state.Scanned(340, [], [kingThordan]));
    }

    [Fact]
    public void AFightCanSendTheGroupBackToAnEarlierPhase()
    {
        const uint kingThordan = 0x313C, nidhogg = 0x313D, leftEye = 0x3141, ascalonsMercyConcealed = 25544;
        var state = State(Dragonsong);
        Scan(state, 100, [kingThordan]);
        Assert.Null(Scan(state, 110, [kingThordan], new SeenCast(1, ascalonsMercyConcealed, 109.9, 112.9)));
        Scan(state, 300, [nidhogg]);
        Assert.Null(Scan(state, 300.1, [kingThordan, nidhogg])); // the last of the phase before: not back in it
        Scan(state, 400, [leftEye]);

        // Haurchefant died.
        Assert.Equal((520.0, 2), Scan(state, 520.1, [kingThordan], new SeenCast(1, ascalonsMercyConcealed, 520, 523)));
        Assert.Equal((700.0, 3), Scan(state, 700, [nidhogg]));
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
    public void TheFragmentOfFateIsNotToBeAttacked()
    {
        var state = State(FuturesRewritten);
        Assert.True(state.IsPointless(0x45B1));
        Assert.False(state.IsPointless(0x45A9)); // the Usurper of Frost
    }

    [Fact]
    public void OnlyThrottleMustBeCleansedAtOnce()
    {
        // The user: a GCD is held for it because people die otherwise, which "on other fights, is not necessarily true".
        var state = State();
        Assert.True(state.MustCleanse(700));
        Assert.False(state.MustCleanse(17)); // paralysis
        Assert.False(State(FuturesRewritten).MustCleanse(700));
        Assert.All(Fights.All.Where(f => f.TerritoryId != Alexander), f => Assert.Empty(f.MustCleanse));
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
    public void APhaseThePullStartedInTakesTheGapsFromBeforeItWasSeen()
    {
        var sim = new TrackerSim(rtt: 0.05);
        sim.Tracker.PhaseStarted(-10, 1);
        sim.Gcd(0);
        sim.Gcd(3);

        // From a checkpoint: the pull's boss, seen a little after it.
        sim.Tracker.PhaseStarted(-10, 2);
        sim.Gcd(6);
        Assert.Equal([2, 2], sim.Tracker.Gaps.Select(g => g.Phase));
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
        Assert.True(settings.IsOn(Dragonsong)); // only that one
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
