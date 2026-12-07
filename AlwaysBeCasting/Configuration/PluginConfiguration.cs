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

    public void Sanitize()
    {
        Overlay ??= new OverlaySettings();
        Misses ??= new MissSettings();
        Reports ??= new ReportSettings();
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
