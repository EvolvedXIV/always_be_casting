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
    private static readonly Vector4 CancelledTint = new(1, 1, 1, 0.4f);
    private static readonly Vector4 MissingIcon = new(0.3f, 0.3f, 0.3f, 1f);

    /// <summary>
    /// The gap's actions, like XIVAnalysis draws them: the GCDs full size, the oGCDs between them smaller and raised.
    /// A cancelled cast is faded and crossed out. Hover an icon for its name and timing.
    /// </summary>
    public static void Actions(GapRecord gap, GameData data, float size)
    {
        var small = size * 0.72f;
        var raise = size * 0.3f;
        var spacing = 3 * Widgets.Scale;
        var height = size + raise;
        var width = gap.Actions.Sum(a => a.Gcd ? size : small) + spacing * (gap.Actions.Count - 1);

        var start = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(width, height));
        var drawList = ImGui.GetWindowDrawList();

        var x = start.X;
        foreach (var action in gap.Actions) {
            var side = action.Gcd ? size : small;
            var min = new Vector2(x, action.Gcd ? start.Y + raise : start.Y);
            var max = min + new Vector2(side, side);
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

            if (ImGui.IsMouseHoveringRect(min, max)) {
                using var tooltip = ImRaii.Tooltip();
                ImGui.TextUnformatted(info.Name);
                var kind = action.Cancelled ? "Cast cancelled" : action.Gcd ? "GCD" : "oGCD";
                ImGui.TextDisabled($"{kind}, {Widgets.Clock(action.Time)} (+{Widgets.Seconds(action.Time - gap.Time)})");
                if (action.CastTime > 0) {
                    ImGui.TextDisabled($"Cast {Widgets.Seconds(action.CastTime)}");
                }

                if (action.Response is { } response) {
                    ImGui.TextDisabled($"Server answered in {Widgets.Milliseconds(response)}");
                }
            }

            x += side + spacing;
        }
    }

    /// <summary>"3.44s between GCDs", and icons for what else happened in the gap.</summary>
    public static void Info(GapRecord gap, GameData data)
    {
        ImGui.TextUnformatted($"{Widgets.Seconds(gap.Between)} between GCDs");

        var first = true;
        if (gap.RangeFlags.Count > 0) {
            Flag(ref first, FontAwesomeIcon.RulerHorizontal, ImGuiColors.DalamudOrange,
                "Out of range: the game refused an action\n" + string.Join("\n",
                    gap.RangeFlags.Select(f => $"{data.Message(f.MessageId)} ({Widgets.Clock(f.Time)}, +{Widgets.Seconds(f.Time - gap.Time)})")));
        }

        if (gap.HasCancelledCast) {
            Flag(ref first, FontAwesomeIcon.Ban, ImGuiColors.DalamudRed, "A cast was cancelled: its time is in the delay.");
        }

        if (gap.Downtime >= 0.05) {
            Flag(ref first, FontAwesomeIcon.Clock, ImGuiColors.DalamudGrey,
                $"{Widgets.Seconds(gap.Downtime)} when you couldn't act (no target, dead, stunned, cutscene, limit break) is left out of the delay.");
        }
    }

    /// <summary>The clipping, and the part of it that lag explains.</summary>
    public static void Clipping(GapRecord gap)
    {
        if (gap.Clipping < 0.005) {
            ImGui.TextDisabled("-");
            return;
        }

        ImGui.TextUnformatted(Widgets.Seconds(gap.Clipping));
        if (gap.Lag >= 0.005) {
            ImGui.TextDisabled($"lag {Widgets.Seconds(gap.Lag)}");
        }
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
