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
    private const uint WeaponsRefrain = 777;
    private const uint Dragonsong = 968;
    private const uint FuturesRewritten = 1238;
    private const uint DancingMad = 1363;
    private const uint SecondCoilTurn1 = 380;
    private const uint FourthGordias = 452;
    private const uint SecondCreator = 585;
    private const uint FourthDeltascape = 698;
    private const uint TwelfthCircle = 1154;
    private const uint FourthCruiserweight = 1263;
    private const uint FirstHeavyweight = 1321;
    private const uint ThirdHeavyweight = 1325;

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

    private static FightState State(uint fight = Alexander, double start = 0, bool casts = true) => new(Fights.In(fight)!, start, casts);

    private static (double, int)? Scan(FightState state, double time, uint[] enemies, params SeenCast[] casts) =>
        Told(state.Scanned(time, casts, [.. enemies.Select(e => new SeenEnemy(e, 0))]));

    private static (double, int)? ScanNames(FightState state, double time, uint[] names, params SeenCast[] casts) =>
        Told(state.Scanned(time, casts, [.. names.Select(n => new SeenEnemy(0, n))]));

    private static (double, int)? Told(PhaseStart? phase) => phase is { } p ? (p.Time, p.Phase.Number) : null;

    [Fact]
    public void EveryUltimateAndSavageRaidIsListed()
    {
        (FightGroup Group, int Count)[] sections =
        [
            (FightGroup.Ultimate, 7), (FightGroup.SecondCoil, 4), (FightGroup.Alexander, 12), (FightGroup.Omega, 12),
            (FightGroup.Eden, 12), (FightGroup.Pandaemonium, 12), (FightGroup.Arcadion, 12),
        ];

        // The tab shows them in this order, each section's together.
        Assert.Equal(sections.SelectMany(s => Enumerable.Repeat(s.Group, s.Count)), Fights.All.Select(f => f.Group));
        Assert.All(Fights.All, f => Assert.Contains(f.Group == FightGroup.Ultimate ? "(Ultimate)" : "(Savage)", f.Name));
        Assert.Equal(Fights.All.Count, Fights.All.Select(f => f.TerritoryId).Distinct().Count());
        Assert.Equal(Fights.All.Count, Fights.All.Select(f => f.Name).Distinct().Count());
        Assert.Null(Fights.In(129)); // Limsa
    }

    [Fact]
    public void AFightsDataHoldsTogether()
    {
        foreach (var fight in Fights.All) {
            Assert.NotEqual(1, fight.Phases.Count); // a single phase isn't worth a number
            Assert.Equal(Enumerable.Range(1, fight.Phases.Count), fight.Phases.Select(p => p.Number));
            Assert.All(fight.Phases, p => Assert.NotEqual("", p.Name));
            Assert.All(fight.Phases.Skip(1), p => Assert.NotEmpty(p.Starts));
            Assert.All(fight.Phases.Take(1), p => Assert.True(p is { AfterPrevious.Count: 0, OwnPull: false }));

            // A cue of two phases would only ever tell the later one.
            var starts = fight.Phases.SelectMany(p => p.Starts).ToList();
            Assert.Equal(starts.Count, starts.Distinct().Count());
            Assert.All(fight.Phases, p => Assert.All(
                p.AfterPrevious, c => Assert.DoesNotContain(fight.Phases, later => later.Number >= p.Number && later.Starts.Contains(c))));
            var wanted = fight.Phases.SelectMany(p => p.Starts.Concat(p.AfterPrevious).Concat(p.Again))
                .Where(c => c.Kind == CueKind.GoesOff).Select(c => c.Id).Concat(fight.Stops.SelectMany(s => s.Resolves));
            Assert.Equal(wanted.ToHashSet(), fight.WatchedActions);
            Assert.All(fight.KeepAlive, k => Assert.True(k is { Below: > 0 and < 1 } && k.Until is null == k.While.Count > 0));
        }
    }

    [Fact]
    public void TheHelpSaysWhatThePluginDoesInTheFight()
    {
        Assert.Equal("The report shows the phase of each GCD, P1 to P5.", Fights.In(UnendingCoil)!.About);
        Assert.Equal("The report shows the phase of each GCD, P1 and P2.", Fights.In(TwelfthCircle)!.About);
        Assert.Equal(5, Fights.In(Alexander)!.About.Split('\n').Length); // the phases, then each of its rules
        Assert.All(Fights.All.Where(f => f.Phases.Count == 0), f => Assert.StartsWith("This fight has a single phase", f.About));
        Assert.All(Fights.All, f => Assert.All(f.Notes, n => Assert.EndsWith(".", n)));
    }

    [Fact]
    public void ThePhasesFollowWhatTheBossesDo()
    {
        var state = State();
        Assert.Equal(1, state.Phase!.Number);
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
        foreach (var fight in Fights.All) {
            foreach (var phase in fight.Phases) {
                foreach (var cue in phase.Starts) {
                    var fromThePull = new FightState(fight, 0, casts: false);
                    Assert.Equal(phase, Show(fromThePull, cue, 100)?.Phase);
                    Assert.Null(Show(fromThePull, cue, 101)); // once

                    var fromTheOneBefore = new FightState(fight, 0, casts: false);
                    foreach (var earlier in fight.Phases.TakeWhile(p => p != phase).Where(p => p.Starts.Length > 0)) {
                        Show(fromTheOneBefore, earlier.Starts[0], 50);
                    }

                    Assert.Equal(phase.Number - 1, fromTheOneBefore.Phase?.Number ?? 0);
                    Assert.Equal(new PhaseStart(phase.OwnPull ? 0 : 100, phase, phase.OwnPull), Show(fromTheOneBefore, cue, 100));
                }
            }
        }
    }

    private static PhaseStart? Show(FightState state, Cue cue, double time) => cue.Kind switch
    {
        CueKind.GoesOff => state.WentOff(time, cue.Id),
        CueKind.CastStarts => state.Scanned(time, [new SeenCast(9, cue.Id, time, time + 5)], []),
        CueKind.Appears => state.Scanned(time, [], [new SeenEnemy(cue.Id, 0)]),
        _ => state.Scanned(time, [], [new SeenEnemy(0, cue.Id)]),
    };

    [Fact]
    public void AFightWithASinglePhaseHasNone()
    {
        var state = State(ThirdHeavyweight);
        Assert.Null(state.Phase);
        Assert.Null(Scan(state, 5, [0x4AEC], new SeenCast(1, 0xB406, 5, 10)));
        Assert.Null(state.WentOff(10, 0xB406));
        Assert.Null(state.Phase);
    }

    [Fact]
    public void ThereIsNoPhaseBeforeTheBossWhenOtherEnemiesComeFirst()
    {
        // The Second Coil's first turn: a few enemies on the way, then Rafflesia, in the same fight.
        const uint rafflesia = 2609, someEnemy = 2614;
        var state = State(SecondCoilTurn1, start: 10);
        Assert.Null(state.Phase);
        Assert.Null(ScanNames(state, 11, [someEnemy]));
        Assert.Equal((95.0, 1), ScanNames(state, 95, [rafflesia]));
        Assert.Equal((300.0, 2), ScanNames(state, 300.05, [rafflesia], new SeenCast(1, 0x9BD, 300, 304)));

        // Pulled at once, she has it from the pull.
        state = State(SecondCoilTurn1, start: 10);
        Assert.Equal(new PhaseStart(10, state.Fight.Phases[0], WithPull: true), state.Scanned(10.2, [], [new SeenEnemy(1, rafflesia)]));
    }

    [Fact]
    public void TheSameCastCanStartOnePhaseAfterAnother()
    {
        // The Manipulator's Mortal Revolution, as each of its legs breaks.
        const uint manipulator = 3772, mortalRevolution = 0x13E7, judgmentNisi = 0xF64;
        var state = State(FourthGordias);
        Assert.Equal((100.0, 2), ScanNames(state, 100.05, [], new SeenCast(1, mortalRevolution, 100, 106)));
        Assert.Null(ScanNames(state, 100.15, [], new SeenCast(1, mortalRevolution, 100, 106))); // the same one, scan after scan
        Assert.Null(ScanNames(state, 105.95, [], new SeenCast(1, mortalRevolution, 100.01, 106)));
        Assert.Null(ScanNames(state, 108, [manipulator]));
        Assert.Equal((250.0, 3), ScanNames(state, 250.05, [], new SeenCast(1, mortalRevolution, 250, 256)));

        // One missed: the fourth leg's own action tells it all the same.
        Assert.Equal((480.0, 4), ScanNames(state, 480.05, [manipulator], new SeenCast(1, judgmentNisi, 480, 483)));
        Assert.Equal((600.0, 5), ScanNames(state, 600.05, [], new SeenCast(1, mortalRevolution, 600, 606)));

        // In the last phase it is the enrage.
        Assert.Null(ScanNames(state, 900, [manipulator], new SeenCast(1, mortalRevolution, 900, 906)));
        Assert.Equal(5, state.Phase!.Number);
    }

    [Fact]
    public void ABossWhoLeavesAndComesBackStartsTheNextPhase()
    {
        const uint vampFatale = 0x4ADF, coffinmaker = 0x4AE0;
        var state = State(FirstHeavyweight);
        Assert.Null(Scan(state, 60, [vampFatale]));
        Assert.Null(Scan(state, 67.5, [])); // gone, but the second phase hasn't started yet

        // The scans could still see her as it starts.
        Assert.Equal((67.7, 2), Scan(state, 67.7, [vampFatale, coffinmaker]));
        Assert.Null(Scan(state, 67.8, [vampFatale, coffinmaker]));
        Assert.Null(Scan(state, 67.9, [coffinmaker]));
        Assert.Equal((120.1, 3), Scan(state, 120.1, [vampFatale, coffinmaker]));
        Assert.Null(Scan(state, 121, []));
        Assert.Null(Scan(state, 130, [vampFatale]));
    }

    [Fact]
    public void AFightOfItsOwnIsAllInItsPhase()
    {
        // Pallas Athena, pulled once Athena is dead, however late she is told.
        const uint pallasAthena = 0x3F35, ultima = 0x8682;
        var state = State(TwelfthCircle, start: 40);
        Assert.Equal(1, state.Phase!.Number);
        Assert.Equal(new PhaseStart(40, state.Fight.Phases[1], WithPull: true), state.Scanned(47.1, [new SeenCast(1, ultima, 47, 52)], []));
        Assert.Null(Scan(state, 48, [pallasAthena]));
    }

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
        Assert.Equal(new PhaseStart(200, state.Fight.Phases[1], WithPull: true), state.Scanned(200.1, [], [new SeenEnemy(kingThordan, 0)]));

        // From the start, he comes after minutes.
        state = State(Dragonsong, start: 200);
        Assert.Null(state.Scanned(200.1, [], [new SeenEnemy(serAdelphel, 0)]));
        Assert.Equal(new PhaseStart(340, state.Fight.Phases[1], WithPull: false), state.Scanned(340, [], [new SeenEnemy(kingThordan, 0)]));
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
        Assert.Equal(3, state.Phase!.Number);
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
    public void APrimalMustNotDieBeforeItHasAwakened()
    {
        const uint Garuda = 0x2212;
        const uint UltimaWeapon = 0x221E;
        const uint Woken = 1529;

        var state = State(WeaponsRefrain);
        Assert.False(state.MustLive(Garuda, 0.30, _ => false, _ => false)); // still a lot of her to go through
        Assert.True(state.MustLive(Garuda, 0.04, _ => false, _ => false));
        Assert.False(state.MustLive(Garuda, 0.04, s => s == Woken, _ => false));
        Assert.False(state.MustLive(UltimaWeapon, 0.04, _ => false, _ => false)); // the last boss may die
    }

    [Fact]
    public void AWolfMustNotDieWhileAPlayerNeedsItsFont()
    {
        const uint WolfOfWind = 0x472B;
        const uint WindborneEnd = 4392;

        var state = State(FourthCruiserweight);
        Assert.False(state.MustLive(WolfOfWind, 0.40, _ => false, s => s == WindborneEnd));
        Assert.True(state.MustLive(WolfOfWind, 0.20, _ => false, s => s == WindborneEnd));
        Assert.False(state.MustLive(WolfOfWind, 0.20, _ => false, _ => false)); // everyone is rid of it: kill it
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

    /// <summary>Everyone must be moving as Ordained Motion goes off: only those who cast can't act then.</summary>
    [Theory]
    [InlineData(Alexander, 18558, 19039)]
    [InlineData(DancingMad, 47889, 47889)] // Exdeath's Blizzard III
    [InlineData(FourthDeltascape, 0x23FC, 0x23FC)]
    public void OnlyHealersAndCastersAreHeldByHavingToMove(uint fight, uint action, uint resolves)
    {
        var healer = State(fight, casts: true);
        var tank = State(fight, casts: false);
        foreach (var state in new[] { healer, tank }) {
            Scan(state, 100.1, [], new SeenCast(3, action, 100, 103.7));
        }

        Assert.Null(healer.MustStop(102.6)); // time for a cast to end before
        Assert.NotNull(healer.MustStop(102.8));
        Assert.Null(tank.MustStop(102.8));
        healer.WentOff(104.05, resolves);
        Assert.Null(healer.MustStop(104.1));
    }

    [Theory]
    [InlineData(Role.Healer, true)]
    [InlineData(Role.MagicalRanged, true)]
    [InlineData(Role.PhysicalRanged, false)]
    [InlineData(Role.Melee, false)]
    [InlineData(Role.Tank, false)]
    public void HealersAndMagicalRangedCast(Role role, bool casts) => Assert.Equal(casts, Categories.Casts(role));

    /// <summary>The savage raids' two: the action that checks is the cast itself, going off.</summary>
    [Theory]
    [InlineData(SecondCoilTurn1, 0x9BD, 4.0)] // Blighted Bouquet
    [InlineData(SecondCoilTurn1, 0x79D, 4.0)]
    [InlineData(SecondCreator, 0x1AA4, 5.0)] // Gobsnick Leghops
    public void ThePlayerMustStopAsTheCastEnds(uint fight, uint action, double length)
    {
        var state = State(fight);
        Scan(state, 100.1, [], new SeenCast(3, action, 100, 100 + length));
        Assert.Null(state.MustStop(100 + length - 1.1));
        Assert.NotNull(state.MustStop(100 + length - 0.9));
        Scan(state, 100 + length + 0.05, []);
        Assert.NotNull(state.MustStop(100 + length + 0.1));
        state.WentOff(100 + length + 0.35, action);
        Assert.Null(state.MustStop(100 + length + 0.4));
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
