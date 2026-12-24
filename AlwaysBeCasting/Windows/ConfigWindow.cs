using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using AlwaysBeCasting.Game;
using AlwaysBeCasting.Reports;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// The settings: the overlay, which kinds of duty are tracked, the fights whose mechanics are taken into account, what
/// counts as a late GCD per role, and what happens after a fight.
/// </summary>
internal sealed class ConfigWindow : Window
{
    /// <summary>
    /// The Duties tab's rows, by section, in its order (the user's: training dummies first, then as in the Duty Finder).
    /// </summary>
    private static readonly (string Title, DutyRow[] Rows)[] DutySections =
    [
        ("", [new(DutyKind.TrainingDummy, "Training dummies", "Striking dummies outside duties.")]),
        ("Regular Duty",
        [
            new(DutyKind.Dungeon, "Dungeons"),
            new(DutyKind.Trial, "Trials", "Normal and hard."),
            new(DutyKind.Raid, "Raids", "Normal raids."),
            new(DutyKind.AllianceRaid, "Alliance raids"),
            new(DutyKind.Other, "Other duties",
                "Everything else, like guildhests, deep dungeons, variant and criterion dungeons (not savage), Eureka, " +
                "Bozja, Occult Crescent, treasure dungeons, quest battles and the Masked Carnivale."),
        ]),
        ("High-end Duty",
        [
            new(DutyKind.SavageRaid, "Savage raids", "Every savage raid, the older ones too."),
            new(DutyKind.HighEndTrial, "Trials", "Extreme and unreal."),
            new(DutyKind.ChaoticAllianceRaid, "Chaotic alliance raids"),
            new(DutyKind.Ultimate, "Ultimate raids"),
            new(DutyKind.HighEndOther, "Other duties", "Savage criterion dungeons."),
        ]),
    ];

    private readonly Plugin plugin;
    private readonly PluginConfiguration config;

    /// <summary>The fights' names, in the game's language (TerritoryType rows).</summary>
    private readonly Dictionary<uint, string> fightNames = [];
    private bool unsaved;

    public ConfigWindow(Plugin plugin)
        : base((Plugin.IsTestingBuild ? "Always Be Casting settings (testing build)" : "Always Be Casting settings") + "###ABCConfig")
    {
        this.plugin = plugin;
        config = plugin.Configuration;
        Size = new Vector2(520, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
        TitleBarButtons = [plugin.SettingsGuide.OpenButton("Settings guide")];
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

                using (var tab = ImRaii.TabItem("Duties")) {
                    if (tab) {
                        changed |= DrawDutiesTab();
                    }
                }

                using (var tab = ImRaii.TabItem("Fight Aware")) {
                    if (tab) {
                        changed |= DrawFightAwareTab();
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
        Widgets.HelpMarker(
            "Live numbers for the fight in progress, in the duties you tick for it (Duties tab). The times are your part of " +
            "each delay: lag is left out. While this window is open it shows a preview you can move.");

        using (ImRaii.Disabled(!o.Enabled)) {
            changed |= ImGui.Checkbox("Only during fights", ref o.OnlyInCombat);
            Widgets.HelpMarker("Otherwise it stays up for the whole duty, with the last fight's numbers between pulls.");

            Widgets.SectionHeader("Design");
            changed |= Choice("Mode", ref o.Mode, [("Detailed", OverlayMode.Detailed), ("Simplified", OverlayMode.Simplified)]);
            Widgets.HelpMarker(
                "Detailed: your last late GCD, and the time lost in each type of weave.\n" +
                "Simplified: the time lost in your last late GCD, big and animated, and the total.");
            changed |= Choice("Look", ref o.Look, [("Party list", OverlayLook.PartyList), ("Plain", OverlayLook.Plain)]);
            Widgets.HelpMarker(
                "Party list: the game's font on a dark band that fades out at the sides, like your party list.\n" +
                "Plain: Dalamud's font on a flat background.");
            changed |= Widgets.Slider("Size", ref o.Scale, 0.5f, 3f, "%.2fx");
            changed |= Widgets.Slider(
                "Background", ref o.Look == OverlayLook.PartyList ? ref o.BandAlpha : ref o.BackgroundAlpha, 0f, 1f, "%.2f");
            changed |= ImGui.Checkbox("Lock in place (clicks go through it)", ref o.Locked);

            // The Simplified overlay always shows the same things.
            if (o.Mode == OverlayMode.Detailed) {
                Widgets.SectionHeader("What it shows");
                changed |= ImGui.Checkbox("The last late GCD", ref o.ShowLastMiss);
                Widgets.HelpMarker("When it was, the GCDs and the oGCDs between them, and the time you lost, with any lag in blue.");
                changed |= DrawCounters(o);
            }

            Widgets.SectionHeader("After a duty");
            changed |= Widgets.SliderInt("Stay up as a summary", ref o.SummarySeconds, 0, OverlaySettings.MaxSummarySeconds, "%d s");
            Widgets.HelpMarker(
                "When a duty is completed, or you leave it, the overlay stays up this long with the last fight's " +
                "numbers and a button to its report (in the duty, the button is there between fights). 0 turns it off.");
        }

        Widgets.SectionHeader("Server info bar");
        changed |= ImGui.Checkbox("Show your lag in the server info bar", ref o.ServerInfoLag);
        Widgets.HelpMarker(
            $"Your average lag over the last {LagMeter.WindowSeconds:0} s, in the bar at the top right of the screen: " +
            "yellow from 50 ms, red over 150 ms, grey when nothing was measured. Umbra can show it on its toolbar: add " +
            "its Single Server Info Bar Entry widget and pick Always Be Casting.");
        using (ImRaii.Disabled(!o.ServerInfoLag)) {
            changed |= ImGui.Checkbox("Ignore the Duties tab (measure everywhere)", ref o.ServerInfoLagEverywhere);
            Widgets.HelpMarker(
                "Measures your lag everywhere you use actions: in the open world, in PvP, and in duty types with no tick " +
                "in the Duties tab. Otherwise, only where Report or Overlay is ticked there.");
        }

        return changed;
    }

    /// <summary>Which weave categories the Detailed overlay counts, and the total.</summary>
    private static bool DrawCounters(OverlaySettings o)
    {
        var changed = false;
        ImGui.TextUnformatted("Counters (time lost and how many):");
        Widgets.HelpMarker(
            "Pure: two GCDs with nothing between. Single, double, multi: one, two, or three or more oGCDs woven " +
            "between, where they fit. Over weaving: more oGCDs than fit before the next GCD even with no lag (the " +
            "GCD's cast and every animation lock take longer than its recast). After a hardcast that can be one " +
            "oGCD; after an instant cast (Swiftcast, Lightspeed) two fit.");
        var first = true;
        foreach (var category in Categories.All) {
            if (!first) {
                ImGui.SameLine();
            }

            first = false;
            var on = o.Counters.Contains(category);
            if (ImGui.Checkbox(Categories.ShortName(category) + "##counter", ref on)) {
                o.Counters = on ? o.Counters | Categories.ToSet(category) : o.Counters & ~Categories.ToSet(category);
                changed = true;
            }
        }

        return changed | ImGui.Checkbox("Total of all categories", ref o.ShowTotal);
    }

    /// <summary>A setting with a few values, as buttons on one line after its name.</summary>
    private static bool Choice<T>(string name, ref T value, (string Name, T Value)[] options) where T : struct, Enum
    {
        var changed = false;
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(name);
        for (var i = 0; i < options.Length; i++) {
            ImGui.SameLine(i == 0 ? 60 * Widgets.Scale : 0);
            var chosen = EqualityComparer<T>.Default.Equals(value, options[i].Value);
            if (ImGui.RadioButton($"{options[i].Name}##{name}", chosen) && !chosen) {
                value = options[i].Value;
                changed = true;
            }
        }

        return changed;
    }

    private bool DrawMissesTab()
    {
        var m = config.Misses;
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(
            "A GCD is late when it comes after the previous one's recast (or its cast and the 0.1s caster tax) by " +
            "more than the margin for your role. Time you couldn't act isn't measured: a gap stops there (late if the " +
            "GCD had been ready), and after it you have a second to target and start a GCD. Your lag is measured from the " +
            "server's answers: a GCD that would be within the margin without its lag is marked as late only because " +
            "of lag, and the overlay leaves those out.");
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
        ImGui.TextDisabled("Reports already made follow these margins too. The report window can try other margins.");
        return changed;
    }

    private bool DrawReportsTab()
    {
        var r = config.Reports;
        var changed = ImGui.Checkbox("Summary in the chat log after each fight", ref r.ChatSummary);
        Widgets.HelpMarker("Only you see it, with a [Report] link that opens the fight's report. The plugin never sends anything to the server.");
        changed |= ImGui.Checkbox("Open the report after each fight", ref r.OpenWhenFightEnds);

        ImGui.Spacing();
        if (ImGui.Button("Open the reports")) {
            plugin.OpenReports();
        }

        ImGui.Spacing();
        ImGui.PushTextWrapPos(0);
        ImGui.TextDisabled(
            "A report is made after each fight in the duties you tick for it (Duties tab), grouped by duty. The fights of the last " +
            $"{ReportStore.RecentLimit} duties are kept; saved duties are kept until you delete them.");
        ImGui.PopTextWrapPos();
        return changed;
    }

    /// <summary>
    /// A table: a row for each kind of duty, with a tick box for its report and one for the overlay (the user's design,
    /// 0.1.9.0; one for both before). A line under each section's title and none between the rows, with some room above the
    /// titles (the user, 0.1.9.1).
    /// </summary>
    private bool DrawDutiesTab()
    {
        var changed = false;
        foreach (var (title, rows) in DutySections) {
            if (title.Length > 0) {
                ImGui.Dummy(new Vector2(0, 6 * Widgets.Scale));
                Widgets.SectionHeader(title);
            }

            // A table a section, so that the line under its title goes across the window; the columns are the same, so the
            // boxes line up.
            using var table = ImRaii.Table("##duties" + title, 3, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings);
            if (!table) {
                continue;
            }

            ImGui.TableSetupColumn("##duty", ImGuiTableColumnFlags.WidthFixed, 230 * Widgets.Scale, 0);
            ImGui.TableSetupColumn("##report", ImGuiTableColumnFlags.WidthFixed, 80 * Widgets.Scale, 0);
            ImGui.TableSetupColumn("##overlay", ImGuiTableColumnFlags.WidthFixed, 80 * Widgets.Scale, 0);
            if (title.Length == 0) {
                ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
                ImGui.TableSetColumnIndex(1);
                CenteredText("Report");
                Widgets.Tooltip("Keeps a report of each fight, with its line in the chat log.");
                ImGui.TableSetColumnIndex(2);
                CenteredText("Overlay");
                Widgets.Tooltip("The overlay during the fights and, after the duty, its summary.");
            }

            foreach (var row in rows) {
                changed |= DrawDuty(row);
            }
        }

        ImGui.Spacing();
        if (!config.Overlay.Enabled) {
            ImGui.TextDisabled("The overlay is turned off in the Overlay tab.");
        }

        ImGui.TextDisabled("PvP is never tracked.");
        return changed;
    }

    /// <summary>A kind of duty: its name, and its two tick boxes.</summary>
    private bool DrawDuty(DutyRow row)
    {
        using var id = ImRaii.PushId((int)row.Kind);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(row.Name);
        if (row.Help.Length > 0) {
            Widgets.HelpMarker(row.Help);
        }

        ImGui.TableNextColumn();
        var changed = CenteredCheckbox("##report", ref config.Duties.Of(row.Kind));

        ImGui.TableNextColumn();
        using (ImRaii.Disabled(!config.Overlay.Enabled)) {
            changed |= CenteredCheckbox("##overlay", ref (config.OverlayDuties ??= config.Duties.Clone()).Of(row.Kind));
        }

        return changed;
    }

    /// <summary>Text in the middle of a table's cell.</summary>
    private static void CenteredText(string text)
    {
        Center(ImGui.CalcTextSize(text).X);
        ImGui.TextUnformatted(text);
    }

    /// <summary>A tick box in the middle of a table's cell.</summary>
    private static bool CenteredCheckbox(string label, ref bool value)
    {
        Center(ImGui.GetFrameHeight());
        return ImGui.Checkbox(label, ref value);
    }

    private static void Center(float width) =>
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - width) / 2));

    /// <summary>
    /// A switch for everything, then one for each fight, in sections that open and close like the report's (the user's
    /// design, 0.1.8.0, and the sections' titles).
    /// </summary>
    private bool DrawFightAwareTab()
    {
        var f = config.FightAware;
        var changed = ImGui.Checkbox("Fight Aware", ref f.Enabled);
        Widgets.HelpMarker(
            "Follows the phases and mechanics of the fights below, so the time you couldn't attack or act isn't counted " +
            "as lost.");
        ImGui.TextDisabled("A change applies from the next pull.");
        ImGui.Spacing();

        foreach (var group in Fights.All.GroupBy(x => x.Group)) {
            var open = group.Key == FightGroup.Ultimate ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
            if (!ImGui.CollapsingHeader(GroupName(group.Key), open)) {
                continue;
            }

            foreach (var fight in group) {
                using (ImRaii.Disabled(!f.Enabled)) {
                    var on = !f.Off.Contains(fight.TerritoryId);
                    if (ImGui.Checkbox($"{FightName(fight)}##{fight.TerritoryId}", ref on)) {
                        f.Set(fight.TerritoryId, on);
                        changed = true;
                    }
                }

                Widgets.HelpMarker(fight.About);
            }

            ImGui.Spacing();
        }

        return changed;
    }

    private static string GroupName(FightGroup group) => group switch
    {
        FightGroup.Ultimate => "Ultimates",
        FightGroup.SecondCoil => "Lv 50 - The Second Coil of Bahamut (Savage)",
        FightGroup.Alexander => "Lv 60 - Alexander (Savage)",
        FightGroup.Omega => "Lv 70 - Omega (Savage)",
        FightGroup.Eden => "Lv 80 - Eden (Savage)",
        FightGroup.Pandaemonium => "Lv 90 - Pandæmonium (Savage)",
        FightGroup.Arcadion => "Lv 100 - The Arcadion (Savage)",
        _ => "",
    };

    /// <summary>The fight's name as the Duty Finder has it.</summary>
    private string FightName(Fight fight)
    {
        if (!fightNames.TryGetValue(fight.TerritoryId, out var name)) {
            name = GameData.DutyName(fight.TerritoryId);
            fightNames[fight.TerritoryId] = name = name.Length > 0 ? name : fight.Name;
        }

        return name;
    }

    /// <summary>A row of the Duties tab.</summary>
    /// <param name="Help">What its (?) says; empty for none.</param>
    private sealed record DutyRow(DutyKind Kind, string Name, string Help = "");
}
