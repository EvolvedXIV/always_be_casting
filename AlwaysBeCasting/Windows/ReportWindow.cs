using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Reports;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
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

    /// <summary>The filters' − and + buttons change them by this much.</summary>
    private const int FilterStepMs = 50;

    private const int MaxFilterMs = 5000;

    private const int ColumnCount = 7;

    /// <summary>How long a report asked for by id (a chat link) may take to be written before giving up on it.</summary>
    private static readonly TimeSpan WantedWait = TimeSpan.FromSeconds(10);

    private readonly Plugin plugin;
    private readonly Dictionary<string, (double Margin, double Lost)> lostCache = [];
    private string? selectedId;
    private string? wantedId;
    private DateTime wantedUntil;
    private bool wantedMissing;
    private CategorySet filter = CategorySet.All;

    /// <summary>The margin filter; null follows the settings for the report's role. Until the window closes.</summary>
    private int? marginFilterMs;

    /// <summary>Only gaps with this much lag or more; 0 shows them all. Until the window closes.</summary>
    private int lagFilterMs;

    /// <summary>GCDs late only because of lag don't count as late: not listed, not in the summary.</summary>
    private bool hideLagOnly;

    private bool mostDelayFirst;

    /// <summary>The rows whose timeline is open (by the gap's time), in the report <see cref="openRowsReport"/>.</summary>
    private readonly HashSet<double> openRows = [];

    private string? openRowsReport;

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
        wantedId = null;
        wantedMissing = false;
        IsOpen = true;
        BringToFront();
    }

    /// <summary>Opens the window on a report, which may still be on its way to the disk.</summary>
    public void Show(string reportId)
    {
        wantedId = reportId;
        wantedUntil = DateTime.UtcNow + WantedWait;
        wantedMissing = false;
        IsOpen = true;
        BringToFront();
    }

    /// <summary>The filters are for a look at a report: closing the window puts them back.</summary>
    public override void OnClose()
    {
        marginFilterMs = null;
        lagFilterMs = 0;
        wantedMissing = false;
        openRows.Clear();
    }

    public override void Draw()
    {
        var live = plugin.Recorder.Live;
        var recent = plugin.Reports.Store.Recent;
        var saved = plugin.Reports.Store.Saved;

        if (wantedId is not null) {
            if (Find(wantedId, live, recent, saved) is not null) {
                selectedId = wantedId;
                wantedId = null;
            }
            else if (DateTime.UtcNow > wantedUntil) {
                wantedId = null;
                wantedMissing = true;
            }
        }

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
                if (wantedMissing) {
                    ImGui.TextColored(ImGuiColors.DalamudGrey, "That fight's report is no longer kept: only the last " +
                        $"{ReportStore.RecentLimit} fights and the saved ones are.");
                }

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
        Level = live.Level,
        GcdRecast = live.GcdRecast,
        GcdCount = live.GcdCount,
        Gaps = [.. live.Gaps],
    };

    private void DrawList(Game.LiveView live, IReadOnlyList<StoredReport> recent, IReadOnlyList<StoredReport> saved)
    {
        if (live.Fighting) {
            Widgets.SectionHeader("Now");
            if (ImGui.Selectable($"Current fight: {live.Job} {live.Duty}##{LiveId}", selectedId == LiveId)) {
                Select(LiveId);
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
            Select(report.Id);
        }

        Widgets.Tooltip($"{report.Duty}\n{when:f}, {Widgets.Clock(report.Duration)} long\n{Widgets.Seconds(lost)} lost");
    }

    private void Select(string id)
    {
        selectedId = id;
        wantedId = null;
        wantedMissing = false;
    }

    /// <summary>"AST Lv100  GCD 2.41s": the job, and the level and GCD recast when the report has them.</summary>
    private static string Who(FightReport report)
    {
        var level = report.Level > 0 ? $" Lv{report.Level}" : "";
        var gcd = report.GcdRecast > 0 ? $"  GCD {Widgets.Seconds(report.GcdRecast)}" : "";
        return report.Job + level + gcd;
    }

    /// <summary>The margin from the settings, which the list and the chat summary use.</summary>
    private double Margin(FightReport report) => plugin.Configuration.Misses.MarginSeconds(report.Role);

    private void DrawReport(FightReport report, bool saved, bool live)
    {
        if (report.Id != openRowsReport) {
            openRows.Clear();
            openRowsReport = report.Id;
        }

        var settingsMarginMs = plugin.Configuration.Misses.MarginMs(report.Role);
        var marginMs = marginFilterMs ?? settingsMarginMs;
        var margin = marginMs / 1000.0;
        var view = new GapFilter(margin, lagFilterMs, filter, hideLagOnly);
        var totals = view.Totals(report.Gaps);
        var lagOnlyCount = report.Gaps.Count(g => g.LateOnlyFromLag(margin));

        // Title and actions.
        ImGui.TextColored(ImGuiColors.DalamudViolet, string.IsNullOrEmpty(report.Duty) ? "Fight" : report.Duty);
        ImGui.SameLine();
        ImGui.TextUnformatted(Who(report));
        ImGui.SameLine();
        ImGui.TextDisabled($"·  {report.StartedUtc.ToLocalTime():f}  ·  {Widgets.Clock(report.Duration)}{(live ? " so far" : "")}");

#if TESTING
        // Testing builds: everything the plugin saw in this fight.
        if (live || report.DebugLog is { Count: > 0 }) {
            ImGui.SameLine();
            if (ImGui.SmallButton("Debug log")) {
                var logTitle = $"{(string.IsNullOrEmpty(report.Duty) ? "Fight" : report.Duty)}  {Who(report)}  {report.StartedUtc.ToLocalTime():f}";
                if (live) {
                    var log = plugin.Recorder.FightLog;
                    plugin.ShowLog(logTitle, () => log?.Lines);
                }
                else {
                    var lines = report.DebugLog;
                    plugin.ShowLog(logTitle, () => lines);
                }
            }

            Widgets.Tooltip("Every event the plugin saw in this fight, at its time in the fight (testing builds).");
        }
#endif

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
        var lagOnly = lagOnlyCount == 0 ? ""
            : hideLagOnly ? $"; {lagOnlyCount} late only because of lag left out"
            : $"; {lagOnlyCount} late only because of lag";
        ImGui.TextDisabled($"({report.GcdCount} GCDs; late means over {marginMs} ms{lagOnly})");

        var parts = Categories.All.Select(c => $"{Categories.ShortName(c)} {Widgets.Seconds(totals.Time(c))} ({totals.Count(c)})");
        ImGui.TextUnformatted(string.Join("   ", parts));

        ImGui.TextDisabled(
            $"Lag in the late GCDs: {Widgets.Seconds(totals.Lag)}.  Couldn't act (not measured): {Widgets.Seconds(report.Downtime)}.  " +
            $"Out of range: {report.RangeFlagCount}.");

        // Filters and order.
        ImGui.Spacing();
        DrawFilters(report, marginMs, settingsMarginMs);

        var listed = report.Gaps.Where(view.IsListed).ToList();
        var rows = listed.Where(view.Shows);
        rows = mostDelayFirst ? rows.OrderByDescending(g => g.Delay) : rows.OrderBy(g => g.Time);
        var shown = rows.ToList();
        if (shown.Count < listed.Count) {
            ImGui.TextDisabled($"Showing {shown.Count} of {listed.Count} listed gaps.");
        }

        DrawTable(shown, margin);
    }

    private void DrawFilters(FightReport report, int marginMs, int settingsMarginMs)
    {
        var gap = 20 * Widgets.Scale;

        // The margin, and whether GCDs late only because of lag count.
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Late over");
        ImGui.SameLine();
        var margin = marginMs;
        if (Widgets.StepField("margin", ref margin, 0, MaxFilterMs, FilterStepMs)) {
            marginFilterMs = margin;
        }

        ImGui.SameLine();
        ImGui.TextUnformatted("ms");
        Widgets.HelpMarker(
            $"Which GCDs count as late in this report. The settings say {settingsMarginMs} ms for " +
            $"{Categories.Name(report.Role).ToLowerInvariant()}; this changes only what you see here, until the window closes.");

        ImGui.SameLine(0, gap);
        ImGui.Checkbox("Hide GCDs late only because of lag", ref hideLagOnly);
        Widgets.HelpMarker(
            "A GCD is late only because of lag when its delay without the lag is within the margin on the left. " +
            "Hidden, they don't count as late: they leave the table and the time lost above.");

        // Lag and order.
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Show gaps with");
        ImGui.SameLine();
        Widgets.StepField("lag", ref lagFilterMs, 0, MaxFilterMs, FilterStepMs);
        ImGui.SameLine();
        ImGui.TextUnformatted("ms+ lag");

        ImGui.SameLine(0, gap);
        ImGui.SetNextItemWidth(170 * Widgets.Scale);
        var order = mostDelayFirst ? 1 : 0;
        if (ImGui.Combo("##order", ref order, ["In fight order", "Most delay first"])) {
            mostDelayFirst = order == 1;
        }

        if (marginMs != settingsMarginMs || lagFilterMs != 0) {
            ImGui.SameLine(0, gap);
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Undo)) {
                marginFilterMs = null;
                lagFilterMs = 0;
            }

            Widgets.Tooltip($"Back to the margin from the settings ({settingsMarginMs} ms) and gaps with any lag.");
        }

        // Weave categories.
        var first = true;
        foreach (var category in Categories.All) {
            if (!first) {
                ImGui.SameLine();
            }

            first = false;
            var on = filter.Contains(category);
            if (ImGui.Checkbox($"{Categories.ShortName(category)}##filter", ref on)) {
                filter = on ? filter | Categories.ToSet(category) : filter & ~Categories.ToSet(category);
            }

            Widgets.Tooltip(Categories.Description(category));
        }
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
        using var table = ImRaii.Table("##gaps", ColumnCount, Flags);
        if (!table) {
            return;
        }

        var scale = Widgets.Scale;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, 64 * scale, 0);
        ImGui.TableSetupColumn("GCD Delay", ImGuiTableColumnFlags.WidthFixed, 70 * scale, 0);
        ImGui.TableSetupColumn("Lag", ImGuiTableColumnFlags.WidthFixed, 50 * scale, 0);
        ImGui.TableSetupColumn("Info", ImGuiTableColumnFlags.WidthFixed, 95 * scale, 0);
        ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, 50 * scale, 0);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthStretch, 1, 0);
        ImGui.TableSetupColumn("Buffs", ImGuiTableColumnFlags.WidthFixed, 80 * scale, 0);
        ImGui.TableHeadersRow();

        var iconSize = 30 * scale;
        var rowHeight = GapView.ActionsHeight(iconSize);
        var openColor = ImGui.GetColorU32(ImGuiCol.Header, 0.5f);
        for (var i = 0; i < rows.Count; i++) {
            var gap = rows[i];
            using var id = ImRaii.PushId(i);
            var open = openRows.Contains(gap.Time);
            ImGui.TableNextRow();
            if (open) {
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, openColor);
            }

            ImGui.TableNextColumn();
            if (RowToggle(gap, open, rowHeight) && !openRows.Remove(gap.Time)) {
                openRows.Add(gap.Time);
            }

            ImGui.TableNextColumn();
            GapView.Delay(gap, margin);

            ImGui.TableNextColumn();
            GapView.Lag(gap);

            ImGui.TableNextColumn();
            GapView.Flags(gap, plugin.Data, margin);

            ImGui.TableNextColumn();
            GapView.Total(gap);

            ImGui.TableNextColumn();
            GapView.Actions(gap, plugin.Data, iconSize);

            ImGui.TableNextColumn();
            GapView.Buffs(gap, plugin.Data, iconSize);

            if (open) {
                ImGui.TableNextRow();
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, openColor);
                TimelineRow(gap, margin);
            }
        }
    }

    /// <summary>
    /// The row's time with an arrow; the whole row is a button (a selectable across the columns, under what the cells
    /// draw) that opens or closes its timeline.
    /// </summary>
    private static bool RowToggle(GapRecord gap, bool open, float height)
    {
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Selectable("##row", false,
            ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, height));

        var drawList = ImGui.GetWindowDrawList();
        var lineHeight = ImGui.GetTextLineHeight();
        var half = lineHeight * 0.28f;
        var center = new Vector2(pos.X + half, pos.Y + lineHeight / 2);
        var arrow = ImGui.GetColorU32(ImGuiCol.TextDisabled);
        if (open) {
            drawList.AddTriangleFilled(center + new Vector2(-half, -half * 0.6f), center + new Vector2(half, -half * 0.6f),
                center + new Vector2(0, half * 0.8f), arrow);
        }
        else {
            drawList.AddTriangleFilled(center + new Vector2(-half * 0.6f, -half), center + new Vector2(-half * 0.6f, half),
                center + new Vector2(half * 0.8f, 0), arrow);
        }

        drawList.AddText(new Vector2(pos.X + half * 2 + 4 * Widgets.Scale, pos.Y), ImGui.GetColorU32(ImGuiCol.Text), Widgets.Clock(gap.Time));
        return clicked;
    }

    /// <summary>
    /// A row under the gap's row with its timeline, across the whole table: drawn from the first cell to the last cell's
    /// right edge (ImGui tables have no cells spanning columns).
    /// </summary>
    private void TimelineRow(GapRecord gap, double margin)
    {
        ImGui.TableSetColumnIndex(ColumnCount - 1);
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        ImGui.TableSetColumnIndex(0);
        var origin = ImGui.GetCursorScreenPos();
        var width = Math.Max(200 * Widgets.Scale, right - origin.X);
        var height = TimelineView.Draw(gap, plugin.Data, margin, origin, width);
        ImGui.Dummy(new Vector2(1, height));
    }
}
