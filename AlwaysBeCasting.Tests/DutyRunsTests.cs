using System;
using AlwaysBeCasting.Analysis;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class DutyRunsTests
{
    private static readonly DateTime Start = new(2026, 12, 7, 20, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ADutysFightsShareARunUntilThePlayerLeaves()
    {
        var runs = new DutyRuns();
        var first = runs.FightStarted(Start, dummy: false, 1);
        runs.Frame(inDuty: true, betweenAreas: false, 1);
        Assert.Equal(first, runs.FightStarted(Start.AddMinutes(3), dummy: false, 1)); // a wipe, a recommence...

        // Another floor of the duty: in another territory, still in the duty.
        runs.Frame(inDuty: false, betweenAreas: true, 0);
        runs.Frame(inDuty: true, betweenAreas: false, 2);
        Assert.Equal(first, runs.FightStarted(Start.AddMinutes(6), dummy: false, 2));

        // Out of the duty, then in it again.
        runs.Frame(inDuty: false, betweenAreas: false, 3);
        Assert.Null(runs.Current);
        runs.Frame(inDuty: true, betweenAreas: false, 1);
        Assert.NotEqual(first, runs.FightStarted(Start.AddMinutes(30), dummy: false, 1));
    }

    [Fact]
    public void FightsAtTheDummiesShareARunWhileThePlayerStaysThere()
    {
        var runs = new DutyRuns();
        var first = runs.FightStarted(Start, dummy: true, 10);
        runs.Frame(inDuty: false, betweenAreas: false, 10);
        Assert.Equal(first, runs.FightStarted(Start.AddMinutes(1), dummy: true, 10));

        // Elsewhere: another run.
        runs.Frame(inDuty: false, betweenAreas: false, 11);
        Assert.Null(runs.Current);
        var second = runs.FightStarted(Start.AddMinutes(5), dummy: true, 11);
        Assert.NotEqual(first, second);

        // Into a duty: its fights are a run of their own, and the dummies after it another.
        runs.Frame(inDuty: true, betweenAreas: false, 1);
        var duty = runs.FightStarted(Start.AddMinutes(10), dummy: false, 1);
        Assert.NotEqual(second, duty);
        runs.Frame(inDuty: false, betweenAreas: false, 11);
        Assert.NotEqual(second, runs.FightStarted(Start.AddMinutes(40), dummy: true, 11));
    }
}
