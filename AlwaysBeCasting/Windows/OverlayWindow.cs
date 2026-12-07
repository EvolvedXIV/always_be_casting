using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// The live overlay: the last late GCD, drawn like a row of the report, and counters per weave category for the
/// fight in progress (between pulls, the last fight's). Shown in duties; while the settings are open, a preview.
/// </summary>
internal sealed class OverlayWindow : Window
{
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar
        | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav
        | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse;

    private readonly Plugin plugin;
    private readonly List<GapRecord> preview = PreviewGaps();

    public OverlayWindow(Plugin plugin) : base("Always Be Casting overlay###ABCOverlay", BaseFlags)
    {
        this.plugin = plugin;
        IsOpen = true;
        RespectCloseHotkey = false;
        DisableWindowSounds = true;
        ShowCloseButton = false;
        AllowPinning = false;
        AllowClickthrough = false;
        Position = new Vector2(100, 300);
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    private OverlaySettings Settings => plugin.Configuration.Overlay;

    /// <summary>Showing sample numbers because the settings are open and there's no fight to show.</summary>
    private bool Previewing => plugin.SettingsOpen && !plugin.Recorder.Live.HasFight;

    public override bool DrawConditions()
    {
        if (!Settings.Enabled) {
            return false;
        }

        if (plugin.SettingsOpen) {
            return true;
        }

        var live = plugin.Recorder.Live;
        return live.InDuty && live.HasFight && (live.Fighting || !Settings.OnlyInCombat);
    }

    public override void PreDraw()
    {
        var locked = Settings.Locked && !plugin.SettingsOpen;
        Flags = BaseFlags | (locked ? ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None);
        BgAlpha = Settings.BackgroundAlpha;
    }

    public override void Draw()
    {
        var settings = Settings;
        ImGui.SetWindowFontScale(settings.Scale);

        var live = plugin.Recorder.Live;
        var gaps = Previewing ? preview : live.Gaps;
        var role = Previewing ? Role.Melee : live.Role;
        var margin = plugin.Configuration.Misses.MarginSeconds(role);

        if (Previewing) {
            ImGui.TextColored(ImGuiColors.DalamudViolet, "Preview: sample numbers");
        }

        if (settings.ShowLastMiss) {
            DrawLastMiss(gaps, margin, settings.Scale);
        }

        DrawCounters(CategoryTotals.Of(gaps, margin), settings);

        if (plugin.SettingsOpen && !settings.Locked) {
            ImGui.TextDisabled("Drag to move. Lock it in the settings.");
        }

        ImGui.SetWindowFontScale(1f);
    }

    private void DrawLastMiss(IReadOnlyList<GapRecord> gaps, double margin, float scale)
    {
        var last = gaps.LastOrDefault(g => g.IsListed(margin));
        if (last is null) {
            ImGui.TextDisabled("No late GCDs yet.");
            return;
        }

        var color = last.IsMiss(margin) ? ImGuiColors.DalamudOrange : ImGuiColors.DalamudGrey;
        using (ImRaii.Group()) {
            ImGui.TextUnformatted(Widgets.Clock(last.Time));
            ImGui.TextColored(color, "+" + Widgets.Seconds(last.Lost));
        }

        ImGui.SameLine();
        GapView.Actions(last, plugin.Data, 28 * Widgets.Scale * scale);
        ImGui.SameLine();
        using (ImRaii.Group()) {
            GapView.Info(last, plugin.Data);
            if (last.Clipping >= 0.005) {
                ImGui.TextDisabled($"clipping {Widgets.Seconds(last.Clipping)}" + (last.Lag >= 0.005 ? $", lag {Widgets.Seconds(last.Lag)}" : ""));
            }
        }
    }

    private static void DrawCounters(CategoryTotals totals, OverlaySettings settings)
    {
        var shown = Categories.All.Where(c => settings.Counters.Contains(c)).ToList();
        if (shown.Count == 0 && !settings.ShowTotal) {
            return;
        }

        using var table = ImRaii.Table("##counters", 3, ImGuiTableFlags.SizingFixedFit);
        if (!table) {
            return;
        }

        foreach (var category in shown) {
            Row(Categories.ShortName(category), totals.Time(category), totals.Count(category));
        }

        if (settings.ShowTotal) {
            Row("Total", totals.TotalTime, totals.TotalCount);
        }
    }

    private static void Row(string name, double time, int count)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(name);
        ImGui.TableNextColumn();
        if (count > 0) {
            ImGui.TextColored(ImGuiColors.DalamudOrange, Widgets.Seconds(time));
        }
        else {
            ImGui.TextDisabled(Widgets.Seconds(time));
        }

        ImGui.TableNextColumn();
        ImGui.TextDisabled($"({count})");
    }

    /// <summary>A pure gap and a double weave, with Paladin actions, to show while positioning the overlay.</summary>
    private static List<GapRecord> PreviewGaps()
    {
        static ActionRecord A(uint id, bool gcd, double time, double? response = 0.12) =>
            new() { Kind = Game.GameData.KindAction, Id = id, Gcd = gcd, Time = time, Response = response };

        return
        [
            new GapRecord
            {
                Time = 12.4, Between = 2.9, Expected = 2.5, Delay = 0.4, LagFrom = 15,
                Actions = [A(9, true, 12.4), A(15, true, 15.3)],
            },
            new GapRecord
            {
                Time = 28.0, Between = 3.44, Expected = 2.97, Delay = 0.47, Clipping = 0.3, LagFrom = 28,
                Actions = [A(9, true, 28.0), A(20, false, 28.72), A(23, false, 29.45), A(15, true, 31.44)],
            },
        ];
    }
}
