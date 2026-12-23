using System;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// Holding a GCD for a cleanse (the user's rule, 0.1.6.0): a healer who sees debuffs coming, and whose GCD is ready too
/// late to use another one first, waits so that the first Esuna goes off as soon as they land. The Esuna itself is what
/// shows it. Only for the debuffs a fight says must be cleansed at once (<see cref="Fight.MustCleanse"/>, from 0.1.7.1):
/// the user's reason was Throttle, which "doesn't allow a lot of margin, otherwise people die", and most others can wait.
/// </summary>
public static class Cleansing
{
    /// <summary>
    /// How long after the debuffs landed the Esuna may start (seconds): the user's choice, as after downtime
    /// (<see cref="GcdTracker.ReturnGrace"/>).
    /// </summary>
    public const double ReactionSeconds = 1.0;

    /// <summary>
    /// How often the party's debuffs are looked at, and a little more (seconds): a debuff is seen up to this long after it
    /// landed.
    /// </summary>
    public const double SeenLate = 0.15;

    /// <summary>The GCDs that take a debuff off (Action rows): Esuna, and the blue mage's Exuviation.</summary>
    private static readonly uint[] Actions = [7568, 18318];

    /// <summary>The jobs that have one (ClassJob rows): conjurer and the four healers, and the blue mage.</summary>
    private static readonly uint[] Jobs = [6, 24, 28, 33, 40, 36];

    public static bool CanCleanse(uint classJobId) => Array.IndexOf(Jobs, classJobId) >= 0;

    public static bool IsCleanse(ActionRecord action) => action.Kind == 1 && Array.IndexOf(Actions, action.Id) >= 0;
}

/// <summary>A debuff to cleanse at once landed on the party, and the gap's next GCD was a cleanse.</summary>
public sealed class CleanseFlag
{
    /// <summary>When the debuffs landed, in seconds from the fight's start.</summary>
    public double Time { get; set; }

    /// <summary>The debuff (Status row), the first of them if there were several.</summary>
    public uint StatusId { get; set; }
}
