using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using Xunit;

namespace AlwaysBeCasting.Tests;

public class RulesTests
{
    [Theory]
    [InlineData(1, 1, Role.Tank)]
    [InlineData(2, 1, Role.Melee)]
    [InlineData(3, 2, Role.PhysicalRanged)]
    [InlineData(3, 4, Role.MagicalRanged)]
    [InlineData(4, 5, Role.Healer)]
    [InlineData(0, 0, Role.Unknown)]
    public void RolesFromClassJob(byte role, byte primaryStat, Role expected) =>
        Assert.Equal(expected, Categories.RoleFor(role, primaryStat));

    [Fact]
    public void MarginsPerRoleWithDefaults()
    {
        var misses = new MissSettings();
        Assert.Equal(0.05, misses.MarginSeconds(Role.Tank), 9);
        Assert.Equal(0.05, misses.MarginSeconds(Role.Melee), 9);
        Assert.Equal(0.05, misses.MarginSeconds(Role.PhysicalRanged), 9);
        Assert.Equal(0.1, misses.MarginSeconds(Role.MagicalRanged), 9);
        Assert.Equal(0.1, misses.MarginSeconds(Role.Healer), 9);
        Assert.Equal(0.1, misses.MarginSeconds(Role.Unknown), 9); // the most lenient
    }

    [Fact]
    public void MarginsAreClampedAndReset()
    {
        var misses = new MissSettings { TankMs = -5, HealerMs = 5000 };
        misses.Sanitize();
        Assert.Equal(0, misses.TankMs);
        Assert.Equal(MissSettings.MaxMs, misses.HealerMs);

        misses.Reset();
        Assert.Equal(MissSettings.DefaultTankMs, misses.TankMs);
        Assert.Equal(MissSettings.DefaultHealerMs, misses.HealerMs);
    }

    [Fact]
    public void OverlaySettingsAreClamped()
    {
        var overlay = new OverlaySettings { Scale = float.NaN, BackgroundAlpha = 7, Counters = (CategorySet)0xFFFF, SummarySeconds = -3 };
        overlay.Sanitize();
        Assert.Equal(1f, overlay.Scale);
        Assert.Equal(1f, overlay.BackgroundAlpha);
        Assert.Equal(CategorySet.All, overlay.Counters);
        Assert.Equal(0, overlay.SummarySeconds);

        overlay.SummarySeconds = 100000;
        overlay.Sanitize();
        Assert.Equal(OverlaySettings.MaxSummarySeconds, overlay.SummarySeconds);
        Assert.Equal(30, new OverlaySettings().SummarySeconds);
    }

    [Fact]
    public void AnUnknownOverlayModeOrLookIsTheFirstOne()
    {
        // As in a configuration a later version saved.
        var overlay = new OverlaySettings { Mode = (OverlayMode)9, Look = (OverlayLook)9, BandAlpha = float.NaN };
        overlay.Sanitize();
        Assert.Equal(OverlayMode.Detailed, overlay.Mode);
        Assert.Equal(OverlayLook.PartyList, overlay.Look);
        Assert.Equal(OverlaySettings.DefaultBandAlpha, overlay.BandAlpha);

        overlay = new OverlaySettings { Mode = OverlayMode.Simplified, Look = OverlayLook.Plain, BandAlpha = 2 };
        overlay.Sanitize();
        Assert.Equal((OverlayMode.Simplified, OverlayLook.Plain, 1f), (overlay.Mode, overlay.Look, overlay.BandAlpha));
    }

    [Fact]
    public void CategoriesFoldThreeOrMoreWeavesIntoMulti()
    {
        Assert.Equal(WeaveCategory.Pure, Categories.FromWeaves(0));
        Assert.Equal(WeaveCategory.Double, Categories.FromWeaves(2));
        Assert.Equal(WeaveCategory.Multi, Categories.FromWeaves(3));
        Assert.Equal(WeaveCategory.Multi, Categories.FromWeaves(9));
        Assert.True(CategorySet.All.Contains(WeaveCategory.OverWeaving));
        Assert.False((CategorySet.Pure | CategorySet.Double).Contains(WeaveCategory.Single));
        Assert.Equal(5, Categories.All.Length);
    }

    [Theory]
    [InlineData(1.5, 0, new uint[] { 167 }, new uint[] { 167 })] // Swiftcast made a 1.5s spell instant
    [InlineData(1.5, 1.44, new uint[] { 167 }, null)] // held, not used: the spell was hardcast
    [InlineData(0, 0, new uint[] { 167, 841 }, null)] // an instant GCD: nothing to shorten
    [InlineData(8, 5.3, new uint[] { 841 }, new uint[] { 841 })] // Lightspeed takes 2.5s off a raise
    [InlineData(1.5, 1.15, new uint[] { 167 }, null)] // haste and speed alone don't make it a cast buff's
    [InlineData(0, 0, new uint[] { 157 }, new uint[] { 157 })] // Presence of Mind: haste on every GCD
    [InlineData(1.5, 0, new uint[] { 157, 841, 49 }, new uint[] { 157, 841 })] // another status isn't kept
    public void BuffsThatChangedTheGcd(double baseCast, double cast, uint[] statuses, uint[]? expected)
    {
        var found = TimingBuffs.Of(baseCast, cast, statuses);
        if (expected is null) {
            Assert.Null(found);
        }
        else {
            Assert.Equal(expected, found!);
        }
    }

    [Fact]
    public void BuffListsDontOverlap()
    {
        Assert.Empty(TimingBuffs.Cast.Intersect(TimingBuffs.Haste));
        Assert.True(TimingBuffs.Contains(167));
        Assert.True(TimingBuffs.Contains(738));
        Assert.False(TimingBuffs.Contains(1878)); // Divination: damage, not timing
    }

    [Fact]
    public void SavedCountersKeepTheirBits()
    {
        // Saved by number: 0.1.0.0's Triple (8) is Multi now, its Quad (16) Over weaving.
        Assert.Equal(8, (int)CategorySet.Multi);
        Assert.Equal(16, (int)CategorySet.OverWeaving);
        Assert.Equal(31, (int)CategorySet.All);
    }

    [Fact]
    public void OverWeavingFollowsTheCastAndTheLocks()
    {
        // A hardcast that leaves no room: 2.5 s cast + 0.1 s tax, then one weave.
        var hardcast = Gap(delay: 0.6, weaves: 1, expected: 2.6);
        hardcast.Actions[0].CastTime = 2.5;
        hardcast.Actions[0].Lock = 0.1;
        hardcast.Actions[1].Lock = 0.6;
        Assert.Equal(3.2, hardcast.WeaveTime, 9);
        Assert.Equal(WeaveCategory.OverWeaving, hardcast.Category);

        // Three weaves with 0.6 s locks fit 2.5 s (2.4), not 2.3 s.
        Assert.Equal(WeaveCategory.Multi, Gap(delay: 0, weaves: 3).Category);
        Assert.Equal(WeaveCategory.OverWeaving, Gap(delay: 0.2, weaves: 3, expected: 2.3).Category);

        // A long lock from the server: two weaves of 0.8 s after a 0.6 s GCD need 2.2 s.
        var longLocks = Gap(delay: 0, weaves: 2, expected: 2.1);
        longLocks.Actions[1].Lock = 0.8;
        longLocks.Actions[2].Lock = 0.8;
        Assert.Equal(WeaveCategory.OverWeaving, longLocks.Category);

        // Pure can't be over woven, and a cancelled cast isn't a weave.
        Assert.Equal(WeaveCategory.Pure, Gap(delay: 3, weaves: 0, expected: 0.5).Category);
        var cancelled = Gap(delay: 1, weaves: 0);
        cancelled.Actions.Insert(1, new ActionRecord { Id = 3, Gcd = true, Cancelled = true, CastTime = 2.0, Time = 2.5 });
        Assert.Equal(0, cancelled.Weaves);
        Assert.Equal(WeaveCategory.Pure, cancelled.Category);
    }

    [Theory]
    [InlineData(0.12, 0.07, true, true)] // 50 ms late without its 70 ms of lag: within 100 ms
    [InlineData(0.22, 0.07, true, false)] // 150 ms late without its lag: late anyway
    [InlineData(0.09, 0.00, false, false)] // within the margin
    [InlineData(0.10, 0.00, false, false)] // exactly the margin
    public void LateIsTheWholeDelayAndLagOnlyIsMarked(double delay, double lag, bool late, bool lagOnly)
    {
        var gap = Lagged(delay, lag);
        Assert.Equal(lag, gap.Lag, 9);
        Assert.Equal(late, gap.IsMiss(0.1));
        Assert.Equal(lagOnly, gap.LateOnlyFromLag(0.1));
    }

    [Fact]
    public void TheOverlayCountsOnlyThePlayersPart()
    {
        // A: 70 ms of lag made it late (50 ms without). B: 150 ms late even without its 70 ms of lag.
        var gaps = new List<GapRecord> { Lagged(0.12, 0.07), Lagged(0.22, 0.07) };

        var all = CategoryTotals.Of(gaps, 0.1);
        Assert.Equal(2, all.TotalCount);
        Assert.Equal(0.34, all.TotalTime, 9);
        Assert.Equal(1, all.LagOnlyCount);
        Assert.Equal(0.14, all.Lag, 9);

        var players = CategoryTotals.Of(gaps, 0.1, playerOnly: true);
        Assert.Equal(1, players.TotalCount);
        Assert.Equal(1, players.Count(WeaveCategory.Pure));
        Assert.Equal(0.15, players.Time(WeaveCategory.Pure), 9);
        Assert.Equal(0.15, players.TotalTime, 9);
        Assert.Equal([false, true], gaps.Select(g => g.LateByPlayer(0.1)));
    }

    [Fact]
    public void ALateGcdALookAwayForgivesLosesNoTime()
    {
        // 1.5 s late after a gaze, within a 2.5 s GCD and 100 ms: listed, but in no total. 2.7 s late: it counts.
        var forgiven = Lagged(1.5, 0.07);
        forgiven.Actions[0].Recast = 2.5;
        forgiven.LookAways.Add(new LookAwayFlag { Time = 2.0, ActionId = 500 });
        forgiven.RangeFlags.Add(new RangeFlag { Time = 1, MessageId = 565 });
        var tooLate = Gap(delay: 2.7, weaves: 1);
        tooLate.Actions[0].Recast = 2.5;
        tooLate.LookAways.Add(new LookAwayFlag { Time = 3.0, ActionId = 500 });
        var late = Gap(delay: 0.3, weaves: 0);

        var totals = CategoryTotals.Of([forgiven, tooLate, late], 0.1);
        Assert.Equal(2, totals.TotalCount);
        Assert.Equal(3.0, totals.TotalTime, 9);
        Assert.Equal(3.0, totals.TotalPlayerTime, 9);
        Assert.Equal(0, totals.Lag, 9);
        Assert.Equal(0, totals.OutOfRangeCount);
        Assert.Equal(1, totals.LookAwayCount);
        Assert.Equal(1.5, totals.LookAwayTime, 9);

        // The report still lists it, and the overlay has it neither.
        Assert.True(new GapFilter(0.1).IsListed(forgiven));
        Assert.Equal(2, CategoryTotals.Of([forgiven, tooLate, late], 0.1, playerOnly: true).TotalCount);
        Assert.False(forgiven.LateByPlayer(0.1));
        Assert.True(tooLate.LateByPlayer(0.1));

        var duty = CategoryTotals.Sum([totals, totals]);
        Assert.Equal(2, duty.LookAwayCount);
        Assert.Equal(3.0, duty.LookAwayTime, 9);

        // At a 1 s margin the gaze's row is forgiven up to 3.5 s: the 2.7 s one too.
        Assert.Equal(2, CategoryTotals.Of([forgiven, tooLate, late], 1.0).LookAwayCount);
    }

    [Fact]
    public void ADutysTotalsAreItsFightsAddedUp()
    {
        // A healer's fight at 100 ms and a tank's at 50 ms: each at its own margin.
        var healer = CategoryTotals.Of([Lagged(0.12, 0.07), Gap(0.08, 1)], 0.1);
        var tank = CategoryTotals.Of([Gap(0.08, 1), Gap(0.3, 2)], 0.05);
        var duty = CategoryTotals.Sum([healer, tank]);

        Assert.Equal(3, duty.TotalCount);
        Assert.Equal(0.5, duty.TotalTime, 9);
        Assert.Equal(1, duty.Count(WeaveCategory.Pure));
        Assert.Equal(1, duty.Count(WeaveCategory.Single));
        Assert.Equal(0.3, duty.Time(WeaveCategory.Double), 9);
        Assert.Equal(1, duty.LagOnlyCount);
        Assert.Equal(healer.Lag + tank.Lag, duty.Lag, 9);
        Assert.Equal(healer.TotalPlayerTime + tank.TotalPlayerTime, duty.TotalPlayerTime, 9);
        Assert.Equal(0.05, duty.PlayerTime(WeaveCategory.Pure), 9);
        Assert.Equal(0.07, duty.LagTime(WeaveCategory.Pure), 9);
    }

    [Fact]
    public void TotalsSplitTheTimeLostIntoThePlayersPartAndTheLag()
    {
        // The user's example: 0.58s late, 0.31s of it lag, so 0.27s theirs.
        var lagged = Lagged(0.58, 0.31);
        var doubled = Gap(delay: 0.2, weaves: 2);
        var flagged = Lagged(0.3, 0.1);
        flagged.RangeFlags.Add(new RangeFlag { Time = 1, MessageId = 565 });
        var notLate = Gap(delay: 0.02, weaves: 0);
        notLate.RangeFlags.Add(new RangeFlag { Time = 2, MessageId = 566 });

        var totals = CategoryTotals.Of([lagged, doubled, flagged, notLate], 0.05);
        Assert.Equal(0.88, totals.Time(WeaveCategory.Pure), 9);
        Assert.Equal(0.47, totals.PlayerTime(WeaveCategory.Pure), 9);
        Assert.Equal(0.41, totals.LagTime(WeaveCategory.Pure), 9);
        Assert.Equal(0.2, totals.PlayerTime(WeaveCategory.Double), 9);
        Assert.Equal(0, totals.LagTime(WeaveCategory.Double), 9);
        Assert.Equal(1.08, totals.TotalTime, 9);
        Assert.Equal(0.67, totals.TotalPlayerTime, 9);
        Assert.Equal(totals.TotalTime, totals.TotalPlayerTime + totals.Lag, 9);

        // Out of range: the late ones only, the player's part.
        Assert.Equal(1, totals.OutOfRangeCount);
        Assert.Equal(0.2, totals.OutOfRangePlayerTime, 9);
    }

    [Fact]
    public void ReportFlagFiltersHideRowsButNotTheTotals()
    {
        var lagOnly = Lagged(0.12, 0.07); // 50 ms late without its lag: within 100 ms
        var late = Lagged(0.22, 0.07); // 150 ms late without its lag
        var flagged = Lagged(0.12, 0.07);
        flagged.RangeFlags.Add(new RangeFlag { Time = 1, MessageId = 565 });
        var gaps = new List<GapRecord> { lagOnly, late, flagged };

        var all = new GapFilter(0.1);
        Assert.True(all.Shows(lagOnly));
        Assert.Equal(GapFlags.LagOnly, all.FlagsOf(lagOnly));
        Assert.Equal(GapFlags.None, all.FlagsOf(late));
        Assert.Equal(GapFlags.LagOnly | GapFlags.OutOfRange, all.FlagsOf(flagged));
        Assert.Equal(3, all.Totals(gaps).TotalCount);

        var noLagOnly = new GapFilter(0.1, Hidden: GapFlags.LagOnly);
        Assert.True(noLagOnly.IsLate(lagOnly));
        Assert.False(noLagOnly.Shows(lagOnly));
        Assert.True(noLagOnly.Shows(late));
        Assert.False(noLagOnly.Shows(flagged)); // any hidden flag hides the row
        Assert.Equal(3, noLagOnly.Totals(gaps).TotalCount); // the time lost still counts them

        var noRange = new GapFilter(0.1, Hidden: GapFlags.OutOfRange);
        Assert.True(noRange.Shows(lagOnly));
        Assert.False(noRange.Shows(flagged));
    }

    [Fact]
    public void UntickingNoneHidesTheRowsWithNothingInTheirInfoColumn()
    {
        var plain = Lagged(0.22, 0.07); // late, and nothing to flag
        var lagOnly = Lagged(0.12, 0.07);
        var ranged = Lagged(0.22, 0.07);
        ranged.RangeFlags.Add(new RangeFlag { Time = 1, MessageId = 565 });
        var overWoven = Gap(delay: 0.2, weaves: 3, expected: 2.3);
        var restarted = Lagged(0.22, 0.07);
        restarted.RecastLag = 0.05;
        var gaps = new List<GapRecord> { plain, lagOnly, ranged, overWoven, restarted };

        var all = new GapFilter(0.1);
        var flaggedOnly = new GapFilter(0.1, ShowUnflagged: false);
        Assert.All(gaps, gap => Assert.True(all.Shows(gap)));
        Assert.False(flaggedOnly.Shows(plain));
        Assert.True(flaggedOnly.Shows(lagOnly));
        Assert.True(flaggedOnly.Shows(ranged));
        Assert.True(flaggedOnly.Shows(overWoven)); // over weaving is in the Info column too
        Assert.False(flaggedOnly.Shows(restarted)); // its flag shows only with the debug window's option
        Assert.True((flaggedOnly with { ListTimerRestarts = true }).Shows(restarted));
        Assert.Equal(all.Totals(gaps).TotalCount, flaggedOnly.Totals(gaps).TotalCount); // the time lost still counts them

        // The same rows as the Info column draws something for.
        foreach (var view in new[] { all, all with { ListTimerRestarts = true } }) {
            Assert.All(gaps, gap => Assert.Equal(gap.InfoFlags(view.Margin, view.ListTimerRestarts).Count > 0, view.HasInfo(gap)));
        }
    }

    [Fact]
    public void TheServersLagIsTheAverageOfTheActionsBeforeTheGcdReady()
    {
        // The leading GCD at 0 (80 ms of lag), two weaves (40 and 120 ms), the GCD ready at 2.5, a weave after it
        // (300 ms, too late to count) and the trailing GCD (its lag is the next gap's).
        var gap = Gap(delay: 1.0, weaves: 3);
        gap.Actions[0].Response = 0.08;
        gap.Actions[1].Response = 0.04;
        gap.Actions[2].Response = 0.12;
        gap.Actions[3].Time = 2.6;
        gap.Actions[3].Response = 0.3;
        gap.Actions[^1].Response = 0.5;
        var lag = gap.AverageLag!.Value;
        Assert.Equal(0.08, lag.Average, 9);
        Assert.Equal(3, lag.Count);

        // A cancelled cast has no lag of its own; an action with no answer seen isn't counted.
        gap.Actions[1].Cancelled = true;
        gap.Actions[2].Response = null;
        Assert.Equal((0.08, 1), gap.AverageLag);

        gap.Actions[0].Response = null;
        Assert.Null(gap.AverageLag);
    }

    [Theory]
    [InlineData(0.049, Severity.Normal)]
    [InlineData(0.050, Severity.Warning)]
    [InlineData(0.150, Severity.Warning)]
    [InlineData(0.151, Severity.Bad)]
    public void LagColoursFollowTheUsersThresholds(double averageLag, Severity severity) =>
        Assert.Equal(severity, Severities.OfLag(averageLag));

    [Theory]
    [InlineData(0.249, 0.05, Severity.Normal)]
    [InlineData(0.25, 0.05, Severity.Warning)]
    [InlineData(0.5, 0.05, Severity.Warning)]
    [InlineData(0.51, 0.05, Severity.Bad)]
    [InlineData(0.9, 0.1, Severity.Warning)] // a healer's 100 ms margin: yellow from 500 ms, red over 1 s
    [InlineData(0, 0, Severity.Normal)]
    public void PlayerDelayColoursFollowTheMargin(double playerDelay, double margin, Severity severity) =>
        Assert.Equal(severity, Severities.OfPlayerDelay(playerDelay, margin));

    [Fact]
    public void IdleBeforeDowntimeIsThePlayersEvenAfterLag()
    {
        // Lag held the player 0.1 s past the GCD ready; then 0.2 s free with no GCD before the downtime.
        var gap = new GapRecord { Expected = 2.5, Between = 2.8, Delay = 0.3, Clipping = 0.1, BeforeDowntime = true };
        gap.Actions.Add(new ActionRecord { Id = 1, Gcd = true, Lock = 0.6, LockedUntil = 2.6 });
        Assert.Equal(0.1, gap.Lag, 9);
        Assert.True(gap.LateOnlyFromLag(0.25)); // 0.2 s without the lag, and 0.2 s idle: both within 250 ms

        var step = Assert.Single(gap.SlowSteps(0.05));
        Assert.Equal((-1, 0), (step.Action, step.ActionCount));
        Assert.Equal(0.2, step.Wait, 9);
        Assert.False(gap.LateOnlyFromLag(0.25, stepMargin: 0.05));
    }

    [Fact]
    public void ACancelledCastStartedAsTheGcdWasReadyIsNotSlow()
    {
        // The user's log: Malefic queued for the GCD ready at 2.395, cancelled 0.43 s in, then Lady of Crowns, then Malefic.
        ActionRecord Malefic(double time) => new() { Id = 16555, Gcd = true, Time = time, CastTime = 1.437, Recast = 2.395, Lock = 0.1, Response = 0 };
        var cancelled = Malefic(2.399);
        cancelled.Cancelled = true;
        cancelled.CancelledAt = 2.829;
        var gap = new GapRecord { Expected = 2.395, Between = 3.52, Delay = 1.125 };
        gap.Actions.AddRange([Malefic(0), cancelled,
            new ActionRecord { Id = 7445, Time = 2.864, Lock = 0.6, Response = 0.05 }, Malefic(3.52)]);

        // A GCD can't come before it is ready: the 0.86 s the player waited for it aren't theirs, nor the next one's.
        Assert.Empty(gap.SlowSteps(0.1));

        // Started late, it is.
        cancelled.Time = 2.6;
        var step = Assert.Single(gap.SlowSteps(0.1));
        Assert.Equal((1, 0), (step.Action, step.ActionCount));
        Assert.Equal(0.205, step.Wait, 6);

        // A weave ahead of it only had to fit before the GCD was ready, whatever came of the cast.
        cancelled.Time = 2.399;
        gap.Actions.Insert(1, new ActionRecord { Id = 3614, Time = 1.7, Lock = 0.6, Response = 0.05 });
        Assert.Empty(gap.SlowSteps(0.1));
        gap.Actions[1].Time = 1.95; // 0.41 s after the player was free, and over 0.21 s after the GCD was ready
        Assert.Equal((1, 1), (gap.SlowSteps(0.1)[0].Action, gap.SlowSteps(0.1)[0].ActionCount));
    }

    [Fact]
    public void AfterDowntimeTheFirstGcdIsCheckedToo()
    {
        // A second to target and start, and the GCD 0.1 s after that.
        var gap = new GapRecord { Time = 10, Expected = 1.0, Between = 1.1, Delay = 0.1, AfterDowntime = true, ReturnGrace = 1.0 };
        gap.Actions.Add(new ActionRecord { Id = 1, Gcd = true, Time = 11.1 });
        var step = Assert.Single(gap.SlowSteps(0.05));
        Assert.Equal(0, step.Action);
        Assert.Equal(0.1, step.Wait, 9);
        Assert.True(gap.ActedInTime(0.1));
    }

    [Fact]
    public void ALookAwayIsFlaggedFirstButNotOnTheOverlay()
    {
        var gazed = Lagged(0.12, 0.07); // late only because of lag at 100 ms
        gazed.LookAways.Add(new LookAwayFlag { Time = 1.5, ActionId = 500 });
        Assert.Equal([InfoFlag.LookAway, InfoFlag.LagOnly], gazed.InfoFlags(0.1));
        Assert.Equal([InfoFlag.LagOnly], gazed.InfoFlags(0.1, mechanics: false));
        Assert.Equal(GapFlags.LookAway | GapFlags.LagOnly, gazed.FlagsAt(0.1));

        Assert.True(new GapFilter(0.1).Shows(gazed));
        Assert.False(new GapFilter(0.1, Hidden: GapFlags.LookAway).Shows(gazed));

        var copy = gazed.Clone();
        copy.LookAways[0].Time = 9;
        Assert.Equal(1.5, gazed.LookAways[0].Time);
    }

    [Fact]
    public void ALookAwayForgivesUpToAGcdPlusTheMargin()
    {
        var gap = Gap(delay: 2.6, weaves: 0);
        gap.Actions[0].Recast = 2.5;
        Assert.False(gap.LookAwayForgiven(0.1)); // no look-away

        gap.LookAways.Add(new LookAwayFlag { Time = 2.0, ActionId = 500 });
        Assert.True(gap.LookAwayForgiven(0.1)); // a 2.5 s GCD and the 100 ms margin
        gap.Delay = 2.61;
        Assert.False(gap.LookAwayForgiven(0.1));
        gap.Delay = 0.05;
        Assert.False(gap.LookAwayForgiven(0.1)); // not late
    }

    [Fact]
    public void AGapsGcdIsItsLeadingOneOrAfterDowntimeItsTrailingOne()
    {
        var gap = Gap(delay: 2.55, weaves: 0);
        gap.Actions[0].Recast = 2.4;
        gap.Actions[1].Recast = 2.1;
        gap.LookAways.Add(new LookAwayFlag { Time = 2.0, ActionId = 500 });
        Assert.Equal(2.4, gap.GcdRecast);
        Assert.False(gap.LookAwayForgiven(0.1)); // over 2.4 s and 100 ms

        gap.AfterDowntime = true;
        Assert.Equal(2.1, gap.GcdRecast);

        gap.BeforeDowntime = true; // between two downtimes: no GCD, so the usual 2.5 s
        Assert.Null(gap.GcdRecast);
        Assert.True(gap.LookAwayForgiven(0.1));
    }

    [Fact]
    public void OlderReportsHadHalfASecondAfterDowntime()
    {
        var report = new FightReport { Format = 3 };
        var after = Gap(delay: 0.2, weaves: 0, expected: 0.5);
        after.AfterDowntime = true;
        report.Gaps.Add(after);
        report.Gaps.Add(Gap(delay: 0.2, weaves: 0));
        report.Upgrade();

        Assert.Equal(FightReport.CurrentFormat, report.Format);
        Assert.Equal(0.5, report.Gaps[0].ReturnGrace);
        Assert.Equal(0, report.Gaps[1].ReturnGrace);
    }

    [Fact]
    public void InfoFlagsComeInTheColumnsOrder()
    {
        var flagged = Lagged(0.12, 0.07); // late only because of lag at 100 ms
        flagged.RangeFlags.Add(new RangeFlag { Time = 1, MessageId = 565 });
        Assert.Equal([InfoFlag.OutOfRange, InfoFlag.LagOnly], flagged.InfoFlags(0.1));
        Assert.Equal([InfoFlag.OutOfRange], flagged.InfoFlags(0.2)); // not late at 200 ms

        var knockedBack = Gap(delay: 0.3, weaves: 0);
        knockedBack.Actions.Insert(1, new ActionRecord { Id = 3, Gcd = true, Cancelled = true, CancelCause = CancelCause.Knockback });
        Assert.Equal([InfoFlag.CancelledByFight], knockedBack.InfoFlags(0.05));
        knockedBack.Actions[1].CancelCause = CancelCause.None;
        Assert.Equal([InfoFlag.Cancelled], knockedBack.InfoFlags(0.05));

        var idle = Gap(delay: 0.3, weaves: 0);
        idle.BeforeDowntime = true;
        idle.RecastLag = 0.05;
        Assert.Equal([InfoFlag.IdleBeforeDowntime], idle.InfoFlags(0.05));
        Assert.Equal([InfoFlag.IdleBeforeDowntime, InfoFlag.TimerRestart], idle.InfoFlags(0.05, timerRestart: true));
    }

    [Fact]
    public void SortingByIconsGroupsTheSameOnesAndLeavesRowsWithNoneLast()
    {
        // The Info column: rows at 1 to 5 s with out of range, nothing, late only because of lag, out of range, both.
        var keys = new Dictionary<double, InfoFlag[]>
        {
            [1] = [InfoFlag.OutOfRange],
            [2] = [],
            [3] = [InfoFlag.LagOnly],
            [4] = [InfoFlag.OutOfRange],
            [5] = [InfoFlag.OutOfRange, InfoFlag.LagOnly],
        };
        var rows = keys.Keys.Select(t => Gap(delay: 0.3, weaves: 0, time: t)).ToList();

        var up = RowGroups.Order(rows, g => keys[g.Time], Comparer<InfoFlag>.Default, descending: false);
        Assert.Equal([1, 4, 5, 3, 2], up.Select(g => g.Time));
        var down = RowGroups.Order(rows, g => keys[g.Time], Comparer<InfoFlag>.Default, descending: true);
        Assert.Equal([3, 5, 1, 4, 2], down.Select(g => g.Time)); // the groups reversed, each in fight order, none still last

        // The Buffs column: the same statuses together, whatever order they came in.
        rows[0].Actions[0].Buffs = [167, 841];
        rows[2].Actions[^1].Buffs = [841];
        rows[2].Actions[0].Buffs = [167];
        rows[3].Actions[0].Buffs = [841];
        Assert.Equal([167u, 841u], rows[0].BuffIds);
        Assert.Equal([167u, 841u], rows[2].BuffIds);
        var buffs = RowGroups.Order(rows, g => g.BuffIds.Order().ToList(), Comparer<uint>.Default, descending: false);
        Assert.Equal([1, 3, 4, 2, 5], buffs.Select(g => g.Time));
    }

    [Fact]
    public void FlagsFollowWhatTheInfoColumnShows()
    {
        var cancelled = Gap(delay: 0.3, weaves: 1);
        cancelled.Actions[1].Cancelled = true;
        Assert.Equal(GapFlags.CancelledCast, cancelled.FlagsAt(0.05));

        var refused = Gap(delay: 0.3, weaves: 1);
        refused.Actions[1].RejectedAt = 1;
        refused.Actions[1].Cancelled = true;
        Assert.Equal(GapFlags.RefusedAction, refused.FlagsAt(0.05)); // refused, not a cancelled cast

        // Idle before downtime: only when late.
        var idle = Gap(delay: 0.3, weaves: 0);
        idle.BeforeDowntime = true;
        Assert.Equal(GapFlags.Downtime, idle.FlagsAt(0.05));
        Assert.Equal(GapFlags.None, idle.FlagsAt(0.5));

        // The GCD timer restart is a row's flag only with the debug option.
        var restarted = Gap(delay: 0.3, weaves: 0);
        restarted.RecastLag = 0.05;
        Assert.Equal(GapFlags.TimerRestart, restarted.FlagsAt(0.05));
        Assert.Equal(GapFlags.None, new GapFilter(0.05).FlagsOf(restarted));
        Assert.True(new GapFilter(0.05, Hidden: GapFlags.TimerRestart).Shows(restarted));
        Assert.False(new GapFilter(0.05, Hidden: GapFlags.TimerRestart, ListTimerRestarts: true).Shows(restarted));
    }

    [Fact]
    public void ReportFiltersByPlayerDelayLagAndCategory()
    {
        var noLag = Gap(delay: 0.3, weaves: 0);
        var lagged = Lagged(0.3, 0.12); // 180 ms the player's
        var doubled = Gap(delay: 0.3, weaves: 2);

        Assert.True(new GapFilter(0.05).Shows(noLag));
        Assert.True(new GapFilter(0.05, MinLagMs: 100).Shows(lagged));
        Assert.False(new GapFilter(0.05, MinLagMs: 100).Shows(noLag));
        Assert.False(new GapFilter(0.05, MinLagMs: 150).Shows(lagged));
        Assert.True(new GapFilter(0.05, MinPlayerMs: 180).Shows(lagged)); // equal or above
        Assert.False(new GapFilter(0.05, MinPlayerMs: 200).Shows(lagged));
        Assert.True(new GapFilter(0.05, MinPlayerMs: 200).Shows(noLag));
        Assert.True(new GapFilter(0.05, Shown: CategorySet.Double).Shows(doubled));
        Assert.False(new GapFilter(0.05, Shown: CategorySet.Double).Shows(noLag));
        Assert.False(new GapFilter(0.5).Shows(doubled)); // within a 500 ms margin
    }

    [Fact]
    public void TimerRestartsAreListedOnlyWhenAsked()
    {
        // Hyosho Ranryu: the server restarted the GCD timer, and the next GCD came 20 ms after it ended.
        var restarted = Gap(delay: 0.02, weaves: 0, expected: 1.551);
        restarted.RecastLag = 0.051;
        restarted.RecastRestart = 0.051;
        var plain = Gap(delay: 0.02, weaves: 0);
        Assert.True(restarted.TimerRestarted);
        Assert.False(plain.TimerRestarted);

        Assert.False(new GapFilter(0.05).IsListed(restarted));
        var debug = new GapFilter(0.05, ListTimerRestarts: true);
        Assert.True(debug.Shows(restarted));
        Assert.False(debug.IsListed(plain));
        Assert.Equal(0, debug.Totals([restarted, plain]).TotalCount); // listed, not late
    }

    [Fact]
    public void GapsAtDowntimeHaveNoLeadingOrNoTrailingGcd()
    {
        // Cut by downtime: the GCD and a weave, no GCD after.
        var before = new GapRecord { Delay = 1.0, Expected = 2.5, Clipping = 0.2, BeforeDowntime = true };
        before.Actions.Add(new ActionRecord { Id = 1, Gcd = true, Response = 0.05 });
        before.Actions.Add(new ActionRecord { Id = 100, Time = 2.0, Response = 0.1 });
        Assert.Same(before.Actions[0], before.Leading);
        Assert.Equal(1, before.Weaves);
        Assert.Equal(1.2, before.WeaveTime, 9);
        Assert.Equal(0.15, before.Lag, 9); // the weave's wait counts: there's no trailing GCD

        // After downtime: a weave, then the GCD.
        var after = new GapRecord { Delay = 0.4, Expected = 0.5, Clipping = 0.4, AfterDowntime = true };
        after.Actions.Add(new ActionRecord { Id = 100, Time = 10.1, Response = 0.1 });
        after.Actions.Add(new ActionRecord { Id = 2, Gcd = true, Time = 10.9, Response = 3 });
        Assert.Null(after.Leading);
        Assert.Equal(1, after.Weaves);
        Assert.Equal(0.6, after.WeaveTime, 9);
        Assert.Equal(WeaveCategory.OverWeaving, after.Category);
        Assert.Equal(0.1, after.Lag, 9); // not the GCD's own wait

        // Neither: back from downtime, nothing used, gone again.
        var idle = new GapRecord { Delay = 2.5, Expected = 0.5, BeforeDowntime = true, AfterDowntime = true };
        Assert.Equal(0, idle.Weaves);
        Assert.Equal(0, idle.WeaveTime, 9);
        Assert.Equal(WeaveCategory.Pure, idle.Category);
    }

    [Fact]
    public void ALimitBreakIsNotAWeave()
    {
        var gap = Gap(delay: 0.5, weaves: 1);
        gap.Actions[1].LimitBreak = true;
        gap.Actions[1].Lock = 3.1;
        Assert.Equal(0, gap.Weaves);
        Assert.Equal(WeaveCategory.Pure, gap.Category);
    }

    [Fact]
    public void ReportsFromBeforeDropGapsAcrossDowntime()
    {
        var report = new FightReport { Format = 1 };
        report.Gaps.Add(Gap(delay: 0.3, weaves: 0));
        var across = Gap(delay: 2.0, weaves: 0);
        across.Downtime = 18;
        report.Gaps.Add(across);

        report.Upgrade();
        Assert.Equal(FightReport.CurrentFormat, report.Format);
        Assert.DoesNotContain(across, report.Gaps);
        Assert.Single(report.Gaps);

        // A current report keeps what it has.
        var current = new FightReport();
        current.Gaps.Add(across);
        current.Upgrade();
        Assert.Single(current.Gaps);
    }

    [Fact]
    public void ReportsFrom0132MoveARestartedGcdTimerOutOfTheDelay()
    {
        // 0.1.3.2 counted the 85 ms the server's restart added as delay, and as lag: 100 ms late, late only from lag.
        var report = new FightReport { Format = 2 };
        var hyosho = Gap(delay: 0.1, weaves: 0);
        hyosho.Expected = 1.5;
        hyosho.Between = 1.6;
        hyosho.RecastLag = 0.085;
        hyosho.Clipping = 0.02;
        var other = Gap(delay: 0.3, weaves: 0);
        report.Gaps.Add(hyosho);
        report.Gaps.Add(other);

        report.Upgrade();
        Assert.Equal(FightReport.CurrentFormat, report.Format);
        Assert.Equal(1.585, hyosho.Expected, 9);
        Assert.Equal(0.015, hyosho.Delay, 9);
        Assert.Equal(0.015, hyosho.Clipping, 9);
        Assert.Equal(0.085, hyosho.RecastLag, 9);
        Assert.Equal(0.085, hyosho.RecastRestart!.Value, 9);
        Assert.False(hyosho.IsMiss(0.05));
        Assert.Equal(0.3, other.Delay, 9);
        Assert.Null(other.RecastRestart);

        // Once is enough.
        report.Upgrade();
        Assert.Equal(0.015, hyosho.Delay, 9);
    }

    [Fact]
    public void TotalsCountOnlyMisses()
    {
        var gaps = new List<GapRecord>
        {
            Gap(delay: 0.5, weaves: 0),  // miss, pure
            Gap(delay: 0.02, weaves: 0), // under the margin
            Gap(delay: 0.3, weaves: 2),  // miss, double
            Gap(delay: 0.2, weaves: 2),  // miss, double
            Gap(delay: 1.0, weaves: 6),  // miss, over weaving
        };

        var totals = CategoryTotals.Of(gaps, 0.05);
        Assert.Equal(1, totals.Count(WeaveCategory.Pure));
        Assert.Equal(0.5, totals.Time(WeaveCategory.Pure), 9);
        Assert.Equal(2, totals.Count(WeaveCategory.Double));
        Assert.Equal(0.5, totals.Time(WeaveCategory.Double), 9);
        Assert.Equal(1, totals.Count(WeaveCategory.OverWeaving));
        Assert.Equal(0, totals.Count(WeaveCategory.Single));
        Assert.Equal(4, totals.TotalCount);
        Assert.Equal(2.0, totals.TotalTime, 9);
    }

    [Fact]
    public void LagNeverExceedsClippingAndSkipsTheTrailingGcd()
    {
        var gap = Gap(delay: 0.4, weaves: 1);
        gap.Clipping = 0.25;
        gap.Actions[0].Response = 0.2;
        gap.Actions[1].Response = 0.2;
        gap.Actions[^1].Response = 3; // the next gap's business
        Assert.Equal(0.25, gap.Lag, 9);
        Assert.Equal(0.15, gap.PlayerDelay, 9);

        gap.LagFrom = 0.5; // the leading GCD's wait started before the player was last free
        Assert.Equal(0.2, gap.Lag, 9);
    }

    internal static GapRecord Gap(double delay, int weaves, double time = 0, double expected = 2.5)
    {
        var gap = new GapRecord { Time = time, Delay = delay, Between = expected + delay, Expected = expected };
        gap.Actions.Add(new ActionRecord { Id = 1, Gcd = true, Time = time });
        for (var i = 0; i < weaves; i++) {
            gap.Actions.Add(new ActionRecord { Id = 100, Time = time + 0.7 * (i + 1) });
        }

        gap.Actions.Add(new ActionRecord { Id = 2, Gcd = true, Time = time + expected + delay });
        return gap;
    }

    /// <summary>
    /// A pure gap whose delay is all clipping, <paramref name="lag"/> of it the leading GCD's answer: its lock and the
    /// answer hold the player until the trailing GCD, which comes at once.
    /// </summary>
    private static GapRecord Lagged(double delay, double lag)
    {
        var gap = Gap(delay, weaves: 0);
        gap.Clipping = delay;
        gap.Actions[0].Response = lag;
        gap.Actions[0].Lock = gap.Expected + delay - lag;
        return gap;
    }
}
