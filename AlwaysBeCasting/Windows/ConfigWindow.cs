using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using AlwaysBeCasting.Reports;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>The settings: the overlay, what counts as a late GCD per role, and what happens after a fight.</summary>
internal sealed class ConfigWindow : Window
{
    private readonly Plugin plugin;
    private readonly PluginConfiguration config;
    private bool unsaved;

    public ConfigWindow(Plugin plugin)
        : base((Plugin.IsTestingBuild ? "Always Be Casting settings (testing build)" : "Always Be Casting settings") + "###ABCConfig")
    {
        this.plugin = plugin;
        config = plugin.Configuration;
        Size = new Vector2(520, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 360),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void OnClose() => SaveIfNeeded(force: true);

    public void SaveIfNeeded(bool force)
    {
        // Not on every frame of a slider drag: once the mouse lets go.
        if (unsaved && (force || !ImGui.IsAnyItemActive())) {
            config.Save();
            unsaved = false;
        }
    }

    public override void Draw()
    {
        var changed = false;
        using (var bar = ImRaii.TabBar("##tabs")) {
            if (bar) {
                using (var tab = ImRaii.TabItem("Overlay")) {
                    if (tab) {
                        changed |= DrawOverlayTab();
                    }
                }

                using (var tab = ImRaii.TabItem("Late GCDs")) {
                    if (tab) {
                        changed |= DrawMissesTab();
                    }
                }

                using (var tab = ImRaii.TabItem("Reports")) {
                    if (tab) {
                        changed |= DrawReportsTab();
                    }
                }
            }
        }

        if (changed) {
            config.Sanitize();
            unsaved = true;
        }

        SaveIfNeeded(force: false);
    }

    private bool DrawOverlayTab()
    {
        var o = config.Overlay;
        var changed = ImGui.Checkbox("Show the overlay in duties", ref o.Enabled);
        Widgets.HelpMarker("Live numbers for the fight in progress. While this window is open it shows a preview you can move.");

        using (ImRaii.Disabled(!o.Enabled)) {
            Widgets.SectionHeader("What it shows");
            changed |= ImGui.Checkbox("The last late GCD", ref o.ShowLastMiss);
            Widgets.HelpMarker("Like a row of the report: when it was, the time lost, the GCDs and the oGCDs between them.");

            ImGui.TextUnformatted("Counters (time lost and how many):");
            foreach (var category in Categories.All) {
                var on = o.Counters.Contains(category);
                ImGui.SameLine();
                if (ImGui.Checkbox(Categories.ShortName(category) + "##counter", ref on)) {
                    o.Counters = on ? o.Counters | Categories.ToSet(category) : o.Counters & ~Categories.ToSet(category);
                    changed = true;
                }
            }

            Widgets.HelpMarker("Pure: two GCDs with nothing between. Single, double, triple: one, two or three oGCDs woven between. Quad: four or more.");
            changed |= ImGui.Checkbox("Total of all categories", ref o.ShowTotal);
            changed |= ImGui.Checkbox("Only during fights", ref o.OnlyInCombat);
            Widgets.HelpMarker("Otherwise it stays up for the whole duty, with the last fight's numbers between pulls.");

            Widgets.SectionHeader("Look");
            changed |= ImGui.Checkbox("Lock in place (clicks go through it)", ref o.Locked);
            changed |= Widgets.Slider("Size", ref o.Scale, 0.5f, 3f, "%.2fx");
            changed |= Widgets.Slider("Background", ref o.BackgroundAlpha, 0f, 1f, "%.2f");
        }

        return changed;
    }

    private bool DrawMissesTab()
    {
        var m = config.Misses;
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(
            "A GCD is late when it comes after the previous one's recast (or its cast and the 0.1s caster tax). " +
            "Time you couldn't act is left out. Your lag is measured from the server's answers and taken out of " +
            "the clipping it caused. What is left counts as a late GCD when it is over the margin for your role.");
        ImGui.PopTextWrapPos();

        Widgets.SectionHeader("Margin per role");
        var changed = Widgets.SliderInt("Tank", ref m.TankMs, 0, MissSettings.MaxMs, "%d ms");
        changed |= Widgets.SliderInt("Healer", ref m.HealerMs, 0, MissSettings.MaxMs, "%d ms");
        changed |= Widgets.SliderInt("Melee", ref m.MeleeMs, 0, MissSettings.MaxMs, "%d ms");
        changed |= Widgets.SliderInt("Physical ranged", ref m.PhysicalRangedMs, 0, MissSettings.MaxMs, "%d ms");
        changed |= Widgets.SliderInt("Magical ranged", ref m.MagicalRangedMs, 0, MissSettings.MaxMs, "%d ms");
        Widgets.HelpMarker("Ctrl+click a slider to type a value.");

        if (ImGui.Button("Reset to defaults")) {
            m.Reset();
            changed = true;
        }

        ImGui.SameLine();
        ImGui.TextDisabled($"{MissSettings.DefaultTankMs} ms, healers and magical ranged {MissSettings.DefaultHealerMs} ms");

        ImGui.Spacing();
        ImGui.TextDisabled("Reports already made follow these margins too.");
        return changed;
    }

    private bool DrawReportsTab()
    {
        var r = config.Reports;
        var changed = ImGui.Checkbox("Summary in the chat log after each fight", ref r.ChatSummary);
        Widgets.HelpMarker("Only you see it. The plugin never sends anything to the server.");
        changed |= ImGui.Checkbox("Open the report after each fight", ref r.OpenWhenFightEnds);

        ImGui.Spacing();
        if (ImGui.Button("Open the reports")) {
            plugin.OpenReports();
        }

        ImGui.Spacing();
        ImGui.PushTextWrapPos(0);
        ImGui.TextDisabled(
            $"A report is made after every fight in a duty (not PvP). The last {ReportStore.RecentLimit} are kept; " +
            "saved reports are kept until you delete them.");
        ImGui.PopTextWrapPos();
        return changed;
    }
}
