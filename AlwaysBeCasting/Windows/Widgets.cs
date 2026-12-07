using System;
using System.Globalization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;

namespace AlwaysBeCasting.Windows;

/// <summary>Small ImGui helpers and number formats shared by the windows.</summary>
internal static class Widgets
{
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

    /// <summary>A FontAwesome icon as text.</summary>
    public static void Icon(FontAwesomeIcon icon, System.Numerics.Vector4? color = null)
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

    public static string Milliseconds(double seconds) =>
        (seconds * 1000).ToString("0", CultureInfo.InvariantCulture) + " ms";
}
