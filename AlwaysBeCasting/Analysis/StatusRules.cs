using System;

namespace AlwaysBeCasting.Analysis;

/// <summary>An enemy a player's own status keeps them from hurting, or the only one it lets them hurt.</summary>
/// <param name="Enemy">Its English name, as the status's description has it.</param>
/// <param name="Only">It is the only one they can hurt; else the one they can't.</param>
public readonly record struct HurtLimit(string Enemy, bool Only)
{
    /// <summary>The player can't hurt an enemy with this (English) name.</summary>
    public bool Stops(string name) => name.Equals(Enemy, StringComparison.OrdinalIgnoreCase) != Only;
}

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
    /// Whoever has it must keep moving while it lasts (Freezing Up), so the roles that cast (<see cref="Categories.Casts"/>)
    /// can't.
    /// </summary>
    public static bool MustMove(string description) =>
        Says(description, "failure to continue moving until this effect expires");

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
    public static string? HurtOnlyBy(string description) =>
        Between(description, "damage from those who have not been dubbed ", " is nullified");

    /// <summary>
    /// The enemy a player with this status can't hurt ("Bound by wind aether and unable to deal damage to the wolf of wind"), or
    /// the only one they can ("spurs you to fight only Garuda"): the packs and filters some fights split the party with. Null
    /// for any other, and for one that doesn't name the enemy.
    /// </summary>
    public static HurtLimit? CantHurt(string description)
    {
        if (Between(description, "to fight only ", ".") is { } only) {
            return new HurtLimit(only, true);
        }

        var enemy = Between(description, "unable to deal damage to ", ".")
            ?? Between(description, "preventing the dealing of damage to ", ".")
            ?? Between(description, "attacks against ", " are nullified");
        return enemy is null or "other targets" ? null : new HurtLimit(enemy, false);
    }

    /// <summary>
    /// Whether the player must not act now, for a debuff that punishes it as it runs out: from just before then until it is
    /// gone, or its time is well over.
    /// </summary>
    /// <param name="ends">When it runs out, by the last look at the player's statuses that found it.</param>
    public static bool MustStop(double time, double? ends) =>
        ends is { } end && time >= end - StopBefore && time < end + StopAfter;

    /// <summary>The name between two parts of a description, without its article; null when it doesn't have both.</summary>
    private static string? Between(string description, string before, string after)
    {
        var start = description.IndexOf(before, StringComparison.OrdinalIgnoreCase);
        if (start < 0) {
            return null;
        }

        start += before.Length;
        var end = description.IndexOf(after, start, StringComparison.OrdinalIgnoreCase);
        if (end <= start) {
            return null;
        }

        var name = description[start..end];
        return name.StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
    }

    private static bool Says(string description, params string[] texts) =>
        Array.Exists(texts, t => description.Contains(t, StringComparison.OrdinalIgnoreCase));
}
