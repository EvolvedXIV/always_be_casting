using System;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// What a status means for the GCDs, from its description in the game's own Status sheet (in English, whatever the
/// game's language): a status a patch adds is understood without an update.
/// </summary>
public static class StatusRules
{
    /// <summary>
    /// How long before a debuff that punishes acting runs out the player stops (seconds), as for the mechanics of the fights
    /// the plugin knows (<see cref="StopMechanic.Before"/>, the user's choice).
    /// </summary>
    public const double StopBefore = StopMechanic.Before;

    /// <summary>The server takes a status off a little after its time is up; it is over this long after it (seconds).</summary>
    public const double StopAfter = StopMechanic.After;

    /// <summary>How the sheet says that nothing hurts whoever has the status.</summary>
    private static readonly string[] ImmuneTexts =
    [
        "invulnerable to all damage", "impervious to all damage", "impervious to all attacks", "nullifying all damage",
        "all damage is nullified",
    ];

    /// <summary>How the sheet says that whoever has the status can't use any action.</summary>
    private static readonly string[] StoppedTexts =
    [
        "unable to execute actions", "unable to move or execute actions", "unable to act", "preventing the execution of actions",
    ];

    /// <summary>With these, only now and then (Paralysis), or not yet (a stack of 4 will).</summary>
    private static readonly string[] NotStoppedTexts = ["sometimes", "periodically", "will render"];

    /// <summary>How the sheet says that acting as the status runs out is punished.</summary>
    private static readonly string[] StopAtEndTexts =
    [
        "any movement when effect wears off", // Acceleration Bomb: any action sets it off too
        "any action, auto-attack, or movement taken after status ends", // Extreme Caution
        "become pyretic when this effect expires", // Boiling: every action hurts from then on
    ];

    /// <summary>
    /// Whoever has it takes no damage at all (Invincibility, and others by another name). Not the ones that leave a way in
    /// (Directional Invincibility: only from a certain direction).
    /// </summary>
    public static bool MakesImmune(string description) =>
        Says(description, ImmuneTexts) && !Says(description, "certain direction");

    /// <summary>Every action hurts whoever has it, so they stop acting (Pyretic).</summary>
    public static bool PunishesActing(string description) => Says(description, "damage is taken with every action");

    /// <summary>
    /// Acting as it runs out is punished, so whoever has it stops just before (Acceleration Bomb, Extreme Caution, or Boiling,
    /// which turns into Pyretic).
    /// </summary>
    public static bool PunishesActingAtEnd(string description) => Says(description, StopAtEndTexts);

    /// <summary>
    /// Whoever has it can't act. The sheet's own marks (LockActions, LockControl) say so for most, but not for some: being
    /// turned into a toad or a chicken, and a few stuns and sleeps.
    /// </summary>
    public static bool StopsActing(string description) =>
        Says(description, StoppedTexts) && !Says(description, NotStoppedTexts);

    /// <summary>
    /// The name of the status that lets a player hurt whoever has this one, where the rest can't ("Damage from those who have
    /// not been dubbed Epic Hero is nullified"): the duels some fights split the party into. Null for any other.
    /// </summary>
    public static string? HurtOnlyBy(string description)
    {
        const string Before = "damage from those who have not been dubbed ";
        const string After = " is nullified";
        var start = description.IndexOf(Before, StringComparison.OrdinalIgnoreCase);
        if (start < 0) {
            return null;
        }

        start += Before.Length;
        var end = description.IndexOf(After, start, StringComparison.OrdinalIgnoreCase);
        return end > start ? description[start..end] : null;
    }

    /// <summary>
    /// Whether the player must not act now, for a debuff that punishes it as it runs out: from just before then until it is
    /// gone, or its time is well over.
    /// </summary>
    /// <param name="ends">When it runs out, by the last look at the player's statuses that found it.</param>
    public static bool MustStop(double time, double? ends) =>
        ends is { } end && time >= end - StopBefore && time < end + StopAfter;

    private static bool Says(string description, params string[] texts) =>
        Array.Exists(texts, t => description.Contains(t, StringComparison.OrdinalIgnoreCase));
}
