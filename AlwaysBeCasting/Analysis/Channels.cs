using System.Collections.Generic;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// GCDs that go on past their recast for as long as the player lets them: moving, turning or using anything else ends them.
/// They count as a cast for as long as their buff is on the player, however long that is (the user: "count as GCD cast based
/// on the flamethrower buff, as it can be interrupted at any time").
/// </summary>
/// <remarks>
/// By the game's own texts three GCDs channel (Action rows): Flamethrower, the samurai's Meditate (7497) and the blue mage's
/// Chelonian Gate (23273). The other two hurt nothing, so with an enemy to attack the time in them is lost.
/// </remarks>
public static class Channels
{
    /// <summary>The game's action type of an action (not an item).</summary>
    private const byte KindAction = 1;

    /// <summary>The buff each gives the player (Status row), by action (Action row).</summary>
    private static readonly Dictionary<uint, uint> Buffs = new()
    {
        [7418] = 1205, // Flamethrower, up to 10 s
    };

    /// <summary>The action is one of them.</summary>
    public static bool Is(byte kind, uint action) => kind == KindAction && Buffs.ContainsKey(action);

    /// <summary>The status is the buff of one.</summary>
    public static bool IsBuff(uint status) => Buffs.ContainsValue(status);
}
