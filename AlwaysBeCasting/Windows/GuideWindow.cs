using System;
using System.Collections.Generic;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace AlwaysBeCasting.Windows;

/// <summary>The guide's pages, in order.</summary>
internal enum GuidePage
{
    Welcome,
    LateGcds,
    Lag,
    Overlay,
    Report,
    Timeline,
    Commands,
}

/// <summary>
/// The guide (the user's request: a welcome for first-time users that can be read again as a tutorial): pages in order
/// with Back and Next, or any page from the list. It opens once by itself (<see cref="Configuration.PluginConfiguration.GuideShown"/>,
/// set when it closes); "/abc help" and the ? in the report's and the settings' title bars open it again. Its examples
/// are drawn by the report's own code (<see cref="GuideExamples"/>, tested), so they look as the report does.
/// </summary>
internal sealed class GuideWindow : Window
{
    private const double Margin = GuideExamples.Margin;

    private static readonly string[] Titles =
        ["Welcome", "Late GCDs", "Lag", "The overlay", "The report", "The timeline", "Commands and settings"];

    private static readonly (TimelineInk Ink, string Meaning)[] Inks =
    [
        (TimelineInk.Cast, "Casting."),
        (TimelineInk.AnimationLock, "The action's animation lock: you can't act."),
        (TimelineInk.Lag, "The lock held longer, waiting on the server's answer."),
        (TimelineInk.Waiting, "Free to act, the GCD not ready yet: time to weave."),
        (TimelineInk.Ready, "When the next GCD could go."),
        (TimelineInk.Delay, "Free to act with the GCD ready, and no GCD."),
        (TimelineInk.CouldNotAct, "No target, stunned, a cutscene...: not measured."),
        (TimelineInk.CancelledCast, "A cast cancelled before it finished."),
        (TimelineInk.Refused, "An action the server refused: it didn't happen."),
        (TimelineInk.OutOfRange, "The game refused an action for range or line of sight."),
    ];

    private readonly Plugin plugin;
    private readonly GapRecord lagOnly = GuideExamples.LagOnly();
    private readonly GapRecord slow = GuideExamples.Slow();

    /// <summary>The example rows whose timeline is open: the second, at first.</summary>
    private readonly HashSet<int> openExamples = [1];

    private GuidePage page;
    private GuidePage? shownPage;

    public GuideWindow(Plugin plugin)
        : base("Always Be Casting guide###ABCGuide")
    {
        this.plugin = plugin;
        Size = new Vector2(800, 580);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560, 380),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    /// <summary>Opens the guide, at <paramref name="at"/> if given (else where it was).</summary>
    public void Show(GuidePage? at = null)
    {
        if (at is { } wanted) {
            page = wanted;
        }

        IsOpen = true;
        BringToFront();
    }

    /// <summary>A ? in a window's title bar that opens the guide at <paramref name="at"/>.</summary>
    internal static TitleBarButton OpenButton(Plugin plugin, GuidePage at, string tooltip) => new()
    {
        Icon = FontAwesomeIcon.QuestionCircle,
        IconOffset = new Vector2(1.5f, 1),
        Click = _ => plugin.OpenGuide(at),
        ShowTooltip = () => {
            using var tip = ImRaii.Tooltip();
            ImGui.TextUnformatted(tooltip);
        },
    };

    /// <summary>Once closed, it no longer opens by itself.</summary>
    public override void OnClose()
    {
        if (!plugin.Configuration.GuideShown) {
            plugin.Configuration.GuideShown = true;
            plugin.Configuration.Save();
        }
    }

    public override void Draw()
    {
        var scale = Widgets.Scale;
        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        using (var list = ImRaii.Child("##pages", new Vector2(180 * scale, -footer), true)) {
            if (list) {
                for (var i = 0; i < Titles.Length; i++) {
                    if (ImGui.Selectable($"{i + 1}. {Titles[i]}", (int)page == i)) {
                        page = (GuidePage)i;
                    }
                }
            }
        }

        ImGui.SameLine();
        using (var content = ImRaii.Child("##page", new Vector2(0, -footer), false)) {
            if (content) {
                if (shownPage != page) {
                    ImGui.SetScrollY(0);
                    shownPage = page;
                }

                DrawPage();
            }
        }

        ImGui.Separator();
        var index = (int)page;
        using (ImRaii.Disabled(index == 0)) {
            if (ImGui.Button("Back")) {
                page = (GuidePage)(index - 1);
            }
        }

        ImGui.SameLine();
        if (index < Titles.Length - 1) {
            if (ImGui.Button("Next")) {
                page = (GuidePage)(index + 1);
            }
        }
        else if (ImGui.Button("Done")) {
            IsOpen = false;
        }

        ImGui.SameLine();
        ImGui.TextDisabled($"Page {index + 1} of {Titles.Length}. {plugin.CommandName} help opens this guide again.");
    }

    private void DrawPage()
    {
        switch (page) {
            case GuidePage.Welcome:
                Welcome();
                break;
            case GuidePage.LateGcds:
                LateGcds();
                break;
            case GuidePage.Lag:
                Lag();
                break;
            case GuidePage.Overlay:
                Overlay();
                break;
            case GuidePage.Report:
                Report();
                break;
            case GuidePage.Timeline:
                Timeline();
                break;
            default:
                Commands();
                break;
        }
    }

    private void Welcome()
    {
        var command = plugin.CommandName;
        Heading("Welcome to Always Be Casting");
        Paragraph("It measures the time you lose between your GCDs, the gaps where you weren't casting: in every fight " +
            "in a duty (not PvP), and at training dummies.");
        Bullet("During a fight, the overlay shows your last late GCD and counters of the time lost.");
        Bullet("After each fight, a report lists every late GCD, and a line in the chat log links to it ([Report]). " +
            $"Type {command} for the reports at any time.");
        Bullet("It only reads the game: nothing it does changes what you do or what is sent to the server.");
        ImGui.Spacing();
        Paragraph($"This guide shows how to read the numbers. It opens once by itself; {command} help, or the ? at the top " +
            "of the report and the settings, brings it back. Next: when a GCD is late.");
    }

    private void LateGcds()
    {
        var m = plugin.Configuration.Misses;
        Heading("When a GCD is late");
        Paragraph("After a GCD, the next one can go when its recast ends (after a hardcast longer than the recast, when the " +
            "cast and the 0.1s caster tax end). The GCD delay is how much later than that the next GCD came.");
        Paragraph($"A GCD is late when its delay is over your margin. Yours: tanks {m.TankMs} ms, healers {m.HealerMs} ms, " +
            $"melee {m.MeleeMs} ms, physical ranged {m.PhysicalRangedMs} ms, magical ranged {m.MagicalRangedMs} ms (the " +
            "settings, Late GCDs tab). The report's Filters can try another margin for one look.");
        Paragraph("Time you couldn't act isn't counted: no target, stunned, dead, a cutscene, a limit break. A gap stops " +
            "there (late if the GCD had been ready), and after it you have half a second to target and start a GCD.");

        Heading("What came between");
        Bullet("Pure: two GCDs with nothing between.");
        Bullet("Single, double, multi: one, two, or three or more oGCDs woven between.");
        Bullet("Over weaving: more oGCDs than fit before the next GCD even with no lag. That follows the GCD's real cast " +
            "and each animation lock: after a hardcast one oGCD may already be too many, after Swiftcast two fit.");
    }

    private void Lag()
    {
        Heading("Lag");
        Paragraph("Every action waits for the server's answer, and the game holds you in its animation lock until the " +
            "answer comes. The plugin measures how long, for each action: that's lag. The report splits each late GCD's " +
            "delay:");
        Bullet("Total GCD Delay: the whole delay, lag included.");
        Bullet("Lag: the part of it spent waiting on the server.");
        Bullet("Player GCD Delay: the rest, your part.");

        Heading("Late only because of lag");
        Paragraph("A GCD is late only because of lag (its Total GCD Delay in blue, with the Wifi icon in Info) when without " +
            "its lag it would be within your margin, and you acted in time:");
        Bullet("each action within your margin of when you could;");
        Bullet("or, when you waited for the GCD (Waiting CD), early enough that your weave, with its animation lock and " +
            "the row's average lag, still fit before the GCD was ready.");
        Paragraph("If not, hover the Total GCD Delay: it says where you could have acted sooner. The two example rows in " +
            "The report show both cases.");
        Paragraph("The overlay can leave GCDs late only because of lag out of its counts, and lag out of its times " +
            "(the settings, Overlay tab).");
    }

    private void Overlay()
    {
        Heading("The overlay");
        Paragraph("It shows during fights, in duties and at training dummies:");
        Bullet("your last late GCD, like a row of the report;");
        Bullet("counters per weave category: the time lost and how many, such as Double 1.84s (5).");
        Paragraph("While the settings are open it shows a preview: drag it where you want it, then lock it so clicks go " +
            "through it. Between pulls in a duty, and for a while after the duty, it has a Report button to the last " +
            "fight's report.");
        ImGui.Spacing();
        if (ImGui.Button("Open the settings")) {
            plugin.OpenSettings();
        }
    }

    private void Report()
    {
        Heading("The report");
        Paragraph($"{plugin.CommandName} opens it. On the left, your duties: the last {Reports.ReportStore.RecentLimit}, " +
            "and the ones you save, each with its fights and an overview. On the right, the fight:");
        Bullet("the header: the duty, the fight, your job, level and GCD, the date, and the time lost: in total, yours, " +
            "and the lag;");
        Bullet("Summary: the time lost per weave category, and the time you couldn't act or were out of range;");
        Bullet("Filters: another margin, the least player delay or lag to show, and delay types or flags to hide;");
        Bullet("a row per late GCD. Click a column's header to sort by it; hover anything for details.");

        Heading("An example");
        Paragraph("Two rows as the report shows them, at a 50 ms margin. Hover the values; click a row for its timeline.");
        ExampleTable();
        Paragraph("The first was late only because of lag: Fight or Flight's and Requiescat's answers took 370 and " +
            "220 ms, and you acted right away each time. The second was yours: Spirits Within came 520 ms after you could " +
            "act, too late to fit before the GCD was ready.");

        Heading("Colours");
        using (var table = ImRaii.Table("##colours", 2, ImGuiTableFlags.SizingFixedFit)) {
            if (table) {
                ImGui.TableSetupColumn("sample");
                ImGui.TableSetupColumn("meaning", ImGuiTableColumnFlags.WidthStretch);
                Sample("0.19s", null, "Total GCD Delay: late.");
                Sample("0.07s", Widgets.LagColor, "Total GCD Delay: late only because of lag.");
                Sample("0.02s", null, "Not late: a row listed only for a flag, such as out of range.", disabled: true);
                Sample("0.30s", ImGuiColors.DalamudYellow, "Player GCD Delay: 5 to 10 times your margin.");
                Sample("0.60s", ImGuiColors.DalamudRed, "Player GCD Delay: over 10 times your margin.");
                Sample("0.12s", ImGuiColors.DalamudYellow,
                    "Lag, when the server's lag (the average for the row's actions) is 50 to 150 ms.");
                Sample("0.05s", ImGuiColors.DalamudRed, "Lag, when the server's lag is over 150 ms, as in the first example.");
            }
        }

        Heading("Info icons");
        using (var table = ImRaii.Table("##flags", 3, ImGuiTableFlags.SizingFixedFit)) {
            if (table) {
                ImGui.TableSetupColumn("icon");
                ImGui.TableSetupColumn("name");
                ImGui.TableSetupColumn("meaning", ImGuiTableColumnFlags.WidthStretch);
                foreach (var kind in GapView.FlagKinds) {
                    if (kind.Flag == GapFlags.TimerRestart && !Plugin.IsTestingBuild) {
                        continue;
                    }

                    FlagRow(kind);
                }

                FlagRow(GapView.OverWeavingKind);
            }
        }
    }

    private void Timeline()
    {
        var scale = Widgets.Scale;
        Heading("The timeline");
        Paragraph("Click a row of the report to open its timeline under it. The bar shows what you were doing from the " +
            "first GCD to the next, each action's icon over its stretch and the times in milliseconds under it. Hover " +
            "any part for how long it took and why.");

        Heading("The second example's timeline");
        ImGui.Spacing();
        var origin = ImGui.GetCursorScreenPos();
        var width = Math.Max(200 * scale, ImGui.GetContentRegionAvail().X);
        var height = TimelineView.Draw(slow, plugin.Data, Margin, origin, width, Margin);
        ImGui.Dummy(new Vector2(width, height));
        Paragraph("Circle of Scorn went right after Fast Blade's lock and lag. Then the grey Waiting CD: free to act, the " +
            "GCD not ready yet. Spirits Within came 520 ms into it, so its lock and lag ran past the GCD ready, and Riot " +
            "Blade came 190 ms late. Hover the Waiting CD to see why that's yours.");

        Heading("Colours");
        using var table = ImRaii.Table("##inks", 3, ImGuiTableFlags.SizingFixedFit);
        if (!table) {
            return;
        }

        ImGui.TableSetupColumn("swatch");
        ImGui.TableSetupColumn("name");
        ImGui.TableSetupColumn("meaning", ImGuiTableColumnFlags.WidthStretch);
        var size = new Vector2(28 * scale, ImGui.GetTextLineHeight());
        foreach (var (ink, meaning) in Inks) {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var min = ImGui.GetCursorScreenPos();
            TimelineView.Swatch(ImGui.GetWindowDrawList(), ink, min + new Vector2(0, 2 * scale), min + size - new Vector2(0, 2 * scale), scale);
            ImGui.Dummy(size);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(TimelinePalette.Name(ink));
            ImGui.TableNextColumn();
            Wrapped(meaning);
        }
    }

    private void Commands()
    {
        var command = plugin.CommandName;
        Heading("Commands");
        Bullet(command == "/abc" ? "/abc (or /alwaysbecasting): the reports." : $"{command}: the reports.");
        Bullet($"{command} settings: the settings.");
        Bullet($"{command} help: this guide.");
#if TESTING
        Bullet($"{command} debug: what the plugin reads (testing builds).");
#endif

        Heading("Settings");
        Bullet("Overlay: what it shows, the lag options, how long it stays after a duty, lock, size and background.");
        Bullet("Late GCDs: your margin per role.");
        Bullet("Reports: the summary in the chat log after each fight, and opening the report when a fight ends.");
        ImGui.Spacing();
        if (ImGui.Button("Open the settings")) {
            plugin.OpenSettings();
        }

        ImGui.SameLine();
        if (ImGui.Button("Open the reports")) {
            plugin.OpenReports();
        }
    }

    /// <summary>The two example rows, drawn as the report draws its rows; a click opens a row's timeline.</summary>
    private void ExampleTable()
    {
        const int Columns = 7;
        var data = plugin.Data;
        var iconSize = 30 * Widgets.Scale;
        var rowHeight = GapView.ActionsHeight(iconSize);
        const ImGuiTableFlags Flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit
            | ImGuiTableFlags.PadOuterX;
        using var table = ImRaii.Table("##example", Columns, Flags);
        if (!table) {
            return;
        }

        ImGui.TableSetupColumn("Time");
        ImGui.TableSetupColumn("Total GCD Delay");
        ImGui.TableSetupColumn("Player GCD Delay");
        ImGui.TableSetupColumn("Lag");
        ImGui.TableSetupColumn("Info");
        ImGui.TableSetupColumn("Total");
        ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();

        var openColor = ImGui.GetColorU32(ImGuiCol.Header, 0.5f);
        GapRecord[] rows = [lagOnly, slow];
        for (var i = 0; i < rows.Length; i++) {
            var gap = rows[i];
            using var id = ImRaii.PushId(i);
            var open = openExamples.Contains(i);
            ImGui.TableNextRow();
            if (open) {
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, openColor);
            }

            ImGui.TableNextColumn();
            if (ReportWindow.RowToggle(gap, open, rowHeight) && !openExamples.Remove(i)) {
                openExamples.Add(i);
            }

            ImGui.TableNextColumn();
            GapView.TotalDelay(gap, data, Margin, Margin);
            ImGui.TableNextColumn();
            GapView.PlayerDelay(gap, Margin, Margin);
            ImGui.TableNextColumn();
            GapView.Lag(gap);
            ImGui.TableNextColumn();
            GapView.Flags(gap, data, Margin, stepMargin: Margin);
            ImGui.TableNextColumn();
            GapView.Total(gap);
            ImGui.TableNextColumn();
            GapView.Actions(gap, data, iconSize);

            if (open) {
                ImGui.TableNextRow();
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, openColor);
                ReportWindow.TimelineRow(gap, data, Margin, Margin, Columns);
            }
        }
    }

    private static void FlagRow(FlagKind kind)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        Widgets.Icon(kind.Icon, kind.Color);
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(kind.Name);
        ImGui.TableNextColumn();
        Wrapped(kind.Description);
    }

    /// <summary>A table row: a value in a colour (or greyed out, as the report greys it), then what that means.</summary>
    private static void Sample(string value, Vector4? color, string meaning, bool disabled = false)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        if (disabled) {
            ImGui.TextDisabled(value);
        }
        else {
            Widgets.Text(value, color);
        }

        ImGui.TableNextColumn();
        Wrapped(meaning);
    }

    private static void Heading(string text)
    {
        ImGui.Spacing();
        ImGui.TextColored(ImGuiColors.DalamudViolet, text);
        ImGui.Separator();
        ImGui.Spacing();
    }

    private static void Paragraph(string text)
    {
        Wrapped(text);
        ImGui.Spacing();
    }

    /// <summary>A bullet, with its text wrapped under itself.</summary>
    private static void Bullet(string text)
    {
        ImGui.Bullet();
        Wrapped(text);
    }

    /// <summary>Text wrapped at the edge of the window, or of the table cell.</summary>
    private static void Wrapped(string text)
    {
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }
}
