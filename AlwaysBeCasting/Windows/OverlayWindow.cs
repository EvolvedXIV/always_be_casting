using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using AlwaysBeCasting.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// The live overlay: the last late GCD, drawn like a row of the report, and counters per weave category for the
/// fight in progress (between pulls, the last fight's). Shown in the duties ticked for it, and for a while after one as a
/// summary. Between
/// fights, once the duty has a report, a button opens the last one (the user: to open it quickly between pulls); while
/// the settings are open, a preview.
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

    /// <summary>There is a fight to show, in a kind of duty the overlay is on for.</summary>
    private bool HasNumbers(LiveView live) => live.HasFight && plugin.Configuration.ShowsOverlayIn(live.Kind);

    /// <summary>Showing sample numbers because the settings are open and there's no fight to show.</summary>
    private bool Previewing => plugin.SettingsOpen && !HasNumbers(plugin.Recorder.Live);

    /// <summary>
    /// The seconds left of the summary after a duty (the last fight's numbers and a button to its report), or 0.
    /// </summary>
    private double SummaryLeft(LiveView live)
    {
        if (live.Fighting || !live.HasFight || live.DutyEndedUtc is not { } ended || Settings.SummarySeconds <= 0) {
            return 0;
        }

        return Math.Max(0, Settings.SummarySeconds - (DateTime.UtcNow - ended).TotalSeconds);
    }

    /// <summary>
    /// The Report button: between fights once the duty has a report, and in the summary after it. Hidden during a pull,
    /// so a locked overlay lets clicks through then.
    /// </summary>
    private bool ShowsReportButton(LiveView live) =>
        live.ReportId is not null && !live.Fighting && (live.InDuty || SummaryLeft(live) > 0);

    public override bool DrawConditions()
    {
        if (!Settings.Enabled) {
            return false;
        }

        if (plugin.SettingsOpen) {
            return true;
        }

        var live = plugin.Recorder.Live;
        if (!HasNumbers(live)) {
            return false;
        }

        // A dummy fight outside a duty shows only while it lasts.
        return SummaryLeft(live) > 0 || live.Fighting || (live.InDuty && !Settings.OnlyInCombat);
    }

    public override void PreDraw()
    {
        // Locked, clicks go through it; but the summary's button must take a click.
        var live = plugin.Recorder.Live;
        var locked = Settings.Locked && !plugin.SettingsOpen;
        var clickable = ShowsReportButton(live);
        var flags = BaseFlags;
        if (locked) {
            flags |= ImGuiWindowFlags.NoMove | (clickable ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoInputs);
        }

        Flags = flags;
        BgAlpha = Settings.BackgroundAlpha;
    }

    public override void Draw()
    {
        var settings = Settings;
        ImGui.SetWindowFontScale(settings.Scale);

        var live = plugin.Recorder.Live;
        var previewing = Previewing;
        var gaps = previewing ? preview : live.Gaps;
        var role = previewing ? Role.Melee : live.Role;
        var margin = plugin.Configuration.Misses.MarginSeconds(role);
        var summaryLeft = previewing ? 0 : SummaryLeft(live);

        if (previewing) {
            ImGui.TextColored(ImGuiColors.DalamudViolet, "Preview: sample numbers");
        }
        else if (summaryLeft > 0 && !string.IsNullOrEmpty(live.Duty)) {
            ImGui.TextColored(ImGuiColors.DalamudViolet, live.Duty);
        }

        if (settings.ShowLastMiss) {
            DrawLastMiss(gaps, margin, settings);
        }

        DrawCounters(CategoryTotals.Of(gaps, margin, settings.IgnoreLagInCounts, settings.IgnoreLagInTimes), settings);

        if (!previewing && !live.Fighting && (live.InDuty || summaryLeft > 0)) {
            if (ShowsReportButton(live) && live.ReportId is { } reportId) {
                if (ImGui.Button("Report")) {
                    plugin.OpenReport(reportId);
                }

                ImGui.SameLine();
            }

            ImGui.TextDisabled(summaryLeft > 0 ? $"Last fight. Closes in {Math.Ceiling(summaryLeft):0}s." : "Last fight");
        }
        else if (previewing) {
            if (ImGui.Button("Report")) {
                plugin.OpenReports();
            }

            ImGui.SameLine();
            ImGui.TextDisabled("Between fights in a duty, and after it.");
        }

        if (plugin.SettingsOpen && !settings.Locked) {
            ImGui.TextDisabled("Drag to move. Lock it in the settings.");
        }

        ImGui.SetWindowFontScale(1f);
    }

    private void DrawLastMiss(IReadOnlyList<GapRecord> gaps, double margin, OverlaySettings settings)
    {
        // With lag left out of the counts, a GCD late only because of lag isn't shown here either; one the fight explains
        // (a look-away, a cleanse) lost no time, and the overlay doesn't show those (the user's choice).
        var last = gaps.LastOrDefault(g => g.RangeFlags.Count > 0
            || (g.IsMiss(margin) && !g.Forgiven(margin) && !(settings.IgnoreLagInCounts && g.LateOnlyFromLag(margin))));
        if (last is null) {
            ImGui.TextDisabled("No late GCDs yet.");
            return;
        }

        var color = !last.IsMiss(margin) || last.Forgiven(margin) ? ImGuiColors.DalamudGrey
            : last.LateOnlyFromLag(margin) ? Widgets.LagColor
            : Widgets.LateColor;
        using (ImRaii.Group()) {
            ImGui.TextUnformatted(Widgets.Clock(last.Time));
            ImGui.TextColored(color, "+" + Widgets.Seconds(last.Delay));
        }

        ImGui.SameLine();
        GapView.Actions(last, plugin.Data, 28 * Widgets.Scale * settings.Scale);
        ImGui.SameLine();
        using (ImRaii.Group()) {
            GapView.Info(last, plugin.Data, margin);

            // What the delay is made of (the overlay may take no hovering for tooltips).
            var (lag, overWeaving, slow) = GapView.Parts(last);
            var parts = new List<string>();
            if (lag >= 0.005) {
                parts.Add($"lag {Widgets.Seconds(lag)}");
            }

            if (overWeaving >= 0.005) {
                parts.Add($"over weaving {Widgets.Seconds(overWeaving)}");
            }

            if (slow >= 0.005) {
                parts.Add($"slow {Widgets.Seconds(slow)}");
            }

            if (parts.Count > 0) {
                ImGui.TextDisabled(string.Join(", ", parts));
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
        if (count > 0 || time >= 0.005) {
            ImGui.TextColored(Widgets.LateColor, Widgets.Seconds(time));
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
