namespace AlwaysBeCasting.Analysis;

/// <summary>
/// Where a fight is, for the settings that choose which fights are tracked (the user's request, 0.1.4.1). Not saved
/// yet; if it ever is, new values go at the end.
/// </summary>
public enum DutyKind
{
    /// <summary>
    /// Any other duty: guildhests, deep dungeons, variant and criterion dungeons, field operations (Eureka, Bozja,
    /// Occult Crescent), treasure dungeons, quest battles, the Masked Carnivale, or a place with no Duty Finder entry.
    /// </summary>
    Other,
    Dungeon,

    /// <summary>Normal, extreme and unreal.</summary>
    Trial,

    /// <summary>Normal and savage, eight players.</summary>
    Raid,

    /// <summary>Three parties, the chaotic alliance raid included.</summary>
    AllianceRaid,
    Ultimate,

    /// <summary>Not a duty: a training dummy outside duties.</summary>
    TrainingDummy,
}

public static class DutyKinds
{
    /// <summary>The ContentType rows (the Duty Finder's categories) that have a kind of their own.</summary>
    public const uint Dungeons = 2;
    public const uint Trials = 4;
    public const uint Raids = 5;
    public const uint UltimateRaids = 28;
    public const uint ChaoticAllianceRaid = 37;

    /// <summary>
    /// A duty's kind from its Duty Finder entry: its ContentType, and its ContentMemberType's number of parties. The
    /// Raids category has the alliance raids too, in three parties (checked in the sheets: 137 raids of one party of
    /// eight, 18 alliance raids of three).
    /// </summary>
    public static DutyKind Of(uint contentType, int parties) => contentType switch
    {
        Dungeons => DutyKind.Dungeon,
        Trials => DutyKind.Trial,
        Raids => parties > 1 ? DutyKind.AllianceRaid : DutyKind.Raid,
        UltimateRaids => DutyKind.Ultimate,
        ChaoticAllianceRaid => DutyKind.AllianceRaid,
        _ => DutyKind.Other,
    };
}
