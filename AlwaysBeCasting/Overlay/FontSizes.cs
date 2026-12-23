using System;

namespace AlwaysBeCasting.Overlay;

/// <summary>
/// Which size to draw the game's text at. Its fonts are pictures of each character, made at a few sizes: any other size is one
/// of those stretched, and blurred (the user, on 0.1.10.0: "scaling outside of 1.00x is causing blurry text"). So text takes
/// the closest size its font was made at, unless that is too far from the one asked for: then a bigger one is shrunk to it,
/// which hardly shows.
/// </summary>
public static class FontSizes
{
    /// <summary>
    /// How far from the size asked for text may be drawn to be sharp: 15% bigger or smaller. The text font's own sizes are close
    /// enough together for that up to 1.7 times the interface's text.
    /// </summary>
    public const float Tolerance = 0.15f;

    /// <summary>The size to draw text at, on the screen, when it should be <paramref name="px"/> high.</summary>
    /// <param name="points">The sizes its font was made at, in points; none when it is sharp at any size.</param>
    public static float Sharp(float px, ReadOnlySpan<float> points)
    {
        var size = px;
        var off = Tolerance + 1e-4f;
        foreach (var point in points) {
            var made = point * 4 / 3;
            var ratio = MathF.Max(made, px) / MathF.Min(made, px) - 1;
            if (ratio < off) {
                (size, off) = (made, ratio);
            }
        }

        return size;
    }
}
