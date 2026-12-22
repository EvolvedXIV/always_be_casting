using System;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// What a status means for the GCDs, from its description in the game's own Status sheet (in English, whatever the
/// game's language): a status a patch adds is understood without an update.
/// </summary>
public static class StatusRules
{
    /// <summary>How the sheet says that nothing hurts whoever has the status.</summary>
    private static readonly string[] ImmuneTexts =
    [
        "invulnerable to all damage", "impervious to all damage", "impervious to all attacks", "nullifying all damage",
        "all damage is nullified",
    ];

    /// <summary>
    /// Whoever has it takes no damage at all (Invincibility, and others by another name). Not the ones that leave a way in
    /// (Directional Invincibility: only from a certain direction).
    /// </summary>
    public static bool MakesImmune(string description) =>
        Array.Exists(ImmuneTexts, t => description.Contains(t, StringComparison.OrdinalIgnoreCase))
        && !description.Contains("certain direction", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every action hurts whoever has it, so they stop acting (Pyretic).</summary>
    public static bool PunishesActing(string description) =>
        description.Contains("damage is taken with every action", StringComparison.OrdinalIgnoreCase);
}
