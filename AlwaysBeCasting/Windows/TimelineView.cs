using System;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// Draws a gap's timeline (<see cref="TimelineLayout"/>) with ImGui, and a tooltip for what the mouse is on: an
/// action's icon, a stretch of the bar (how long it took), the GCD ready line, the delay's red edge, an out-of-range
/// mark, a "couldn't act" end.
/// </summary>
internal static class TimelineView
{
    /// <summary>
    /// Draws the timeline from <paramref name="origin"/> across <paramref name="width"/>, past the current clip
    /// rectangle's sides (it is drawn in a table's first cell, across the whole row), and returns its height. The caller
    /// reserves the height.
    /// </summary>
    /// <param name="stepMargin">The margin from the settings, for late only because of lag (the margin when null).</param>
    public static float Draw(GapRecord gap, GameData data, double margin, Vector2 origin, float width, double? stepMargin = null)
    {
        var timeline = Timeline.Of(gap);
        var layout = TimelineLayout.Compute(timeline, gap, origin, width, Widgets.Scale, ImGui.GetTextLineHeight(),
            static text => ImGui.CalcTextSize(text, false, -1).X);

        // The table cell's clip rectangle has the rows' visible height (under the frozen header) and the column's
        // width: keep its height, widen it to the row.
        var drawList = ImGui.GetWindowDrawList();
        var cell = drawList.CmdHeader.ClipRect;
        var clipMin = new Vector2(origin.X - 2 * layout.Scale, cell.Y);
        var clipMax = new Vector2(origin.X + width + 2 * layout.Scale, cell.W);
        if (clipMax.Y <= clipMin.Y || origin.Y > clipMax.Y || origin.Y + layout.Height < clipMin.Y) {
            return layout.Height;
        }

        drawList.PushClipRect(clipMin, clipMax, false);
        try {
            Shapes(drawList, layout, gap, data);
            var mouse = ImGui.GetMousePos();
            if (ImGui.IsWindowHovered() && mouse.X >= clipMin.X && mouse.X < clipMax.X && mouse.Y >= clipMin.Y && mouse.Y < clipMax.Y) {
                Hover(drawList, layout, gap, data, margin, stepMargin ?? margin, mouse);
            }
        }
        finally {
            drawList.PopClipRect();
        }

        return layout.Height;
    }

    /// <summary>"136 ms".</summary>
    private static string Ms(double seconds) => Widgets.Milliseconds(seconds);

    private static uint Color(Vector4 color) => ImGui.GetColorU32(color);

    private static void Shapes(ImDrawListPtr drawList, TimelineLayout layout, GapRecord gap, GameData data)
    {
        var scale = layout.Scale;
        var rounding = 4 * scale;
        var timeline = layout.Timeline;

        // The delay's red edge, behind the bar.
        if (layout.DelayBand is { } band) {
            drawList.AddRectFilled(new Vector2(band.Min, layout.BandTop), new Vector2(band.Max, layout.BandBottom), Color(TimelinePalette.Delay));
        }

        foreach (var box in layout.Boxes) {
            var ink = TimelinePalette.InkOf(timeline.Segments[box.Segment].Kind);
            var corners = (box.RoundLeft, box.RoundRight) switch
            {
                (true, true) => ImDrawFlags.RoundCornersAll,
                (true, false) => ImDrawFlags.RoundCornersLeft,
                (false, true) => ImDrawFlags.RoundCornersRight,
                _ => ImDrawFlags.RoundCornersNone,
            };
            drawList.AddRectFilled(box.Min, box.Max, Color(TimelinePalette.Of(ink)), rounding, corners);
            if (ink is TimelineInk.CancelledCast or TimelineInk.Refused) {
                Hatch(drawList, box.Min, box.Max, Color(TimelinePalette.Cast), scale);
            }
        }

        foreach (var cap in new[] { layout.StartCap, layout.EndCap }) {
            if (cap is { } c) {
                drawList.AddRectFilled(c.Min, c.Max, Color(TimelinePalette.CouldNotAct), 3 * scale);
                Hatch(drawList, c.Min, c.Max, Color(TimelinePalette.Hatch), scale);
            }
        }

        if (layout.ReadyX is { } readyX) {
            drawList.AddLine(new Vector2(readyX, layout.BandTop - 2 * scale), new Vector2(readyX, layout.BandBottom + scale),
                Color(TimelinePalette.Ready), 2 * scale);
        }

        // Each action's stretch, and its icon over the start.
        var bracket = Color(TimelinePalette.Bracket);
        var tick = layout.BracketY + 5 * scale;
        foreach (var b in layout.Brackets) {
            drawList.AddLine(new Vector2(b.MinX + 0.5f, tick), new Vector2(b.MinX + 0.5f, layout.BracketY), bracket);
            drawList.AddLine(new Vector2(b.MinX + 0.5f, layout.BracketY + 0.5f), new Vector2(b.MaxX - 0.5f, layout.BracketY + 0.5f), bracket);
            drawList.AddLine(new Vector2(b.MaxX - 0.5f, layout.BracketY), new Vector2(b.MaxX - 0.5f, tick), bracket);
        }

        foreach (var icon in layout.Icons) {
            GapView.ActionIcon(drawList, gap.Actions[icon.Action], data, icon.Min, icon.Max);
        }

        foreach (var mark in layout.RangeMarks) {
            drawList.AddTriangleFilled(mark.Left, mark.Right, mark.Tip, Color(TimelinePalette.OutOfRange));
        }

        // The axis and the times.
        var axis = Color(TimelinePalette.Axis);
        drawList.AddLine(new Vector2(layout.Left, layout.AxisTop + 0.5f), new Vector2(layout.Right, layout.AxisTop + 0.5f), axis);
        foreach (var x in layout.Ticks) {
            drawList.AddLine(new Vector2(x, layout.AxisTop), new Vector2(x, layout.TickBottom), axis);
        }

        var dim = ImGui.GetColorU32(ImGuiCol.TextDisabled);
        foreach (var label in layout.Labels) {
            drawList.AddText(label.Pos, dim, label.Text);
        }

        foreach (var entry in layout.Legend) {
            Swatch(drawList, entry.Ink, entry.SwatchMin, entry.SwatchMax, scale);
            drawList.AddText(entry.TextPos, dim, entry.Text);
        }
    }

    /// <summary>The legend's sample of a mark.</summary>
    private static void Swatch(ImDrawListPtr drawList, TimelineInk ink, Vector2 min, Vector2 max, float scale)
    {
        var color = Color(TimelinePalette.Of(ink));
        switch (ink) {
            case TimelineInk.Ready:
                var x = (min.X + max.X) / 2;
                drawList.AddLine(new Vector2(x, min.Y - 2 * scale), new Vector2(x, max.Y + 2 * scale), color, 2 * scale);
                break;
            case TimelineInk.OutOfRange:
                drawList.AddTriangleFilled(new Vector2(min.X, min.Y + scale), new Vector2(max.X, min.Y + scale),
                    new Vector2((min.X + max.X) / 2, max.Y - scale), color);
                break;
            default:
                drawList.AddRectFilled(min, max, color, 2 * scale);
                if (ink is TimelineInk.CancelledCast or TimelineInk.Refused or TimelineInk.CouldNotAct) {
                    Hatch(drawList, min, max, Color(ink == TimelineInk.CouldNotAct ? TimelinePalette.Hatch : TimelinePalette.Cast), scale);
                }

                break;
        }
    }

    /// <summary>Diagonal lines over a rectangle (a cancelled cast, "couldn't act").</summary>
    private static void Hatch(ImDrawListPtr drawList, Vector2 min, Vector2 max, uint color, float scale)
    {
        drawList.PushClipRect(min, max, true);
        var height = max.Y - min.Y;
        var step = 5 * scale;
        for (var x = min.X - height; x < max.X; x += step) {
            drawList.AddLine(new Vector2(x, max.Y), new Vector2(x + height, min.Y), color, 1.2f * scale);
        }

        drawList.PopClipRect();
    }

    private static void Hover(
        ImDrawListPtr drawList, TimelineLayout layout, GapRecord gap, GameData data, double margin, double stepMargin, Vector2 mouse)
    {
        var scale = layout.Scale;
        var timeline = layout.Timeline;

        foreach (var icon in layout.Icons) {
            if (ImGui.IsMouseHoveringRect(icon.Min, icon.Max, false)) {
                GapView.ActionTooltip(gap, gap.Actions[icon.Action], data);
                return;
            }
        }

        foreach (var mark in layout.RangeMarks) {
            var pad = new Vector2(2 * scale, 2 * scale);
            if (ImGui.IsMouseHoveringRect(mark.Left - pad, new Vector2(mark.Right.X, mark.Tip.Y) + pad, false)) {
                var flag = gap.RangeFlags[mark.Flag];
                Tooltip("Out of range", $"{data.Message(flag.MessageId)}\nAt {Ms(flag.Time - gap.Time)}");
                return;
            }
        }

        if (layout.ReadyX is { } readyX && Math.Abs(mouse.X - readyX) <= 3 * scale
            && mouse.Y >= layout.BandTop - 2 * scale && mouse.Y <= layout.BandBottom + scale) {
            Tooltip($"GCD ready at {Ms(timeline.Ready)}", ReadyText(gap, timeline, data, margin, stepMargin));
            return;
        }

        foreach (var (cap, start) in new[] { (layout.StartCap, true), (layout.EndCap, false) }) {
            if (cap is { } c && ImGui.IsMouseHoveringRect(c.Min, c.Max, false)) {
                Tooltip("Couldn't act", (start ? "Until 0 ms" : $"From {Ms(timeline.GapEnd)}") +
                    ": no target, stunned, cutscene, limit break. Not measured.");
                return;
            }
        }

        if (mouse.Y >= layout.BarTop && mouse.Y < layout.BarBottom) {
            for (var i = 0; i < layout.Boxes.Count; i++) {
                var box = layout.Boxes[i];
                var last = i == layout.Boxes.Count - 1;
                if (mouse.X >= box.HitMinX && (mouse.X < box.HitMaxX || (last && mouse.X <= box.HitMaxX))) {
                    var outline = new Vector2(scale, scale);
                    drawList.AddRect(box.Min - outline, box.Max + outline, Color(TimelinePalette.Ready), 3 * scale,
                        ImDrawFlags.RoundCornersAll, 1.5f * scale);
                    SegmentTooltip(timeline.Segments[box.Segment], timeline, gap, data, stepMargin);
                    return;
                }
            }
        }

        if (layout.DelayBand is { } band && mouse.X >= band.Min && mouse.X <= band.Max
            && mouse.Y >= layout.BandTop && mouse.Y <= layout.BandBottom) {
            Tooltip($"GCD delay {Widgets.Seconds(gap.Delay)}", DelayText(gap, timeline, data, margin, stepMargin));
        }
    }

    private static void SegmentTooltip(TimelineSegment segment, Timeline timeline, GapRecord gap, GameData data, double stepMargin)
    {
        var action = segment.Action >= 0 ? gap.Actions[segment.Action] : null;
        var name = action is null ? null : data.Action(action.Kind, action.Id).Name;
        var title = segment.Kind switch
        {
            TimelineKind.NoTimeToCast => "Too late for a GCD",
            TimelineKind.Waiting when timeline.AfterDowntime && segment.End <= timeline.Ready + 1e-6
                && gap.Expected <= gap.ReturnGrace + 1e-3 => "Time to target and start",
            _ => TimelinePalette.Name(TimelinePalette.InkOf(segment.Kind)),
        };

        var lines = new System.Collections.Generic.List<string>();
        if (name is not null) {
            lines.Add(name);
        }

        lines.Add($"{Ms(segment.Start)} to {Ms(segment.End)}");
        switch (segment.Kind) {
            case TimelineKind.Cast when action is { CastByServerOnly: true }:
                lines.Add(GapView.ServerCastText);
                break;
            case TimelineKind.Cast when action is { ChannelledUntil: not null }:
                lines.Add(GapView.ChannelText);
                break;
            case TimelineKind.CancelledCast:
                var gcd = action is { CastByServerOnly: true } ? "the next GCD still waits for its recast" : "the game gave the GCD back";
                lines.Add(action is not null && GapView.CauseText(action.CancelCause) is { } cause
                    ? $"The cast was cancelled: {cause}, not your doing ({gcd})."
                    : $"The cast was cancelled ({gcd}).");
                if (action is { CastByServerOnly: true }) {
                    lines.Add(GapView.ServerCastText);
                }

                break;
            case TimelineKind.Refused when action is not null:
                lines.Add("The server refused it: it didn't happen, and the game took it back.");
                AddAnswer(lines, action);
                break;
            case TimelineKind.AnimationLock when action is not null:
                if (action.Lock is null) {
                    lines.Add("The usual lock: no answer from the server was seen.");
                }
                else if (action.LockedUntil is not null && segment.Duration < action.LockOrDefault - 0.0005) {
                    lines.Add($"The server gave {Ms(action.LockOrDefault)}.");
                }

                AddAnswer(lines, action);
                break;
            case TimelineKind.Lag when action is not null:
                lines.Add(action.LockedUntil is not null
                    ? $"The game kept the lock this much past its {Ms(action.LockOrDefault)}, waiting on the server's answer."
                    : "The server's answer took this long, so the animation lock ended this much later.");
                AddAnswer(lines, action);
                break;
            case TimelineKind.Waiting:
                lines.Add(timeline.AfterDowntime && segment.End <= timeline.Ready + 1e-6
                    ? gap.Expected <= gap.ReturnGrace + 1e-3
                        ? $"After you could act again, {Widgets.Seconds(gap.ReturnGrace)} to target and start a GCD."
                        : "Free to act; the recast left from before the downtime was still running."
                    : "Free to act (time to weave); the GCD wasn't ready yet.");
                if (segment.Start < timeline.Ready - 1e-6 && GapView.RestartText(gap) is { } restart) {
                    lines.Add(restart);
                }

                AddSlowStep(lines, segment, timeline, gap, data, stepMargin, afterReady: false);
                break;
            case TimelineKind.Delay:
                lines.Add("Free to act with the GCD ready, and no GCD.");
                AddSlowStep(lines, segment, timeline, gap, data, stepMargin, afterReady: true);
                break;
            case TimelineKind.NoTimeToCast:
                lines.Add($"The GCD was ready, but its {Widgets.Seconds(gap.CastNeeded)} cast couldn't have finished before " +
                    "you couldn't act: not a delay.");
                break;
        }

        var inDelay = timeline.DelayOverlap(segment.Start, segment.End);
        if (segment.Kind is not (TimelineKind.Delay or TimelineKind.Waiting or TimelineKind.NoTimeToCast) && inDelay >= 0.0005) {
            lines.Add(inDelay >= segment.Duration - 0.0005
                ? "All of it after the GCD was ready: part of the GCD delay."
                : $"{Ms(inDelay)} of it after the GCD was ready: part of the GCD delay.");
        }

        Tooltip($"{title}: {Ms(segment.Duration)}", string.Join("\n", lines));
    }

    /// <summary>
    /// For a stretch the player could act in: the time it made them slow, if it did (<see cref="GapRecord.SlowSteps"/>),
    /// as the Total GCD Delay's tooltip says it. Before the trailing GCD or the downtime only the wait after the GCD was
    /// ready counts (<paramref name="afterReady"/>).
    /// </summary>
    private static void AddSlowStep(System.Collections.Generic.List<string> lines, TimelineSegment segment, Timeline timeline,
        GapRecord gap, GameData data, double stepMargin, bool afterReady)
    {
        // The action after the stretch; none at the end of a gap cut by downtime.
        var next = -1;
        foreach (var slot in timeline.Slots) {
            if (slot.Start >= segment.End - 1e-6) {
                next = slot.Action;
                break;
            }
        }

        foreach (var step in gap.SlowSteps(stepMargin)) {
            if (step.Action == next && (afterReady || step.ActionCount > 0)) {
                lines.Add(GapView.SlowStepText(gap, data, step, stepMargin));
            }
        }
    }

    private static void AddAnswer(System.Collections.Generic.List<string> lines, ActionRecord action)
    {
        if (GapView.AnswerText(action) is { } answer) {
            lines.Add(answer + ".");
        }
    }

    /// <summary>When the GCD was ready, and why then.</summary>
    private static string ReadyText(GapRecord gap, Timeline timeline, GameData data, double margin, double stepMargin)
    {
        string why;
        if (gap.AfterDowntime) {
            why = gap.Expected <= gap.ReturnGrace + 1e-3
                ? $"{Widgets.Seconds(gap.ReturnGrace)} after you could act again: time to target and start."
                : "When the recast left from before the downtime ended.";
        }
        else if (gap.Leading is { } leading) {
            var name = data.Action(leading.Kind, leading.Id).Name;
            var needed = gap.Expected - gap.RecastLag;
            var recast = Widgets.Seconds(leading.Recast ?? 0);
            why = needed <= (leading.Recast ?? 0) + 0.0005 ? $"{name}'s recast: {Widgets.Seconds(needed)}."
                : leading.ChannelTime > 0 ? $"{name}'s {Widgets.Seconds(leading.ChannelTime)} cast, longer than its {recast} recast."
                : leading.CastTime > 0
                    ? $"{name}'s {Widgets.Seconds(leading.CastTime)} cast and {Widgets.Seconds(GcdTracker.CasterTax)} caster tax, " +
                        $"longer than its {recast} recast."
                : $"{name}'s recast: {Widgets.Seconds(needed)}.";
            if (GapView.RestartText(gap) is { } restart) {
                why += "\n" + restart;
            }
        }
        else {
            why = $"{Widgets.Seconds(gap.Expected)} after the start.";
        }

        return timeline.HasDelay ? why + "\n" + DelayText(gap, timeline, data, margin, stepMargin) : why;
    }

    /// <summary>The delay's stretch and what it's made of (as the GCD Delay column's tooltip).</summary>
    private static string DelayText(GapRecord gap, Timeline timeline, GameData data, double margin, double stepMargin)
    {
        var until = gap.BeforeDowntime
            ? gap.CastNeeded >= 0.0005
                ? $"From the GCD ready until {Widgets.Seconds(gap.CastNeeded)} before you couldn't act (time for its cast)."
                : "From the GCD ready until you couldn't act."
            : "From the GCD ready until the next GCD.";
        var parts = GapView.DelayText(gap, data, margin, stepMargin);
        return parts.Length > 0 ? until + "\n" + parts : until;
    }

    /// <summary>A title, then wrapped grey lines.</summary>
    private static void Tooltip(string title, string text)
    {
        using var tooltip = ImRaii.Tooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 26f);
        ImGui.TextUnformatted(title);
        if (text.Length > 0) {
            ImGui.TextDisabled(text);
        }

        ImGui.PopTextWrapPos();
    }
}
