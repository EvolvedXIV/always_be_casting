using System;
using System.Collections.Generic;

namespace AlwaysBeCasting.Overlay;

/// <summary>
/// Where a gap's icons go in a row, on the overlay and in the report: the GCDs at full size, the oGCDs smaller and higher
/// up. A row wider than its room is drawn smaller, so what stands beside it on the overlay never moves.
/// </summary>
public static class IconRow
{
    /// <summary>An oGCD's size, and how much higher it stands, of a GCD's size.</summary>
    public const float WeaveSize = 0.72f;

    public const float WeaveRaise = 0.3f;

    /// <summary>One icon: its left, top and side, from the row's top left corner.</summary>
    public readonly record struct Icon(float X, float Y, float Side);

    /// <summary>The row's height for GCDs of <paramref name="size"/>.</summary>
    public static float Height(float size) => size * (1 + WeaveRaise);

    /// <summary>The icons' places, the row's width, and the size its GCDs got: <paramref name="size"/> or, to fit, less.</summary>
    /// <param name="gcds">Which of the actions are GCDs, in order.</param>
    /// <param name="size">A GCD's size.</param>
    /// <param name="spacing">Between two icons.</param>
    /// <param name="room">The most the row may take.</param>
    /// <returns>Smaller icons stand on the same line as full ones, so <c>Y</c> starts lower.</returns>
    public static (List<Icon> Icons, float Width, float Size) Place(
        IReadOnlyList<bool> gcds, float size, float spacing, float room = float.PositiveInfinity)
    {
        var natural = 0f;
        foreach (var gcd in gcds) {
            natural += gcd ? size : size * WeaveSize;
        }

        var spaces = spacing * Math.Max(0, gcds.Count - 1);
        var shrink = natural + spaces > room ? Math.Max(0.1f, (room - spaces) / natural) : 1;
        var actual = size * shrink;
        var bottom = Height(size);

        var icons = new List<Icon>(gcds.Count);
        var x = 0f;
        foreach (var gcd in gcds) {
            var side = gcd ? actual : actual * WeaveSize;
            icons.Add(new Icon(x, bottom - (gcd ? actual : Height(actual)), side));
            x += side + spacing;
        }

        return (icons, Math.Max(0, x - spacing), actual);
    }
}
