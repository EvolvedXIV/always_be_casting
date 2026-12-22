using System;
using System.Globalization;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;

namespace AlwaysBeCasting.Windows;

/// <summary>Small ImGui helpers and number formats shared by the windows.</summary>
internal static class Widgets
{
    /// <summary>A late GCD.</summary>
    public static readonly Vector4 LateColor = ImGuiColors.DalamudOrange;

    /// <summary>A GCD late only because of lag.</summary>
    public static readonly Vector4 LagColor = ImGuiColors.ParsedBlue;

    /// <summary>Over weaving.</summary>
    public static readonly Vector4 OverWeavingColor = ImGuiColors.DalamudYellow;

    /// <summary>Idle before downtime, or slow after it.</summary>
    public static readonly Vector4 IdleColor = ImGuiColors.DalamudViolet;

    /// <summary>A late GCD the fight explains, so no time was lost (<see cref="GapRecord.Forgiven"/>).</summary>
    public static readonly Vector4 ForgivenColor = ImGuiColors.ParsedGreen;

    /// <summary>The report's colour for a number this bad: none (white) when normal, yellow, red.</summary>
    public static Vector4? SeverityColor(Severity severity) => severity switch
    {
        Severity.Warning => ImGuiColors.DalamudYellow,
        Severity.Bad => ImGuiColors.DalamudRed,
        _ => null,
    };

    /// <summary>
    /// A fainter highlight under the mouse, for rows with grey or coloured text: Dalamud's own is the grey of disabled
    /// text, which vanishes on it.
    /// </summary>
    public static IDisposable RowHighlight() =>
        ImRaii.PushColor(ImGuiCol.HeaderHovered, ImGui.GetColorU32(ImGuiCol.HeaderHovered, 0.4f));

    /// <summary>Text in a colour, or the usual one.</summary>
    public static void Text(string text, Vector4? color)
    {
        if (color is { } c) {
            ImGui.TextColored(c, text);
        }
        else {
            ImGui.TextUnformatted(text);
        }
    }

    public static float Scale => ImGui.GetIO().FontGlobalScale;

    public static float ItemWidth => 220 * Scale;

    public static void SectionHeader(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(ImGuiColors.DalamudViolet, title);
        ImGui.Separator();
    }

    public static void HelpMarker(string text)
    {
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        Tooltip(text);
    }

    /// <summary>A wrapped tooltip for the last item.</summary>
    public static void Tooltip(string text)
    {
        if (!ImGui.IsItemHovered()) {
            return;
        }

        using var tooltip = ImRaii.Tooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 30f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    public static bool SliderInt(string label, ref int value, int min, int max, string format = "%d")
    {
        ImGui.SetNextItemWidth(ItemWidth);
        return ImGui.SliderInt(label, ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp);
    }

    public static bool Slider(string label, ref float value, float min, float max, string format)
    {
        ImGui.SetNextItemWidth(ItemWidth);
        return ImGui.SliderFloat(label, ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp);
    }

    /// <summary>
    /// A whole number to type, with a minus button on its left and a plus button on its right that change it by
    /// <paramref name="step"/>.
    /// </summary>
    public static bool StepField(string id, ref int value, int min, int max, int step)
    {
        using var scope = ImRaii.PushId(id);
        var spacing = ImGui.GetStyle().ItemInnerSpacing.X;
        var changed = false;

        if (ImGuiComponents.IconButton(FontAwesomeIcon.Minus)) {
            value = Math.Clamp(value - step, min, max);
            changed = true;
        }

        ImGui.SameLine(0, spacing);
        ImGui.SetNextItemWidth(52 * Scale);
        var typed = value;
        if (ImGui.InputInt("##value", ref typed, 0, 0)) {
            value = Math.Clamp(typed, min, max);
            changed = true;
        }

        ImGui.SameLine(0, spacing);
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Plus)) {
            value = Math.Clamp(value + step, min, max);
            changed = true;
        }

        return changed;
    }

    /// <summary>A FontAwesome icon as text.</summary>
    public static void Icon(FontAwesomeIcon icon, Vector4? color = null)
    {
        using var font = Service.PluginInterface.UiBuilder.IconFontHandle.Push();
        if (color is { } c) {
            ImGui.TextColored(c, icon.ToIconString());
        }
        else {
            ImGui.TextUnformatted(icon.ToIconString());
        }
    }

    /// <summary>Seconds as "0.47s".</summary>
    public static string Seconds(double seconds) => seconds.ToString("0.00", CultureInfo.InvariantCulture) + "s";

    /// <summary>A time in the fight as "1:05" (negative before the pull: "-0:02").</summary>
    public static string Clock(double seconds)
    {
        var sign = seconds < 0 ? "-" : "";
        var whole = (int)Math.Floor(Math.Abs(seconds));
        return $"{sign}{whole / 60}:{whole % 60:00}";
    }

    /// <summary>A time in the fight to the millisecond, as "0:32.185" (negative before the pull: "-0:02.345").</summary>
    public static string ClockMs(double seconds)
    {
        var sign = seconds < 0 ? "-" : "";
        var ms = (long)Math.Round(Math.Abs(seconds) * 1000);
        return $"{sign}{ms / 60000}:{ms / 1000 % 60:00}.{ms % 1000:000}";
    }

    public static string Milliseconds(double seconds) =>
        (seconds * 1000).ToString("0", CultureInfo.InvariantCulture) + " ms";
}
