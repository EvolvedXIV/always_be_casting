using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;

namespace AlwaysBeCasting.Windows;

/// <summary>What a mark on the timeline shows: its colour and its name in the legend.</summary>
internal enum TimelineInk : byte
{
    Cast,
    CancelledCast,
    AnimationLock,
    Lag,
    Waiting,
    Delay,
    Ready,
    CouldNotAct,
    OutOfRange,
    Refused,
}

/// <summary>
/// The timeline's colours: the dataviz skill's palette, dark steps. Cast, animation lock, lag and delay can each touch
/// any other, so they were checked as a set with every pair (its validator, against a dark surface: all checks pass).
/// </summary>
internal static class TimelinePalette
{
    public static readonly Vector4 Cast = Hex(0x338ced);
    public static readonly Vector4 AnimationLock = Hex(0x00a888);
    public static readonly Vector4 Lag = Hex(0xd28e05);
    public static readonly Vector4 Delay = Hex(0xdc3c3d);
    public static readonly Vector4 Waiting = Hex(0x474747);
    public static readonly Vector4 CouldNotAct = Hex(0x2b2b2b);
    public static readonly Vector4 Hatch = Hex(0x666666);
    public static readonly Vector4 Ready = Hex(0xefefef);
    public static readonly Vector4 Bracket = Hex(0x8c8c8c);
    public static readonly Vector4 Axis = Hex(0x666666);

    /// <summary>As the report's out-of-range flag (DalamudOrange).</summary>
    public static readonly Vector4 OutOfRange = new(1f, 0.709f, 0f, 1f);

    public static Vector4 Of(TimelineInk ink) => ink switch
    {
        TimelineInk.Cast => Cast,
        TimelineInk.CancelledCast or TimelineInk.Refused => WithAlpha(Cast, 0.35f),
        TimelineInk.AnimationLock => AnimationLock,
        TimelineInk.Lag => Lag,
        TimelineInk.Waiting => Waiting,
        TimelineInk.Delay => Delay,
        TimelineInk.Ready => Ready,
        TimelineInk.CouldNotAct => CouldNotAct,
        _ => OutOfRange,
    };

    public static TimelineInk InkOf(TimelineKind kind) => kind switch
    {
        TimelineKind.Cast => TimelineInk.Cast,
        TimelineKind.CancelledCast => TimelineInk.CancelledCast,
        TimelineKind.Refused => TimelineInk.Refused,
        TimelineKind.AnimationLock => TimelineInk.AnimationLock,
        TimelineKind.Lag => TimelineInk.Lag,
        TimelineKind.Delay => TimelineInk.Delay,
        _ => TimelineInk.Waiting,
    };

    public static string Name(TimelineInk ink) => ink switch
    {
        TimelineInk.Cast => "Cast",
        TimelineInk.CancelledCast => "Cancelled cast",
        TimelineInk.Refused => "Refused",
        TimelineInk.AnimationLock => "Animation lock",
        TimelineInk.Lag => "Lag",
        TimelineInk.Waiting => "Waiting CD",
        TimelineInk.Delay => "Delay",
        TimelineInk.Ready => "GCD ready",
        TimelineInk.CouldNotAct => "Couldn't act",
        _ => "Out of range",
    };

    public static Vector4 WithAlpha(Vector4 color, float alpha) => new(color.X, color.Y, color.Z, alpha);

    private static Vector4 Hex(uint rgb) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
}

/// <summary>A stretch of the bar: <paramref name="Min"/>–<paramref name="Max"/> drawn, the whole stretch hovered.</summary>
internal readonly record struct TimelineBox(int Segment, Vector2 Min, Vector2 Max, float HitMinX, float HitMaxX, bool RoundLeft, bool RoundRight);

internal readonly record struct TimelineIcon(int Action, Vector2 Min, Vector2 Max);

/// <summary>An action's stretch over the bar: a line with a tick down at each end.</summary>
internal readonly record struct TimelineBracket(float MinX, float MaxX);

internal readonly record struct TimelineLabel(string Text, Vector2 Pos, float Width);

internal readonly record struct TimelineLegendEntry(TimelineInk Ink, Vector2 SwatchMin, Vector2 SwatchMax, string Text, Vector2 TextPos);

/// <summary>An out-of-range flag: a small triangle pointing down at the bar.</summary>
internal readonly record struct TimelineRangeMark(int Flag, Vector2 Left, Vector2 Right, Vector2 Tip);

/// <summary>
/// Where everything of a gap's timeline goes, in screen pixels, without drawing it (kept free of the game and ImGui so
/// it can be checked outside the game). From the top: the actions' icons at their use (a second row when they'd
/// overlap), a bracket over each action's stretch, the bar (cast, animation lock, lag, waiting, delay; the GCD delay
/// edged in red above and below, the GCD ready marked with a line; "couldn't act" ends), the times of the stretches'
/// edges in milliseconds (in two rows; those that don't fit are left out), and a legend of what's on it.
/// </summary>
internal sealed class TimelineLayout
{
    // Sizes at scale 1.
    private const float PadY = 6;
    private const float IconGcd = 24;
    private const float IconOgcd = 20;
    private const float IconGap = 3;
    private const float BracketTick = 5;
    private const float BandPad = 3;
    private const float BarHeight = 18;
    private const float TickLength = 4;
    private const float LabelGap = 8;
    private const float SegmentGap = 1;
    private const float CapWidth = 16;
    private const float CapGap = 2;
    private const float SwatchSize = 10;
    private const float SwatchGap = 5;
    private const float LegendGap = 16;
    private const float RangeMark = 8;
    private const int LabelRows = 2;

    private readonly double span;

    private TimelineLayout(Timeline timeline, Vector2 origin, float width, float scale)
    {
        Timeline = timeline;
        Origin = origin;
        Width = width;
        Scale = scale;
        var cap = (CapWidth + CapGap) * scale;
        Left = origin.X + (timeline.AfterDowntime ? cap : 0);
        Right = Math.Max(Left + 40 * scale, origin.X + width - (timeline.BeforeDowntime ? cap : 0));
        span = timeline.End > 1e-6 ? timeline.End : 1;
    }

    public Timeline Timeline { get; }

    public Vector2 Origin { get; }

    public float Width { get; }

    public float Scale { get; }

    public float Height { get; private set; }

    /// <summary>Where the bar starts and ends.</summary>
    public float Left { get; }

    /// <inheritdoc cref="Left"/>
    public float Right { get; }

    public float BracketY { get; private set; }

    public float BarTop { get; private set; }

    public float BarBottom { get; private set; }

    /// <summary>The red edge of the GCD delay, just above and below the bar.</summary>
    public float BandTop { get; private set; }

    /// <inheritdoc cref="BandTop"/>
    public float BandBottom { get; private set; }

    public float AxisTop { get; private set; }

    public float TickBottom { get; private set; }

    public float? ReadyX { get; private set; }

    /// <summary>The GCD delay's stretch.</summary>
    public (float Min, float Max)? DelayBand { get; private set; }

    /// <summary>Couldn't act, before the start (after downtime) and after the end (before downtime).</summary>
    public (Vector2 Min, Vector2 Max)? StartCap { get; private set; }

    /// <inheritdoc cref="StartCap"/>
    public (Vector2 Min, Vector2 Max)? EndCap { get; private set; }

    public List<TimelineBox> Boxes { get; } = [];

    public List<TimelineIcon> Icons { get; } = [];

    public List<TimelineBracket> Brackets { get; } = [];

    public List<float> Ticks { get; } = [];

    public List<TimelineLabel> Labels { get; } = [];

    public List<TimelineRangeMark> RangeMarks { get; } = [];

    public List<TimelineLegendEntry> Legend { get; } = [];

    /// <summary>The time on the bar at screen x.</summary>
    public float X(double time) => Left + (float)(Math.Clamp(time, 0, span) / span) * (Right - Left);

    /// <summary>"1440ms": a time on the timeline.</summary>
    public static string Label(double seconds) => $"{Math.Round(seconds * 1000):0}ms";

    /// <param name="origin">The top left corner.</param>
    /// <param name="width">The width it may take; it fits the timeline in it.</param>
    /// <param name="scale">The UI's scale.</param>
    /// <param name="lineHeight">The height of a line of text.</param>
    /// <param name="textWidth">How wide a text is drawn.</param>
    public static TimelineLayout Compute(Timeline timeline, GapRecord gap, Vector2 origin, float width, float scale,
        float lineHeight, Func<string, float> textWidth)
    {
        var layout = new TimelineLayout(timeline, origin, width, scale);
        layout.Place(gap, lineHeight, textWidth);
        return layout;
    }

    private void Place(GapRecord gap, float lineHeight, Func<string, float> textWidth)
    {
        var scale = Scale;

        // Icons: at their use, left-aligned with their bracket; one that would overlap the one before goes a row up.
        var rowRight = new[] { float.NegativeInfinity, float.NegativeInfinity };
        var spacing = 2 * scale;
        var placed = new List<(int Action, float X, float Size, int Row)>();
        foreach (var slot in Timeline.Slots) {
            var size = (gap.Actions[slot.Action].Gcd ? IconGcd : IconOgcd) * scale;
            var x = Math.Min(X(slot.Start), Origin.X + Width - size);
            var row = x >= rowRight[0] + spacing ? 0 : x >= rowRight[1] + spacing ? 1 : rowRight[0] <= rowRight[1] ? 0 : 1;
            x = Math.Max(x, rowRight[row] + spacing);
            rowRight[row] = x + size;
            placed.Add((slot.Action, x, size, row));
        }

        var rows = placed.Count == 0 ? 0 : placed.Max(p => p.Row) + 1;
        var rowHeight = (IconGcd + IconGap) * scale;
        var top = Origin.Y + PadY * scale;
        var iconBottom = top + rows * rowHeight - IconGap * scale;
        foreach (var (action, x, size, row) in placed) {
            var bottom = iconBottom - row * rowHeight;
            Icons.Add(new TimelineIcon(action, new Vector2(x, bottom - size), new Vector2(x + size, bottom)));
        }

        // The bracket, the bar with the delay's edges around it, the axis.
        BracketY = rows > 0 ? iconBottom + 3 * scale : top;
        BandTop = BracketY + (BracketTick + 1) * scale;
        BarTop = BandTop + BandPad * scale;
        BarBottom = BarTop + BarHeight * scale;
        BandBottom = BarBottom + BandPad * scale;
        AxisTop = BandBottom + 2 * scale;
        TickBottom = AxisTop + TickLength * scale;

        foreach (var slot in Timeline.Slots) {
            Brackets.Add(new TimelineBracket(X(slot.Start), X(slot.End)));
        }

        var segments = Timeline.Segments;
        var gapPx = Math.Max(1, SegmentGap * scale);
        for (var i = 0; i < segments.Count; i++) {
            var x1 = X(segments[i].Start);
            var x2 = X(segments[i].End);
            var drawn = i < segments.Count - 1 ? Math.Max(x1 + 1, x2 - gapPx) : Math.Max(x1 + 1, x2);
            Boxes.Add(new TimelineBox(i, new Vector2(x1, BarTop), new Vector2(drawn, BarBottom), x1, x2, i == 0, i == segments.Count - 1));
        }

        if (Timeline.AfterDowntime) {
            StartCap = (new Vector2(Origin.X, BarTop), new Vector2(Origin.X + CapWidth * scale, BarBottom));
        }

        if (Timeline.BeforeDowntime) {
            EndCap = (new Vector2(Right + CapGap * scale, BarTop), new Vector2(Right + (CapGap + CapWidth) * scale, BarBottom));
        }

        if (Timeline.Ready > 0 && Timeline.Ready <= Timeline.End + 1e-9) {
            ReadyX = X(Timeline.Ready);
        }

        if (Timeline.HasDelay) {
            DelayBand = (X(Timeline.DelayStart), X(Timeline.DelayEnd));
        }

        for (var i = 0; i < gap.RangeFlags.Count; i++) {
            var x = X(gap.RangeFlags[i].Time - gap.Time);
            var half = RangeMark * scale / 2;
            RangeMarks.Add(new TimelineRangeMark(i, new Vector2(x - half, BracketY), new Vector2(x + half, BracketY),
                new Vector2(x, BracketY + RangeMark * scale * 0.75f)));
        }

        var labelRows = PlaceAxis(lineHeight, textWidth);
        PlaceLegend(TickBottom + labelRows * lineHeight + 6 * scale, lineHeight, textWidth);
    }

    /// <summary>A tick at every edge; times under them by importance, in up to two rows. Returns the rows used.</summary>
    private int PlaceAxis(float lineHeight, Func<string, float> textWidth)
    {
        var times = new List<(double Time, int Priority)> { (0, 0), (Timeline.End, 0) };
        times.AddRange(Timeline.Slots.Select(s => (s.Start, 1)));
        if (ReadyX is not null) {
            times.Add((Timeline.Ready, 2));
        }

        if (Timeline.HasDelay) {
            times.Add((Timeline.DelayEnd, 3));
        }

        times.Add((Timeline.GapEnd, 3));
        foreach (var segment in Timeline.Segments) {
            times.Add((segment.Start, 4));
            times.Add((segment.End, 4));
        }

        foreach (var x in times.Select(t => MathF.Round(X(t.Time) * 2) / 2).Distinct().Order()) {
            Ticks.Add(x);
        }

        var labelled = new HashSet<long>();
        var taken = new List<(float Min, float Max)>[LabelRows];
        for (var row = 0; row < LabelRows; row++) {
            taken[row] = [];
        }

        var used = 0;
        var gap = LabelGap * Scale;
        foreach (var (time, _) in times.OrderBy(t => t.Priority).ThenBy(t => t.Time)) {
            var ms = (long)Math.Round(time * 1000);
            if (!labelled.Add(ms)) {
                continue;
            }

            var text = Label(time);
            var w = textWidth(text);
            var x = Math.Clamp(X(time) - w / 2, Origin.X, Math.Max(Origin.X, Origin.X + Width - w));
            for (var row = 0; row < LabelRows; row++) {
                if (taken[row].Any(t => x < t.Max + gap && x + w + gap > t.Min)) {
                    continue;
                }

                taken[row].Add((x, x + w));
                Labels.Add(new TimelineLabel(text, new Vector2(x, TickBottom + 1 * Scale + row * lineHeight), w));
                used = Math.Max(used, row + 1);
                break;
            }
        }

        return used;
    }

    /// <summary>A swatch and a name for each kind of mark shown, on as many lines as it takes.</summary>
    private void PlaceLegend(float top, float lineHeight, Func<string, float> textWidth)
    {
        var kinds = Timeline.Segments.Select(s => TimelinePalette.InkOf(s.Kind)).ToHashSet();
        var inks = new List<TimelineInk>();
        foreach (var ink in new[] { TimelineInk.Cast, TimelineInk.CancelledCast, TimelineInk.Refused, TimelineInk.AnimationLock, TimelineInk.Lag, TimelineInk.Waiting }) {
            if (kinds.Contains(ink)) {
                inks.Add(ink);
            }
        }

        if (kinds.Contains(TimelineInk.Delay) || DelayBand is not null) {
            inks.Add(TimelineInk.Delay);
        }

        if (ReadyX is not null) {
            inks.Add(TimelineInk.Ready);
        }

        if (StartCap is not null || EndCap is not null) {
            inks.Add(TimelineInk.CouldNotAct);
        }

        if (RangeMarks.Count > 0) {
            inks.Add(TimelineInk.OutOfRange);
        }

        var scale = Scale;
        var swatch = SwatchSize * scale;
        var x = Origin.X;
        var y = top;
        foreach (var ink in inks) {
            var text = TimelinePalette.Name(ink);
            var width = swatch + SwatchGap * scale + textWidth(text);
            if (x > Origin.X && x + width > Origin.X + Width) {
                x = Origin.X;
                y += lineHeight + 2 * scale;
            }

            var swatchMin = new Vector2(x, y + (lineHeight - swatch) / 2);
            Legend.Add(new TimelineLegendEntry(ink, swatchMin, swatchMin + new Vector2(swatch, swatch), text,
                new Vector2(x + swatch + SwatchGap * scale, y)));
            x += width + LegendGap * scale;
        }

        Height = (inks.Count > 0 ? y + lineHeight : top) + PadY * scale - Origin.Y;
    }
}
