using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Configuration;
using AlwaysBeCasting.Reports;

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
        new("Duties tab", Duties),
        new("Fight Aware tab", FightAware),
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
        TextPage.Paragraph(
            "A GCD is late when you use it more than the margin after it was ready. Each role has its own margin: by " +
            $"default {MissSettings.DefaultTankMs} ms for tanks, melee and physical ranged, and " +
            $"{MissSettings.DefaultHealerMs} ms for healers and magical ranged.");
        TextPage.Paragraph(
            "The margins only change what is flagged as late: on the Overlay, and what the Report shows by default. " +
            "Every GCD is always recorded, whatever the margins. To see the GCDs under your margin, lower ",
            Name("Total GCD delay equal or above"),
            " in the Report's Filters.");
        TextPage.Paragraph("Changing a margin also changes the reports you already have.");
    }

    private static void Overlay()
    {
        TextPage.Bullet(Name("Show the overlay in duties"),
            ": the live numbers during fights, in the duties you tick for it (Duties tab). While the Settings are open, it " +
            "shows a preview you can move.");
        TextPage.Bullet(Name("Only during fights"),
            ": hides the Overlay between pulls. Otherwise it stays up for the whole duty, with the last fight's numbers.");
        TextPage.Bullet(Name("Mode"), ": ", Name("Detailed"),
            " shows your last late GCD and the time lost in each type of weave. ", Name("Simplified"),
            " shows the time lost in your last late GCD, big and animated, and the total.");
        TextPage.Bullet(Name("Look"), ": ", Name("Party list"),
            " has the game's font on a dark band, like your party list. ", Name("Plain"),
            " has Dalamud's font on a flat background.");
        TextPage.Bullet(Name("Size"), " and ", Name("Background"),
            ": how big the Overlay is, and how see-through its background is.");
        TextPage.Bullet(Name("Lock in place"), ": the Overlay can't be moved, and clicks go through it.");
        TextPage.Bullet(Name("The last late GCD"),
            ": when it was, the GCDs and the oGCDs between them, and the time you lost, with any lag in blue.");
        TextPage.Bullet(Name("Counters"),
            ": the time lost and how many late GCDs, for each type: Pure (nothing woven between two GCDs), Single, " +
            "Double and Multi (one, two, or three or more oGCDs woven), and Over weaving (more oGCDs than fit before " +
            "the next GCD).");
        TextPage.Bullet(Name("Total of all categories"), ": all the counters added up.");
        TextPage.Bullet(Name("Stay up as a summary"),
            ": after a duty, the Overlay stays up this long with the last fight's numbers and a button to its Report. " +
            "0 turns it off.");
        TextPage.Paragraph(
            "The Overlay's times are your part of each delay, without the lag. A GCD late only because of lag (it would " +
            "have been on time without it, and you used every action in time) isn't shown or counted. The Report shows " +
            "these in blue.");
        TextPage.Bullet(Name("Show your lag in the server info bar"),
            $": your average lag over the last {LagMeter.WindowSeconds:0} s, in the bar at the top right of the screen. " +
            "Umbra can show it on its toolbar. Left click it for the Report, right click for the Settings.");
        TextPage.Bullet(Name("Ignore the Duties tab"),
            ": measures your lag everywhere you use actions, not only in the duties with a tick there.");
    }

    private static void Reports()
    {
        TextPage.Bullet(Name("Summary in the chat log after each fight"),
            ": a line with the time lost and a link to the Report. Only you can see it.");
        TextPage.Bullet(Name("Open the report after each fight"), ": opens the Report window by itself.");
        TextPage.Paragraph(
            $"The reports of the last {ReportStore.RecentLimit} duties are kept. To keep one for good, use ",
            Name("Save duty"),
            " in the Report window.");
    }

    private static void Duties()
    {
        TextPage.Paragraph(
            "Choose, for each type of duty, whether you get a Report and whether the Overlay shows. Both are on everywhere " +
            "at first.");
        TextPage.Bullet(Name("Report"),
            ": keeps a report of each fight, with its line in the chat log. Without it, the Overlay's button still opens the " +
            "last fight's.");
        TextPage.Bullet(Name("Overlay"), ": the live numbers during the fights and, after the duty, their summary.");
        TextPage.Bullet(Name("Training dummies"), ": striking dummies outside duties.");
        TextPage.Bullet(Name("Regular Duty"),
            ": dungeons, normal and hard trials, normal raids, alliance raids, and ", Name("Other duties"),
            ": everything else, like guildhests, deep dungeons, variant and criterion dungeons (not savage), Eureka, " +
            "Bozja, Occult Crescent, treasure dungeons, quest battles and the Masked Carnivale.");
        TextPage.Bullet(Name("High-end Duty"),
            ": every savage raid (the older ones too), extreme and unreal trials, chaotic alliance raids, ultimate " +
            "raids, and ", Name("Other duties"), ": savage criterion dungeons.");
        TextPage.Paragraph("PvP is never tracked.");
    }

    private static void FightAware()
    {
        TextPage.Paragraph(
            "Follows the phases and mechanics of every ultimate and savage raid, so the time you couldn't attack or act " +
            "isn't counted as lost. The Report also shows the phase of each GCD (P1, P2...).");
        TextPage.Paragraph(
            "Every fight is on at first; hover its (?) to see what's taken into account. A change applies from the next " +
            "pull.");
        TextPage.Paragraph("In any other fight too:");
        TextPage.Bullet("An enemy you can't hurt doesn't count as something to attack.");
        TextPage.Bullet(
            "Time when any action would hurt you isn't measured: Pyretic, or the last second of a debuff like " +
            "Acceleration Bomb.");
    }

    private static void Delay()
    {
        TextPage.Paragraph(
            "Your next GCD is ready when the last one's recast ends (or its cast, when that's longer). The GCD delay is " +
            "the time from then until you use it. When the delay is more than your margin (Settings, Late GCDs tab), " +
            "the GCD is late.");
        TextPage.Paragraph(
            "Time you couldn't act isn't counted: no enemy you can hurt, stunned, dead, a cutscene, or a mechanic like " +
            "Pyretic. When you can act again, you have a second to target and start your next GCD.");
    }

    private static void List()
    {
        TextPage.Paragraph(
            "Each entry is a duty: its name, then the date, your job and the time lost. Fights at a training dummy are " +
            "grouped by place. During a fight, the current one is at the top.");
        TextPage.Paragraph("A duty with several fights opens to show each one. The duty itself shows them all added up.");
        TextPage.Paragraph(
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
        TextPage.Paragraph("At the top of a report:");
        TextPage.Bullet(Name("Total time lost"), ": how late your late GCDs were, all added up.");
        TextPage.Bullet(Name("Player time lost"), ": the same without the lag: your part.");
        TextPage.Bullet(Name("Total lag time"), ": the part that was lag.");
        TextPage.Bullet("How many ", Name("late GCDs"), " there were.");
        TextPage.Paragraph("Green delays (an enemy's look-away, or a cleanse that couldn't wait) aren't counted.");
    }

    private static void Summary()
    {
        TextPage.Paragraph(
            "The time lost and the number of late GCDs for each type of GCD: Pure, Single, Double, Multi and Over " +
            "weaving. Hover a type to see what it means.");
        TextPage.Bullet(Name("Unable to act"), ": the time you couldn't act. It's never counted as lost.");
        TextPage.Bullet(Name("Out of range"),
            ": your part of the time lost when the game said your target was out of range or out of sight.");
    }

    private static void Filters()
    {
        TextPage.Bullet(Name("Total GCD delay equal or above"),
            ": starts at your margin. Lower it to see the GCDs that weren't late, or raise it to see only the worst. " +
            "The time lost at the top follows it. It goes back to your margin when you close the window.");
        TextPage.Bullet(Name("Player GCD delay equal or above"), " and ", Name("Lag equal or above"),
            ": show only the rows with at least this much. The time lost stays the same.");
        TextPage.Bullet(Name("GCD delay type"), " and ", Name("Info flags"), ": untick one to hide its rows. Untick ",
            Name("None"), " to see only the rows with a flag.");
        TextPage.Bullet(Name("Reset filters"), ": back to your margin, with every row shown.");
    }

    private static void Table()
    {
        TextPage.Paragraph("A row for each late GCD. Click a column's name to sort by it.");
        TextPage.Bullet(Name("Time"), ": when it was in the fight, with its phase in the fights of the Fight Aware tab.");
        TextPage.Bullet(Name("Total GCD Delay"),
            ": how late the GCD was. Blue when it was late only because of lag. Green when it isn't counted in the time " +
            "lost: an enemy's look-away went off, or you held it for a cleanse that couldn't wait.");
        TextPage.Bullet(Name("Player GCD Delay"),
            ": the delay without the lag. Yellow from 5 times your margin, red from 10 times.");
        TextPage.Bullet(Name("Lag"),
            ": how long your actions waited on the server, on average. Yellow from 50 ms, red over 150 ms.");
        TextPage.Bullet(Name("Info"),
            ": icons for what happened, like a look-away, out of range, a cancelled cast or over weaving. Hover one to " +
            "see what it means.");
        TextPage.Bullet(Name("Total"), ": the time between the two GCDs.");
        TextPage.Bullet(Name("Actions"),
            ": the GCDs (large) and the oGCDs between them (small). Hover one for its timing.");
        TextPage.Bullet(Name("Buffs"), ": what made your GCDs faster, like Swiftcast or haste.");
    }

    private static void Timeline()
    {
        TextPage.Paragraph(
            "Click a row to see what happened between its two GCDs: your casts, animation locks and lag, and when the " +
            "next GCD was ready. The colours are explained under it, and hovering any part shows its times.");
    }

    private static void Faq()
    {
        TextPage.Question("Why is a delay blue?",
            "It was late only because of lag: without the lag, it would have been within your margin, and you used " +
            "every action in time.");
        TextPage.Question("Why is a delay green?",
            "It isn't counted in the time lost, for one of two reasons. An enemy's look-away went off between those two " +
            "GCDs, and the delay was no more than one GCD plus your margin (some look-aways may not be caught). Or you held " +
            "the GCD to cleanse debuffs that kill quickly, like Throttle in The Epic of Alexander: no other GCD would have " +
            "fit before them, and you cleansed within a second.");
        TextPage.Question("I had lag. Why isn't my delay blue?",
            "Somewhere before that GCD, you waited longer than your margin when you could have acted. Hover the delay " +
            "to see where.");
        TextPage.Question("Why don't I see all my GCDs?",
            "Only the late ones are listed. Lower ",
            Name("Total GCD delay equal or above"),
            " in the Filters to see the others.");
        TextPage.Question("Why is a GCD listed that wasn't late?", "It was out of range: those are always listed.");
        TextPage.Question("Which fights get a report?",
            "Every fight in a duty (dungeons, trials, raids...) and at training dummies, but not PvP. The Settings' Duties " +
            "tab can turn them off for a type of duty. A dummy fight ends 10 seconds after your last action.");
        TextPage.Question("Does it check my rotation?",
            "No. It only measures the time between your GCDs; it doesn't know which skill was best.");
        TextPage.Question("Does it change anything in my game?",
            "No. It only reads what the game does. Nothing sent to or from the server is changed.");
    }
}
