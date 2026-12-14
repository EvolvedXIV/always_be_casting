using System;
using System.Globalization;
using AlwaysBeCasting.Analysis;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// The player's lag in Dalamud's server info bar (the user's design, 0.1.5.0), which Umbra's toolbar shows too (its
/// Single Server Info Bar Entry widget, or its Server Info Bar widget): "Lag 87 ms", the average of the last window of
/// <see cref="LagMeter"/>, coloured like the report's Lag column; grey when nothing was measured in the last window
/// (the value from before), "Lag -- ms" before anything was. Left click opens the report, right click the settings.
/// </summary>
internal sealed class ServerInfoEntry : IDisposable
{
    /// <summary>The entry's name in Dalamud's settings (to sort or hide it) and in Umbra's list of entries.</summary>
    private const string Title = "Always Be Casting";

    // Rows of the game's UIColor sheet, nearest to the report's colours (in the Dark theme): Dalamud's yellow (FFFF66),
    // red (DC0000) and grey (A0A0A0). The usual text colour is the bar's own.
    private const ushort Yellow = 25;
    private const ushort Red = 17;
    private const ushort Grey = 3;

    private readonly Plugin plugin;
    private IDtrBarEntry? entry;

    /// <summary>What the entry shows now: the lag in ms (-1 for none) and how it is coloured.</summary>
    private (int Ms, ushort Color)? shown;

    /// <summary>Adding the entry failed: not tried again until the setting is turned off and on.</summary>
    private bool failed;

    public ServerInfoEntry(Plugin plugin)
    {
        this.plugin = plugin;
    }

    /// <summary>Each frame: adds, updates or removes the entry as the settings say.</summary>
    public void Update()
    {
        if (!plugin.Configuration.Overlay.ServerInfoLag) {
            Remove();
            failed = false;
            return;
        }

        if (entry is null && !failed) {
            try {
                entry = Service.DtrBar.Get(Title, Text(null, Grey));
                entry.OnClick = OnClick;
            }
            catch (Exception e) {
                failed = true;
                Service.Log.Error(e, "Could not add the lag to the server info bar");
            }
        }

        if (entry is null) {
            return;
        }

        var meter = plugin.Recorder.Lag;
        var ms = meter.Lag is { } lag ? (int)Math.Round(lag * 1000) : -1;
        var color = meter.Lag is not { } value || !meter.Current ? Grey
            : Severities.OfLag(value) switch
            {
                Severity.Warning => Yellow,
                Severity.Bad => Red,
                _ => (ushort)0,
            };

        if (shown == (ms, color)) {
            return;
        }

        entry.Text = Text(ms < 0 ? null : ms, color);
        entry.Tooltip = Tooltip(meter);
        shown = (ms, color);
    }

    public void Dispose() => Remove();

    private void Remove()
    {
        if (entry is null) {
            return;
        }

        try {
            entry.Remove();
        }
        catch (Exception e) {
            Service.Log.Error(e, "Could not remove the lag from the server info bar");
        }

        entry = null;
        shown = null;
    }

    /// <summary>"Lag 87 ms", or "Lag -- ms" with nothing measured yet, in a colour of the UIColor sheet (0: the bar's own).</summary>
    private static SeString Text(int? ms, ushort color)
    {
        var text = ms is { } value ? $"Lag {value.ToString(CultureInfo.InvariantCulture)} ms" : "Lag -- ms";
        var builder = new SeStringBuilder();
        if (color == 0) {
            return builder.AddText(text).Build();
        }

        return builder.AddUiForeground(color).AddText(text).AddUiForegroundOff().Build();
    }

    private static SeString Tooltip(LagMeter meter)
    {
        var window = LagMeter.WindowSeconds.ToString("0", CultureInfo.InvariantCulture);
        var state = meter.Lag is null ? "Nothing measured yet."
            : meter.Current ? $"Your average lag over the last {window} s."
            : $"Nothing measured in the last {window} s: this is your lag from before.";
        return new SeStringBuilder()
            .AddText(state + "\n")
            .AddText("Lag is how much longer than the animation lock the game held your actions, waiting for the server.\n")
            .AddText("Left click: report. Right click: settings.")
            .Build();
    }

    private void OnClick(DtrInteractionEvent e)
    {
        if (e.ClickType == MouseClickType.Right) {
            plugin.OpenSettings();
        }
        else {
            plugin.OpenReports();
        }
    }
}
