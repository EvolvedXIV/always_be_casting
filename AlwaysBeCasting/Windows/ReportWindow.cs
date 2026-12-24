using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Overlay;
using AlwaysBeCasting.Reports;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// Fight reports: on the left the last duties and the saved ones, each with its fights (the user's design: two lines a
/// duty, its name, then the date, job and time lost); on the right a duty's overview, or a fight's summary and its late
/// GCDs in a table like XIVAnalysis's "Always Be Casting".
/// </summary>
internal sealed class ReportWindow : Window
{
    private const string LiveId = "#live";

    /// <summary>Selects a duty run's overview: this, then the run's key.</summary>
    private const string RunPrefix = "#run:";

    /// <summary>The filters' − and + buttons change them by this much.</summary>
    private const int FilterStepMs = 50;

    private const int MaxFilterMs = 5000;

    private const int ColumnCount = 8;

    /// <summary>How long a report asked for by id (a chat link) may take to be written before giving up on it.</summary>
    private static readonly TimeSpan WantedWait = TimeSpan.FromSeconds(10);

    private readonly Plugin plugin;
    private readonly Dictionary<string, (double Margin, CategoryTotals Totals)> totalsCache = [];

    /// <summary>A fight's id, <see cref="LiveId"/>, or <see cref="RunPrefix"/> and a run's key.</summary>
    private string? selectedId;

    /// <summary>The run whose fights the list shows.</summary>
    private string? expandedRun;
    private string? wantedId;
    private DateTime wantedUntil;
    private bool wantedMissing;
    /// <summary>The weave categories shown (over weaving among them).</summary>
    private CategorySet filter = CategorySet.All;

    /// <summary>Rows with these Info flags are hidden.</summary>
    private GapFlags hiddenFlags;

    /// <summary>Rows with nothing in their Info column are hidden (the Info flags' None unticked).</summary>
    private bool hideUnflagged;

    /// <summary>The margin filter; null follows the settings for the report's role. Until the window closes.</summary>
    private int? marginFilterMs;

    /// <summary>Only rows with this much player delay or more; 0 shows them all. Until the window closes.</summary>
    private int playerFilterMs;

    /// <summary>Only rows with this much lag or more; 0 shows them all. Until the window closes.</summary>
    private int lagFilterMs;

    /// <summary>The rows whose timeline is open (by the gap's time), in the report <see cref="openRowsReport"/>.</summary>
    private readonly HashSet<double> openRows = [];

    private string? openRowsReport;

    public ReportWindow(Plugin plugin) : base((Plugin.IsTestingBuild ? "Always Be Casting (testing build)" : "Always Be Casting") + "###ABCReports")
    {
        this.plugin = plugin;

        // Wide enough for the Actions column, which gets what the others leave, to show a triple weave.
        Size = new Vector2(1140, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        TitleBarButtons = [plugin.ReportGuide.OpenButton("Report guide")];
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

    /// <summary>The minimums are for a look at a report: closing the window puts them back.</summary>
    public override void OnClose()
    {
        marginFilterMs = null;
        playerFilterMs = 0;
        lagFilterMs = 0;
        wantedMissing = false;
        openRows.Clear();
    }

    public override void Draw()
    {
        // The fight in progress, unless it won't have a report.
        var live = plugin.Recorder.Live;
        if (!plugin.Configuration.ReportsIn(live.Kind)) {
            live = Game.LiveView.Empty;
        }

        var store = plugin.Reports.Store;
        var recent = store.Recent;
        var saved = store.Saved;
        var recentRuns = store.RecentRuns;
        var savedRuns = store.SavedRuns;
        var unkept = plugin.Reports.Unkept;

        if (wantedId is not null) {
            if (Find(wantedId, live, recent, saved, unkept) is { } wanted) {
                Select(wantedId);
                expandedRun = wanted.Report.RunKey;
                wantedId = null;
            }
            else if (DateTime.UtcNow > wantedUntil) {
                wantedId = null;
                wantedMissing = true;
            }
        }

        // The selected duty or fight, or the newest.
        var run = FindRun(selectedId, recentRuns, savedRuns);
        var report = run is null ? Find(selectedId, live, recent, saved, unkept) : null;
        if (run is null && report is null) {
            selectedId = null;
            if (live.Fighting) {
                selectedId = LiveId;
                report = Find(LiveId, live, recent, saved, unkept);
            }
            else if ((recentRuns.FirstOrDefault() ?? savedRuns.FirstOrDefault()) is { } newest) {
                OpenRun(newest);
                run = FindRun(selectedId, recentRuns, savedRuns);
                report = run is null ? Find(selectedId, live, recent, saved, unkept) : null;
            }
        }

        var listWidth = 280 * Widgets.Scale;
        using (var list = ImRaii.Child("##list", new Vector2(listWidth, 0), true)) {
            if (list) {
                DrawList(live, recentRuns, savedRuns);
            }
        }

        ImGui.SameLine();
        using (var details = ImRaii.Child("##details", Vector2.Zero, false)) {
            if (details) {
                if (wantedMissing) {
                    ImGui.TextColored(ImGuiColors.DalamudGrey, "That fight's report is no longer kept: only the last " +
                        $"{ReportStore.RecentLimit} duties and the saved ones are.");
                }

                if (run is not null) {
                    DrawRun(run);
                }
                else if (report is null) {
                    ImGui.TextWrapped("No fights yet. A report is made after every fight in a duty (dungeons, trials, " +
                        "raids; not PvP) and at training dummies, grouped by duty.");
                }
                else {
                    DrawReport(report.Value.Report, report.Value.State);
                }
            }
        }
    }

    /// <summary>What a report is: the fight in progress, one of the last duties', a saved one, or one that isn't kept.</summary>
    private enum ReportState
    {
        Live,
        Recent,
        Saved,
        Unkept,
    }

    private static (FightReport Report, ReportState State)? Find(
        string? id, Game.LiveView live, IReadOnlyList<StoredReport> recent, IReadOnlyList<StoredReport> saved, FightReport? unkept)
    {
        if (id is null) {
            return null;
        }

        if (id == LiveId) {
            return live.Fighting ? (LiveReport(live), ReportState.Live) : null;
        }

        if ((recent.FirstOrDefault(r => r.Report.Id == id) ?? saved.FirstOrDefault(r => r.Report.Id == id)) is { } stored) {
            return (stored.Report, stored.Saved ? ReportState.Saved : ReportState.Recent);
        }

        return unkept?.Id == id ? (unkept!, ReportState.Unkept) : null;
    }

    private static ReportRun? FindRun(string? id, IReadOnlyList<ReportRun> recentRuns, IReadOnlyList<ReportRun> savedRuns)
    {
        if (id is null || !id.StartsWith(RunPrefix, StringComparison.Ordinal)) {
            return null;
        }

        var key = id[RunPrefix.Length..];
        return recentRuns.FirstOrDefault(r => r.Key == key) ?? savedRuns.FirstOrDefault(r => r.Key == key);
    }

    private static FightReport LiveReport(Game.LiveView live) => new()
    {
        Id = LiveId,
        StartedUtc = live.StartedUtc,
        Duration = (DateTime.UtcNow - live.StartedUtc).TotalSeconds,
        Duty = live.Duty,
        RunId = live.RunId,
        Enemy = live.Enemy,
        Job = live.Job,
        JobId = live.JobId,
        Role = live.Role,
        Level = live.Level,
        GcdRecast = live.GcdRecast,
        GcdCount = live.GcdCount,
        Gaps = [.. live.Gaps],
        Phases = live.Phases?.ToList(),
    };

    private void DrawList(Game.LiveView live, IReadOnlyList<ReportRun> recentRuns, IReadOnlyList<ReportRun> savedRuns)
    {
        if (live.Fighting) {
            Widgets.SectionHeader("Now");
            var what = string.IsNullOrEmpty(live.Enemy) ? live.Duty : live.Enemy;
            if (ImGui.Selectable($"Current fight: {live.Job} {what}##{LiveId}", selectedId == LiveId)) {
                Select(LiveId);
            }
        }

        Widgets.SectionHeader($"Last duties ({recentRuns.Count}/{ReportStore.RecentLimit})");
        if (recentRuns.Count == 0) {
            ImGui.TextDisabled("None yet.");
        }

        foreach (var run in recentRuns) {
            RunEntry(run);
        }

        Widgets.SectionHeader($"Saved ({savedRuns.Count})");
        if (savedRuns.Count == 0) {
            ImGui.TextDisabled("Save a duty to keep it.");
        }

        foreach (var run in savedRuns) {
            RunEntry(run);
        }
    }

    /// <summary>
    /// A duty in the list, on two lines: its name, then when, the job and the time lost (the user's design). A duty
    /// with several fights opens to list them, and shows its overview.
    /// </summary>
    private void RunEntry(ReportRun run)
    {
        using var id = ImRaii.PushId(run.Key);
        var several = run.Fights.Count > 1;
        var expanded = several && expandedRun == run.Key;
        var selected = selectedId == RunPrefix + run.Key || (!several && selectedId == run.First.Id);
        var totals = Totals(run);

        var scale = Widgets.Scale;
        var lineHeight = ImGui.GetTextLineHeight();
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = lineHeight * 2 + 2 * scale;
        bool clicked;
        using (Widgets.RowHighlight()) {
            clicked = ImGui.Selectable("##run", selected, ImGuiSelectableFlags.None, new Vector2(0, height));
        }

        if (clicked) {
            if (!several) {
                Select(run.First.Id);
                expandedRun = null;
            }
            else if (selectedId == RunPrefix + run.Key) {
                expandedRun = expanded ? null : run.Key;
            }
            else {
                OpenRun(run);
            }
        }

        if (ImGui.IsItemHovered()) {
            using var tooltip = ImRaii.Tooltip();
            ImGui.TextUnformatted(run.Duty);
            ImGui.TextDisabled($"{run.StartedUtc.ToLocalTime():f}");
            ImGui.TextUnformatted($"{Fights(run.Fights.Count)}, {Widgets.Clock(run.FightTime)} in combat\n{LostText(totals)}");
        }

        // The arrow of a duty with several fights, then the two lines, cut at the list's edge.
        var drawList = ImGui.GetWindowDrawList();
        var indent = lineHeight * 0.56f + 4 * scale;
        if (several) {
            var half = lineHeight * 0.28f;
            var center = new Vector2(pos.X + half, pos.Y + lineHeight / 2);
            var arrow = ImGui.GetColorU32(ImGuiCol.TextDisabled);
            if (expanded) {
                drawList.AddTriangleFilled(center + new Vector2(-half, -half * 0.6f), center + new Vector2(half, -half * 0.6f),
                    center + new Vector2(0, half * 0.8f), arrow);
            }
            else {
                drawList.AddTriangleFilled(center + new Vector2(-half * 0.6f, -half), center + new Vector2(-half * 0.6f, half),
                    center + new Vector2(half * 0.8f, 0), arrow);
            }
        }

        var when = run.StartedUtc.ToLocalTime();
        drawList.PushClipRect(pos, pos + new Vector2(width, height), true);
        drawList.AddText(pos + new Vector2(indent, 0), ImGui.GetColorU32(ImGuiCol.Text),
            string.IsNullOrEmpty(run.Duty) ? "Duty" : run.Duty);
        drawList.AddText(pos + new Vector2(indent, lineHeight + 2 * scale), ImGui.GetColorU32(ImGuiCol.TextDisabled),
            $"{when:MMM d, HH:mm}  ·  {string.Join(", ", run.Jobs)}  ·  {Widgets.Seconds(totals.TotalTime)} lost");
        drawList.PopClipRect();

        if (!expanded) {
            return;
        }

        for (var i = 0; i < run.Fights.Count; i++) {
            FightEntry(run.Fights[i].Report, i + 1, indent);
        }
    }

    /// <summary>A fight under its duty: its number, the enemy, and the time lost on the right.</summary>
    private void FightEntry(FightReport report, int number, float indent)
    {
        using var id = ImRaii.PushId(report.Id);
        var totals = Totals(report);
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var lineHeight = ImGui.GetTextLineHeight();
        ImGui.SetCursorScreenPos(pos + new Vector2(indent, 0));
        bool clicked;
        using (Widgets.RowHighlight()) {
            clicked = ImGui.Selectable("##fight", selectedId == report.Id, ImGuiSelectableFlags.None, new Vector2(width - indent, lineHeight));
        }

        if (clicked) {
            Select(report.Id);
        }

        Widgets.Tooltip(
            $"{FightName(report)}\n{report.StartedUtc.ToLocalTime():t}, {Widgets.Clock(report.Duration)} long\n{LostText(totals)}");

        var drawList = ImGui.GetWindowDrawList();
        var lost = Widgets.Seconds(totals.TotalTime);
        var lostWidth = ImGui.CalcTextSize(lost).X;
        var right = pos.X + width - ImGui.GetStyle().FramePadding.X;
        drawList.PushClipRect(pos, new Vector2(right - lostWidth - 6 * Widgets.Scale, pos.Y + lineHeight), true);
        drawList.AddText(pos + new Vector2(indent + 4 * Widgets.Scale, 0), ImGui.GetColorU32(ImGuiCol.Text), $"{number}. {FightName(report)}");
        drawList.PopClipRect();
        drawList.AddText(new Vector2(right - lostWidth, pos.Y), ImGui.GetColorU32(ImGuiCol.TextDisabled), lost);
    }

    /// <summary>Shows a run: its overview when it has several fights, else its fight.</summary>
    private void OpenRun(ReportRun run)
    {
        if (run.Fights.Count > 1) {
            Select(RunPrefix + run.Key);
            expandedRun = run.Key;
        }
        else {
            Select(run.First.Id);
            expandedRun = null;
        }
    }

    private static string FightName(FightReport report) => string.IsNullOrEmpty(report.Enemy) ? "Fight" : report.Enemy;

    private static string Fights(int count) => count == 1 ? "1 fight" : $"{count} fights";

    /// <summary>A fight's late GCDs at the margin from the settings (reports don't change; only the margins can).</summary>
    private CategoryTotals Totals(FightReport report)
    {
        var margin = Margin(report);
        if (!totalsCache.TryGetValue(report.Id, out var cached) || cached.Margin != margin) {
            cached = (margin, CategoryTotals.Of(report.Gaps, margin));
            totalsCache[report.Id] = cached;
        }

        return cached.Totals;
    }

    /// <summary>A duty's late GCDs: its fights', each at its role's margin.</summary>
    private CategoryTotals Totals(ReportRun run) => CategoryTotals.Sum(run.Fights.Select(f => Totals(f.Report)));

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

    /// <summary>A duty's overview: its totals, then its fights, each opening its report.</summary>
    private void DrawRun(ReportRun run)
    {
        var totals = Totals(run);

        // The duty and its jobs, then the buttons; when on the next line.
        var title = new FlowLine();
        title.Text(string.IsNullOrEmpty(run.Duty) ? "Duty" : run.Duty, ImGuiColors.DalamudViolet);
        title.Text(string.Join(", ", run.Jobs));
        if (!run.Saved) {
            if (title.Button("Save duty")) {
                plugin.Reports.SaveRun(run.Key);
            }

            Widgets.Tooltip($"Keep this duty's fights for good. Saved duties don't count toward the last {ReportStore.RecentLimit}.");
        }

        if (title.Button("Delete duty", enabled: ImGui.GetIO().KeyCtrl)) {
            plugin.Reports.DeleteRun(run.Key);
            selectedId = null;
        }

        DisabledTooltip("Hold Ctrl and click to delete the reports of all this duty's fights.");
        ImGui.TextDisabled($"{run.StartedUtc.ToLocalTime():f}  ·  {Fights(run.Fights.Count)}, {Widgets.Clock(run.FightTime)} in combat");

        // The time lost, each fight at its role's margin.
        var margins = string.Join(", ", run.Fights.Select(f => f.Report.Role).Distinct()
            .Select(r => $"{RoleName(r)} {plugin.Configuration.Misses.MarginMs(r)} ms"));
        TimeLostLine(totals,
            $"{run.Fights.Sum(f => f.Report.GcdCount)} GCDs; late means over the margin configured for each fight's role " +
            $"({margins}; in the settings, Late GCDs tab).\n{TimeLostHelp}{LagOnlyHelp(totals)}{ForgivenHelp(totals)}");

        if (ImGui.CollapsingHeader("Summary", ImGuiTreeNodeFlags.None)) {
            DrawSummary(totals, run.Fights.Sum(f => f.Report.Downtime));
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Click a fight for its report.");
        const ImGuiTableFlags Flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX;
        using var table = ImRaii.Table("##fights", 8, Flags);
        if (!table) {
            return;
        }

        var scale = Widgets.Scale;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 24 * scale, 0);
        ImGui.TableSetupColumn("Fight", ImGuiTableColumnFlags.WidthStretch, 1, 0);
        ImGui.TableSetupColumn("Started", ImGuiTableColumnFlags.WidthFixed, 60 * scale, 0);
        ImGui.TableSetupColumn("Length", ImGuiTableColumnFlags.WidthFixed, 60 * scale, 0);
        ImGui.TableSetupColumn("GCDs", ImGuiTableColumnFlags.WidthFixed, 45 * scale, 0);
        ImGui.TableSetupColumn("Late", ImGuiTableColumnFlags.WidthFixed, 45 * scale, 0);
        ImGui.TableSetupColumn("Total time lost", ImGuiTableColumnFlags.WidthFixed, HeaderWidth("Total time lost", 70), 0);
        ImGui.TableSetupColumn("Player time lost", ImGuiTableColumnFlags.WidthFixed, HeaderWidth("Player time lost", 70), 0);
        HeadersRow([null, null, null, null, null, "Late GCDs, at the margin for the fight's role.", TotalTimeLostHelp, PlayerTimeLostHelp]);

        for (var i = 0; i < run.Fights.Count; i++) {
            var fight = run.Fights[i].Report;
            var fightTotals = Totals(fight);
            using var id = ImRaii.PushId(fight.Id);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            bool clicked;
            using (Widgets.RowHighlight()) {
                clicked = ImGui.Selectable($"{i + 1}", false, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap);
            }

            if (clicked) {
                Select(fight.Id);
                expandedRun = run.Key;
            }

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(run.Jobs.Skip(1).Any() ? $"{FightName(fight)}  ({fight.Job})" : FightName(fight));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{fight.StartedUtc.ToLocalTime():HH:mm}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Widgets.Clock(fight.Duration));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{fight.GcdCount}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{fightTotals.TotalCount}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Widgets.Seconds(fightTotals.TotalTime));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Widgets.Seconds(fightTotals.TotalPlayerTime));
        }
    }

    private void DrawReport(FightReport report, ReportState state)
    {
        var live = state == ReportState.Live;
        if (report.Id != openRowsReport) {
            openRows.Clear();
            openRowsReport = report.Id;
        }

        var settingsMarginMs = plugin.Configuration.Misses.MarginMs(report.Role);
        var marginMs = marginFilterMs ?? settingsMarginMs;
        var margin = marginMs / 1000.0;

        // Late only because of lag needs the player in time at every step, by the configured margin (the user's rule),
        // whatever margin the filter sets.
        var stepMargin = settingsMarginMs / 1000.0;
        var view = new GapFilter(margin, playerFilterMs, lagFilterMs, filter, hiddenFlags, plugin.ShowTimerRestarts, stepMargin,
            ShowUnflagged: !hideUnflagged);
        var totals = view.Totals(report.Gaps);

        // The duty, the fight, the job, level and GCD, then the buttons (the user's order); when on the next line.
        var title = new FlowLine();
        title.Text(string.IsNullOrEmpty(report.Duty) ? "Fight" : report.Duty, ImGuiColors.DalamudViolet);
        if (!string.IsNullOrEmpty(report.Enemy)) {
            title.Text(report.Enemy);
        }

        title.Text(report.Level > 0 ? $"{report.Job} Lv{report.Level}" : report.Job);
        if (report.GcdRecast > 0) {
            title.Text($"GCD {Widgets.Seconds(report.GcdRecast)}");
        }

#if TESTING
        // Testing builds: everything the plugin saw in this fight.
        if (live || report.HasDebugLog || report.DebugLog is not null) {
            if (title.Button("Debug log")) {
                var logTitle = $"{(string.IsNullOrEmpty(report.Duty) ? "Fight" : report.Duty)}  {FightName(report)}  {Who(report)}  " +
                    $"{report.StartedUtc.ToLocalTime():f}";
                if (live) {
                    var log = plugin.Recorder.FightLog;
                    plugin.ShowLog(logTitle, () => log?.Lines ?? []);
                }
                else if (report.DebugLog is { } unwritten) {
                    plugin.ShowLog(logTitle, () => unwritten);
                }
                else {
                    // Read from its file; null while it loads.
                    var reading = plugin.Reports.ReadLog(report.Id);
                    plugin.ShowLog(logTitle, () => !reading.IsCompleted ? null
                        : reading.IsCompletedSuccessfully ? reading.Result ?? [] : []);
                }
            }

            Widgets.Tooltip("Every event the plugin saw in this fight, at its time in the fight (testing builds).");
        }
#endif

        if (state == ReportState.Recent) {
            if (title.Button("Save duty")) {
                plugin.Reports.SaveRun(report.RunKey);
            }

            Widgets.Tooltip("Keep this fight's duty, all its fights, for good. Saved duties don't count toward the last " +
                $"{ReportStore.RecentLimit}.");
        }

        if (state == ReportState.Unkept) {
            if (title.Button("Save")) {
                plugin.Reports.SaveUnkept(report);
            }

            Widgets.Tooltip("Keep this fight for good. Otherwise your next one replaces it, as Report is off for this type of duty " +
                "(in the settings: Duties tab).");
        }

        if (state is ReportState.Recent or ReportState.Saved) {
            if (title.Button("Delete", enabled: ImGui.GetIO().KeyCtrl)) {
                plugin.Reports.Delete(report.Id);
                selectedId = null;
            }

            DisabledTooltip("Hold Ctrl and click to delete this fight's report.");
        }

        ImGui.TextDisabled($"{report.StartedUtc.ToLocalTime():f}  ·  {Widgets.Clock(report.Duration)} in combat{(live ? " so far" : "")}");

        // The time lost, and what late means: the margin is the settings', unless the filters changed it.
        var role = RoleName(report.Role);
        var lateMeans = marginMs == settingsMarginMs
            ? $"late means over the configured margin of {marginMs} ms (for {role}, in the settings: Late GCDs tab)."
            : $"late means over {marginMs} ms here, as the Filters below set it for this look. The configured margin for " +
                $"{role} is {settingsMarginMs} ms (in the settings: Late GCDs tab).";
        TimeLostLine(totals, $"{report.GcdCount} GCDs; {lateMeans}\n{TimeLostHelp}{LagOnlyHelp(totals)}{ForgivenHelp(totals)}");

        if (ImGui.CollapsingHeader("Summary", ImGuiTreeNodeFlags.None)) {
            DrawSummary(totals, report.Downtime);
        }

        var active = ActiveFilters(report, marginMs, settingsMarginMs);
        if (ImGui.CollapsingHeader((active == 0 ? "Filters" : $"Filters ({active} active)") + "###filters", ImGuiTreeNodeFlags.None)) {
            DrawFilters(report, marginMs, settingsMarginMs, active);
        }

        var listed = report.Gaps.Where(view.IsListed).ToList();
        var shown = listed.Where(view.Shows).ToList();

        // A row the filters hide closes its timeline (the user's request): it opens again only when clicked.
        if (openRows.Count > 0) {
            var times = shown.Select(g => g.Time).ToHashSet();
            openRows.RemoveWhere(t => !times.Contains(t));
        }

        ImGui.Spacing();
        if (shown.Count < listed.Count) {
            ImGui.TextDisabled($"Showing {shown.Count} of {listed.Count} rows: the filters hide the rest.");
        }

        DrawTable(report, shown, listed.Count, margin, stepMargin);
    }

    /// <summary>
    /// "Total time lost: ...; Player time lost: ...; Total lag time: ...; N late GCDs", then a (?) saying what late means.
    /// </summary>
    private static void TimeLostLine(CategoryTotals totals, string help)
    {
        ImGui.Spacing();
        var line = new FlowLine();
        line.Text($"Total time lost: {Widgets.Seconds(totals.TotalTime)};");
        line.Text($"Player time lost: {Widgets.Seconds(totals.TotalPlayerTime)};");
        line.Text($"Total lag time: {Widgets.Seconds(totals.Lag)};");
        line.Text(LateGcds(totals.TotalCount));
        line.Disabled("(?)");
        Widgets.Tooltip(help);
    }

    private const string TotalTimeLostHelp = "The late GCDs' whole delay, lag included.";

    private const string PlayerTimeLostHelp =
        "The late GCDs' delay less their lag (your actions waiting on the server's answers): the part that was yours.";

    private const string LagTimeHelp = "The late GCDs' lag: the time your actions spent waiting on the server's answers.";

    private const string TimeLostHelp =
        $"Total time lost: {TotalTimeLostHelp}\nPlayer time lost: {PlayerTimeLostHelp}\nTotal lag time: {LagTimeHelp}";

    private static string LagOnlyHelp(CategoryTotals totals) => totals.LagOnlyCount switch
    {
        0 => "",
        1 => "\n1 of the late GCDs is late only because of lag (the Wifi icon in the Info column).",
        var n => $"\n{n} of the late GCDs are late only because of lag (the Wifi icon in the Info column).",
    };

    /// <summary>The late GCDs the fight explains (green): listed, but not counted.</summary>
    private static string ForgivenHelp(CategoryTotals totals) => LookAwayHelp(totals) + CleanseHelp(totals);

    private static string CleanseHelp(CategoryTotals totals) => totals.CleanseCount switch
    {
        0 => "",
        1 => $"\n1 more GCD was late ({Widgets.Seconds(totals.CleanseTime)}) for a cleanse: it's green, and isn't counted.",
        var n => $"\n{n} more GCDs were late ({Widgets.Seconds(totals.CleanseTime)}) for a cleanse: they're green, and " +
            "aren't counted.",
    };

    private static string LookAwayHelp(CategoryTotals totals) => totals.LookAwayCount switch
    {
        0 => "",
        1 => $"\n1 more GCD was late ({Widgets.Seconds(totals.LookAwayTime)}) when an enemy's look-away went off, within a GCD " +
            "plus the margin: it's green, and isn't counted.",
        var n => $"\n{n} more GCDs were late ({Widgets.Seconds(totals.LookAwayTime)}) when an enemy's look-away went off, " +
            "within a GCD plus the margin: they're green, and aren't counted.",
    };

    private static string LateGcds(int count) => count == 1 ? "1 late GCD" : $"{count} late GCDs";

    private static string RoleName(Role role) => Categories.Name(role).ToLowerInvariant();

    /// <summary>
    /// The late GCDs per weave category: their total delay, the player's part, the lag and how many (the user's table);
    /// then the time in other situations: unable to act (not accounted for) and out of range (the player's part).
    /// </summary>
    private static void DrawSummary(CategoryTotals totals, double downtime)
    {
        // Each column as wide as its header or a time, whichever is wider.
        var pad = 14 * Widgets.Scale;
        var timeWidth = ImGui.CalcTextSize("00.00s").X;
        float Width(string header) => Math.Max(ImGui.CalcTextSize(header).X, timeWidth) + pad;
        var labelWidth = ImGui.CalcTextSize("Occurrences").X + pad;
        const ImGuiTableFlags Flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit
            | ImGuiTableFlags.NoHostExtendX;

        using (var table = ImRaii.Table("##summary", 1 + Categories.All.Length, Flags)) {
            if (table) {
                ImGui.TableSetupColumn("##what", ImGuiTableColumnFlags.WidthFixed, labelWidth, 0);
                foreach (var category in Categories.All) {
                    var name = Categories.ShortName(category);
                    ImGui.TableSetupColumn(name, ImGuiTableColumnFlags.WidthFixed, Width(name), 0);
                }

                HeadersRow([null, .. Categories.All.Select(Categories.Description)]);
                SummaryRow("Total delay", TotalTimeLostHelp, Categories.All.Select(c => Time(totals.Time(c))));
                SummaryRow("Player delay", PlayerTimeLostHelp, Categories.All.Select(c => Time(totals.PlayerTime(c))));
                SummaryRow("Lag delay", LagTimeHelp, Categories.All.Select(c => Time(totals.LagTime(c))));
                SummaryRow("Occurrences", "How many late GCDs.",
                    Categories.All.Select(c => ($"{totals.Count(c)}", totals.Count(c) == 0)));
            }
        }

        // Other situations, in their own table.
        const string UnableHelp = "Not accounted for: time you couldn't act (dead, stunned, no target, a cutscene, a limit " +
            "break, or a mechanic like Pyretic) is left out of every delay, so it isn't in the time lost, and has no lag in it.";
        var rangeHelp = "Your part (the lag left out) of the delay of the late GCDs where the game refused an action, or " +
            "cancelled a cast, for range or line of sight" + (totals.OutOfRangeCount > 0 ? $": {LateGcds(totals.OutOfRangeCount)}." : ".");
        ImGui.Spacing();
        using (var table = ImRaii.Table("##other", 3, Flags)) {
            if (table) {
                ImGui.TableSetupColumn("##what", ImGuiTableColumnFlags.WidthFixed, labelWidth, 0);
                ImGui.TableSetupColumn("Unable to act", ImGuiTableColumnFlags.WidthFixed, Width("Unable to act"), 0);
                ImGui.TableSetupColumn("Out of range", ImGuiTableColumnFlags.WidthFixed, Width("Out of range"), 0);
                HeadersRow([null, UnableHelp, rangeHelp]);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted("Time");
                ImGui.TableNextColumn();
                ImGui.TextDisabled(Widgets.Seconds(downtime));
                Widgets.Tooltip(UnableHelp);
                ImGui.TableNextColumn();
                Cell(Time(totals.OutOfRangePlayerTime));
                Widgets.Tooltip(rangeHelp);
            }
        }

        ImGui.Spacing();
    }

    private static (string Text, bool Zero) Time(double seconds) => (Widgets.Seconds(seconds), seconds < 0.005);

    private static void SummaryRow(string label, string tooltip, IEnumerable<(string Text, bool Zero)> cells)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(label);
        Widgets.Tooltip(tooltip);
        foreach (var cell in cells) {
            ImGui.TableNextColumn();
            Cell(cell);
        }
    }

    /// <summary>A number, grey when it's nothing.</summary>
    private static void Cell((string Text, bool Zero) cell)
    {
        if (cell.Zero) {
            ImGui.TextDisabled(cell.Text);
        }
        else {
            ImGui.TextUnformatted(cell.Text);
        }
    }

    /// <summary>The table's header row, with a tooltip for each column that has one.</summary>
    private static void HeadersRow(IReadOnlyList<string?> tooltips)
    {
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        for (var i = 0; i < tooltips.Count; i++) {
            if (!ImGui.TableSetColumnIndex(i)) {
                continue;
            }

            ImGui.TableHeader(ImGui.TableGetColumnName(i));
            if (tooltips[i] is { } tooltip) {
                Widgets.Tooltip(tooltip);
            }
        }
    }

    /// <summary>A column wide enough for its header (and a sort arrow), and at least <paramref name="least"/>.</summary>
    private static float HeaderWidth(string header, float least) =>
        Math.Max(least * Widgets.Scale, ImGui.CalcTextSize(header).X + ImGui.GetFontSize() + 4 * Widgets.Scale);

    /// <summary>How many filters differ from the defaults (the configured margin, no minimums, everything shown).</summary>
    private int ActiveFilters(FightReport report, int marginMs, int settingsMarginMs) =>
        (marginMs != settingsMarginMs ? 1 : 0) + (playerFilterMs > 0 ? 1 : 0) + (lagFilterMs > 0 ? 1 : 0)
        + Categories.All.Count(c => !filter.Contains(c))
        + FlagsToFilter(report).Count(k => (hiddenFlags & k.Flag) != 0)
        + (hideUnflagged ? 1 : 0);

    /// <summary>
    /// The Info flags with a filter in this report: GCD timer restarts only with the debug window's option, and cleanses
    /// only where there can be any (<see cref="FightReport.ShowsCleanses"/>).
    /// </summary>
    private IEnumerable<FlagKind> FlagsToFilter(FightReport report) => GapView.FlagKinds.Where(k => k.Flag switch
    {
        GapFlags.TimerRestart => plugin.ShowTimerRestarts,
        GapFlags.Cleanse => report.ShowsCleanses,
        _ => true,
    });

    /// <summary>
    /// The filters, the user's layout: the three minimums (total GCD delay, which is the margin; the player's part; the
    /// lag), the delay types, then the Info flags. Only the margin changes the time lost; the rest hide rows.
    /// </summary>
    private void DrawFilters(FightReport report, int marginMs, int settingsMarginMs, int active)
    {
        var scale = Widgets.Scale;
        var style = ImGui.GetStyle();
        var role = RoleName(report.Role);
        var restarts = plugin.ShowTimerRestarts;

        // The minimums, their controls lined up.
        string[] labels = ["Total GCD delay equal or above", "Player GCD delay equal or above", "Lag equal or above"];
        var controlsX = labels.Max(l => ImGui.CalcTextSize(l).X) + style.ItemSpacing.X + ImGui.CalcTextSize("(?)").X + 16 * scale;
        var margin = marginMs;
        if (Minimum(labels[0], "margin", controlsX, ref margin,
            $"The margin: a GCD whose total GCD delay is over it is late, here and in the time lost above. The settings say " +
            $"{settingsMarginMs} ms for {role}; this changes only what you see here, until the window closes. Rows flagged out " +
            $"of range{(restarts ? " or for a GCD timer restart" : "")} are listed whatever their delay.")) {
            marginFilterMs = margin;
        }

        Minimum(labels[1], "player", controlsX, ref playerFilterMs,
            "Shows only the rows whose player GCD delay (the total less the lag: your part) is at least this; 0 shows them " +
            "all. The time lost above still counts every late GCD.");
        Minimum(labels[2], "lag", controlsX, ref lagFilterMs,
            "Shows only the rows with at least this much lag; 0 shows them all. The time lost above still counts every late GCD.");

        // The delay types (weave categories).
        ImGui.Spacing();
        var types = new FlowLine();
        types.Label("GCD delay type:");
        foreach (var category in Categories.All.Where(c => c != WeaveCategory.OverWeaving)) {
            var on = filter.Contains(category);
            if (types.Checkbox(Categories.ShortName(category), "type", ref on)) {
                filter = on ? filter | Categories.ToSet(category) : filter & ~Categories.ToSet(category);
            }

            Widgets.Tooltip(Categories.Description(category) + " Untick to hide these rows.");
        }

        // The Info column's flags: over weaving (a category), then the rest.
        var flags = new FlowLine();
        flags.Label("Info flags:");
        var overWeaving = filter.Contains(WeaveCategory.OverWeaving);
        var kind = GapView.OverWeavingKind;
        if (flags.IconCheckbox(kind.Name, kind.Icon, kind.Color, ref overWeaving)) {
            var set = Categories.ToSet(WeaveCategory.OverWeaving);
            filter = overWeaving ? filter | set : filter & ~set;
        }

        Widgets.Tooltip($"{kind.Description}\nUntick to hide the rows with this flag.");
        foreach (var flag in FlagsToFilter(report)) {
            var on = (hiddenFlags & flag.Flag) == 0;
            if (flags.IconCheckbox(flag.Name, flag.Icon, flag.Color, ref on)) {
                hiddenFlags = on ? hiddenFlags & ~flag.Flag : hiddenFlags | flag.Flag;
            }

            Widgets.Tooltip($"{flag.Description}\nUntick to hide the rows with this flag.");
        }

        var unflagged = !hideUnflagged;
        if (flags.Checkbox("None", "unflagged", ref unflagged)) {
            hideUnflagged = !unflagged;
        }

        Widgets.Tooltip("Rows with nothing in the Info column.\nUntick to hide them, and see only the rows with a flag.");

        if (active > 0) {
            ImGui.Spacing();
            if (ImGui.SmallButton("Reset filters")) {
                marginFilterMs = null;
                playerFilterMs = 0;
                lagFilterMs = 0;
                filter = CategorySet.All;
                hiddenFlags = GapFlags.None;
                hideUnflagged = false;
            }

            Widgets.Tooltip($"Back to the configured margin ({settingsMarginMs} ms), no minimums, and every type and flag shown.");
        }

        ImGui.Spacing();
    }

    /// <summary>
    /// A minimum: its name and help, then − and + and the number at <paramref name="controlsX"/> (on the next line when
    /// the window is too narrow).
    /// </summary>
    private static bool Minimum(string label, string id, float controlsX, ref int value, string help)
    {
        var start = ImGui.GetCursorPosX();
        var room = ImGui.GetContentRegionAvail().X;
        var style = ImGui.GetStyle();
        var controlsWidth = 2 * ImGui.GetFrameHeight() + 52 * Widgets.Scale + ImGui.CalcTextSize("ms").X + 3 * style.ItemSpacing.X;
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        Widgets.HelpMarker(help);
        if (controlsX + controlsWidth <= room) {
            ImGui.SameLine(start + controlsX);
        }
        else {
            ImGui.SetCursorPosX(start + 16 * Widgets.Scale);
        }

        var changed = Widgets.StepField(id, ref value, 0, MaxFilterMs, FilterStepMs);
        ImGui.SameLine();
        ImGui.TextUnformatted("ms");
        return changed;
    }

    private void DrawTable(FightReport report, List<GapRecord> rows, int listedCount, double margin, double stepMargin)
    {
        if (rows.Count == 0) {
            ImGui.TextDisabled(listedCount == 0 ? "No late GCDs here." : "No rows match the filters.");
            return;
        }

        const ImGuiTableFlags Flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.Sortable;
        using var table = ImRaii.Table("##gaps", ColumnCount, Flags);
        if (!table) {
            return;
        }

        // Click a header to sort by it: the times as in the fight by default, the delays most first.
        var scale = Widgets.Scale;

        // In a fight the plugin knows, the time has its phase before it ("P2 3:15").
        var phases = report.Phases is { Count: > 0 };
        var phaseWidth = phases ? ImGui.CalcTextSize("P0").X + 6 * scale : 0;
        const ImGuiTableColumnFlags Fixed = ImGuiTableColumnFlags.WidthFixed;
        const ImGuiTableColumnFlags MostFirst = Fixed | ImGuiTableColumnFlags.PreferSortDescending;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Time", Fixed | ImGuiTableColumnFlags.DefaultSort, HeaderWidth("Time", 64) + phaseWidth, 0);
        ImGui.TableSetupColumn("Total GCD Delay", MostFirst, HeaderWidth("Total GCD Delay", 70), 0);
        ImGui.TableSetupColumn("Player GCD Delay", MostFirst, HeaderWidth("Player GCD Delay", 70), 0);
        ImGui.TableSetupColumn("Lag", MostFirst, HeaderWidth("Lag", 50), 0);
        ImGui.TableSetupColumn("Info", Fixed, HeaderWidth("Info", 95), 0);
        ImGui.TableSetupColumn("Total", MostFirst, HeaderWidth("Total", 50), 0);
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthStretch | ImGuiTableColumnFlags.NoSort, 1, 0);
        ImGui.TableSetupColumn("Buffs", Fixed, HeaderWidth("Buffs", 80), 0);
        rows = Sorted(rows, margin, stepMargin);
        HeadersRow([
            $"When the first GCD went off, in the fight{(phases ? ", with its phase" : "")}. Click a row for its timeline; " +
                "click a header to sort by it.",
            "The whole GCD delay, lag included: how much later than its recast (or cast and caster tax) the next GCD came, " +
                $"less time you couldn't act. A GCD is late when this is over the {Widgets.Milliseconds(margin)} margin; " +
                $"blue when it's late only because of lag: within the margin without it, and you acted in time (within " +
                $"{Widgets.Milliseconds(stepMargin)} of when you could, or early enough for your weaves to fit before the GCD " +
                "was ready); green when it isn't counted in the time lost: an enemy's look-away went off" +
                $"{(report.ShowsCleanses ? ", or you held the GCD for a cleanse" : "")}. Hover a value for why.",
            $"Your part: the total GCD delay less the lag. White under 5 times the {Widgets.Milliseconds(margin)} margin " +
                $"({Widgets.Milliseconds(5 * margin)}), yellow from 5 to 10 times ({Widgets.Milliseconds(10 * margin)}), red over; " +
                "grey when it isn't counted in the time lost.",
            "The part of the delay your actions spent waiting on the server's answers. Its colour is the server's lag: the " +
                "average lag of the actions up to the GCD ready, white under 50 ms, yellow from 50 to 150 ms, red over.",
            "What else happened: hover a flag for details. Click the header to put the rows with the same flags together; " +
                "the filters can hide rows by flag.",
            "The time between the two GCDs.",
            "The GCDs, and the oGCDs woven between them (small and raised). Hover one for its timing.",
            "What made the GCDs' casts or recasts shorter (Swiftcast, haste...). Click the header to put the rows with the " +
                "same buffs together.",
        ]);

        var iconSize = 30 * scale;
        var rowHeight = IconRow.Height(iconSize);
        var openColor = ImGui.GetColorU32(ImGuiCol.Header, 0.5f);
        foreach (var gap in rows) {
            // The row's id follows its gap, not its place, which the filters and the sort change.
            using var id = ImRaii.PushId(gap.Time.ToString("R", CultureInfo.InvariantCulture));
            var open = openRows.Contains(gap.Time);
            ImGui.TableNextRow();
            if (open) {
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, openColor);
            }

            ImGui.TableNextColumn();
            var cell = ImGui.GetCursorScreenPos();
            var cellSize = new Vector2(ImGui.GetContentRegionAvail().X, rowHeight);
            if (RowToggle(gap, open, rowHeight, phaseWidth) && !openRows.Remove(gap.Time)) {
                openRows.Add(gap.Time);
            }

            if (gap.Phase > 0 && ImGui.IsMouseHoveringRect(cell, cell + cellSize)
                && report.Phases?.Find(p => p.Number == gap.Phase) is { } phase) {
                Widgets.Tooltip($"Phase {phase.Number}: {phase.Name}");
            }

            ImGui.TableNextColumn();
            GapView.TotalDelay(gap, plugin.Data, margin, stepMargin);

            ImGui.TableNextColumn();
            GapView.PlayerDelay(gap, margin, stepMargin);

            ImGui.TableNextColumn();
            GapView.Lag(gap);

            ImGui.TableNextColumn();
            GapView.Flags(gap, plugin.Data, margin, timerRestart: plugin.ShowTimerRestarts, stepMargin: stepMargin);

            ImGui.TableNextColumn();
            GapView.Total(gap);

            ImGui.TableNextColumn();
            GapView.Actions(gap, plugin.Data, iconSize);

            ImGui.TableNextColumn();
            GapView.Buffs(gap, plugin.Data, iconSize);

            if (open) {
                ImGui.TableNextRow();
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, openColor);
                TimelineRow(gap, margin, stepMargin);
            }
        }
    }

    /// <summary>
    /// The rows in the order the table's sorted column says (ties in fight order). Info and Buffs put the rows with the
    /// same flags or buffs together (the buffs in any order), the rows with none last.
    /// </summary>
    private List<GapRecord> Sorted(List<GapRecord> rows, double margin, double stepMargin)
    {
        var specs = ImGui.TableGetSortSpecs();
        if (specs.IsNull || specs.SpecsCount == 0) {
            return rows;
        }

        var spec = specs.Specs;
        int column = spec.ColumnIndex;
        var descending = spec.SortDirection == ImGuiSortDirection.Descending;
        switch (column) {
            case 4:
                return RowGroups.Order(
                    rows, g => g.InfoFlags(margin, plugin.ShowTimerRestarts, stepMargin), Comparer<InfoFlag>.Default, descending);
            case 7:
                var names = StringComparer.CurrentCulture;
                return RowGroups.Order(rows, g => g.BuffIds.Select(id => plugin.Data.Status(id).Name).Order(names).ToList(), names,
                    descending);
        }

        Func<GapRecord, double> key = column switch
        {
            1 => g => g.Delay,
            2 => g => g.PlayerDelay,
            3 => g => g.Lag,
            5 => g => g.Between,
            _ => g => g.Time,
        };

        var sorted = descending ? rows.OrderByDescending(key) : rows.OrderBy(key);
        return sorted.ThenBy(g => g.Time).ToList();
    }

    /// <summary>A tooltip for the last item, even when it's disabled.</summary>
    private static void DisabledTooltip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            using var tooltip = ImRaii.Tooltip();
            ImGui.TextUnformatted(text);
        }
    }

    /// <summary>"Total time lost: 1.20s; Player time lost: 0.60s; Total lag time: 0.60s; 7 late GCDs".</summary>
    private static string LostText(CategoryTotals totals) =>
        $"Total time lost: {Widgets.Seconds(totals.TotalTime)}; Player time lost: {Widgets.Seconds(totals.TotalPlayerTime)}; " +
        $"Total lag time: {Widgets.Seconds(totals.Lag)}; {LateGcds(totals.TotalCount)}";

    /// <summary>
    /// Items side by side, going on to the next line where one wouldn't fit before the right edge: the report's header
    /// lines in a narrow window.
    /// </summary>
    private sealed class FlowLine
    {
        private readonly float right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        private bool started;
        private bool buttons;

        public void Text(string text, Vector4? color = null)
        {
            Next(ImGui.CalcTextSize(text).X, ImGui.GetStyle().ItemSpacing.X);
            if (color is { } c) {
                ImGui.TextColored(c, text);
            }
            else {
                ImGui.TextUnformatted(text);
            }
        }

        public void Disabled(string text)
        {
            Next(ImGui.CalcTextSize(text).X, ImGui.GetStyle().ItemSpacing.X);
            ImGui.TextDisabled(text);
        }

        /// <summary>Text lined up with the checkboxes after it.</summary>
        public void Label(string text)
        {
            Next(ImGui.CalcTextSize(text).X, ImGui.GetStyle().ItemSpacing.X);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(text);
        }

        /// <summary>A small button, the first a little apart from the text before it; greyed out unless enabled.</summary>
        public bool Button(string label, bool enabled = true)
        {
            var style = ImGui.GetStyle();
            Next(ImGui.CalcTextSize(label).X + style.FramePadding.X * 2, style.ItemSpacing.X * (buttons ? 1 : 3));
            buttons = true;
            using var disabled = ImRaii.Disabled(!enabled);
            return ImGui.SmallButton(label);
        }

        public bool Checkbox(string label, string id, ref bool value)
        {
            var style = ImGui.GetStyle();
            Next(ImGui.GetFrameHeight() + style.ItemInnerSpacing.X + ImGui.CalcTextSize(label).X, style.ItemSpacing.X * 2);
            return ImGui.Checkbox($"{label}##{id}", ref value);
        }

        /// <summary>A checkbox with the flag's icon before its name, as the Info column draws it; both toggle it too.</summary>
        public bool IconCheckbox(string label, FontAwesomeIcon icon, Vector4 color, ref bool value)
        {
            var style = ImGui.GetStyle();
            var inner = style.ItemInnerSpacing.X;
            float iconWidth;
            using (Service.PluginInterface.UiBuilder.IconFontHandle.Push()) {
                iconWidth = ImGui.CalcTextSize(icon.ToIconString()).X;
            }

            Next(ImGui.GetFrameHeight() + inner + iconWidth + inner + ImGui.CalcTextSize(label).X, style.ItemSpacing.X * 2);
            bool changed;
            using (ImRaii.Group()) {
                changed = ImGui.Checkbox($"##{label}", ref value);
                ImGui.SameLine(0, inner);
                Widgets.Icon(icon, color);
                var clicked = ImGui.IsItemClicked();
                ImGui.SameLine(0, inner);
                ImGui.TextUnformatted(label);
                clicked |= ImGui.IsItemClicked();
                if (clicked) {
                    value = !value;
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>Before an item this wide: on the same line, <paramref name="spacing"/> after the last, if it fits.</summary>
        private void Next(float width, float spacing)
        {
            if (started && ImGui.GetItemRectMax().X + spacing + width <= right) {
                ImGui.SameLine(0, spacing);
            }

            started = true;
        }
    }

    /// <summary>
    /// The row's time with an arrow, and its phase before it; the whole row is a button (a selectable across the columns,
    /// under what the cells draw) that opens or closes its timeline.
    /// </summary>
    /// <param name="phaseWidth">The room the phase takes; 0 in a fight without phases.</param>
    private static bool RowToggle(GapRecord gap, bool open, float height, float phaseWidth)
    {
        var pos = ImGui.GetCursorScreenPos();
        bool clicked;
        using (Widgets.RowHighlight()) {
            clicked = ImGui.Selectable("##row", false,
                ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowItemOverlap, new Vector2(0, height));
        }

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

        var text = new Vector2(pos.X + half * 2 + 4 * Widgets.Scale, pos.Y);
        if (gap.Phase > 0) {
            drawList.AddText(text, ImGui.GetColorU32(ImGuiCol.TextDisabled), $"P{gap.Phase}");
        }

        drawList.AddText(text + new Vector2(phaseWidth, 0), ImGui.GetColorU32(ImGuiCol.Text), Widgets.Clock(gap.Time));
        return clicked;
    }

    /// <summary>
    /// A row under the gap's row with its timeline, across the whole table: drawn from the first cell to the last cell's
    /// right edge (ImGui tables have no cells spanning columns).
    /// </summary>
    private void TimelineRow(GapRecord gap, double margin, double stepMargin)
    {
        ImGui.TableSetColumnIndex(ColumnCount - 1);
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        ImGui.TableSetColumnIndex(0);
        var origin = ImGui.GetCursorScreenPos();
        var width = Math.Max(200 * Widgets.Scale, right - origin.X);
        var height = TimelineView.Draw(gap, plugin.Data, margin, origin, width, stepMargin);
        ImGui.Dummy(new Vector2(1, height));
    }
}
