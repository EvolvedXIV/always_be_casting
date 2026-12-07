using AlwaysBeCasting.Analysis;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class RangeMessagesTests
{
    [Theory]
    // The user's Red Mage log: "Target out of range." with no press refused is no flag.
    [InlineData(598u, true, false, false)]
    [InlineData(597u, true, false, false)]
    [InlineData(598u, true, true, true)]
    // "Target is not in range." and line of sight: only from a refused press.
    [InlineData(565u, true, true, true)]
    [InlineData(566u, true, false, false)]
    [InlineData(562u, true, true, true)]
    // Without the press hook, the press errors still count, "Target out of range." doesn't.
    [InlineData(565u, false, false, true)]
    [InlineData(562u, false, false, true)]
    [InlineData(598u, false, false, false)]
    // A cast cancelled for range always counts.
    [InlineData(543u, true, false, true)]
    [InlineData(545u, false, false, true)]
    // Not a range message.
    [InlineData(582u, true, true, false)]
    public void OnlyARefusedPressOrACancelledCastIsFlagged(uint id, bool pressHook, bool fromRefusedPress, bool flagged) =>
        Assert.Equal(flagged, RangeMessages.Counts(id, pressHook, fromRefusedPress));
}
