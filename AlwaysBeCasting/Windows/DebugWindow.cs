#if TESTING
using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// Testing builds only: what the game reports each frame, and every event the hooks saw (actions, the server's
/// answers, log messages), to check the plugin's readings in game. "Copy to clipboard" for bug reports.
/// </summary>
internal sealed class DebugWindow : Window
{
    private readonly Plugin plugin;

    public DebugWindow(Plugin plugin) : base("Always Be Casting debug###ABCDebug")
    {
        this.plugin = plugin;
        Size = new Vector2(760, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var text = State();
        if (ImGui.Button("Copy to clipboard")) {
            var all = new StringBuilder(text).AppendLine();
            foreach (var line in plugin.Recorder.Log.Lines) {
                all.AppendLine(line);
            }

            ImGui.SetClipboardText(all.ToString());
        }

        ImGui.SameLine();
        var trace = plugin.Recorder.Trace;
        if (ImGui.Checkbox("Trace every frame", ref trace)) {
            plugin.Recorder.Trace = trace;
        }

        Widgets.HelpMarker(
            "A line per frame with the game's GCD recast (and when it started by it), and every message the server sends " +
            "about you: here, and in the fight's Debug log during a fight. For checking timings; off again when the plugin " +
            "reloads.");

        ImGui.SameLine();
        var restarts = plugin.ShowTimerRestarts;
        if (ImGui.Checkbox("Flag GCD timer restarts in reports", ref restarts)) {
            plugin.ShowTimerRestarts = restarts;
        }

        Widgets.HelpMarker(
            "The report lists every gap whose GCD timer the server restarted (Hyosho Ranryu's, when it answers), late or " +
            "not, with a flag in the Info column that says when. Off again when the plugin reloads.");

        ImGui.TextUnformatted(text);
        ImGui.Separator();
        ImGui.TextDisabled("Newest first. Times are seconds on the plugin's clock.");
        using var child = ImRaii.Child("##log", Vector2.Zero, true);
        if (child) {
            foreach (var line in plugin.Recorder.Log.Lines) {
                ImGui.TextUnformatted(line);
            }
        }
    }

    private string State()
    {
        var s = plugin.Recorder.Snapshot;
        var live = plugin.Recorder.Live;
        var lag = plugin.Recorder.Lag;
        return string.Create(CultureInfo.InvariantCulture,
            $"""
            Time {s.Time:0.000}  territory {s.TerritoryId} ({s.DutyKind}, report {(plugin.Configuration.ReportsIn(s.DutyKind) ? "on" : "off")}, overlay {(plugin.Configuration.ShowsOverlayIn(s.DutyKind) ? "on" : "off")})  job {s.ClassJobId}  entity {s.EntityId:X}
            In duty {s.InDuty}  in combat {s.InCombat}  dummy {s.DummyFight}  PvP {s.PvP}  fight {(live.Fighting ? "running" : "none")}  gaps {live.Gaps.Count}  GCDs {live.GcdCount}
            Duty ended {(live.DutyEndedUtc is { } ended ? $"{(DateTime.UtcNow - ended).TotalSeconds:0}s ago" : "no")}  last report {live.ReportId ?? "-"}
            Downtime: {s.Downtime} (dead {s.Dead}, can't act {s.CantAct}, cutscene {s.Cutscene}, between areas {s.BetweenAreas}, limit break {s.LimitBreak}, enemies in combat {s.EnemiesInCombat})
            Must stop {s.MustStop}, punished {s.Punished}, must move {s.MustMove}, debuff running out {s.StopDebuff}  enemies: {string.Join(", ", (s.Enemies ?? []).Select(e => $"{e.EntityId:X} base {e.BaseId} {e.State}"))}
            Fight Aware: {(plugin.Recorder.Known is { } known ? $"{known.Fight.Name}, {(known.Phase is { } phase ? $"P{phase.Number} {phase.Name}" : "no phase")}" : "no known fight")}
            Animation lock {s.AnimationLock:0.000}
            Lag meter {(lag.Lag is { } l ? $"{l * 1000:0} ms" : "--")} ({(lag.Current ? $"from {lag.WindowCount} actions" : "old")}), {lag.Counting} counted so far, {(plugin.Recorder.MeasuringLag ? "measuring" : "not measuring here")}{(plugin.Configuration.Overlay.ServerInfoLag ? "" : ", not shown (off)")}
            GCD recast {(s.GcdActive ? "active" : "idle")}  action {s.GcdActionId}  {s.GcdElapsed:0.000}/{s.GcdTotal:0.000}
            Cast {(s.Casting ? "casting" : "-")}  action {s.CastActionId}  {s.CastElapsed:0.000}/{s.CastTotal:0.000}  (character casting {s.PlayerCasting})
            """);
    }
}
#endif
