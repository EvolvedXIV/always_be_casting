namespace AlwaysBeCasting.Analysis;

/// <summary>
/// What an action's result says about one of its targets: the game sends a few effects per target, each with a type
/// number. Only the ones the plugin acts on are named here.
/// </summary>
/// <remarks>
/// The numbers aren't in the game's sheets, and a patch can move them: 7.1 made every type from about 28 to 50 one
/// smaller (a knockback was 32 before). A cast cancelled by a knockback is how to check them in game.
/// </remarks>
public static class EffectTypes
{
    private const byte Damage = 3;
    private const byte BlockedDamage = 5;
    private const byte ParriedDamage = 6;

    /// <summary>The target took nothing: it is immune. With a status id as its value, it is about that status only.</summary>
    private const byte Immune = 7;

    private const byte Knockback = 31;

    /// <summary>Several kinds of draw-in, one after the other.</summary>
    private const byte FirstDrawIn = 32;

    private const byte LastDrawIn = 36;

    private const byte Interrupt = 76;

    /// <summary>In an effect's last flags: the amount doesn't fit its 16 bits, and the byte before the flags goes on top.</summary>
    private const byte LargeAmount = 0x40;

    /// <summary>What an effect on the player does to their cast, if it forces them: a knockback, a draw-in, an interrupt.</summary>
    public static CancelCause? Forcing(byte type) => type switch
    {
        Knockback => CancelCause.Knockback,
        >= FirstDrawIn and <= LastDrawIn => CancelCause.DrawIn,
        Interrupt => CancelCause.Interrupt,
        _ => null,
    };

    /// <summary>
    /// Whether an attack's effect hurt its target: true with any damage, false when it did nothing (no damage, or the
    /// target is immune), null when the effect isn't about damage.
    /// </summary>
    /// <param name="value">The effect's amount.</param>
    /// <param name="high">The byte that goes on top of a large amount.</param>
    /// <param name="flags">The effect's last flags.</param>
    public static bool? Hurt(byte type, ushort value, byte high, byte flags) => type switch
    {
        Damage or BlockedDamage or ParriedDamage => value != 0 || ((flags & LargeAmount) != 0 && high != 0),
        Immune when value == 0 => false,
        _ => null,
    };
}
