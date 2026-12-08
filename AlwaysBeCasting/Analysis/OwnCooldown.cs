using System;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// A GCD's own cooldown, besides the GCD's: Ten, Chi and Jin's mudra charges (Action sheet CooldownGroup 4, with 58,
/// the GCD, as the additional group), Standard Step's... Read just before the game uses the action. When it had no
/// charge until shortly before, it held the GCD after the GCD's recast ended: the user's Ninja log showed Ten 115 ms
/// after Hyosho Ranryu's GCD was ready, pressed 477 ms before in the queue (spammed: the queue takes a press 0.5 s
/// before the action can go), so not their delay.
/// </summary>
/// <param name="Group">The recast group (ActionManager's, from 0).</param>
/// <param name="Active">The group's recast is running (some charge is missing).</param>
/// <param name="Elapsed">Seconds of it run.</param>
/// <param name="Total">Its length: a charge's recast times the charges (seconds).</param>
/// <param name="MaxCharges">The charges at the player's level; 1 for a plain cooldown.</param>
public readonly record struct OwnCooldown(int Group, bool Active, double Elapsed, double Total, int MaxCharges)
{
    /// <summary>The charges available just before the use.</summary>
    public int Charges => !Active || Total <= 0 ? MaxCharges : (int)Math.Floor(Elapsed / PerCharge + 1e-6);

    /// <summary>One charge's recast (seconds).</summary>
    public double PerCharge => Total / Math.Max(1, MaxCharges);

    /// <summary>
    /// How long before the use the cooldown let the action go: its only charge came back that long before. Null when it
    /// didn't hold the action (it wasn't running, or had a charge to spare).
    /// </summary>
    public double? ReadyAgo => Active && Total > 0 && Charges == 1 ? Math.Max(0, Elapsed - PerCharge) : null;
}
