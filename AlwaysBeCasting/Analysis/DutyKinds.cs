using System;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// Where a fight is, for the settings that choose which fights are tracked (the user's request, 0.1.4.1): split like
/// the Duty Finder into regular and high-end duty. Not saved yet; if it ever is, new values go at the end.
/// </summary>
public enum DutyKind
{
    /// <summary>
    /// Any other duty: guildhests, deep dungeons, variant and criterion dungeons (not savage), field operations (Eureka,
    /// Bozja and Delubrum Reginae, Occult Crescent and the Forked Tower), treasure dungeons, quest battles, the Masked
    /// Carnivale, or a place with no Duty Finder entry.
    /// </summary>
    Other,
    Dungeon,

    /// <summary>Normal and hard.</summary>
    Trial,

    /// <summary>Normal raids (the Binding and Final Coil of Bahamut too).</summary>
    Raid,

    /// <summary>Three parties, not the chaotic one.</summary>
    AllianceRaid,

    /// <summary>Not a duty: a training dummy outside duties.</summary>
    TrainingDummy,

    /// <summary>High-end: every savage raid, the older ones too.</summary>
    SavageRaid,

    /// <summary>High-end: extreme (the Minstrel's Ballads too) and unreal.</summary>
    HighEndTrial,

    /// <summary>High-end.</summary>
    ChaoticAllianceRaid,

    /// <summary>High-end.</summary>
    Ultimate,

    /// <summary>High-end, any other: the savage criterion dungeons (the user's choice; not Delubrum Reginae (Savage) or the
    /// Forked Tower, which stay regular).</summary>
    HighEndOther,
}

public static class DutyKinds
{
    /// <summary>The ContentType rows (the Duty Finder's categories) that have kinds of their own.</summary>
    public const uint Dungeons = 2;
    public const uint Trials = 4;
    public const uint Raids = 5;
    public const uint UltimateRaids = 28;
    public const uint ChaoticAllianceRaids = 37;

    /// <summary>The V&amp;C Dungeon Finder's: variant and criterion dungeons.</summary>
    public const uint VariantAndCriterion = 30;

    /// <summary>
    /// A duty's kind from its Duty Finder entry (checked against every row of the sheets: 64 savage raids, all named
    /// "(Savage)"; 47 high-end trials, every extreme, unreal and Minstrel's Ballad; no extreme or unreal left among the
    /// trials).
    /// </summary>
    /// <param name="contentType">Its ContentType row.</param>
    /// <param name="parties">Its ContentMemberType's number of parties: the Raids category has the alliance raids too,
    /// in three (137 raids of one party, 18 alliance raids of three).</param>
    /// <param name="highEnd">The sheet's HighEndDuty mark, the Duty Finder's High-end Duty list: only the current savage
    /// tier, the unreal trial, the chaotic alliance raid and the ultimates.</param>
    /// <param name="group">The Duty Finder's group (ContentUICategory) in English, "" if unknown: every savage raid is in
    /// a "Savage Raids (expansion)" group, every extreme and unreal trial in a "High-end Trials (expansion)" one.</param>
    /// <param name="name">The duty's name in English, "" if unknown: of the variant and criterion dungeons, only the
    /// savage criterion ones have "(Savage)" (three; they alone need a full party of four with set roles).</param>
    public static DutyKind Of(uint contentType, int parties, bool highEnd, string group, string name) => contentType switch
    {
        Dungeons => DutyKind.Dungeon,
        Trials => highEnd || group.StartsWith("High-end", StringComparison.Ordinal) ? DutyKind.HighEndTrial : DutyKind.Trial,
        Raids when parties > 1 => DutyKind.AllianceRaid,
        Raids => highEnd || group.Contains("Savage", StringComparison.Ordinal) ? DutyKind.SavageRaid : DutyKind.Raid,
        UltimateRaids => DutyKind.Ultimate,
        ChaoticAllianceRaids => DutyKind.ChaoticAllianceRaid,
        VariantAndCriterion when name.Contains("(Savage)", StringComparison.Ordinal) => DutyKind.HighEndOther,
        _ => DutyKind.Other,
    };
}
