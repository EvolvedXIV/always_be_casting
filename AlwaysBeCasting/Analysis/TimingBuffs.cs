using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// The player's statuses that change a GCD's cast or recast, for the report's Buffs column. By Status row, checked
/// against the game's Status sheet (names and descriptions); rows with the same name and effect are all listed.
/// </summary>
public static class TimingBuffs
{
    /// <summary>Make the next cast instant or shorter: the game's cast procs (<c>ActionManager.CastTimeProc</c>).</summary>
    public static readonly HashSet<uint> Cast =
    [
        167, 1325, 1987, // Swiftcast
        841, 1403, // Lightspeed
        1249, 1378, 1393, 1798, 5438, // Dualcast
        1238, // Acceleration
        1211, // Triplecast
        165, // Firestarter
        1368, 1369, // Requiescat
        2673, // Divine Might
        2845, 2859, // Enhanced Harpe
        3679, // Rainbow Bright
        1335, // Abridged
    ];

    /// <summary>Shorten GCD casts and recasts (haste).</summary>
    public static readonly HashSet<uint> Haste =
    [
        157, // Presence of Mind
        738, // Circle of Power (standing in Ley Lines)
        1299, // Fuka
        3669, 4121, // Swiftscaled
        2214, // Army's Paeon
        1932, // Army's Muse
        3689, // Inspiration
        500, // Huton (before 7.0)
    ];

    public static bool Contains(uint statusId) => Cast.Contains(statusId) || Haste.Contains(statusId);

    /// <summary>
    /// Of the statuses the player had when using a GCD, those that changed it: haste always; a cast buff when the GCD
    /// has a cast (<paramref name="baseCast"/>, the Action sheet's) and it was made much shorter (instant, or
    /// Lightspeed's 2.5s off), more than speed and haste alone do.
    /// </summary>
    public static List<uint>? Of(double baseCast, double castTime, IEnumerable<uint> statusIds)
    {
        var castCut = baseCast > 0 && castTime <= baseCast * 0.7;
        var found = statusIds.Where(id => Haste.Contains(id) || (castCut && Cast.Contains(id))).Distinct().ToList();
        return found.Count > 0 ? found : null;
    }
}
