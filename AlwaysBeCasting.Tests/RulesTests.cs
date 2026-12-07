using System.Collections.Generic;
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
        var overlay = new OverlaySettings { Scale = float.NaN, BackgroundAlpha = 7, Counters = (CategorySet)0xFFFF };
        overlay.Sanitize();
        Assert.Equal(1f, overlay.Scale);
        Assert.Equal(1f, overlay.BackgroundAlpha);
        Assert.Equal(CategorySet.All, overlay.Counters);
    }

    [Fact]
    public void CategoriesFoldFourOrMoreWeavesIntoQuad()
    {
        Assert.Equal(WeaveCategory.Pure, Categories.FromWeaves(0));
        Assert.Equal(WeaveCategory.Triple, Categories.FromWeaves(3));
        Assert.Equal(WeaveCategory.Quad, Categories.FromWeaves(4));
        Assert.Equal(WeaveCategory.Quad, Categories.FromWeaves(9));
        Assert.True(CategorySet.All.Contains(WeaveCategory.Quad));
        Assert.False((CategorySet.Pure | CategorySet.Double).Contains(WeaveCategory.Single));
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
            Gap(delay: 1.0, weaves: 6),  // miss, quad
        };

        var totals = CategoryTotals.Of(gaps, 0.05);
        Assert.Equal(1, totals.Count(WeaveCategory.Pure));
        Assert.Equal(0.5, totals.Time(WeaveCategory.Pure), 9);
        Assert.Equal(2, totals.Count(WeaveCategory.Double));
        Assert.Equal(0.5, totals.Time(WeaveCategory.Double), 9);
        Assert.Equal(1, totals.Count(WeaveCategory.Quad));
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
        Assert.Equal(0.15, gap.Lost, 9);

        gap.LagFrom = 0.5; // the leading GCD's wait started before the player was last free
        Assert.Equal(0.2, gap.Lag, 9);
    }

    internal static GapRecord Gap(double delay, int weaves, double time = 0)
    {
        var gap = new GapRecord { Time = time, Delay = delay, Between = 2.5 + delay, Expected = 2.5 };
        gap.Actions.Add(new ActionRecord { Id = 1, Gcd = true, Time = time });
        for (var i = 0; i < weaves; i++) {
            gap.Actions.Add(new ActionRecord { Id = 100, Time = time + 0.7 * (i + 1) });
        }

        gap.Actions.Add(new ActionRecord { Id = 2, Gcd = true, Time = time + 2.5 + delay });
        return gap;
    }
}
