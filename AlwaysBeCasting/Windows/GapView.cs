using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;

namespace AlwaysBeCasting.Windows;

/// <summary>How a gap is drawn, in the report's table and on the overlay.</summary>
internal static class GapView
{
    /// <summary>What "couldn't act" covers, for tooltips.</summary>
    private const string CouldNotAct = "no target, stunned, cutscene, limit break";

    private static readonly Vector4 CancelledTint = new(1, 1, 1, 0.4f);
    private static readonly Vector4 MissingIcon = new(0.3f, 0.3f, 0.3f, 1f);

    /// <summary>
    /// The gap's actions, like XIVAnalysis draws them: the GCDs full size, the oGCDs between them smaller and raised.
    /// A cancelled cast is faded and crossed out. Hover an icon for its name and timing.
    /// </summary>
    public static void Actions(GapRecord gap, GameData data, float size)
    {
        var small = size * 0.72f;
        var spacing = 3 * Widgets.Scale;
        var width = gap.Actions.Sum(a => a.Gcd ? size : small) + spacing * (gap.Actions.Count - 1);

        var start = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(width, ActionsHeight(size)));
        var drawList = ImGui.GetWindowDrawList();

        var x = start.X;
        foreach (var action in gap.Actions) {
            var side = action.Gcd ? size : small;
            var min = new Vector2(x, action.Gcd ? start.Y + Raise(size) : start.Y);
            var max = min + new Vector2(side, side);
            ActionIcon(drawList, action, data, min, max);
            if (ImGui.IsMouseHoveringRect(min, max)) {
                ActionTooltip(gap, action, data);
            }

            x += side + spacing;
        }
    }

    /// <summary>The height <see cref="Actions"/> takes for icons of <paramref name="size"/>.</summary>
    public static float ActionsHeight(float size) => size + Raise(size);

    /// <summary>How much higher the oGCDs are drawn than the GCDs.</summary>
    private static float Raise(float size) => size * 0.3f;

    /// <summary>An action's icon; a cancelled cast's faded and crossed out.</summary>
    public static void ActionIcon(ImDrawListPtr drawList, ActionRecord action, GameData data, Vector2 min, Vector2 max)
    {
        var info = data.Action(action.Kind, action.Id);
        if (info.Icon != 0) {
            var wrap = Service.TextureProvider.GetFromGameIcon(new GameIconLookup(info.Icon)).GetWrapOrEmpty();
            var tint = ImGui.GetColorU32(action.Cancelled ? CancelledTint : Vector4.One);
            drawList.AddImage(wrap.Handle, min, max, Vector2.Zero, Vector2.One, tint);
        }
        else {
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(MissingIcon));
        }

        if (action.Cancelled) {
            var red = ImGui.GetColorU32(ImGuiColors.DalamudRed);
            drawList.AddLine(min, max, red, 2 * Widgets.Scale);
            drawList.AddLine(new Vector2(min.X, max.Y), new Vector2(max.X, min.Y), red, 2 * Widgets.Scale);
        }
    }

    /// <summary>An action's name and timing: when, its cast, the server's answer and the animation lock.</summary>
    public static void ActionTooltip(GapRecord gap, ActionRecord action, GameData data)
    {
        using var tooltip = ImRaii.Tooltip();
        ImGui.TextUnformatted(data.Action(action.Kind, action.Id).Name);
        var kind = action.Cancelled ? "Cast cancelled" : action.Gcd ? "GCD" : "oGCD";
        ImGui.TextDisabled($"{kind}, {Widgets.ClockMs(action.Time)} (+{Widgets.Seconds(action.Time - gap.Time)})");
        if (action.CastTime > 0) {
            ImGui.TextDisabled($"Cast {Widgets.Seconds(action.CastTime)}");
        }

        if (AnswerText(action) is { } answer) {
            ImGui.TextDisabled(answer);
        }

        if (action.Lock is { } animationLock && !action.Cancelled) {
            ImGui.TextDisabled($"Animation lock {Widgets.Seconds(animationLock)}");
        }
    }

    /// <summary>
    /// When the server answered: "Server answered in 45 ms" (from the use); for a cast also how that compares with the
    /// end of its cast bar. Null for a cancelled cast.
    /// </summary>
    public static string? AnswerText(ActionRecord action)
    {
        if (action.Cancelled) {
            return null;
        }

        if (action.AnsweredAt is not { } answered) {
            // Reports from before 0.1.2.0 kept only the wait after the use or the cast.
            return action.Response is not { } response ? "No answer from the server was seen"
                : action.CastTime > 0 ? $"Server answered {Widgets.Milliseconds(response)} after the cast ended"
                : $"Server answered in {Widgets.Milliseconds(response)}";
        }

        var text = $"Server answered in {Widgets.Milliseconds(answered - action.Time)}";
        if (action.CastTime <= 0) {
            return text;
        }

        var afterCast = answered - action.WaitStart;
        return afterCast >= 0
            ? $"{text}, {Widgets.Milliseconds(afterCast)} after the cast ended"
            : $"{text}, {Widgets.Milliseconds(-afterCast)} before the cast bar ended";
    }

    /// <summary>
    /// The statuses that changed the cast or recast of the row's GCDs (Swiftcast, Lightspeed, Presence of Mind...), as
    /// their icons. Hover one for what it did to which GCD. Nothing when there's none.
    /// </summary>
    public static void Buffs(GapRecord gap, GameData data, float height)
    {
        var buffs = new List<(uint Status, List<ActionRecord> On)>();
        foreach (var action in gap.Actions) {
            foreach (var id in action.Buffs ?? []) {
                var index = buffs.FindIndex(b => b.Status == id);
                if (index < 0) {
                    buffs.Add((id, [action]));
                }
                else if (!buffs[index].On.Contains(action)) {
                    buffs[index].On.Add(action);
                }
            }
        }

        if (buffs.Count == 0) {
            return;
        }

        // Status icons are 3:4.
        var width = height * 0.75f;
        var spacing = 3 * Widgets.Scale;
        var start = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(buffs.Count * (width + spacing) - spacing, height));
        var drawList = ImGui.GetWindowDrawList();
        for (var i = 0; i < buffs.Count; i++) {
            var (id, on) = buffs[i];
            var info = data.Status(id);
            var min = start + new Vector2(i * (width + spacing), 0);
            var max = min + new Vector2(width, height);
            if (info.Icon != 0) {
                var wrap = Service.TextureProvider.GetFromGameIcon(new GameIconLookup(info.Icon)).GetWrapOrEmpty();
                drawList.AddImage(wrap.Handle, min, max);
            }
            else {
                drawList.AddRectFilled(min, max, ImGui.GetColorU32(MissingIcon));
            }

            if (ImGui.IsMouseHoveringRect(min, max)) {
                using var tooltip = ImRaii.Tooltip();
                ImGui.TextUnformatted(info.Name);
                var haste = TimingBuffs.Haste.Contains(id);
                ImGui.TextDisabled(haste ? "Haste: shorter casts and recasts" : "Shorter or no cast");
                foreach (var action in on) {
                    var effect = haste
                        ? $"recast {Widgets.Seconds(action.Recast ?? 0)}" + (action.CastTime > 0 ? $", cast {Widgets.Seconds(action.CastTime)}" : "")
                        : action.CastTime > 0 ? $"cast {Widgets.Seconds(action.CastTime)}" : "instant";
                    ImGui.TextDisabled($"{data.Action(action.Kind, action.Id).Name}, {Widgets.ClockMs(action.Time)}: {effect}");
                }
            }
        }
    }

    /// <summary>"3.44s between GCDs" (or until or after downtime) and the gap's flags, on one line (the overlay's row).</summary>
    public static void Info(GapRecord gap, GameData data, double margin)
    {
        ImGui.TextUnformatted(BetweenText(gap));
        Flags(gap, data, margin, sameLine: true);
    }

    /// <summary>The gap's length in words: between two GCDs, or up to or from downtime.</summary>
    public static string BetweenText(GapRecord gap)
    {
        var between = Widgets.Seconds(gap.Between);
        return (gap.AfterDowntime, gap.BeforeDowntime) switch
        {
            (false, false) => $"{between} between GCDs",
            (false, true) => $"{between} until downtime",
            (true, false) => $"{between} after downtime",
            _ => $"{between} between downtimes",
        };
    }

    /// <summary>The time between the two GCDs, or up to or from downtime (the report's Total column).</summary>
    public static void Total(GapRecord gap)
    {
        ImGui.TextUnformatted(Widgets.Seconds(gap.Between));
        var between = Widgets.Seconds(gap.Between);
        var expected = Widgets.Seconds(gap.Expected);
        Widgets.Tooltip((gap.AfterDowntime, gap.BeforeDowntime) switch
        {
            (false, false) => $"{between} between the two GCDs; the first one gives {expected}.",
            (false, true) => $"{between} from the GCD until you couldn't act ({CouldNotAct}); it gives {expected}" +
                (gap.CastNeeded >= 0.005 ? $", and the next needed {Widgets.Seconds(gap.CastNeeded)} to cast before then." : "."),
            (true, false) => $"{between} from when you could act again until the GCD. It may take {expected}: " +
                $"{Widgets.Seconds(GcdTracker.ReturnGrace)} to target and start, or what was left of the recast.",
            _ => $"{between} between two downtimes, with no GCD.",
        });
    }

    /// <summary>
    /// Icons for what else happened in the gap, on one line: out of range, a cancelled cast, late only because of lag,
    /// over weaving, idle before or slow after downtime. Nothing when there's none.
    /// </summary>
    public static void Flags(GapRecord gap, GameData data, double margin, bool sameLine = false)
    {
        var first = !sameLine;
        if (gap.RangeFlags.Count > 0) {
            Flag(ref first, FontAwesomeIcon.RulerHorizontal, ImGuiColors.DalamudOrange,
                "Out of range: the game refused an action\n" + string.Join("\n",
                    gap.RangeFlags.Select(f => $"{data.Message(f.MessageId)} ({Widgets.Clock(f.Time)}, +{Widgets.Seconds(f.Time - gap.Time)})")));
        }

        if (gap.HasCancelledCast) {
            Flag(ref first, FontAwesomeIcon.Ban, ImGuiColors.DalamudRed, "A cast was cancelled: its time is in the delay.");
        }

        if (gap.LateOnlyFromLag(margin)) {
            Flag(ref first, FontAwesomeIcon.Wifi, Widgets.LagColor, LagOnlyText(gap, margin));
        }

        if (gap.IsOverWoven) {
            Flag(ref first, FontAwesomeIcon.LayerGroup, Widgets.OverWeavingColor, OverWeavingText(gap));
        }

        if (gap.IsMiss(margin)) {
            var delay = Widgets.Seconds(gap.Delay);
            switch (gap.AfterDowntime, gap.BeforeDowntime) {
                case (false, true):
                    Flag(ref first, FontAwesomeIcon.HourglassEnd, Widgets.IdleColor, gap.CastNeeded >= 0.005
                        ? $"Idle before downtime: the GCD was ready {Widgets.Seconds(gap.Delay + gap.CastNeeded)} before you " +
                            $"couldn't act ({CouldNotAct}). Less the {Widgets.Seconds(gap.CastNeeded)} cast it needed to finish, " +
                            $"that's {delay} in which a GCD could still have gone off, and none did."
                        : $"Idle before downtime: the GCD was ready {delay} before you couldn't act ({CouldNotAct}), and none came.");
                    break;
                case (true, false):
                    Flag(ref first, FontAwesomeIcon.HourglassStart, Widgets.IdleColor,
                        $"Slow after downtime: the first GCD came {Widgets.Seconds(gap.Between)} after you could act again, " +
                        $"{delay} more than the {Widgets.Seconds(gap.Expected)} it may take.");
                    break;
                case (true, true):
                    Flag(ref first, FontAwesomeIcon.HourglassHalf, Widgets.IdleColor,
                        $"Idle between downtimes: you could act for {Widgets.Seconds(gap.Between)}, and no GCD came.");
                    break;
            }
        }
    }

    /// <summary>
    /// The GCD delay: orange when late, blue when late only because of lag, grey when not late (listed for an
    /// out-of-range flag). Hover for what it's made of.
    /// </summary>
    public static void Delay(GapRecord gap, double margin)
    {
        var text = Widgets.Seconds(gap.Delay);
        if (!gap.IsMiss(margin)) {
            ImGui.TextDisabled(text);
        }
        else {
            ImGui.TextColored(gap.LateOnlyFromLag(margin) ? Widgets.LagColor : Widgets.LateColor, text);
        }

        var tooltip = DelayText(gap, margin);
        if (tooltip.Length > 0) {
            Widgets.Tooltip(tooltip);
        }
    }

    /// <summary>
    /// Why the delay has its colour, and what it's made of: lag (actions waiting on the server), over weaving
    /// (animation locks that don't fit even with no lag), and the rest, slow (the GCD or a weave came late).
    /// </summary>
    public static string DelayText(GapRecord gap, double margin)
    {
        var lines = new List<string>();
        if (!gap.IsMiss(margin)) {
            lines.Add($"Within the {Widgets.Milliseconds(margin)} margin; listed for its out-of-range flag.");
        }
        else if (gap.LateOnlyFromLag(margin)) {
            lines.Add(LagOnlyText(gap, margin));
        }

        var (lag, overWeaving, slow) = Parts(gap);
        var parts = new List<string>();
        if (lag >= 0.005) {
            parts.Add($"{Widgets.Seconds(lag)} lag");
        }

        if (overWeaving >= 0.005) {
            parts.Add($"{Widgets.Seconds(overWeaving)} over weaving");
        }

        if (slow >= 0.005) {
            parts.Add($"{Widgets.Seconds(slow)} slow");
        }

        if (parts.Count > 0) {
            lines.Add($"{Widgets.Seconds(gap.Delay)} late: {string.Join(", ", parts)}.");
        }

        return string.Join("\n", lines);
    }

    /// <summary>The delay as lag, over weaving (the locks past the GCD's window with no lag) and the rest.</summary>
    public static (double Lag, double OverWeaving, double Slow) Parts(GapRecord gap)
    {
        var lag = Math.Min(gap.Lag, gap.Delay);
        var overWeaving = gap.IsOverWoven ? Math.Clamp(gap.WeaveTime - gap.Expected, 0, gap.Delay - lag) : 0;
        return (lag, overWeaving, Math.Max(0, gap.Delay - lag - overWeaving));
    }

    /// <summary>Why a GCD counts as late only because of lag.</summary>
    public static string LagOnlyText(GapRecord gap, double margin) =>
        $"Late only because of lag: without its {Widgets.Seconds(gap.Lag)} of lag it would be " +
        $"{Widgets.Seconds(gap.DelayWithoutLag)} late, within the {Widgets.Milliseconds(margin)} margin.";

    /// <summary>What didn't fit in an over-woven gap.</summary>
    public static string OverWeavingText(GapRecord gap)
    {
        var leading = gap.Actions.Count > 0 ? gap.Actions[0] : null;
        var takes = leading is { CastTime: > 0 }
            ? $"Its {Widgets.Seconds(leading.CastTime)} cast and the animation locks take"
            : "The animation locks take";
        return $"Over weaving: {gap.Weaves} oGCD{(gap.Weaves == 1 ? "" : "s")} after a GCD that gives " +
            $"{Widgets.Seconds(gap.Expected)}. {takes} {Widgets.Seconds(gap.WeaveTime)} even with no lag.";
    }

    /// <summary>The part of the delay that lag explains.</summary>
    public static void Lag(GapRecord gap)
    {
        if (gap.Lag < 0.005) {
            ImGui.TextDisabled("-");
            return;
        }

        ImGui.TextUnformatted(Widgets.Seconds(gap.Lag));
        Widgets.Tooltip("The part of the delay your actions spent waiting on the server's answers.");
    }

    private static void Flag(ref bool first, FontAwesomeIcon icon, Vector4 color, string tooltip)
    {
        if (!first) {
            ImGui.SameLine();
        }

        first = false;
        Widgets.Icon(icon, color);
        Widgets.Tooltip(tooltip);
    }
}
