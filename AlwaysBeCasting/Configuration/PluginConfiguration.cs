using System;
using AlwaysBeCasting.Analysis;
using Dalamud.Configuration;

namespace AlwaysBeCasting.Configuration;

[Serializable]
public sealed class PluginConfiguration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public OverlaySettings Overlay = new();
    public MissSettings Misses = new();
    public ReportSettings Reports = new();

    /// <summary>
    /// Which kinds of duty have reports (from 0.1.4.1; older configurations get every kind). Up to 0.1.8.0 it was the overlay
    /// too: the name stays, so those choices are kept.
    /// </summary>
    public DutySettings Duties = new();

    /// <summary>
    /// Which kinds of duty have the overlay (from 0.1.9.0). None in an older configuration: <see cref="Sanitize"/> gives it
    /// what <see cref="Duties"/> says.
    /// </summary>
    public DutySettings? OverlayDuties;

    public FightAwareSettings FightAware = new();

    /// <summary>The welcome window was shown and closed: it no longer opens by itself.</summary>
    public bool WelcomeShown;

    /// <summary>Fights there get a report, with its line in the chat log.</summary>
    public bool ReportsIn(DutyKind kind) => Duties.IsOn(kind);

    /// <summary>The overlay shows there: it is on, and ticked for that kind of duty.</summary>
    public bool ShowsOverlayIn(DutyKind kind) => Overlay.Enabled && (OverlayDuties ?? Duties).IsOn(kind);

    /// <summary>Fights there are followed: for a report, the overlay, or both.</summary>
    public bool Tracks(DutyKind kind) => ReportsIn(kind) || ShowsOverlayIn(kind);

    public void Sanitize()
    {
        Overlay ??= new OverlaySettings();
        Misses ??= new MissSettings();
        Reports ??= new ReportSettings();
        Duties ??= new DutySettings();
        OverlayDuties ??= Duties.Clone();
        FightAware ??= new FightAwareSettings();
        FightAware.Off ??= [];
        Overlay.Sanitize();
        Misses.Sanitize();
    }

    public static PluginConfiguration Load()
    {
        PluginConfiguration? config = null;
        try {
            config = Service.PluginInterface.GetPluginConfig() as PluginConfiguration;
        }
        catch (Exception e) {
            Service.Log.Error(e, "Could not read the configuration, starting from defaults");
        }

        config ??= new PluginConfiguration();
        config.Sanitize();
        return config;
    }

    public void Save() => Service.PluginInterface.SavePluginConfig(this);
}
