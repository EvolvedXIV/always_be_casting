using System;
using System.Linq;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class DutyKindsTests
{
    [Theory]
    // Rows of the Duty Finder's sheet: ContentType, its ContentMemberType's parties, the HighEndDuty mark, the English
    // ContentUICategory and the English name (only read for variant and criterion dungeons here).
    [InlineData(2u, 1, false, "Dungeons (Dawntrail)", DutyKind.Dungeon)]                    // Worqor Zormor
    [InlineData(4u, 1, false, "Trials (A Realm Reborn)", DutyKind.Trial)]                   // the Navel (Hard)
    [InlineData(4u, 1, false, "High-end Trials (Heavensward)", DutyKind.HighEndTrial)]      // Thok ast Thok (Extreme)
    [InlineData(4u, 1, false, "High-end Trials (Endwalker)", DutyKind.HighEndTrial)]        // the Minstrel's Ballad: Zodiark's Fall
    [InlineData(4u, 1, true, "High-end Trials (Dawntrail)", DutyKind.HighEndTrial)]         // Shinryu's Domain (Unreal)
    [InlineData(5u, 1, false, "Raids (A Realm Reborn)", DutyKind.Raid)]                     // the Binding Coil of Bahamut - Turn 1
    [InlineData(5u, 1, false, "Normal Raids (Dawntrail)", DutyKind.Raid)]                   // AAC Light-heavyweight M1
    [InlineData(5u, 1, false, "Savage Raids (A Realm Reborn)", DutyKind.SavageRaid)]        // the Second Coil of Bahamut (Savage) - Turn 1
    [InlineData(5u, 1, false, "Savage Raids (Dawntrail)", DutyKind.SavageRaid)]             // AAC Light-heavyweight M1 (Savage)
    [InlineData(5u, 1, true, "Savage Raids (Dawntrail)", DutyKind.SavageRaid)]              // AAC Heavyweight M1 (Savage)
    [InlineData(5u, 3, false, "Alliance Raids (Endwalker)", DutyKind.AllianceRaid)]         // Aglaia
    [InlineData(28u, 1, true, "", DutyKind.Ultimate)]                                       // the Weapon's Refrain (Ultimate)
    [InlineData(37u, 3, true, "", DutyKind.ChaoticAllianceRaid)]                            // the Cloud of Darkness (Chaotic)
    [InlineData(3u, 1, false, "", DutyKind.Other)]                                          // guildhests
    [InlineData(21u, 1, false, "", DutyKind.Other)]                                         // deep dungeons
    [InlineData(29u, 1, false, "", DutyKind.Other)]                                         // Delubrum Reginae (Savage)
    [InlineData(30u, 1, false, "", DutyKind.Other)]                                         // no name
    [InlineData(38u, 1, false, "", DutyKind.Other)]                                         // Occult Crescent
    [InlineData(0u, 1, false, "", DutyKind.Other)]                                          // no Duty Finder entry
    public void ADutysKindComesFromItsDutyFinderEntry(uint contentType, int parties, bool highEnd, string group, DutyKind kind) =>
        Assert.Equal(kind, DutyKinds.Of(contentType, parties, highEnd, group, ""));

    [Theory]
    // The V&C Dungeon Finder's every row: only the savage criterion dungeons are high-end (the user's choice).
    [InlineData("the Sil'dihn Subterrane", DutyKind.Other)]
    [InlineData("Another Sil'dihn Subterrane", DutyKind.Other)]
    [InlineData("Another Sil'dihn Subterrane (Savage)", DutyKind.HighEndOther)]
    [InlineData("Mount Rokkon", DutyKind.Other)]
    [InlineData("Another Mount Rokkon", DutyKind.Other)]
    [InlineData("Another Mount Rokkon (Savage)", DutyKind.HighEndOther)]
    [InlineData("Aloalo Island", DutyKind.Other)]
    [InlineData("Another Aloalo Island", DutyKind.Other)]
    [InlineData("Another Aloalo Island (Savage)", DutyKind.HighEndOther)]
    [InlineData("*The Merchant's Tale*", DutyKind.Other)]
    [InlineData("Another Merchant's Tale", DutyKind.Other)]
    [InlineData("*The Merchant's Tale* (Advanced)", DutyKind.Other)]
    public void OnlySavageCriterionDungeonsAreHighEnd(string name, DutyKind kind) =>
        Assert.Equal(kind, DutyKinds.Of(DutyKinds.VariantAndCriterion, 1, false, "", name));

    [Theory]
    // Savage in name only elsewhere: Delubrum Reginae (Save the Queen) and the Forked Tower (Occult Crescent) stay
    // regular, the user's choice.
    [InlineData(29u, "Delubrum Reginae (Savage)")]
    [InlineData(38u, "the Occult Crescent: North Horn - The Forked Tower: Magic (Extreme)")]
    public void FieldOperationsStayRegular(uint contentType, string name) =>
        Assert.Equal(DutyKind.Other, DutyKinds.Of(contentType, 1, false, "", name));

    [Fact]
    public void WithoutTheEnglishGroupsTheHighEndMarkStillFindsTheCurrentOnes()
    {
        Assert.Equal(DutyKind.SavageRaid, DutyKinds.Of(DutyKinds.Raids, 1, true, "", ""));
        Assert.Equal(DutyKind.HighEndTrial, DutyKinds.Of(DutyKinds.Trials, 1, true, "", ""));
        Assert.Equal(DutyKind.Raid, DutyKinds.Of(DutyKinds.Raids, 1, false, "", ""));
    }

    [Fact]
    public void EveryKindIsOnAtFirst()
    {
        var duties = new DutySettings();
        Assert.All(Enum.GetValues<DutyKind>(), kind => Assert.True(duties.IsOn(kind)));
    }

    [Fact]
    public void ATickBoxChangesItsKindOnly()
    {
        // Through the reference the tab's tick box gets, one kind after the other.
        foreach (var kind in Enum.GetValues<DutyKind>()) {
            var duties = new DutySettings();
            duties.Of(kind) = false;
            Assert.Equal([kind], Enum.GetValues<DutyKind>().Where(k => !duties.IsOn(k)));
        }
    }

    [Fact]
    public void TheOverlaysChoicesStartAsTheReportsButAreItsOwn()
    {
        // What an update from 0.1.8.0 does: the one setting it had becomes both.
        var reports = new DutySettings { Dungeons = false, UltimateRaids = false };
        var overlay = reports.Clone();
        Assert.Equal([DutyKind.Dungeon, DutyKind.Ultimate], Enum.GetValues<DutyKind>().Where(k => !overlay.IsOn(k)));

        overlay.Of(DutyKind.Dungeon) = true;
        reports.Of(DutyKind.Trial) = false;
        Assert.False(reports.IsOn(DutyKind.Dungeon));
        Assert.True(overlay.IsOn(DutyKind.Trial));
    }

    [Theory]
    [InlineData(DutyKind.TrainingDummy)]
    [InlineData(DutyKind.Dungeon)]
    [InlineData(DutyKind.Trial)]
    [InlineData(DutyKind.Raid)]
    [InlineData(DutyKind.AllianceRaid)]
    [InlineData(DutyKind.Other)]
    [InlineData(DutyKind.SavageRaid)]
    [InlineData(DutyKind.HighEndTrial)]
    [InlineData(DutyKind.ChaoticAllianceRaid)]
    [InlineData(DutyKind.Ultimate)]
    [InlineData(DutyKind.HighEndOther)]
    public void EachToggleTurnsOffItsKindOnly(DutyKind off)
    {
        var duties = new DutySettings();
        switch (off) {
            case DutyKind.TrainingDummy: duties.TrainingDummies = false; break;
            case DutyKind.Dungeon: duties.Dungeons = false; break;
            case DutyKind.Trial: duties.Trials = false; break;
            case DutyKind.Raid: duties.Raids = false; break;
            case DutyKind.AllianceRaid: duties.AllianceRaids = false; break;
            case DutyKind.Other: duties.OtherDuties = false; break;
            case DutyKind.SavageRaid: duties.SavageRaids = false; break;
            case DutyKind.HighEndTrial: duties.HighEndTrials = false; break;
            case DutyKind.ChaoticAllianceRaid: duties.ChaoticAllianceRaids = false; break;
            case DutyKind.Ultimate: duties.UltimateRaids = false; break;
            case DutyKind.HighEndOther: duties.HighEndOtherDuties = false; break;
        }

        Assert.False(duties.IsOn(off));
        Assert.All(Enum.GetValues<DutyKind>().Where(k => k != off), kind => Assert.True(duties.IsOn(kind)));
    }
}
