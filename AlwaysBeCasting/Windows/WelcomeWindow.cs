using System.Numerics;
using AlwaysBeCasting.Reports;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// The welcome, in the user's words: it opens by itself once, in game and out of combat, until it is closed
/// (<see cref="Configuration.PluginConfiguration.WelcomeShown"/>); "/abc welcome" opens it again. Its Settings and
/// Report links open those windows and leave it open.
/// </summary>
internal sealed class WelcomeWindow : Window
{
    private const float Width = 520;

    private readonly Plugin plugin;

    public WelcomeWindow(Plugin plugin)
        : base("Welcome to Always Be Casting###ABCWelcome", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.plugin = plugin;

        // This wide, as high as its text.
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(Width, 0),
            MaximumSize = new Vector2(Width, float.MaxValue),
        };
    }

    public void Show()
    {
        IsOpen = true;
        BringToFront();
    }

    public override void PreDraw()
    {
        // In the middle of the screen when it opens.
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * 0.5f, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
    }

    /// <summary>Once closed, it no longer opens by itself.</summary>
    public override void OnClose()
    {
        if (!plugin.Configuration.WelcomeShown) {
            plugin.Configuration.WelcomeShown = true;
            plugin.Configuration.Save();
        }
    }

    public override void Draw()
    {
        var command = plugin.CommandName;
        ImGui.TextColored(ImGuiColors.DalamudViolet, "Thank you for installing Always Be Casting!");
        ImGui.Spacing();

        Paragraph.Draw(
            "This plugin looks to assist you in identifying possible improvements and optimization, by flagging where " +
            "you could be using more GCD skills or were late to use them.");
        Paragraph.Draw(
            "It doesn't, however, tell you what the best rotation is, or whether you are maximizing all your " +
            "cooldowns for your job.");
        Paragraph.Draw(
            "By default, the plugin enables an Overlay that shows during combat with a dummy or in duties, and flags " +
            "late GCD casts based on a margin configured in ",
            Span.Link("Settings", plugin.OpenSettings),
            ".");
        Paragraph.Draw(
            "After each fight, a ",
            Span.Link("Report", plugin.OpenReports),
            " is generated that allows you to see in high detail everything that caused the delays. Up to " +
            $"{ReportStore.RecentLimit} duty reports are saved automatically, and you can save them forever in the " +
            "Report window.");
        Paragraph.Draw(
            $"You can open the Reports with the {command} command, and the Settings with {command} settings or from " +
            "the Dalamud plugin list.");
        Paragraph.Draw("Click the ? in the title bar of either the Report or the Settings window to learn more.");
        Paragraph.Draw("The plugin is still in development and always welcomes feedback.");
    }
}
