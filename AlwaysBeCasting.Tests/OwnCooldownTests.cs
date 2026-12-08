using AlwaysBeCasting.Analysis;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class OwnCooldownTests
{
    [Theory]
    // Ten's mudras: 2 charges of 20 s (the group's Total is 40 s).
    [InlineData(true, 20.003, 40, 2, 1, 0.003)] // the only charge came back 3 ms before: it held the action
    [InlineData(true, 25.0, 40, 2, 1, 5.0)] // back 5 s before (the tracker decides whether that held the GCD)
    [InlineData(true, 10.0, 40, 2, 0, null)] // no charge: the game wouldn't use it
    [InlineData(false, 0, 0, 2, 2, null)] // full: nothing held it
    // A plain cooldown of its own (Standard Step's 30 s): ready 10 ms before.
    [InlineData(true, 30.01, 30, 1, 1, 0.01)]
    [InlineData(true, 12.0, 30, 1, 0, null)]
    public void TheOnlyChargeComingBackIsWhatHeldTheAction(
        bool active, double elapsed, double total, int maxCharges, int charges, double? readyAgo)
    {
        var cooldown = new OwnCooldown(3, active, elapsed, total, maxCharges);
        Assert.Equal(charges, cooldown.Charges);
        if (readyAgo is null) {
            Assert.Null(cooldown.ReadyAgo);
        }
        else {
            Assert.Equal(readyAgo.Value, cooldown.ReadyAgo!.Value, 6);
        }
    }
}
