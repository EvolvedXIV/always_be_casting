#if TESTING
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// Testing builds only: a report's debug log, every event the plugin saw during that fight at its time in the fight
/// (the pre-pull ones too, and the gaps as they were closed). Filter it, copy it for a bug report.
/// </summary>
internal sealed class ReportLogWindow : Window
{
    private string title = "";
    private Func<IReadOnlyList<string>?> source = static () => null;
    private string filter = "";

    /// <summary>The filtered lines as one text, rebuilt when the filter or the log changes.</summary>
    private string shown = "";
    private int shownCount;
    private int sourceCount = -1;
    private string shownFilter = "";

    public ReportLogWindow() : base("Always Be Casting: fight log###ABCReportLog")
    {
        Size = new Vector2(900, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <summary>
    /// Shows a report's log; <paramref name="lines"/> is read again each frame (a fight still going grows), and gives
    /// null while the log is read from its file.
    /// </summary>
    public void Show(string reportTitle, Func<IReadOnlyList<string>?> lines)
    {
        title = reportTitle;
        source = lines;
        sourceCount = -1;
        IsOpen = true;
    }

    public override void Draw()
    {
        if (source() is not { } lines) {
            ImGui.TextColored(ImGuiColors.DalamudViolet, title);
            ImGui.TextDisabled("Loading the log...");
            return;
        }

        if (lines.Count != sourceCount || filter != shownFilter) {
            var matching = filter.Length == 0 ? lines
                : lines.Where(l => l.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
            shown = string.Join("\n", matching);
            shownCount = matching.Count;
            sourceCount = lines.Count;
            shownFilter = filter;
        }

        ImGui.TextColored(ImGuiColors.DalamudViolet, title);
        ImGui.SetNextItemWidth(260 * Widgets.Scale);
        ImGui.InputTextWithHint("##filter", "Filter: an action, ANSWER, GAP...", ref filter, 100);
        ImGui.SameLine();
        if (ImGui.Button("Copy to clipboard")) {
            ImGui.SetClipboardText($"{title}\n{shown}");
        }

        ImGui.SameLine();
        ImGui.TextDisabled(filter.Length == 0 ? $"{lines.Count} lines" : $"{shownCount} of {lines.Count} lines");
        ImGui.TextDisabled("Times are in the fight (negative: before the pull). Server messages say how long after the action's use they came.");

        using var child = ImRaii.Child("##lines", Vector2.Zero, true, ImGuiWindowFlags.HorizontalScrollbar);
        if (child) {
            // One text: ImGui skips the lines out of view.
            ImGui.TextUnformatted(shown.Length == 0 ? "Nothing logged." : shown);
        }
    }
}
#endif
