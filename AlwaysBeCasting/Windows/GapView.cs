using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;

namespace AlwaysBeCasting.Windows;

/// <summary>How a gap is drawn, in the report's table and on the overlay.</summary>
internal static class GapView
{
    /// <summary>What "couldn't act" covers, for tooltips.</summary>
    private const string CouldNotAct = "no target, stunned, cutscene, limit break, or a mechanic like Pyretic";

    private static readonly Vector4 CancelledTint = new(1, 1, 1, 0.4f);
    private static readonly Vector4 MissingIcon = new(0.3f, 0.3f, 0.3f, 1f);

    /// <summary>
    /// The Info column's flags, as the report's filters show them: the icon and colour <see cref="Flags"/> draws (a
    /// cancelled cast's is yellow when the fight cancelled it; downtime has an hourglass for each case).
    /// </summary>
    public static readonly FlagKind[] FlagKinds =
    [
        new(GapFlags.LookAway, FontAwesomeIcon.EyeSlash, Widgets.ForgivenColor, "Look away",
            "An enemy's look-away went off between the GCDs. When the delay is within a GCD plus your margin, it's green " +
            "and isn't counted in the time lost."),
        new(GapFlags.Cleanse, FontAwesomeIcon.HandSparkles, Widgets.ForgivenColor, "Cleanse",
            "The GCD was a cleanse for debuffs that kill quickly and had just landed. When no other GCD would have fit " +
            "before them, it's green and isn't counted in the time lost."),
        new(GapFlags.OutOfRange, FontAwesomeIcon.RulerHorizontal, ImGuiColors.DalamudOrange, "Out of range",
            "The game refused an action, or cancelled a cast, for range or line of sight."),
        new(GapFlags.LagOnly, FontAwesomeIcon.Wifi, Widgets.LagColor, "Server lag",
            "Late only because of lag: without its lag, the GCD would be within the margin, and you acted in time."),
        new(GapFlags.CancelledCast, FontAwesomeIcon.Ban, ImGuiColors.DalamudRed, "Cancelled cast",
            "A cast was cancelled: by you (red), or by the fight (yellow)."),
        new(GapFlags.RefusedAction, FontAwesomeIcon.Undo, ImGuiColors.DalamudRed, "Refused action",
            "The server refused an action: it didn't happen, and the game took it back."),
        new(GapFlags.Downtime, FontAwesomeIcon.HourglassHalf, Widgets.IdleColor, "Downtime",
            "Idle before downtime, slow after it, or idle between two."),
        new(GapFlags.TimerRestart, FontAwesomeIcon.History, ImGuiColors.HealerGreen, "GCD timer restart",
            "The server restarted the GCD timer (the debug window's option)."),
    ];

    /// <summary>The flag's icon and colour.</summary>
    public static FlagKind Kind(GapFlags flag) => Array.Find(FlagKinds, k => k.Flag == flag);

    /// <summary>The over weaving flag (a weave category rather than a <see cref="GapFlags"/>).</summary>
    public static readonly FlagKind OverWeavingKind = new(GapFlags.None, FontAwesomeIcon.LayerGroup, Widgets.OverWeavingColor,
        "Over weaving", Categories.Description(WeaveCategory.OverWeaving));

    /// <summary>
    /// The gap's actions, like XIVAnalysis draws them: the GCDs full size, the oGCDs between them smaller and raised.
    /// A cancelled cast is faded and crossed out. Hover an icon for its name and timing.
    /// </summary>
    public static void Actions(GapRecord gap, GameData data, float size)
    {
        var small = size * 0.72f;
        var spacing = 3 * Widgets.Scale;
        var width = gap.Actions.Sum(a => a.Gcd ? size : small) + spacing * (gap.Actions.Count - 1);

        var start = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(width, ActionsHeight(size)));
        var drawList = ImGui.GetWindowDrawList();

        var x = start.X;
        foreach (var action in gap.Actions) {
            var side = action.Gcd ? size : small;
            var min = new Vector2(x, action.Gcd ? start.Y + Raise(size) : start.Y);
            var max = min + new Vector2(side, side);
            ActionIcon(drawList, action, data, min, max);
            if (ImGui.IsMouseHoveringRect(min, max)) {
                ActionTooltip(gap, action, data);
            }

            x += side + spacing;
        }
    }

    /// <summary>The height <see cref="Actions"/> takes for icons of <paramref name="size"/>.</summary>
    public static float ActionsHeight(float size) => size + Raise(size);

    /// <summary>How much higher the oGCDs are drawn than the GCDs.</summary>
    private static float Raise(float size) => size * 0.3f;

    /// <summary>
    /// An action's icon; a cancelled cast's faded and crossed out: in red when the player cancelled it, in yellow when
    /// the fight did, with the Stun status's icon in the corner when it forced the player: a knockback, draw-in,
    /// interrupt or stun.
    /// </summary>
    public static void ActionIcon(
        ImDrawListPtr drawList, ActionRecord action, GameData data, Vector2 min, Vector2 max, float opacity = 1)
    {
        var info = data.Action(action.Kind, action.Id);
        if (info.Icon != 0) {
            var wrap = Service.TextureProvider.GetFromGameIcon(new GameIconLookup(info.Icon)).GetWrapOrEmpty();
            var tint = ImGui.GetColorU32((action.Cancelled ? CancelledTint : Vector4.One) * new Vector4(1, 1, 1, opacity));
            drawList.AddImage(wrap.Handle, min, max, Vector2.Zero, Vector2.One, tint);
        }
        else {
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(MissingIcon));
        }

        if (!action.Cancelled) {
            return;
        }

        var crossColor = action.CancelledByFight ? ImGuiColors.DalamudYellow : ImGuiColors.DalamudRed;
        var cross = ImGui.GetColorU32(crossColor with { W = crossColor.W * opacity });
        drawList.AddLine(min, max, cross, 2 * Widgets.Scale);
        drawList.AddLine(new Vector2(min.X, max.Y), new Vector2(max.X, min.Y), cross, 2 * Widgets.Scale);

        // Forced by the fight: the Stun status's icon (3:4), small, in the bottom right corner.
        if (action.CancelledByFight
            && action.CancelCause is CancelCause.Knockback or CancelCause.DrawIn or CancelCause.Interrupt or CancelCause.Stun
            && data.Status(GameData.StunStatus).Icon is var stunIcon and not 0) {
            var height = (max.Y - min.Y) * 0.55f;
            var badgeMin = new Vector2(max.X - height * 0.75f, max.Y - height);
            var wrap = Service.TextureProvider.GetFromGameIcon(new GameIconLookup(stunIcon)).GetWrapOrEmpty();
            drawList.AddImage(wrap.Handle, badgeMin, max, Vector2.Zero, Vector2.One, ImGui.GetColorU32(new Vector4(1, 1, 1, opacity)));
        }
    }

    /// <summary>What cancelled a cast, in words: "knocked back", "stunned"...; null when the player did.</summary>
    public static string? CauseText(CancelCause cause) => cause switch
    {
        CancelCause.Knockback => "knocked back",
        CancelCause.DrawIn => "drawn in",
        CancelCause.Interrupt => "interrupted",
        CancelCause.Stun => "stunned",
        CancelCause.Downtime => "downtime (the target went away)",
        CancelCause.TargetDied => "the target died",
        CancelCause.TargetLeft => "the target went away",
        _ => null,
    };

    /// <summary>Why a GCD that channels (<see cref="ActionRecord.ChannelTime"/>) has a cast, for the player.</summary>
    public const string ChannelText = "It counts as a cast for as long as its buff was on you.";

    /// <summary>What <see cref="ActionRecord.CastByServerOnly"/> is, for the player.</summary>
    public const string ServerCastText = "You saw an instant, but the buff for it had just run out: the server cast it.";

    /// <summary>
    /// An action's name, then everything seen of it from the press on (<see cref="ActionTrace"/>), each moment to the
    /// millisecond. "Server answered" is the round trip of the request sent at the use, never the cast.
    /// </summary>
    public static void ActionTooltip(GapRecord gap, ActionRecord action, GameData data)
    {
        using var tooltip = ImRaii.Tooltip();
        ImGui.TextUnformatted(data.Action(action.Kind, action.Id).Name);
        var kind = action.RejectedAt is not null ? "Refused by the server"
            : action.Cancelled ? CauseText(action.CancelCause) is { } cause ? $"Cast cancelled: {cause}" : "Cast cancelled"
            : action.Gcd ? "GCD" : "oGCD";
        ImGui.TextDisabled($"{kind}, {Widgets.ClockMs(action.Time)} (+{Widgets.Seconds(action.Time - gap.Time)})");
        if (AnswerText(action) is { } answer) {
            ImGui.TextUnformatted(answer);
        }

        ImGui.Spacing();
        using (var table = ImRaii.Table("##trace", 2, ImGuiTableFlags.SizingFixedFit)) {
            if (table) {
                foreach (var moment in ActionTrace.Of(action)) {
                    if (TraceText(action, moment) is not { } text) {
                        continue;
                    }

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextDisabled(Widgets.ClockMs(moment.Time));
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(text);
                }
            }
        }

        if (action.CastByServerOnly) {
            ImGui.TextDisabled(ServerCastText);
        }

        // Reports from before 0.1.2.0 kept only how long after its end a cast was answered.
        if (action is { CastTime: > 0, AnsweredAt: null, Response: { } response, Cancelled: false }) {
            ImGui.TextDisabled($"The cast's result came {Ms(response)} after the cast bar ended.");
        }
    }

    /// <summary>
    /// The round trip of the request the game sent when the action was used: "Server answered in 45 ms". For an
    /// instant action the reply is its result; for a cast, the server's message that the cast started. Null for a
    /// cancelled cast with no such message, and for a cast whose start message wasn't seen but whose result was (the
    /// trace shows it).
    /// </summary>
    public static string? AnswerText(ActionRecord action)
    {
        if (action.RejectedAt is not null) {
            return action.RoundTrip is { } refused ? $"Refused by the server, {Ms(refused)} after the use" : "Refused by the server";
        }

        if (action.RoundTrip is { } roundTrip) {
            return $"Server answered in {Ms(roundTrip)}";
        }

        if (action.Cancelled || (action.CastTime > 0 && (action.AnsweredAt is not null || action.Response is not null))) {
            return null;
        }

        return "No answer from the server was seen";
    }

    /// <summary>One line of the trace, or null when the line before already says it.</summary>
    private static string? TraceText(ActionRecord action, TraceEvent moment)
    {
        var sinceUse = moment.Time - action.Time;
        switch (moment.Kind) {
            case TraceKind.Pressed:
                var wait = action.Time - moment.Time;
                return action.Press switch
                {
                    PressKind.Queued => $"Pressed: waited {Ms(wait)} in the queue",
                    PressKind.Placed => $"Pressed, then placed {Widgets.Seconds(wait)} later",
                    _ => wait >= 0.0005 ? $"Pressed: used {Ms(wait)} later" : null,
                };
            case TraceKind.Used:
                var pressedNow = action is { Press: PressKind.Direct, PressedAt: { } pressed } && action.Time - pressed < 0.0005;
                var used = pressedNow ? "Pressed and used" : "Used";
                return action is { CastTime: > 0, CastByServerOnly: false }
                    ? $"{used}: the {Widgets.Seconds(action.CastTime)} cast starts, the request goes to the server"
                    : $"{used}: the request goes to the server";
            case TraceKind.CastConfirmed:
                return action.CastByServerOnly
                    ? $"The server replied that it's a {Widgets.Seconds(action.CastTime)} cast ({Ms(sinceUse)} round trip)"
                    : $"The server replied that the cast started ({Ms(sinceUse)} round trip)";
            case TraceKind.Answered:
                var lockText = action.Lock is { } animationLock ? $", animation lock {Ms(animationLock)}" : "";
                if (action.CastTime <= 0) {
                    return $"The server answered ({Ms(sinceUse)} round trip){lockText}";
                }

                var afterCast = moment.Time - action.WaitStart;
                return (action.CastByServerOnly ? $"The cast's result came, {Ms(sinceUse)} after the use"
                    : afterCast >= 0
                    ? $"The cast's result came, {Ms(afterCast)} after the cast bar ended"
                    : $"The cast's result came, {Ms(-afterCast)} before the cast bar ended") + lockText;
            case TraceKind.CastEnded:
                return "The cast bar ended";
            case TraceKind.Cancelled:
                return CauseText(action.CancelCause) is { } cause ? $"The cast was cancelled: {cause}" : "The cast was cancelled";
            case TraceKind.ServerCancelled:
                return "The server cancelled the cast";
            case TraceKind.Rejected:
                return $"The server refused it ({Ms(sinceUse)} after the use): it didn't happen";
            case TraceKind.Unlocked:
                return action.LagEffect is { } lag && lag >= 0.0005
                    ? $"Free to act: the lock ran {Ms(lag)} past its {Ms(action.LockOrDefault)}, waiting on the server"
                    : $"Free to act, after the {Ms(action.LockOrDefault)} lock";
            case TraceKind.ChannelEnded:
                return $"It ended, {Widgets.Seconds(sinceUse)} after the use";
            default:
                return null;
        }
    }

    private static string Ms(double seconds) => Widgets.Milliseconds(seconds);

    /// <summary>
    /// The statuses that changed the cast or recast of the row's GCDs (Swiftcast, Lightspeed, Presence of Mind...), as
    /// their icons. Hover one for what it did to which GCD. Nothing when there's none.
    /// </summary>
    public static void Buffs(GapRecord gap, GameData data, float height)
    {
        var buffs = new List<(uint Status, List<ActionRecord> On)>();
        foreach (var action in gap.Actions) {
            foreach (var id in action.Buffs ?? []) {
                var index = buffs.FindIndex(b => b.Status == id);
                if (index < 0) {
                    buffs.Add((id, [action]));
                }
                else if (!buffs[index].On.Contains(action)) {
                    buffs[index].On.Add(action);
                }
            }
        }

        if (buffs.Count == 0) {
            return;
        }

        // Status icons are 3:4.
        var width = height * 0.75f;
        var spacing = 3 * Widgets.Scale;
        var start = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(buffs.Count * (width + spacing) - spacing, height));
        var drawList = ImGui.GetWindowDrawList();
        for (var i = 0; i < buffs.Count; i++) {
            var (id, on) = buffs[i];
            var info = data.Status(id);
            var min = start + new Vector2(i * (width + spacing), 0);
            var max = min + new Vector2(width, height);
            if (info.Icon != 0) {
                var wrap = Service.TextureProvider.GetFromGameIcon(new GameIconLookup(info.Icon)).GetWrapOrEmpty();
                drawList.AddImage(wrap.Handle, min, max);
            }
            else {
                drawList.AddRectFilled(min, max, ImGui.GetColorU32(MissingIcon));
            }

            if (ImGui.IsMouseHoveringRect(min, max)) {
                using var tooltip = ImRaii.Tooltip();
                ImGui.TextUnformatted(info.Name);
                var haste = TimingBuffs.Haste.Contains(id);
                ImGui.TextDisabled(haste ? "Haste: shorter casts and recasts" : "Shorter or no cast");
                foreach (var action in on) {
                    var effect = haste
                        ? $"recast {Widgets.Seconds(action.Recast ?? 0)}" + (action.CastTime > 0 ? $", cast {Widgets.Seconds(action.CastTime)}" : "")
                        : action.CastTime > 0 ? $"cast {Widgets.Seconds(action.CastTime)}" : "instant";
                    ImGui.TextDisabled($"{data.Action(action.Kind, action.Id).Name}, {Widgets.ClockMs(action.Time)}: {effect}");
                }
            }
        }
    }

    /// <summary>
    /// "3.44s between GCDs" (or until or after downtime) and the gap's flags, on one line (the overlay's row: no look-aways
    /// or cleanses, the user's choice).
    /// </summary>
    public static void Info(GapRecord gap, GameData data, double margin)
    {
        ImGui.TextUnformatted(BetweenText(gap));
        Flags(gap, data, margin, sameLine: true, mechanics: false);
    }

    /// <summary>The gap's length in words: between two GCDs, or up to or from downtime.</summary>
    public static string BetweenText(GapRecord gap)
    {
        var between = Widgets.Seconds(gap.Between);
        return (gap.AfterDowntime, gap.BeforeDowntime) switch
        {
            (false, false) => $"{between} between GCDs",
            (false, true) => $"{between} until downtime",
            (true, false) => $"{between} after downtime",
            _ => $"{between} between downtimes",
        };
    }

    /// <summary>The time between the two GCDs, or up to or from downtime (the report's Total column).</summary>
    public static void Total(GapRecord gap)
    {
        ImGui.TextUnformatted(Widgets.Seconds(gap.Between));
        var between = Widgets.Seconds(gap.Between);
        var expected = Widgets.Seconds(gap.Expected);
        var text = (gap.AfterDowntime, gap.BeforeDowntime) switch
        {
            (false, false) => $"{between} between the two GCDs; the first one gives {expected}.",
            (false, true) => $"{between} from the GCD until you couldn't act ({CouldNotAct}); it gives {expected}" +
                (gap.CastNeeded >= 0.005 ? $", and the next needed {Widgets.Seconds(gap.CastNeeded)} to cast before then." : "."),
            (true, false) => $"{between} from when you could act again until the GCD. It may take {expected}: " +
                $"{Widgets.Seconds(gap.ReturnGrace)} to target and start, or what was left of the recast.",
            _ => $"{between} between two downtimes, with no GCD.",
        };
        Widgets.Tooltip(RestartText(gap, "after the first GCD") is { } restart ? text + "\n" + restart : text);
    }

    /// <summary>
    /// The server restarted the GCD timer after the leading GCD (Hyosho Ranryu's, when it answers): when, and how much
    /// later the GCD was ready (in <see cref="GapRecord.Expected"/>: waiting for the GCD, not delay). Null when it didn't.
    /// </summary>
    /// <param name="after">What the time counts from, if not the timeline's start.</param>
    public static string? RestartText(GapRecord gap, string? after = null)
    {
        if (!gap.TimerRestarted) {
            return null;
        }

        var at = Widgets.Milliseconds(gap.RecastRestart ?? gap.RecastLag);
        return $"GCD timer restarted by the server at {at}{(after is null ? "" : " " + after)}, so the GCD was ready " +
            $"{Widgets.Milliseconds(gap.RecastLag)} later.";
    }

    /// <summary>
    /// Icons for what else happened in the gap, on one line: a look-away, a cleanse, out of range, a cancelled cast, late
    /// only because of lag, over weaving, idle before or slow after downtime. Nothing when there's none.
    /// </summary>
    /// <param name="timerRestart">Also flag a GCD timer the server restarted (the debug window's option).</param>
    /// <param name="stepMargin">The margin from the settings, for late only because of lag (the margin when null).</param>
    /// <param name="mechanics">Flag what the fight explains: look-aways and cleanses (not on the overlay).</param>
    public static void Flags(
        GapRecord gap, GameData data, double margin, bool sameLine = false, bool timerRestart = false, double? stepMargin = null,
        bool mechanics = true)
    {
        var first = !sameLine;
        foreach (var flag in gap.InfoFlags(margin, timerRestart, stepMargin, mechanics)) {
            var (icon, color, tooltip) = Look(flag, gap, data, margin, stepMargin);
            Flag(ref first, icon, color, tooltip);
        }
    }

    /// <summary>How the Info column draws a flag: its icon, colour and tooltip.</summary>
    private static (FontAwesomeIcon Icon, Vector4 Color, string Tooltip) Look(
        InfoFlag flag, GapRecord gap, GameData data, double margin, double? stepMargin)
    {
        var delay = Widgets.Seconds(gap.Delay);
        switch (flag) {
            case InfoFlag.LookAway:
                return (Kind(GapFlags.LookAway).Icon,
                    gap.LookAwayForgiven(margin) || !gap.IsMiss(margin) ? Kind(GapFlags.LookAway).Color : ImGuiColors.DalamudGrey,
                    LookAwayText(gap, data, margin));
            case InfoFlag.Cleanse:
                return (Kind(GapFlags.Cleanse).Icon,
                    gap.CleanseForgiven(margin) || !gap.IsMiss(margin) ? Kind(GapFlags.Cleanse).Color : ImGuiColors.DalamudGrey,
                    CleanseText(gap, data, margin));
            case InfoFlag.OutOfRange:
                return (Kind(GapFlags.OutOfRange).Icon, Kind(GapFlags.OutOfRange).Color,
                    "Out of range: the game refused an action\n" + string.Join("\n", gap.RangeFlags.Select(f =>
                        $"{data.Message(f.MessageId)} ({Widgets.Clock(f.Time)}, +{Widgets.Seconds(f.Time - gap.Time)})")));
            case InfoFlag.CancelledByFight:
                var causes = gap.Actions.Where(a => a.CancelledByFight).Select(a => CauseText(a.CancelCause)).Distinct();
                return (FontAwesomeIcon.Ban, ImGuiColors.DalamudYellow,
                    $"A cast was cancelled by the fight ({string.Join(", ", causes)}), not by you: its time is in the delay.");
            case InfoFlag.Cancelled:
                return (FontAwesomeIcon.Ban, ImGuiColors.DalamudRed, "A cast was cancelled: its time is in the delay.");
            case InfoFlag.Refused:
                return (Kind(GapFlags.RefusedAction).Icon, Kind(GapFlags.RefusedAction).Color,
                    "The server refused an action: it didn't happen, and the game took it back.");
            case InfoFlag.LagOnly:
                return (Kind(GapFlags.LagOnly).Icon, Kind(GapFlags.LagOnly).Color, LagOnlyText(gap, margin, stepMargin));
            case InfoFlag.OverWeaving:
                return (OverWeavingKind.Icon, OverWeavingKind.Color, OverWeavingText(gap));
            case InfoFlag.IdleBeforeDowntime:
                return (FontAwesomeIcon.HourglassEnd, Widgets.IdleColor, gap.CastNeeded >= 0.005
                    ? $"Idle before downtime: the GCD was ready {Widgets.Seconds(gap.Delay + gap.CastNeeded)} before you " +
                        $"couldn't act ({CouldNotAct}). Less the {Widgets.Seconds(gap.CastNeeded)} cast it needed to finish, " +
                        $"that's {delay} in which a GCD could still have gone off, and none did."
                    : $"Idle before downtime: the GCD was ready {delay} before you couldn't act ({CouldNotAct}), and none came.");
            case InfoFlag.SlowAfterDowntime:
                return (FontAwesomeIcon.HourglassStart, Widgets.IdleColor,
                    $"Slow after downtime: the first GCD came {Widgets.Seconds(gap.Between)} after you could act again, " +
                    $"{delay} more than the {Widgets.Seconds(gap.Expected)} it may take.");
            case InfoFlag.IdleBetweenDowntimes:
                return (FontAwesomeIcon.HourglassHalf, Widgets.IdleColor,
                    $"Idle between downtimes: you could act for {Widgets.Seconds(gap.Between)}, and no GCD came.");
            default:
                return (Kind(GapFlags.TimerRestart).Icon, Kind(GapFlags.TimerRestart).Color,
                    $"{RestartText(gap, "after the first GCD")}\nThat time is Waiting CD on the timeline, not delay. " +
                    "(Debug window option.)");
        }
    }

    /// <summary>
    /// The whole GCD delay, lag included (the report's Total GCD Delay): white when late, green when the fight explains it
    /// (the user's rule: a look-away or a cleanse, and no time lost), blue when late only because of lag, grey when not late
    /// (a row listed for a flag). Hover for what it's made of.
    /// </summary>
    /// <param name="stepMargin">The margin from the settings, for late only because of lag (the margin when null).</param>
    public static void TotalDelay(GapRecord gap, GameData data, double margin, double? stepMargin = null)
    {
        var text = Widgets.Seconds(gap.Delay);
        if (!gap.IsMiss(margin)) {
            ImGui.TextDisabled(text);
        }
        else {
            Widgets.Text(text, gap.Forgiven(margin) ? Widgets.ForgivenColor
                : gap.LateOnlyFromLag(margin, stepMargin) ? Widgets.LagColor
                : null);
        }

        var tooltip = DelayText(gap, data, margin, stepMargin);
        if (tooltip.Length > 0) {
            Widgets.Tooltip(tooltip);
        }
    }

    /// <summary>
    /// The player's part of the delay, the total less the lag (the report's Player GCD Delay): white under 5 times the
    /// margin, yellow from 5 to 10 times, red over (the user's thresholds); grey when the GCD isn't late, or the fight
    /// explains it (no time lost).
    /// </summary>
    /// <param name="stepMargin">The margin from the settings, for late only because of lag (the margin when null).</param>
    public static void PlayerDelay(GapRecord gap, double margin, double? stepMargin = null)
    {
        var text = Widgets.Seconds(gap.PlayerDelay);
        if (!gap.IsMiss(margin) || gap.Forgiven(margin)) {
            ImGui.TextDisabled(text);
        }
        else {
            Widgets.Text(text, Widgets.SeverityColor(Severities.OfPlayerDelay(gap.PlayerDelay, margin)));
        }

        Widgets.Tooltip(PlayerDelayText(gap, margin, stepMargin));
    }

    /// <summary>The player's part of the delay: what it is, against the margin, and what it's made of.</summary>
    public static string PlayerDelayText(GapRecord gap, double margin, double? stepMargin = null)
    {
        var lines = new List<string>
        {
            gap.Lag >= 0.0005
                ? $"Your part of the delay: the {Widgets.Seconds(gap.Delay)} total less {Widgets.Seconds(gap.Lag)} of lag " +
                    "(your actions waiting on the server's answers)."
                : $"Your part of the delay: all of its {Widgets.Seconds(gap.Delay)}, with no lag in it.",
            !gap.IsMiss(margin) ? $"The GCD isn't late: its total is within the {Widgets.Milliseconds(margin)} margin."
            : gap.LookAwayForgiven(margin) ? "Not counted in the time lost: an enemy's look-away went off, and the delay " +
                $"is within a GCD plus your {Widgets.Milliseconds(margin)} margin."
            : gap.CleanseForgiven(margin) ? "Not counted in the time lost: you " +
                (gap.HeldForCleanse > 0 ? "held the GCD for a cleanse." : "cleansed right after the debuffs landed.")
            : gap.PlayerDelay > margin + 1e-9 ? $"Over the {Widgets.Milliseconds(margin)} margin even without the lag."
            : gap.LateOnlyFromLag(margin, stepMargin) ? $"Within the {Widgets.Milliseconds(margin)} margin: the GCD is late only because of lag."
            : $"Within the {Widgets.Milliseconds(margin)} margin, but you could have acted sooner: not put down to lag (hover the " +
                "Total GCD Delay).",
        };

        var (_, overWeaving, slow) = Parts(gap);
        if (overWeaving >= 0.005) {
            lines.Add($"Of it: {Widgets.Seconds(overWeaving)} over weaving, {Widgets.Seconds(slow)} slow.");
        }

        if (gap.IsMiss(margin) && !gap.Forgiven(margin)) {
            switch (Severities.OfPlayerDelay(gap.PlayerDelay, margin)) {
                case Severity.Warning:
                    lines.Add($"Yellow: from 5 to 10 times the {Widgets.Milliseconds(margin)} margin.");
                    break;
                case Severity.Bad:
                    lines.Add($"Red: over 10 times the {Widgets.Milliseconds(margin)} margin.");
                    break;
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    /// Why the delay has its colour, and what it's made of: lag (actions waiting on the server), over weaving
    /// (animation locks that don't fit even with no lag), and the rest, slow (the GCD or a weave came late). Then where
    /// the player could have acted sooner (<see cref="GapRecord.SlowSteps"/>, at <paramref name="stepMargin"/>).
    /// </summary>
    public static string DelayText(GapRecord gap, GameData data, double margin, double? stepMargin = null)
    {
        var lines = new List<string>();
        var steps = gap.IsMiss(margin) ? gap.SlowSteps(stepMargin ?? margin) : [];
        if (!gap.IsMiss(margin)) {
            lines.Add($"Within the {Widgets.Milliseconds(margin)} margin; listed for its " +
                (gap.RangeFlags.Count > 0 ? "out-of-range flag." : "GCD timer restart (debug window option)."));
        }
        else {
            // What the fight explains first (green: no time lost), then lag alone to blame (blue).
            if (gap.LookAways.Count > 0) {
                lines.Add(LookAwayText(gap, data, margin));
            }

            if (gap.Cleanse is not null) {
                lines.Add(CleanseText(gap, data, margin));
            }

            if (gap.LateOnlyFromLag(margin, stepMargin)) {
                lines.Add(LagOnlyText(gap, margin, stepMargin));
            }
        }

        // Where the player could have acted sooner: not when lag alone, or the fight, is to blame.
        if (gap.IsMiss(margin) && !gap.LateOnlyFromLag(margin, stepMargin) && !gap.Forgiven(margin) && steps.Count > 0) {
            lines.Add(gap.PlayerDelay <= margin + 1e-9
                ? $"Not put down to lag: without its {Widgets.Seconds(gap.Lag)} of lag it would be " +
                    $"{Widgets.Seconds(gap.PlayerDelay)} late, within the {Widgets.Milliseconds(margin)} margin, but you could " +
                    "have acted sooner:"
                : "You could have acted sooner:");
            lines.AddRange(steps.Select(step => SlowStepText(gap, data, step, stepMargin ?? margin)));
        }

        var (lag, overWeaving, slow) = Parts(gap);
        var parts = new List<string>();
        if (lag >= 0.005) {
            parts.Add($"{Widgets.Seconds(lag)} lag");
        }

        if (overWeaving >= 0.005) {
            parts.Add($"{Widgets.Seconds(overWeaving)} over weaving");
        }

        if (slow >= 0.005) {
            parts.Add($"{Widgets.Seconds(slow)} slow");
        }

        if (parts.Count > 0) {
            lines.Add($"{Widgets.Seconds(gap.Delay)} late: {string.Join(", ", parts)}.");
        }

        return string.Join("\n", lines);
    }

    /// <summary>The delay as lag, over weaving (the locks past the GCD's window with no lag) and the rest.</summary>
    public static (double Lag, double OverWeaving, double Slow) Parts(GapRecord gap)
    {
        var lag = Math.Min(gap.Lag, gap.Delay);
        var overWeaving = gap.IsOverWoven ? Math.Clamp(gap.WeaveTime - gap.Expected, 0, gap.Delay - lag) : 0;
        return (lag, overWeaving, Math.Max(0, gap.Delay - lag - overWeaving));
    }

    /// <summary>
    /// The look-aways that went off in the gap, and whether they forgive its delay (green, and no time lost: within a GCD
    /// plus the margin).
    /// </summary>
    public static string LookAwayText(GapRecord gap, GameData data, double margin)
    {
        var names = string.Join("\n", gap.LookAways.Select(l =>
            $"{l.Name ?? data.EnemyActionName(l.ActionId) ?? "Unnamed mechanic"} ({Widgets.Clock(l.Time)}, +{Widgets.Seconds(l.Time - gap.Time)})"));
        var allowed = $"a GCD ({Widgets.Seconds(gap.GcdRecast ?? GcdTracker.DefaultRecast)}) plus your " +
            $"{Widgets.Milliseconds(margin)} margin";
        var verdict = !gap.IsMiss(margin) ? ""
            : gap.LookAwayForgiven(margin) ? $"\nThe delay is within {allowed}: it's green, and not counted in the time lost."
            : $"\nThe delay is over {allowed}, so it counts.";
        return $"An enemy's look-away went off:\n{names}{verdict}";
    }

    /// <summary>
    /// The debuffs the GCD was held for, or that landed just before it was ready, and whether that forgives its delay (green,
    /// and no time lost: no other GCD would have fit before them).
    /// </summary>
    public static string CleanseText(GapRecord gap, GameData data, double margin)
    {
        if (gap.Cleanse is not { } cleanse) {
            return "";
        }

        var after = gap.Time + gap.Between - cleanse.Time;
        if (gap.HeldForCleanse <= 0) {
            var before = Widgets.Seconds(gap.Time + gap.Expected - cleanse.Time);
            return $"You cleansed right away: {data.Status(cleanse.StatusId).Name} landed {before} before the GCD was ready, " +
                $"and your cleanse came {Widgets.Seconds(after)} after it." +
                (gap.CleanseForgiven(margin) ? "\nThat's quick enough: it's green, and not counted in the time lost." : "");
        }

        var recast = Widgets.Seconds(gap.GcdRecast ?? GcdTracker.DefaultRecast);
        var verdict = !gap.IsMiss(margin) ? ""
            : gap.CleanseForgiven(margin) ? $"\nAnother GCD ({recast}) wouldn't have fit before it: it's green, and not counted in the time lost."
            : $"\nAnother GCD ({recast}) would have fit before it, so it counts.";
        return $"You held the GCD for a cleanse: {data.Status(cleanse.StatusId).Name} landed " +
            $"{Widgets.Seconds(gap.HeldForCleanse)} after the GCD was ready, and your cleanse came " +
            $"{(after >= 0.005 ? $"{Widgets.Seconds(after)} later" : "right then")}.{verdict}";
    }

    /// <summary>Why a GCD counts as late only because of lag.</summary>
    public static string LagOnlyText(GapRecord gap, double margin, double? stepMargin = null) =>
        $"Late only because of lag: without its {Widgets.Seconds(gap.Lag)} of lag it would be " +
        $"{Widgets.Seconds(gap.PlayerDelay)} late, within the {Widgets.Milliseconds(margin)} margin, and you acted in time: " +
        $"within {Widgets.Milliseconds(stepMargin ?? margin)} of when you could, or early enough for your weaves to fit " +
        "before the GCD was ready.";

    /// <summary>
    /// A time the player could have acted sooner (<see cref="GapRecord.SlowSteps"/>), in words: what came, how long after
    /// they could act, and why that was too late.
    /// </summary>
    public static string SlowStepText(GapRecord gap, GameData data, SlowStep step, double stepMargin)
    {
        var over = $"more than your {Widgets.Milliseconds(stepMargin)} margin";
        if (step.Action < 0) {
            return $"No GCD came in the {Widgets.Milliseconds(step.Wait)} you could use one before you couldn't act, {over}.";
        }

        var action = gap.Actions[step.Action];
        var name = data.Action(action.Kind, action.Id).Name;
        if (step.ActionCount == 0) {
            return $"{name} came {Widgets.Milliseconds(step.Wait)} after you could use it, {over}.";
        }

        var lag = Widgets.Milliseconds(gap.AverageLag?.Average ?? 0);
        var end = $"would end {Widgets.Milliseconds(step.PastReady)} after the GCD was ready, {over}.";
        var came = $"{name} came {Widgets.Milliseconds(step.Wait)} after you could act:";
        if (step.ActionCount > 1) {
            var after = step.ActionCount == 2 ? "the action" : $"the {step.ActionCount - 1} actions";
            return $"{came} it and {after} after it, each with its animation lock and the row's {lag} average lag, {end}";
        }

        if (action.Cancelled || action.RejectedAt is not null) {
            return $"{came} with the time it took, it {end}";
        }

        var cast = action.CastTime > 0 ? $"{Widgets.Seconds(action.CastTime)} cast, " : "";
        return $"{came} with its {cast}{Widgets.Milliseconds(action.LockOrDefault)} animation lock and the row's {lag} " +
            $"average lag, it {end}";
    }

    /// <summary>What didn't fit in an over-woven gap.</summary>
    public static string OverWeavingText(GapRecord gap)
    {
        var leading = gap.Actions.Count > 0 ? gap.Actions[0] : null;
        var cast = leading is null ? 0 : Math.Max(leading.CastTime, leading.ChannelTime);
        var takes = cast > 0 ? $"Its {Widgets.Seconds(cast)} cast and the animation locks take" : "The animation locks take";
        return $"Over weaving: {gap.Weaves} oGCD{(gap.Weaves == 1 ? "" : "s")} after a GCD that gives " +
            $"{Widgets.Seconds(gap.Expected)}. {takes} {Widgets.Seconds(gap.WeaveTime)} even with no lag.";
    }

    /// <summary>The part of the delay that lag explains.</summary>
    public static void Lag(GapRecord gap)
    {
        var average = gap.AverageLag;
        var server = average is { } a
            ? $"The server's lag: {Widgets.Milliseconds(a.Average)} on average over the {a.Count} action" +
                $"{(a.Count == 1 ? "" : "s")} up to the GCD ready (white under 50 ms, yellow from 50 to 150 ms, red over)."
            : "No lag was measured for the actions up to the GCD ready.";
        if (gap.Lag < 0.005) {
            ImGui.TextDisabled("-");
            Widgets.Tooltip("No lag in the delay.\n" + server);
            return;
        }

        Widgets.Text(Widgets.Seconds(gap.Lag), average is { } lag ? Widgets.SeverityColor(Severities.OfLag(lag.Average)) : null);
        Widgets.Tooltip("The part of the delay your actions spent waiting on the server's answers.\n" + server);
    }

    private static void Flag(ref bool first, FontAwesomeIcon icon, Vector4 color, string tooltip)
    {
        if (!first) {
            ImGui.SameLine();
        }

        first = false;
        Widgets.Icon(icon, color);
        Widgets.Tooltip(tooltip);
    }
}

/// <summary>A kind of flag in the report's Info column, as its filters show it.</summary>
/// <param name="Flag">What it is (<see cref="GapFlags.None"/> for over weaving, a weave category).</param>
internal readonly record struct FlagKind(GapFlags Flag, FontAwesomeIcon Icon, Vector4 Color, string Name, string Description);
