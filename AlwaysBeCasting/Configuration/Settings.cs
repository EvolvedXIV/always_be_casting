using System;
using System.Collections.Generic;
using AlwaysBeCasting.Analysis;

namespace AlwaysBeCasting.Configuration;

/// <summary>The live overlay.</summary>
[Serializable]
public sealed class OverlaySettings
{
    public const int DefaultSummarySeconds = 30;
    public const int MaxSummarySeconds = 300;

    public bool Enabled = true;

    /// <summary>The last late GCD, drawn like a row of the report.</summary>
    public bool ShowLastMiss = true;

    /// <summary>Which weave categories get a counter.</summary>
    public CategorySet Counters = CategorySet.All;

    /// <summary>A line with every category together.</summary>
    public bool ShowTotal = true;

    /// <summary>
    /// A GCD late only because of lag (within the margin without its lag) adds nothing to the counts. The overlay's
    /// last late GCD skips it too. The report shows it either way.
    /// </summary>
    public bool IgnoreLagInCounts;

    /// <summary>
    /// The times leave out lag: a GCD late only because of lag adds nothing, any other its delay without the lag.
    /// The report shows the whole delay either way.
    /// </summary>
    public bool IgnoreLagInTimes;

    /// <summary>
    /// Seconds the overlay stays up after a duty ends (completed, or left), with the last fight's numbers and a button
    /// to its report. 0 turns it off.
    /// </summary>
    public int SummarySeconds = DefaultSummarySeconds;

    /// <summary>Only while in combat; otherwise for the whole duty, with the last fight's numbers between pulls.</summary>
    public bool OnlyInCombat;

    /// <summary>Locked: it can't be moved and clicks go through it.</summary>
    public bool Locked;

    public float Scale = 1f;

    public float BackgroundAlpha = 0.6f;

    /// <summary>
    /// The lag in Dalamud's server info bar, which Umbra's toolbar can show too (the user's request, 0.1.5.0). Off at
    /// first, so the bar doesn't change for players who update.
    /// </summary>
    public bool ServerInfoLag;

    /// <summary>
    /// Measure that lag everywhere the player uses actions, not only in the fights the Duties tab has a tick for (the
    /// user's "ignore the Duties filter").
    /// </summary>
    public bool ServerInfoLagEverywhere;

    public void Sanitize()
    {
        Counters &= CategorySet.All;
        SummarySeconds = Math.Clamp(SummarySeconds, 0, MaxSummarySeconds);
        Scale = float.IsFinite(Scale) ? Math.Clamp(Scale, 0.5f, 3f) : 1f;
        BackgroundAlpha = float.IsFinite(BackgroundAlpha) ? Math.Clamp(BackgroundAlpha, 0f, 1f) : 0.6f;
    }
}

/// <summary>
/// How late a GCD must be to count as late, per role, in milliseconds. Lag is part of the delay: a GCD late only
/// because of lag is marked as such (and the overlay can leave it out).
/// </summary>
[Serializable]
public sealed class MissSettings
{
    public const int DefaultTankMs = 50;
    public const int DefaultMeleeMs = 50;
    public const int DefaultPhysicalRangedMs = 50;
    public const int DefaultMagicalRangedMs = 100;
    public const int DefaultHealerMs = 100;
    public const int MaxMs = 1000;

    public int TankMs = DefaultTankMs;
    public int MeleeMs = DefaultMeleeMs;
    public int PhysicalRangedMs = DefaultPhysicalRangedMs;
    public int MagicalRangedMs = DefaultMagicalRangedMs;
    public int HealerMs = DefaultHealerMs;

    public int MarginMs(Role role) => role switch
    {
        Role.Tank => TankMs,
        Role.Melee => MeleeMs,
        Role.PhysicalRanged => PhysicalRangedMs,
        Role.MagicalRanged => MagicalRangedMs,
        Role.Healer => HealerMs,
        _ => Math.Max(Math.Max(TankMs, MeleeMs), Math.Max(Math.Max(PhysicalRangedMs, MagicalRangedMs), HealerMs)),
    };

    public double MarginSeconds(Role role) => MarginMs(role) / 1000.0;

    public void Reset()
    {
        TankMs = DefaultTankMs;
        MeleeMs = DefaultMeleeMs;
        PhysicalRangedMs = DefaultPhysicalRangedMs;
        MagicalRangedMs = DefaultMagicalRangedMs;
        HealerMs = DefaultHealerMs;
    }

    public void Sanitize()
    {
        TankMs = Math.Clamp(TankMs, 0, MaxMs);
        MeleeMs = Math.Clamp(MeleeMs, 0, MaxMs);
        PhysicalRangedMs = Math.Clamp(PhysicalRangedMs, 0, MaxMs);
        MagicalRangedMs = Math.Clamp(MagicalRangedMs, 0, MaxMs);
        HealerMs = Math.Clamp(HealerMs, 0, MaxMs);
    }
}

/// <summary>What happens when a fight ends.</summary>
[Serializable]
public sealed class ReportSettings
{
    /// <summary>A line in the chat log (only you see it).</summary>
    public bool ChatSummary = true;

    public bool OpenWhenFightEnds;
}

/// <summary>
/// The kinds of duty something is on for, split like the Duty Finder into regular and high-end duty (the user's design); all
/// on by default. One for the reports and one for the overlay: the Duties tab's two columns (the user's, 0.1.9.0). A fight is
/// tracked where either is on; PvP never is.
/// </summary>
[Serializable]
public sealed class DutySettings
{
    public bool TrainingDummies = true;

    // Regular Duty.
    public bool Dungeons = true;
    public bool Trials = true;
    public bool Raids = true;
    public bool AllianceRaids = true;
    public bool OtherDuties = true;

    // High-end Duty.
    public bool SavageRaids = true;
    public bool HighEndTrials = true;
    public bool ChaoticAllianceRaids = true;
    public bool UltimateRaids = true;
    public bool HighEndOtherDuties = true;

    public bool IsOn(DutyKind kind) => Of(kind);

    /// <summary>The kind's own setting, for its tick box.</summary>
    public ref bool Of(DutyKind kind)
    {
        switch (kind) {
            case DutyKind.TrainingDummy: return ref TrainingDummies;
            case DutyKind.Dungeon: return ref Dungeons;
            case DutyKind.Trial: return ref Trials;
            case DutyKind.Raid: return ref Raids;
            case DutyKind.AllianceRaid: return ref AllianceRaids;
            case DutyKind.SavageRaid: return ref SavageRaids;
            case DutyKind.HighEndTrial: return ref HighEndTrials;
            case DutyKind.ChaoticAllianceRaid: return ref ChaoticAllianceRaids;
            case DutyKind.Ultimate: return ref UltimateRaids;
            case DutyKind.HighEndOther: return ref HighEndOtherDuties;
            default: return ref OtherDuties;
        }
    }

    public DutySettings Clone() => (DutySettings)MemberwiseClone();
}

/// <summary>
/// Fight Aware (its own tab, the user's design, 0.1.6.0): what the plugin knows about a fight's phases and mechanics is
/// taken into account (<see cref="Fights"/>).
/// </summary>
[Serializable]
public sealed class FightAwareSettings
{
    /// <summary>On for every fight the plugin knows, but the ones in <see cref="Off"/>.</summary>
    public bool Enabled = true;

    /// <summary>
    /// The fights turned off (TerritoryType rows). Only those are kept, so a fight the plugin learns later is on by itself.
    /// </summary>
    public List<uint> Off = [];

    public bool IsOn(uint territoryId) => Enabled && !Off.Contains(territoryId);

    /// <summary>Turns one fight on or off.</summary>
    public void Set(uint territoryId, bool on)
    {
        Off.RemoveAll(t => t == territoryId);
        if (!on) {
            Off.Add(territoryId);
        }
    }
}
