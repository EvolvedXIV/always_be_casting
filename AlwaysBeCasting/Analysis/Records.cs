using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace AlwaysBeCasting.Analysis;

/// <summary>
/// How a gap between two GCDs was woven: by how many oGCDs, or with more than fit. Saved by number (the overlay's
/// counters): add new values at the end.
/// </summary>
public enum WeaveCategory : byte
{
    Pure = 0,
    Single = 1,
    Double = 2,
    /// <summary>Three or more oGCDs, and they fit.</summary>
    Multi = 3,
    /// <summary>More than fit before the next GCD, even with no lag (<see cref="GapRecord.IsOverWoven"/>).</summary>
    OverWeaving = 4,
}

/// <summary>A choice of weave categories (the overlay's counters, the report's filter). Saved by number.</summary>
[Flags]
public enum CategorySet
{
    None = 0,
    Pure = 1 << WeaveCategory.Pure,
    Single = 1 << WeaveCategory.Single,
    Double = 1 << WeaveCategory.Double,
    Multi = 1 << WeaveCategory.Multi,
    OverWeaving = 1 << WeaveCategory.OverWeaving,
    All = Pure | Single | Double | Multi | OverWeaving,
}

/// <summary>
/// What the report's Info column flags on a gap, which its filters can hide (over weaving is a category:
/// <see cref="CategorySet.OverWeaving"/>). Not saved.
/// </summary>
[Flags]
public enum GapFlags
{
    None = 0,

    /// <summary>The game refused an action, or cancelled a cast, for range or line of sight.</summary>
    OutOfRange = 1 << 0,

    /// <summary>Late only because of lag (<see cref="GapRecord.LateOnlyFromLag"/>).</summary>
    LagOnly = 1 << 1,

    /// <summary>A cast was cancelled (by the player or by the fight).</summary>
    CancelledCast = 1 << 2,

    /// <summary>The server refused an action.</summary>
    RefusedAction = 1 << 3,

    /// <summary>Late at downtime: idle before it, slow after it, or idle between two.</summary>
    Downtime = 1 << 4,

    /// <summary>The server restarted the GCD timer (flagged only with the debug window's option).</summary>
    TimerRestart = 1 << 5,

    /// <summary>An enemy's look-away (or look-at) mechanic went off in the gap (<see cref="GapRecord.LookAways"/>).</summary>
    LookAway = 1 << 6,

    /// <summary>The GCD was held for a cleanse (<see cref="GapRecord.Cleanse"/>).</summary>
    Cleanse = 1 << 7,
}

/// <summary>One icon of the report's Info column, in the order the column draws them (and sorts by them). Not saved.</summary>
public enum InfoFlag
{
    /// <summary>An enemy's look-away went off in the gap (not on the overlay).</summary>
    LookAway,

    /// <summary>The GCD was held for a cleanse (not on the overlay).</summary>
    Cleanse,

    OutOfRange,

    /// <summary>Every cast cancelled in the gap was the fight's (a yellow X).</summary>
    CancelledByFight,

    /// <summary>A cast the player cancelled (a red X).</summary>
    Cancelled,

    Refused,

    LagOnly,

    OverWeaving,

    IdleBeforeDowntime,

    SlowAfterDowntime,

    IdleBetweenDowntimes,

    /// <summary>Only with the debug window's option.</summary>
    TimerRestart,
}

/// <summary>
/// Orders the report's rows by a column of icons (Info, Buffs; the user: the same flags together, in any order).
/// </summary>
public static class RowGroups
{
    /// <summary>
    /// The rows with a key, in its order (element by element, a key that starts a longer one first), each group in
    /// fight order; then the rows with none, in fight order. Descending reverses only the groups.
    /// </summary>
    public static List<GapRecord> Order<T>(
        IEnumerable<GapRecord> rows, Func<GapRecord, IReadOnlyList<T>> key, IComparer<T> items, bool descending)
    {
        var keyed = rows.Select(g => (Gap: g, Key: key(g))).ToList();
        var comparer = new ListComparer<T>(items);
        var grouped = keyed.Where(r => r.Key.Count > 0);
        var ordered = descending ? grouped.OrderByDescending(r => r.Key, comparer) : grouped.OrderBy(r => r.Key, comparer);
        return
        [
            .. ordered.ThenBy(r => r.Gap.Time).Select(r => r.Gap),
            .. keyed.Where(r => r.Key.Count == 0).Select(r => r.Gap).OrderBy(g => g.Time),
        ];
    }

    private sealed class ListComparer<T>(IComparer<T> items) : IComparer<IReadOnlyList<T>>
    {
        public int Compare(IReadOnlyList<T>? a, IReadOnlyList<T>? b)
        {
            if (a is null || b is null) {
                return (a is null ? 0 : 1) - (b is null ? 0 : 1);
            }

            for (var i = 0; i < Math.Min(a.Count, b.Count); i++) {
                var order = items.Compare(a[i], b[i]);
                if (order != 0) {
                    return order;
                }
            }

            return a.Count.CompareTo(b.Count);
        }
    }
}

/// <summary>How bad a number is, for the report's colours: white, yellow, red.</summary>
public enum Severity
{
    Normal,
    Warning,
    Bad,
}

/// <summary>The user's thresholds for the report's colours.</summary>
public static class Severities
{
    /// <summary>
    /// The server's lag, from the average lag of a gap's actions (<see cref="GapRecord.AverageLag"/>): under 50 ms normal,
    /// 50 to 150 ms a warning, over 150 ms bad. Not related to the margin.
    /// </summary>
    public static Severity OfLag(double averageLag) =>
        averageLag < 0.050 ? Severity.Normal : averageLag <= 0.150 ? Severity.Warning : Severity.Bad;

    /// <summary>The player's part of a delay against the margin: under 5 times normal, 5 to 10 times a warning, over bad.</summary>
    public static Severity OfPlayerDelay(double playerDelay, double margin) =>
        playerDelay <= 1e-9 || playerDelay < 5 * margin ? Severity.Normal
        : playerDelay <= 10 * margin ? Severity.Warning
        : Severity.Bad;
}

/// <summary>The player's role, which picks the margin a late GCD must exceed to count. Saved by number.</summary>
public enum Role : byte
{
    Unknown = 0,
    Tank = 1,
    Melee = 2,
    PhysicalRanged = 3,
    MagicalRanged = 4,
    Healer = 5,
}

public static class Categories
{
    public static readonly WeaveCategory[] All =
    [
        WeaveCategory.Pure, WeaveCategory.Single, WeaveCategory.Double, WeaveCategory.Multi, WeaveCategory.OverWeaving,
    ];

    /// <summary>The category for a number of oGCDs that fit: 3 or more are Multi.</summary>
    public static WeaveCategory FromWeaves(int weaves) => (WeaveCategory)Math.Clamp(weaves, 0, 3);

    public static bool Contains(this CategorySet set, WeaveCategory category) => (set & ToSet(category)) != 0;

    public static CategorySet ToSet(WeaveCategory category) => (CategorySet)(1 << (int)category);

    public static string Name(WeaveCategory category) => category switch
    {
        WeaveCategory.Pure => "Pure",
        WeaveCategory.Single => "Single weave",
        WeaveCategory.Double => "Double weave",
        WeaveCategory.Multi => "Multi weave",
        _ => "Over weaving",
    };

    public static string ShortName(WeaveCategory category) => category switch
    {
        WeaveCategory.Pure => "Pure",
        WeaveCategory.Single => "Single",
        WeaveCategory.Double => "Double",
        WeaveCategory.Multi => "Multi",
        _ => "Over weaving",
    };

    /// <summary>What the category means, for tooltips and the settings.</summary>
    public static string Description(WeaveCategory category) => category switch
    {
        WeaveCategory.Pure => "Two GCDs with nothing between them.",
        WeaveCategory.Single => "One oGCD woven between two GCDs.",
        WeaveCategory.Double => "Two oGCDs woven between two GCDs.",
        WeaveCategory.Multi => "Three or more oGCDs woven between two GCDs, where they fit.",
        _ => "More oGCDs than fit before the next GCD, even with no lag: the GCD's cast and every animation lock " +
            "take longer than its recast.",
    };

    /// <summary>
    /// The role for a ClassJob row: <c>Role</c> 1 tank, 2 melee, 3 ranged, 4 healer; ranged jobs are magical when
    /// their <c>PrimaryStat</c> is intelligence (4), physical otherwise (2, dexterity). Checked against the game data.
    /// </summary>
    public static Role RoleFor(byte classJobRole, byte primaryStat) => classJobRole switch
    {
        1 => Role.Tank,
        2 => Role.Melee,
        3 => primaryStat == 4 ? Role.MagicalRanged : Role.PhysicalRanged,
        4 => Role.Healer,
        _ => Role.Unknown,
    };

    /// <summary>The role casts most of its GCDs, so it can't use them while it moves: healers and magical ranged.</summary>
    public static bool Casts(Role role) => role is Role.MagicalRanged or Role.Healer;

    public static string Name(Role role) => role switch
    {
        Role.Tank => "Tank",
        Role.Melee => "Melee",
        Role.PhysicalRanged => "Physical ranged",
        Role.MagicalRanged => "Magical ranged",
        Role.Healer => "Healer",
        _ => "Other",
    };
}

/// <summary>How the press that used an action went (saved by number: new values go at the end).</summary>
public enum PressKind : byte
{
    /// <summary>Not seen (reports from before 0.1.2.0, or used without a press the plugin saw).</summary>
    None,

    /// <summary>Used as soon as it was pressed.</summary>
    Direct,

    /// <summary>Pressed early, it waited in the game's queue until it could be used.</summary>
    Queued,

    /// <summary>An area-targeted action: pressed, then placed.</summary>
    Placed,
}

/// <summary>
/// What cancelled a cast when it wasn't the player's own doing (saved by number: new values go at the end). None
/// means nothing in the fight was seen to do it: the player moved, or used something else.
/// </summary>
public enum CancelCause : byte
{
    None,

    /// <summary>A knockback hit the player.</summary>
    Knockback,

    /// <summary>The player was drawn in.</summary>
    DrawIn,

    /// <summary>An interrupt hit the player.</summary>
    Interrupt,

    /// <summary>The player was stunned (or slept, or anything that stops them acting).</summary>
    Stun,

    /// <summary>Downtime: the target went away (untargetable, gone).</summary>
    Downtime,

    /// <summary>The cast's target died, with other enemies left to fight (reports from 0.1.7.0 on).</summary>
    TargetDied,

    /// <summary>The cast's target went away, with other enemies left to fight (reports from 0.1.7.0 on).</summary>
    TargetLeft,
}

/// <summary>What a cancelled cast's target says about why it was cancelled.</summary>
public static class CastTarget
{
    /// <summary>
    /// The server cancels a cast whose target has died or gone, as late as when the cast would have gone off (seen in the
    /// user's logs: 1.0 to 1.07 s into a 1.44 s cast). Its message is the same as when the player moves, so only the target
    /// tells them apart; moving off a target that is gone cost nothing more either.
    /// </summary>
    /// <param name="there">The target is still in the game's list of objects.</param>
    public static CancelCause Cause(bool there, bool dead, bool targetable) =>
        there && dead ? CancelCause.TargetDied
        : !there || !targetable ? CancelCause.TargetLeft
        : CancelCause.None;
}

/// <summary>One action the player used, as kept in a gap.</summary>
public sealed class ActionRecord
{
    /// <summary>The animation lock of most actions (seconds).</summary>
    public const double DefaultLock = 0.6;

    /// <summary>The game's action type (1 action, 2 item, 5 general action).</summary>
    public byte Kind { get; set; }

    public uint Id { get; set; }

    public bool Gcd { get; set; }

    /// <summary>A cast that was cancelled (the game gave the GCD back). Shown, but not a GCD of the chain.</summary>
    public bool Cancelled { get; set; }

    /// <summary>A limit break: shown, but not a weave.</summary>
    public bool LimitBreak { get; set; }

    /// <summary>Seconds from the fight's start; negative before the pull.</summary>
    public double Time { get; set; }

    /// <summary>Cast time in seconds, 0 for an instant action.</summary>
    public double CastTime { get; set; }

    /// <summary>
    /// The game used it as an instant, but the server cast it: what made it instant (Lightspeed) ran out on the way.
    /// <see cref="CastTime"/> is then the server's. The game doesn't know it is casting: it lets the player move, which
    /// cancels the cast, and doesn't give the GCD back then (seen in the user's logs; reports from 0.1.7.0 on).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CastByServerOnly { get; set; }

    /// <summary>
    /// For a GCD that channels (<see cref="Channels"/>): when that ended, in seconds from the fight's start: its buff was gone,
    /// or the player used something else. The time until then counts as its cast (<see cref="ChannelTime"/>). Null for any
    /// other action, and in reports from before 0.1.8.0.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ChannelledUntil { get; set; }

    /// <summary>
    /// How long it channelled (seconds), 0 for an action that doesn't. Not in <see cref="CastTime"/>: it is an instant for the
    /// game, whose animation lock starts at its use.
    /// </summary>
    [JsonIgnore]
    public double ChannelTime => ChannelledUntil is { } until ? Math.Max(0, until - Time) : 0;

    /// <summary>
    /// How long the player waited on the server's answer (seconds), once it came: from the use, or from the end of the
    /// cast (0 when it came before the cast bar ended; reports from before 0.1.2.0 have no answer from then).
    /// </summary>
    public double? Response { get; set; }

    /// <summary>When the server's answer came, in seconds from the fight's start (reports from 0.1.2.0 on).</summary>
    public double? AnsweredAt { get; set; }

    /// <summary>
    /// When the game let the player act again after it, in seconds from the fight's start: the animation lock as the
    /// game counted it, frame by frame (reports from 0.1.2.0 on; not for actions before the fight's first frame).
    /// </summary>
    public double? LockedUntil { get; set; }

    /// <summary>The animation lock the server's answer gave (seconds), once it has answered.</summary>
    public double? Lock { get; set; }

    /// <summary>For a GCD, the recast it started (seconds).</summary>
    public double? Recast { get; set; }

    /// <summary>
    /// For a GCD: the player's statuses that changed its cast or recast (Swiftcast, Presence of Mind...), by Status
    /// row (reports from 0.1.2.0 on).
    /// </summary>
    public List<uint>? Buffs { get; set; }

    /// <summary>
    /// For a cancelled cast: when it was seen to stop, in seconds from the fight's start (reports from before 0.1.2.0
    /// don't have it). For an action the server refused, when it did.
    /// </summary>
    public double? CancelledAt { get; set; }

    /// <summary>
    /// When the player pressed the button that used it, in seconds from the fight's start: the press that put it in
    /// the queue, or that used it at once (reports from 0.1.2.0 on, when the press was seen).
    /// </summary>
    public double? PressedAt { get; set; }

    /// <summary>How the press went: used at once, from the queue, or placed (area-targeted).</summary>
    public PressKind Press { get; set; }

    /// <summary>
    /// For a cast: when the server's message that the cast started came, in seconds from the fight's start. It is the
    /// server's reply to the request sent at the use (reports from 0.1.2.0 on).
    /// </summary>
    public double? CastConfirmedAt { get; set; }

    /// <summary>
    /// When the server refused the action, in seconds from the fight's start: it didn't happen, and the game took it
    /// back (also <see cref="Cancelled"/>). Reports from 0.1.2.0 on.
    /// </summary>
    public double? RejectedAt { get; set; }

    /// <summary>For a cast the server stopped (an interrupt, or the target gone), when its message came.</summary>
    public double? ServerCancelledAt { get; set; }

    /// <summary>For a cancelled cast: what in the fight cancelled it, if something did (reports from 0.1.3.0 on).</summary>
    public CancelCause CancelCause { get; set; }

    /// <summary>A cast the fight cancelled (knockback, stun, downtime, its target dead...), not the player.</summary>
    [JsonIgnore]
    public bool CancelledByFight => Cancelled && RejectedAt is null && CancelCause != CancelCause.None;

    /// <summary>
    /// For a cancelled GCD whose recast went on (<see cref="CastByServerOnly"/>): when the next GCD could go, in seconds from
    /// the fight's start. Null for any other: the game gives a cancelled cast's GCD back.
    /// </summary>
    [JsonIgnore]
    public double? RecastRanUntil => this is { Cancelled: true, CastByServerOnly: true, Recast: { } recast } ? Time + recast : null;

    /// <summary>
    /// How long the server took to reply to the request sent when the action was used (seconds): its result for an
    /// instant action, its message that the cast started for a cast. Never counts the cast itself. Null when no reply
    /// was seen (in reports from before 0.1.2.0: the response time of instant actions).
    /// </summary>
    [JsonIgnore]
    public double? RoundTrip
    {
        get {
            var reply = CastTime > 0 ? CastConfirmedAt : AnsweredAt;
            if ((reply ?? RejectedAt) is { } at) {
                return Math.Max(0, at - Time);
            }

            // Reports from before 0.1.2.0: an instant action's response time is its round trip; a cast's isn't.
            return CastTime > 0 ? null : Response;
        }
    }

    /// <summary>When the action started waiting on the server: its use, or the end of its cast.</summary>
    [JsonIgnore]
    public double WaitStart => Time + CastTime;

    /// <summary>
    /// The animation lock with no lag: the server's, or until it answers (and in reports from before 0.1.1.0)
    /// the usual one: <see cref="GcdTracker.CasterTax"/> after a cast, <see cref="DefaultLock"/> otherwise.
    /// </summary>
    [JsonIgnore]
    public double LockOrDefault => Lock ?? (CastTime > 0 ? GcdTracker.CasterTax : DefaultLock);

    /// <summary>
    /// How much longer than its animation lock the player was held: the lag that held them up (seconds). Measured when
    /// the game's lock was (<see cref="LockedUntil"/>), the server's response time otherwise.
    /// </summary>
    [JsonIgnore]
    public double? LagEffect => LockedUntil is { } until ? Math.Max(0, until - WaitStart - LockOrDefault) : Response;

    public ActionRecord Clone()
    {
        var copy = (ActionRecord)MemberwiseClone();
        copy.Buffs = Buffs is null ? null : [.. Buffs];
        return copy;
    }
}

/// <summary>
/// A time the player could act and didn't, for longer than the margin, in a way that made the GCD later
/// (<see cref="GapRecord.SlowSteps"/>): lag isn't to blame alone then.
/// </summary>
/// <param name="Action">
/// The action that came after the wait, its index in <see cref="GapRecord.Actions"/>; -1 for the downtime that ended the
/// gap.
/// </param>
/// <param name="Wait">
/// How long the player could act before it (seconds); before a GCD or the downtime, the time after both the GCD ready and
/// the player being free.
/// </param>
/// <param name="PastReady">
/// Before an oGCD: how long after the GCD ready it and the ones after it would end, each with its usual animation lock and
/// the row's average lag.
/// </param>
/// <param name="ActionCount">How many actions that is, it included; 0 before a GCD or the downtime.</param>
public readonly record struct SlowStep(int Action, double Wait, double PastReady = 0, int ActionCount = 0);

/// <summary>
/// An enemy's mechanic that made the player look away from it, or look at it (a gaze), going off during a gap: the player
/// may have held a GCD for it.
/// </summary>
public sealed class LookAwayFlag
{
    /// <summary>When it went off (its cast ended, or its effect came), in seconds from the fight's start.</summary>
    public double Time { get; set; }

    /// <summary>The enemy's action (Action row).</summary>
    public uint ActionId { get; set; }

    /// <summary>
    /// The action's name as the game had it then: the newest ultimate's are hidden until the player is in the duty, so a
    /// report read later couldn't look them up. Null when the game had none, and in reports from before 0.1.7.0.
    /// </summary>
    public string? Name { get; set; }
}

/// <summary>A message the game showed when it refused an action for range or line of sight.</summary>
public sealed class RangeFlag
{
    /// <summary>Seconds from the fight's start.</summary>
    public double Time { get; set; }

    /// <summary>The LogMessage row.</summary>
    public uint MessageId { get; set; }
}

/// <summary>
/// The time between two GCDs. <see cref="Delay"/> is XIVAnalysis's "GCD Delay": the time between them, less the
/// leading GCD's recast (or cast and caster tax) and less time the player couldn't act. It is late when the delay is
/// over the role's margin; <see cref="Lag"/> says how much of it the server's answers explain.
/// </summary>
public sealed class GapRecord
{
    /// <summary>Rounding in the game's numbers that over weaving must exceed.</summary>
    private const double OverWeaveSlack = 0.01;

    /// <summary>The leading GCD's time, in seconds from the fight's start.</summary>
    public double Time { get; set; }

    /// <summary>Seconds between the two GCDs.</summary>
    public double Between { get; set; }

    /// <summary>
    /// The least time the leading GCD needed: its recast, its cast time plus caster tax, or the time it channelled
    /// (<see cref="ActionRecord.ChannelTime"/>), whichever is longest; and <see cref="RecastLag"/> more when the server
    /// restarted the GCD timer.
    /// </summary>
    public double Expected { get; set; }

    /// <summary>
    /// How much longer than its recast the game's GCD timer ran (seconds): the server restarted it
    /// (<see cref="RecastRestart"/>; Hyosho Ranryu's, when it answers), so the next GCD could only go that much later.
    /// Part of <see cref="Expected"/>: waiting for the GCD, not delay. 0 in reports from before 0.1.3.2.
    /// </summary>
    public double RecastLag { get; set; }

    /// <summary>
    /// When the server restarted the GCD timer, in seconds from the leading GCD's use (on the timeline's scale: the
    /// GCD was ready <see cref="Expected"/> after it, the recast after this); null when it didn't.
    /// </summary>
    public double? RecastRestart { get; set; }

    /// <summary>The server restarted the GCD timer after the leading GCD (<see cref="RecastLag"/>).</summary>
    [JsonIgnore]
    public bool TimerRestarted => RecastLag >= 0.0005;

    /// <summary>Time the player couldn't act after the GCD was ready, left out of the delay.</summary>
    public double Downtime { get; set; }

    /// <summary>How late the trailing GCD was.</summary>
    public double Delay { get; set; }

    /// <summary>The part of the delay spent in an animation lock.</summary>
    public double Clipping { get; set; }

    /// <summary>
    /// Seconds from the fight's start: the last moment before the GCD was ready that the player was free to act.
    /// Actions that started waiting on the server from then on could have caused the clipping.
    /// </summary>
    public double LagFrom { get; set; }

    /// <summary>
    /// The leading GCD, what came between (oGCDs, cancelled casts), and the trailing GCD. A gap after downtime has no
    /// leading GCD, and one cut by downtime no trailing GCD.
    /// </summary>
    public List<ActionRecord> Actions { get; set; } = [];

    public List<RangeFlag> RangeFlags { get; set; } = [];

    /// <summary>
    /// Enemies' look-away (or look-at) mechanics that went off during the gap, in time order (reports from 0.1.4.0 on):
    /// the player may have held a GCD to look away. A late GCD within a GCD and the margin is forgiven: no time lost
    /// (<see cref="LookAwayForgiven"/>).
    /// </summary>
    public List<LookAwayFlag> LookAways { get; set; } = [];

    /// <summary>
    /// The next GCD was a cleanse, for debuffs that landed on the party just before it: the GCD was held for them, or came
    /// ready as the player reacted to them (reports from 0.1.6.0 on; the latter from 0.1.7.0 on). Only debuffs that can't
    /// wait (<see cref="Fight.MustCleanse"/>; before 0.1.7.1, any). Quick enough, it is forgiven
    /// (<see cref="CleanseForgiven"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CleanseFlag? Cleanse { get; set; }

    /// <summary>
    /// The phase of a fight the plugin knows when the gap started (<see cref="FightPhase.Number"/>); 0 in any other, with
    /// Fight Aware off for it, and in reports from before 0.1.6.0.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Phase { get; set; }

    /// <summary>
    /// The gap ends where the player couldn't act any more (no target, stunned...) with no GCD to close it: its delay
    /// is how long the GCD had been ready by then.
    /// </summary>
    public bool BeforeDowntime { get; set; }

    /// <summary>
    /// The gap starts where the player could act again, with no GCD to open it: its delay is how much later than
    /// <see cref="ReturnGrace"/> (or the GCD's recast, if longer) the first GCD came.
    /// </summary>
    public bool AfterDowntime { get; set; }

    /// <summary>
    /// After downtime: the time the first GCD had, to target and start (seconds; <see cref="GcdTracker.ReturnGrace"/> when
    /// the report was made, half a second before 0.1.4.0). 0 for other gaps.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double ReturnGrace { get; set; }

    /// <summary>
    /// For a gap cut by downtime: the cast a GCD needed to finish before it (the last GCD's; 0 if instant). Only the
    /// time the GCD was ready beyond that is a delay.
    /// </summary>
    public double CastNeeded { get; set; }

    /// <summary>The GCD that opened the gap, if one did.</summary>
    [JsonIgnore]
    public ActionRecord? Leading => AfterDowntime || Actions.Count == 0 ? null : Actions[0];

    /// <summary>
    /// A GCD's recast for the gap (seconds): the leading GCD's, or after downtime the trailing one's; null when the gap has
    /// neither (between two downtimes).
    /// </summary>
    [JsonIgnore]
    public double? GcdRecast => (Leading ?? (BeforeDowntime || Actions.Count == 0 ? null : Actions[^1]))?.Recast;

    /// <summary>
    /// A late GCD that a look-away forgives (the report's green Total GCD Delay; the user's rule): an enemy's look-away went
    /// off in the gap, and the delay is at most a GCD (<see cref="GcdRecast"/>, or <see cref="GcdTracker.DefaultRecast"/>
    /// when it has none) plus <paramref name="margin"/>. It lost no time: the report lists it, but no total counts it
    /// (<see cref="CategoryTotals"/>).
    /// </summary>
    public bool LookAwayForgiven(double margin) =>
        LookAways.Count > 0 && IsMiss(margin) && Delay <= (GcdRecast ?? GcdTracker.DefaultRecast) + margin + 1e-9;

    /// <summary>How long the GCD was ready before the debuffs it was held for landed (seconds); 0 when it wasn't held.</summary>
    [JsonIgnore]
    public double HeldForCleanse => Cleanse is { } cleanse ? Math.Max(0, cleanse.Time - Time - Expected) : 0;

    /// <summary>
    /// A cleanse in time, forgiven (the user's rule, 0.1.6.0): no whole GCD would have fit before the debuffs landed, and the
    /// cleanse started within <see cref="Cleansing.ReactionSeconds"/> of them, whether the GCD was held for them or came ready
    /// just after (0.1.7.0). No time lost, as for a look-away.
    /// </summary>
    public bool CleanseForgiven(double margin) =>
        Cleanse is { } cleanse && IsMiss(margin) && HeldForCleanse < (GcdRecast ?? GcdTracker.DefaultRecast)
        && Time + Between - cleanse.Time <= Cleansing.ReactionSeconds + Cleansing.SeenLate + 1e-9;

    /// <summary>A late GCD the fight explains, so no time was lost: a look-away, or a cleanse it was held for.</summary>
    public bool Forgiven(double margin) => LookAwayForgiven(margin) || CleanseForgiven(margin);

    /// <summary>
    /// The cleanse is worth a flag: the GCD was held for it, or it is late. One on time, for debuffs that landed before the
    /// GCD was ready, has nothing to explain.
    /// </summary>
    private bool ShowsCleanse(double margin) => Cleanse is not null && (HeldForCleanse > 0 || IsMiss(margin));

    /// <summary>Where the actions between the GCDs start and end (exclusive) in <see cref="Actions"/>.</summary>
    private (int Start, int End) Middle
    {
        get {
            var count = Actions.Count;
            var start = Math.Min(AfterDowntime ? 0 : 1, count);
            var end = Math.Min(count, BeforeDowntime ? count : count - 1);
            return (start, Math.Max(start, end));
        }
    }

    /// <summary>The oGCDs between the GCDs (not cancelled casts or limit breaks).</summary>
    [JsonIgnore]
    public int Weaves
    {
        get {
            var (start, end) = Middle;
            var count = 0;
            for (var i = start; i < end; i++) {
                if (IsWeave(Actions[i])) {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// The least time the leading GCD and the oGCDs after it take with no lag: the GCD's cast, then each one's
    /// animation lock (<see cref="ActionRecord.LockOrDefault"/>). A channel's own lock is within it.
    /// </summary>
    [JsonIgnore]
    public double WeaveTime
    {
        get {
            var time = Leading is { } leading ? leading.CastTime + leading.LockOrDefault : 0;
            var channel = Leading?.ChannelTime ?? 0;
            var (start, end) = Middle;
            for (var i = start; i < end; i++) {
                if (IsWeave(Actions[i])) {
                    // Used as a channel ended (which using anything does), or later: it comes on top.
                    if (Actions[i].Time >= Time + channel - 1e-6) {
                        time = Math.Max(time, channel);
                    }

                    time += Actions[i].LockOrDefault;
                }
            }

            return Math.Max(time, channel);
        }
    }

    /// <summary>
    /// More oGCDs than fit before the next GCD, even with no lag: <see cref="WeaveTime"/> is longer than the time the
    /// leading GCD gives (<see cref="Expected"/>). This follows the job and the moment: an instant cast (Swiftcast,
    /// Lightspeed) leaves room for two oGCDs where a hardcast leaves room for none.
    /// </summary>
    [JsonIgnore]
    public bool IsOverWoven => Weaves > 0 && WeaveTime > Expected + OverWeaveSlack;

    [JsonIgnore]
    public WeaveCategory Category => IsOverWoven ? WeaveCategory.OverWeaving : Categories.FromWeaves(Weaves);

    [JsonIgnore]
    public bool HasCancelledCast => Actions.Any(a => a.Cancelled && a.RejectedAt is null);

    /// <summary>Every cancelled cast in the gap was cancelled by the fight (knockback, stun...), none by the player.</summary>
    [JsonIgnore]
    public bool CastsCancelledOnlyByFight =>
        Actions.Where(a => a.Cancelled && a.RejectedAt is null).All(a => a.CancelCause != CancelCause.None);

    /// <summary>The server refused one of the gap's actions: it didn't happen.</summary>
    [JsonIgnore]
    public bool HasRefusedAction => Actions.Any(a => a.RejectedAt is not null);

    /// <summary>
    /// The part of the delay that the server's answers explain: how much longer than their animation locks they held
    /// the player (<see cref="ActionRecord.LagEffect"/>, at most the clipping).
    /// </summary>
    [JsonIgnore]
    public double Lag => Math.Min(Delay, LockLag);

    /// <summary>The lag the animation locks held the player for after the GCD was ready (at most the clipping).</summary>
    [JsonIgnore]
    public double LockLag
    {
        get {
            if (Clipping <= 0) {
                return 0;
            }

            // Every action but the trailing GCD, whose wait is the next gap's.
            var waited = 0.0;
            for (var i = 0; i < Middle.End; i++) {
                var action = Actions[i];
                if (!action.Cancelled && action.LagEffect is { } lag && action.WaitStart >= LagFrom - 1e-9) {
                    waited += lag;
                }
            }

            return Math.Min(Clipping, waited);
        }
    }

    /// <summary>
    /// The player's part of the delay: the delay less the lag (the report's Player GCD Delay), how late the GCD would
    /// have been with no lag.
    /// </summary>
    [JsonIgnore]
    public double PlayerDelay => Math.Max(0, Delay - Lag);

    /// <summary>
    /// The server's lag around the gap: the average lag (<see cref="ActionRecord.LagEffect"/>, the timeline's Lag after
    /// each action) of the actions used before the GCD was ready, the leading GCD and its weaves (not cancelled or
    /// refused ones, nor the trailing GCD), and how many there were. Null when none has a lag measured.
    /// </summary>
    [JsonIgnore]
    public (double Average, int Count)? AverageLag
    {
        get {
            var ready = Time + Expected;
            var sum = 0.0;
            var count = 0;
            for (var i = 0; i < Middle.End; i++) {
                var action = Actions[i];
                if (action.Cancelled || action.Time >= ready - 1e-9 || action.LagEffect is not { } lag) {
                    continue;
                }

                sum += lag;
                count++;
            }

            return count == 0 ? null : (sum / count, count);
        }
    }

    /// <summary>A late GCD: its delay is over the margin.</summary>
    public bool IsMiss(double margin) => Delay > margin + 1e-9;

    /// <summary>
    /// Late only because of lag: without its lag the delay would be within <paramref name="margin"/>, and the player
    /// acted in time at every step (<see cref="ActedInTime"/>, at <paramref name="stepMargin"/>: the margin from the
    /// settings, which the report's filter doesn't change; <paramref name="margin"/> when not given).
    /// </summary>
    public bool LateOnlyFromLag(double margin, double? stepMargin = null) =>
        IsMiss(margin) && PlayerDelay <= margin + 1e-9 && ActedInTime(stepMargin ?? margin);

    /// <summary>
    /// Late by the player's doing: not only because of lag, and not explained by the fight. What the overlay shows and
    /// counts (the user: "all it matters is how much time was lost that is the player to blame"), from 0.1.10.0.
    /// </summary>
    public bool LateByPlayer(double margin) => IsMiss(margin) && !Forgiven(margin) && !LateOnlyFromLag(margin);

    /// <summary>The player acted in time at every step of the gap: it has no <see cref="SlowSteps"/>.</summary>
    public bool ActedInTime(double margin) => FindSlowSteps(margin, null) is null;

    /// <summary>
    /// The times the player could act and didn't, for longer than <paramref name="margin"/>, in a way that made the GCD
    /// later, in time order (the user's rule for when lag alone is to blame, 0.1.3.7). Before an oGCD: when it and the ones
    /// after it, up to the next GCD, each with its cast, its usual animation lock and the row's <see cref="AverageLag"/>,
    /// would end more than the margin after the GCD ready (waiting for the GCD is fine when they still fit). Before a GCD
    /// (the trailing one, or one that was cancelled or refused), or the downtime that ended the gap: the time after both the
    /// GCD ready and the player being free, when it's over the margin. Times are the timeline's (<see cref="Timeline"/>).
    /// </summary>
    public List<SlowStep> SlowSteps(double margin)
    {
        var steps = new List<SlowStep>();
        FindSlowSteps(margin, steps);
        return steps;
    }

    /// <summary>The first of <see cref="SlowSteps"/>; adds each to <paramref name="all"/> when given.</summary>
    private SlowStep? FindSlowSteps(double margin, List<SlowStep>? all)
    {
        // In time order, as the timeline lays them out (a stable insertion sort: they nearly always are already).
        var count = Actions.Count;
        Span<int> order = count <= 32 ? stackalloc int[count] : new int[count];
        for (var i = 0; i < count; i++) {
            var j = i;
            while (j > 0 && Actions[order[j - 1]].Time > Actions[i].Time) {
                order[j] = order[j - 1];
                j--;
            }

            order[j] = i;
        }

        var ready = Math.Max(0, Expected);
        var gapEnd = Math.Max(0, Between);
        var last = BeforeDowntime ? gapEnd : double.PositiveInfinity;
        var trailing = BeforeDowntime ? -1 : count - 1;
        var averageLag = AverageLag?.Average ?? 0;
        SlowStep? first = null;

        // When the player could act: the gap's start, then after each action (its cast, lock and lag). And when a GCD could go:
        // later after one that was lost and whose recast went on.
        var free = 0.0;
        var previous = 0.0;
        for (var k = 0; k < count; k++) {
            var index = order[k];
            var action = Actions[index];
            var start = Math.Max(previous, Math.Clamp(action.Time - Time, 0, last));
            var wait = start - free;
            if (wait > margin + 1e-9 && (index != 0 || AfterDowntime)) {
                SlowStep? step = null;
                if (index == trailing || action.Gcd) {
                    // Waiting for the GCD is fine: only what came after it was ready, and the player free, counts.
                    var late = start - Math.Max(ready, free);
                    if (late > margin + 1e-9) {
                        step = new SlowStep(index, late);
                    }
                }
                else {
                    // Fine if this action and the ones after it, each right after the other with its usual lock and the
                    // row's average lag, still end by the GCD ready plus the margin. A refused one takes what it took.
                    var finish = start;
                    var actions = 0;
                    for (var n = k; n < count && order[n] != trailing && !Actions[order[n]].Gcd; n++) {
                        var next = Actions[order[n]];
                        if (next.Cancelled || next.RejectedAt is not null) {
                            var from = Math.Max(start, Math.Clamp(next.Time - Time, 0, last));
                            finish += Math.Max(0, Timeline.FreeAfter(next, from, Time) - from);
                        }
                        else {
                            finish += next.CastTime + next.LockOrDefault + averageLag;
                        }

                        actions++;
                    }

                    if (finish > ready + margin + 1e-9) {
                        step = new SlowStep(index, wait, finish - ready, actions);
                    }
                }

                if (step is { } found) {
                    first ??= found;
                    if (all is null) {
                        return first;
                    }

                    all.Add(found);
                }
            }

            free = Math.Max(start, Timeline.FreeAfter(action, start, Time));
            previous = start;
            if (action.RecastRanUntil is { } recastEnd) {
                ready = Math.Max(ready, recastEnd - Time);
            }
        }

        if (BeforeDowntime) {
            // No GCD before the downtime: one could have gone until its cast no longer fit.
            var late = Math.Max(ready, gapEnd - CastNeeded) - Math.Max(ready, free);
            if (late > margin + 1e-9) {
                var step = new SlowStep(-1, late);
                first ??= step;
                all?.Add(step);
            }
        }

        return first;
    }

    /// <summary>Whether the report lists this gap: a miss, or one with an out-of-range flag.</summary>
    public bool IsListed(double margin) => IsMiss(margin) || RangeFlags.Count > 0;

    /// <summary>The icons of the report's Info column at <paramref name="margin"/>, in its order.</summary>
    /// <param name="timerRestart">A GCD timer the server restarted is flagged too (the debug window's option).</param>
    /// <param name="stepMargin">The margin from the settings, for <see cref="LateOnlyFromLag"/>.</param>
    /// <param name="mechanics">
    /// What the fight explains is flagged: look-aways and cleanses (not on the overlay: the user's choice).
    /// </param>
    public List<InfoFlag> InfoFlags(double margin, bool timerRestart = false, double? stepMargin = null, bool mechanics = true)
    {
        var flags = new List<InfoFlag>();
        if (mechanics && LookAways.Count > 0) {
            flags.Add(InfoFlag.LookAway);
        }

        if (mechanics && ShowsCleanse(margin)) {
            flags.Add(InfoFlag.Cleanse);
        }

        if (RangeFlags.Count > 0) {
            flags.Add(InfoFlag.OutOfRange);
        }

        if (HasCancelledCast) {
            flags.Add(CastsCancelledOnlyByFight ? InfoFlag.CancelledByFight : InfoFlag.Cancelled);
        }

        if (HasRefusedAction) {
            flags.Add(InfoFlag.Refused);
        }

        if (LateOnlyFromLag(margin, stepMargin)) {
            flags.Add(InfoFlag.LagOnly);
        }

        if (IsOverWoven) {
            flags.Add(InfoFlag.OverWeaving);
        }

        if (IsMiss(margin)) {
            switch (AfterDowntime, BeforeDowntime) {
                case (false, true):
                    flags.Add(InfoFlag.IdleBeforeDowntime);
                    break;
                case (true, false):
                    flags.Add(InfoFlag.SlowAfterDowntime);
                    break;
                case (true, true):
                    flags.Add(InfoFlag.IdleBetweenDowntimes);
                    break;
            }
        }

        if (timerRestart && TimerRestarted) {
            flags.Add(InfoFlag.TimerRestart);
        }

        return flags;
    }

    /// <summary>
    /// The statuses the report's Buffs column shows: each one that changed one of the gap's actions, once, in the order
    /// they first come.
    /// </summary>
    [JsonIgnore]
    public List<uint> BuffIds => Actions.SelectMany(a => a.Buffs ?? []).Distinct().ToList();

    /// <summary>The flags the report's Info column shows at <paramref name="margin"/> (over weaving aside).</summary>
    /// <param name="stepMargin">The margin from the settings, for <see cref="LateOnlyFromLag"/>.</param>
    public GapFlags FlagsAt(double margin, double? stepMargin = null)
    {
        var flags = GapFlags.None;
        if (RangeFlags.Count > 0) {
            flags |= GapFlags.OutOfRange;
        }

        if (LateOnlyFromLag(margin, stepMargin)) {
            flags |= GapFlags.LagOnly;
        }

        if (HasCancelledCast) {
            flags |= GapFlags.CancelledCast;
        }

        if (HasRefusedAction) {
            flags |= GapFlags.RefusedAction;
        }

        if ((AfterDowntime || BeforeDowntime) && IsMiss(margin)) {
            flags |= GapFlags.Downtime;
        }

        if (TimerRestarted) {
            flags |= GapFlags.TimerRestart;
        }

        if (LookAways.Count > 0) {
            flags |= GapFlags.LookAway;
        }

        if (ShowsCleanse(margin)) {
            flags |= GapFlags.Cleanse;
        }

        return flags;
    }

    /// <summary>An oGCD that happened (not one the server refused), not a limit break.</summary>
    private static bool IsWeave(ActionRecord action) => !action.Gcd && !action.LimitBreak && !action.Cancelled;

    public GapRecord Clone()
    {
        var copy = (GapRecord)MemberwiseClone();
        copy.Actions = Actions.Select(a => a.Clone()).ToList();
        copy.RangeFlags = RangeFlags.Select(f => new RangeFlag { Time = f.Time, MessageId = f.MessageId }).ToList();
        copy.LookAways = LookAways.Select(f => new LookAwayFlag { Time = f.Time, ActionId = f.ActionId, Name = f.Name }).ToList();
        copy.Cleanse = Cleanse is { } c ? new CleanseFlag { Time = c.Time, StatusId = c.StatusId } : null;
        return copy;
    }
}

/// <summary>
/// Late GCDs per weave category: how many, and the time they lost, with the player's part and the lag's (each late GCD's
/// <see cref="GapRecord.PlayerDelay"/> and <see cref="GapRecord.Lag"/>: they add up to its delay). A late GCD the fight
/// explains (<see cref="GapRecord.Forgiven"/>) lost no time (the user's rule): it is only in <see cref="LookAwayCount"/> and
/// <see cref="LookAwayTime"/>, or <see cref="CleanseCount"/> and <see cref="CleanseTime"/>.
/// </summary>
public sealed class CategoryTotals
{
    private readonly int[] counts = new int[Categories.All.Length];
    private readonly double[] times = new double[Categories.All.Length];
    private readonly double[] playerTimes = new double[Categories.All.Length];
    private readonly double[] lagTimes = new double[Categories.All.Length];

    public int Count(WeaveCategory category) => counts[(int)category];

    /// <summary>The time lost: the late GCDs' delays (as the options say).</summary>
    public double Time(WeaveCategory category) => times[(int)category];

    /// <summary>The player's part of the time lost: the delays less the lag (every late GCD, whatever the options).</summary>
    public double PlayerTime(WeaveCategory category) => playerTimes[(int)category];

    /// <summary>The lag in the late GCDs (all of them, whatever the options).</summary>
    public double LagTime(WeaveCategory category) => lagTimes[(int)category];

    public int TotalCount => counts.Sum();

    public double TotalTime => times.Sum();

    /// <inheritdoc cref="PlayerTime"/>
    public double TotalPlayerTime => playerTimes.Sum();

    /// <summary>Late GCDs that lag alone made late (counted whatever the options).</summary>
    public int LagOnlyCount { get; private set; }

    /// <summary>The lag in the late GCDs (all of them, whatever the options).</summary>
    public double Lag { get; private set; }

    /// <summary>Late GCDs flagged out of range (whatever the options).</summary>
    public int OutOfRangeCount { get; private set; }

    /// <summary>The player's part of their time lost: their delays less the lag.</summary>
    public double OutOfRangePlayerTime { get; private set; }

    /// <summary>Late GCDs a look-away forgives: not in the counts or the times.</summary>
    public int LookAwayCount { get; private set; }

    /// <summary>Their delays, added up: not time lost.</summary>
    public double LookAwayTime { get; private set; }

    /// <summary>Late GCDs held for a cleanse and forgiven: not in the counts or the times.</summary>
    public int CleanseCount { get; private set; }

    /// <inheritdoc cref="LookAwayTime"/>
    public double CleanseTime { get; private set; }

    /// <summary>Totals of the gaps that are late at <paramref name="margin"/>.</summary>
    /// <param name="playerOnly">
    /// Only the player's part, for the overlay: a GCD late only because of lag adds nothing, any other its delay without the
    /// lag.
    /// </param>
    /// <param name="stepMargin">The margin from the settings, for <see cref="GapRecord.LateOnlyFromLag"/>.</param>
    public static CategoryTotals Of(
        IEnumerable<GapRecord> gaps, double margin, bool playerOnly = false, double? stepMargin = null)
    {
        var totals = new CategoryTotals();
        foreach (var gap in gaps) {
            if (!gap.IsMiss(margin)) {
                continue;
            }

            if (gap.LookAwayForgiven(margin)) {
                totals.LookAwayCount++;
                totals.LookAwayTime += gap.Delay;
                continue;
            }

            if (gap.CleanseForgiven(margin)) {
                totals.CleanseCount++;
                totals.CleanseTime += gap.Delay;
                continue;
            }

            var lagOnly = gap.LateOnlyFromLag(margin, stepMargin);
            var index = (int)gap.Category;
            totals.Lag += gap.Lag;
            totals.lagTimes[index] += gap.Lag;
            totals.playerTimes[index] += gap.PlayerDelay;
            if (lagOnly) {
                totals.LagOnlyCount++;
            }

            if (gap.RangeFlags.Count > 0) {
                totals.OutOfRangeCount++;
                totals.OutOfRangePlayerTime += gap.PlayerDelay;
            }

            if (!playerOnly) {
                totals.counts[index]++;
                totals.times[index] += gap.Delay;
            }
            else if (!lagOnly) {
                totals.counts[index]++;
                totals.times[index] += gap.PlayerDelay;
            }
        }

        return totals;
    }

    /// <summary>Several fights' totals added up (a duty run's, each fight at its own role's margin).</summary>
    public static CategoryTotals Sum(IEnumerable<CategoryTotals> parts)
    {
        var sum = new CategoryTotals();
        foreach (var part in parts) {
            for (var i = 0; i < sum.counts.Length; i++) {
                sum.counts[i] += part.counts[i];
                sum.times[i] += part.times[i];
                sum.playerTimes[i] += part.playerTimes[i];
                sum.lagTimes[i] += part.lagTimes[i];
            }

            sum.Lag += part.Lag;
            sum.LagOnlyCount += part.LagOnlyCount;
            sum.OutOfRangeCount += part.OutOfRangeCount;
            sum.OutOfRangePlayerTime += part.OutOfRangePlayerTime;
            sum.LookAwayCount += part.LookAwayCount;
            sum.LookAwayTime += part.LookAwayTime;
            sum.CleanseCount += part.CleanseCount;
            sum.CleanseTime += part.CleanseTime;
        }

        return sum;
    }
}

/// <summary>
/// Which gaps the report window counts as late, and which of its rows it shows. Only the margin changes what counts
/// (the time lost and the summary); the rest only hides rows.
/// </summary>
/// <param name="Margin">A GCD whose delay is over this is late (seconds).</param>
/// <param name="MinPlayerMs">
/// Only rows with at least this much player delay (<see cref="GapRecord.PlayerDelay"/>, rounded to the millisecond); 0
/// shows them all.
/// </param>
/// <param name="MinLagMs">Only rows with at least this much lag (rounded to the millisecond); 0 shows them all.</param>
/// <param name="Shown">The weave categories shown (over weaving among them).</param>
/// <param name="Hidden">Rows with any of these flags are hidden.</param>
/// <param name="ListTimerRestarts">
/// Gaps whose GCD timer the server restarted are listed too, late or not, and flagged (testing builds: the debug
/// window's option). Without it, that flag hides nothing.
/// </param>
/// <param name="StepMargin">
/// The margin from the settings, for late only because of lag (<see cref="GapRecord.LateOnlyFromLag"/>): the player must
/// have acted in time by it at every step, whatever <paramref name="Margin"/> the filter sets. Null: the margin.
/// </param>
/// <param name="ShowUnflagged">
/// Rows with nothing in their Info column are shown (the Info flags' None; the user wanted to hide them, 0.1.4.2).
/// </param>
public sealed record GapFilter(
    double Margin,
    int MinPlayerMs = 0,
    int MinLagMs = 0,
    CategorySet Shown = CategorySet.All,
    GapFlags Hidden = GapFlags.None,
    bool ListTimerRestarts = false,
    double? StepMargin = null,
    bool ShowUnflagged = true)
{
    public bool IsLate(GapRecord gap) => gap.IsMiss(Margin);

    /// <summary>A row of the report before the view's filters: late, flagged out of range, or a timer restart listed.</summary>
    public bool IsListed(GapRecord gap) =>
        IsLate(gap) || gap.RangeFlags.Count > 0 || (ListTimerRestarts && gap.TimerRestarted);

    /// <summary>The flags the row shows in its Info column (over weaving aside).</summary>
    public GapFlags FlagsOf(GapRecord gap)
    {
        var flags = gap.FlagsAt(Margin, StepMargin);
        return ListTimerRestarts ? flags : flags & ~GapFlags.TimerRestart;
    }

    /// <summary>
    /// The row has something in its Info column (<see cref="GapRecord.InfoFlags"/> isn't empty): a flag, or over weaving.
    /// </summary>
    public bool HasInfo(GapRecord gap) => FlagsOf(gap) != GapFlags.None || gap.IsOverWoven;

    /// <summary>
    /// A row shown: listed, in a shown category, with none of the hidden flags (and a flag at all, unless
    /// <see cref="ShowUnflagged"/>), and enough player delay and lag.
    /// </summary>
    public bool Shows(GapRecord gap) =>
        IsListed(gap) && Shown.Contains(gap.Category) && (FlagsOf(gap) & Hidden) == 0 && (ShowUnflagged || HasInfo(gap))
        && Math.Round(gap.PlayerDelay * 1000) >= MinPlayerMs && Math.Round(gap.Lag * 1000) >= MinLagMs;

    /// <summary>The totals of the late GCDs (whatever the other filters).</summary>
    public CategoryTotals Totals(IEnumerable<GapRecord> gaps) => CategoryTotals.Of(gaps, Margin, stepMargin: StepMargin);
}

/// <summary>A phase the fight reached, kept with its name: the report stays readable whatever the plugin knows later.</summary>
public sealed class ReachedPhase
{
    public int Number { get; set; }

    public string Name { get; set; } = "";

    /// <summary>When it started, in seconds from the fight's start.</summary>
    public double Time { get; set; }
}

/// <summary>One fight's results, as saved on disk.</summary>
public sealed class FightReport
{
    /// <summary>
    /// 4 (0.1.4.0): a second to target and start after downtime (<see cref="GapRecord.ReturnGrace"/>), and look-aways.
    /// 3 (0.1.3.3): a GCD timer the server restarted is in <see cref="GapRecord.Expected"/>, not the delay.
    /// 2 (0.1.1.0): gaps stop at downtime (<see cref="GapRecord.BeforeDowntime"/>, <see cref="GapRecord.AfterDowntime"/>);
    /// level, GCD recast and downtime. 1 (0.1.0.0): gaps went across downtime.
    /// </summary>
    public const int CurrentFormat = 4;

    public int Format { get; set; } = CurrentFormat;

    /// <summary>Also the file name.</summary>
    public string Id { get; set; } = "";

    public DateTime StartedUtc { get; set; }

    /// <summary>Seconds.</summary>
    public double Duration { get; set; }

    public string Duty { get; set; } = "";

    /// <summary>
    /// The duty run the fight was part of: the fights from one entry into a duty, or at training dummies in one place,
    /// share it (<see cref="DutyRuns"/>). Null in reports from before 0.1.3.0: such a fight is a run of its own.
    /// </summary>
    public string? RunId { get; set; }

    /// <summary>The run's key: <see cref="RunId"/>, or the fight's own id when it has none.</summary>
    [JsonIgnore]
    public string RunKey => string.IsNullOrEmpty(RunId) ? Id : RunId;

    /// <summary>
    /// The enemy with the most HP the player fought (the boss, or the biggest in a pull), to tell the fights of a duty
    /// apart; empty in reports from before 0.1.3.0.
    /// </summary>
    public string Enemy { get; set; } = "";

    public uint TerritoryId { get; set; }

    public uint JobId { get; set; }

    public string Job { get; set; } = "";

    public Role Role { get; set; }

    /// <summary>The player's level in the fight (synced, in a synced duty); 0 in reports from before 0.1.1.0.</summary>
    public int Level { get; set; }

    /// <summary>The GCD recast the player had most often (seconds); 0 in reports from before 0.1.1.0.</summary>
    public double GcdRecast { get; set; }

    /// <summary>Seconds the player couldn't act (no target, stunned...): not measured.</summary>
    public double Downtime { get; set; }

    public int GcdCount { get; set; }

    /// <summary>Every gap between two GCDs of the fight.</summary>
    public List<GapRecord> Gaps { get; set; } = [];

    /// <summary>
    /// The phases of a fight the plugin knows, as they started (<see cref="GapRecord.Phase"/>); null in any other, with
    /// Fight Aware off for it, and in reports from before 0.1.6.0.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ReachedPhase>? Phases { get; set; }

    /// <summary>
    /// Whether the report has any use for the cleanses (their filter, and the help that mentions them): a healer's of a
    /// fight with debuffs to cleanse at once (<see cref="Fight.MustCleanse"/>), followed by Fight Aware, or one with a GCD
    /// held for one (the blue mage has a cleanse too). In any other they'd be "unnecessary clutter" (the user).
    /// </summary>
    [JsonIgnore]
    public bool ShowsCleanses => Gaps.Exists(g => g.Cleanse is not null)
        || (Role == Role.Healer && Phases is not null && Fights.In(TerritoryId) is { MustCleanse.Count: > 0 });

    /// <summary>
    /// What the plugin saw during the fight, one line per event at its time in the fight (testing builds only; the
    /// report's Debug log button shows it). Not in the report's file: the store writes it to a file of its own, read
    /// only when wanted (<see cref="HasDebugLog"/>).
    /// </summary>
    [JsonIgnore]
    public List<string>? DebugLog { get; set; }

    /// <summary>The store has the fight's debug log in a file of its own.</summary>
    public bool HasDebugLog { get; set; }

    [JsonIgnore]
    public double Lag => Gaps.Sum(g => g.Lag);

    [JsonIgnore]
    public int RangeFlagCount => Gaps.Sum(g => g.RangeFlags.Count);

    /// <summary>
    /// Brings a report read from disk up to this version. Gaps across downtime (format 1) aren't measured any more:
    /// they are dropped. A GCD timer the server restarted (format 2, 0.1.3.2: in the delay, as lag) moves the GCD ready
    /// later instead; it restarted when it took that much longer, as the leading GCD's recast was the game's. Before
    /// format 4 (0.1.4.0), the first GCD after downtime had half a second (<see cref="GapRecord.ReturnGrace"/>).
    /// </summary>
    public void Upgrade()
    {
        if (Format < 2) {
            Gaps.RemoveAll(g => g.Downtime >= 0.05);
        }

        if (Format < 3) {
            foreach (var gap in Gaps.Where(g => g.RecastLag > 0)) {
                gap.Expected += gap.RecastLag;
                gap.Delay = Math.Max(0, gap.Delay - gap.RecastLag);
                gap.Clipping = Math.Min(gap.Clipping, gap.Delay);
                gap.RecastRestart ??= gap.RecastLag;
            }
        }

        if (Format < 4) {
            foreach (var gap in Gaps.Where(g => g.AfterDowntime && g.ReturnGrace <= 0)) {
                gap.ReturnGrace = 0.5;
            }
        }

        Format = Math.Max(Format, CurrentFormat);
    }

    public static string NewId(DateTime startedUtc) =>
        $"{startedUtc:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
}
