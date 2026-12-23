using System;

namespace AlwaysBeCasting.Overlay;

/// <summary>
/// How a late GCD's number comes up on the overlay, like a hit's damage (the user's design): it grows past its size,
/// flashing, and settles. It stays as bright until the next one (the user, on 0.1.10.0, which dimmed it after 4 s).
/// </summary>
public static class HitPop
{
    /// <summary>The size it starts from and the one it grows to, before settling at 1.</summary>
    public const float From = 0.25f;

    public const float Peak = 1.25f;

    /// <summary>When it is biggest, and when it has settled (seconds).</summary>
    public const double PeakAt = 0.2;

    public const double Settled = 0.34;

    /// <summary>Its size, 1 once settled.</summary>
    public static float Scale(double age) => age switch
    {
        <= 0 => From,
        < PeakAt => From + (Peak - From) * EaseOut(age / PeakAt),
        < Settled => Peak + (1 - Peak) * EaseOut((age - PeakAt) / (Settled - PeakAt)),
        _ => 1,
    };

    /// <summary>How white it is, from its own colour (0) to white (1): brightest at its biggest.</summary>
    public static float Flash(double age) => age switch
    {
        <= 0 or >= Settled => 0,
        < PeakAt => 0.7f * (float)(age / PeakAt),
        _ => 0.7f * (float)((Settled - age) / (Settled - PeakAt)),
    };

    /// <summary>
    /// How solid it is while it comes up, up to 1; 0 before. Never quite nothing, which would flicker between two numbers.
    /// </summary>
    public static float FadeIn(double age) => age < 0 ? 0 : (float)Math.Min(1, 0.4 + 0.6 * age / 0.08);

    private static float EaseOut(double t) => (float)(1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3));
}
