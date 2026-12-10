using System;
using System.Linq;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class DutyKindsTests
{
    [Theory]
    // ContentType rows from the sheets, with the number of parties of their ContentMemberType.
    [InlineData(2u, 1, DutyKind.Dungeon)]
    [InlineData(4u, 1, DutyKind.Trial)]
    [InlineData(5u, 1, DutyKind.Raid)]
    [InlineData(5u, 3, DutyKind.AllianceRaid)]
    [InlineData(28u, 1, DutyKind.Ultimate)]
    [InlineData(37u, 3, DutyKind.AllianceRaid)]
    [InlineData(3u, 1, DutyKind.Other)]   // guildhests
    [InlineData(21u, 1, DutyKind.Other)]  // deep dungeons
    [InlineData(26u, 1, DutyKind.Other)]  // Eureka
    [InlineData(29u, 1, DutyKind.Other)]  // Bozja (Save the Queen)
    [InlineData(30u, 1, DutyKind.Other)]  // variant and criterion dungeons
    [InlineData(38u, 1, DutyKind.Other)]  // Occult Crescent
    [InlineData(0u, 1, DutyKind.Other)]   // no Duty Finder entry
    public void ADutysKindComesFromItsDutyFinderCategory(uint contentType, int parties, DutyKind kind) =>
        Assert.Equal(kind, DutyKinds.Of(contentType, parties));

    [Fact]
    public void EveryKindIsTrackedAtFirst()
    {
        var duties = new DutySettings();
        Assert.All(Enum.GetValues<DutyKind>(), kind => Assert.True(duties.Tracks(kind)));
    }

    [Theory]
    [InlineData(DutyKind.Dungeon)]
    [InlineData(DutyKind.Trial)]
    [InlineData(DutyKind.Raid)]
    [InlineData(DutyKind.AllianceRaid)]
    [InlineData(DutyKind.Ultimate)]
    [InlineData(DutyKind.Other)]
    [InlineData(DutyKind.TrainingDummy)]
    public void EachToggleTurnsOffItsKindOnly(DutyKind off)
    {
        var duties = new DutySettings();
        switch (off) {
            case DutyKind.Dungeon: duties.Dungeons = false; break;
            case DutyKind.Trial: duties.Trials = false; break;
            case DutyKind.Raid: duties.Raids = false; break;
            case DutyKind.AllianceRaid: duties.AllianceRaids = false; break;
            case DutyKind.Ultimate: duties.Ultimates = false; break;
            case DutyKind.Other: duties.OtherDuties = false; break;
            case DutyKind.TrainingDummy: duties.TrainingDummies = false; break;
        }

        Assert.False(duties.Tracks(off));
        Assert.All(Enum.GetValues<DutyKind>().Where(k => k != off), kind => Assert.True(duties.Tracks(kind)));
    }
}
