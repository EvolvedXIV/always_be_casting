using AlwaysBeCasting.Configuration;
using AlwaysBeCasting.Reports;
using Dalamud.Bindings.ImGui;

namespace AlwaysBeCasting.Windows;

/// <summary>
/// The texts of the settings' and the report's guides. The user reviews every text players see before a release: keep
/// them short and plain, about what a player sees and does.
/// </summary>
internal static class Guides
{
    public static GuideWindow Settings() => new("Always Be Casting: Settings guide", "ABCSettingsGuide",
    [
        new("Margins (Late GCDs tab)", Margins, Open: true),
        new("Overlay tab", Overlay),
        new("Reports tab", Reports),
    ]);

    public static GuideWindow Report() => new("Always Be Casting: Report guide", "ABCReportGuide",
    [
        new("GCD delay", Delay, Open: true),
        new("The list of duties", List),
        new("Time lost", TimeLost),
        new("Summary", Summary),
        new("Filters", Filters),
        new("The table", Table),
        new("The timeline", Timeline),
        new("FAQ", Faq),
    ]);

    private static Span Name(string text) => Span.Name(text);

    private static void Margins()
    {
        Paragraph.Draw(
            "A GCD is late when you use it more than the margin after it was ready. Each role has its own margin: by " +
            $"default {MissSettings.DefaultTankMs} ms for tanks, melee and physical ranged, and " +
            $"{MissSettings.DefaultHealerMs} ms for healers and magical ranged.");
        Paragraph.Draw(
            "The margins only change what is flagged as late: on the Overlay, and what the Report shows by default. " +
            "Every GCD is always recorded, whatever the margins. To see the GCDs under your margin, lower ",
            Name("Total GCD delay equal or above"),
            " in the Report's Filters.");
        Paragraph.Draw("Changing a margin also changes the reports you already have.");
    }

    private static void Overlay()
    {
        Paragraph.Bullet(Name("Show the overlay in duties"),
            ": the live numbers during fights, in duties and at training dummies. While the Settings are open, it " +
            "shows a preview you can move.");
        Paragraph.Bullet(Name("The last late GCD"), ": your most recent late GCD, shown like a row of the Report.");
        Paragraph.Bullet(Name("Counters"),
            ": the time lost and how many late GCDs, for each type: Pure (nothing woven between two GCDs), Single, " +
            "Double and Multi (one, two, or three or more oGCDs woven), and Over weaving (more oGCDs than fit before " +
            "the next GCD).");
        Paragraph.Bullet(Name("Total of all categories"), ": all the counters added up.");
        Paragraph.Bullet(Name("Only during fights"),
            ": hides the Overlay between pulls. Otherwise it stays up for the whole duty, with the last fight's numbers.");
        Paragraph.Bullet(Name("Don't count GCDs late only because of lag"), ": they add nothing to the counters.");
        Paragraph.Bullet(Name("Leave lag out of the times"), ": the times count only your part of each delay.");
        Paragraph.Bullet(Name("Stay up as a summary"),
            ": after a duty, the Overlay stays up this long with the last fight's numbers and a button to its Report. " +
            "0 turns it off.");
        Paragraph.Bullet(Name("Lock in place"), ": the Overlay can't be moved, and clicks go through it.");
        Paragraph.Bullet(Name("Size"), " and ", Name("Background"),
            ": how big the Overlay is, and how see-through its background is.");
        ImGui.Spacing();
        Paragraph.Draw(
            "A GCD is late only because of lag when it would have been on time without the lag, and you used every " +
            "action in time. The Report shows these in blue.");
    }

    private static void Reports()
    {
        Paragraph.Bullet(Name("Summary in the chat log after each fight"),
            ": a line with the time lost and a link to the Report. Only you can see it.");
        Paragraph.Bullet(Name("Open the report after each fight"), ": opens the Report window by itself.");
        ImGui.Spacing();
        Paragraph.Draw(
            $"The reports of the last {ReportStore.RecentLimit} duties are kept. To keep one for good, use ",
            Name("Save duty"),
            " in the Report window.");
    }

    private static void Delay()
    {
        Paragraph.Draw(
            "Your next GCD is ready when the last one's recast ends (or its cast, when that's longer). The GCD delay is " +
            "the time from then until you use it. When the delay is more than your margin (Settings, Late GCDs tab), " +
            "the GCD is late.");
        Paragraph.Draw("Time you couldn't act isn't counted: no enemy to attack, stunned, dead, or a cutscene.");
    }

    private static void List()
    {
        Paragraph.Draw(
            "Each entry is a duty: its name, then the date, your job and the time lost. Fights at a training dummy are " +
            "grouped by place. During a fight, the current one is at the top.");
        Paragraph.Draw("A duty with several fights opens to show each one. The duty itself shows them all added up.");
        Paragraph.Draw(
            $"The last {ReportStore.RecentLimit} duties are kept. ",
            Name("Save duty"),
            " keeps one until you delete it. ",
            Name("Delete"),
            " and ",
            Name("Delete duty"),
            " work while you hold Ctrl.");
    }

    private static void TimeLost()
    {
        Paragraph.Draw("At the top of a report:");
        Paragraph.Bullet(Name("Total time lost"), ": how late your late GCDs were, all added up.");
        Paragraph.Bullet(Name("Player time lost"), ": the same without the lag: your part.");
        Paragraph.Bullet(Name("Total lag time"), ": the part that was lag.");
        Paragraph.Bullet("How many ", Name("late GCDs"), " there were.");
    }

    private static void Summary()
    {
        Paragraph.Draw(
            "The time lost and the number of late GCDs for each type of GCD: Pure, Single, Double, Multi and Over " +
            "weaving. Hover a type to see what it means.");
        Paragraph.Bullet(Name("Unable to act"), ": the time you couldn't act. It's never counted as lost.");
        Paragraph.Bullet(Name("Out of range"),
            ": your part of the time lost when the game said your target was out of range or out of sight.");
    }

    private static void Filters()
    {
        Paragraph.Bullet(Name("Total GCD delay equal or above"),
            ": starts at your margin. Lower it to see the GCDs that weren't late, or raise it to see only the worst. " +
            "The time lost at the top follows it. It goes back to your margin when you close the window.");
        Paragraph.Bullet(Name("Player GCD delay equal or above"), " and ", Name("Lag equal or above"),
            ": show only the rows with at least this much. The time lost stays the same.");
        Paragraph.Bullet(Name("GCD delay type"), " and ", Name("Info flags"), ": untick one to hide its rows.");
        Paragraph.Bullet(Name("Reset filters"), ": back to your margin, with every row shown.");
    }

    private static void Table()
    {
        Paragraph.Draw("A row for each late GCD. Click a column's name to sort by it.");
        Paragraph.Bullet(Name("Time"), ": when it was in the fight.");
        Paragraph.Bullet(Name("Total GCD Delay"), ": how late the GCD was. Blue when it was late only because of lag.");
        Paragraph.Bullet(Name("Player GCD Delay"),
            ": the delay without the lag. Yellow from 5 times your margin, red from 10 times.");
        Paragraph.Bullet(Name("Lag"),
            ": how long your actions waited on the server, on average. Yellow from 50 ms, red over 150 ms.");
        Paragraph.Bullet(Name("Info"),
            ": icons for what happened, like out of range, a cancelled cast or over weaving. Hover one to see what it " +
            "means.");
        Paragraph.Bullet(Name("Total"), ": the time between the two GCDs.");
        Paragraph.Bullet(Name("Actions"),
            ": the GCDs (large) and the oGCDs between them (small). Hover one for its timing.");
        Paragraph.Bullet(Name("Buffs"), ": what made your GCDs faster, like Swiftcast or haste.");
    }

    private static void Timeline()
    {
        Paragraph.Draw(
            "Click a row to see what happened between its two GCDs: your casts, animation locks and lag, and when the " +
            "next GCD was ready. The colours are explained under it, and hovering any part shows its times.");
    }

    private static void Faq()
    {
        GuideWindow.Question("Why is a delay blue?",
            "It was late only because of lag: without the lag, it would have been within your margin, and you used " +
            "every action in time.");
        GuideWindow.Question("I had lag. Why isn't my delay blue?",
            "Somewhere before that GCD, you waited longer than your margin when you could have acted. Hover the delay " +
            "to see where.");
        GuideWindow.Question("Why don't I see all my GCDs?",
            "Only the late ones are listed. Lower ",
            Name("Total GCD delay equal or above"),
            " in the Filters to see the others.");
        GuideWindow.Question("Why is a GCD listed that wasn't late?", "It was out of range: those are always listed.");
        GuideWindow.Question("Which fights get a report?",
            "Every fight in a duty (dungeons, trials, raids...) and at training dummies, but not PvP. A dummy fight " +
            "ends 10 seconds after your last action.");
        GuideWindow.Question("Does it check my rotation?",
            "No. It only measures the time between your GCDs; it doesn't know which skill was best.");
        GuideWindow.Question("Does it change anything in my game?",
            "No. It only reads what the game does. Nothing sent to or from the server is changed.");
    }
}
