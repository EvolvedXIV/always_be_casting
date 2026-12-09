using AlwaysBeCasting.Analysis;
using Xunit;

namespace AlwaysBeCasting.Tests;

/// <summary>The guide quotes these rows' numbers: they must stay what the rules make of them.</summary>
public class GuideExamplesTests
{
    private const double Ms = 0.0005;

    [Fact]
    public void TheFirstRowIsLateOnlyBecauseOfLag()
    {
        var gap = GuideExamples.LagOnly();
        Assert.True(gap.IsMiss(GuideExamples.Margin));
        Assert.Equal(0.07, gap.Delay, Ms);
        Assert.Equal(0.05, gap.Lag, Ms);
        Assert.Equal(0.02, gap.PlayerDelay, Ms);
        Assert.Empty(gap.SlowSteps(GuideExamples.Margin));
        Assert.True(gap.LateOnlyFromLag(GuideExamples.Margin));
        Assert.Equal([InfoFlag.LagOnly], gap.InfoFlags(GuideExamples.Margin));
        Assert.Equal(WeaveCategory.Double, gap.Category);

        // Its server lag is high: the Lag column is red.
        Assert.Equal(Severity.Bad, Severities.OfLag(gap.AverageLag!.Value.Average));
    }

    [Fact]
    public void TheSecondRowIsThePlayersBecauseAWeaveCameTooLate()
    {
        var gap = GuideExamples.Slow();
        Assert.True(gap.IsMiss(GuideExamples.Margin));
        Assert.Equal(0.19, gap.Delay, Ms);
        Assert.Equal(0.12, gap.Lag, Ms);
        Assert.Equal(0.07, gap.PlayerDelay, Ms);
        Assert.False(gap.LateOnlyFromLag(GuideExamples.Margin));
        Assert.Empty(gap.InfoFlags(GuideExamples.Margin));

        // Spirits Within (the third action) came 520 ms after the player could act; with its lock and the row's 110 ms
        // average lag it would end 160 ms after the GCD ready.
        var step = Assert.Single(gap.SlowSteps(GuideExamples.Margin));
        Assert.Equal((2, 1), (step.Action, step.ActionCount));
        Assert.Equal(0.52, step.Wait, Ms);
        Assert.Equal(0.16, step.PastReady, Ms);
        Assert.Equal(0.11, gap.AverageLag!.Value.Average, Ms);
    }

    [Fact]
    public void TheirTimelinesShowLockLagWaitingAndDelay()
    {
        var slow = Timeline.Of(GuideExamples.Slow());
        Assert.Contains(slow.Segments, s => s.Kind == TimelineKind.Waiting && s.Duration > 0.5);
        Assert.Contains(slow.Segments, s => s.Kind == TimelineKind.Lag);
        Assert.True(slow.HasDelay);
        Assert.Equal(2.5, slow.Ready, Ms);
    }
}
