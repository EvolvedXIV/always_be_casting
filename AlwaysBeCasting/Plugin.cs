using System;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using AlwaysBeCasting.Game;
using AlwaysBeCasting.Reports;
using AlwaysBeCasting.Windows;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AlwaysBeCasting;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/abc";
    private const string LongCommand = "/alwaysbecasting";

#if TESTING
    /// <summary>Whether this is a testing build.</summary>
    internal const bool IsTestingBuild = true;
#else
    internal const bool IsTestingBuild = false;
#endif

    private readonly WindowSystem windowSystem = new("AlwaysBeCasting");
    private readonly ConfigWindow configWindow;
    private readonly ReportWindow reportWindow;
    private readonly OverlayWindow overlayWindow;
#if TESTING
    private readonly DebugWindow debugWindow;
#endif
    private readonly bool shortCommand;
    private bool loggedUpdateError;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Service>();

        Configuration = PluginConfiguration.Load();
        Data = new GameData();
        Reports = new ReportService(pluginInterface.GetPluginConfigDirectory());
        Recorder = new FightRecorder(Data);
        Recorder.FightEnded += OnFightEnded;

        configWindow = new ConfigWindow(this);
        reportWindow = new ReportWindow(this);
        overlayWindow = new OverlayWindow(this);
        windowSystem.AddWindow(overlayWindow);
        windowSystem.AddWindow(reportWindow);
        windowSystem.AddWindow(configWindow);
#if TESTING
        debugWindow = new DebugWindow(this);
        windowSystem.AddWindow(debugWindow);
#endif

        Service.Framework.Update += OnFrameworkUpdate;
        Service.ChatGui.LogMessage += OnLogMessage;
        pluginInterface.UiBuilder.Draw += windowSystem.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += configWindow.Toggle;
        pluginInterface.UiBuilder.OpenMainUi += reportWindow.Toggle;

        var help = IsTestingBuild
            ? "Open the fight reports. \"settings\" opens the settings, \"debug\" what the plugin reads (testing builds)."
            : "Open the fight reports. \"/abc settings\" opens the settings.";
        Service.CommandManager.AddHandler(LongCommand, new CommandInfo(OnCommand) { HelpMessage = help });
        shortCommand = Service.CommandManager.AddHandler(Command, new CommandInfo(OnCommand) { HelpMessage = help });
        if (!shortCommand) {
            Service.Log.Warning($"{Command} is taken by another plugin; use {LongCommand}");
        }
    }

    internal PluginConfiguration Configuration { get; }

    internal GameData Data { get; }

    internal ReportService Reports { get; }

    internal FightRecorder Recorder { get; }

    internal bool SettingsOpen => configWindow.IsOpen;

    public void Dispose()
    {
        if (shortCommand) {
            Service.CommandManager.RemoveHandler(Command);
        }

        Service.CommandManager.RemoveHandler(LongCommand);
        Service.PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        Service.PluginInterface.UiBuilder.OpenConfigUi -= configWindow.Toggle;
        Service.PluginInterface.UiBuilder.OpenMainUi -= reportWindow.Toggle;
        Service.ChatGui.LogMessage -= OnLogMessage;
        Service.Framework.Update -= OnFrameworkUpdate;
        windowSystem.RemoveAllWindows();

        configWindow.SaveIfNeeded(force: true);
        Recorder.FightEnded -= OnFightEnded;
        Recorder.Dispose();
        Reports.Flush(TimeSpan.FromSeconds(2));
    }

    internal void OpenReports() => reportWindow.ShowLatest();

    private void OnFrameworkUpdate(IFramework framework)
    {
        try {
            Recorder.Update();
        }
        catch (Exception e) {
            if (!loggedUpdateError) {
                Service.Log.Error(e, "Always Be Casting could not read the game");
                loggedUpdateError = true;
            }
        }
    }

    /// <summary>Only reads the message's id; the message itself is left alone.</summary>
    private void OnLogMessage(ILogMessage message)
    {
        try {
            Recorder.OnLogMessage(message.LogMessageId);
        }
        catch (Exception e) {
            Service.Log.Error(e, "Could not read a log message");
        }
    }

    private void OnFightEnded(FightReport report)
    {
        Reports.Add(report);

        if (Configuration.Reports.ChatSummary) {
            var margin = Configuration.Misses.MarginSeconds(report.Role);
            var totals = CategoryTotals.Of(report.Gaps, margin);
            var where = string.IsNullOrEmpty(report.Duty) ? "" : $"{report.Duty}: ";
            Service.ChatGui.Print(
                $"{where}{Widgets.Seconds(totals.TotalTime)} lost in {totals.TotalCount} late GCDs over {Widgets.Clock(report.Duration)}. " +
                $"Type {(shortCommand ? Command : LongCommand)} for the report.",
                "Always Be Casting");
        }

        if (Configuration.Reports.OpenWhenFightEnds) {
            reportWindow.ShowLatest();
        }
    }

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant()) {
            case "settings":
            case "config":
                configWindow.Toggle();
                break;
#if TESTING
            case "debug":
                debugWindow.Toggle();
                break;
#endif
            default:
                reportWindow.Toggle();
                break;
        }
    }
}
