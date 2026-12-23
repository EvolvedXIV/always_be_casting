using System;
using System.Collections.Generic;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using AlwaysBeCasting.Game;
using AlwaysBeCasting.Reports;
using AlwaysBeCasting.Windows;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace AlwaysBeCasting;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/abc";
    private const string LongCommand = "/alwaysbecasting";
    private const string ChatTag = "Always Be Casting";

    /// <summary>The UIColor row for the chat summary's [Report] link (the one Death Recap uses for its link).</summary>
    private const ushort LinkColor = 710;

    /// <summary>Chat links to reports kept working; older ones do nothing.</summary>
    private const int MaxLinks = 50;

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
    private readonly WelcomeWindow welcomeWindow;
    private readonly ServerInfoEntry serverInfo;
#if TESTING
    private readonly DebugWindow debugWindow;
    private readonly ReportLogWindow reportLogWindow = new();
#endif
    private readonly bool shortCommand;
    private readonly Dictionary<uint, string> reportLinks = [];
    private readonly Queue<uint> linkOrder = new();

    /// <summary>Link ids start at the time of loading, so a link from before a reload never opens another report.</summary>
    private uint nextLinkId = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private bool loggedUpdateError;
    private bool loggedServerInfoError;

    /// <summary>The welcome was opened by itself this session, or needn't be.</summary>
    private bool welcomeChecked;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Service>();

        Configuration = PluginConfiguration.Load();
        Data = new GameData();
        Reports = new ReportService(pluginInterface.GetPluginConfigDirectory());
        Recorder = new FightRecorder(
            Data, Configuration.Tracks, Configuration.ReportsIn, () => Configuration.Overlay.ServerInfoLagEverywhere,
            territory => Configuration.FightAware.IsOn(territory));
        Recorder.FightEnded += OnFightEnded;

        // The guides first: the settings and the report windows put a ? in their title bars that opens them.
        SettingsGuide = Guides.Settings();
        ReportGuide = Guides.Report();
        configWindow = new ConfigWindow(this);
        reportWindow = new ReportWindow(this);
        overlayWindow = new OverlayWindow(this);
        welcomeWindow = new WelcomeWindow(this);
        serverInfo = new ServerInfoEntry(this);
        windowSystem.AddWindow(overlayWindow);
        windowSystem.AddWindow(reportWindow);
        windowSystem.AddWindow(configWindow);
        windowSystem.AddWindow(welcomeWindow);
        windowSystem.AddWindow(SettingsGuide);
        windowSystem.AddWindow(ReportGuide);
#if TESTING
        debugWindow = new DebugWindow(this);
        windowSystem.AddWindow(debugWindow);
        windowSystem.AddWindow(reportLogWindow);
#endif

        Service.Framework.Update += OnFrameworkUpdate;
        Service.ChatGui.LogMessage += OnLogMessage;
        pluginInterface.UiBuilder.Draw += windowSystem.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += configWindow.Toggle;
        pluginInterface.UiBuilder.OpenMainUi += reportWindow.Toggle;

        var help = IsTestingBuild
            ? "Open the fight reports. \"settings\" opens the settings, \"welcome\" the welcome window, \"debug\" what " +
                "the plugin reads (testing builds)."
            : "Open the fight reports. \"/abc settings\" opens the settings, \"/abc welcome\" the welcome window.";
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

    internal GuideWindow SettingsGuide { get; }

    internal GuideWindow ReportGuide { get; }

#if TESTING
    /// <summary>
    /// The report lists the gaps whose GCD timer the server restarted and flags them in the Info column: the debug
    /// window's option, for the session only.
    /// </summary>
    internal bool ShowTimerRestarts { get; set; }
#else
    /// <summary>Off in releases: only the debug window (testing builds) turns it on.</summary>
    internal bool ShowTimerRestarts => false;
#endif

    internal bool SettingsOpen => configWindow.IsOpen;

    /// <summary>The command to show players: /abc, or /alwaysbecasting when another plugin has /abc.</summary>
    internal string CommandName => shortCommand ? Command : LongCommand;

#if TESTING
    /// <summary>Opens a report's debug log (testing builds).</summary>
    internal void ShowLog(string title, Func<IReadOnlyList<string>?> lines) => reportLogWindow.Show(title, lines);
#endif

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
        Service.ChatGui.RemoveChatLinkHandler();
        Service.Framework.Update -= OnFrameworkUpdate;
        windowSystem.RemoveAllWindows();
        overlayWindow.Dispose();

        configWindow.SaveIfNeeded(force: true);
        serverInfo.Dispose();
        Recorder.FightEnded -= OnFightEnded;
        Recorder.Dispose();
        Reports.Flush(TimeSpan.FromSeconds(2));
    }

    internal void OpenReports() => reportWindow.ShowLatest();

    internal void OpenSettings()
    {
        configWindow.IsOpen = true;
        configWindow.BringToFront();
    }

    /// <summary>Opens the report window on a fight's report.</summary>
    internal void OpenReport(string reportId) => reportWindow.Show(reportId);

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

        try {
            serverInfo.Update();
        }
        catch (Exception e) {
            if (!loggedServerInfoError) {
                Service.Log.Error(e, "Could not update the lag in the server info bar");
                loggedServerInfoError = true;
            }
        }

        try {
            ShowWelcomeOnce();
        }
        catch (Exception e) {
            welcomeChecked = true;
            Service.Log.Error(e, "Could not open the welcome window");
        }
    }

    /// <summary>
    /// The welcome opens by itself once (the user's request: when the plugin is installed), in game and not in a
    /// fight, until it is closed (<see cref="PluginConfiguration.WelcomeShown"/>).
    /// </summary>
    private void ShowWelcomeOnce()
    {
        if (welcomeChecked || Configuration.WelcomeShown) {
            welcomeChecked = true;
            return;
        }

        if (!Service.ClientState.IsLoggedIn || Service.Condition[ConditionFlag.InCombat]) {
            return;
        }

        welcomeChecked = true;
        welcomeWindow.Show();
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

    private void OnFightEnded(FightReport report, bool keep)
    {
        if (!keep) {
            // Only for the overlay's Report button.
            Reports.Unkept = report;
            return;
        }

        Reports.Add(report);

        if (Configuration.Reports.ChatSummary) {
            PrintSummary(report);
        }

        if (Configuration.Reports.OpenWhenFightEnds) {
            reportWindow.Show(report.Id);
        }
    }

    /// <summary>One line in the chat log, which only the player sees, with a [Report] link to the fight's report.</summary>
    private void PrintSummary(FightReport report)
    {
        var margin = Configuration.Misses.MarginSeconds(report.Role);
        var totals = CategoryTotals.Of(report.Gaps, margin);
        var where = string.IsNullOrEmpty(report.Duty) ? "" : $"{report.Duty}: ";
        var lag = totals.Lag >= 0.005 ? $" ({Widgets.Seconds(totals.Lag)} of it lag)" : "";
        var builder = new SeStringBuilder().AddText(
            $"{where}{Widgets.Seconds(totals.TotalTime)} lost in {totals.TotalCount} late GCDs{lag} over {Widgets.Clock(report.Duration)}. ");

        if (ReportLink(report.Id) is { } link) {
            builder.Add(link).AddUiForeground(LinkColor).AddText("[Report]").AddUiForegroundOff().Add(RawPayload.LinkTerminator);
        }
        else {
            builder.AddText($"Type {CommandName} for the report.");
        }

        Service.ChatGui.Print(builder.Build(), ChatTag);
    }

    /// <summary>A chat link that opens the report; the oldest links stop working past <see cref="MaxLinks"/>.</summary>
    private DalamudLinkPayload? ReportLink(string reportId)
    {
        try {
            var id = nextLinkId++;
            var payload = Service.ChatGui.AddChatLinkHandler(id, OnReportLink);
            lock (reportLinks) {
                reportLinks[id] = reportId;
                linkOrder.Enqueue(id);
                while (linkOrder.Count > MaxLinks) {
                    var old = linkOrder.Dequeue();
                    reportLinks.Remove(old);
                    Service.ChatGui.RemoveChatLinkHandler(old);
                }
            }

            return payload;
        }
        catch (Exception e) {
            Service.Log.Error(e, "Could not make the chat link to the report");
            return null;
        }
    }

    private void OnReportLink(uint commandId, SeString message)
    {
        string? reportId;
        lock (reportLinks) {
            reportLinks.TryGetValue(commandId, out reportId);
        }

        if (reportId is null) {
            reportWindow.ShowLatest();
        }
        else {
            reportWindow.Show(reportId);
        }
    }

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant()) {
            case "settings":
            case "config":
                configWindow.Toggle();
                break;
            case "welcome":
                welcomeWindow.Toggle();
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
