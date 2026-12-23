using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using AlwaysBeCasting.Game;
using AlwaysBeCasting.Overlay;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// The live overlay: the last GCD that was late by the player's doing, and the time lost in the fight in progress (between
/// pulls, the last one's). <see cref="OverlayPainter"/> draws it. Shown in the duties ticked for it, and for a while after
/// one as a summary. Between fights, once the duty has a report, a button opens the last one (the user: to open it quickly
/// between pulls); while the settings are open, a preview.
/// </summary>
internal sealed class OverlayWindow : Window, IDisposable
{
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar
        | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav
        | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse;

    private readonly Plugin plugin;
    private readonly OverlayPainter painter = new();
    private readonly LateGcdWatch late = new();

    /// <summary>The Detailed overlay's preview: the numbers of the user's drawing.</summary>
    private readonly List<GapRecord> preview = [Sample(12, 0.4, 0), Sample(28, 0.58, 0.11, 20, 23)];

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

    private bool DrawsBackground => Settings.Look == OverlayLook.PartyList || Settings.Mode == OverlayMode.Simplified;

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

        // Only the Detailed overlay's plain look is a window like any other: the others' backgrounds are drawn with them.
        painter.Begin(Settings.Look, Settings.Scale);
        Flags = DrawsBackground ? flags | ImGuiWindowFlags.NoBackground : flags;
        BgAlpha = Settings.BackgroundAlpha;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, painter.Padding);
    }

    // Not sooner: as the window comes up, Dalamud pushes a style of its own after PreDraw.
    public override void PostDraw() => ImGui.PopStyleVar();

    public void Dispose() => painter.Dispose();

    public override void Draw()
    {
        var settings = Settings;
        if (DrawsBackground) {
            painter.Background(settings.Mode, ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize(),
                settings.Look == OverlayLook.PartyList ? settings.BandAlpha : settings.BackgroundAlpha);
        }

        var live = plugin.Recorder.Live;
        var previewing = Previewing;
        var now = ImGui.GetTime();
        var gaps = !previewing ? live.Gaps : settings.Mode == OverlayMode.Simplified ? MovingPreview(now) : preview;
        var margin = plugin.Configuration.Misses.MarginSeconds(previewing ? Role.Melee : live.Role);
        var summaryLeft = previewing ? 0 : SummaryLeft(live);
        late.Update(previewing ? default : live.StartedUtc, gaps, margin, now);

        var totals = CategoryTotals.Of(gaps, margin, playerOnly: true);
        if (settings.Mode == OverlayMode.Simplified) {
            // Its total stands over the band, so what it is about comes after it.
            painter.Simplified(late.Gap, late.Age(now), margin, plugin.Data, totals.TotalTime, totals.TotalCount);
            About(live, previewing, summaryLeft);
        }
        else {
            About(live, previewing, summaryLeft);
            painter.Detailed(settings.ShowLastMiss, late.Gap, margin, plugin.Data, Counters(totals, settings));
        }

        if (!previewing && !live.Fighting && (live.InDuty || summaryLeft > 0)) {
            var reportId = ShowsReportButton(live) ? live.ReportId : null;
            Footer(reportId is null ? null : () => plugin.OpenReport(reportId),
                summaryLeft > 0 ? $"Last fight. Closes in {Math.Ceiling(summaryLeft):0}s." : "Last fight");
        }
        else if (previewing) {
            Footer(plugin.OpenReports, "Between fights in a duty, and after it.");
        }

        if (plugin.SettingsOpen && !settings.Locked) {
            painter.TextLine("Drag to move. Lock it in the settings.");
        }
    }

    /// <summary>That the numbers are samples, or the duty that has ended.</summary>
    private void About(LiveView live, bool previewing, double summaryLeft)
    {
        if (previewing) {
            painter.TextLine("Preview: sample numbers", ImGuiColors.DalamudViolet);
        }
        else if (summaryLeft > 0 && !string.IsNullOrEmpty(live.Duty)) {
            painter.TextLine(live.Duty, ImGuiColors.DalamudViolet);
        }
    }

    /// <summary>The Report button, if any, and a line of text beside it.</summary>
    private void Footer(Action? openReport, string text)
    {
        if (openReport is null) {
            painter.TextLine(text);
            return;
        }

        ImGui.SetWindowFontScale(Settings.Scale);
        if (ImGui.Button("Report")) {
            openReport();
        }

        ImGui.SetWindowFontScale(1);
        painter.TextBeside(text);
    }

    /// <summary>The counters ticked in the settings, then the total.</summary>
    private static List<(string Name, double Time, int Count)> Counters(CategoryTotals totals, OverlaySettings settings)
    {
        var counters = Categories.All.Where(c => settings.Counters.Contains(c))
            .Select(c => (Categories.ShortName(c), totals.Time(c), totals.Count(c))).ToList();
        if (settings.ShowTotal) {
            counters.Add(("Total", totals.TotalTime, totals.TotalCount));
        }

        return counters;
    }

    /// <summary>
    /// The Simplified overlay's preview moves, as its number does in a fight: the samples one after the other, each later in
    /// the fight than the last, their total adding up; then again from the first.
    /// </summary>
    private static List<GapRecord> MovingPreview(double now)
    {
        const double every = 3;
        (double Delay, double Lag, uint[] Weaves)[] samples = [(0.12, 0, [20]), (0.58, 0.11, [20, 23]), (0.83, 0, []), (0.37, 0.06, [23])];
        var step = (int)(now / every);
        var shown = step % samples.Length;
        return Enumerable.Range(step - shown, shown + 1)
            .Select(i => Sample(i * 2 * every, samples[i % samples.Length].Delay, samples[i % samples.Length].Lag, samples[i % samples.Length].Weaves))
            .ToList();
    }

    /// <summary>A sample late GCD, with Paladin actions.</summary>
    /// <param name="delay">The whole delay, its lag included.</param>
    private static GapRecord Sample(double time, double delay, double lag, params uint[] weaves)
    {
        static ActionRecord Action(uint id, double time, bool gcd = false) =>
            new() { Kind = GameData.KindAction, Id = id, Gcd = gcd, Time = time, Response = 0.12 };

        const double recast = 2.5;
        return new GapRecord
        {
            Time = time, Between = recast + delay, Expected = recast, Delay = delay, Clipping = lag, LagFrom = time,
            Actions =
            [
                Action(9, time, gcd: true),
                .. weaves.Select((id, i) => Action(id, time + 0.72 * (i + 1))),
                Action(15, time + recast + delay, gcd: true),
            ],
        };
    }
}
