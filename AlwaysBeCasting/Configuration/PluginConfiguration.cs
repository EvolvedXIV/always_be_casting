using System;
using Dalamud.Configuration;

namespace AlwaysBeCasting.Configuration;

[Serializable]
public sealed class PluginConfiguration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public OverlaySettings Overlay = new();
    public MissSettings Misses = new();
    public ReportSettings Reports = new();

    /// <summary>Which kinds of duty are tracked (from 0.1.4.1; older configurations get every kind).</summary>
    public DutySettings Duties = new();
    public FightAwareSettings FightAware = new();

    /// <summary>The welcome window was shown and closed: it no longer opens by itself.</summary>
    public bool WelcomeShown;

    public void Sanitize()
    {
        Overlay ??= new OverlaySettings();
        Misses ??= new MissSettings();
        Reports ??= new ReportSettings();
        Duties ??= new DutySettings();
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
