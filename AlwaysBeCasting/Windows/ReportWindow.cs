using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Reports;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// Fight reports: the last fights and the saved ones on the left; the selected fight's summary and its late GCDs on
/// the right, in a table like XIVAnalysis's "Always Be Casting".
/// </summary>
internal sealed class ReportWindow : Window
{
    private const string LiveId = "#live";

    private readonly Plugin plugin;
    private readonly Dictionary<string, (double Margin, double Lost)> lostCache = [];
    private string? selectedId;
    private CategorySet filter = CategorySet.All;
    private bool mostLostFirst;

    public ReportWindow(Plugin plugin) : base((Plugin.IsTestingBuild ? "Always Be Casting (testing build)" : "Always Be Casting") + "###ABCReports")
    {
        this.plugin = plugin;
        Size = new Vector2(980, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(640, 360),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    /// <summary>Opens the window on the newest report.</summary>
    public void ShowLatest()
    {
        selectedId = null;
        IsOpen = true;
    }

    public override void Draw()
    {
        var live = plugin.Recorder.Live;
        var recent = plugin.Reports.Store.Recent;
        var saved = plugin.Reports.Store.Saved;

        // The selected report, or the newest.
        var report = Find(selectedId, live, recent, saved);
        if (report is null) {
            selectedId = live.Fighting ? LiveId : recent.FirstOrDefault()?.Report.Id ?? saved.FirstOrDefault()?.Report.Id;
            report = Find(selectedId, live, recent, saved);
        }

        var listWidth = 250 * Widgets.Scale;
        using (var list = ImRaii.Child("##list", new Vector2(listWidth, 0), true)) {
            if (list) {
                DrawList(live, recent, saved);
            }
        }

        ImGui.SameLine();
        using (var details = ImRaii.Child("##details", Vector2.Zero, false)) {
            if (details) {
                if (report is null) {
                    ImGui.TextWrapped("No fights yet. A report is made after every fight in a duty (dungeons, trials, raids; not PvP).");
                }
                else {
                    DrawReport(report.Value.Report, report.Value.Saved, report.Value.Live);
                }
            }
        }
    }

    private static (FightReport Report, bool Saved, bool Live)? Find(
        string? id, Game.LiveView live, IReadOnlyList<StoredReport> recent, IReadOnlyList<StoredReport> saved)
    {
        if (id is null) {
            return null;
        }

        if (id == LiveId) {
            return live.Fighting ? (LiveReport(live), false, true) : null;
        }

        var stored = recent.FirstOrDefault(r => r.Report.Id == id) ?? saved.FirstOrDefault(r => r.Report.Id == id);
        return stored is null ? null : (stored.Report, stored.Saved, false);
    }

    private static FightReport LiveReport(Game.LiveView live) => new()
    {
        Id = LiveId,
        StartedUtc = live.StartedUtc,
        Duration = (DateTime.UtcNow - live.StartedUtc).TotalSeconds,
        Duty = live.Duty,
        Job = live.Job,
        JobId = live.JobId,
        Role = live.Role,
        GcdCount = live.GcdCount,
        Gaps = [.. live.Gaps],
    };

    private void DrawList(Game.LiveView live, IReadOnlyList<StoredReport> recent, IReadOnlyList<StoredReport> saved)
    {
        if (live.Fighting) {
            Widgets.SectionHeader("Now");
            if (ImGui.Selectable($"Current fight: {live.Job} {live.Duty}##{LiveId}", selectedId == LiveId)) {
                selectedId = LiveId;
            }
        }

        Widgets.SectionHeader($"Last fights ({recent.Count}/{ReportStore.RecentLimit})");
        if (recent.Count == 0) {
            ImGui.TextDisabled("None yet.");
        }

        foreach (var entry in recent) {
            ListEntry(entry.Report);
        }

        Widgets.SectionHeader($"Saved ({saved.Count})");
        if (saved.Count == 0) {
            ImGui.TextDisabled("Save a fight to keep it.");
        }

        foreach (var entry in saved) {
            ListEntry(entry.Report);
        }
    }

    private void ListEntry(FightReport report)
    {
        // Reports don't change; only the margins can.
        var margin = Margin(report);
        if (!lostCache.TryGetValue(report.Id, out var cached) || cached.Margin != margin) {
            cached = (margin, CategoryTotals.Of(report.Gaps, margin).TotalTime);
            lostCache[report.Id] = cached;
        }

        var lost = cached.Lost;
        var when = report.StartedUtc.ToLocalTime();
        var label = $"{when:MMM d, HH:mm}  {report.Job}  {Widgets.Seconds(lost)}##{report.Id}";
        if (ImGui.Selectable(label, selectedId == report.Id)) {
            selectedId = report.Id;
        }

        Widgets.Tooltip($"{report.Duty}\n{when:f}, {Widgets.Clock(report.Duration)} long\n{Widgets.Seconds(lost)} lost");
    }

    private double Margin(FightReport report) => plugin.Configuration.Misses.MarginSeconds(report.Role);

    private void DrawReport(FightReport report, bool saved, bool live)
    {
        var margin = Margin(report);
        var totals = CategoryTotals.Of(report.Gaps, margin);

        // Title and actions.
        ImGui.TextColored(ImGuiColors.DalamudViolet, string.IsNullOrEmpty(report.Duty) ? "Fight" : report.Duty);
        ImGui.SameLine();
        ImGui.TextDisabled($"{report.Job}  ·  {report.StartedUtc.ToLocalTime():f}  ·  {Widgets.Clock(report.Duration)}{(live ? " so far" : "")}");

        if (!live) {
            if (!saved) {
                ImGui.SameLine();
                if (ImGui.SmallButton("Save")) {
                    plugin.Reports.Save(report.Id);
                }

                Widgets.Tooltip("Keep this fight for good. Saved fights don't count toward the last 20.");
            }

            ImGui.SameLine();
            var ctrl = ImGui.GetIO().KeyCtrl;
            using (ImRaii.Disabled(!ctrl)) {
                if (ImGui.SmallButton("Delete")) {
                    plugin.Reports.Delete(report.Id);
                    selectedId = null;
                }
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
                using var tooltip = ImRaii.Tooltip();
                ImGui.TextUnformatted("Hold Ctrl and click to delete this report.");
            }
        }

        // Summary.
        ImGui.Spacing();
        ImGui.TextUnformatted($"Time lost: {Widgets.Seconds(totals.TotalTime)} in {totals.TotalCount} late GCDs");
        ImGui.SameLine();
        ImGui.TextDisabled($"({report.GcdCount} GCDs; late means over {Widgets.Milliseconds(margin)} for {Categories.Name(report.Role).ToLowerInvariant()}, lag taken out)");

        var parts = Categories.All.Select(c => $"{Categories.ShortName(c)} {Widgets.Seconds(totals.Time(c))} ({totals.Count(c)})");
        ImGui.TextUnformatted(string.Join("   ", parts));

        ImGui.TextDisabled(
            $"Clipping in all gaps: {Widgets.Seconds(report.Clipping)}, of which lag {Widgets.Seconds(report.Lag)} (not counted).  " +
            $"Downtime left out: {Widgets.Seconds(report.Downtime)}.  Out of range: {report.RangeFlagCount}.");

        // Filter and order.
        ImGui.Spacing();
        foreach (var category in Categories.All) {
            var on = filter.Contains(category);
            if (ImGui.Checkbox($"{Categories.ShortName(category)}##filter", ref on)) {
                filter = on ? filter | Categories.ToSet(category) : filter & ~Categories.ToSet(category);
            }

            ImGui.SameLine();
        }

        ImGui.SetNextItemWidth(170 * Widgets.Scale);
        var order = mostLostFirst ? 1 : 0;
        if (ImGui.Combo("##order", ref order, ["In fight order", "Most time lost first"])) {
            mostLostFirst = order == 1;
        }

        var rows = report.Gaps.Where(g => g.IsListed(margin) && filter.Contains(g.Category));
        rows = mostLostFirst ? rows.OrderByDescending(g => g.Lost) : rows.OrderBy(g => g.Time);
        DrawTable(rows.ToList(), margin);
    }

    private void DrawTable(List<GapRecord> rows, double margin)
    {
        if (rows.Count == 0) {
            ImGui.Spacing();
            ImGui.TextDisabled("No late GCDs here.");
            return;
        }

        const ImGuiTableFlags Flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX;
        using var table = ImRaii.Table("##gaps", 6, Flags);
        if (!table) {
            return;
        }

        var scale = Widgets.Scale;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, 50 * scale, 0);
        ImGui.TableSetupColumn("GCD Delay", ImGuiTableColumnFlags.WidthFixed, 70 * scale, 0);
        ImGui.TableSetupColumn("Clipping", ImGuiTableColumnFlags.WidthFixed, 70 * scale, 0);
        ImGui.TableSetupColumn("Lost", ImGuiTableColumnFlags.WidthFixed, 55 * scale, 0);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthStretch, 1, 0);
        ImGui.TableSetupColumn("Info", ImGuiTableColumnFlags.WidthFixed, 170 * scale, 0);
        ImGui.TableHeadersRow();

        var iconSize = 30 * scale;
        foreach (var gap in rows) {
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Widgets.Clock(gap.Time));

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Widgets.Seconds(gap.Delay));

            ImGui.TableNextColumn();
            GapView.Clipping(gap);

            ImGui.TableNextColumn();
            if (gap.IsMiss(margin)) {
                ImGui.TextColored(ImGuiColors.DalamudOrange, Widgets.Seconds(gap.Lost));
            }
            else {
                ImGui.TextDisabled(Widgets.Seconds(gap.Lost));
                Widgets.Tooltip("Not late enough to count; listed for its out-of-range flag.");
            }

            ImGui.TableNextColumn();
            GapView.Actions(gap, plugin.Data, iconSize);

            ImGui.TableNextColumn();
            GapView.Info(gap, plugin.Data);
        }
    }
}
