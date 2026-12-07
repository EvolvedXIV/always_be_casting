using System;
using AlwaysBeCasting.Analysis;

namespace AlwaysBeCasting.Configuration;

/// <summary>The live overlay.</summary>
[Serializable]
public sealed class OverlaySettings
{
    public bool Enabled = true;

    /// <summary>The last late GCD, drawn like a row of the report.</summary>
    public bool ShowLastMiss = true;

    /// <summary>Which weave categories get a counter.</summary>
    public CategorySet Counters = CategorySet.All;

    /// <summary>A line with every category together.</summary>
    public bool ShowTotal = true;

    /// <summary>Only while in combat; otherwise for the whole duty, with the last fight's numbers between pulls.</summary>
    public bool OnlyInCombat;

    /// <summary>Locked: it can't be moved and clicks go through it.</summary>
    public bool Locked;

    public float Scale = 1f;

    public float BackgroundAlpha = 0.6f;

    public void Sanitize()
    {
        Counters &= CategorySet.All;
        Scale = float.IsFinite(Scale) ? Math.Clamp(Scale, 0.5f, 3f) : 1f;
        BackgroundAlpha = float.IsFinite(BackgroundAlpha) ? Math.Clamp(BackgroundAlpha, 0f, 1f) : 0.6f;
    }
}

/// <summary>
/// How late a GCD must be, after lag is taken out, to count as a miss. Per role, in milliseconds.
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
