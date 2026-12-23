using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using AlwaysBeCasting.Game;
using AlwaysBeCasting.Overlay;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.Utility.Raii;

namespace AlwaysBeCasting.Windows;

/// <summary>The overlay's fonts.</summary>
internal enum OverlayFace
{
    /// <summary>The game's text on the party list look, Dalamud's on the plain one.</summary>
    Text,

    /// <summary>The same, for the last late GCD's delay.</summary>
    Delay,

    /// <summary>The same, small.</summary>
    Small,
}

/// <summary>
/// Draws the overlay's parts in its look: the party list's (the game's own text with its blue glow, on a dark band that
/// fades out at the sides; measured in the user's screenshot) or the plain one. Every size follows the text's.
/// </summary>
internal sealed class OverlayPainter : IDisposable
{
    /// <summary>The game's text, as big as on the party list, at a size of 1.</summary>
    private const float GameTextPx = 16;

    private const string None = "No late GCDs yet.";

    private static readonly Vector4 White = Vector4.One;
    private static readonly Vector4 Grey = new(0.6f, 0.62f, 0.65f, 1);
    private static readonly Vector4 BlueGlow = new(0.13f, 0.42f, 0.68f, 1);
    private static readonly Vector4 GoldGlow = new(0.5f, 0.35f, 0.13f, 1);
    private static readonly Vector4 DarkGlow = new(0, 0, 0, 1);

    /// <summary>A glow: the text drawn faintly around itself, at these distances (in pixels at a size of 1).</summary>
    private static readonly (float Distance, float Alpha)[] GlowRings = [(2.2f, 0.16f), (1.1f, 0.5f)];

    /// <summary>Around the Simplified overlay's number: its own colour far out, dark near it.</summary>
    private static readonly (float Distance, float Alpha, bool Own)[] HitRings =
        [(5.2f, 0.022f, true), (3.8f, 0.03f, true), (2.6f, 0.04f, true), (2, 0.35f, false), (1, 0.8f, false)];

    private static readonly Vector2[] Around = Directions(8);
    private static readonly Vector2[] AllAround = Directions(16);

    /// <summary>How high a digit of the Simplified overlay's number is, at a size of 1; its "s" is half as high (the user's).</summary>
    private const float HitDigit = 22;

    /// <summary>
    /// How high a digit of the Simplified overlay's total is, at a size of 1: as high as "SOLO" on the party list. The band
    /// starts under it, this far down.
    /// </summary>
    private const float HeadingDigit = 10;

    private const float HeadingRoom = 14;

    private readonly GameFont text = new(GameFontFamily.Axis);
    private readonly GameFont delay = new(GameFontFamily.Axis);
    private readonly GameFont small = new(GameFontFamily.Axis);

    /// <summary>The damage numbers' font has digits only; what it lacks comes from the font it belongs to.</summary>
    private readonly GameFont[] hit = [new(GameFontFamily.JupiterNumeric), new(GameFontFamily.Jupiter)];

    /// <summary>The party list's "SOLO" and "LIGHT PARTY".</summary>
    private readonly GameFont[] heading = [new(GameFontFamily.MiedingerMid)];

    private ImDrawListPtr drawList;
    private bool partyList;
    private Vector2 tooltipPadding;

    /// <summary>A pixel at a size of 1, with text of 16 px: every distance is in these.</summary>
    public float Unit { get; private set; } = 1;

    /// <summary>The height of a line of text.</summary>
    public float Line => 21 * Unit;

    /// <summary>Sets the look and the size for what is drawn next. Before the window's own padding is set.</summary>
    public void Begin(OverlayLook look, float scale)
    {
        tooltipPadding = ImGui.GetStyle().WindowPadding;
        partyList = look == OverlayLook.PartyList;
        Unit = (partyList ? GameTextPx * Widgets.Scale : ImGui.GetFontSize()) * scale / 16;
    }

    /// <summary>The room around the content: at the sides, the band fades out in it.</summary>
    public Vector2 Padding => (partyList ? new Vector2(32, 9) : new Vector2(9, 7)) * Unit;

    public void Dispose()
    {
        text.Dispose();
        delay.Dispose();
        small.Dispose();
        foreach (var font in hit.Concat(heading)) {
            font.Dispose();
        }
    }

    /// <summary>
    /// The window's background, in the look set: the party list's band, or a flat one like ImGui's. The Simplified overlay's
    /// starts lower, as its total stands over it.
    /// </summary>
    public void Background(OverlayMode mode, Vector2 min, Vector2 max, float alpha)
    {
        drawList = ImGui.GetWindowDrawList();
        if (mode == OverlayMode.Simplified) {
            min.Y += HeadingRoom * Unit;
        }

        if (partyList) {
            Band(min, max, alpha);
        }
        else {
            var color = ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg] with { W = alpha };
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(color), ImGui.GetStyle().WindowRounding);
        }
    }

    /// <summary>
    /// The band behind the party list: dark in the middle, fading out to the sides, with soft edges at the top and the bottom.
    /// </summary>
    private void Band(Vector2 min, Vector2 max, float alpha)
    {
        const int steps = 8;
        var side = MathF.Min(54 * Unit, (max.X - min.X) / 2);
        var edge = MathF.Min(5 * Unit, (max.Y - min.Y) / 2);

        // Down one side, across the middle and up the other; how dark it is at each place.
        (float X, float Dark) Column(int i) => i <= steps
            ? (min.X + side * i / steps, MathF.Sin(MathF.PI / 2 * i / steps))
            : (max.X - side * (2 * steps + 1 - i) / steps, MathF.Sin(MathF.PI / 2 * (2 * steps + 1 - i) / steps));
        ReadOnlySpan<(float Y, float Dark)> rows = [(min.Y, 0), (min.Y + edge, 1), (max.Y - edge, 1), (max.Y, 0)];
        uint Shade(float dark) => ImGui.GetColorU32(new Vector4(0, 0, 0, alpha * dark));
        for (var c = 0; c <= 2 * steps; c++) {
            var ((left, leftDark), (right, rightDark)) = (Column(c), Column(c + 1));
            for (var r = 1; r < rows.Length; r++) {
                var ((top, topDark), (bottom, bottomDark)) = (rows[r - 1], rows[r]);
                drawList.AddRectFilledMultiColor(
                    new Vector2(left, top), new Vector2(right, bottom), Shade(leftDark * topDark), Shade(rightDark * topDark),
                    Shade(rightDark * bottomDark), Shade(leftDark * bottomDark));
            }
        }
    }

    /// <summary>A line of text of its own, above or below the numbers.</summary>
    public void TextLine(string words, Vector4? color = null)
    {
        drawList = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(Width(OverlayFace.Text, words), Line));
        Text(OverlayFace.Text, new Vector2(at.X, at.Y + Line / 2), words, color ?? Grey);
    }

    /// <summary>Text on the right of the last item (a button), at its middle.</summary>
    public void TextBeside(string words)
    {
        var height = ImGui.GetItemRectSize().Y;
        ImGui.SameLine(0, 8 * Unit);
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(Width(OverlayFace.Text, words), height));
        Text(OverlayFace.Text, new Vector2(at.X, at.Y + height / 2), words, Grey);
    }

    /// <summary>
    /// The Detailed overlay (the user's drawing): when the last late GCD was, its actions and the player's part of its delay,
    /// with the lag beside it, one under the other; on their right, a line for each counter.
    /// </summary>
    /// <param name="last">The last late GCD; null when there is none yet.</param>
    /// <param name="counters">The lines on the right: a name, the time lost and how many GCDs.</param>
    public void Detailed(
        bool showLast, GapRecord? last, double margin, GameData data, IReadOnlyList<(string Name, double Time, int Count)> counters)
    {
        drawList = ImGui.GetWindowDrawList();

        // Room for two weaves and for "+0.00s (0.00s lag)", kept whatever is shown, so the counters don't move: more weaves
        // are drawn smaller.
        var iconSize = 42 * Unit;
        var iconGap = 3 * Unit;
        var leftWidth = !showLast ? 0
            : MathF.Max(iconSize * (2 + 2 * IconRow.WeaveSize) + 3 * iconGap, DelayWidth(0.44, 0.44));
        var leftHeight = !showLast ? 0 : 2 * Line + IconRow.Height(iconSize) + 14 * Unit;

        var names = counters.Count == 0 ? 0 : counters.Max(c => Width(OverlayFace.Text, c.Name));
        var times = counters.Count == 0 ? 0 : counters.Max(c => Width(OverlayFace.Text, Widgets.Seconds(c.Time)));
        var counts = counters.Count == 0 ? 0 : counters.Max(c => Width(OverlayFace.Text, $"({c.Count})"));
        var columnGap = 12 * Unit;
        var rightWidth = counters.Count == 0 ? 0 : names + times + counts + 2 * columnGap;
        var rightHeight = counters.Count * Line;
        var middle = showLast && counters.Count > 0 ? 18 * Unit : 0;

        var size = new Vector2(leftWidth + middle + rightWidth, MathF.Max(leftHeight, rightHeight));
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);

        if (showLast) {
            var top = at.Y + (size.Y - leftHeight) / 2;
            if (last is null) {
                Text(OverlayFace.Text, new Vector2(at.X, at.Y + size.Y / 2), None, Grey);
            }
            else {
                var clock = Clock(new Vector2(at.X, top + Line / 2));
                Text(OverlayFace.Text, new Vector2(at.X + clock + 6 * Unit, top + Line / 2), Widgets.Clock(last.Time), White);
                Icons(last, data, new Vector2(at.X, top + Line + 3 * Unit), iconSize, iconGap, leftWidth);
                Delay(new Vector2(at.X, top + leftHeight - Line / 2 - 3 * Unit), last, margin);
            }
        }

        var x = at.X + leftWidth + middle;
        var y = at.Y + (size.Y - rightHeight) / 2 + Line / 2;
        foreach (var (name, time, count) in counters) {
            Text(OverlayFace.Text, new Vector2(x, y), name, White);
            var seconds = Widgets.Seconds(time);
            Text(OverlayFace.Text, new Vector2(x + names + columnGap + times - Width(OverlayFace.Text, seconds), y), seconds,
                count > 0 ? Widgets.LateColor : Grey);
            var many = $"({count})";
            Text(OverlayFace.Text, new Vector2(at.X + size.X - Width(OverlayFace.Text, many), y), many, Grey);
            y += Line;
        }
    }

    /// <summary>
    /// The Simplified overlay (the user's design, and their pick of three layouts): the last late GCD's actions and, on their
    /// right, the player's part of its delay, big, popping in like a hit's damage (<see cref="HitPop"/>), always in the same
    /// place, with its lag beside it; the total over the band, like the party list's heading.
    /// </summary>
    /// <param name="last">The last late GCD; null when there is none yet.</param>
    /// <param name="age">How long it has been up (<see cref="LateGcdWatch.Age"/>).</param>
    public void Simplified(GapRecord? last, double age, double margin, GameData data, double totalTime, int totalCount)
    {
        drawList = ImGui.GetWindowDrawList();

        // Room for the icons of two weaves (more are drawn smaller), then the number: neither moves, whatever is shown.
        var iconSize = 28 * Unit;
        var iconGap = 3 * Unit;
        var iconRoom = iconSize * (2 + 2 * IconRow.WeaveSize) + 3 * iconGap;
        var numberLeft = iconRoom + 9 * Unit;
        var number = HitPieces(last?.PlayerDelay ?? 0);
        var numberWidth = Width(number);
        var lagGap = 6 * Unit;
        var size = new Vector2(
            numberLeft + MathF.Max(numberWidth, Width(HitPieces(0))) + lagGap + LagWidth(0.44, OverlayFace.Small),
            IconRow.Height(iconSize));

        // The total in the window's padding, over the band; the rest in the band, as far from its top as from its bottom.
        var at = ImGui.GetCursorScreenPos();
        Heading(new Vector2(at.X, at.Y - Padding.Y + 7 * Unit), $"TOTAL {Widgets.Seconds(totalTime)} ({totalCount})");
        var top = HeadingRoom * Unit;
        ImGui.Dummy(size with { Y = top + size.Y });
        var middle = at.Y + top + size.Y / 2;
        if (last is null) {
            Text(OverlayFace.Small, new Vector2(at.X + (size.X - Width(OverlayFace.Small, None)) / 2, middle), None, Grey);
            return;
        }

        var bright = HitPop.Brightness(age);
        var (_, width, _) = IconRow.Place(last.Actions.Select(a => a.Gcd).ToList(), iconSize, iconGap, iconRoom);
        var icons = new Vector2(at.X + iconRoom - width, middle - IconRow.Height(iconSize) / 2);
        Icons(last, data, icons, iconSize, iconGap, iconRoom, bright * HitPop.FadeIn(age));

        var lag = new Vector2(at.X + numberLeft + numberWidth + lagGap, middle + 0.2f * HitDigit * Unit);
        Lag(lag, last.Lag, OverlayFace.Small, bright * HitPop.FadeIn(age - HitPop.PeakAt));

        // The number may grow past the overlay's edge while it pops in.
        var color = Vector4.Lerp(DelayColor(last, margin), White, HitPop.Flash(age));
        drawList.PushClipRectFullScreen();
        Hit(new Vector2(at.X + numberLeft, middle), number, HitPop.Scale(age), color with { W = bright * HitPop.FadeIn(age) });
        drawList.PopClipRect();
    }

    /// <summary>The player's part of a delay, in the report's colour for it, and its lag beside it, if any.</summary>
    private void Delay(Vector2 at, GapRecord gap, double margin)
    {
        var words = "+" + Widgets.Seconds(gap.PlayerDelay);
        Text(OverlayFace.Delay, at, words, DelayColor(gap, margin));
        Lag(new Vector2(at.X + Width(OverlayFace.Delay, words) + 7 * Unit, at.Y), gap.Lag);
    }

    private float DelayWidth(double playerDelay, double lag) =>
        Width(OverlayFace.Delay, "+" + Widgets.Seconds(playerDelay)) + 7 * Unit + LagWidth(lag, OverlayFace.Text);

    /// <summary>The report's Player GCD Delay colours: white, yellow or red by how bad it is.</summary>
    private static Vector4 DelayColor(GapRecord gap, double margin) =>
        Widgets.SeverityColor(Severities.OfPlayerDelay(gap.PlayerDelay, margin)) ?? White;

    /// <summary>"(0.11s" and the Wifi icon the report has for lag, all in blue. Nothing when there is none to speak of.</summary>
    private void Lag(Vector2 at, double lag, OverlayFace face = OverlayFace.Text, float opacity = 1)
    {
        if (lag < 0.005) {
            return;
        }

        var color = Widgets.LagColor with { W = opacity };
        var start = "(" + Widgets.Seconds(lag);
        Text(face, at, start, color);
        var x = at.X + Width(face, start) + Px(face) * 0.25f;
        x += Icon(new Vector2(x, at.Y), FontAwesomeIcon.Wifi, Px(face) * 0.94f, color) + Px(face) * 0.13f;
        Text(face, new Vector2(x, at.Y), ")", color);
    }

    private float LagWidth(double lag, OverlayFace face) =>
        lag < 0.005 ? 0
            : Width(face, "(" + Widgets.Seconds(lag)) + Px(face) * 0.38f + IconWidth(FontAwesomeIcon.Wifi, Px(face) * 0.94f)
                + Width(face, ")");

    /// <summary>A gap's icons (<see cref="IconRow"/>); hovering one tells about the action, as in the report.</summary>
    private void Icons(GapRecord gap, GameData data, Vector2 at, float size, float spacing, float room, float opacity = 1)
    {
        var (icons, _, _) = IconRow.Place(gap.Actions.Select(a => a.Gcd).ToList(), size, spacing, room);
        for (var i = 0; i < icons.Count; i++) {
            // On whole pixels, so they stay sharp.
            var min = new Vector2(MathF.Round(at.X + icons[i].X), MathF.Round(at.Y + icons[i].Y));
            var max = min + new Vector2(MathF.Round(icons[i].Side));
            GapView.ActionIcon(drawList, gap.Actions[i], data, min, max, opacity);
            if (ImGui.IsMouseHoveringRect(min, max)) {
                // The overlay's own padding, where its band fades out, isn't the tooltip's.
                using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, tooltipPadding);
                GapView.ActionTooltip(gap, gap.Actions[i], data);
            }
        }
    }

    /// <summary>A clock's outline beside text; its width.</summary>
    /// <param name="at">The middle of its left side.</param>
    private float Clock(Vector2 at)
    {
        var radius = 7.5f * Unit;
        var center = new Vector2(at.X + radius, at.Y);
        if (partyList) {
            Face(center, radius, 4.6f * Unit, BlueGlow with { W = 0.35f });
        }

        Face(center, radius, 1.6f * Unit, White);
        return 2 * radius;

        void Face(Vector2 middle, float r, float thickness, Vector4 color)
        {
            var ink = ImGui.GetColorU32(color);
            drawList.AddCircle(middle, r - 0.8f * Unit, ink, 32, thickness);
            drawList.AddLine(middle, middle - new Vector2(0, r * 0.55f), ink, thickness);
            drawList.AddLine(middle, middle + new Vector2(r * 0.42f, 0), ink, thickness);
        }
    }

    /// <summary>A FontAwesome icon beside text; its width.</summary>
    /// <param name="at">Its left side, at the middle of the text's digits.</param>
    private float Icon(Vector2 at, FontAwesomeIcon icon, float size, Vector4 color)
    {
        using var font = Service.PluginInterface.UiBuilder.IconFontHandle.Push();
        var glyph = icon.ToIconString();
        var box = Glyph(glyph[0], size);
        Glowing(ImGui.GetFont(), size, new Vector2(at.X, at.Y - (box.Top + box.Bottom) / 2), glyph, color, DarkGlow);
        return box.Width;
    }

    private static float IconWidth(FontAwesomeIcon icon, float size)
    {
        using var font = Service.PluginInterface.UiBuilder.IconFontHandle.Push();
        return Glyph(icon.ToIconString()[0], size).Width;
    }

    /// <summary>Text, white with the party list's blue glow or coloured with a dark one (none on the plain look).</summary>
    /// <param name="at">Its left side, at the middle of its digits: fonts have their lines in different places.</param>
    private void Text(OverlayFace face, Vector2 at, string words, Vector4 color)
    {
        using var font = Push(face);
        var size = Px(face);
        var zero = Glyph('0', size);
        Glowing(ImGui.GetFont(), size, new Vector2(at.X, at.Y - (zero.Top + zero.Bottom) / 2), words, color,
            color with { W = 1 } == White ? BlueGlow : DarkGlow);
    }

    private float Width(OverlayFace face, string words)
    {
        using var font = Push(face);
        return ImGui.CalcTextSize(words).X * Px(face) / ImGui.GetFontSize();
    }

    private void Glowing(ImFontPtr font, float size, Vector2 at, string words, Vector4 color, Vector4 glow, bool glows = false)
    {
        at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
        if (partyList || glows) {
            foreach (var (distance, alpha) in GlowRings) {
                Halo(font, size, at, words, glow with { W = glow.W * alpha * color.W }, distance, Around);
            }
        }

        drawList.AddText(font, size, at, ImGui.GetColorU32(color), words);
    }

    /// <summary>Text all around where it goes. On whole pixels, as ImGui puts text: else one side would come out thicker.</summary>
    private void Halo(ImFontPtr font, float size, Vector2 at, string words, Vector4 color, float distance, Vector2[] directions)
    {
        var ink = ImGui.GetColorU32(color);
        foreach (var direction in directions) {
            var offset = direction * distance * Unit;
            drawList.AddText(font, size, at + new Vector2(MathF.Round(offset.X), MathF.Round(offset.Y)), ink, words);
        }
    }

    /// <summary>
    /// A number in the damage numbers' font, dark around it and glowing in its own colour, on either look.
    /// </summary>
    /// <param name="at">Its left side, at the middle of its digits, once it has settled.</param>
    /// <param name="scale">How big it is now: it grows around a point near its left, away from the icons.</param>
    private void Hit(Vector2 at, List<Piece> pieces, float scale, Vector4 color)
    {
        var left = at.X + 0.3f * Width(pieces) * (1 - scale);
        var baseline = at.Y + HitDigit * Unit * scale / 2;
        var dark = new Vector4(color.X * 0.12f, color.Y * 0.08f, 0.02f, 1);

        // Every glow under every character: one piece's would dim the end of the piece before.
        foreach (var glows in (ReadOnlySpan<bool>)[true, false]) {
            var x = left;
            foreach (var piece in pieces) {
                using var pushed = Push(piece.Font, HitPx);
                var font = ImGui.GetFont();
                var corner = new Vector2(MathF.Round(x), MathF.Round(baseline - piece.Baseline * scale));
                x += piece.Width * scale;
                if (!glows) {
                    drawList.AddText(font, piece.Size * scale, corner, ImGui.GetColorU32(color), piece.Words);
                    continue;
                }

                foreach (var (distance, alpha, own) in HitRings) {
                    // The far ones in twice as many directions, or they show as copies of the number.
                    Halo(font, piece.Size * scale, corner, piece.Words, (own ? color : dark) with { W = alpha * color.W }, distance,
                        own ? AllAround : Around);
                }
            }
        }
    }

    /// <summary>The number at its settled size: its digits, then a small "s" on the same line (the user's).</summary>
    private List<Piece> HitPieces(double seconds)
    {
        var words = "+" + Widgets.Seconds(seconds);
        var pieces = Pieces(hit, HitPx, words[..^1], '0', HitDigit * Unit);
        pieces.AddRange(Pieces(hit, HitPx, words[^1..], words[^1], HitDigit * Unit / 2));
        return pieces;
    }

    private static float Width(List<Piece> pieces)
    {
        var width = 0f;
        foreach (var piece in pieces) {
            width += piece.Width;
        }

        return width;
    }

    /// <summary>The size to make the damage numbers' font in: a digit is some 0.7 of it.</summary>
    private float HitPx => HitDigit * Unit / 0.7f;

    /// <summary>The party list's heading: its wide font, white with a gold glow, on either look.</summary>
    /// <param name="at">Its left side, at the middle of its digits.</param>
    private void Heading(Vector2 at, string words)
    {
        var x = at.X;
        var baseline = at.Y + HeadingDigit * Unit / 2;
        foreach (var piece in Pieces(heading, HeadingPx, words, '0', HeadingDigit * Unit)) {
            using var pushed = Push(piece.Font, HeadingPx);
            Glowing(ImGui.GetFont(), piece.Size, new Vector2(x, baseline - piece.Baseline), piece.Words, White, GoldGlow, glows: true);
            x += piece.Width;
        }
    }

    /// <summary>The size to make the heading's font in: a digit is some 0.75 of it.</summary>
    private float HeadingPx => HeadingDigit * Unit / 0.75f;

    /// <summary>
    /// Words in pieces, each with the first of these fonts that has all its characters (or Dalamud's), sized so that one
    /// character is this high in all of them: fonts differ in how big they are for their size, and where in their line.
    /// </summary>
    private static List<Piece> Pieces(GameFont[] fonts, float px, string words, char measure, float height)
    {
        List<Piece> pieces = [];
        var start = 0;
        for (var end = 1; end <= words.Length; end++) {
            // As far as the same font has the characters.
            var font = FontFor(words[start]);
            if (end < words.Length && FontFor(words[end]) == font) {
                continue;
            }

            using var pushed = Push(font, px);
            var native = ImGui.GetFont().FontSize;
            var (top, bottom, _) = Glyph(measure, native);
            var scale = height / Math.Max(1, bottom - top);
            var run = words[start..end];
            pieces.Add(new Piece(font, run, native * scale, bottom * scale,
                ImGui.CalcTextSize(run).X * native * scale / ImGui.GetFontSize()));
            start = end;
        }

        return pieces;

        GameFont? FontFor(char character)
        {
            foreach (var font in fonts) {
                using var pushed = Push(font, px);
                if (pushed.IsPushed && Has(character)) {
                    return font;
                }
            }

            return null;
        }
    }

    /// <summary>Words in one font (null: Dalamud's): the size to draw them with, how far down their baseline is, how wide they are.</summary>
    private readonly record struct Piece(GameFont? Font, string Words, float Size, float Baseline, float Width);

    private float Px(OverlayFace face) => face switch
    {
        OverlayFace.Delay => 23 * Unit,
        OverlayFace.Small => (partyList ? 12.8f : 14) * Unit,
        _ => 16 * Unit,
    };

    /// <summary>Makes one of the game's fonts ImGui's until disposed; Dalamud's stays for null, or while it isn't ready.</summary>
    private static Pushed Push(GameFont? font, float px) => new(font?.For(px));

    /// <summary>The same for a face: Dalamud's font on the plain look.</summary>
    private Pushed Push(OverlayFace face) => new(!partyList ? null : (face switch
    {
        OverlayFace.Delay => delay,
        OverlayFace.Small => small,
        _ => text,
    }).For(Px(face)));

    private static Vector2[] Directions(int count) => Enumerable.Range(0, count)
        .Select(i => new Vector2(MathF.Cos(i * MathF.Tau / count), MathF.Sin(i * MathF.Tau / count))).ToArray();

    /// <summary>Whether the current font has a character.</summary>
    private static unsafe bool Has(char character) => ImGui.GetFont().FindGlyphNoFallback(character) is not null;

    /// <summary>Where a character of the current font is drawn at a size: its top, bottom and width.</summary>
    private static unsafe (float Top, float Bottom, float Width) Glyph(char character, float size)
    {
        var font = ImGui.GetFont();
        var glyph = font.FindGlyphNoFallback(character);
        var scale = size / font.FontSize;
        return glyph is null ? (0, size, 0) : (glyph->Y0 * scale, glyph->Y1 * scale, glyph->AdvanceX * scale);
    }

    /// <summary>A font pushed until disposed, or none.</summary>
    private readonly struct Pushed : IDisposable
    {
        public Pushed(ImFontPtr? font)
        {
            IsPushed = font is not null;
            if (font is { } f) {
                ImGui.PushFont(f);
            }
        }

        public bool IsPushed { get; }

        public void Dispose()
        {
            if (IsPushed) {
                ImGui.PopFont();
            }
        }
    }
}
