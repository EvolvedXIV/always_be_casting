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

/// <summary>
/// Draws the overlay's parts in its look: the party list's (the game's own text with its blue glow, on a dark band that
/// fades out at the sides; measured in the user's screenshot) or the plain one. Every measure here is in pixels at a size
/// of 1, and grows smoothly with it.
/// </summary>
internal sealed class OverlayPainter : IDisposable
{
    /// <summary>The text's size: the interface's own 12 pt.</summary>
    private const float TextSize = 16;

    /// <summary>The actions', in both modes (the user: "match the skill size").</summary>
    private const float ActionSize = 42;

    /// <summary>The time lost on the Detailed overlay.</summary>
    private const float DelaySize = 24;

    // On the Simplified one: what 0.1.10.1 drew (the game's fonts at 20, 14 and 18 pt), by as much as the user asked for.
    /// <summary>The time lost.</summary>
    private const float HitSize = 1.4f * 26.67f;

    /// <summary>The lag beside it.</summary>
    private const float HitLagSize = 1.2f * 18.67f;

    /// <summary>The total. The band starts under it, this far down.</summary>
    private const float HeadingSize = 0.76f * 24;

    private const float HeadingRoom = 14.5f;

    /// <summary>The Simplified overlay has this much more room around it, as when the user had it grow with its actions.</summary>
    private const float SimplifiedRoom = 1.5f;

    private const string None = "No late GCDs yet.";

    /// <summary>The Wifi icon's width by its height.</summary>
    private const float WifiWidth = 10 / 7f;

    private static readonly Vector4 White = Vector4.One;
    private static readonly Vector4 Grey = new(0.6f, 0.62f, 0.65f, 1);
    private static readonly Vector4 BlueGlow = new(0.13f, 0.42f, 0.68f, 1);
    private static readonly Vector4 GoldGlow = new(0.5f, 0.35f, 0.13f, 1);
    private static readonly Vector4 DarkGlow = new(0, 0, 0, 1);

    /// <summary>A text's glow: the text drawn faintly around itself, for text of the interface's size.</summary>
    private static readonly GlowRing[] TextGlow = [new(2.2f, 0.16f), new(1.1f, 0.5f)];

    /// <summary>
    /// The Simplified overlay's time lost: its own colour far out, dark near it. The far ones in twice as many directions, or
    /// they show as copies of the number.
    /// </summary>
    private static readonly GlowRing[] HitGlow =
        [new(7.8f, 0.022f, true), new(5.7f, 0.03f, true), new(3.9f, 0.04f, true), new(3, 0.35f), new(1.5f, 0.8f)];

    private readonly TextFonts gameTexts = new(() => OverlayFont.Game(GameFontFamily.Axis));
    private readonly TextFonts plainTexts = new(OverlayFont.Dalamuds);

    /// <summary>The damage numbers' font. A small "s" is the user's wish.</summary>
    private readonly TimeFont hit = new(GameFontFamily.Jupiter, 0.57f);

    /// <summary>
    /// The party list's "SOLO" and "LIGHT PARTY". Its "s" is a capital, as high as the digits: at their size "0.12s" reads as
    /// 0.125.
    /// </summary>
    private readonly TimeFont heading = new(GameFontFamily.MiedingerMid, 0.72f);

    private ImDrawListPtr drawList;
    private bool simplified;
    private bool partyList;
    private Vector2 tooltipPadding;

    /// <summary>A pixel at a size of 1: every measure is in these.</summary>
    private float unit = 1;

    /// <summary>The height of a line of text.</summary>
    private float Line => 21 * unit;

    private TextFonts Texts => partyList ? gameTexts : plainTexts;

    /// <summary>Sets the mode, the look and the size for what is drawn next. Before the window's own padding is set.</summary>
    public void Begin(OverlayMode mode, OverlayLook look, float scale)
    {
        tooltipPadding = ImGui.GetStyle().WindowPadding;
        simplified = mode == OverlayMode.Simplified;
        partyList = look == OverlayLook.PartyList;
        unit = (partyList ? TextSize * Widgets.Scale : ImGui.GetFontSize()) * scale / TextSize;

        Texts.Text.Use(TextSize * unit);
        if (simplified) {
            Texts.Lag.Use(HitLagSize * unit);
            hit.Use(HitSize * unit);
            heading.Use(HeadingSize * unit);
        }
        else {
            Texts.Delay.Use(DelaySize * unit);
        }
    }

    /// <summary>The room around the content: at the sides, the band fades out in it.</summary>
    public Vector2 Padding => (partyList ? new Vector2(32, 9) : new Vector2(9, 7)) * Room * unit;

    private float Room => simplified ? SimplifiedRoom : 1;

    public void Dispose()
    {
        gameTexts.Dispose();
        plainTexts.Dispose();
        hit.Dispose();
        heading.Dispose();
    }

    /// <summary>
    /// The window's background, in the look set: the party list's band, or a flat one like ImGui's. The Simplified overlay's
    /// starts lower, as its total stands over it.
    /// </summary>
    public void Background(Vector2 min, Vector2 max, float alpha)
    {
        // To the window's very edges: ImGui cuts what is drawn in a window at half its padding, and the band with it (seen in
        // the user's screenshots of 0.1.10.0: it ended before it had faded out).
        drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(min, max, false);
        if (simplified) {
            min.Y += HeadingRoom * unit;
        }

        if (partyList) {
            Band(min, max, alpha);
        }
        else {
            var color = ImGui.GetStyle().Colors[(int)ImGuiCol.WindowBg] with { W = alpha };
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(color), ImGui.GetStyle().WindowRounding);
        }

        drawList.PopClipRect();
    }

    /// <summary>
    /// The band behind the party list: dark in the middle, fading out to the sides, with soft edges at the top and the bottom.
    /// </summary>
    private void Band(Vector2 min, Vector2 max, float alpha)
    {
        const int steps = 8;
        var side = MathF.Min(54 * Room * unit, (max.X - min.X) / 2);
        var edge = MathF.Min(5 * Room * unit, (max.Y - min.Y) / 2);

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
        ImGui.Dummy(new Vector2(Texts.Text.Width(words), Line));
        Text(Texts.Text, new Vector2(at.X, at.Y + Line / 2), words, color ?? Grey);
    }

    /// <summary>Some more room before the next line.</summary>
    public void Gap() => ImGui.Dummy(new Vector2(0, 2 * unit));

    /// <summary>A button with the overlay's text on it.</summary>
    public bool Button(string words)
    {
        drawList = ImGui.GetWindowDrawList();
        var font = Texts.Text;
        var padding = ImGui.GetStyle().FramePadding;
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(font.Width(words), TextSize * unit) + 2 * padding;
        var clicked = ImGui.Button("##" + words, size);
        var start = new Vector2(at.X + padding.X, at.Y + (size.Y + font.DigitHeight) / 2);
        font.Draw(drawList, words, Whole(start), ImGui.GetColorU32(ImGuiCol.Text), GlowRing.None, 1, 1);
        return clicked;
    }

    /// <summary>Text on the right of the last item (a button), at its middle.</summary>
    public void TextBeside(string words)
    {
        var height = ImGui.GetItemRectSize().Y;
        ImGui.SameLine(0, 8 * unit);
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(Texts.Text.Width(words), height));
        Text(Texts.Text, new Vector2(at.X, at.Y + height / 2), words, Grey);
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
        var font = Texts.Text;

        // Room for two weaves and for "+0.00s (0.00s lag)", kept whatever is shown, so the counters don't move: more weaves
        // are drawn smaller.
        var actionSize = ActionSize * unit;
        var actionGap = 3 * unit;
        var leftWidth = !showLast ? 0
            : MathF.Max(actionSize * (2 + 2 * IconRow.WeaveSize) + 3 * actionGap, DelayWidth(0.44, 0.44));
        var leftHeight = !showLast ? 0 : 2 * Line + IconRow.Height(actionSize) + 14 * unit;

        var names = counters.Count == 0 ? 0 : counters.Max(c => font.Width(c.Name));
        var times = counters.Count == 0 ? 0 : counters.Max(c => font.Width(Widgets.Seconds(c.Time)));
        var counts = counters.Count == 0 ? 0 : counters.Max(c => font.Width($"({c.Count})"));
        var columnGap = 12 * unit;
        var rightWidth = counters.Count == 0 ? 0 : names + times + counts + 2 * columnGap;
        var rightHeight = counters.Count * Line;
        var middle = showLast && counters.Count > 0 ? 18 * unit : 0;

        var size = new Vector2(leftWidth + middle + rightWidth, MathF.Max(leftHeight, rightHeight));
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(size);

        if (showLast) {
            var top = at.Y + (size.Y - leftHeight) / 2;
            if (last is null) {
                Text(font, new Vector2(at.X, at.Y + size.Y / 2), None, Grey);
            }
            else {
                When(new Vector2(at.X, top), last);
                Icons(last, data, new Vector2(at.X, top + Line + 3 * unit), actionSize, actionGap, leftWidth);
                Delay(new Vector2(at.X, top + leftHeight - Line / 2 - 3 * unit), last, margin);
            }
        }

        var x = at.X + leftWidth + middle;
        var y = at.Y + (size.Y - rightHeight) / 2 + Line / 2;
        foreach (var (name, time, count) in counters) {
            Text(font, new Vector2(x, y), name, White);
            var seconds = Widgets.Seconds(time);
            Text(font, new Vector2(x + names + columnGap + times - font.Width(seconds), y), seconds, count > 0 ? Widgets.LateColor : Grey);
            var many = $"({count})";
            Text(font, new Vector2(at.X + size.X - font.Width(many), y), many, Grey);
            y += Line;
        }
    }

    /// <summary>
    /// The Simplified overlay (the user's design, and their pick of three layouts): when the last late GCD was, at the top left
    /// as on the Detailed one, then its actions and, on their right, the player's part of its delay, big, popping in like a
    /// hit's damage (<see cref="HitPop"/>), always in the same place, with its lag beside it; the total over the band, like the
    /// party list's heading.
    /// </summary>
    /// <param name="last">The last late GCD; null when there is none yet.</param>
    /// <param name="age">How long it has been up (<see cref="LateGcdWatch.Age"/>).</param>
    public void Simplified(GapRecord? last, double age, double margin, GameData data, double totalTime, int totalCount)
    {
        drawList = ImGui.GetWindowDrawList();

        // Room for the icons of two weaves (more are drawn smaller), then the number: neither moves, whatever is shown.
        var actionSize = ActionSize * unit;
        var actionGap = 4.5f * unit;
        var actionRoom = actionSize * (2 + 2 * IconRow.WeaveSize) + 3 * actionGap;
        var numberLeft = actionRoom + 13.5f * unit;
        var number = hit.Of("+" + Widgets.Seconds(last?.PlayerDelay ?? 0));
        var lagGap = 9 * unit;
        var rowTop = Line + 3 * unit;
        var size = new Vector2(
            numberLeft + MathF.Max(number.Width, hit.Of("+0.00s").Width) + lagGap + LagWidth(Texts.Lag, 0.44),
            rowTop + IconRow.Height(actionSize));

        // The total in the window's padding, over the band; the rest in the band, as far from its top as from its bottom.
        var at = ImGui.GetCursorScreenPos();
        var bandTop = at.Y + HeadingRoom * unit;
        ImGui.Dummy(size with { Y = HeadingRoom * unit + size.Y });
        Heading(new Vector2(at.X, at.Y - Padding.Y + HeadingRoom / 2 * unit), $"TOTAL {Widgets.Seconds(totalTime)} ({totalCount})");
        if (last is null) {
            Text(Texts.Text, new Vector2(at.X + (size.X - Texts.Text.Width(None)) / 2, bandTop + size.Y / 2), None, Grey);
            return;
        }

        When(new Vector2(at.X, bandTop), last);

        var shown = HitPop.FadeIn(age);
        var middle = bandTop + rowTop + IconRow.Height(actionSize) / 2;
        var (_, width, _) = IconRow.Place(last.Actions.Select(a => a.Gcd).ToList(), actionSize, actionGap, actionRoom);
        Icons(last, data, new Vector2(at.X + actionRoom - width, bandTop + rowTop), actionSize, actionGap, actionRoom, shown);
        Lag(Texts.Lag, new Vector2(at.X + numberLeft + number.Width + lagGap, middle), last.Lag, HitPop.FadeIn(age - HitPop.PeakAt));

        // The number may grow past the overlay's edge while it pops in.
        var color = Vector4.Lerp(DelayColor(last, margin), White, HitPop.Flash(age));
        drawList.PushClipRectFullScreen();
        Hit(new Vector2(at.X + numberLeft, middle), number, HitPop.Scale(age), color with { W = shown });
        drawList.PopClipRect();
    }

    /// <summary>A line with a clock and when a late GCD was, in the fight.</summary>
    /// <param name="at">The line's top left.</param>
    private void When(Vector2 at, GapRecord gap)
    {
        var middle = at.Y + Line / 2;
        var clock = Clock(new Vector2(at.X, middle));
        Text(Texts.Text, new Vector2(at.X + clock + 6 * unit, middle), Widgets.Clock(gap.Time), White);
    }

    /// <summary>The player's part of a delay, in the report's colour for it, and its lag beside it, if any.</summary>
    private void Delay(Vector2 at, GapRecord gap, double margin)
    {
        var words = "+" + Widgets.Seconds(gap.PlayerDelay);
        Text(Texts.Delay, at, words, DelayColor(gap, margin));
        Lag(Texts.Text, new Vector2(at.X + Texts.Delay.Width(words) + 7 * unit, at.Y), gap.Lag);
    }

    private float DelayWidth(double playerDelay, double lag) =>
        Texts.Delay.Width("+" + Widgets.Seconds(playerDelay)) + 7 * unit + LagWidth(Texts.Text, lag);

    /// <summary>The report's Player GCD Delay colours: white, yellow or red by how bad it is.</summary>
    private static Vector4 DelayColor(GapRecord gap, double margin) =>
        Widgets.SeverityColor(Severities.OfPlayerDelay(gap.PlayerDelay, margin)) ?? White;

    /// <summary>
    /// "(0.11s" and the Wifi icon the report has for lag, as high as the digits (the user), all in blue. Nothing when there is
    /// none to speak of.
    /// </summary>
    /// <param name="at">Its left side, at the middle of its digits.</param>
    private void Lag(OverlayFont font, Vector2 at, double lag, float opacity = 1)
    {
        if (lag < 0.005) {
            return;
        }

        var color = Widgets.LagColor with { W = opacity };
        var start = "(" + Widgets.Seconds(lag);
        Text(font, at, start, color);
        var x = at.X + font.Width(start) + 0.4f * font.DigitHeight;
        Wifi(at with { X = x }, font.DigitHeight, color);
        Text(font, at with { X = x + (WifiWidth + 0.2f) * font.DigitHeight }, ")", color);
    }

    private static float LagWidth(OverlayFont font, double lag) =>
        lag < 0.005 ? 0 : font.Width("(" + Widgets.Seconds(lag)) + (0.4f + WifiWidth + 0.2f) * font.DigitHeight + font.Width(")");

    /// <summary>A gap's icons (<see cref="IconRow"/>); hovering one tells about the action, as in the report.</summary>
    private void Icons(GapRecord gap, GameData data, Vector2 at, float size, float spacing, float room, float opacity = 1)
    {
        var (row, _, _) = IconRow.Place(gap.Actions.Select(a => a.Gcd).ToList(), size, spacing, room);
        for (var i = 0; i < row.Count; i++) {
            // On whole pixels, so they stay sharp.
            var min = Whole(at + new Vector2(row[i].X, row[i].Y));
            var max = min + new Vector2(MathF.Round(row[i].Side));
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
        var radius = 7.5f * unit;
        var center = new Vector2(at.X + radius, at.Y);
        if (partyList) {
            Face(center, radius, 4.6f * unit, BlueGlow with { W = 0.35f });
        }

        Face(center, radius, 1.6f * unit, White);
        return 2 * radius;

        void Face(Vector2 middle, float r, float thickness, Vector4 color)
        {
            var ink = ImGui.GetColorU32(color);
            drawList.AddCircle(middle, r - 0.8f * unit, ink, 32, thickness);
            drawList.AddLine(middle, middle - new Vector2(0, r * 0.55f), ink, thickness);
            drawList.AddLine(middle, middle + new Vector2(r * 0.42f, 0), ink, thickness);
        }
    }

    /// <summary>
    /// The report's Wifi icon beside text, drawn to its measures rather than written in its font, so that it is as high as the
    /// text's digits at any size.
    /// </summary>
    /// <param name="at">The middle of its left side.</param>
    private void Wifi(Vector2 at, float height, Vector4 color)
    {
        // It is 7 parts high and 10 wide: two bows a part thick around its foot, and a dot as wide as two on it.
        var part = height / 7;
        var foot = new Vector2(at.X + 5 * part, MathF.Round(at.Y + height / 2));
        if (partyList) {
            foreach (var ring in TextGlow) {
                Shape(part + 2 * ring.Distance * unit, DarkGlow with { W = ring.Alpha * color.W });
            }
        }

        Shape(part, color);

        void Shape(float thickness, Vector4 shade)
        {
            var ink = ImGui.GetColorU32(shade);
            ReadOnlySpan<(float Radius, float Side)> bows = [(6.5f, 0.765f), (4, 0.72f)];
            foreach (var (radius, side) in bows) {
                drawList.PathArcTo(foot, radius * part, -MathF.PI / 2 - side, -MathF.PI / 2 + side, 24);
                drawList.PathStroke(ink, ImDrawFlags.None, thickness);
                if (thickness == part) {
                    // Round ends.
                    foreach (var angle in (ReadOnlySpan<float>)[-side, side]) {
                        drawList.AddCircleFilled(
                            foot + radius * part * new Vector2(MathF.Sin(angle), -MathF.Cos(angle)), thickness / 2, ink, 12);
                    }
                }
            }

            drawList.AddCircleFilled(foot - new Vector2(0, part), (part + thickness) / 2, ink, 16);
        }
    }

    /// <summary>Text, white with the party list's blue glow or coloured with a dark one (none on the plain look).</summary>
    /// <param name="at">Its left side, at the middle of its digits.</param>
    private void Text(OverlayFont font, Vector2 at, string words, Vector4 color)
    {
        var start = Whole(new Vector2(at.X, at.Y + font.DigitHeight / 2));
        if (partyList) {
            var glow = color with { W = 1 } == White ? BlueGlow : DarkGlow;
            foreach (var ring in TextGlow) {
                font.Draw(drawList, words, start, ImGui.GetColorU32(glow with { W = ring.Alpha * color.W }), ring.Offsets, unit, 1);
            }
        }

        font.Draw(drawList, words, start, ImGui.GetColorU32(color), GlowRing.None, 1, 1);
    }

    /// <summary>The party list's heading: its wide font, white with a gold glow, on either look.</summary>
    /// <param name="at">Its left side, at the middle of its digits.</param>
    private void Heading(Vector2 at, string words)
    {
        var start = Whole(new Vector2(at.X, at.Y + heading.DigitHeight / 2));
        var total = heading.Of(words);
        foreach (var ring in TextGlow) {
            total.Draw(drawList, start, ImGui.GetColorU32(GoldGlow with { W = ring.Alpha }), ring.Offsets, unit, 1);
        }

        total.Draw(drawList, start, ImGui.GetColorU32(White), GlowRing.None, 1, 1);
    }

    /// <summary>
    /// A time in the damage numbers' font, dark around it and glowing in its own colour, on either look.
    /// </summary>
    /// <param name="at">Its left side, at the middle of its zeros, once it has settled.</param>
    /// <param name="scale">How big it is now: it grows around a point near its left, away from the icons.</param>
    private void Hit(Vector2 at, TimeWords time, float scale, Vector4 color)
    {
        // On whole pixels only once it has settled: it would grow in jerks.
        var start = new Vector2(at.X + 0.3f * time.Width * (1 - scale), at.Y + hit.DigitHeight * scale / 2);
        if (scale == 1) {
            start = Whole(start);
        }

        var dark = new Vector4(color.X * 0.12f, color.Y * 0.08f, 0.02f, 1);
        foreach (var ring in HitGlow) {
            var glow = (ring.Far ? color : dark) with { W = ring.Alpha * color.W };
            time.Draw(drawList, start, ImGui.GetColorU32(glow), ring.Offsets, unit, scale);
        }

        time.Draw(drawList, start, ImGui.GetColorU32(color), GlowRing.None, 1, scale);
    }

    /// <summary>On a whole pixel, where text and icons are sharpest.</summary>
    private static Vector2 Whole(Vector2 at) => new(MathF.Round(at.X), MathF.Round(at.Y));

    /// <summary>The fonts of the texts in one look.</summary>
    private sealed class TextFonts(Func<OverlayFont> make) : IDisposable
    {
        public OverlayFont Text { get; } = make();

        /// <summary>The time lost, on the Detailed overlay.</summary>
        public OverlayFont Delay { get; } = make();

        /// <summary>The lag beside the Simplified overlay's time lost.</summary>
        public OverlayFont Lag { get; } = make();

        public void Dispose()
        {
            Text.Dispose();
            Delay.Dispose();
            Lag.Dispose();
        }
    }

    /// <summary>One of the game's fonts for words with a time in them, whose "s" is smaller than the rest.</summary>
    /// <param name="unitSize">How big the "s" is against the rest.</param>
    private sealed class TimeFont(GameFontFamily family, float unitSize) : IDisposable
    {
        private readonly OverlayFont words = OverlayFont.Game(family);
        private readonly OverlayFont unit = OverlayFont.Game(family);

        public float DigitHeight => words.DigitHeight;

        public void Use(float size)
        {
            words.Use(size);
            unit.Use(size * unitSize);
        }

        public TimeWords Of(string text)
        {
            var end = text.IndexOf('s');
            (OverlayFont Font, string Words)[] parts =
                end < 0 ? [(words, text)] : [(words, text[..end]), (unit, "s"), (words, text[(end + 1)..])];
            var placed = new (OverlayFont, string, float)[parts.Length];
            var width = 0f;
            for (var i = 0; i < parts.Length; i++) {
                // Each on a whole pixel, or it would be blurred.
                placed[i] = (parts[i].Font, parts[i].Words, MathF.Round(width));
                width += parts[i].Font.Width(parts[i].Words);
            }

            return new TimeWords(placed, width);
        }

        public void Dispose()
        {
            words.Dispose();
            unit.Dispose();
        }
    }

    /// <summary>Words with a time, in parts of one size each: where each starts, and how wide they are together.</summary>
    private sealed record TimeWords((OverlayFont Font, string Words, float X)[] Parts, float Width)
    {
        /// <inheritdoc cref="OverlayFont.Draw"/>
        public void Draw(ImDrawListPtr drawList, Vector2 at, uint ink, ReadOnlySpan<Vector2> around, float apart, float stretch)
        {
            foreach (var (font, words, x) in Parts) {
                font.Draw(drawList, words, at with { X = at.X + x * stretch }, ink, around, apart, stretch);
            }
        }
    }

    /// <summary>Part of a glow: the text drawn faintly all around itself, at a distance.</summary>
    /// <param name="Far">In the text's own colour, where that glows.</param>
    private sealed record GlowRing(float Distance, float Alpha, bool Far = false)
    {
        /// <summary>No glow: the text itself, where it goes.</summary>
        public static readonly Vector2[] None = [Vector2.Zero];

        /// <summary>
        /// On whole pixels at a size of 1; at others they grow with it, or the glow would jump by whole pixels.
        /// </summary>
        public Vector2[] Offsets { get; } = Enumerable.Range(0, Far ? 16 : 8).Select(i => i * MathF.Tau / (Far ? 16 : 8))
            .Select(angle => Whole(Distance * new Vector2(MathF.Cos(angle), MathF.Sin(angle)))).ToArray();
    }
}
