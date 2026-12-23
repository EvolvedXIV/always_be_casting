using System.Linq;
using AlwaysBeCasting.Analysis;
using Xunit;
using static AlwaysBeCasting.Analysis.TraceKind;

namespace AlwaysBeCasting.Tests;

public class ActionTraceTests
{
    private static TraceKind[] Kinds(ActionRecord action) => [.. ActionTrace.Of(action).Select(e => e.Kind)];

    [Fact]
    public void ACastFromThePressOn()
    {
        var cast = new ActionRecord
        {
            Gcd = true, Time = 10, CastTime = 1.5, PressedAt = 9.8, Press = PressKind.Queued, CastConfirmedAt = 10.05,
            AnsweredAt = 11.45, Lock = 0.1, LockedUntil = 11.55,
        };

        Assert.Equal([Pressed, Used, CastConfirmed, Answered, CastEnded, Unlocked], Kinds(cast));
        Assert.Equal(11.55, ActionTrace.Of(cast)[^1].Time, 6);
    }

    [Fact]
    public void FreeToActNotBeforeTheCastBarEnds()
    {
        // The lock from an early answer ran out during the cast.
        var cast = new ActionRecord { Time = 10, CastTime = 1.5, AnsweredAt = 11.2, Lock = 0.1, LockedUntil = 11.3 };

        var unlocked = ActionTrace.Of(cast).Single(e => e.Kind == Unlocked);
        Assert.Equal(11.5, unlocked.Time, 6);
    }

    [Fact]
    public void ACastOnlyTheServerKnewOfHasNoCastBar()
    {
        // As in the user's logs: used as an instant, a cast for the server, which answered 0.4 s before its end.
        var cast = new ActionRecord
        {
            Gcd = true, Time = 10, CastTime = 1.437, CastByServerOnly = true, CastConfirmedAt = 10.12, AnsweredAt = 11.022,
            Response = 0, Lock = 0.1, LockedUntil = 11.129,
        };

        Assert.Equal([Used, CastConfirmed, Answered, Unlocked], Kinds(cast));
        Assert.Equal(0.12, cast.RoundTrip!.Value, 6);
        Assert.Equal(0, cast.LagEffect!.Value);
    }

    [Fact]
    public void AnInstantAction()
    {
        var weave = new ActionRecord { Time = 3, PressedAt = 3, Press = PressKind.Direct, AnsweredAt = 3.06, Lock = 0.6, LockedUntil = 3.66 };

        Assert.Equal([Pressed, Used, Answered, Unlocked], Kinds(weave));
    }

    [Fact]
    public void ARefusedActionEndsAtTheRefusal()
    {
        var refused = new ActionRecord { Time = 5, Cancelled = true, CancelledAt = 5.06, RejectedAt = 5.06, LockedUntil = 5.5 };

        Assert.Equal([Used, Rejected], Kinds(refused));
    }

    [Fact]
    public void ACancelledCastShowsBothCancels()
    {
        var cast = new ActionRecord
        {
            Gcd = true, Time = 5, CastTime = 2, CastConfirmedAt = 5.05, Cancelled = true, CancelledAt = 6, ServerCancelledAt = 6.05,
        };

        Assert.Equal([Used, CastConfirmed, Cancelled, ServerCancelled], Kinds(cast));
    }

    [Fact]
    public void TheRoundTripNeverCountsTheCast()
    {
        Assert.Equal(0.04, new ActionRecord { Time = 10, CastTime = 2, CastConfirmedAt = 10.04, AnsweredAt = 11.9 }.RoundTrip!.Value, 6);
        Assert.Null(new ActionRecord { Time = 10, CastTime = 2, AnsweredAt = 11.9 }.RoundTrip);
        Assert.Equal(0.06, new ActionRecord { Time = 10, AnsweredAt = 10.06 }.RoundTrip!.Value, 6);
        Assert.Equal(0.05, new ActionRecord { Time = 10, CastTime = 2, RejectedAt = 10.05 }.RoundTrip!.Value, 6);

        // Reports from before 0.1.2.0: an instant action's response time was its round trip, a cast's wasn't.
        Assert.Equal(0.08, new ActionRecord { Time = 10, Response = 0.08 }.RoundTrip!.Value, 6);
        Assert.Null(new ActionRecord { Time = 10, CastTime = 2, Response = 0.08 }.RoundTrip);
    }
}
