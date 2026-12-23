using System.Linq;
using AlwaysBeCasting.Analysis;
using Xunit;

namespace AlwaysBeCasting.Tests;

/// <summary>A GCD held for a cleanse (the user's example: Throttle in The Epic of Alexander's first phase).</summary>
public sealed class CleanseTests
{
    private const uint Esuna = 7568;
    private const uint Throttle = 700;
    private const double Margin = 0.1;

    /// <summary>A GCD at 0 (ready again at 2.5), the debuffs landing, then the next GCD.</summary>
    private static GapRecord Held(double landed, double next, uint nextId = Esuna, double recast = 2.5)
    {
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0, recast);
        sim.Advance(landed);
        for (var i = 0; i < 6; i++) {
            sim.Tracker.DebuffLanded(landed, Throttle);
        }

        sim.Gcd(next, recast, id: nextId);
        sim.Advance(next + 1);
        return Assert.Single(sim.Tracker.Gaps);
    }

    [Fact]
    public void AGcdHeldForDebuffsThatLandSoonIsForgiven()
    {
        // As in the user's pulls: the GCD ready 1.6 s before Throttle, the first Esuna half a second after it.
        var gap = Held(landed: 4.1, next: 4.65);
        Assert.Equal(2.15, gap.Delay, 3);
        Assert.Equal((4.1, Throttle), (gap.Cleanse!.Time, gap.Cleanse.StatusId));
        Assert.Equal(1.6, gap.HeldForCleanse, 3);
        Assert.True(gap.CleanseForgiven(Margin));
        Assert.True(gap.Forgiven(Margin));
        Assert.False(gap.LookAwayForgiven(Margin));

        // It is shown, and no time was lost.
        Assert.Equal([InfoFlag.Cleanse], gap.InfoFlags(Margin));
        Assert.Empty(gap.InfoFlags(Margin, mechanics: false));
        Assert.Equal(GapFlags.Cleanse, gap.FlagsAt(Margin));
        Assert.False(new GapFilter(Margin, Hidden: GapFlags.Cleanse).Shows(gap));
        var totals = CategoryTotals.Of([gap], Margin);
        Assert.Equal((0, 0.0, 1), (totals.TotalCount, totals.TotalTime, totals.CleanseCount));
        Assert.Equal(2.15, totals.CleanseTime, 3);
        Assert.Equal(2, CategoryTotals.Sum([totals, totals]).CleanseCount);
    }

    [Fact]
    public void AWholeGcdWouldHaveFitBeforeTheDebuffs()
    {
        // Ready 2.6 s before they landed: long enough for another GCD.
        var gap = Held(landed: 5.1, next: 5.5);
        Assert.NotNull(gap.Cleanse);
        Assert.False(gap.CleanseForgiven(Margin));
        Assert.Equal(1, CategoryTotals.Of([gap], Margin).TotalCount);
    }

    [Fact]
    public void TheCleanseMustFollowTheDebuffs()
    {
        Assert.True(Held(landed: 3.5, next: 4.5).CleanseForgiven(Margin)); // a second after
        Assert.Null(Held(landed: 3.5, next: 4.8).Cleanse); // that long after, they were no reason to wait
    }

    [Fact]
    public void OnlyACleanseWasHeldForIt()
    {
        Assert.Null(Held(landed: 4.1, next: 4.65, nextId: 3600).Cleanse); // a heal
        Assert.NotNull(Held(landed: 4.1, next: 4.65, nextId: 18318).Cleanse); // the blue mage's
    }

    [Theory]
    [InlineData(2.4, 3.3)] // the GCD ready 0.1 s after they landed
    [InlineData(1.9, 2.95)]
    public void AGcdThatCameReadyJustAfterTheDebuffsIsForgivenToo(double landed, double next)
    {
        // The user's 0.3 to 0.6 s each time: the same reaction as when the GCD was ready just before.
        var gap = Held(landed, next);
        Assert.Equal((landed, Throttle), (gap.Cleanse!.Time, gap.Cleanse.StatusId));
        Assert.Equal(0, gap.HeldForCleanse);
        Assert.Equal(next - 2.5, gap.Delay, 6);
        Assert.True(gap.CleanseForgiven(Margin));
        Assert.Equal([InfoFlag.Cleanse], gap.InfoFlags(Margin));
        Assert.Equal((0, 1), (CategoryTotals.Of([gap], Margin).TotalCount, CategoryTotals.Of([gap], Margin).CleanseCount));
    }

    [Fact]
    public void ACleanseOnTimeHasNothingToExplain()
    {
        // The debuffs landed while the GCD's recast ran, and the cleanse was queued for its end.
        var gap = Held(landed: 1.8, next: 2.51);
        Assert.Empty(gap.InfoFlags(Margin));
        Assert.Equal(GapFlags.None, gap.FlagsAt(Margin));
        Assert.Equal((0, 0), (CategoryTotals.Of([gap], Margin).TotalCount, CategoryTotals.Of([gap], Margin).CleanseCount));
    }

    [Fact]
    public void OlderDebuffsAreNoReasonToBeLate()
    {
        Assert.Null(Held(landed: 1.5, next: 3.3).Cleanse);
        Assert.Null(Held(landed: 2.4, next: 3.6).Cleanse); // 1.2 s after they landed
    }

    [Fact]
    public void ADebuffSeenJustAfterTheCleanseStillCounts()
    {
        // The party's debuffs are looked at ten times a second: the Esuna can come first.
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0);
        sim.Gcd(3.4, id: Esuna);
        Assert.Null(sim.Tracker.Gaps[0].Cleanse);
        sim.Tracker.DebuffLanded(3.45, Throttle);
        Assert.Equal(3.45, sim.Tracker.Gaps[0].Cleanse!.Time, 3);
        Assert.True(sim.Tracker.Gaps[0].CleanseForgiven(Margin));

        // The next one has nothing to do with it.
        sim.Gcd(6.4, id: Esuna);
        Assert.Null(sim.Tracker.Gaps[1].Cleanse);
    }

    [Fact]
    public void ACleanseStartedJustBeforeTheDebuffsLandCounts()
    {
        // Esuna's cast ends as they land, so nothing is lost waiting for them: the GCD ready at 2.5, the cast from 3.3, the
        // debuffs at 4.1.
        var sim = new TrackerSim(rtt: 0.05);
        sim.Gcd(0);
        sim.Gcd(3.3, cast: 1.0, id: Esuna);
        sim.Advance(4.1);
        sim.Tracker.DebuffLanded(4.1, Throttle);
        var gap = sim.Tracker.Gaps[0];
        Assert.Equal(4.1, gap.Cleanse!.Time, 3);
        Assert.True(gap.CleanseForgiven(Margin));

        // One that lands after the cast is over isn't what it was for.
        sim.Gcd(5.8, id: 3600);
        sim.Gcd(9.0, cast: 1.0, id: Esuna);
        sim.Advance(10.5);
        sim.Tracker.DebuffLanded(10.5, Throttle);
        Assert.Null(sim.Tracker.Gaps[^1].Cleanse);
    }

    [Fact]
    public void ACopyKeepsItsOwnCleanse()
    {
        var gap = Held(landed: 4.1, next: 4.65);
        var copy = gap.Clone();
        copy.Cleanse!.Time = 9;
        Assert.Equal(4.1, gap.Cleanse!.Time, 3);
    }

    [Fact]
    public void OnlyAHealersReportOfSuchAFightHasAnyUseForCleanses()
    {
        // The user: on a DPS or a tank the filter would be "unnecessary clutter", and so it is where every cleanse can wait.
        static FightReport Report(Role role, uint fight, bool followed = true, params GapRecord[] gaps) => new()
        {
            Role = role, TerritoryId = fight, Phases = followed ? [new ReachedPhase { Number = 1 }] : null, Gaps = [.. gaps],
        };

        var plain = new GapRecord();
        Assert.True(Report(Role.Healer, 887, gaps: plain).ShowsCleanses); // The Epic of Alexander
        Assert.False(Report(Role.Healer, 733, gaps: plain).ShowsCleanses); // the Unending Coil of Bahamut
        Assert.False(Report(Role.Healer, 1044, followed: false, plain).ShowsCleanses); // a dungeon
        Assert.False(Report(Role.Healer, 887, followed: false, plain).ShowsCleanses); // Fight Aware off for it
        Role[] others = [Role.Unknown, Role.Tank, Role.Melee, Role.PhysicalRanged, Role.MagicalRanged];
        Assert.All(others, r => Assert.False(Report(r, 887, gaps: plain).ShowsCleanses));

        // Except where there is one: the blue mage has a cleanse too, and 0.1.6.0 and 0.1.7.0 flagged them in any fight.
        var held = Held(landed: 4.1, next: 4.65);
        Assert.True(Report(Role.MagicalRanged, 887, followed: true, plain, held).ShowsCleanses);
        Assert.True(Report(Role.Healer, 1044, followed: false, plain, held).ShowsCleanses);
    }

    [Fact]
    public void HealersAndTheBlueMageCanCleanse()
    {
        uint[] cleansers = [24, 28, 33, 40, 36]; // white mage, scholar, astrologian, sage, blue mage
        Assert.All(cleansers, j => Assert.True(Cleansing.CanCleanse(j)));
        uint[] others = [19, 23, 25, 27, 35, 38, 41];
        Assert.DoesNotContain(true, others.Select(Cleansing.CanCleanse));
    }
}
