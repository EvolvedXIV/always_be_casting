using System;
using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Overlay;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class OverlayTests
{
    private const double Margin = 0.1;

    private static readonly DateTime Fight = new(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);

    /// <summary>A weave whose lock ends as the next GCD is ready, held on by its lag.</summary>
    private static GapRecord Gap(double time, double delay, double lag = 0) => new()
    {
        Time = time,
        Between = 2.5 + delay,
        Expected = 2.5,
        Delay = delay,
        Clipping = lag,
        LagFrom = time + 1.9,
        Actions =
        [
            new ActionRecord { Kind = 1, Id = 9, Gcd = true, Time = time, Response = lag },
            new ActionRecord { Kind = 1, Id = 20, Time = time + 1.9, Response = lag },
            new ActionRecord { Kind = 1, Id = 15, Gcd = true, Time = time + 2.5 + delay },
        ],
    };

    [Fact]
    public void ANewLateGcdPopsIn()
    {
        var watch = new LateGcdWatch();
        watch.Update(Fight, [], Margin, 10);
        Assert.Null(watch.Gap);
        Assert.Equal(double.PositiveInfinity, watch.Age(10));

        // The fight's first, seen from the start of the fight: it is new too. On time ones change nothing.
        var first = Gap(5, 0.4);
        watch.Update(Fight, [Gap(2, 0.05), first], Margin, 20);
        Assert.Same(first, watch.Gap);
        Assert.Equal(0, watch.Age(20));
        watch.Update(Fight, [Gap(2, 0.05), first, Gap(8, 0.02)], Margin, 23);
        Assert.Same(first, watch.Gap);
        Assert.Equal(3, watch.Age(23), 9);

        var second = Gap(11, 0.3);
        watch.Update(Fight, [first, second], Margin, 26);
        Assert.Same(second, watch.Gap);
        Assert.Equal(0, watch.Age(26));
    }

    [Fact]
    public void OnlyThePlayersLateGcdsShow()
    {
        // 120 ms late, 70 ms of it lag: late only because of lag.
        var watch = new LateGcdWatch();
        var players = Gap(5, 0.4, lag: 0.1);
        watch.Update(Fight, [players], Margin, 1);
        watch.Update(Fight, [players, Gap(8, 0.12, lag: 0.07)], Margin, 5);
        Assert.Same(players, watch.Gap);
        Assert.Equal(0.3, watch.Gap!.PlayerDelay, 9);
    }

    [Fact]
    public void AWithdrawnGapGivesWayToTheOneBeforeWithoutAPop()
    {
        var watch = new LateGcdWatch();
        var before = Gap(5, 0.4);
        watch.Update(Fight, [], Margin, 0);
        watch.Update(Fight, [before], Margin, 10);
        watch.Update(Fight, [before, Gap(8, 0.6)], Margin, 13);
        Assert.Equal(0, watch.Age(13));

        // Its cast was cancelled: the one before shows again, as one that was there.
        watch.Update(Fight, [before], Margin, 14);
        Assert.Same(before, watch.Gap);
        Assert.Equal(double.PositiveInfinity, watch.Age(14));

        // The same gap closes again with the next GCD, longer: new.
        var again = Gap(8, 1.8);
        watch.Update(Fight, [before, again], Margin, 15);
        Assert.Same(again, watch.Gap);
        Assert.Equal(0, watch.Age(15));
    }

    [Fact]
    public void AFightLookedAtLateShowsItsLastOneAtRest()
    {
        var watch = new LateGcdWatch();
        watch.Update(Fight, [Gap(5, 0.4)], Margin, 100);
        Assert.NotNull(watch.Gap);
        Assert.Equal(double.PositiveInfinity, watch.Age(100));

        // Another fight starts: nothing yet, and its first late GCD is new, though earlier in its fight.
        var next = Fight.AddMinutes(3);
        watch.Update(next, [], Margin, 200);
        Assert.Null(watch.Gap);
        watch.Update(next, [Gap(1, 0.5)], Margin, 204);
        Assert.Equal(0, watch.Age(204));
    }

    [Fact]
    public void TheNumberGrowsPastItsSizeAndSettles()
    {
        Assert.Equal(HitPop.From, HitPop.Scale(0));
        Assert.Equal(HitPop.Peak, HitPop.Scale(HitPop.PeakAt), 4);
        Assert.Equal(1, HitPop.Scale(HitPop.Settled));
        Assert.Equal(1, HitPop.Scale(double.PositiveInfinity));

        var sizes = Enumerable.Range(0, 35).Select(i => HitPop.Scale(i * 0.01)).ToList();
        var peak = sizes.IndexOf(sizes.Max());
        Assert.Equal(20, peak);
        Assert.Equal(sizes.Take(peak + 1).Order(), sizes.Take(peak + 1));
        Assert.Equal(sizes.Skip(peak).OrderDescending(), sizes.Skip(peak));

        Assert.Equal(0, HitPop.Flash(0));
        Assert.InRange(HitPop.Flash(HitPop.PeakAt), 0.5f, 1f);
        Assert.Equal(0, HitPop.Flash(HitPop.Settled));
        Assert.Equal(0, HitPop.FadeIn(-0.01));
        Assert.InRange(HitPop.FadeIn(0), 0.3f, 0.6f);
        Assert.Equal(1, HitPop.FadeIn(HitPop.PeakAt));
    }

    [Fact]
    public void AnOldNumberDims()
    {
        Assert.Equal(1, HitPop.Brightness(0));
        Assert.Equal(1, HitPop.Brightness(HitPop.BrightSeconds));
        Assert.InRange(HitPop.Brightness(HitPop.BrightSeconds + HitPop.DimSeconds / 2), HitPop.DimmedTo + 0.1f, 0.9f);
        Assert.Equal(HitPop.DimmedTo, HitPop.Brightness(HitPop.BrightSeconds + HitPop.DimSeconds), 5);
        Assert.Equal(HitPop.DimmedTo, HitPop.Brightness(double.PositiveInfinity), 5);
    }

    [Fact]
    public void WeavesStandSmallerAndHigherBetweenTheGcds()
    {
        var (icons, width, size) = IconRow.Place([true, false, false, true], 100, 10);
        Assert.Equal(100, size);
        Assert.Equal(100 + 72 + 72 + 100 + 30, width, 3);
        Assert.Equal(new IconRow.Icon(0, 30, 100), icons[0]);
        Assert.Equal(new IconRow.Icon(110, 0, 72), icons[1]);
        Assert.Equal(new IconRow.Icon(274, 30, 100), icons[3]);
        Assert.Equal(IconRow.Height(100), icons[0].Y + icons[0].Side);
    }

    [Fact]
    public void ARowTooWideIsDrawnSmallerOnTheSameLine()
    {
        List<bool> gcds = [true, false, false, false, false, true];
        var (icons, width, size) = IconRow.Place(gcds, 100, 10, room: 300);
        Assert.True(size < 100);
        Assert.Equal(300, width, 2);
        Assert.Equal(IconRow.Height(100), icons[0].Y + icons[0].Side, 2);
        Assert.Equal(IconRow.Height(100), icons[^1].Y + icons[^1].Side, 2);
        Assert.True(icons[1].Y > 0 && icons[1].Y < icons[0].Y);

        // One that fits is left alone, and an empty one takes no room.
        Assert.Equal(100, IconRow.Place([true, false, true], 100, 10, room: 300).Size);
        Assert.Equal(0, IconRow.Place([], 100, 10).Width);
    }

    /// <summary>The game's text font: 9.6, 12, 14, 18 and 36 points, so 12.8, 16, 18.67, 24 and 48 pixels.</summary>
    private static readonly float[] Axis = [9.6f, 12, 14, 18, 36];

    [Theory]
    [InlineData(16, 16)] // the overlay at 1.00x
    [InlineData(23.2, 24)] // at 1.45x
    [InlineData(24, 24)] // at 1.50x
    [InlineData(19.2, 18.667)] // at 1.20x: the closer of two
    [InlineData(12, 12.8)]
    [InlineData(20.9, 18.667)] // between two, both near: the closer one
    [InlineData(21.4, 24)]
    [InlineData(27.5, 24)] // as far as it goes
    [InlineData(42, 48)]
    public void TextIsDrawnAtASizeItsFontWasMadeIn(float asked, float drawn) =>
        Assert.Equal(drawn, FontSizes.Sharp(asked, Axis), 0.01);

    [Theory]
    [InlineData(28)]
    [InlineData(32)] // the overlay at 2.00x: 24 would be a quarter smaller, 48 half as big again
    [InlineData(41)]
    [InlineData(9)]
    [InlineData(60)]
    public void TextFarFromEveryMadeSizeKeepsItsOwn(float asked) => Assert.Equal(asked, FontSizes.Sharp(asked, Axis));

    [Fact]
    public void EverySizeOfTheOverlayUpToOneAndASevenTenthsIsSharp()
    {
        for (var scale = 0.75f; scale <= 1.7f; scale += 0.01f) {
            var drawn = FontSizes.Sharp(16 * scale, Axis);
            Assert.Contains(Axis, points => Math.Abs(points * 4 / 3 - drawn) < 0.01);
            Assert.InRange(drawn / (16 * scale), 1 / 1.151f, 1.151f);
        }

        // A font drawn from outlines has no sizes of its own.
        Assert.Equal(23.2f, FontSizes.Sharp(23.2f, []));
    }
}
